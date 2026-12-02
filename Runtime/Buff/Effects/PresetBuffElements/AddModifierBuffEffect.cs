using Google.Protobuf;

namespace RebornFrame.Spell
{
    /// <summary>登记一条属性修改器。</summary>
    [BuffEffect(LibraryBuff.AuthorId, 1, displayKey: "buff.effect.addModifier", name: "登记修改器")]
    public sealed class AddModifierBuffEffect : BuffEffectBase
    {
        /// <summary>要改的属性。</summary>
        [EditorTool(EditorToolType.Attribute)]
        public AttributeId Attribute;

        /// <summary>修改量。编辑器按公式控件填写，运行时再计算。</summary>
        [EditorTool(EditorToolType.Formula)]
        public Formula Value;

        /// <summary>
        ///     把参数当成 <see cref="AddModifierBuffEffectConfig" /> 并登记修改器。
        /// </summary>
        /// <param name="context">本次效果的读写入口。</param>
        /// <param name="parameters">修改器参数。</param>
        public override void Execute(in BuffEffectContext context, IMessage parameters)
        {
            var message = (AddModifierBuffEffectConfig)parameters;
            var attribute = new AttributeId(message.Attribute);
            var percent = message.Channel == (int)AttributeModifierChannel.BasePercent
                          || message.Channel == (int)AttributeModifierChannel.ExtraPercent;
            if (!FormulaProgram.TryStoredBits(
                    message.Formula,
                    message.ValueBits,
                    in context,
                    attribute,
                    percent,
                    out var bits))
                return;

            // Order 沿用为重载权重。Operation 和 ModifierLocalId 不再参与结算。
            context.TrySetModifier(
                attribute,
                (AttributeModifierChannel)message.Channel,
                bits,
                message.Order);
        }
    }
}