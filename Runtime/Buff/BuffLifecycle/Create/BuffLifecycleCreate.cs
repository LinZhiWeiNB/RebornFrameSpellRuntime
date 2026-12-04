using System;
using Unity.Collections;
using Unity.Entities;

namespace RebornFrame.Spell
{
    public partial struct BuffLifecycleSystem
    {
        /// <summary>抽走当前创建请求并清空 Pending，再按目标、定义和请求号排序。</summary>
        private void DrainCreates(EntityManager entityManager, Entity singleton)
        {
            var pending =
                entityManager.GetBuffer<PendingBuffCreateRequest>(singleton);
            _creates.Clear();
            for (var index = 0; index < pending.Length; index++) _creates.Add(pending[index].Value);

            pending.Clear();
            _creates.Sort();
        }

        /// <summary>
        ///     按排序逐条创建。后一条能看见前一条的叠层、Tag 和互斥结果。
        /// </summary>
        private void ProcessCreates(
            EntityManager entityManager,
            Entity singleton,
            BlobAssetReference<BuffCatalogBlob> catalog,
            BlobAssetReference<TagCatalogBlob> tags,
            int logicTick)
        {
            for (var index = 0; index < _creates.Length; index++)
            {
                var request = _creates[index];
                var unitIndex = IndexOf(request.TargetStableId);
                if (unitIndex < 0)
                {
                    // 目标不在本 tick 的单位表里，拒绝记在目录实体上。
                    AddWorldEvent(entityManager, singleton, Rejected(request));
                    continue;
                }

                var entity = _units[unitIndex].Entity;
                if (!BuffCatalog.TryFindDefinitionIndex(catalog, request.BuffId, out var definitionIndex))
                {
                    AddEvent(entityManager, entity, Rejected(request));
                    continue;
                }

                ref var definition = ref catalog.Value.Definitions[definitionIndex];
                if (!AllowsRequirement(entityManager, entity, singleton, tags, catalog, in definition, request)
                    || IsImmune(entityManager, entity, singleton, tags, catalog, in definition, request))
                {
                    AddEvent(entityManager, entity, Rejected(request));
                    continue;
                }

                if (definition.DurationPolicy == BuffDurationPolicy.Instant)
                {
                    // 瞬时不建实例，实例 ID 留 0，只排队创建效果。
                    QueueEffects(
                        entityManager,
                        singleton,
                        catalog,
                        definition.CreateEffectStart,
                        definition.CreateEffectCount,
                        new BuffEffectQueue
                        {
                            CauseRequestId = request.RequestId,
                            Phase = BuffEffectPhase.Create,
                            Instance = new BuffInstanceElement
                            {
                                DefinitionId = request.BuffId,
                                DefinitionIndex = definitionIndex,
                                SourceStableId = request.SourceStableId,
                                TargetStableId = request.TargetStableId
                            }
                        });
                    AddEvent(entityManager, entity, new BuffResolvedEvent
                    {
                        RequestId = request.RequestId,
                        Kind = BuffResolvedEventKind.CreateApplied,
                        DefinitionId = request.BuffId,
                        TargetStableId = request.TargetStableId,
                        SourceStableId = request.SourceStableId
                    });
                    continue;
                }

                // 同一身份已有活实例时叠层或刷新，不再新建。
                if (TryFindStack(
                        entityManager,
                        entity,
                        in definition,
                        request.SourceStableId,
                        out var stackIndex))
                {
                    ApplyStack(
                        entityManager,
                        singleton,
                        catalog,
                        entity,
                        stackIndex,
                        request,
                        logicTick);
                    continue;
                }

                // 返回 false 表示已有更强的互斥实例，新请求被拒绝。
                if (!TryReplaceExclusive(
                        entityManager,
                        singleton,
                        catalog,
                        entity,
                        in definition,
                        request))
                {
                    AddEvent(entityManager, entity, Rejected(request));
                    continue;
                }

                CreateInstance(
                    entityManager,
                    singleton,
                    catalog,
                    entity,
                    definitionIndex,
                    request,
                    logicTick);
            }
        }

