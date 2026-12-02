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
        ///     属性可以写明取哪一份值。不认识的取值编译失败。
        /// </summary>
        [Test]
        public void AttributeSelector_CompilesKnownModes()
        {
            Assert.IsTrue(FormulaProgram.TryCompile("属性(目标, 1:2)", out _, out _));
            Assert.IsTrue(FormulaProgram.TryCompile("属性(目标, 1:2, 当前)", out _, out _));
            Assert.IsTrue(FormulaProgram.TryCompile("属性(目标, 1:2, 基础)", out _, out _));
            Assert.IsTrue(FormulaProgram.TryCompile("属性(目标, 1:2, 最终)", out _, out _));
            Assert.IsTrue(FormulaProgram.TryCompile("属性(目标, 1:2, 基础最大)", out _, out _));
            Assert.IsTrue(FormulaProgram.TryCompile("属性(目标, 1:2, 最终最大)", out _, out _));
            Assert.IsTrue(FormulaProgram.TryCompile("属性(来源, 1:2, 当前)", out _, out _));
            Assert.IsTrue(FormulaProgram.TryCompile("标签(目标, 1:2)", out _, out _));
            Assert.IsFalse(FormulaProgram.TryCompile("属性(1:2)", out _, out _));
            Assert.IsFalse(FormulaProgram.TryCompile("标签(1:2)", out _, out _));
            Assert.IsFalse(FormulaProgram.TryCompile("属性(目标, 1:2, 没有)", out _, out _));
            Assert.IsFalse(FormulaProgram.TryCompile("属性(别人, 1:2)", out _, out _));
        }

        /// <summary>
        ///     层数和剩余步数直接读这次效果，不查单位。
        /// </summary>
        [Test]
        public void BuffNumbers_ReadTheRequest()
        {
            var request = new BuffEffectRequest
            {
                StackCount = 3,
                OldStackCount = 1,
                Remain = 4,
                OldRemain = 9
            };
            var context = new BuffEffectContext(default, request);
            Assert.IsTrue(FormulaProgram.TryEvaluate("层数 * 10 + 剩余", in context, out var value));
            Assert.AreEqual(new Fixed64(34), value);
            Assert.IsTrue(FormulaProgram.TryEvaluate("原层数 + 原剩余", in context, out var previous));
            Assert.AreEqual(new Fixed64(10), previous);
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
