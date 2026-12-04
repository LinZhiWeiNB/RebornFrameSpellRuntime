using System;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     一个阶段里共用目录实体上的 Buff 命令缓冲和本地请求序号。
    ///     结构变化之后再取一次缓冲。序号到阶段结束写回一次。
    /// </summary>
    internal static class BuffCommandBatch
    {
        private static int _depth;
        private static ulong _world;
        private static Entity _singleton;
        private static int _version;
        private static ulong _lastId;
        private static bool _idDirty;
        private static int _createCapacity;
        private static int _destroyCapacity;
        private static int _iterateCapacity;
        private static int _signalCapacity;
        private static int _signalByteCapacity;
        private static int _stackCapacity;
        private static int _refreshCapacity;
        private static int _summonCapacity;
        private static DynamicBuffer<PendingBuffCreateRequest> _creates;
        private static DynamicBuffer<PendingBuffDestroyRequest> _destroys;
        private static DynamicBuffer<PendingBuffIterateRequest> _iterates;
        private static DynamicBuffer<PendingBuffSignalRequest> _signals;
        private static DynamicBuffer<PendingBuffSignalByte> _signalBytes;
        private static DynamicBuffer<PendingBuffStackRequest> _stacks;
        private static DynamicBuffer<PendingBuffRefreshRequest> _refreshes;
        private static DynamicBuffer<BuffSummonRequest> _summons;

        /// <summary>这一阶段的命令都写进同一份缓冲。</summary>
        /// <param name="entityManager">目录所在 World。</param>
        public static void Begin(EntityManager entityManager)
        {
            if (_depth > 0)
            {
                if (entityManager.World.SequenceNumber != _world)
                    throw new InvalidOperationException("Buff 命令批次不能跨 World 嵌套。");

                _depth++;
                return;
            }

            var start = SpellDebug.Clock();
            using var query =
                entityManager.CreateEntityQuery(ComponentType.ReadOnly<BuffCatalogReference>());
            if (query.CalculateEntityCount() != 1)
            {
                SpellDebug.Accumulate(ref SpellDebug.BuffCommandQuery, start);
                return;
            }

            _singleton = query.GetSingletonEntity();
            SpellDebug.Accumulate(ref SpellDebug.BuffCommandQuery, start);
            var idStart = SpellDebug.Clock();
            _lastId = entityManager.GetComponentData<BuffSimulationState>(_singleton).LastRequestId;
            SpellDebug.Accumulate(ref SpellDebug.BuffCommandId, idStart);
            _idDirty = false;
            _world = entityManager.World.SequenceNumber;
            _depth = 1;
            Bind(entityManager);
        }

        /// <summary>把本地序号写回。内层批次结束时不写。</summary>
        /// <param name="entityManager">目录所在 World。</param>
        public static void End(EntityManager entityManager)
        {
            if (_depth == 0) return;

            _depth--;
            if (_depth > 0) return;

            if (_idDirty)
            {
                var start = SpellDebug.Clock();
                var state = entityManager.GetComponentData<BuffSimulationState>(_singleton);
                state.LastRequestId = _lastId;
                entityManager.SetComponentData(_singleton, state);
                SpellDebug.Accumulate(ref SpellDebug.BuffCommandId, start);
            }

            _singleton = Entity.Null;
            _creates = default;
            _destroys = default;
            _iterates = default;
            _signals = default;
            _signalBytes = default;
            _stacks = default;
            _refreshes = default;
            _summons = default;
        }

        /// <summary>当前 World 正处在一批命令里。</summary>
        /// <param name="entityManager">调用方的 World。</param>
        /// <returns>可以走批次写入时为 true。</returns>
        public static bool IsActive(EntityManager entityManager)
        {
            return _depth > 0 && entityManager.World.SequenceNumber == _world;
        }

        /// <summary>发下一个请求序号。调用前要先确认批次开着。</summary>
        /// <returns>新的请求序号。</returns>
        /// <exception cref="InvalidOperationException">序号已耗尽。</exception>
        public static ulong Allocate()
        {
            if (_lastId == ulong.MaxValue) throw new InvalidOperationException("Buff 请求 ID 已耗尽。");

            _lastId++;
            _idDirty = true;
            return _lastId;
        }

        /// <summary>追加一条创建请求。</summary>
        public static void AppendCreate(
            EntityManager entityManager,
            ulong requestId,
            BuffId buffId,
            ulong targetStableId,
            ulong sourceStableId)
        {
            Prepare(entityManager);
            ref var slot = ref RequestSlots.Reserve(ref _creates);
            slot.Value = new BuffCreateRequest
            {
                RequestId = requestId,
                BuffId = buffId,
                TargetStableId = targetStableId,
                SourceStableId = sourceStableId
            };
            Note(_creates.Capacity, ref _createCapacity);
        }

        /// <summary>追加一条销毁请求。</summary>
        public static void AppendDestroy(
            EntityManager entityManager,
            ulong requestId,
            long instanceId,
            BuffRemoveReason reason)
        {
            Prepare(entityManager);
            ref var slot = ref RequestSlots.Reserve(ref _destroys);
            slot.Value = new BuffDestroyRequest
            {
                RequestId = requestId,
                InstanceId = instanceId,
                Reason = reason
            };
            Note(_destroys.Capacity, ref _destroyCapacity);
        }

        /// <summary>追加一条 Tag 步进。只作用于调用方已经选好的那个单位。</summary>
        public static void AppendIterate(
            EntityManager entityManager,
            ulong requestId,
            TagId clockTag,
            int steps,
            ulong unitStableId)
        {
            Prepare(entityManager);
            ref var slot = ref RequestSlots.Reserve(ref _iterates);
            slot.Value = new BuffIterateRequest
            {
                RequestId = requestId,
                Kind = 1,
                ClockTag = clockTag,
                UnitStableId = unitStableId,
                Steps = steps
            };
            Note(_iterates.Capacity, ref _iterateCapacity);
        }

        /// <summary>追加信号载荷和一条信号请求。</summary>
        public static void AppendSignal(
            EntityManager entityManager,
            ulong requestId,
            BuffSignalId signalId,
            ulong sourceStableId,
            ulong subjectStableId,
            byte[] payload,
            int length)
        {
            Prepare(entityManager);
            var offset = _signalBytes.Length;
            if (length > 0)
            {
                _signalBytes.ResizeUninitialized(offset + length);
                for (var index = 0; index < length; index++)
                    _signalBytes.ElementAt(offset + index).Value = payload[index];

                Note(_signalBytes.Capacity, ref _signalByteCapacity);
            }

            ref var slot = ref RequestSlots.Reserve(ref _signals);
            slot.Value = new BuffSignalRequest
            {
                RequestId = requestId,
                SignalId = signalId,
                SourceStableId = sourceStableId,
                SubjectStableId = subjectStableId,
                PayloadOffset = offset,
                PayloadLength = length
            };
            Note(_signals.Capacity, ref _signalCapacity);
        }

        /// <summary>追加一条改层请求。</summary>
        public static void AppendStack(
            EntityManager entityManager,
            ulong requestId,
            ulong subjectStableId,
            BuffId buffId,
            long selfInstanceId,
            int delta,
            ulong layerSourceStableId)
        {
            Prepare(entityManager);
            ref var slot = ref RequestSlots.Reserve(ref _stacks);
            slot.RequestId = requestId;
            slot.SubjectStableId = subjectStableId;
            slot.BuffId = buffId;
            slot.SelfInstanceId = selfInstanceId;
            slot.Delta = delta;
            slot.LayerSourceStableId = layerSourceStableId;
            Note(_stacks.Capacity, ref _stackCapacity);
        }

        /// <summary>追加一条刷新请求。</summary>
        public static void AppendRefresh(
            EntityManager entityManager,
            ulong requestId,
            ulong subjectStableId,
            BuffId buffId,
            long selfInstanceId)
        {
            Prepare(entityManager);
            ref var slot = ref RequestSlots.Reserve(ref _refreshes);
            slot.RequestId = requestId;
            slot.SubjectStableId = subjectStableId;
            slot.BuffId = buffId;
            slot.SelfInstanceId = selfInstanceId;
            Note(_refreshes.Capacity, ref _refreshCapacity);
        }

        /// <summary>追加一条召唤请求。</summary>
        public static void AppendSummon(
            EntityManager entityManager,
            ulong requestId,
            ulong unitId,
            ulong ownerStableId,
            ulong anchorStableId,
            int count)
        {
            Prepare(entityManager);
            ref var slot = ref RequestSlots.Reserve(ref _summons);
            slot.RequestId = requestId;
            slot.UnitId = unitId;
            slot.OwnerStableId = ownerStableId;
            slot.AnchorStableId = anchorStableId;
            slot.Count = count;
            Note(_summons.Capacity, ref _summonCapacity);
        }

        private static void Prepare(EntityManager entityManager)
        {
            if (entityManager.EntityOrderVersion == _version) return;

            Bind(entityManager);
        }

        private static void Bind(EntityManager entityManager)
        {
            var start = SpellDebug.Clock();
            _creates = entityManager.GetBuffer<PendingBuffCreateRequest>(_singleton);
            if (_creates.Capacity < _createCapacity) _creates.EnsureCapacity(_createCapacity);

            _destroys = entityManager.GetBuffer<PendingBuffDestroyRequest>(_singleton);
            if (_destroys.Capacity < _destroyCapacity) _destroys.EnsureCapacity(_destroyCapacity);

            _iterates = entityManager.GetBuffer<PendingBuffIterateRequest>(_singleton);
            if (_iterates.Capacity < _iterateCapacity) _iterates.EnsureCapacity(_iterateCapacity);

            _signals = entityManager.GetBuffer<PendingBuffSignalRequest>(_singleton);
            if (_signals.Capacity < _signalCapacity) _signals.EnsureCapacity(_signalCapacity);

            _signalBytes = entityManager.GetBuffer<PendingBuffSignalByte>(_singleton);
            if (_signalBytes.Capacity < _signalByteCapacity) _signalBytes.EnsureCapacity(_signalByteCapacity);

            _stacks = entityManager.GetBuffer<PendingBuffStackRequest>(_singleton);
            if (_stacks.Capacity < _stackCapacity) _stacks.EnsureCapacity(_stackCapacity);

            _refreshes = entityManager.GetBuffer<PendingBuffRefreshRequest>(_singleton);
            if (_refreshes.Capacity < _refreshCapacity) _refreshes.EnsureCapacity(_refreshCapacity);

            _summons = entityManager.GetBuffer<BuffSummonRequest>(_singleton);
            if (_summons.Capacity < _summonCapacity) _summons.EnsureCapacity(_summonCapacity);

            _version = entityManager.EntityOrderVersion;
            SpellDebug.Accumulate(ref SpellDebug.BuffCommandQuery, start);
        }

        private static void Note(int capacity, ref int remembered)
        {
            if (capacity > remembered) remembered = capacity;
        }
    }
}
