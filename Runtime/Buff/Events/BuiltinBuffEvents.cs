namespace RebornFrame.Spell
{
    /// <summary>
    ///     资源当前值写回之前。变化字段可以写回这次请求。
    ///     当前和变化按定点数原始位存放。属性编号和来源存放标识本身的 64 位，不换算成定点数。
    /// </summary>
    [BuffEvent("当前值即将写入", inline: true)]
    public sealed class CurrentValueChangingEvent : BuffEventBase
    {
        /// <summary>属性编号字段下标。存的是标识本身，不是定点数。</summary>
        [BuffEventField("属性编号")]
        public const int Attribute = 0;

        /// <summary>当前值字段下标。</summary>
        [BuffEventField("当前值")]
        public const int Current = 1;

        /// <summary>变化量字段下标。效果可以写回这次请求。</summary>
        [BuffEventField("变化", true)]
        public const int Delta = 2;

        /// <summary>来源字段下标。存的是稳定编号本身，不是定点数。0 表示没有来源。</summary>
        [BuffEventField("来源单位编号")]
        public const int Source = 3;

        /// <inheritdoc />
        public override BuffEventId Id => LibraryBuff.CurrentValueChangingEvent;
    }

    /// <summary>资源当前值已经写回。字段只读。</summary>
    [BuffEvent("当前值已写入")]
    public sealed class CurrentValueChangedEvent : BuffEventBase
    {
        /// <summary>属性编号字段下标。存的是标识本身，不是定点数。</summary>
        [BuffEventField("属性编号")]
        public const int Attribute = 0;

        /// <summary>变化前字段下标。</summary>
        [BuffEventField("变化前")]
        public const int Before = 1;

        /// <summary>变化后字段下标。</summary>
        [BuffEventField("变化后")]
        public const int After = 2;

        /// <summary>变化量字段下标。</summary>
        [BuffEventField("变化量")]
        public const int Delta = 3;

        /// <summary>来源字段下标。存的是稳定编号本身，不是定点数。0 表示没有来源。</summary>
        [BuffEventField("来源单位编号")]
        public const int Source = 4;

        /// <inheritdoc />
        public override BuffEventId Id => LibraryBuff.CurrentValueChangedEvent;
    }
}
