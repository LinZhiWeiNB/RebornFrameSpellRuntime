using System;
using Unity.Collections;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>按稳定 ID 排序后的单位引用。</summary>
    internal struct BuffUnitRef : IComparable<BuffUnitRef>
    {
        /// <summary>单位稳定 ID。</summary>
        public ulong StableId;

        /// <summary>单位实体。</summary>
        public Entity Entity;

        /// <inheritdoc />
        public int CompareTo(BuffUnitRef other)
        {
            return StableId.CompareTo(other.StableId);
        }
    }

    /// <summary>
    ///     分批抽走 Pending 并改 Buff 结构。前半段是创建、信号、步进、信号。
    ///     销毁和最后一轮信号在属性结算之后执行。每个结构阶段后立即分发该阶段排出的效果。
    ///     热路径只复用本系统持有的 NativeList。
    /// </summary>
    [DisableAutoCreation]
    [UpdateInGroup(typeof(BuffPipelineSystemGroup), OrderFirst = true)]
    public partial struct BuffLifecycleSystem : ISystem
    {
        private NativeList<BuffUnitRef> _units;
        private NativeList<BuffCreateRequest> _creates;
        private NativeList<BuffDestroyRequest> _destroys;
        private NativeList<BuffIterateRequest> _iterates;
        private NativeList<BuffSignalRequest> _signals;
        private NativeList<int> _layerIds;
        private int _effectCapacity;
        private byte _enqueueOpen;
        private int _enqueueSequence;
        private Entity _enqueueSingleton;
        private DynamicBuffer<BuffEffectRequest> _effects;

        /// <summary>
        ///     分配可跨 tick 复用的排序缓冲。
        /// </summary>
        /// <param name="state">系统状态。</param>
        public void OnCreate(ref SystemState state)
        {
            _units = new NativeList<BuffUnitRef>(32, Allocator.Persistent);
            _creates = new NativeList<BuffCreateRequest>(32, Allocator.Persistent);
            _destroys = new NativeList<BuffDestroyRequest>(16, Allocator.Persistent);
            _iterates = new NativeList<BuffIterateRequest>(16, Allocator.Persistent);
            _signals = new NativeList<BuffSignalRequest>(16, Allocator.Persistent);
            _layerIds = new NativeList<int>(16, Allocator.Persistent);
        }

        /// <summary>
        ///     释放排序缓冲。
        /// </summary>
        /// <param name="state">系统状态。</param>
        public void OnDestroy(ref SystemState state)
        {
            Dispose(ref _units);
            Dispose(ref _creates);
            Dispose(ref _destroys);
            Dispose(ref _iterates);
            Dispose(ref _signals);
            Dispose(ref _layerIds);
        }

        /// <summary>
        ///     处理创建、信号、步进，以及步进之后的信号。销毁留到属性结算之后。
        /// </summary>
        /// <param name="state">系统状态。</param>
        public void OnUpdate(ref SystemState state)
        {
            var prepareStart = SpellDebug.Clock();
            if (!TryPrepare(ref state, out var entityManager, out var singleton,
                    out var catalog,
                    out var tags))
            {
                SpellDebug.StructurePrepare += SpellDebug.Clock() - prepareStart;
                return;
            }

            SpellDebug.StructurePrepare += SpellDebug.Clock() - prepareStart;
            var logicTick = entityManager.GetComponentData<BuffSimulationState>(singleton).LogicTick;
            // 创建先落地，后面的信号和步进才能作用到本 tick 的新实例。
            var phaseStart = SpellDebug.Clock();
            var enqueueStart = SpellDebug.StructureEnqueue;
            BeginEnqueue(entityManager, singleton);
            try
            {
                DrainCreates(entityManager, singleton);
                ProcessCreates(entityManager, singleton, catalog, tags, logicTick);
            }
            finally
            {
                EndEnqueue(entityManager);
            }

            SpellDebug.StructureCreate += ExcludingEnqueue(phaseStart, enqueueStart);
            DispatchEffects(ref state);

            phaseStart = SpellDebug.Clock();
            enqueueStart = SpellDebug.StructureEnqueue;
            BeginEnqueue(entityManager, singleton);
            try
            {
                DrainSignals(entityManager, singleton);
                ProcessSignals(entityManager, singleton, catalog, tags);
            }
            finally
            {
                EndEnqueue(entityManager);
            }

            SpellDebug.StructureSignal += ExcludingEnqueue(phaseStart, enqueueStart);
            DispatchEffects(ref state);

            phaseStart = SpellDebug.Clock();
            enqueueStart = SpellDebug.StructureEnqueue;
            BeginEnqueue(entityManager, singleton);
            try
            {
                DrainIterates(entityManager, singleton);
                ProcessIterates(entityManager, singleton, catalog);
            }
            finally
            {
                EndEnqueue(entityManager);
            }

            SpellDebug.StructureIterate += ExcludingEnqueue(phaseStart, enqueueStart);
            DispatchEffects(ref state);

            // 只拿走步进和上一轮效果新提交的信号，已处理过的不在 Pending 里。
            phaseStart = SpellDebug.Clock();
            enqueueStart = SpellDebug.StructureEnqueue;
            BeginEnqueue(entityManager, singleton);
            try
            {
                DrainSignals(entityManager, singleton);
                ProcessSignals(entityManager, singleton, catalog, tags);
            }
            finally
            {
                EndEnqueue(entityManager);
            }

            SpellDebug.StructureSignal += ExcludingEnqueue(phaseStart, enqueueStart);
            DispatchEffects(ref state);
        }

        /// <summary>
        ///     属性结算完成后处理销毁和最后一轮信号。
        /// </summary>
        /// <param name="state">系统状态。</param>
        public void OnCompleteAfterAttributes(ref SystemState state)
        {
            if (!TryPrepare(ref state, out var entityManager, out var singleton,
                    out var catalog,
                    out var tags))
                return;

            BeginEnqueue(entityManager, singleton);
            try
            {
                DrainDestroys(entityManager, singleton);
                ProcessDestroys(entityManager, singleton, catalog);
            }
            finally
            {
                EndEnqueue(entityManager);
            }

            DispatchEffects(ref state);

            BeginEnqueue(entityManager, singleton);
            try
            {
                DrainSignals(entityManager, singleton);
                ProcessSignals(entityManager, singleton, catalog, tags);
            }
            finally
            {
                EndEnqueue(entityManager);
            }

            DispatchEffects(ref state);
        }

        /// <summary>
        ///     收集本 tick 的单位、目录和 Tag。没有唯一 Buff 目录时返回 false。
        /// </summary>
        /// <param name="state">系统状态。</param>
        /// <param name="entityManager">当前 World 的实体管理器。</param>
        /// <param name="singleton">Buff 目录实体。</param>
        /// <param name="catalog">冻结的 Buff 目录。</param>
        /// <param name="tags">冻结的 Tag 目录。不存在时为默认值。</param>
        /// <returns>准备成功时为 true。</returns>
        private bool TryPrepare(
            ref SystemState state,
            out EntityManager entityManager,
            out Entity singleton,
            out BlobAssetReference<BuffCatalogBlob> catalog,
            out BlobAssetReference<TagCatalogBlob> tags)
        {
            entityManager = state.EntityManager;
            using var catalogQuery =
                entityManager.CreateEntityQuery(ComponentType.ReadOnly<BuffCatalogReference>());
            if (catalogQuery.CalculateEntityCount() != 1)
            {
                singleton = Entity.Null;
                catalog = default;
                tags = default;
                return false;
            }

            singleton = catalogQuery.GetSingletonEntity();
            // 上一阶段的效果下标已经失效，分发队列只保留这次新入队的效果。
            BuffEffectDispatchRoutes.ClearQueues(state.World);
            CollectUnits(entityManager);
            catalog = entityManager.GetComponentData<BuffCatalogReference>(singleton).Value;
            tags = default;
            using var tagQuery =
                entityManager.CreateEntityQuery(ComponentType.ReadOnly<TagCatalogReference>());
            if (tagQuery.CalculateEntityCount() == 1) tags = tagQuery.GetSingleton<TagCatalogReference>().Value;

            return true;
        }

        /// <summary>
        ///     分发当前已经入队、尚未处理的效果。分发期间提交的改层和刷新在这一拍里落地，
        ///     它们排出的效果再分发一轮。连续改层最多再接四次。
        /// </summary>
        /// <param name="state">生命周期系统状态。</param>
        private void DispatchEffects(ref SystemState state)
        {
            var group =
                state.World.GetExistingSystemManaged<BuffEffectDispatchSystemGroup>();
            if (group == null) return;

            for (var pass = 0; pass < 4; pass++)
            {
                RunEffectCommands(state.EntityManager, group);
                var adjustStart = SpellDebug.Clock();
                var enqueueStart = SpellDebug.StructureEnqueue;
                var changed = DrainAdjustments(state.EntityManager);
                SpellDebug.StructureAdjust += ExcludingEnqueue(adjustStart, enqueueStart);
                if (!changed) return;
            }

            RunEffectCommands(state.EntityManager, group);
        }

        /// <summary>效果执行期间的命令、法术请求和当前值请求共用各自的批次。</summary>
        private static void RunEffectCommands(EntityManager entityManager, BuffEffectDispatchSystemGroup group)
        {
            BuffAccess.BeginCommandBatch(entityManager);
            SpellAccess.ArmCommandBatch(entityManager);
            AttributeCurrentValueAccess.BeginValueBatch(entityManager);
            FormulaResults.Begin(entityManager);
            SpellStableIdIndex.BeginLookup(entityManager);
            try
            {
                group.RunStaged();
            }
            finally
            {
                SpellStableIdIndex.EndLookup();
                FormulaResults.End();
                AttributeCurrentValueAccess.EndValueBatch(entityManager);
                SpellAccess.DisarmCommandBatch(entityManager);
                BuffAccess.EndCommandBatch(entityManager);
            }
        }

        /// <summary>
        ///     这一阶段开始共用一份效果缓冲和本地序号。容量按之前见过的峰值留好，避免追加时扩容。
        /// </summary>
        private void BeginEnqueue(EntityManager entityManager, Entity singleton)
        {
            var effects = entityManager.GetBuffer<BuffEffectRequest>(singleton);
            if (effects.Capacity < _effectCapacity) effects.EnsureCapacity(_effectCapacity);

            _effects = effects;
            _enqueueSequence = entityManager.GetComponentData<BuffSimulationState>(singleton).EffectSequence;
            _enqueueSingleton = singleton;
            _enqueueOpen = 1;
        }

        /// <summary>把这一阶段的序号一次写回。缓冲句柄不留到阶段外面。</summary>
        private void EndEnqueue(EntityManager entityManager)
        {
            if (_enqueueOpen == 0) return;

            var state = entityManager.GetComponentData<BuffSimulationState>(_enqueueSingleton);
            state.EffectSequence = _enqueueSequence;
            entityManager.SetComponentData(_enqueueSingleton, state);
            if (_effects.Capacity > _effectCapacity) _effectCapacity = _effects.Capacity;

            _enqueueOpen = 0;
            _effects = default;
        }

        /// <summary>从一段时间里扣掉期间发生的入队和记事件。</summary>
        private static long ExcludingEnqueue(long start, long enqueueStart)
        {
            return SpellDebug.Clock() - start - (SpellDebug.StructureEnqueue - enqueueStart);
        }

        /// <summary>释放一份可复用列表。未创建时跳过。</summary>
        private static void Dispose<T>(ref NativeList<T> list)
            where T : unmanaged
        {
            if (list.IsCreated) list.Dispose();
        }

        /// <summary>收集单位并按稳定 ID 排序。0 或重复直接失败，后续查找都走这份表。</summary>
        private void CollectUnits(EntityManager entityManager)
        {
            SpellStableIdIndex.CopyUnits(entityManager, _units);

            _units.Sort();
            // 排序后相邻比较即可发现重复，不依赖实体创建顺序。
            for (var index = 1; index < _units.Length; index++)
                if (_units[index].StableId == _units[index - 1].StableId)
                    throw new InvalidOperationException(
                        $"稳定 ID {_units[index].StableId} 重复。");
        }

        /// <summary>把实例标成死亡并摘掉它授予的 Tag。行和属性修改器留到清理阶段。</summary>
        /// <returns>这次真正结束了实例时为 true。已经死亡则返回 false。</returns>
        private bool Tombstone(
            EntityManager entityManager,
            Entity singleton,
            BlobAssetReference<BuffCatalogBlob> catalog,
            Entity entity,
            int instanceIndex,
            ulong requestId,
            BuffRemoveReason reason,
            bool queueEffects)
        {
            var instances =
                entityManager.GetBuffer<BuffInstanceElement>(entity);
            var instance = instances[instanceIndex];
            if (instance.Alive == 0)
                // 同一个实例本 tick 只能结束一次。
                return false;

            var oldStack = instance.StackCount;
            var oldRemain = instance.DurationMode == BuffDurationMode.Shared
                ? instance.SharedRemain
                : 0;
            instance.Alive = 0;
            instance.StackCount = 0;
            instances[instanceIndex] = instance;
            // 只立刻摘 Tag。修改器删除要等效果分发完，由清理系统处理。
            RemoveContributions(entityManager, entity, instance.InstanceId);
            if (queueEffects)
            {
                ref var definition = ref catalog.Value.Definitions[instance.DefinitionIndex];
                QueueEffects(
                    entityManager,
                    singleton,
                    catalog,
                    definition.RemoveEffectStart,
                    definition.RemoveEffectCount,
                    new BuffEffectQueue
                    {
                        CauseRequestId = requestId,
                        Phase = BuffEffectPhase.Remove,
                        RemoveReason = reason,
                        Instance = instance,
                        OldStackCount = oldStack,
                        OldRemain = oldRemain
                    });
            }

            entityManager.GetBuffer<BuffTombstone>(singleton).Add(new BuffTombstone
            {
                InstanceId = instance.InstanceId,
                Target = entity
            });
            AddEvent(entityManager, entity, new BuffResolvedEvent
            {
                RequestId = requestId,
                Kind = BuffResolvedEventKind.RemoveApplied,
                InstanceId = instance.InstanceId,
                DefinitionId = instance.DefinitionId,
                TargetStableId = instance.TargetStableId,
                SourceStableId = instance.SourceStableId,
                RemoveReason = reason,
                OldStack = oldStack,
                OldRemain = oldRemain
            });
            return true;
        }

        /// <summary>发一条更新事件，并排队该实例的更新效果。</summary>
        private void PublishUpdate(
            EntityManager entityManager,
            Entity singleton,
            BlobAssetReference<BuffCatalogBlob> catalog,
            Entity entity,
            BuffInstanceElement instance,
            ulong requestId,
            BuffUpdateReason reason,
            int oldStack,
            int newStack,
            int oldRemain,
            int newRemain)
        {
            AddEvent(entityManager, entity, new BuffResolvedEvent
            {
                RequestId = requestId,
                Kind = BuffResolvedEventKind.Updated,
                InstanceId = instance.InstanceId,
                DefinitionId = instance.DefinitionId,
                TargetStableId = instance.TargetStableId,
                SourceStableId = instance.SourceStableId,
                UpdateReason = reason,
                OldStack = oldStack,
                NewStack = newStack,
                OldRemain = oldRemain,
                NewRemain = newRemain
            });
            ref var definition = ref catalog.Value.Definitions[instance.DefinitionIndex];
            QueueEffects(
                entityManager,
                singleton,
                catalog,
                definition.UpdateEffectStart,
                definition.UpdateEffectCount,
                new BuffEffectQueue
                {
                    CauseRequestId = requestId,
                    Phase = BuffEffectPhase.Update,
                    UpdateReason = reason,
                    Instance = instance,
                    OldStackCount = oldStack,
                    StackCount = newStack,
                    OldRemain = oldRemain,
                    Remain = newRemain
                });
        }

        /// <summary>
        ///     按目录中的效果区间追加请求。层数或剩余为 0 时改用实例快照，触发阶段以外的触发器序号写成 -1。
        /// </summary>
        private void QueueEffects(
            EntityManager entityManager,
            Entity singleton,
            BlobAssetReference<BuffCatalogBlob> catalog,
            int start,
            int count,
            BuffEffectQueue queue)
        {
            var writeStart = SpellDebug.Clock();
            var routeTicks = 0L;
            var session = _enqueueOpen != 0;
            var effects = session
                ? _effects
                : entityManager.GetBuffer<BuffEffectRequest>(singleton);
            var state = session
                ? default
                : entityManager.GetComponentData<BuffSimulationState>(singleton);
            var sequence = session ? _enqueueSequence : state.EffectSequence;
            var baseIndex = effects.Length;
            if (count > 0) effects.ResizeUninitialized(baseIndex + count);

            for (var index = 0; index < count; index++)
            {
                ref var binding = ref catalog.Value.Effects[start + index];
                ref var slot = ref effects.ElementAt(baseIndex + index);
                // Sequence 只记录本 tick 的入队先后，下一次 UpdateOnce 会从 0 重新计。
                sequence++;
                slot.CauseRequestId = queue.CauseRequestId;
                slot.Sequence = sequence;
                slot.EffectId = binding.EffectId;
                slot.Phase = queue.Phase;
                slot.UpdateReason = queue.UpdateReason;
                slot.RemoveReason = queue.RemoveReason;
                slot.InstanceId = queue.Instance.InstanceId;
                slot.DefinitionId = queue.Instance.DefinitionId;
                slot.TargetStableId = queue.Instance.TargetStableId;
                slot.SourceStableId = queue.Instance.SourceStableId;
                slot.OldStackCount = queue.OldStackCount;
                // 调用方传 0 表示“沿用实例当前层数”，不是真的把层数写成 0。
                slot.StackCount = queue.StackCount == 0 ? queue.Instance.StackCount : queue.StackCount;
                slot.OldRemain = queue.OldRemain;
                slot.Remain = queue.Remain == 0 ? queue.Instance.SharedRemain : queue.Remain;
                slot.SignalRequestId = queue.SignalRequestId;
                slot.SignalPayloadOffset = queue.SignalPayloadOffset;
                slot.SignalPayloadLength = queue.SignalPayloadLength;
                slot.TriggerOrdinal = queue.Phase == BuffEffectPhase.Trigger ? queue.TriggerOrdinal : -1;
                slot.EffectOrdinal = index;
                slot.BindingIndex = start + index;
                slot.PayloadVersion = binding.Version;
                slot.PayloadOffset = binding.PayloadOffset;
                slot.PayloadLength = binding.PayloadLength;
                slot.Handled = 0;
                var routeStart = SpellDebug.Clock();
                BuffEffectDispatchRoutes.Route(entityManager.World, baseIndex + index, binding.EffectId);
                routeTicks += SpellDebug.Clock() - routeStart;
            }

            if (session)
            {
                _effects = effects;
                _enqueueSequence = sequence;
            }
            else
            {
                state.EffectSequence = sequence;
                entityManager.SetComponentData(singleton, state);
            }

            var writeTicks = SpellDebug.Clock() - writeStart - routeTicks;
            SpellDebug.StructureQueueWrite += writeTicks;
            SpellDebug.StructureRoute += routeTicks;
            SpellDebug.StructureEnqueue += writeTicks + routeTicks;
        }

        /// <summary>在已排序的单位表里按实例 ID 查找。</summary>
        /// <returns>找到时为 true。</returns>
        private bool TryFindInstance(
            EntityManager entityManager,
            long instanceId,
            bool requireAlive,
            out Entity entity,
            out int index)
        {
            for (var unitIndex = 0; unitIndex < _units.Length; unitIndex++)
            {
                var candidate = _units[unitIndex].Entity;
                var instances =
                    entityManager.GetBuffer<BuffInstanceElement>(candidate);
                for (var instanceIndex = 0; instanceIndex < instances.Length; instanceIndex++)
                {
                    var instance = instances[instanceIndex];
                    if (instance.InstanceId != instanceId) continue;

                    if (requireAlive && instance.Alive == 0) continue;

                    entity = candidate;
                    index = instanceIndex;
                    return true;
                }
            }

            entity = Entity.Null;
            index = -1;
            return false;
        }

        /// <summary>在已排序的单位表里二分查找稳定 ID。</summary>
        /// <returns>单位下标。不存在时为 -1。</returns>
        private int IndexOf(ulong stableId)
        {
            var low = 0;
            var high = _units.Length - 1;
            while (low <= high)
            {
                var middle = low + ((high - low) >> 1);
                var value = _units[middle].StableId;
                if (value == stableId) return middle;

                if (value < stableId)
                    low = middle + 1;
                else
                    high = middle - 1;
            }

            return -1;
        }

        /// <summary>删除指定实例授予的 Tag 贡献，固有 Tag 保留。</summary>
        private static void RemoveContributions(EntityManager entityManager, Entity entity, long instanceId)
        {
            var tags =
                entityManager.GetBuffer<GameplayTagContribution>(entity);
            for (var index = tags.Length - 1; index >= 0; index--)
            {
                var tag = tags[index];
                if (tag.SourceKind == GameplayTagSourceKind.Buff && tag.SourceId == instanceId)
                {
                    SpellDebug.Report(new SpellDebugNotice
                    {
                        Step = SpellDebugStep.TagRemoved,
                        InstanceId = instanceId,
                        TargetId = entityManager.HasComponent<SpellStableId>(entity)
                            ? entityManager.GetComponentData<SpellStableId>(entity).Value
                            : 0,
                        TagId = tag.Tag.Value,
                        Reason = (byte)GameplayTagSourceKind.Buff
                    });
                    tags.RemoveAtSwapBack(index);
                }
            }
        }

        /// <summary>按 All、Any 或 NotAny 判断单位 Tag。未设置的查询要求列出的 Tag 全部命中。</summary>
        /// <returns>条件成立时为 true。</returns>
        private static bool TagsMatch(
            EntityManager entityManager,
            Entity entity,
            BlobAssetReference<TagCatalogBlob> tags,
            BlobAssetReference<BuffCatalogBlob> catalog,
            BuffTagQuery query,
            int start,
            int count)
        {
            if (query == BuffTagQuery.Any)
            {
                // 任一列出的 Tag 命中即可。
                for (var index = 0; index < count; index++)
                    if (HasContribution(entityManager, entity, tags, catalog.Value.Tags[start + index]))
                        return true;

                return false;
            }

            if (query == BuffTagQuery.NotAny)
            {
                // 列出的 Tag 一个都不能命中。
                for (var index = 0; index < count; index++)
                    if (HasContribution(entityManager, entity, tags, catalog.Value.Tags[start + index]))
                        return false;

                return true;
            }

            for (var index = 0; index < count; index++)
                // All，以及未设置的查询：列出的 Tag 必须全部命中。
                if (!HasContribution(entityManager, entity, tags, catalog.Value.Tags[start + index]))
                    return false;

            return true;
        }

        /// <summary>单位当前贡献是否覆盖查询 Tag，包含父级。</summary>
        /// <returns>命中时为 true。</returns>
        private static bool HasContribution(
            EntityManager entityManager,
            Entity entity,
            BlobAssetReference<TagCatalogBlob> catalog,
            TagId query)
        {
            var tags =
                entityManager.GetBuffer<GameplayTagContribution>(entity);
            for (var index = 0; index < tags.Length; index++)
                if (TagCatalog.Covers(catalog, tags[index].Tag, query))
                    return true;

            return false;
        }

        /// <summary>把事件记到单位上，供本 tick 末尾的消费者读取。</summary>
        private static void AddEvent(EntityManager entityManager, Entity entity, in BuffResolvedEvent value)
        {
            var start = SpellDebug.Clock();
            ref var events = ref ResolvedEvents(entityManager, entity);
            ref var slot = ref RequestSlots.Reserve(ref events);
            slot = value;
            SpellDebug.Report(SpellDebugNoticeOf(value));
            var elapsed = SpellDebug.Clock() - start;
            SpellDebug.StructureEvent += elapsed;
            SpellDebug.StructureEnqueue += elapsed;
        }

        /// <summary>目标单位不存在时，把事件记到目录实体上。</summary>
        private static void AddWorldEvent(EntityManager entityManager, Entity singleton, in BuffResolvedEvent value)
        {
            var start = SpellDebug.Clock();
            ref var events = ref ResolvedEvents(entityManager, singleton);
            ref var slot = ref RequestSlots.Reserve(ref events);
            slot = value;
            SpellDebug.Report(SpellDebugNoticeOf(value));
            var elapsed = SpellDebug.Clock() - start;
            SpellDebug.StructureEvent += elapsed;
            SpellDebug.StructureEnqueue += elapsed;
        }

        private static Entity _resolvedEntity;
        private static ulong _resolvedWorld;
        private static int _resolvedVersion;
        private static DynamicBuffer<BuffResolvedEvent> _resolvedEvents;

        /// <summary>连续写到同一个单位时复用事件缓冲。结构变化后重新取。</summary>
        private static ref DynamicBuffer<BuffResolvedEvent> ResolvedEvents(EntityManager entityManager, Entity entity)
        {
            var world = entityManager.World.SequenceNumber;
            var version = entityManager.EntityOrderVersion;
            if (entity != _resolvedEntity || world != _resolvedWorld || version != _resolvedVersion)
            {
                _resolvedEvents = entityManager.GetBuffer<BuffResolvedEvent>(entity);
                _resolvedEntity = entity;
                _resolvedWorld = world;
                _resolvedVersion = version;
            }

            return ref _resolvedEvents;
        }

        private static SpellDebugNotice SpellDebugNoticeOf(in BuffResolvedEvent value)
        {
            var step = SpellDebugStep.BuffUpdated;
            if (value.Kind == BuffResolvedEventKind.CreateApplied)
                step = SpellDebugStep.BuffApplied;
            else if (value.Kind == BuffResolvedEventKind.CreateRejected)
                step = SpellDebugStep.BuffRejected;
            else if (value.Kind == BuffResolvedEventKind.Triggered)
                step = SpellDebugStep.BuffTriggered;
            else if (value.Kind == BuffResolvedEventKind.RemoveApplied)
                step = SpellDebugStep.BuffRemoved;
            else if (value.Kind == BuffResolvedEventKind.RemoveRejected)
                step = SpellDebugStep.BuffRemoveRejected;
            return new SpellDebugNotice
            {
                Step = step,
                DefinitionId = value.DefinitionId.Value,
                InstanceId = value.InstanceId,
                OwnerId = value.SourceStableId,
                TargetId = value.TargetStableId,
                Count = value.NewStack,
                Reason = value.Kind == BuffResolvedEventKind.RemoveApplied
                    || value.Kind == BuffResolvedEventKind.RemoveRejected
                    ? (byte)value.RemoveReason
                    : (byte)value.UpdateReason
            };
        }
    }

    /// <summary>把一条结构变化转换成效果请求所需的快照。</summary>
    internal struct BuffEffectQueue
    {
        /// <summary>引起效果的请求。</summary>
        public ulong CauseRequestId;

        /// <summary>效果阶段。</summary>
        public BuffEffectPhase Phase;

        /// <summary>更新原因。</summary>
        public BuffUpdateReason UpdateReason;

        /// <summary>结束原因。</summary>
        public BuffRemoveReason RemoveReason;

        /// <summary>实例快照。</summary>
        public BuffInstanceElement Instance;

        /// <summary>变化前层数。</summary>
        public int OldStackCount;

        /// <summary>变化后层数。0 表示使用实例快照。</summary>
        public int StackCount;

        /// <summary>变化前剩余步数。</summary>
        public int OldRemain;

        /// <summary>变化后剩余步数。0 表示使用实例快照。</summary>
        public int Remain;

        /// <summary>信号请求。</summary>
        public ulong SignalRequestId;

        /// <summary>信号载荷起点。</summary>
        public int SignalPayloadOffset;

        /// <summary>信号载荷字节数。</summary>
        public int SignalPayloadLength;

        /// <summary>触发器序号。不是触发效果时由入队逻辑写成 -1。</summary>
        public int TriggerOrdinal;
    }
}