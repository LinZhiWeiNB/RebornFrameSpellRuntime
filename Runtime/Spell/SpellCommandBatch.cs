using System;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     一个阶段里共用目录实体上的法术命令缓冲、请求序号和施法标记。
    ///     结构变化之后再取一次缓冲。序号和标记到阶段结束写回一次。
    /// </summary>
    internal static class SpellCommandBatch
    {
        private static int _depth;
        private static int _armed;
        private static bool _openedByArm;
        private static ulong _world;
        private static Entity _singleton;
        private static int _version;
        private static ulong _lastId;
        private static long _lastMark;
        private static bool _idDirty;
        private static bool _markDirty;
        private static int _castCapacity;
        private static int _aimCapacity;
        private static int _grantCapacity;
        private static int _cancelCapacity;
        private static int _signalCapacity;
        private static int _signalByteCapacity;
        private static DynamicBuffer<PendingSpellCastRequest> _casts;
        private static DynamicBuffer<PendingSpellAimByte> _aim;
        private static DynamicBuffer<PendingSpellGrantRequest> _grants;
        private static DynamicBuffer<PendingSpellCancelRequest> _cancels;
        private static DynamicBuffer<PendingSpellSignalRequest> _signals;
        private static DynamicBuffer<PendingSpellSignalByte> _signalBytes;

        /// <summary>
        ///     标记这一阶段可以共用缓冲。真正出现命令时才查找目录，没有命令就不取缓冲。
        /// </summary>
        /// <param name="entityManager">目录所在 World。</param>
        public static void Arm(EntityManager entityManager)
        {
            if (_armed > 0 && entityManager.World.SequenceNumber != _world && _depth == 0)
                throw new InvalidOperationException("法术命令批次不能跨 World 嵌套。");

            if (_armed == 0 && _depth == 0) _world = entityManager.World.SequenceNumber;

            _armed++;
        }

        /// <summary>阶段结束。这条阶段里如果开过批次，把序号和标记写回。</summary>
        /// <param name="entityManager">目录所在 World。</param>
        public static void Disarm(EntityManager entityManager)
        {
            if (_armed == 0) return;

            _armed--;
            if (_armed > 0 || !_openedByArm) return;

            _openedByArm = false;
            End(entityManager);
        }

        /// <summary>当前阶段已经允许在第一条命令上打开批次。</summary>
        /// <param name="entityManager">调用方的 World。</param>
        /// <returns>下一条命令应打开批次时为 true。</returns>
        public static bool IsArmed(EntityManager entityManager)
        {
            return _armed > 0 && _depth == 0 && entityManager.World.SequenceNumber == _world;
        }

        /// <summary>第一条命令到来时打开已经允许的批次。</summary>
        /// <param name="entityManager">目录所在 World。</param>
        public static void OpenArmed(EntityManager entityManager)
        {
            if (_depth > 0 || _armed == 0) return;

            Begin(entityManager);
            if (_depth > 0) _openedByArm = true;
        }

        /// <summary>这一阶段的法术命令都写进同一份缓冲。</summary>
        /// <param name="entityManager">目录所在 World。</param>
        public static void Begin(EntityManager entityManager)
        {
            if (_depth > 0)
            {
                if (entityManager.World.SequenceNumber != _world)
                    throw new InvalidOperationException("法术命令批次不能跨 World 嵌套。");

                _depth++;
                return;
            }

            var start = SpellDebug.Clock();
            using var query =
                entityManager.CreateEntityQuery(ComponentType.ReadOnly<SpellCatalogReference>());
            if (query.CalculateEntityCount() != 1)
            {
                SpellDebug.Accumulate(ref SpellDebug.SpellCommandQuery, start);
                return;
            }

            _singleton = query.GetSingletonEntity();
            SpellDebug.Accumulate(ref SpellDebug.SpellCommandQuery, start);
            var idStart = SpellDebug.Clock();
            var state = entityManager.GetComponentData<SpellSimulationState>(_singleton);
            _lastId = state.LastRequestId;
            _lastMark = state.LastCastMark;
            SpellDebug.Accumulate(ref SpellDebug.SpellCommandId, idStart);
            _idDirty = false;
            _markDirty = false;
            _world = entityManager.World.SequenceNumber;
            _depth = 1;
            Bind(entityManager);
        }

        /// <summary>把本地序号和施法标记写回。内层批次结束时不写。</summary>
        /// <param name="entityManager">目录所在 World。</param>
        public static void End(EntityManager entityManager)
        {
            if (_depth == 0) return;

            _depth--;
            if (_depth > 0) return;

            if (_idDirty || _markDirty)
            {
                var start = SpellDebug.Clock();
                var state = entityManager.GetComponentData<SpellSimulationState>(_singleton);
                if (_idDirty) state.LastRequestId = _lastId;

                if (_markDirty) state.LastCastMark = _lastMark;

                entityManager.SetComponentData(_singleton, state);
                if (_idDirty) SpellDebug.Accumulate(ref SpellDebug.SpellCommandId, start);

                if (_markDirty) SpellDebug.Accumulate(ref SpellDebug.SpellCastMark, start);
            }

            _singleton = Entity.Null;
            _casts = default;
            _aim = default;
            _grants = default;
            _cancels = default;
            _signals = default;
            _signalBytes = default;
        }

        /// <summary>当前 World 正处在一批法术命令里。</summary>
        /// <param name="entityManager">调用方的 World。</param>
        /// <returns>可以走批次写入时为 true。</returns>
        public static bool IsActive(EntityManager entityManager)
        {
            return _depth > 0 && entityManager.World.SequenceNumber == _world;
        }

        /// <summary>发下一个请求序号。</summary>
        /// <returns>新的请求序号。</returns>
        /// <exception cref="InvalidOperationException">序号已耗尽。</exception>
        public static ulong Allocate()
        {
            if (_lastId == ulong.MaxValue) throw new InvalidOperationException("法术请求 ID 已耗尽。");

            _lastId++;
            _idDirty = true;
            return _lastId;
        }

        /// <summary>发下一个施法标记。</summary>
        /// <returns>新的施法标记。</returns>
        /// <exception cref="InvalidOperationException">标记已耗尽。</exception>
        public static long AllocateMark()
        {
            if (_lastMark == long.MaxValue) throw new InvalidOperationException("施法标记已耗尽。");

            _lastMark++;
            _markDirty = true;
            return _lastMark;
        }

        /// <summary>追加瞄准字节和一条施法请求。</summary>
        public static void AppendCast(
            EntityManager entityManager,
            ulong requestId,
            SpellId spellId,
            ulong ownerStableId,
            long castMark,
            byte[] aim,
            int aimLength)
        {
            Prepare(entityManager);
            var aimOffset = _aim.Length;
            if (aimLength > 0)
            {
                _aim.ResizeUninitialized(aimOffset + aimLength);
                for (var index = 0; index < aimLength; index++)
                    _aim.ElementAt(aimOffset + index).Value = aim[index];

                Note(_aim.Capacity, ref _aimCapacity);
            }

            ref var slot = ref RequestSlots.Reserve(ref _casts);
            slot.RequestId = requestId;
            slot.SpellId = spellId;
            slot.OwnerStableId = ownerStableId;
            slot.CastMark = castMark;
            slot.AimOffset = aimOffset;
            slot.AimLength = aimLength;
            Note(_casts.Capacity, ref _castCapacity);
        }

        /// <summary>追加一条授予请求。</summary>
        public static void AppendGrant(
            EntityManager entityManager,
            ulong requestId,
            SpellId spellId,
            ulong ownerStableId,
            long castMark)
        {
            Prepare(entityManager);
            ref var slot = ref RequestSlots.Reserve(ref _grants);
            slot.RequestId = requestId;
            slot.SpellId = spellId;
            slot.OwnerStableId = ownerStableId;
            slot.CastMark = castMark;
            Note(_grants.Capacity, ref _grantCapacity);
        }

        /// <summary>追加一条取消或收回请求。不用的字段写成 0。</summary>
        public static void AppendCancel(
            EntityManager entityManager,
            ulong requestId,
            long instanceId,
            SpellId spellId,
            ulong ownerStableId,
            SpellEndReason reason)
        {
            Prepare(entityManager);
            ref var slot = ref RequestSlots.Reserve(ref _cancels);
            slot.RequestId = requestId;
            slot.InstanceId = instanceId;
            slot.SpellId = spellId;
            slot.OwnerStableId = ownerStableId;
            slot.Reason = reason;
            Note(_cancels.Capacity, ref _cancelCapacity);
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
            slot.RequestId = requestId;
            slot.SignalId = signalId;
            slot.SourceStableId = sourceStableId;
            slot.SubjectStableId = subjectStableId;
            slot.PayloadOffset = offset;
            slot.PayloadLength = length;
            Note(_signals.Capacity, ref _signalCapacity);
        }

        private static void Prepare(EntityManager entityManager)
        {
            if (entityManager.EntityOrderVersion == _version) return;

            Bind(entityManager);
        }

        private static void Bind(EntityManager entityManager)
        {
            var start = SpellDebug.Clock();
            _casts = entityManager.GetBuffer<PendingSpellCastRequest>(_singleton);
            if (_casts.Capacity < _castCapacity) _casts.EnsureCapacity(_castCapacity);

            _aim = entityManager.GetBuffer<PendingSpellAimByte>(_singleton);
            if (_aim.Capacity < _aimCapacity) _aim.EnsureCapacity(_aimCapacity);

            _grants = entityManager.GetBuffer<PendingSpellGrantRequest>(_singleton);
            if (_grants.Capacity < _grantCapacity) _grants.EnsureCapacity(_grantCapacity);

            _cancels = entityManager.GetBuffer<PendingSpellCancelRequest>(_singleton);
            if (_cancels.Capacity < _cancelCapacity) _cancels.EnsureCapacity(_cancelCapacity);

            _signals = entityManager.GetBuffer<PendingSpellSignalRequest>(_singleton);
            if (_signals.Capacity < _signalCapacity) _signals.EnsureCapacity(_signalCapacity);

            _signalBytes = entityManager.GetBuffer<PendingSpellSignalByte>(_singleton);
            if (_signalBytes.Capacity < _signalByteCapacity)
                _signalBytes.EnsureCapacity(_signalByteCapacity);

            _version = entityManager.EntityOrderVersion;
            SpellDebug.Accumulate(ref SpellDebug.SpellCommandQuery, start);
        }

        private static void Note(int capacity, ref int remembered)
        {
            if (capacity > remembered) remembered = capacity;
        }
    }
}
