using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>等待本阶段分发结束后再改层数的请求。</summary>
    [InternalBufferCapacity(2)]
    internal struct PendingBuffStackRequest : IBufferElementData
    {
        /// <summary>提交序号。</summary>
        public ulong RequestId;

        /// <summary>实例所在单位。</summary>
        public ulong SubjectStableId;

        /// <summary>要改的定义。0 表示 <see cref="SelfInstanceId" />。</summary>
        public BuffId BuffId;

        /// <summary>当前效果的实例。定义不是 0 时不使用。</summary>
        public long SelfInstanceId;

        /// <summary>正数加层，负数减层。</summary>
        public int Delta;

        /// <summary>新层记下来的来源。</summary>
        public ulong LayerSourceStableId;
    }

    /// <summary>等待本阶段分发结束后再刷新剩余步数的请求。</summary>
    [InternalBufferCapacity(2)]
    internal struct PendingBuffRefreshRequest : IBufferElementData
    {
        /// <summary>提交序号。</summary>
        public ulong RequestId;

        /// <summary>实例所在单位。</summary>
        public ulong SubjectStableId;

        /// <summary>要刷新的定义。0 表示 <see cref="SelfInstanceId" />。</summary>
        public BuffId BuffId;

        /// <summary>当前效果的实例。定义不是 0 时不使用。</summary>
        public long SelfInstanceId;
    }

    /// <summary>
    ///     本 tick 的召唤请求。效果写入目录实体上的这个缓冲，事件窗口里由外面创建单位，
    ///     批次清空时丢掉。运行时没有位置，锚点只是参照单位。
    /// </summary>
    [InternalBufferCapacity(1)]
    public struct BuffSummonRequest : IBufferElementData
    {
        /// <summary>提交序号。</summary>
        public ulong RequestId;

        /// <summary>单位定义。</summary>
        public ulong UnitId;

        /// <summary>召唤物归属的稳定 ID。</summary>
        public ulong OwnerStableId;

        /// <summary>位置参照的稳定 ID。</summary>
        public ulong AnchorStableId;

        /// <summary>要创建的个数。</summary>
        public int Count;
    }
}
