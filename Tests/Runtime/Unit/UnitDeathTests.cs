using System.Collections.Generic;
using NUnit.Framework;
using Unity.Entities;

namespace RebornFrame.Spell.Tests
{
    /// <summary>阵亡只入队，回收在 tick 开始时摘掉运行时内容并留下实体。</summary>
    public sealed class UnitDeathTests
    {
        private static readonly AttributeId Power = AttributeId.Combine(1, 1);
        private static readonly TagId Mark = TagId.Combine(1, 9);

        /// <summary>验证声明不会立刻改单位，回收会撤回它挂出的修改器和施法标记。</summary>
        [Test]
        public void DeclareDead_RecyclesRuntimeStateOnNextTick()
        {
            var world = new World(nameof(DeclareDead_RecyclesRuntimeStateOnNextTick));
            var startup = new SpellStartup();
            try
            {
                startup.AddAttributes(new[]
                {
                    new AttributeDefinition
                    {
                        Id = Power,
                        ValueKind = AttributeValueKind.Int32,
                        Behavior = AttributeBehavior.Numeric
                    }
                });
                startup.AddAttributeLayout(new[] { new UnitAttributePresetEntry { Id = Power } });
                startup.Start(world);

                var entityManager = world.EntityManager;
                var dead = entityManager.CreateEntity();
                var live = entityManager.CreateEntity();
                entityManager.AddComponent<UnitViewMarker>(dead);
                startup.InitializeUnit(dead, 1);
                startup.InitializeUnit(live, 2);
                var initials = new List<UnitAttributeInitial>
                {
                    new UnitAttributeInitial { Id = Power, Raw = 10 }
                };
                AttributeAccess.ApplyInitials(entityManager, dead, initials);
                AttributeAccess.ApplyInitials(entityManager, live, initials);
                Assert.IsTrue(AttributeAccess.TrySetModifier(
                    entityManager,
                    live,
                    Power,
                    41,
                    AttributeModifierChannel.ExtraAdd,
                    5));
                entityManager.GetBuffer<BuffOwnedAttributeTarget>(dead).Add(new BuffOwnedAttributeTarget
                {
                    InstanceId = 41,
                    TargetStableId = 2
                });
                startup.Tick(0);

                Assert.IsTrue(AttributeAccess.TryRead(entityManager, live, Power, out var boosted));
                Assert.AreEqual(15, boosted.CurrentBits);
                entityManager.GetBuffer<SpellInstanceElement>(dead).Add(new SpellInstanceElement
                {
                    InstanceId = 7,
                    OwnerStableId = 1,
                    CastMark = 3
                });
                entityManager.GetBuffer<GameplayTagContribution>(live).Add(new GameplayTagContribution
                {
                    Tag = Mark,
                    SourceKind = GameplayTagSourceKind.SpellCast,
                    SourceId = 3
                });
                entityManager.GetBuffer<BuffOwnedAttributeTarget>(live).Add(new BuffOwnedAttributeTarget
                {
                    InstanceId = 8,
                    TargetStableId = 1
                });

                Assert.IsTrue(startup.TryDeclareDead(1));
                Assert.IsTrue(startup.TryDeclareDead(1));
                Assert.IsFalse(startup.TryDeclareDead(0));
                Assert.IsFalse(UnitAccess.TryDeclareDead(entityManager, 99));
                Assert.IsTrue(entityManager.HasComponent<SpellStableId>(dead));

                startup.Tick(1);

                Assert.IsTrue(entityManager.Exists(dead));
                Assert.IsTrue(entityManager.HasComponent<UnitViewMarker>(dead));
                Assert.IsFalse(entityManager.HasComponent<SpellStableId>(dead));
                Assert.IsFalse(entityManager.HasComponent<AttributeLayoutReference>(dead));
                Assert.IsFalse(entityManager.HasBuffer<SpellInstanceElement>(dead));
                Assert.IsFalse(entityManager.HasBuffer<BuffInstanceElement>(dead));
                Assert.IsFalse(startup.TryDeclareDead(1));
                Assert.IsTrue(entityManager.HasComponent<SpellStableId>(live));
                Assert.IsFalse(AttributeAccess.TryGetModifierContribution(
                    entityManager,
                    live,
                    41,
                    Power,
                    AttributeModifierChannel.ExtraAdd,
                    out _,
                    out _));
                Assert.IsTrue(AttributeAccess.TryRead(entityManager, live, Power, out var restored));
                Assert.AreEqual(10, restored.CurrentBits);
                Assert.AreEqual(0, entityManager.GetBuffer<BuffOwnedAttributeTarget>(live).Length);
                var tags = entityManager.GetBuffer<GameplayTagContribution>(live);
                for (var index = 0; index < tags.Length; index++)
                    Assert.IsFalse(tags[index].SourceKind == GameplayTagSourceKind.SpellCast
                                   && tags[index].SourceId == 3);
            }
            finally
            {
                startup.Dispose();
                world.Dispose();
            }
        }

        /// <summary>验证判断组里的声明会在同一次 tick 的回收中生效。</summary>
        [Test]
        public void JudgmentGroup_DeclaresDeathBeforeRecycle()
        {
            var world = new World(nameof(JudgmentGroup_DeclaresDeathBeforeRecycle));
            var startup = new SpellStartup();
            try
            {
                startup.Start(world);
                var entityManager = world.EntityManager;
                var dead = entityManager.CreateEntity();
                startup.InitializeUnit(dead, 1);
                var group = world.GetExistingSystemManaged<UnitDeathJudgmentSystemGroup>();
                group.AddSystemToUpdateList(world.GetOrCreateSystem<DeclareStableOneDeadSystem>());

                startup.Tick(0);

                Assert.IsTrue(entityManager.Exists(dead));
                Assert.IsFalse(entityManager.HasComponent<SpellStableId>(dead));
            }
            finally
            {
                startup.Dispose();
                world.Dispose();
            }
        }
    }

    /// <summary>测试用的外部表现标记。回收不能拆掉它。</summary>
    internal struct UnitViewMarker : IComponentData
    {
    }

    /// <summary>在判断窗口把稳定 ID 1 声明为阵亡。</summary>
    [DisableAutoCreation]
    internal partial struct DeclareStableOneDeadSystem : ISystem
    {
        /// <summary>声明稳定 ID 1 阵亡。</summary>
        /// <param name="state">系统状态。</param>
        public void OnUpdate(ref SystemState state)
        {
            UnitAccess.TryDeclareDead(state.EntityManager, 1);
        }
    }
}
