using System;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     编辑器控件种类。后续可以继续加成员，已有数值不要改。
    /// </summary>
    public enum EditorToolType
    {
        /// <summary>单行输入。字段是整数、长整数或标识。</summary>
        InputField = 1,

        /// <summary>勾选框。字段必须是 bool。</summary>
        CheckBox = 2,

        /// <summary>下拉框。参数是枚举类型，或一组固定字符串。</summary>
        Dropdown = 3,

        /// <summary>属性选择。字段必须是 AttributeId。编辑器列出项目里的属性。</summary>
        Attribute = 4,

        /// <summary>标签选择。字段必须是 TagId。编辑器列出项目里的标签。</summary>
        Tag = 5,

        /// <summary>公式。字段必须是 Formula。编辑器保存源码，运行时编译成定点指令。</summary>
        Formula = 6,

        /// <summary>Buff 选择。字段必须是 BuffId。编辑器列出项目里的 Buff。</summary>
        Buff = 7,

        /// <summary>
        ///     单位一方。平时在此 Buff 的目标和来源里选。
        ///     事件里还可以选其他，再用公式写稳定编号。
        /// </summary>
        Party = 8
    }

    /// <summary>
    ///     标记效果字段在编辑器里使用的控件。编辑器按这个标记决定输入框，不按字段类型猜测。
    /// </summary>
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class EditorToolAttribute : Attribute
    {
        /// <summary>
        ///     创建控件标记。
        /// </summary>
        /// <param name="type">控件种类。</param>
        /// <param name="args">下拉框的枚举类型或字符串选项。其他控件不需要。</param>
        public EditorToolAttribute(EditorToolType type, params object[] args)
        {
            Type = type;
            Args = args ?? Array.Empty<object>();
        }

        /// <summary>控件种类。</summary>
        public EditorToolType Type { get; }

        /// <summary>控件附加参数。</summary>
        public object[] Args { get; }
    }
}