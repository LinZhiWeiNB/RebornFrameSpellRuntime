using System;
using FixedMathSharp;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;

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
            Assert.IsFalse(FormulaProgram.TryCompile("目标 == 0", out _, out _));
            Assert.IsFalse(FormulaProgram.TryCompile("目标 > 来源", out _, out _));
        }

        /// <summary>
        ///     属性可以写明取哪一份值。不认识的取值编译失败。
        /// </summary>
        [Test]
        public void AttributeSelector_CompilesKnownModes()
        {
            Assert.IsTrue(FormulaProgram.TryCompile("属性(目标, 1:2)", out _, out _));
            Assert.IsTrue(FormulaProgram.TryCompile("属性编号(1:2)", out _, out _));
            var context = default(BuffEffectContext);
            Assert.IsTrue(FormulaProgram.TryEvaluate("属性编号(1:2) == 属性编号(1:2)", in context, out var sameId));
            Assert.AreEqual(Fixed64.One, sameId);
            Assert.IsTrue(FormulaProgram.TryEvaluate("属性编号(1:2)", in context, out var idBits));
            Assert.AreEqual(unchecked((long)AttributeId.Combine(1, 2).Value), idBits.m_rawValue);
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
            var fields = new[] { "甲", "乙" };
            Assert.IsTrue(FormulaProgram.TryCompile("属性(事件.甲, 1:2, 当前)", fields, out _, out _));
            Assert.IsTrue(FormulaProgram.TryCompile("属性(事件.乙, 1:2)", fields, out _, out _));
            Assert.IsTrue(FormulaProgram.TryCompile("标签(事件.甲, 8:1)", fields, out _, out _));
            Assert.IsFalse(FormulaProgram.TryCompile("属性(事件.丙, 1:2)", fields, out _, out _));
        }

        /// <summary>目标和来源单独出现时给出稳定编号的原始位。</summary>
        [Test]
        public void PartyNames_PushStableIdBits()
        {
            var context = new BuffEffectContext(
                default,
                new BuffEffectRequest { TargetStableId = 7, SourceStableId = 9 });
            Assert.IsTrue(FormulaProgram.TryEvaluate("目标", in context, out var target));
            Assert.AreEqual(7L, target.m_rawValue);
            Assert.IsTrue(FormulaProgram.TryEvaluate("来源", in context, out var source));
            Assert.AreEqual(9L, source.m_rawValue);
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
        ///     比较和 & | ! 的优先级低于比较。大于 0 才算条件成立，除以 0 视为假。
        /// </summary>
        [Test]
        public void Condition_UsesComparisonAndLogic()
        {
            var context = default(BuffEffectContext);
            Assert.IsTrue(FormulaProgram.TryCompile("2 > 1 & 3 <= 3 | 0", out var program, out _));
            Assert.IsTrue(program.TryPass(in context));
            Assert.IsTrue(FormulaProgram.TryCompile("!(1 > 2)", out var negated, out _));
            Assert.IsTrue(negated.TryPass(in context));
            Assert.IsTrue(FormulaProgram.TryCompile("1 & 0", out var failed, out _));
            Assert.IsFalse(failed.TryPass(in context));
            Assert.IsTrue(FormulaProgram.TryCompile("1 / 0", out var broken, out _));
            Assert.IsFalse(broken.TryPass(in context));
            Assert.IsTrue(FormulaProgram.TryCompile("目标 != 来源", out var other, out _));
            Assert.IsTrue(other.TryPass(in context));
            Assert.IsTrue(FormulaProgram.TryCompile("目标 == 来源", out var same, out _));
            Assert.IsFalse(same.TryPass(in context));
        }

        /// <summary>
        ///     单位布局里没有的属性让整段公式得到 0。有这个属性的布局仍按公式计算。
        ///     两套布局的槽位缓存都在这次计算时才建立。
        /// </summary>
        [Test]
        public void MissingAttribute_ReturnsZero()
        {
            var presentId = AttributeId.Combine(1, 2);
            var missingId = AttributeId.Combine(9, 9);
            var catalog = AttributeCatalog.Build(
                new[] { Definition(presentId), Definition(missingId) },
                Allocator.Persistent);
            var narrow = AttributeCatalog.BuildLayout(
                catalog,
                new[] { new UnitAttributePresetEntry { Id = presentId } },
                Allocator.Persistent);
            var wide = AttributeCatalog.BuildLayout(
                catalog,
                new[]
                {
                    new UnitAttributePresetEntry { Id = presentId },
                    new UnitAttributePresetEntry { Id = missingId }
                },
                Allocator.Persistent);
            using var world = new World("FormulaLayout");
            try
            {
                var entityManager = world.EntityManager;
                AttributeAccess.CreateCatalogSingleton(entityManager, catalog);
                var narrowUnit = entityManager.CreateEntity();
                var wideUnit = entityManager.CreateEntity();
                AttributeAccess.InitializeUnit(entityManager, narrowUnit, narrow);
                AttributeAccess.InitializeUnit(entityManager, wideUnit, wide);
                entityManager.AddComponentData(narrowUnit, new SpellStableId { Value = 1 });
                entityManager.AddComponentData(wideUnit, new SpellStableId { Value = 2 });
                SpellStableIdIndex.Synchronize(entityManager);

                var missingContext = new BuffEffectContext(
                    entityManager,
                    new BuffEffectRequest { TargetStableId = 1 });
                Assert.IsTrue(FormulaProgram.TryEvaluate("属性(目标, 9:9) + 4", in missingContext, out var missing));
                Assert.AreEqual(Fixed64.Zero, missing);

                var presentContext = new BuffEffectContext(
                    entityManager,
                    new BuffEffectRequest { TargetStableId = 2 });
                Assert.IsTrue(FormulaProgram.TryEvaluate("属性(目标, 9:9) + 4", in presentContext, out var present));
                Assert.AreEqual(new Fixed64(4), present);

                BuffEventScope.Begin(
                    new[]
                    {
                        new BuffEventField("持有者", false),
                        new BuffEventField("旁观者", false)
                    },
                    new[] { unchecked((long)2UL), unchecked((long)2UL) });
                Assert.IsTrue(
                    FormulaProgram.TryEvaluate("属性(事件.持有者, 1:2) + 4", in missingContext, out var holder));
                Assert.AreEqual(new Fixed64(4), holder);
                Assert.IsTrue(
                    FormulaProgram.TryEvaluate("属性(事件.旁观者, 1:2) + 4", in missingContext, out var other));
                Assert.AreEqual(new Fixed64(4), other);
            }
            finally
            {
                BuffEventScope.End();
                AttributeLayoutIndex.Clear();
                FormulaProgram.ClearCache();
                narrow.Dispose();
                wide.Dispose();
                catalog.Dispose();
            }
        }

        static AttributeDefinition Definition(AttributeId id)
        {
            return new AttributeDefinition
            {
                Id = id,
                ValueKind = AttributeValueKind.Int32,
                Behavior = AttributeBehavior.Numeric
            };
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
