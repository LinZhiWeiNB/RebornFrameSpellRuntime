using Unity.Collections;
using Unity.Entities;

namespace RebornFrame.Spell
{
    public partial struct BuffLifecycleSystem
    {
        /// <summary>抽走当前步进请求并清空 Pending，再按时钟和请求号排序。</summary>
        private void DrainIterates(EntityManager entityManager, Entity singleton)
        {
            var pending =
                entityManager.GetBuffer<PendingBuffIterateRequest>(singleton);
            _iterates.Clear();
            for (var index = 0; index < pending.Length; index++) _iterates.Add(pending[index].Value);

            pending.Clear();
            _iterates.Sort();
        }

        /// <summary>对活着的实例执行步进。一条请求的 Steps 等于连续这么多次单步，中途结束就停。</summary>
        private void ProcessIterates(
            EntityManager entityManager,
            Entity singleton,
            BlobAssetReference<BuffCatalogBlob> catalog,
            BlobAssetReference<TagCatalogBlob> tags)
        {
            for (var requestIndex = 0; requestIndex < _iterates.Length; requestIndex++)
            {
                var request = _iterates[requestIndex];
                var unitIndex = IndexOf(request.UnitStableId);
                    if (unitIndex < 0) continue;

                    var entity = _units[unitIndex].Entity;
                    var instances = entityManager.GetBuffer<BuffInstanceElement>(entity);
                    var triggers = entityManager.GetBuffer<BuffTriggerStateElement>(entity);
                    for (var instanceIndex = 0; instanceIndex < instances.Length; instanceIndex++)
                    {
                        if (instances[instanceIndex].Alive == 0) continue;

                        for (var step = 0; step < request.Steps; step++)
                        {
                            if ((uint)instanceIndex >= (uint)instances.Length) break;

                            var instance = instances[instanceIndex];
                            if (instance.Alive == 0) break;

                            FirePeriodics(
                                entityManager,
                                singleton,
                                catalog,
                                tags,
                                entity,
                                triggers,
                                instance,
                                request);
                            instances = entityManager.GetBuffer<BuffInstanceElement>(entity);
                            if ((uint)instanceIndex >= (uint)instances.Length) break;

                            instance = instances[instanceIndex];
                            if (instance.Alive == 0) break;

                            if (ClockMatches(tags, request.ClockTag, instance.DurationClockTag, instance.DurationMatch))
                            {
                                Step(
                                    entityManager,
                                    singleton,
                                    catalog,
                                    entity,
                                    instances,
                                    instanceIndex,
                                    instance,
                                    request);
                            }
                        }
                    }

                    SpellCooldownClock.Advance(entityManager, entity, tags, request.ClockTag, request.Steps);
            }
        }

        /// <summary>未设置的匹配方式按向下。步进 Tag 是现场携带的 Tag，配置 Tag 是查询。</summary>
        private static bool ClockMatches(
            BlobAssetReference<TagCatalogBlob> tags,
            TagId stepped,
            TagId configured,
            TagMatch mode)
        {
            if (mode == TagMatch.None) mode = TagMatch.Downward;
            return TagCatalog.Matches(tags, stepped, configured, mode);
        }