        /// <summary>往已有实例上叠一层。满层时按配置拒绝，或只刷新时长。</summary>
        private void ApplyStack(
            EntityManager entityManager,
            Entity singleton,
            BlobAssetReference<BuffCatalogBlob> catalog,
            Entity entity,
            int instanceIndex,
            BuffCreateRequest request,
            int logicTick)
        {
            var bodyStart = SpellDebug.Clock();
            var enqueueStart = SpellDebug.StructureEnqueue;
            try
            {
            var instances =
                entityManager.GetBuffer<BuffInstanceElement>(entity);
            var instance = instances[instanceIndex];
            ref var definition = ref catalog.Value.Definitions[instance.DefinitionIndex];
            if (instance.StackCount >= definition.MaxStacks)
            {
                // 满层不增加层数。拒绝直接返回，刷新则重写剩余时间。
                if (definition.Overflow == BuffStackOverflow.Reject)
                {
                    AddEvent(entityManager, entity, Rejected(request));
                    return;
                }

                Refresh(entityManager, entity, ref instance, in definition);
                instances = entityManager.GetBuffer<BuffInstanceElement>(entity);
                instances[instanceIndex] = instance;
                PublishUpdate(
                    entityManager,
                    singleton,
                    catalog,
                    entity,
                    instance,
                    request.RequestId,
                    BuffUpdateReason.Refreshed,
                    instance.StackCount,
                    instance.StackCount,
                    0,
                    instance.SharedRemain);
                return;
            }

            var oldStack = instance.StackCount;
            instance.NextLayerId++;
            instance.StackCount++;
            // 新层用当前 logicTick，本 tick 已经过了创建阶段，后面的步进仍会扣它。
            if (definition.RefreshPolicy == BuffRefreshPolicy.RefreshAll)
                Refresh(entityManager, entity, ref instance, in definition);

            if (definition.PeriodReset == BuffPeriodResetPolicy.Reset)
                ResetPeriods(entityManager, entity, instance.InstanceId);

            instances = entityManager.GetBuffer<BuffInstanceElement>(entity);
            instances[instanceIndex] = instance;
            var clock = instance.DurationClock;
            entityManager.GetBuffer<BuffLayerStateElement>(entity).Add(new BuffLayerStateElement
            {
                InstanceId = instance.InstanceId,
                LayerId = instance.NextLayerId,
                SourceStableId = request.SourceStableId,
                Clock = clock,
                Remain = definition.DurationSteps,
                CreatedTick = logicTick
            });
            PublishUpdate(
                entityManager,
                singleton,
                catalog,
                entity,
                instance,
                request.RequestId,
                BuffUpdateReason.StackAdded,
                oldStack,
                instance.StackCount,
                0,
                definition.DurationSteps);
            }
            finally
            {
                SpellDebug.StructureCreateBody += ExcludingEnqueue(bodyStart, enqueueStart);
            }
        }

        /// <summary>把实例和它的每一层剩余都写回定义时长。</summary>
        private static void Refresh(
            EntityManager entityManager,
            Entity entity,
            ref BuffInstanceElement instance,
            in BuffDefinition definition)
        {
            instance.SharedRemain = definition.DurationSteps;
            var layers =
                entityManager.GetBuffer<BuffLayerStateElement>(entity);
            for (var index = 0; index < layers.Length; index++)
            {
                var layer = layers[index];
                if (layer.InstanceId != instance.InstanceId) continue;

                layer.Remain = definition.DurationSteps;
                layers[index] = layer;
            }
        }

        /// <summary>把该实例的周期触发剩余重置为间隔。信号冷却不动。</summary>
        private static void ResetPeriods(EntityManager entityManager, Entity entity, long instanceId)
        {
            var triggers =
                entityManager.GetBuffer<BuffTriggerStateElement>(entity);
            for (var index = 0; index < triggers.Length; index++)
            {
                var trigger = triggers[index];
                if (trigger.InstanceId == instanceId && trigger.Kind == 1)
                {
                    // Kind 1 是周期触发，重置为完整间隔。
                    trigger.Remain = trigger.Interval;
                    triggers[index] = trigger;
                }
            }
        }

        /// <summary>处理互斥组。没有互斥组时允许创建。已有更强实例则拒绝，否则先结束同组旧实例。</summary>
        /// <returns>新请求可以继续创建时为 true。</returns>
        private bool TryReplaceExclusive(
            EntityManager entityManager,
            Entity singleton,
            BlobAssetReference<BuffCatalogBlob> catalog,
            Entity entity,
            in BuffDefinition incoming,
            BuffCreateRequest request)
        {
            if (incoming.ExclusiveGroup == LibraryTags.None) return true;

            var instances =
                entityManager.GetBuffer<BuffInstanceElement>(entity);
            for (var index = 0; index < instances.Length; index++)
            {
                var instance = instances[index];
                if (instance.Alive == 0 || instance.ExclusiveGroup != incoming.ExclusiveGroup) continue;

                if (instance.ExclusivePriority > incoming.ExclusivePriority
                    || (instance.ExclusivePriority == incoming.ExclusivePriority
                        && instance.RequestId > request.RequestId))
                    // 优先级更高，或同优先级但请求号更大的旧实例，挡住新请求。
                    return false;
            }

            // 没有更强的旧实例，同组活实例都按替换结束。
            for (var index = 0; index < instances.Length; index++)
            {
                var instance = instances[index];
                if (instance.Alive == 0 || instance.ExclusiveGroup != incoming.ExclusiveGroup) continue;

                Tombstone(
                    entityManager,
                    singleton,
                    catalog,
                    entity,
                    index,
                    request.RequestId,
                    BuffRemoveReason.Replace,
                    true);
                instances = entityManager.GetBuffer<BuffInstanceElement>(entity);
            }

            return true;
        }

