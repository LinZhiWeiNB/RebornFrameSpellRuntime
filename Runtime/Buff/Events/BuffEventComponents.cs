using System;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>公式能读的一个事件字段。顺序就是运行时下标。</summary>
    public readonly struct BuffEventField
    {
        /// <summary>公式里写在「事件.」后面的名字。</summary>
        public readonly string Name;

        /// <summary>当场执行的事件里，效果可以把这个字段写回去。</summary>
        public readonly bool Writable;

        /// <summary>声明一个字段。</summary>
        public BuffEventField(string name, bool writable)
        {
            Name = name ?? string.Empty;
            Writable = writable;
        }
    }

    /// <summary>单位身上对一条自身事件的订阅。</summary>
    [InternalBufferCapacity(2)]
    public struct BuffEventSubscriptionElement : IBufferElementData
    {
        /// <summary>所属实例。</summary>
        public long InstanceId;

        /// <summary>定义内事件订阅的序号。</summary>
        public int TriggerOrdinal;

        /// <summary>事件标识。</summary>
        public ulong EventId;
    }

    /// <summary>任意单位都能听到的订阅。放在 Buff 目录实体上。</summary>
    [InternalBufferCapacity(2)]
    public struct WorldBuffEventSubscription : IBufferElementData
    {
        /// <summary>持有 Buff 的单位。</summary>
        public ulong OwnerStableId;

        /// <summary>所属实例。</summary>
        public long InstanceId;

        /// <summary>定义内事件订阅的序号。</summary>
        public int TriggerOrdinal;

        /// <summary>事件标识。</summary>
        public ulong EventId;
    }

    /// <summary>等待收集的一条事件。</summary>
    [InternalBufferCapacity(2)]
    public struct PendingBuffEventRequest : IBufferElementData
    {
        /// <summary>请求内容。</summary>
        public BuffEventRequest Value;
    }

    /// <summary>本批已经封存的一条事件。</summary>
    [InternalBufferCapacity(2)]
    public struct BuffEventRequest : IBufferElementData, IComparable<BuffEventRequest>
    {
        /// <summary>提交序号。</summary>
        public ulong RequestId;

        /// <summary>事件标识。</summary>
        public ulong EventId;

        /// <summary>来源稳定 ID。没有来源时为 0。</summary>
        public ulong SourceStableId;

        /// <summary>主体稳定 ID。</summary>
        public ulong SubjectStableId;

        /// <summary>数值在本批事件数值缓冲中的起点。</summary>
        public int ValueOffset;

        /// <summary>数值个数。</summary>
        public int ValueCount;

        /// <inheritdoc />
        public int CompareTo(BuffEventRequest other)
        {
            var subject = SubjectStableId.CompareTo(other.SubjectStableId);
            if (subject != 0) return subject;

            var id = EventId.CompareTo(other.EventId);
            if (id != 0) return id;

            return RequestId.CompareTo(other.RequestId);
        }
    }

    /// <summary>等待封存的事件数值。按定点数的原始位存放。</summary>
    [InternalBufferCapacity(8)]
    public struct PendingBuffEventValue : IBufferElementData
    {
        /// <summary>一个字段的原始位。</summary>
        public long Value;
    }

    /// <summary>本批已经封存的事件数值。</summary>
    [InternalBufferCapacity(8)]
    public struct BuffEventValue : IBufferElementData
    {
        /// <summary>一个字段的原始位。</summary>
        public long Value;
    }
}
