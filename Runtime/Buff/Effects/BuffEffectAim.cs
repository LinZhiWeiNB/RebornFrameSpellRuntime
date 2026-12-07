using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     效果执行前，按基类上的施加目标和施加来源改写这次请求。
    ///     0 表示沿用请求上原有的那一侧。公式失败时也沿用，算出 0 则清掉这一侧。
    /// </summary>
    static class BuffEffectAim
    {
        public static void Apply(
            ref ulong target,
            ref ulong source,
            int targetParty,
            int targetFormula,
            int sourceParty,
            int sourceFormula,
            FormulaProgram[] programs,
            EntityManager entityManager)
        {
            var originTarget = target;
            var originSource = source;
            if (TrySide(
                    targetParty,
                    targetFormula,
                    originTarget,
                    originSource,
                    programs,
                    entityManager,
                    out var nextTarget))
                target = nextTarget;

            if (TrySide(
                    sourceParty,
                    sourceFormula,
                    originTarget,
                    originSource,
                    programs,
                    entityManager,
                    out var nextSource))
                source = nextSource;
        }

        static bool TrySide(
            int party,
            int formula,
            ulong originTarget,
            ulong originSource,
            FormulaProgram[] programs,
            EntityManager entityManager,
            out ulong unit)
        {
            unit = 0;
            if (formula >= 0)
            {
                if (!FormulaProgram.TryValue(
                        programs,
                        formula,
                        entityManager,
                        originTarget,
                        originSource,
                        out var value))
                    return false;

                unit = unchecked((ulong)value.m_rawValue);
                return true;
            }

            if (party == 1)
            {
                unit = originTarget;
                return true;
            }

            if (party == 2)
            {
                unit = originSource;
                return true;
            }

            return false;
        }
    }
}
