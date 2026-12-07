using Google.Protobuf;

namespace RebornFrame.Spell
{
    /// <summary>把公式结果写入当前事件的可写字段。空公式不改那个字段。</summary>
    [BuffEffect(LibraryBuff.AuthorId, 12, displayKey: "buff.effect.writeEventField", name: "写入事件")]
    public sealed class WriteEventFieldBuffEffect : BuffEffectBase
    {
        /// <inheritdoc />
        public override void Execute(in BuffEffectContext context, IMessage parameters)
        {
            var message = (WriteEventFieldBuffEffectConfig)parameters;
            for (var index = 0; index < message.Entries.Count; index++)
            {
                var entry = message.Entries[index];
                if (string.IsNullOrWhiteSpace(entry.Formula)) continue;

                var field = BuffEventScope.IndexOf(entry.Field);
                if (field < 0)
                    continue;

                if (!FormulaProgram.TryEvaluate(entry.Formula, in context, out var value))
                    continue;

                BuffEventScope.TrySet(field, value.m_rawValue);
            }
        }
    }
}