        /// <summary>分配实例和第一层，写入触发器、授予 Tag，并排队创建效果。</summary>
        private void CreateInstance(
            EntityManager entityManager,
            Entity singleton,
            BlobAssetReference<BuffCatalogBlob> catalog,
            Entity entity,
            int definitionIndex,
            BuffCreateRequest request,
            int logicTick)
        {
            var bodyStart = SpellDebug.Clock();
            var enqueueStart = SpellDebug.StructureEnqueue;
            try
            {
            ref var definition = ref catalog.Value.Definitions[definitionIndex];
            if (!TryResolveClock(
                    definition.DurationScope,
                    definition.DurationIterator,
                    request.TargetStableId,
                    request.SourceStableId,
                    out var clock))
            {
                // 目标或来源时钟解析不出稳定 ID 时，不建实例。
                AddEvent(entityManager, entity, Rejected(request));
                return;
            }

            var instanceId = AllocateInstance(entityManager, singleton);
            var instance = new BuffInstanceElement
            {
                InstanceId = instanceId,
                DefinitionIndex = definitionIndex,
                DefinitionId = definition.Id,
                SourceStableId = request.SourceStableId,
                TargetStableId = request.TargetStableId,
                RequestId = request.RequestId,
                StackCount = 1,
                NextLayerId = 1,
                CreatedTick = logicTick,
                SharedRemain = definition.DurationSteps,
                Alive = 1,
                DurationPolicy = definition.DurationPolicy,
                DurationMode = definition.DurationMode,
                DurationClock = clock,
                ExclusiveGroup = definition.ExclusiveGroup,
                ExclusivePriority = definition.ExclusivePriority
            };
            entityManager.GetBuffer<BuffInstanceElement>(entity).Add(instance);
            entityManager.GetBuffer<BuffLayerStateElement>(entity).Add(new BuffLayerStateElement
            {
                InstanceId = instanceId,
                LayerId = 1,
                SourceStableId = request.SourceStableId,
                Clock = clock,
                Remain = definition.DurationSteps,
                CreatedTick = logicTick
            });
            AddTriggerStates(
                entityManager,
                catalog,
                entity,
                instanceId,
                in definition,
                request.TargetStableId,
                request.SourceStableId);
            FireCreatePeriodics(entityManager, singleton, catalog, entity, instance, request.RequestId, in definition);
            GrantDefinedTags(entityManager, catalog, entity, instanceId, in definition);
            QueueEffects(
                entityManager,
                singleton,
                catalog,
                definition.CreateEffectStart,
                definition.CreateEffectCount,
                new BuffEffectQueue
                {
                    CauseRequestId = request.RequestId,
                    Phase = BuffEffectPhase.Create,
                    Instance = instance
                });
            AddEvent(entityManager, entity, new BuffResolvedEvent
            {
                RequestId = request.RequestId,
                Kind = BuffResolvedEventKind.CreateApplied,
                InstanceId = instanceId,
                DefinitionId = definition.Id,
                TargetStableId = request.TargetStableId,
                SourceStableId = request.SourceStableId,
                NewStack = 1,
                NewRemain = definition.DurationSteps
            });
            }
            finally
            {
                SpellDebug.StructureCreateBody += ExcludingEnqueue(bodyStart, enqueueStart);
            }
        }

