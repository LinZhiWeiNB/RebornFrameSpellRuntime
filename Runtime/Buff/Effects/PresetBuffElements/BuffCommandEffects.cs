using Google.Protobuf;

namespace RebornFrame.Spell
{
    /// <summary>给一个单位施加另一条 Buff。接收者由公式算出稳定编号。</summary>
    [BuffEffect(LibraryBuff.AuthorId, 5, displayKey: "buff.effect.applyBuff", name: "施加 Buff")]
    public sealed class ApplyBuffEffect : BuffEffectBase
    {
        /// <summary>要施加的 Buff。</summary>
        [EditorTool(EditorToolType.Buff)]
        public BuffId Buff;

        /// <summary>接收者。此 Buff 的目标、来源，或事件里的其他单位。</summary>
        [EditorTool(EditorToolType.Party)]
        public BuffEffectParty Target;

        /// <summary>新 Buff 的来源。此 Buff 的目标、来源，或事件里的其他单位。</summary>
        [EditorTool(EditorToolType.Party)]
        public BuffEffectParty Source;

        /// <summary>
        ///     把参数当成 <see cref="ApplyBuffEffectConfig" /> 并提交创建。
        /// </summary>
        /// <param name="context">本次效果的读写入口。</param>
        /// <param name="parameters">施加参数。</param>
        public override void Execute(in BuffEffectContext context, IMessage parameters)
        {
            var message = (ApplyBuffEffectConfig)parameters;
            if (!context.TryResolveUnit(message.Target, message.TargetParty, out var target)
                || !context.TryResolveUnit(message.Source, message.SourceParty, out var source))
                return;

            context.TryEnqueueCreate(new BuffId(message.BuffId), target, source);
        }
    }

    /// <summary>按定义移除一方身上的 Buff。</summary>
    [BuffEffect(LibraryBuff.AuthorId, 6, displayKey: "buff.effect.removeBuff", name: "按定义移除")]
    public sealed class RemoveBuffEffect : BuffEffectBase
    {
        /// <summary>要移除的 Buff。</summary>
        [EditorTool(EditorToolType.InputField)]
        public BuffId Buff;

        /// <summary>在谁身上找。</summary>
        [EditorTool(EditorToolType.Party)]
        public BuffEffectParty Subject;

        /// <summary>按实例来源过滤。</summary>
        [EditorTool(EditorToolType.Dropdown, typeof(BuffSourceFilter))]
        public BuffSourceFilter Source;

        /// <summary>
        ///     把参数当成 <see cref="RemoveBuffEffectConfig" /> 并提交销毁。
        /// </summary>
        /// <param name="context">本次效果的读写入口。</param>
        /// <param name="parameters">移除参数。</param>
        public override void Execute(in BuffEffectContext context, IMessage parameters)
        {
            var message = (RemoveBuffEffectConfig)parameters;
            if (!context.TryResolveUnit(message.Subject, message.SubjectParty, out var subject)) return;

            context.TryRemoveBuff(new BuffId(message.BuffId), subject, message.SourceFilter);
        }
    }

    /// <summary>拆掉一方身上授予了指定 Tag 的 Buff。</summary>
    [BuffEffect(LibraryBuff.AuthorId, 7, displayKey: "buff.effect.dispelByTag", name: "按标签驱散")]
    public sealed class DispelByTagBuffEffect : BuffEffectBase
    {
        /// <summary>用来识别要拆掉的 Buff 的 Tag。</summary>
        [EditorTool(EditorToolType.Tag)]
        public TagId Tag;

        /// <summary>在谁身上找。</summary>
        [EditorTool(EditorToolType.Party)]
        public BuffEffectParty Subject;

        /// <summary>最多拆几条。0 表示用库上限。</summary>
        [EditorTool(EditorToolType.InputField)]
        public int Limit;

        /// <summary>
        ///     把参数当成 <see cref="DispelByTagBuffEffectConfig" /> 并提交驱散。
        /// </summary>
        /// <param name="context">本次效果的读写入口。</param>
        /// <param name="parameters">驱散参数。</param>
        public override void Execute(in BuffEffectContext context, IMessage parameters)
        {
            var message = (DispelByTagBuffEffectConfig)parameters;
            if (!context.TryResolveUnit(message.Subject, message.SubjectParty, out var subject)) return;

            context.TryDispel(new TagId(message.Tag), subject, message.Limit);
        }
    }

    /// <summary>给一方身上的 Buff 加层或减层。</summary>
    [BuffEffect(LibraryBuff.AuthorId, 8, displayKey: "buff.effect.changeStacks", name: "改层数")]
    public sealed class ChangeStacksBuffEffect : BuffEffectBase
    {
        /// <summary>要改的 Buff。0 表示当前实例。</summary>
        [EditorTool(EditorToolType.InputField)]
        public BuffId Buff;

        /// <summary>实例在谁身上。</summary>
        [EditorTool(EditorToolType.Party)]
        public BuffEffectParty Subject;

        /// <summary>层数变化。正数加层，负数减层。</summary>
        [EditorTool(EditorToolType.Formula)]
        public Formula Delta;

        /// <summary>
        ///     把参数当成 <see cref="ChangeStacksBuffEffectConfig" /> 并提交层数变化。
        /// </summary>
        /// <param name="context">本次效果的读写入口。</param>
        /// <param name="parameters">层数参数。</param>
        public override void Execute(in BuffEffectContext context, IMessage parameters)
        {
            var message = (ChangeStacksBuffEffectConfig)parameters;
            if (!FormulaProgram.TryStoredBits(
                    message.Formula,
                    message.Delta,
                    in context,
                    default,
                    false,
                    out var bits))
                return;

            if (bits > LibraryBuff.MaxStackDelta) bits = LibraryBuff.MaxStackDelta;

            if (bits < -LibraryBuff.MaxStackDelta) bits = -LibraryBuff.MaxStackDelta;

            if (!context.TryResolveUnit(message.Subject, message.SubjectParty, out var subject)) return;

            context.TryChangeStacks(new BuffId(message.BuffId), subject, (int)bits);
        }
    }

