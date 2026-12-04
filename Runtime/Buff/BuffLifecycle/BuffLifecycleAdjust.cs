using Unity.Collections;
using Unity.Entities;

namespace RebornFrame.Spell
{
    public partial struct BuffLifecycleSystem
    {
        /// <summary>
        ///     应用分发期间提交的改层和刷新。没有请求时返回 false。
        /// </summary>
        /// <param name="entityManager">当前 World 的实体管理器。</param>
        /// <returns>至少处理了一条请求时为 true。</returns>
        private bool DrainAdjustments(EntityManager entityManager)
        {
            using var query =
                entityManager.CreateEntityQuery(ComponentType.ReadOnly<BuffCatalogReference>());
            if (query.CalculateEntityCount() != 1) return false;

            var singleton = query.GetSingletonEntity();
            var stacks = entityManager.GetBuffer<PendingBuffStackRequest>(singleton);
            var refreshes = entityManager.GetBuffer<PendingBuffRefreshRequest>(singleton);
            if (stacks.Length == 0 && refreshes.Length == 0) return false;

            var stackCopy = new NativeList<PendingBuffStackRequest>(stacks.Length, Allocator.Temp);
            for (var index = 0; index < stacks.Length; index++) stackCopy.Add(stacks[index]);

            stacks.Clear();
            var refreshCopy = new NativeList<PendingBuffRefreshRequest>(refreshes.Length, Allocator.Temp);
            for (var index = 0; index < refreshes.Length; index++) refreshCopy.Add(refreshes[index]);

            refreshes.Clear();
            var catalog = entityManager.GetComponentData<BuffCatalogReference>(singleton).Value;
            var logicTick = entityManager.GetComponentData<BuffSimulationState>(singleton).LogicTick;
            var ids = new NativeList<long>(4, Allocator.Temp);
            BeginEnqueue(entityManager, singleton);
            try
            {
                for (var index = 0; index < stackCopy.Length; index++)
                {
                    var request = stackCopy[index];
                    var unitIndex = IndexOf(request.SubjectStableId);
                    if (unitIndex < 0) continue;

                    var entity = _units[unitIndex].Entity;
                    CollectInstances(entityManager, entity, request.BuffId, request.SelfInstanceId, ids);
                    for (var idIndex = 0; idIndex < ids.Length; idIndex++)
                    {
                        ApplyStackDelta(
                            entityManager,
                            singleton,
                            catalog,
                            entity,
                            ids[idIndex],
                            request.Delta,
                            request.LayerSourceStableId,
                            request.RequestId,
                            logicTick);
                    }
                }

                for (var index = 0; index < refreshCopy.Length; index++)
                {
                    var request = refreshCopy[index];
                    var unitIndex = IndexOf(request.SubjectStableId);
                    if (unitIndex < 0) continue;

                    var entity = _units[unitIndex].Entity;
                    CollectInstances(entityManager, entity, request.BuffId, request.SelfInstanceId, ids);
                    for (var idIndex = 0; idIndex < ids.Length; idIndex++)
                    {
                        ApplyRefresh(
                            entityManager,
                            singleton,
                            catalog,
                            entity,
                            ids[idIndex],
                            request.RequestId);
                    }
                }
            }
            finally
            {
                EndEnqueue(entityManager);
                if (ids.IsCreated) ids.Dispose();

                if (stackCopy.IsCreated) stackCopy.Dispose();

                if (refreshCopy.IsCreated) refreshCopy.Dispose();
            }

            return true;
        }

        /// <summary>收集仍活着、并且符合定义或当前实例的实例 ID。</summary>
        private static void CollectInstances(
            EntityManager entityManager,
            Entity entity,
            BuffId buffId,
            long selfInstanceId,
            NativeList<long> ids)
        {
            ids.Clear();
            var instances = entityManager.GetBuffer<BuffInstanceElement>(entity);
            for (var index = 0; index < instances.Length; index++)
            {
                var instance = instances[index];
                if (instance.Alive == 0) continue;

                if (buffId.Value == 0)
                {
                    if (instance.InstanceId == selfInstanceId) ids.Add(instance.InstanceId);
                }
                else if (instance.DefinitionId == buffId)
                {
                    ids.Add(instance.InstanceId);
                }
            }
        }