        /// <summary>扣一次持续时间。调用前已经对上时长时钟 Tag。</summary>
        private void Step(
            EntityManager entityManager,
            Entity singleton,
            BlobAssetReference<BuffCatalogBlob> catalog,
            Entity entity,
            DynamicBuffer<BuffInstanceElement> instances,
            int instanceIndex,
            BuffInstanceElement instance,
            BuffIterateRequest request)
        {
            var durationStart = SpellDebug.Clock();
            var enqueueStart = SpellDebug.StructureEnqueue;
            try
            {
            instance = instances[instanceIndex];
            if (instance.Alive == 0
                || instance.DurationPolicy != BuffDurationPolicy.Duration)
                return;

            if (instance.DurationMode == BuffDurationMode.Shared)
            {
                // 共享时长只减实例上的一份，再写回每一层。
                var oldRemain = instance.SharedRemain;
                instance.SharedRemain--;
                instances[instanceIndex] = instance;
                MirrorSharedRemain(entityManager, entity, instance.InstanceId, instance.SharedRemain);
                if (instance.SharedRemain <= 0)
                {
                    Tombstone(
                        entityManager,
                        singleton,
                        catalog,
                        entity,
                        instanceIndex,
                        request.RequestId,
                        BuffRemoveReason.Expire,
                        true);
                    return;
                }

                PublishUpdate(
                    entityManager,
                    singleton,
                    catalog,
                    entity,
                    instance,
                    request.RequestId,
                    BuffUpdateReason.RemainChanged,
                    instance.StackCount,
                    instance.StackCount,
                    oldRemain,
                    instance.SharedRemain);
                return;
            }

            StepLayers(
                entityManager,
                singleton,
                catalog,
                entity,
                instanceIndex,
                request);
            }
            finally
            {
                SpellDebug.StructureDuration += ExcludingEnqueue(durationStart, enqueueStart);
            }
        }

        /// <summary>按层 ID 顺序扣独立时长。前面的层到期只退层，最后一层才结束整个实例。</summary>
        private void StepLayers(
            EntityManager entityManager,
            Entity singleton,
            BlobAssetReference<BuffCatalogBlob> catalog,
            Entity entity,
            int instanceIndex,
            BuffIterateRequest request)
        {
            var instance =
                entityManager.GetBuffer<BuffInstanceElement>(entity)[instanceIndex];
            var layers =
                entityManager.GetBuffer<BuffLayerStateElement>(entity);
            _layerIds.Clear();
            // 先记下本步要扣的层，避免边删边遍历。
            for (var index = 0; index < layers.Length; index++)
            {
                var layer = layers[index];
                if (layer.InstanceId == instance.InstanceId)
                    _layerIds.Add(layer.LayerId);
            }

            _layerIds.Sort();
            // 同一层可能只改了剩余时间。全部层走完后，若实例还活着再发一次剩余变化。
            var remainChanged = false;
            for (var index = 0; index < _layerIds.Length; index++)
            {
                instance = entityManager.GetBuffer<BuffInstanceElement>(entity)[instanceIndex];
                if (instance.Alive == 0) return;

                layers = entityManager.GetBuffer<BuffLayerStateElement>(entity);
                var layerIndex = FindLayer(layers, instance.InstanceId, _layerIds[index]);
                if (layerIndex < 0) continue;

                var layer = layers[layerIndex];
                var oldRemain = layer.Remain;
                layer.Remain--;
                layers[layerIndex] = layer;
                if (layer.Remain > 0)
                {
                    remainChanged = true;
                    continue;
                }

                var aliveLayers = CountLayers(layers, instance.InstanceId);
                if (aliveLayers <= 1)
                {
                    // 最后一层到期，结束整个实例，不再继续后面的层。
                    Tombstone(
                        entityManager,
                        singleton,
                        catalog,
                        entity,
                        instanceIndex,
                        request.RequestId,
                        BuffRemoveReason.Expire,
                        true);
                    return;
                }

                layers.RemoveAtSwapBack(layerIndex);
                instance.StackCount = aliveLayers - 1;
                var instances =
                    entityManager.GetBuffer<BuffInstanceElement>(entity);
                instances[instanceIndex] = instance;
                PublishUpdate(
                    entityManager,
                    singleton,
                    catalog,
                    entity,
                    instance,
                    request.RequestId,
                    BuffUpdateReason.StackRemoved,
                    aliveLayers,
                    instance.StackCount,
                    oldRemain,
                    0);
            }

            if (!remainChanged) return;

            instance = entityManager.GetBuffer<BuffInstanceElement>(entity)[instanceIndex];
            if (instance.Alive == 0) return;

            PublishUpdate(
                entityManager,
                singleton,
                catalog,
                entity,
                instance,
                request.RequestId,
                BuffUpdateReason.RemainChanged,
                instance.StackCount,
                instance.StackCount,
                0,
                0);
        }