        /// <summary>配置了创建时触发的周期，在实例写好后立刻执行一次。倒计时仍从间隔加一开始。</summary>
        private void FireCreatePeriodics(
            EntityManager entityManager,
            Entity singleton,
            BlobAssetReference<BuffCatalogBlob> catalog,
            Entity entity,
            BuffInstanceElement instance,
            ulong requestId,
            in BuffDefinition definition)
        {
            for (var index = 0; index < definition.PeriodicCount; index++)
            {
                ref var periodic = ref catalog.Value.PeriodicTriggers[definition.PeriodicStart + index];
                if (!periodic.TriggerOnCreate) continue;

                AddEvent(entityManager, entity, new BuffResolvedEvent
                {
                    RequestId = requestId,
                    Kind = BuffResolvedEventKind.Triggered,
                    InstanceId = instance.InstanceId,
                    DefinitionId = instance.DefinitionId,
                    TargetStableId = instance.TargetStableId,
                    SourceStableId = instance.SourceStableId,
                    OldStack = instance.StackCount,
                    NewStack = instance.StackCount
                });
                QueueEffects(
                    entityManager,
                    singleton,
                    catalog,
                    periodic.EffectStart,
                    periodic.EffectCount,
                    new BuffEffectQueue
                    {
                        CauseRequestId = requestId,
                        Phase = BuffEffectPhase.Trigger,
                        Instance = instance,
                        TriggerOrdinal = index
                    });
            }
        }

        /// <summary>为新实例写入周期和信号触发状态。周期剩余从间隔加一开始，抵消创建当拍的一步。信号冷却从 0 开始。</summary>
        private static void AddTriggerStates(
            EntityManager entityManager,
            BlobAssetReference<BuffCatalogBlob> catalog,
            Entity entity,
            long instanceId,
            in BuffDefinition definition,
            ulong target,
            ulong source)
        {
            var triggers =
                entityManager.GetBuffer<BuffTriggerStateElement>(entity);
            for (var index = 0; index < definition.PeriodicCount; index++)
            {
                ref var periodic =
                    ref catalog.Value.PeriodicTriggers[definition.PeriodicStart + index];
                if (!TryResolveClock(periodic.Scope, periodic.IteratorId, target, source, out var clock)) continue;

                triggers.Add(new BuffTriggerStateElement
                {
                    InstanceId = instanceId,
                    TriggerOrdinal = index,
                    // Kind 1 是周期触发。多出来的 1 留给创建当拍的步进。
                    Kind = 1,
                    Clock = clock,
                    Interval = periodic.Interval,
                    Remain = periodic.Interval + 1
                });
            }

            for (var index = 0; index < definition.SignalCount; index++)
            {
                ref var signal =
                    ref catalog.Value.SignalTriggers[definition.SignalStart + index];
                triggers.Add(new BuffTriggerStateElement
                {
                    InstanceId = instanceId,
                    TriggerOrdinal = index,
                    // Kind 2 是信号冷却，Remain 默认 0，第一次信号就能触发。
                    Kind = 2,
                    SignalId = signal.SignalId,
                    Interval = signal.Interval
                });
            }
        }

        /// <summary>把定义里的 Tag 记成这条实例的贡献。移除时只删这份贡献。</summary>
        private static void GrantDefinedTags(
            EntityManager entityManager,
            BlobAssetReference<BuffCatalogBlob> catalog,
            Entity entity,
            long instanceId,
            in BuffDefinition definition)
        {
            var tags =
                entityManager.GetBuffer<GameplayTagContribution>(entity);
            for (var index = 0; index < definition.GrantedTagCount; index++)
            {
                var tag = catalog.Value.Tags[definition.GrantedTagStart + index];
                tags.Add(new GameplayTagContribution
                {
                    Tag = tag,
                    SourceKind = GameplayTagSourceKind.Buff,
                    SourceId = instanceId
                });
                SpellDebug.Report(new SpellDebugNotice
                {
                    Step = SpellDebugStep.TagAdded,
                    DefinitionId = definition.Id.Value,
                    InstanceId = instanceId,
                    TargetId = entityManager.HasComponent<SpellStableId>(entity)
                        ? entityManager.GetComponentData<SpellStableId>(entity).Value
                        : 0,
                    TagId = tag.Value,
                    Reason = (byte)GameplayTagSourceKind.Buff
                });
            }
        }

        /// <summary>把全局、目标或来源范围解析成精确时钟。范围要求的稳定 ID 为 0 时失败。</summary>
        /// <returns>解析成功时为 true。</returns>
        private static bool TryResolveClock(
            BuffClockScope scope,
            BuffIteratorId iterator,
            ulong target,
            ulong source,
            out BuffClockKey clock)
        {
            ulong scopeId = 0;
            // 全局时钟的作用域固定为 0。目标和来源各自使用对应单位的稳定 ID。
            if (scope == BuffClockScope.Target)
                scopeId = target;
            else if (scope == BuffClockScope.Source) scopeId = source;

            if (scope != BuffClockScope.Global && scopeId == 0)
            {
                // 作用域 0 只属于全局时钟，不能当成通配。
                clock = default;
                return false;
            }

            clock = new BuffClockKey(iterator, scopeId);
            return true;
        }

