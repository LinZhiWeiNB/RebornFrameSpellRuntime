using System;
using FixedMathSharp;
using Unity.Collections;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>单位进出模拟的单例。阵亡请求和创建用的公用列表都挂在这里。</summary>
    internal struct UnitLifecycleSingleton : IComponentData
    {
    }

    /// <summary>一次尚未回收的阵亡。只记录稳定 ID，不记录死因。</summary>
    internal struct PendingUnitDeath : IBufferElementData
    {
        /// <summary>阵亡单位的稳定 ID。</summary>
        public ulong StableId;
    }

    /// <summary>
    ///     一次尚未落地的创建。变长的属性、Buff 和 Tag 写在单例上的公用列表里，这里只留区间。
    /// </summary>
    public struct UnitCreateData : IBufferElementData
    {
        /// <summary>调用方已经建好的单位实体。运行时不另建实体。</summary>
        public Entity Entity;

        /// <summary>单位稳定 ID。</summary>
        public ulong StableId;

        /// <summary>位置。超出世界的坐标在落地时夹到边界上。</summary>
        public Vector3d Position;

        /// <summary>朝向。</summary>
        public Vector3d Facing;

        /// <summary>包围盒半径。立方体三边都是这个半径的两倍，不能为负。</summary>
        public Fixed64 Radius;

        /// <summary>属性在公用列表中的起点。</summary>
        public int AttributeIndex;

        /// <summary>属性数量。0 表示没有初始属性。</summary>
        public int AttributeCount;

        /// <summary>初始 Buff 在公用列表中的起点。</summary>
        public int BuffIndex;

        /// <summary>初始 Buff 数量。0 表示没有初始 Buff。</summary>
        public int BuffCount;

        /// <summary>初始 Tag 在公用列表中的起点。</summary>
        public int TagIndex;

        /// <summary>初始 Tag 数量。0 表示没有初始 Tag。</summary>
        public int TagCount;
    }

    /// <summary>公用属性列表中的一条初始值。</summary>
    public struct UnitCreateAttribute : IBufferElementData
    {
        /// <summary>属性标识。</summary>
        public AttributeId Id;

        /// <summary>数值和标记的初始值，或资源的初始当前值。</summary>
        public long Raw;

        /// <summary>为 true 时用 <see cref="Max" /> 作为资源最大值。</summary>
        public bool HasMax;

        /// <summary>资源最大值。</summary>
        public long Max;
    }

    /// <summary>公用 Buff 列表中的一条初始 Buff。</summary>
    public struct UnitCreateBuff : IBufferElementData
    {
        /// <summary>Buff 定义。</summary>
        public BuffId Id;

        /// <summary>来源稳定 ID。0 表示没有来源单位。</summary>
        public ulong SourceStableId;
    }

    /// <summary>公用 Tag 列表中的一条初始 Tag。只接受固有 Tag 和施法标记 Tag。</summary>
    public struct UnitCreateTag : IBufferElementData
    {
        /// <summary>Tag。</summary>
        public TagId Id;

        /// <summary>固有或施法标记。</summary>
        public GameplayTagSourceKind SourceKind;

        /// <summary>施法标记。固有 Tag 为 0。</summary>
        public long SourceId;
    }

    /// <summary>
    ///     指定单位阵亡。运行时不判断死因，也不卸载单位资源。
    /// </summary>
    public static class UnitAccess
    {
        /// <summary>
        ///     在 World 中创建阵亡请求的单例。
        /// </summary>
        /// <param name="entityManager">目标 World 的实体管理器。</param>
        /// <returns>承载阵亡请求的实体。</returns>
        /// <exception cref="InvalidOperationException">World 中已经存在单位生命周期单例。</exception>
        internal static Entity CreateSingleton(EntityManager entityManager)
        {
            using var query =
                entityManager.CreateEntityQuery(ComponentType.ReadOnly<UnitLifecycleSingleton>());
            if (!query.IsEmptyIgnoreFilter) throw new InvalidOperationException("当前 World 已经存在单位生命周期。");

            var entity = entityManager.CreateEntity();
            entityManager.AddComponent<UnitLifecycleSingleton>(entity);
            entityManager.AddBuffer<PendingUnitDeath>(entity);
            entityManager.AddBuffer<UnitCreateData>(entity);
            entityManager.AddBuffer<UnitCreateAttribute>(entity);
            entityManager.AddBuffer<UnitCreateBuff>(entity);
            entityManager.AddBuffer<UnitCreateTag>(entity);
            return entity;
        }

        /// <summary>
        ///     开始一次阵亡判断。这一轮共用单例缓冲，并用集合代替逐条扫描查重。
        /// </summary>
        /// <param name="entityManager">单位所在 World。</param>
        public static void BeginDeathBatch(EntityManager entityManager)
        {
            UnitDeathBatch.Begin(entityManager);
        }

        /// <summary>结束阵亡判断批次。</summary>
        public static void EndDeathBatch()
        {
            UnitDeathBatch.End();
        }

        /// <summary>
        ///     指定一个单位阵亡。不立即改动单位。
        ///     判断窗口里的调用会在同一次 Tick 随后的回收中执行；回收开始之后的调用留到下一次 Tick。
        ///     重复指定同一次尚未回收的阵亡仍然成功。
        /// </summary>
        /// <param name="entityManager">单位所在 World 的实体管理器。</param>
        /// <param name="stableId">单位稳定 ID。</param>
        /// <returns>单位当前在模拟中，或已经排进尚未执行的回收时为 true。</returns>
        public static bool TryDeclareDead(EntityManager entityManager, ulong stableId)
        {
            if (stableId == 0) return false;

            if (UnitDeathBatch.IsActive(entityManager))
                return UnitDeathBatch.Declare(entityManager, stableId);

            if (!TryGetSingleton(entityManager, out var singleton)) return false;

            if (!BuffEffectSystems.TryFindStableId(entityManager, stableId, out _)) return false;

            var pending = entityManager.GetBuffer<PendingUnitDeath>(singleton);
            var scanStart = SpellDebug.Clock();
            for (var index = 0; index < pending.Length; index++)
                if (pending[index].StableId == stableId)
                {
                    SpellDebug.Accumulate(ref SpellDebug.DeathScan, scanStart);
                    return true;
                }

            SpellDebug.Accumulate(ref SpellDebug.DeathScan, scanStart);
            var writeStart = SpellDebug.Clock();
            pending.Add(new PendingUnitDeath { StableId = stableId });
            SpellDebug.Accumulate(ref SpellDebug.DeathWrite, writeStart);
            return true;
        }

        /// <summary>取创建请求共用的属性列表。往里追加后，把起点和数量写进 <see cref="UnitCreateData" />。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="attributes">公用属性列表。</param>
        /// <returns>生命周期单例存在时为 true。</returns>
        public static bool TryGetCreateAttributes(
            EntityManager entityManager,
            out DynamicBuffer<UnitCreateAttribute> attributes)
        {
            return TryGetBuffer(entityManager, out attributes);
        }

        /// <summary>取创建请求共用的 Buff 列表。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="buffs">公用 Buff 列表。</param>
        /// <returns>生命周期单例存在时为 true。</returns>
        public static bool TryGetCreateBuffs(
            EntityManager entityManager,
            out DynamicBuffer<UnitCreateBuff> buffs)
        {
            return TryGetBuffer(entityManager, out buffs);
        }

        /// <summary>取创建请求共用的 Tag 列表。</summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="tags">公用 Tag 列表。</param>
        /// <returns>生命周期单例存在时为 true。</returns>
        public static bool TryGetCreateTags(
            EntityManager entityManager,
            out DynamicBuffer<UnitCreateTag> tags)
        {
            return TryGetBuffer(entityManager, out tags);
        }

        /// <summary>
        ///     提交一次创建。不立即改动单位。
        ///     这一帧的移动结束之后、施法开始之前落地，所以同一帧可以接着施法。
        ///     属性、Buff 和 Tag 先写入公用列表，请求只保存各自的起点和数量。
        /// </summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="unit">完整的单位数据。区间必须落在当前公用列表里。</param>
        /// <returns>请求入队，或同一个稳定 ID 已经在排队时为 true。</returns>
        public static bool TryRequestCreate(EntityManager entityManager, in UnitCreateData unit)
        {
            if (unit.StableId == 0 || unit.Radius < Fixed64.Zero || !entityManager.Exists(unit.Entity))
                return false;

            if (entityManager.HasComponent<SpellStableId>(unit.Entity)
                || SpellStableIdIndex.Contains(entityManager, unit.StableId))
                return false;

            if (!TryGetSingleton(entityManager, out var singleton)) return false;

            if (!AttributesValid(
                    entityManager.GetBuffer<UnitCreateAttribute>(singleton),
                    unit.AttributeIndex,
                    unit.AttributeCount))
                return false;

            if (!BuffsValid(
                    entityManager.GetBuffer<UnitCreateBuff>(singleton),
                    unit.BuffIndex,
                    unit.BuffCount))
                return false;

            if (!TagsValid(
                    entityManager.GetBuffer<UnitCreateTag>(singleton),
                    unit.TagIndex,
                    unit.TagCount))
                return false;

            var pending = entityManager.GetBuffer<UnitCreateData>(singleton);
            for (var index = 0; index < pending.Length; index++)
                if (pending[index].StableId == unit.StableId)
                    return true;

            pending.Add(unit);
            return true;
        }

        /// <summary>把已经复制出来的初始属性、Tag 和 Buff 写到刚进场的单位上。Buff 进入本帧的 Buff 创建队列。</summary>
        internal static void ApplyAdmitted(
            EntityManager entityManager,
            in UnitCreateData request,
            NativeArray<UnitCreateAttribute> attributes,
            NativeArray<UnitCreateBuff> buffs,
            NativeArray<UnitCreateTag> tags)
        {
            if (TrySlice(attributes, request.AttributeIndex, request.AttributeCount, out var attributeSlice))
                AttributeAccess.ApplyInitials(entityManager, request.Entity, attributeSlice);

            if (TrySlice(tags, request.TagIndex, request.TagCount, out var tagSlice))
            {
                for (var index = 0; index < tagSlice.Length; index++)
                {
                    var tag = tagSlice[index];
                    if (tag.SourceKind == GameplayTagSourceKind.Intrinsic)
                        BuffAccess.TryAddIntrinsicTag(entityManager, request.Entity, tag.Id);
                    else if (tag.SourceKind == GameplayTagSourceKind.SpellCast)
                        BuffAccess.TryAddCastTag(entityManager, request.Entity, tag.Id, tag.SourceId);
                }
            }

            if (!TrySlice(buffs, request.BuffIndex, request.BuffCount, out var buffSlice)) return;

            for (var index = 0; index < buffSlice.Length; index++)
            {
                var buff = buffSlice[index];
                BuffAccess.TryCreate(entityManager, buff.Id, request.StableId, buff.SourceStableId);
            }
        }

        private static bool TryGetBuffer<T>(EntityManager entityManager, out DynamicBuffer<T> buffer)
            where T : unmanaged, IBufferElementData
        {
            if (!TryGetSingleton(entityManager, out var singleton))
            {
                buffer = default;
                return false;
            }

            buffer = entityManager.GetBuffer<T>(singleton);
            return true;
        }

        private static bool AttributesValid(DynamicBuffer<UnitCreateAttribute> items, int index, int count)
        {
            if (!RangeValid(items.Length, index, count)) return false;

            for (var offset = 0; offset < count; offset++)
                if (items[index + offset].Id.Value == 0)
                    return false;

            return true;
        }

        private static bool BuffsValid(DynamicBuffer<UnitCreateBuff> items, int index, int count)
        {
            if (!RangeValid(items.Length, index, count)) return false;

            for (var offset = 0; offset < count; offset++)
                if (items[index + offset].Id.Value == 0)
                    return false;

            return true;
        }

        private static bool TagsValid(DynamicBuffer<UnitCreateTag> items, int index, int count)
        {
            if (!RangeValid(items.Length, index, count)) return false;

            for (var offset = 0; offset < count; offset++)
            {
                var tag = items[index + offset];
                if (tag.Id.Value == 0) return false;

                if (tag.SourceKind == GameplayTagSourceKind.Intrinsic)
                {
                    if (tag.SourceId != 0) return false;
                    continue;
                }

                if (tag.SourceKind != GameplayTagSourceKind.SpellCast || tag.SourceId <= 0) return false;
            }

            return true;
        }

        private static bool RangeValid(int length, int index, int count)
        {
            if (count == 0) return true;

            return index >= 0
                   && count > 0
                   && (uint)index <= (uint)length
                   && (uint)count <= (uint)(length - index);
        }

        private static bool TrySlice<T>(NativeArray<T> source, int index, int count, out NativeArray<T> slice)
            where T : unmanaged
        {
            slice = default;
            if (!RangeValid(source.Length, index, count)) return false;
            if (count == 0) return true;

            slice = source.GetSubArray(index, count);
            return true;
        }

        private static bool TryGetSingleton(EntityManager entityManager, out Entity entity)
        {
            var start = SpellDebug.Clock();
            using var query =
                entityManager.CreateEntityQuery(ComponentType.ReadOnly<UnitLifecycleSingleton>());
            if (query.CalculateEntityCount() != 1)
            {
                entity = Entity.Null;
                SpellDebug.Accumulate(ref SpellDebug.DeathQuery, start);
                return false;
            }

            entity = query.GetSingletonEntity();
            SpellDebug.Accumulate(ref SpellDebug.DeathQuery, start);
            return true;
        }
    }

    /// <summary>一次阵亡判断共用缓冲和查重集合。</summary>
    internal static class UnitDeathBatch
    {
        private static int _depth;
        private static ulong _world;
        private static Entity _singleton;
        private static int _version;
        private static DynamicBuffer<PendingUnitDeath> _pending;
        private static NativeHashSet<ulong> _known;

        /// <summary>取一次单例，并把已经排上的阵亡放进集合。</summary>
        public static void Begin(EntityManager entityManager)
        {
            if (_depth > 0)
            {
                if (entityManager.World.SequenceNumber != _world)
                    throw new InvalidOperationException("阵亡批次不能跨 World 嵌套。");

                _depth++;
                return;
            }

            if (!TryGetSingleton(entityManager, out var singleton)) return;

            _singleton = singleton;
            _world = entityManager.World.SequenceNumber;
            Bind(entityManager, seed: true);
            _depth = 1;
        }

        /// <summary>释放查重集合。</summary>
        public static void End()
        {
            if (_depth == 0) return;

            _depth--;
            if (_depth > 0) return;

            if (_known.IsCreated) _known.Dispose();

            _pending = default;
            _singleton = Entity.Null;
        }

        /// <summary>当前 World 正在阵亡批次里。</summary>
        public static bool IsActive(EntityManager entityManager)
        {
            return _depth > 0 && entityManager.World.SequenceNumber == _world && _known.IsCreated;
        }

        /// <summary>登记一次阵亡。重复登记仍然成功。</summary>
        public static bool Declare(EntityManager entityManager, ulong stableId)
        {
            if (!BuffEffectSystems.TryFindStableId(entityManager, stableId, out _)) return false;

            if (entityManager.EntityOrderVersion != _version) Bind(entityManager, seed: true);

            var scanStart = SpellDebug.Clock();
            var seen = _known.Contains(stableId);
            SpellDebug.Accumulate(ref SpellDebug.DeathScan, scanStart);
            if (seen) return true;

            var writeStart = SpellDebug.Clock();
            ref var slot = ref RequestSlots.Reserve(ref _pending);
            slot.StableId = stableId;
            SpellDebug.Accumulate(ref SpellDebug.DeathWrite, writeStart);
            _known.Add(stableId);
            return true;
        }

        private static bool TryGetSingleton(EntityManager entityManager, out Entity entity)
        {
            var start = SpellDebug.Clock();
            using var query =
                entityManager.CreateEntityQuery(ComponentType.ReadOnly<UnitLifecycleSingleton>());
            if (query.CalculateEntityCount() != 1)
            {
                entity = Entity.Null;
                SpellDebug.Accumulate(ref SpellDebug.DeathQuery, start);
                return false;
            }

            entity = query.GetSingletonEntity();
            SpellDebug.Accumulate(ref SpellDebug.DeathQuery, start);
            return true;
        }

        private static void Bind(EntityManager entityManager, bool seed)
        {
            _pending = entityManager.GetBuffer<PendingUnitDeath>(_singleton);
            _version = entityManager.EntityOrderVersion;
            if (_known.IsCreated) _known.Dispose();

            var capacity = _pending.Length * 2;
            if (capacity < 64) capacity = 64;

            _known = new NativeHashSet<ulong>(capacity, Allocator.Temp);
            if (!seed) return;

            var scanStart = SpellDebug.Clock();
            for (var index = 0; index < _pending.Length; index++)
                _known.Add(_pending[index].StableId);

            SpellDebug.Accumulate(ref SpellDebug.DeathScan, scanStart);
        }
    }
}
