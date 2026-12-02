using FixedMathSharp;
using NUnit.Framework;

namespace RebornFrame.Spell.Tests
{
    /// <summary>
    ///     公式编译成定点指令后按栈计算，自定义元素走静态方法。
    /// </summary>
    public sealed class FormulaTests
    {
        /// <summary>
        ///     验证加减乘除、括号和百分号。
        /// </summary>
        [Test]
        public void Arithmetic_UsesFixedPoint()
        {
            var context = default(BuffEffectContext);
            Assert.IsTrue(FormulaProgram.TryEvaluate("(2 + 3) * 4", in context, out var product));
            Assert.AreEqual(new Fixed64(20), product);
            Assert.IsTrue(FormulaProgram.TryEvaluate("8 / 2 - 1", in context, out var quotient));
            Assert.AreEqual(new Fixed64(3), quotient);
            Assert.IsTrue(FormulaProgram.TryEvaluate("120% * 10", in context, out var percent));
            Assert.AreEqual(new Fixed64(12), percent);
        }

        /// <summary>
        ///     验证除以 0 和写错的源码不会算出值。
        /// </summary>
        [Test]
        public void Invalid_DoesNotEvaluate()
        {
            var context = default(BuffEffectContext);
            Assert.IsFalse(FormulaProgram.TryEvaluate("1 / 0", in context, out _));
            Assert.IsFalse(FormulaProgram.TryCompile("2 +", out _, out _));
            Assert.IsFalse(FormulaProgram.TryCompile("属性(", out _, out _));
        }

        /// <summary>
        ///     验证项目元素按静态方法插入参数。
        /// </summary>
        [Test]
        public void CustomElement_CallsStaticMethod()
        {
            FormulaElements.Collect(typeof(FormulaTests).Assembly);
            var context = default(BuffEffectContext);
            Assert.IsTrue(FormulaProgram.TryEvaluate("双倍(3)", in context, out var doubled));
            Assert.AreEqual(new Fixed64(6), doubled);
            Assert.IsTrue(FormulaProgram.TryEvaluate("双倍(1 + 2) + 1", in context, out var mixed));
            Assert.AreEqual(new Fixed64(7), mixed);
        }

        /// <summary>测试用公式元素。把第一个参数加一次。</summary>
        [FormulaElement(9, 1, "双倍")]
        public static Fixed64 Double(FormulaArgs args, FormulaInputs inputs)
        {
            return inputs.Count == 0 ? Fixed64.Zero : inputs[0] + inputs[0];
        }
    }
}
