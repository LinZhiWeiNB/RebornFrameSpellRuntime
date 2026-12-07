using System;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     模组 ID 0、本地编号 0–99 的库保留 Buff 标识。
    /// </summary>
    public static class LibraryBuff
    {
        /// <summary>库使用的模组 ID。</summary>
        public const uint AuthorId = 0;

        /// <summary>模组 ID 0 下保留给库的本地编号数量。</summary>
        public const uint ReservedLocalIdCount = 100;

        /// <summary>单次步进请求允许的最大步数。</summary>
        public const int MaxStepsPerRequest = 64;

        /// <summary>定义中允许的最大持续步数。</summary>
        public const int MaxDurationSteps = 1000000;

        /// <summary>一条实例允许的最大层数。</summary>
        public const int MaxStacks = 256;

        /// <summary>一条信号载荷的最大字节数。</summary>
        public const int MaxSignalPayloadBytes = 256;

        /// <summary>内置载荷版本。</summary>
        public const ushort BuiltinPayloadVersion = 1;

        /// <summary>登记属性修改器。</summary>
        public static BuffEffectId AddModifierEffect => BuffEffectId.Combine(AuthorId, 1);

        /// <summary>提交资源当前值请求。</summary>
        public static BuffEffectId RequestCurrentValueEffect => BuffEffectId.Combine(AuthorId, 2);

        /// <summary>授予 Gameplay Tag。</summary>
        public static BuffEffectId GrantTagEffect => BuffEffectId.Combine(AuthorId, 3);

        /// <summary>移除本实例授予的 Gameplay Tag。</summary>
        public static BuffEffectId RemoveTagEffect => BuffEffectId.Combine(AuthorId, 4);

        /// <summary>给一方施加另一条 Buff。</summary>
        public static BuffEffectId ApplyBuffEffect => BuffEffectId.Combine(AuthorId, 5);

        /// <summary>按定义移除实例。</summary>
        public static BuffEffectId RemoveBuffEffect => BuffEffectId.Combine(AuthorId, 6);

        /// <summary>按授予的 Tag 驱散实例。</summary>
        public static BuffEffectId DispelByTagEffect => BuffEffectId.Combine(AuthorId, 7);

        /// <summary>增加或减少层数。</summary>
        public static BuffEffectId ChangeStacksEffect => BuffEffectId.Combine(AuthorId, 8);

        /// <summary>把剩余步数写回定义时长。</summary>
        public static BuffEffectId RefreshDurationEffect => BuffEffectId.Combine(AuthorId, 9);

        /// <summary>请求召唤单位。</summary>
        public static BuffEffectId SummonUnitEffect => BuffEffectId.Combine(AuthorId, 10);

        /// <summary>让一方施放一条法术。</summary>
        public static BuffEffectId CastSpellEffect => BuffEffectId.Combine(AuthorId, 11);

        /// <summary>把公式结果写入当前事件字段。</summary>
        public static BuffEffectId WriteEventFieldEffect => BuffEffectId.Combine(AuthorId, 12);

        /// <summary>打断一名单位当前的主动施法。</summary>
        public static BuffEffectId InterruptCastEffect => BuffEffectId.Combine(AuthorId, 13);

        /// <summary>资源当前值写回之前。</summary>
        public static BuffEventId CurrentValueChangingEvent => BuffEventId.Combine(AuthorId, 1);

        /// <summary>资源当前值已经写回。</summary>
        public static BuffEventId CurrentValueChangedEvent => BuffEventId.Combine(AuthorId, 2);

        /// <summary>一次改层数效果允许的最大变化量。</summary>
        public const int MaxStackDelta = 256;

        /// <summary>一次驱散效果最多结束的实例数。参数里的上限为 0 时用这个数。</summary>
        public const int MaxDispelCount = 64;

        /// <summary>一次召唤效果最多请求的单位数。</summary>
        public const int MaxSummonCount = 16;

        /// <summary>
        ///     判断标识是否落在模组 ID 0 的保留编号内。
        /// </summary>
        /// <param name="authorId">模组 ID。</param>
        /// <param name="localId">本地编号。</param>
        /// <returns>属于保留区间时为 true。</returns>
        public static bool IsReserved(uint authorId, uint localId)
        {
            return authorId == AuthorId && localId < ReservedLocalIdCount;
        }
    }

    /// <summary>
    ///     声明一个可由编辑器导出 schema 的 Buff 效果。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct)]
    public sealed class BuffEffectAttribute : Attribute
    {
        /// <summary>
        ///     创建效果声明。
        /// </summary>
        /// <param name="authorId">模组 ID。</param>
        /// <param name="localId">模组内部编号。</param>
        /// <param name="version">载荷版本。</param>
        /// <param name="displayKey">编辑器显示用的本地化 Key。</param>
        public BuffEffectAttribute(
            uint authorId,
            uint localId,
            ushort version,
            string displayKey)
            : this(authorId, localId, version, displayKey, "")
        {
        }

        /// <summary>
        ///     创建效果声明，并指定编辑器里显示的名字。
        /// </summary>
        /// <param name="authorId">模组 ID。</param>
        /// <param name="localId">模组内部编号。</param>
        /// <param name="version">载荷版本。</param>
        /// <param name="displayKey">本地化 Key。</param>
        /// <param name="name">编辑器里显示的效果名。</param>
        public BuffEffectAttribute(
            uint authorId,
            uint localId,
            ushort version = LibraryBuff.BuiltinPayloadVersion,
            string displayKey = "",
            string name = "")
        {
            AuthorId = authorId;
            LocalId = localId;
            Version = version;
            DisplayKey = displayKey ?? string.Empty;
            Name = name ?? string.Empty;
        }

        /// <summary>模组 ID。</summary>
        public uint AuthorId { get; }

        /// <summary>模组内部编号。</summary>
        public uint LocalId { get; }

        /// <summary>载荷版本。</summary>
        public ushort Version { get; }

        /// <summary>显示用本地化 Key。</summary>
        public string DisplayKey { get; }

        /// <summary>编辑器里显示的效果名。</summary>
        public string Name { get; }
    }

    /// <summary>
    ///     声明效果参数结构体中的一个稳定字段。
    /// </summary>
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class BuffEffectFieldAttribute : Attribute
    {
        /// <summary>
        ///     创建字段声明。
        /// </summary>
        /// <param name="fieldId">稳定字段 ID。重排字段时不得改变。</param>
        /// <param name="displayKey">编辑器显示用的本地化 Key。</param>
        public BuffEffectFieldAttribute(int fieldId, string displayKey = "")
        {
            FieldId = fieldId;
            DisplayKey = displayKey ?? string.Empty;
        }

        /// <summary>稳定字段 ID。</summary>
        public int FieldId { get; }

        /// <summary>显示用本地化 Key。</summary>
        public string DisplayKey { get; }
    }
}