    /// <summary>把剩余步数写回定义时长。</summary>
    [BuffEffect(LibraryBuff.AuthorId, 9, displayKey: "buff.effect.refreshDuration", name: "刷新持续")]
    public sealed class RefreshDurationBuffEffect : BuffEffectBase
    {
        /// <summary>要刷新的 Buff。0 表示当前实例。</summary>
        [EditorTool(EditorToolType.InputField)]
        public BuffId Buff;

        /// <summary>实例在谁身上。</summary>
        [EditorTool(EditorToolType.Party)]
        public BuffEffectParty Subject;

        /// <summary>
        ///     把参数当成 <see cref="RefreshDurationBuffEffectConfig" /> 并提交刷新。
        /// </summary>
        /// <param name="context">本次效果的读写入口。</param>
        /// <param name="parameters">刷新参数。</param>
        public override void Execute(in BuffEffectContext context, IMessage parameters)
        {
            var message = (RefreshDurationBuffEffectConfig)parameters;
            if (!context.TryResolveUnit(message.Subject, message.SubjectParty, out var subject)) return;

            context.TryRefreshDuration(new BuffId(message.BuffId), subject);
        }
    }

    /// <summary>请求在锚点一方旁边召唤单位。单位本身由外面创建。</summary>
    [BuffEffect(LibraryBuff.AuthorId, 10, displayKey: "buff.effect.summonUnit", name: "召唤单位")]
    public sealed class SummonUnitBuffEffect : BuffEffectBase
    {
        /// <summary>单位定义。</summary>
        [EditorTool(EditorToolType.InputField)]
        public ulong Unit;

        /// <summary>召唤物归谁。</summary>
        [EditorTool(EditorToolType.Party)]
        public BuffEffectParty Owner;

        /// <summary>召唤位置参照谁。</summary>
        [EditorTool(EditorToolType.Party)]
        public BuffEffectParty Anchor;

        /// <summary>召唤个数。</summary>
        [EditorTool(EditorToolType.Formula)]
        public Formula Count;

        /// <summary>
        ///     把参数当成 <see cref="SummonUnitBuffEffectConfig" /> 并提交召唤请求。
        /// </summary>
        /// <param name="context">本次效果的读写入口。</param>
        /// <param name="parameters">召唤参数。</param>
        public override void Execute(in BuffEffectContext context, IMessage parameters)
        {
            var message = (SummonUnitBuffEffectConfig)parameters;
            if (!FormulaProgram.TryStoredBits(
                    message.Formula,
                    message.Count,
                    in context,
                    default,
                    false,
                    out var bits))
                return;

            var count = bits > int.MaxValue ? int.MaxValue : (int)bits;
            if (!context.TryResolveUnit(message.Owner, message.OwnerParty, out var owner)
                || !context.TryResolveUnit(message.Anchor, message.AnchorParty, out var anchor))
                return;

            context.TrySummon(message.UnitId, owner, anchor, count);
        }
    }

    /// <summary>让一方施放一条法术。</summary>
    [BuffEffect(LibraryBuff.AuthorId, 11, displayKey: "buff.effect.castSpell", name: "使用技能")]
    public sealed class CastSpellBuffEffect : BuffEffectBase
    {
        /// <summary>要施放的法术。</summary>
        [EditorTool(EditorToolType.InputField)]
        public SpellId Spell;

        /// <summary>谁来施放。</summary>
        [EditorTool(EditorToolType.Party)]
        public BuffEffectParty Caster;

        /// <summary>施法目标。不指定时不挂标记。</summary>
        [EditorTool(EditorToolType.Dropdown, typeof(BuffCastAim))]
        public BuffCastAim Aim;

        /// <summary>挂到施法目标上的收集 Tag。</summary>
        [EditorTool(EditorToolType.Tag)]
        public TagId Tag;

        /// <summary>
        ///     把参数当成 <see cref="CastSpellBuffEffectConfig" /> 并提交施法。
        /// </summary>
        /// <param name="context">本次效果的读写入口。</param>
        /// <param name="parameters">施法参数。</param>
        public override void Execute(in BuffEffectContext context, IMessage parameters)
        {
            var message = (CastSpellBuffEffectConfig)parameters;
            if (!context.TryResolveUnit(message.Caster, message.CasterParty, out var caster)) return;

            context.TryCastSpell(
                new SpellId(message.SpellId),
                caster,
                message.TargetParty,
                new TagId(message.TargetTag));
        }
    }

    /// <summary>打断一名单位当前正在施放的主动法术。</summary>
    [BuffEffect(LibraryBuff.AuthorId, 13, displayKey: "buff.effect.interruptCast", name: "打断施法")]
    public sealed class InterruptCastBuffEffect : BuffEffectBase
    {
        /// <summary>打断谁的施法。</summary>
        [EditorTool(EditorToolType.Party)]
        public BuffEffectParty Subject;

        /// <summary>
        ///     把参数当成 <see cref="InterruptCastBuffEffectConfig" /> 并提交打断。
        /// </summary>
        /// <param name="context">本次效果的读写入口。</param>
        /// <param name="parameters">打断参数。</param>
        public override void Execute(in BuffEffectContext context, IMessage parameters)
        {
            var message = (InterruptCastBuffEffectConfig)parameters;
            if (!context.TryResolveUnit(message.Subject, message.SubjectParty, out var subject)) return;

            context.TryInterruptCast(subject);
        }
    }
}