        /// <summary>给一条活实例加层或减层。减到没有层时按脚本原因结束。</summary>
        private void ApplyStackDelta(
            EntityManager entityManager,
            Entity singleton,
            BlobAssetReference<BuffCatalogBlob> catalog,
            Entity entity,
            long instanceId,
            int delta,
            ulong layerSource,
            ulong requestId,
            int logicTick)
        {
            if (delta == 0 || !TryAliveIndex(entityManager, entity, instanceId, out var instanceIndex)) return;

            var instances = entityManager.GetBuffer<BuffInstanceElement>(entity);
            var instance = instances[instanceIndex];
            if ((uint)instance.DefinitionIndex >= (uint)catalog.Value.Definitions.Length) return;

            ref var definition = ref catalog.Value.Definitions[instance.DefinitionIndex];
            if (delta > 0)
            {
                var room = definition.MaxStacks - instance.StackCount;
                if (room <= 0) return;

                var add = delta < room ? delta : room;
                var oldStack = instance.StackCount;
                var oldRemain = instance.SharedRemain;
                if (definition.RefreshPolicy == BuffRefreshPolicy.RefreshAll)
                    Refresh(entityManager, entity, ref instance, in definition);

                if (definition.PeriodReset == BuffPeriodResetPolicy.Reset)
                    ResetPeriods(entityManager, entity, instance.InstanceId);

                var source = layerSource != 0 ? layerSource : instance.SourceStableId;
                for (var index = 0; index < add; index++)
                {
                    instance.NextLayerId++;
                    instance.StackCount++;
                    entityManager.GetBuffer<BuffLayerStateElement>(entity).Add(new BuffLayerStateElement
                    {
                        InstanceId = instance.InstanceId,
                        LayerId = instance.NextLayerId,
                        SourceStableId = source,
                        Clock = instance.DurationClock,
                        Remain = definition.DurationSteps,
                        CreatedTick = logicTick
                    });
                }

                instances = entityManager.GetBuffer<BuffInstanceElement>(entity);
                instances[instanceIndex] = instance;
                PublishUpdate(
                    entityManager,
                    singleton,
                    catalog,
                    entity,
                    instance,
                    requestId,
                    BuffUpdateReason.StackAdded,
                    oldStack,
                    instance.StackCount,
                    oldRemain,
                    instance.SharedRemain);
                return;
            }

            if (-delta >= instance.StackCount)
            {
                Tombstone(
                    entityManager,
                    singleton,
                    catalog,
                    entity,
                    instanceIndex,
                    requestId,
                    BuffRemoveReason.Script,
                    true);
                return;
            }

            RemoveNewestLayers(entityManager, entity, instance.InstanceId, -delta);
            var oldStackCount = instance.StackCount;
            instance.StackCount += delta;
            instances = entityManager.GetBuffer<BuffInstanceElement>(entity);
            instances[instanceIndex] = instance;
            PublishUpdate(
                entityManager,
                singleton,
                catalog,
                entity,
                instance,
                requestId,
                BuffUpdateReason.StackRemoved,
                oldStackCount,
                instance.StackCount,
                instance.SharedRemain,
                instance.SharedRemain);
        }

        /// <summary>把一条活实例的剩余步数写回定义时长。</summary>
        private void ApplyRefresh(
            EntityManager entityManager,
            Entity singleton,
            BlobAssetReference<BuffCatalogBlob> catalog,
            Entity entity,
            long instanceId,
            ulong requestId)
        {
            if (!TryAliveIndex(entityManager, entity, instanceId, out var instanceIndex)) return;

            var instances = entityManager.GetBuffer<BuffInstanceElement>(entity);
            var instance = instances[instanceIndex];
            if ((uint)instance.DefinitionIndex >= (uint)catalog.Value.Definitions.Length) return;

            ref var definition = ref catalog.Value.Definitions[instance.DefinitionIndex];
            var oldRemain = instance.SharedRemain;
            Refresh(entityManager, entity, ref instance, in definition);
            instances = entityManager.GetBuffer<BuffInstanceElement>(entity);
            instances[instanceIndex] = instance;
            PublishUpdate(
                entityManager,
                singleton,
                catalog,
                entity,
                instance,
                requestId,
                BuffUpdateReason.Refreshed,
                instance.StackCount,
                instance.StackCount,
                oldRemain,
                instance.SharedRemain);
        }

        /// <summary>按层 ID 从新到旧删掉若干层。共享时长的剩余不动。</summary>
        private void RemoveNewestLayers(EntityManager entityManager, Entity entity, long instanceId, int count)
        {
            var layers = entityManager.GetBuffer<BuffLayerStateElement>(entity);
            _layerIds.Clear();
            for (var index = 0; index < layers.Length; index++)
                if (layers[index].InstanceId == instanceId)
                    _layerIds.Add(layers[index].LayerId);

            _layerIds.Sort();
            var remove = count < _layerIds.Length ? count : _layerIds.Length;
            for (var index = 0; index < remove; index++)
            {
                layers = entityManager.GetBuffer<BuffLayerStateElement>(entity);
                var layerIndex = FindLayer(layers, instanceId, _layerIds[_layerIds.Length - 1 - index]);
                if (layerIndex >= 0) layers.RemoveAtSwapBack(layerIndex);
            }
        }

        /// <summary>按实例 ID 查找仍活着的下标。</summary>
        private static bool TryAliveIndex(
            EntityManager entityManager,
            Entity entity,
            long instanceId,
            out int index)
        {
            var instances = entityManager.GetBuffer<BuffInstanceElement>(entity);
            for (var instanceIndex = 0; instanceIndex < instances.Length; instanceIndex++)
            {
                var instance = instances[instanceIndex];
                if (instance.InstanceId != instanceId || instance.Alive == 0) continue;

                index = instanceIndex;
                return true;
            }

            index = -1;
            return false;
        }
    }
}
