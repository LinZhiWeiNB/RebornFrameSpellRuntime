using System;
using Unity.Collections;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     按 World 维护稳定 ID 到实体的字典。
    ///     <see cref="EntityManager.GetComponentOrderVersion{T}" /> 没变就直接查找；
    ///     单位进出会推动版本号，下一次查找再按块重建。
    ///     初始化登记和回收摘除会就地改表，避免每次进出都重建。
    /// </summary>
    [DisableAutoCreation]
    internal partial struct SpellStableIdIndexSystem : ISystem
    {
        public NativeHashMap<ulong, Entity> Map;
        public int OrderVersion;
        public byte HasVersion;

        /// <summary>分配这场 World 的字典。</summary>
        /// <param name="state">系统状态。</param>
        public void OnCreate(ref SystemState state)
        {
            Map = new NativeHashMap<ulong, Entity>(64, Allocator.Persistent);
        }

        /// <summary>释放字典。</summary>
        /// <param name="state">系统状态。</param>
        public void OnDestroy(ref SystemState state)
        {
            if (Map.IsCreated) Map.Dispose();
        }
    }

    /// <summary>稳定 ID 字典的查找、登记和重建。</summary>
    internal static class SpellStableIdIndex
    {
        static int _generation;
        static int _lookupDepth;
        static ulong _lookupWorld;
        static int _lookupGeneration;
        static NativeHashMap<ulong, Entity> _lookupMap;
        static byte _lookupReady;

        /// <summary>
        ///     打开一次查找。这一段里字典没被登记或摘除改过时，直接用已经打开的表。
        /// </summary>
        /// <param name="entityManager">目标 World 的实体管理器。</param>
        public static void BeginLookup(EntityManager entityManager)
        {
            _lookupDepth++;
            if (_lookupDepth != 1) return;

            _lookupWorld = entityManager.World.SequenceNumber;
            ref var index = ref Resolve(entityManager);
            Ensure(entityManager, ref index);
            _lookupMap = index.Map;
            _lookupGeneration = _generation;
            _lookupReady = 1;
        }

        /// <summary>结束一次查找。嵌套的开始和结束按层数配对。</summary>
        public static void EndLookup()
        {
            if (_lookupDepth == 0) return;

            _lookupDepth--;
            if (_lookupDepth == 0) _lookupReady = 0;
        }

        /// <summary>
        ///     按稳定 ID 取实体。0 视为不存在。
        /// </summary>
        /// <param name="entityManager">目标 World 的实体管理器。</param>
        /// <param name="stableId">单位稳定 ID。</param>
        /// <param name="entity">找到的实体。</param>
        /// <returns>找到时为 true。</returns>
        public static bool TryGet(EntityManager entityManager, ulong stableId, out Entity entity)
        {
            if (stableId == 0)
            {
                entity = Entity.Null;
                return false;
            }

            SpellDebug.StableIdCalls++;
            if (_lookupReady != 0
                && _lookupGeneration == _generation
                && entityManager.World.SequenceNumber == _lookupWorld)
            {
                var openStart = SpellDebug.Clock();
                var openFound = _lookupMap.TryGetValue(stableId, out entity);
                SpellDebug.StableIdScan += SpellDebug.Clock() - openStart;
                return openFound;
            }

            ref var index = ref Resolve(entityManager);
            Ensure(entityManager, ref index);
            if (_lookupDepth > 0 && entityManager.World.SequenceNumber == _lookupWorld)
            {
                _lookupMap = index.Map;
                _lookupGeneration = _generation;
                _lookupReady = 1;
            }

            var lookupStart = SpellDebug.Clock();
            var found = index.Map.TryGetValue(stableId, out entity);
            SpellDebug.StableIdScan += SpellDebug.Clock() - lookupStart;
            return found;
        }

        /// <summary>字典里是否已有这个稳定 ID。会先把表补到当前单位集合。</summary>
        /// <param name="entityManager">目标 World 的实体管理器。</param>
        /// <param name="stableId">单位稳定 ID。</param>
        /// <returns>已有时为 true。</returns>
        public static bool Contains(EntityManager entityManager, ulong stableId)
        {
            ref var index = ref Resolve(entityManager);
            Ensure(entityManager, ref index);
            return index.Map.ContainsKey(stableId);
        }

        /// <summary>
        ///     单位刚挂上稳定 ID 之后写入字典，并记下当前版本，避免下一次查找整表重建。
        /// </summary>
        /// <param name="entityManager">目标 World 的实体管理器。</param>
        /// <param name="stableId">刚登记的稳定 ID。</param>
        /// <param name="entity">对应实体。</param>
        public static void Remember(EntityManager entityManager, ulong stableId, Entity entity)
        {
            ref var index = ref Resolve(entityManager);
            if (index.HasVersion == 0)
            {
                Ensure(entityManager, ref index);
                return;
            }

            if (!index.Map.ContainsKey(stableId)) index.Map.Add(stableId, entity);

            index.OrderVersion = entityManager.GetComponentOrderVersion<SpellStableId>();
            _generation++;
        }

        /// <summary>
        ///     单位卸下稳定 ID 之后从字典摘掉，并记下当前版本。
        /// </summary>
        /// <param name="entityManager">目标 World 的实体管理器。</param>
        /// <param name="stableId">刚卸下的稳定 ID。</param>
        public static void Forget(EntityManager entityManager, ulong stableId)
        {
            ref var index = ref Resolve(entityManager);
            if (index.HasVersion == 0)
            {
                Ensure(entityManager, ref index);
                return;
            }

            index.Map.Remove(stableId);
            index.OrderVersion = entityManager.GetComponentOrderVersion<SpellStableId>();
            _generation++;
        }

        /// <summary>
        ///     让字典跟上当前的单位集合。版本没变就直接返回，变了才整表重建一次。
        /// </summary>
        /// <param name="entityManager">目标 World 的实体管理器。</param>
        public static void Synchronize(EntityManager entityManager)
        {
            ref var index = ref Resolve(entityManager);
            Ensure(entityManager, ref index);
        }

        /// <summary>把当前字典抄进生命周期用的单位表。调用方负责排序。</summary>
        /// <param name="entityManager">目标 World 的实体管理器。</param>
        /// <param name="units">接收单位的列表，会先清空。</param>
        public static void CopyUnits(EntityManager entityManager, NativeList<BuffUnitRef> units)
        {
            ref var index = ref Resolve(entityManager);
            Ensure(entityManager, ref index);
            units.Clear();
            foreach (var pair in index.Map)
                units.Add(new BuffUnitRef { StableId = pair.Key, Entity = pair.Value });
        }

        private static void Ensure(EntityManager entityManager, ref SpellStableIdIndexSystem index)
        {
            var version = entityManager.GetComponentOrderVersion<SpellStableId>();
            if (index.HasVersion != 0 && index.OrderVersion == version) return;

            Rebuild(entityManager, ref index, version);
        }

        private static void Rebuild(EntityManager entityManager, ref SpellStableIdIndexSystem index, int version)
        {
            var queryStart = SpellDebug.Clock();
            using var query =
                entityManager.CreateEntityQuery(ComponentType.ReadOnly<SpellStableId>());
            using var chunks = query.ToArchetypeChunkArray(Allocator.Temp);
            var entityType = entityManager.GetEntityTypeHandle();
            var idType = entityManager.GetComponentTypeHandle<SpellStableId>(true);
            var count = query.CalculateEntityCount();
            SpellDebug.StableIdQuery += SpellDebug.Clock() - queryStart;

            var fillStart = SpellDebug.Clock();
            index.Map.Clear();
            if (index.Map.Capacity < count) index.Map.Capacity = count;

            for (var chunkIndex = 0; chunkIndex < chunks.Length; chunkIndex++)
            {
                var entities = chunks[chunkIndex].GetNativeArray(entityType);
                var ids = chunks[chunkIndex].GetNativeArray(ref idType);
                for (var indexInChunk = 0; indexInChunk < entities.Length; indexInChunk++)
                {
                    var stableId = ids[indexInChunk].Value;
                    if (stableId == 0)
                        throw new InvalidOperationException("Buff 单位的稳定 ID 不能为 0。");

                    if (!index.Map.TryAdd(stableId, entities[indexInChunk]))
                        throw new InvalidOperationException($"稳定 ID {stableId} 重复。");
                }
            }

            index.OrderVersion = version;
            index.HasVersion = 1;
            _generation++;
            SpellDebug.StableIdCopy += SpellDebug.Clock() - fillStart;
        }

        private static ref SpellStableIdIndexSystem Resolve(EntityManager entityManager)
        {
            var world = entityManager.World;
            var handle = world.GetExistingSystem<SpellStableIdIndexSystem>();
            if (handle == SystemHandle.Null)
                handle = world.GetOrCreateSystem<SpellStableIdIndexSystem>();

            return ref world.Unmanaged.GetUnsafeSystemRef<SpellStableIdIndexSystem>(handle);
        }
    }

    /// <summary>
    ///     创建系统都跑完之后再对齐一次字典。本帧没有单位进出时直接返回。
    /// </summary>
    [DisableAutoCreation]
    [UpdateInGroup(typeof(BuffEventConsumerSystemGroup), OrderLast = true)]
    internal partial struct SpellStableIdIndexSyncSystem : ISystem
    {
        /// <summary>按当前组件顺序版本决定要不要重建字典。</summary>
        /// <param name="state">系统状态。</param>
        public void OnUpdate(ref SystemState state)
        {
            SpellStableIdIndex.Synchronize(state.EntityManager);
        }
    }
}
