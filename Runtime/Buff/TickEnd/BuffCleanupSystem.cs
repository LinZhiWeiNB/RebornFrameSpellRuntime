using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     在效果分发之后清理墓碑实例的修改器、Tag 和子状态。实例行留到下一拍开头。
    /// </summary>
    [DisableAutoCreation]
    [UpdateInGroup(typeof(BuffPipelineSystemGroup))]
    [UpdateAfter(typeof(BuffEffectDispatchSystemGroup))]
    [UpdateBefore(typeof(BuffEventConsumerSystemGroup))]
    public partial struct BuffCleanupSystem : ISystem
    {
        /// <summary>
        ///     按上一拍的墓碑把实例行移出列表，然后清空名单。缓冲已经卸掉的单位只跳过。
        /// </summary>
        /// <param name="entityManager">当前 World 的实体管理器。</param>
        /// <param name="singleton">挂着墓碑名单的目录实体。</param>
        public static void ReleaseRows(EntityManager entityManager, Entity singleton)
        {
            if (!entityManager.HasBuffer<BuffTombstone>(singleton)) return;

            var tombstones = entityManager.GetBuffer<BuffTombstone>(singleton);
            for (var index = 0; index < tombstones.Length; index++)
            {
                var tombstone = tombstones[index];
                if (!entityManager.Exists(tombstone.Target)
                    || !entityManager.HasBuffer<BuffInstanceElement>(tombstone.Target))
                    continue;

                var instances = entityManager.GetBuffer<BuffInstanceElement>(tombstone.Target);
                for (var instanceIndex = instances.Length - 1; instanceIndex >= 0; instanceIndex--)
                    if (instances[instanceIndex].InstanceId == tombstone.InstanceId)
                        instances.RemoveAtSwapBack(instanceIndex);
            }

            entityManager.GetBuffer<BuffTombstone>(singleton).Clear();
        }

        /// <summary>
        ///     按墓碑入队顺序清理实例所有权。实例行留在列表里。
        /// </summary>
        /// <param name="state">系统状态。</param>
        public void OnUpdate(ref SystemState state)
        {
            var entityManager = state.EntityManager;
            using var query =
                entityManager.CreateEntityQuery(ComponentType.ReadOnly<BuffTombstone>());
            if (query.CalculateEntityCount() != 1) return;

            var singleton = query.GetSingletonEntity();
            var tombstones =
                entityManager.GetBuffer<BuffTombstone>(singleton);
            for (var index = 0; index < tombstones.Length; index++)
            {
                var tombstone = tombstones[index];
                if (!entityManager.Exists(tombstone.Target)) continue;

                RemoveModifiers(entityManager, tombstone.Target, tombstone.InstanceId);
                RemoveContributions(entityManager, tombstone.Target, tombstone.InstanceId);
                RemoveOwned(entityManager, tombstone.Target, tombstone.InstanceId);
                var triggers =
                    entityManager.GetBuffer<BuffTriggerStateElement>(tombstone.Target);
                for (var triggerIndex = triggers.Length - 1; triggerIndex >= 0; triggerIndex--)
                    if (triggers[triggerIndex].InstanceId == tombstone.InstanceId)
                        triggers.RemoveAtSwapBack(triggerIndex);

                if (entityManager.HasBuffer<BuffEventSubscriptionElement>(tombstone.Target))
                {
                    var subscriptions =
                        entityManager.GetBuffer<BuffEventSubscriptionElement>(tombstone.Target);
                    for (var subscriptionIndex = subscriptions.Length - 1;
                         subscriptionIndex >= 0;
                         subscriptionIndex--)
                        if (subscriptions[subscriptionIndex].InstanceId == tombstone.InstanceId)
                            subscriptions.RemoveAtSwapBack(subscriptionIndex);
                }

                if (entityManager.HasBuffer<WorldBuffEventSubscription>(singleton))
                {
                    var world = entityManager.GetBuffer<WorldBuffEventSubscription>(singleton);
                    for (var worldIndex = world.Length - 1; worldIndex >= 0; worldIndex--)
                        if (world[worldIndex].InstanceId == tombstone.InstanceId)
                            world.RemoveAtSwapBack(worldIndex);
                }

                var layers =
                    entityManager.GetBuffer<BuffLayerStateElement>(tombstone.Target);
                for (var layerIndex = layers.Length - 1; layerIndex >= 0; layerIndex--)
                    if (layers[layerIndex].InstanceId == tombstone.InstanceId)
                        layers.RemoveAtSwapBack(layerIndex);
            }
        }

        private static void RemoveModifiers(EntityManager entityManager, Entity entity, long instanceId)
        {
            var owned =
                entityManager.GetBuffer<BuffOwnedAttributeTarget>(entity);
            for (var index = 0; index < owned.Length; index++)
            {
                var target = owned[index];
                if (target.InstanceId != instanceId) continue;

                var laterDuplicate = false;
                for (var later = index + 1; later < owned.Length; later++)
                {
                    var other = owned[later];
                    if (other.InstanceId == instanceId && other.TargetStableId == target.TargetStableId)
                    {
                        laterDuplicate = true;
                        break;
                    }
                }

                if (laterDuplicate
                    || !BuffEffectSystems.TryFindStableId(
                        entityManager,
                        target.TargetStableId,
                        out var attributeEntity))
                    continue;

                AttributeAccess.TryRemoveModifiersByBuff(
                    entityManager,
                    attributeEntity,
                    instanceId);
            }
        }

        private static void RemoveContributions(EntityManager entityManager, Entity entity, long instanceId)
        {
            var tags =
                entityManager.GetBuffer<GameplayTagContribution>(entity);
            for (var index = tags.Length - 1; index >= 0; index--)
            {
                var tag = tags[index];
                if (tag.SourceKind == GameplayTagSourceKind.Buff && tag.SourceId == instanceId)
                {
                    SpellDebug.Report(new SpellDebugNotice
                    {
                        Step = SpellDebugStep.TagRemoved,
                        InstanceId = instanceId,
                        TargetId = entityManager.HasComponent<SpellStableId>(entity)
                            ? entityManager.GetComponentData<SpellStableId>(entity).Value
                            : 0,
                        TagId = tag.Tag.Value,
                        Reason = (byte)GameplayTagSourceKind.Buff
                    });
                    tags.RemoveAtSwapBack(index);
                }
            }
        }

        private static void RemoveOwned(EntityManager entityManager, Entity entity, long instanceId)
        {
            var owned =
                entityManager.GetBuffer<BuffOwnedAttributeTarget>(entity);
            for (var index = owned.Length - 1; index >= 0; index--)
                if (owned[index].InstanceId == instanceId)
                    owned.RemoveAtSwapBack(index);
        }
    }
}