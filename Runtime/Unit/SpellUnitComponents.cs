using Unity.Collections;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     单位进入技能运行时后固定拥有的组件。种类在第一次使用时确定，不随单位预设变化。
    ///     <see cref="ComponentTypeSet" /> 最多 15 种，所以拆成两份，批量添加时各搬一次 chunk。
    /// </summary>
    internal static class SpellUnitComponents
    {
        private static ComponentTypeSet _first;
        private static ComponentTypeSet _second;
        private static ComponentTypeSet _conditions;
        private static bool _ready;

        /// <summary>给一个已经存在的单位挂上全部运行时组件。缓冲是空的，数值由调用方写入。</summary>
        /// <param name="entityManager">单位所在 World 的实体管理器。</param>
        /// <param name="entity">待挂载的单位。</param>
        public static void Add(EntityManager entityManager, Entity entity)
        {
            EnsureSets();
            entityManager.AddComponent(entity, in _first);
            entityManager.AddComponent(entity, in _second);
        }

        /// <summary>给同一批单位挂上全部运行时组件。相同原原型的单位一起搬进目标 chunk。</summary>
        /// <param name="entityManager">单位所在 World 的实体管理器。</param>
        /// <param name="entities">这一批单位。调用方保证都还没有运行时组件。</param>
        public static void Add(EntityManager entityManager, NativeArray<Entity> entities)
        {
            EnsureSets();
            entityManager.AddComponent(entities, in _first);
            entityManager.AddComponent(entities, in _second);
        }

        /// <summary>
        ///     卸下这一批单位的运行时组件。没有的组件会跳过，游戏自己的组件留在实体上。
        ///     条件缓冲不在固定两组里，有过条件检查的单位再单独搬一次。
        /// </summary>
        /// <param name="entityManager">单位所在 World 的实体管理器。</param>
        /// <param name="entities">这一批已经结束模拟的单位。</param>
        public static void Remove(EntityManager entityManager, NativeArray<Entity> entities)
        {
            if (entities.Length == 0) return;

            EnsureSets();
            entityManager.RemoveComponent(entities, in _first);
            entityManager.RemoveComponent(entities, in _second);
            entityManager.RemoveComponent(entities, in _conditions);
        }

        private static void EnsureSets()
        {
            if (_ready) return;

            _first = new ComponentTypeSet(new[]
            {
                ComponentType.ReadWrite<AttributeLayoutReference>(),
                ComponentType.ReadWrite<AttributeModifierContribution>(),
                ComponentType.ReadWrite<AttributeModifierHeapNode>(),
                ComponentType.ReadWrite<AttributeModifierState>(),
                ComponentType.ReadWrite<AttributeRequestEventSequence>(),
                ComponentType.ReadWrite<PendingAttributeCurrentValueRequest>(),
                ComponentType.ReadWrite<AttributeCurrentValueRequest>(),
                ComponentType.ReadWrite<AttributeValueSlot>(),
                ComponentType.ReadWrite<AttributeResolvedEventDraft>(),
                ComponentType.ReadWrite<PendingAttributeRequestTag>(),
                ComponentType.ReadWrite<AttributeRequestTag>(),
                ComponentType.ReadWrite<AttributeResolvedEvent>(),
                ComponentType.ReadWrite<AttributeResolvedEventTag>(),
                ComponentType.ReadWrite<SpellStableId>(),
                ComponentType.ReadWrite<BuffInstanceElement>(),
            });
            _second = new ComponentTypeSet(new[]
            {
                ComponentType.ReadWrite<BuffLayerStateElement>(),
                ComponentType.ReadWrite<BuffTriggerStateElement>(),
                ComponentType.ReadWrite<GameplayTagContribution>(),
                ComponentType.ReadWrite<BuffOwnedAttributeTarget>(),
                ComponentType.ReadWrite<BuffResolvedEvent>(),
                ComponentType.ReadWrite<SpellInstanceElement>(),
                ComponentType.ReadWrite<SpellAimByteElement>(),
                ComponentType.ReadWrite<SpellCooldownElement>(),
                ComponentType.ReadWrite<SpellEventCooldownElement>(),
                ComponentType.ReadWrite<SpellResolvedEvent>(),
            });
            _conditions = new ComponentTypeSet(new[]
            {
                ComponentType.ReadWrite<ConditionCheckElement>(),
                ComponentType.ReadWrite<ConditionParameterElement>(),
                ComponentType.ReadWrite<ConditionResultElement>(),
            });
            _ready = true;
        }
    }
}