        /// <summary>推进 Kind 为 1 的周期触发。剩余降到 0 时触发并重置为间隔。</summary>
        private void FirePeriodics(
            EntityManager entityManager,
            Entity singleton,
            BlobAssetReference<BuffCatalogBlob> catalog,
            BlobAssetReference<TagCatalogBlob> tags,
            Entity entity,
            DynamicBuffer<BuffTriggerStateElement> triggers,
            BuffInstanceElement instance,
            BuffIterateRequest request)
        {
            ref var definition = ref catalog.Value.Definitions[instance.DefinitionIndex];
            if (definition.PeriodicCount == 0) return;

            for (var index = 0; index < triggers.Length; index++)
            {
                var trigger = triggers[index];
                if (trigger.InstanceId != instance.InstanceId
                    || trigger.Kind != 1
                    || !ClockMatches(tags, request.ClockTag, trigger.ClockTag, trigger.Match))
                    continue;

                trigger.Remain--;
                if (trigger.Remain <= 0)
                {
                    trigger.Remain = trigger.Interval;
                    triggers[index] = trigger;
                    AddEvent(entityManager, entity, new BuffResolvedEvent
                    {
                        RequestId = request.RequestId,
                        Kind = BuffResolvedEventKind.Triggered,
                        InstanceId = instance.InstanceId,
                        DefinitionId = instance.DefinitionId,
                        TargetStableId = instance.TargetStableId,
                        SourceStableId = instance.SourceStableId,
                        OldStack = instance.StackCount,
                        NewStack = instance.StackCount
                    });
                    ref var periodic = ref catalog.Value.PeriodicTriggers[
                        definition.PeriodicStart + trigger.TriggerOrdinal];
                    QueueEffects(
                        entityManager,
                        singleton,
                        catalog,
                        periodic.EffectStart,
                        periodic.EffectCount,
                        new BuffEffectQueue
                        {
                            CauseRequestId = request.RequestId,
                            Phase = BuffEffectPhase.Trigger,
                            Instance = instance,
                            TriggerOrdinal = trigger.TriggerOrdinal
                        });
                }
                else
                {
                    triggers[index] = trigger;
                }
            }
        }

        /// <summary>按实例和层 ID 查找层行。</summary>
        /// <returns>层下标。不存在时为 -1。</returns>
        private static int FindLayer(DynamicBuffer<BuffLayerStateElement> layers, long instanceId, int layerId)
        {
            for (var index = 0; index < layers.Length; index++)
            {
                var layer = layers[index];
                if (layer.InstanceId == instanceId && layer.LayerId == layerId) return index;
            }

            return -1;
        }

        /// <summary>统计一个实例还挂着的层数，包含剩余为 0 但尚未删除的层。</summary>
        /// <returns>层数。</returns>
        private static int CountLayers(DynamicBuffer<BuffLayerStateElement> layers, long instanceId)
        {
            var count = 0;
            for (var index = 0; index < layers.Length; index++)
                if (layers[index].InstanceId == instanceId)
                    count++;

            return count;
        }

        /// <summary>把共享剩余写到该实例的每一层，让层上的剩余和实例一致。</summary>
        private static void MirrorSharedRemain(
            EntityManager entityManager,
            Entity entity,
            long instanceId,
            int remain)
        {
            var layers =
                entityManager.GetBuffer<BuffLayerStateElement>(entity);
            for (var index = 0; index < layers.Length; index++)
            {
                var layer = layers[index];
                if (layer.InstanceId != instanceId) continue;

                layer.Remain = remain;
                layers[index] = layer;
            }
        }
    }
}