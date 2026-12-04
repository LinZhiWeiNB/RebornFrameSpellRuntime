using System;
using Unity.Collections;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>单位进出模拟的单例。阵亡请求挂在这里，直到回收系统取走。</summary>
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