        /// <summary>发放正的实例 ID。耗尽时失败，不回绕。</summary>
        /// <returns>新的实例 ID。</returns>
        private static long AllocateInstance(EntityManager entityManager, Entity singleton)
        {
            var state = entityManager.GetComponentData<BuffSimulationState>(singleton);
            if (state.LastInstanceId == long.MaxValue) throw new InvalidOperationException("Buff 实例 ID 已耗尽。");

            state.LastInstanceId++;
            entityManager.SetComponentData(singleton, state);
            return state.LastInstanceId;
        }

        /// <summary>查找同一身份的活实例。按目标区分时忽略来源，按目标和来源区分时还要比来源。</summary>
        /// <returns>找到时为 true。</returns>
        private bool TryFindStack(
            EntityManager entityManager,
            Entity entity,
            in BuffDefinition definition,
            ulong source,
            out int index)
        {
            var instances =
                entityManager.GetBuffer<BuffInstanceElement>(entity);
            for (var instanceIndex = 0; instanceIndex < instances.Length; instanceIndex++)
            {
                var instance = instances[instanceIndex];
                if (instance.Alive == 0 || instance.DefinitionId != definition.Id) continue;

                if (definition.Identity == BuffStackIdentity.PerTargetAndSource
                    && instance.SourceStableId != source)
                    continue;

                index = instanceIndex;
                return true;
            }

            index = -1;
            return false;
        }

        /// <summary>施加判断通过时才允许创建。没有标签时通过。自定义公式大于 0 才通过。</summary>
        private static bool AllowsRequirement(
            EntityManager entityManager,
            Entity entity,
            Entity singleton,
            BlobAssetReference<TagCatalogBlob> tags,
            BlobAssetReference<BuffCatalogBlob> catalog,
            in BuffDefinition definition,
            BuffCreateRequest request)
        {
            if (definition.RequirementMode == BuffGateMode.Custom)
            {
                return FormulaProgram.Passes(
                    Conditions(entityManager, singleton),
                    definition.RequirementCondition,
                    entityManager,
                    request.TargetStableId,
                    request.SourceStableId);
            }

            return TagsMatch(
                entityManager,
                entity,
                tags,
                catalog,
                definition.RequirementTagStart,
                definition.RequirementTagCount,
                definition.RequirementMode == BuffGateMode.All,
                true);
        }

        /// <summary>命中免疫时拒绝创建。没有标签时不拒绝。自定义公式大于 0 就拒绝。</summary>
        private static bool IsImmune(
            EntityManager entityManager,
            Entity entity,
            Entity singleton,
            BlobAssetReference<TagCatalogBlob> tags,
            BlobAssetReference<BuffCatalogBlob> catalog,
            in BuffDefinition definition,
            BuffCreateRequest request)
        {
            if (definition.ImmunityMode == BuffGateMode.Custom)
            {
                if (definition.ImmunityCondition < 0) return false;

                return FormulaProgram.Passes(
                    Conditions(entityManager, singleton),
                    definition.ImmunityCondition,
                    entityManager,
                    request.TargetStableId,
                    request.SourceStableId);
            }

            return TagsMatch(
                entityManager,
                entity,
                tags,
                catalog,
                definition.ImmunityTagStart,
                definition.ImmunityTagCount,
                definition.ImmunityMode == BuffGateMode.All,
                false);
        }

        /// <summary>按全部或任意比较单位身上的标签。没有标签时返回空列表的结果。</summary>
        private static bool TagsMatch(
            EntityManager entityManager,
            Entity entity,
            BlobAssetReference<TagCatalogBlob> tags,
            BlobAssetReference<BuffCatalogBlob> catalog,
            int start,
            int count,
            bool all,
            bool emptyResult)
        {
            if (count <= 0) return emptyResult;

            for (var index = 0; index < count; index++)
            {
                var tag = catalog.Value.Tags[start + index];
                var hit = BuffAccess.HasTag(entityManager, entity, tag, tags);
                if (all)
                {
                    if (!hit) return false;
                }
                else if (hit)
                {
                    return true;
                }
            }

            return all;
        }

        /// <summary>组装一条创建被拒绝的事件。</summary>
        /// <returns>拒绝事件。</returns>
        private static BuffResolvedEvent Rejected(BuffCreateRequest request)
        {
            return new BuffResolvedEvent
            {
                RequestId = request.RequestId,
                Kind = BuffResolvedEventKind.CreateRejected,
                DefinitionId = request.BuffId,
                TargetStableId = request.TargetStableId,
                SourceStableId = request.SourceStableId
            };
        }
    }
}