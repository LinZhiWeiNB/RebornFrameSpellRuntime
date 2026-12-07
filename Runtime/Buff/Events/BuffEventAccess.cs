using System.Collections.Generic;
using Google.Protobuf;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>发起事件，并执行已经挂上的订阅。</summary>
    public static class BuffEventAccess
    {
        struct Match
        {
            public Entity Unit;
            public long InstanceId;
            public int Ordinal;
        }

        struct CustomEffect
        {
            public int Start;
            public int Count;
            public BuffEffectQueue Queue;
        }

        static readonly List<Match> Matches = new List<Match>();
        static readonly List<CustomEffect> Custom = new List<CustomEffect>();
        static readonly long[] Scratch = new long[BuffEventScope.Capacity];

        /// <summary>为 true 时，自定义效果先攒着，由生命周期系统用自己的入队缓冲发出去。</summary>
        internal static bool DeferCustom;

        /// <summary>
        ///     发起一条事件。当场事件会立刻跑订阅并可能改写 <paramref name="values"/>。
        ///     队列事件只入队，由这一拍后面的 Buff 收集点执行。
        /// </summary>
        public static bool Fire(
            EntityManager entityManager,
            BuffEventId eventId,
            ulong sourceStableId,
            ulong subjectStableId,
            long[] values)
        {
            BuffEvents.CollectLoaded();
            var definition = BuffEvents.Find(eventId);
            if (definition == null || subjectStableId == 0) return false;

            if (definition.Inline)
            {
                Run(entityManager, definition, sourceStableId, subjectStableId, values);
                return true;
            }

            return Enqueue(entityManager, eventId, sourceStableId, subjectStableId, values);
        }

        /// <summary>执行一场已经封存的队列事件。</summary>
        internal static void Dispatch(
            EntityManager entityManager,
            in BuffEventRequest request,
            DynamicBuffer<BuffEventValue> values)
        {
            var definition = BuffEvents.Find(new BuffEventId(request.EventId));
            if (definition == null || definition.Inline) return;

            var count = request.ValueCount;
            if (count > BuffEventScope.Capacity) count = BuffEventScope.Capacity;

            for (var index = 0; index < count; index++)
            {
                var at = request.ValueOffset + index;
                Scratch[index] = (uint)at >= (uint)values.Length ? 0 : values[at].Value;
            }

            for (var index = count; index < Scratch.Length; index++) Scratch[index] = 0;

            Run(entityManager, definition, request.SourceStableId, request.SubjectStableId, Scratch);
        }

        static bool Enqueue(
            EntityManager entityManager,
            BuffEventId eventId,
            ulong sourceStableId,
            ulong subjectStableId,
            long[] values)
        {
            if (!BuffAccess.TryPrepareCommand(entityManager, out var requestId, out var singleton))
                return false;

            var count = values == null ? 0 : values.Length;
            if (count > BuffEventScope.Capacity) count = BuffEventScope.Capacity;

            if (BuffCommandBatch.IsActive(entityManager))
            {
                BuffCommandBatch.AppendEvent(
                    entityManager,
                    requestId,
                    eventId.Value,
                    sourceStableId,
                    subjectStableId,
                    values,
                    count);
                return true;
            }

            if (singleton == Entity.Null && !BuffAccess.TryGetSingleton(entityManager, out singleton))
                return false;

            var stored = entityManager.GetBuffer<PendingBuffEventValue>(singleton);
            var offset = stored.Length;
            for (var index = 0; index < count; index++)
                stored.Add(new PendingBuffEventValue { Value = values[index] });

            entityManager.GetBuffer<PendingBuffEventRequest>(singleton).Add(new PendingBuffEventRequest
            {
                Value = new BuffEventRequest
                {
                    RequestId = requestId,
                    EventId = eventId.Value,
                    SourceStableId = sourceStableId,
                    SubjectStableId = subjectStableId,
                    ValueOffset = offset,
                    ValueCount = count
                }
            });
            return true;
        }

        static void Run(
            EntityManager entityManager,
            BuffEventBase definition,
            ulong sourceStableId,
            ulong subjectStableId,
            long[] values)
        {
            if (!TryCatalog(entityManager, out var singleton, out var catalog, out var programs, out var messages))
                return;

            Collect(entityManager, singleton, definition, subjectStableId);
            Matches.Sort(Compare);
            for (var index = 0; index < Matches.Count; index++)
            {
                var match = Matches[index];
                if (!TryInstance(entityManager, match, out var instance)) continue;

                ref var buff = ref catalog.Value.Definitions[instance.DefinitionIndex];
                if ((uint)match.Ordinal >= (uint)buff.EventCount) continue;

                ref var trigger = ref catalog.Value.EventTriggers[buff.EventStart + match.Ordinal];
                if (trigger.EventId.Value != definition.Id.Value) continue;

                BuffEventScope.Begin(definition.Fields, values);
                var passed = FormulaProgram.Passes(
                    programs,
                    trigger.Condition,
                    entityManager,
                    instance.TargetStableId,
                    sourceStableId == 0 ? instance.SourceStableId : sourceStableId);
                if (passed)
                {
                    Execute(
                        entityManager,
                        catalog,
                        programs,
                        messages,
                        instance,
                        match.Unit,
                        match.Ordinal,
                        ref trigger);
                }

                BuffEventScope.CopyTo(values);
                BuffEventScope.End();
            }

            if (!DeferCustom) FlushCustom(entityManager, singleton, catalog);
        }

        static void Execute(
            EntityManager entityManager,
            BlobAssetReference<BuffCatalogBlob> catalog,
            FormulaProgram[] programs,
            IMessage[] messages,
            BuffInstanceElement instance,
            Entity unit,
            int ordinal,
            ref BuffEventTriggerDefinition trigger)
        {
            var events = entityManager.GetBuffer<BuffResolvedEvent>(unit);
            events.Add(new BuffResolvedEvent
            {
                Kind = BuffResolvedEventKind.Triggered,
                InstanceId = instance.InstanceId,
                DefinitionId = instance.DefinitionId,
                TargetStableId = instance.TargetStableId,
                SourceStableId = instance.SourceStableId,
                OldStack = instance.StackCount,
                NewStack = instance.StackCount
            });

            for (var index = 0; index < trigger.EffectCount; index++)
            {
                var bindingIndex = trigger.EffectStart + index;
                ref var binding = ref catalog.Value.Effects[bindingIndex];
                var effect = BuffEffectBase.Create(binding.EffectId);
                var parameters = messages != null && (uint)bindingIndex < (uint)messages.Length
                    ? messages[bindingIndex]
                    : null;
                var target = instance.TargetStableId;
                var source = instance.SourceStableId;
                BuffEffectAim.Apply(
                    ref target,
                    ref source,
                    binding.TargetParty,
                    binding.TargetFormula,
                    binding.SourceParty,
                    binding.SourceFormula,
                    programs,
                    entityManager);
                if (effect == null)
                {
                    Custom.Add(new CustomEffect
                    {
                        Start = bindingIndex,
                        Count = 1,
                        Queue = new BuffEffectQueue
                        {
                            Phase = BuffEffectPhase.Trigger,
                            Instance = instance,
                            TriggerOrdinal = ordinal,
                            AimApplied = 1,
                            AimTarget = target,
                            AimSource = source
                        }
                    });
                    continue;
                }

                var request = new BuffEffectRequest
                {
                    EffectId = binding.EffectId,
                    Phase = BuffEffectPhase.Trigger,
                    InstanceId = instance.InstanceId,
                    DefinitionId = instance.DefinitionId,
                    TargetStableId = target,
                    SourceStableId = source,
                    StackCount = instance.StackCount,
                    Remain = instance.SharedRemain,
                    TriggerOrdinal = ordinal,
                    EffectOrdinal = index,
                    BindingIndex = bindingIndex,
                    PayloadVersion = binding.Version,
                    PayloadOffset = binding.PayloadOffset,
                    PayloadLength = binding.PayloadLength
                };
                effect.Execute(new BuffEffectContext(entityManager, request), parameters);
            }
        }

        /// <summary>这一轮还没发出去的自定义效果数量。</summary>
        internal static int CustomCount => Custom.Count;

        /// <summary>读取一条攒下的自定义效果。</summary>
        internal static void CustomAt(int index, out int start, out int count, out BuffEffectQueue queue)
        {
            var item = Custom[index];
            start = item.Start;
            count = item.Count;
            queue = item.Queue;
        }

        /// <summary>清空攒下的自定义效果。</summary>
        internal static void ClearCustom()
        {
            Custom.Clear();
        }

        static void FlushCustom(
            EntityManager entityManager,
            Entity singleton,
            BlobAssetReference<BuffCatalogBlob> catalog)
        {
            if (Custom.Count == 0) return;

            var effects = entityManager.GetBuffer<BuffEffectRequest>(singleton);
            var state = entityManager.GetComponentData<BuffSimulationState>(singleton);
            var sequence = state.EffectSequence;
            for (var index = 0; index < Custom.Count; index++)
            {
                var item = Custom[index];
                var queue = item.Queue;
                for (var effectIndex = 0; effectIndex < item.Count; effectIndex++)
                {
                    ref var binding = ref catalog.Value.Effects[item.Start + effectIndex];
                    sequence++;
                    var at = effects.Length;
                    var target = queue.AimApplied != 0 ? queue.AimTarget : queue.Instance.TargetStableId;
                    var source = queue.AimApplied != 0 ? queue.AimSource : queue.Instance.SourceStableId;
                    effects.Add(new BuffEffectRequest
                    {
                        Sequence = sequence,
                        EffectId = binding.EffectId,
                        Phase = queue.Phase,
                        InstanceId = queue.Instance.InstanceId,
                        DefinitionId = queue.Instance.DefinitionId,
                        TargetStableId = target,
                        SourceStableId = source,
                        StackCount = queue.Instance.StackCount,
                        Remain = queue.Instance.SharedRemain,
                        TriggerOrdinal = queue.TriggerOrdinal,
                        EffectOrdinal = effectIndex,
                        BindingIndex = item.Start + effectIndex,
                        PayloadVersion = binding.Version,
                        PayloadOffset = binding.PayloadOffset,
                        PayloadLength = binding.PayloadLength
                    });
                    BuffEffectDispatchRoutes.Route(entityManager.World, at, binding.EffectId);
                }
            }

            state.EffectSequence = sequence;
            entityManager.SetComponentData(singleton, state);
            Custom.Clear();
        }

        static void Collect(
            EntityManager entityManager,
            Entity singleton,
            BuffEventBase definition,
            ulong subjectStableId)
        {
            Matches.Clear();
            if (definition.World)
            {
                if (!entityManager.HasBuffer<WorldBuffEventSubscription>(singleton)) return;

                var rows = entityManager.GetBuffer<WorldBuffEventSubscription>(singleton);
                for (var index = 0; index < rows.Length; index++)
                {
                    var row = rows[index];
                    if (row.EventId != definition.Id.Value) continue;

                    if (!SpellStableIdIndex.TryGet(entityManager, row.OwnerStableId, out var unit)) continue;

                    Matches.Add(new Match
                    {
                        Unit = unit,
                        InstanceId = row.InstanceId,
                        Ordinal = row.TriggerOrdinal
                    });
                }

                return;
            }

            if (!SpellStableIdIndex.TryGet(entityManager, subjectStableId, out var subject)) return;

            if (!entityManager.HasBuffer<BuffEventSubscriptionElement>(subject)) return;

            var local = entityManager.GetBuffer<BuffEventSubscriptionElement>(subject);
            for (var index = 0; index < local.Length; index++)
            {
                var row = local[index];
                if (row.EventId != definition.Id.Value) continue;

                Matches.Add(new Match
                {
                    Unit = subject,
                    InstanceId = row.InstanceId,
                    Ordinal = row.TriggerOrdinal
                });
            }
        }

        static int Compare(Match left, Match right)
        {
            var id = left.InstanceId.CompareTo(right.InstanceId);
            return id != 0 ? id : left.Ordinal.CompareTo(right.Ordinal);
        }

        static bool TryInstance(EntityManager entityManager, Match match, out BuffInstanceElement instance)
        {
            instance = default;
            var instances = entityManager.GetBuffer<BuffInstanceElement>(match.Unit);
            for (var index = 0; index < instances.Length; index++)
            {
                var candidate = instances[index];
                if (candidate.InstanceId != match.InstanceId || candidate.Alive == 0) continue;

                instance = candidate;
                return true;
            }

            return false;
        }

        static bool TryCatalog(
            EntityManager entityManager,
            out Entity singleton,
            out BlobAssetReference<BuffCatalogBlob> catalog,
            out FormulaProgram[] programs,
            out IMessage[] messages)
        {
            singleton = Entity.Null;
            catalog = default;
            programs = null;
            messages = null;
            using var query =
                entityManager.CreateEntityQuery(ComponentType.ReadOnly<BuffCatalogReference>());
            if (query.CalculateEntityCount() != 1) return false;

            singleton = query.GetSingletonEntity();
            catalog = entityManager.GetComponentData<BuffCatalogReference>(singleton).Value;
            if (!catalog.IsCreated) return false;

            if (entityManager.HasComponent<BuffConditionPrograms>(singleton))
                programs = entityManager.GetComponentData<BuffConditionPrograms>(singleton).Items;

            if (entityManager.HasComponent<BuffRuntimeEffects>(singleton))
                messages = entityManager.GetComponentData<BuffRuntimeEffects>(singleton).Items;

            return true;
        }
    }
}
