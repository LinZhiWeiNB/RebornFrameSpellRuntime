using System;
using Unity.Collections;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     提交资源当前值变化，并给单位挂上请求缓冲。
    /// </summary>
    internal static class AttributeCurrentValueAccess
    {
        /// <summary>
        ///     给单位挂上请求序号、待封存请求和本批请求缓冲。
        /// </summary>
        /// <param name="entityManager">单位所在 World 的实体管理器。</param>
        /// <param name="entity">待挂载的单位。</param>
        internal static void AttachToUnit(EntityManager entityManager, Entity entity)
        {
            entityManager.AddComponentData(entity, new AttributeRequestEventSequence());
            entityManager.AddBuffer<PendingAttributeCurrentValueRequest>(entity);
            entityManager.AddBuffer<AttributeCurrentValueRequest>(entity);
        }

        /// <summary>
        ///     开始一次效果分发里的当前值请求批次。同一个单位连续写时复用缓冲和序号，换单位或结构变化后再取。
        /// </summary>
        /// <param name="entityManager">单位所在 World。</param>
        internal static void BeginValueBatch(EntityManager entityManager)
        {
            AttributeValueBatch.Begin(entityManager);
        }

        /// <summary>把还留在本地的单位序号写回。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        internal static void EndValueBatch(EntityManager entityManager)
        {
            AttributeValueBatch.End(entityManager);
        }

        /// <summary>
        ///     提交一条资源当前值变化。原因 Tag 写入待封存集合。
        /// </summary>
        /// <param name="entityManager">单位所在 World 的实体管理器。</param>
        /// <param name="entity">目标单位。</param>
        /// <param name="attributeId">资源属性。</param>
        /// <param name="deltaBits">符合属性类型的原始变化量。</param>
        /// <param name="tags">已注册的原因 Tag；未创建则不附带。</param>
        /// <param name="sourceStableId">提交者的稳定编号。0 表示没有来源。</param>
        /// <returns>请求通过同步校验并进入待封存缓冲时为 true。</returns>
        internal static bool TryRequest(
            EntityManager entityManager,
            Entity entity,
            AttributeId attributeId,
            long deltaBits,
            NativeArray<TagId> tags,
            ulong sourceStableId)
        {
            AttributeValueKind kind;
            AttributeBehavior behavior;
            int slot;
            if (UnitLayoutIndex.TryGet(entityManager, entity, out var known)
                || entityManager.HasComponent<AttributeLayoutReference>(entity))
            {
                var layout = known;
                if (!layout.IsCreated)
                {
                    layout = entityManager.GetComponentData<AttributeLayoutReference>(entity).Value;
                    UnitLayoutIndex.Remember(entityManager, entity, layout);
                }

                if (!AttributeLayoutIndex.TryGet(layout, attributeId.Value, out slot, out kind, out behavior))
                    return false;
            }
            else if (!AttributeAccess.TryResolve(
                         entityManager,
                         entity,
                         attributeId,
                         out var layout,
                         out slot)
                     || !entityManager.HasBuffer<PendingAttributeCurrentValueRequest>(entity)
                     || !entityManager.HasBuffer<PendingAttributeRequestTag>(entity)
                     || !entityManager.HasComponent<AttributeRequestEventSequence>(entity))
            {
                return false;
            }
            else
            {
                var definition = layout.Value.Value.Entries[slot].Definition;
                kind = definition.ValueKind;
                behavior = definition.Behavior;
            }

            if (behavior != AttributeBehavior.Resource
                || !WideMath.IsRawValueValid(kind, deltaBits)
                || !AttributeAccess.AreTagsRegistered(entityManager, tags))
                return false;

            ulong requestId;
            if (AttributeValueBatch.IsActive(entityManager))
            {
                requestId = AttributeValueBatch.Append(
                    entityManager, entity, attributeId, slot, deltaBits, sourceStableId);
            }
            else
            {
                var idStart = SpellDebug.Clock();
                var requests =
                    entityManager.GetBuffer<PendingAttributeCurrentValueRequest>(entity);
                var sequence =
                    entityManager.GetComponentData<AttributeRequestEventSequence>(entity);
                requestId = sequence.AllocateRequestId();
                entityManager.SetComponentData(entity, sequence);
                SpellDebug.Accumulate(ref SpellDebug.ValueRequestId, idStart);
                var writeStart = SpellDebug.Clock();
                ref var written = ref RequestSlots.Reserve(ref requests);
                written.Value = new AttributeCurrentValueRequest(
                    requestId,
                    attributeId,
                    slot,
                    deltaBits,
                    sourceStableId);
                SpellDebug.Accumulate(ref SpellDebug.ValueRequestWrite, writeStart);
            }

            if (!tags.IsCreated) return true;

            var requestTags =
                entityManager.GetBuffer<PendingAttributeRequestTag>(entity);
            for (var index = 0; index < tags.Length; index++)
                AttributeRequestTags.TryAddPending(
                    requestTags,
                    requestId,
                    AttributeRequestTagSet.Reason,
                    tags[index]);

            return true;
        }
    }

    /// <summary>一次分发里按单位复用当前值请求缓冲。序号在换单位和批次结束时写回。</summary>
    internal static class AttributeValueBatch
    {
        private static int _depth;
        private static ulong _world;
        private static Entity _entity;
        private static int _version;
        private static bool _dirty;
        private static AttributeRequestEventSequence _sequence;
        private static DynamicBuffer<PendingAttributeCurrentValueRequest> _requests;

        /// <summary>打开批次。不预先绑定单位。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        public static void Begin(EntityManager entityManager)
        {
            if (_depth > 0)
            {
                if (entityManager.World.SequenceNumber != _world)
                    throw new InvalidOperationException("当前值请求批次不能跨 World 嵌套。");

                _depth++;
                return;
            }

            _world = entityManager.World.SequenceNumber;
            _entity = Entity.Null;
            _dirty = false;
            _depth = 1;
        }

        /// <summary>写回最后一个单位的序号。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        public static void End(EntityManager entityManager)
        {
            if (_depth == 0) return;

            _depth--;
            if (_depth > 0) return;

            Flush(entityManager);
            _entity = Entity.Null;
            _requests = default;
        }

        /// <summary>当前 World 正在批次里。</summary>
        /// <param name="entityManager">调用方的 World。</param>
        /// <returns>可以复用缓冲时为 true。</returns>
        public static bool IsActive(EntityManager entityManager)
        {
            return _depth > 0 && entityManager.World.SequenceNumber == _world;
        }

        /// <summary>给这个单位追加一条当前值请求，并返回新序号。</summary>
        public static ulong Append(
            EntityManager entityManager,
            Entity entity,
            AttributeId attributeId,
            int slot,
            long deltaBits,
            ulong sourceStableId)
        {
            if (entity != _entity || entityManager.EntityOrderVersion != _version)
            {
                Flush(entityManager);
                var idStart = SpellDebug.Clock();
                _requests = entityManager.GetBuffer<PendingAttributeCurrentValueRequest>(entity);
                _sequence = entityManager.GetComponentData<AttributeRequestEventSequence>(entity);
                _entity = entity;
                _version = entityManager.EntityOrderVersion;
                SpellDebug.Accumulate(ref SpellDebug.ValueRequestId, idStart);
            }

            var requestId = _sequence.AllocateRequestId();
            _dirty = true;
            var writeStart = SpellDebug.Clock();
            ref var written = ref RequestSlots.Reserve(ref _requests);
            written.Value = new AttributeCurrentValueRequest(
                requestId,
                attributeId,
                slot,
                deltaBits,
                sourceStableId);
            SpellDebug.Accumulate(ref SpellDebug.ValueRequestWrite, writeStart);
            return requestId;
        }

        private static void Flush(EntityManager entityManager)
        {
            if (!_dirty || _entity == Entity.Null) return;

            var start = SpellDebug.Clock();
            entityManager.SetComponentData(_entity, _sequence);
            SpellDebug.Accumulate(ref SpellDebug.ValueRequestId, start);
            _dirty = false;
        }
    }
}