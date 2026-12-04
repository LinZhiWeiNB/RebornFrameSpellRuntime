using System;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>等待下一次 Buff 批次的步进请求。</summary>
    [InternalBufferCapacity(2)]
    public struct PendingBuffIterateRequest : IBufferElementData
    {
        /// <summary>请求内容。</summary>
        public BuffIterateRequest Value;
    }

    /// <summary>当前批次已经封存的步进请求。</summary>
    [InternalBufferCapacity(2)]
    public struct BuffIterateRequest : IBufferElementData, IComparable<BuffIterateRequest>
    {
        /// <summary>提交序号。</summary>
        public ulong RequestId;

        /// <summary>0 是时长时钟，1 是周期的 Tag 时钟。</summary>
        public byte Kind;

        /// <summary>时长时钟。Tag 步进不使用。</summary>
        public BuffClockKey Clock;

        /// <summary>周期步进传入的时钟 Tag。</summary>
        public TagId ClockTag;

        /// <summary>参加这次 Tag 步进的单位。时长步进不使用。</summary>
        public ulong UnitStableId;

        /// <summary>前进的步数。</summary>
        public int Steps;

        /// <inheritdoc />
        public int CompareTo(BuffIterateRequest other)
        {
            var kind = Kind.CompareTo(other.Kind);
            if (kind != 0) return kind;

            var clock = Clock.CompareTo(other.Clock);
            if (clock != 0) return clock;

            var tag = ClockTag.CompareTo(other.ClockTag);
            if (tag != 0) return tag;

            var unit = UnitStableId.CompareTo(other.UnitStableId);
            if (unit != 0) return unit;

            return RequestId.CompareTo(other.RequestId);
        }
    }
}