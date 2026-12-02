using Google.Protobuf;

namespace RebornFrame.Spell
{
    /// <summary>提交资源当前值变化。</summary>
    [BuffEffect(LibraryBuff.AuthorId, 2, displayKey: "buff.effect.requestCurrentValue", name: "改当前值")]
    public sealed class RequestCurrentValueBuffEffect : BuffEffectBase
    {
        /// <summary>要改的属性。</summary>
        [EditorTool(EditorToolType.Attribute)]
        public AttributeId Attribute;

        /// <summary>变化量。编辑器按公式控件填写，运行时再计算。</summary>
        [EditorTool(EditorToolType.Formula)]
        public Formula Value;

        /// <summary>
        ///     把参数当成 <see cref="RequestCurrentValueBuffEffectConfig" /> 并提交当前值变化。
        /// </summary>
        /// <param name="context">本次效果的读写入口。</param>
        /// <param name="parameters">当前值参数。</param>
        public override void Execute(in BuffEffectContext context, IMessage parameters)
        {
            var message = (RequestCurrentValueBuffEffectConfig)parameters;
            var attribute = new AttributeId(message.Attribute);
            if (!FormulaProgram.TryStoredBits(
                    message.Formula,
                    message.DeltaBits,
                    in context,
                    attribute,
                    false,
                    out var bits))
                return;

            context.TryRequestCurrentValue(attribute, bits);
        }
    }
}