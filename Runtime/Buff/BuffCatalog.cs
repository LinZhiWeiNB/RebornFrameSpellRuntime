using System;
using System.Collections.Generic;
using Google.Protobuf;
using Unity.Collections;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>目录中的一条效果绑定。</summary>
    public struct BuffEffectBinding
    {
        /// <summary>效果标识。</summary>
        public BuffEffectId EffectId;

        /// <summary>载荷版本。</summary>
        public ushort Version;

        /// <summary>载荷在目录字节中的起点。</summary>
        public int PayloadOffset;

        /// <summary>载荷字节数。</summary>
        public int PayloadLength;

        /// <summary>施加给谁。0 沿用，1 此 buff 的目标，2 此 buff 的来源。</summary>
        public int TargetParty;

        /// <summary>施加来源。0 沿用，1 此 buff 的目标，2 此 buff 的来源。</summary>
        public int SourceParty;

        /// <summary>施加目标公式在程序表中的下标。-1 表示没有公式。</summary>
        public int TargetFormula;

        /// <summary>施加来源公式在程序表中的下标。-1 表示没有公式。</summary>
        public int SourceFormula;
    }

    /// <summary>目录中的一条周期触发器。</summary>
    public struct BuffPeriodicTriggerDefinition
    {
        /// <summary>时钟 Tag。</summary>
        public TagId ClockTag;

        /// <summary>步进 Tag 与时钟 Tag 的匹配方式。</summary>
        public TagMatch Match;

        /// <summary>触发间隔。</summary>
        public int Interval;

        /// <summary>创建这条 Buff 时立刻执行一次。</summary>
        public bool TriggerOnCreate;

        /// <summary>效果在目录效果数组中的起点。</summary>
        public int EffectStart;

        /// <summary>效果数量。</summary>
        public int EffectCount;
    }

    /// <summary>目录中的一条事件订阅。</summary>
    public struct BuffEventTriggerDefinition
    {
        /// <summary>事件标识。</summary>
        public BuffEventId EventId;

        /// <summary>条件公式在程序表中的下标。-1 表示不筛选。</summary>
        public int Condition;

        /// <summary>效果在目录效果数组中的起点。</summary>
        public int EffectStart;

        /// <summary>效果数量。</summary>
        public int EffectCount;
    }

    /// <summary>冻结后的一条 Buff 定义。变长数据通过目录侧数组的区间引用。</summary>
    public struct BuffDefinition
    {
        /// <summary>定义标识。</summary>
        public BuffId Id;

        /// <summary>时长策略。</summary>
        public BuffDurationPolicy DurationPolicy;

        /// <summary>叠层身份。</summary>
        public BuffStackIdentity Identity;

        /// <summary>叠层上限。</summary>
        public int MaxStacks;

        /// <summary>达到上限后的行为。</summary>
        public BuffStackOverflow Overflow;

        /// <summary>剩余步数记录方式。</summary>
        public BuffDurationMode DurationMode;

        /// <summary>加层刷新策略。</summary>
        public BuffRefreshPolicy RefreshPolicy;

        /// <summary>加层周期重置策略。</summary>
        public BuffPeriodResetPolicy PeriodReset;

        /// <summary>互斥组。</summary>
        public TagId ExclusiveGroup;

        /// <summary>互斥优先级。</summary>
        public int ExclusivePriority;

        /// <summary>时长时钟 Tag。</summary>
        public TagId DurationClockTag;

        /// <summary>步进 Tag 与时长时钟 Tag 的匹配方式。</summary>
        public TagMatch DurationMatch;

        /// <summary>持续步数。</summary>
        public int DurationSteps;

        /// <summary>施加方式。</summary>
        public BuffGateMode RequirementMode;

        /// <summary>自定义施加公式在程序表中的下标。-1 表示不使用公式。</summary>
        public int RequirementCondition;

        /// <summary>施加 Tag 起点。</summary>
        public int RequirementTagStart;

        /// <summary>施加 Tag 数量。</summary>
        public int RequirementTagCount;

        /// <summary>免疫方式。</summary>
        public BuffGateMode ImmunityMode;

        /// <summary>自定义免疫公式在程序表中的下标。-1 表示不使用公式。</summary>
        public int ImmunityCondition;

        /// <summary>免疫 Tag 起点。</summary>
        public int ImmunityTagStart;

        /// <summary>免疫 Tag 数量。</summary>
        public int ImmunityTagCount;

        /// <summary>授予 Tag 起点。</summary>
        public int GrantedTagStart;

        /// <summary>授予 Tag 数量。</summary>
        public int GrantedTagCount;

        /// <summary>创建效果起点。</summary>
        public int CreateEffectStart;

        /// <summary>创建效果数量。</summary>
        public int CreateEffectCount;

        /// <summary>更新效果起点。</summary>
        public int UpdateEffectStart;

        /// <summary>更新效果数量。</summary>
        public int UpdateEffectCount;

        /// <summary>结束效果起点。</summary>
        public int RemoveEffectStart;

        /// <summary>结束效果数量。</summary>
        public int RemoveEffectCount;

        /// <summary>周期触发器起点。</summary>
        public int PeriodicStart;

        /// <summary>周期触发器数量。</summary>
        public int PeriodicCount;

        /// <summary>事件订阅起点。</summary>
        public int EventStart;

        /// <summary>事件订阅数量。</summary>
        public int EventCount;
    }

    /// <summary>冻结后的 Buff 目录。</summary>
    public struct BuffCatalogBlob
    {
        /// <summary>目录内容的一致性哈希，不含本字段自身。</summary>
        public ulong SchemaHash;

        /// <summary>按 BuffId 升序排列的定义。</summary>
        public BlobArray<BuffDefinition> Definitions;

        /// <summary>定义引用的 Tag 区间。</summary>
        public BlobArray<TagId> Tags;

        /// <summary>定义和触发器引用的效果区间。</summary>
        public BlobArray<BuffEffectBinding> Effects;

        /// <summary>周期触发器区间。</summary>
        public BlobArray<BuffPeriodicTriggerDefinition> PeriodicTriggers;

        /// <summary>事件订阅区间。</summary>
        public BlobArray<BuffEventTriggerDefinition> EventTriggers;

        /// <summary>效果参数的 protobuf 字节。</summary>
        public BlobArray<byte> Payloads;
    }

    /// <summary>
    ///     校验、排序并冻结 Buff 目录。
    /// </summary>
    public static class BuffCatalog
    {
        private const ulong FnvOffset = 14695981039346656037UL;
        private const ulong FnvPrime = 1099511628211UL;

        /// <summary>
        ///     校验、排序并冻结 Buff 定义。同一 ID 以后出现的定义为准。
        /// </summary>
        /// <param name="definitions">待构建的定义。</param>
        /// <param name="allocator">BlobAsset 的持久分配器。</param>
        /// <param name="effects">与目录效果数组顺序一致的参数消息。没有参数时为 null。</param>
        /// <param name="conditions">施加条件和事件条件编译好的公式。空公式不占位置。</param>
        /// <returns>冻结后的 Buff 目录。</returns>
        /// <exception cref="ArgumentNullException">定义列表为 null。</exception>
        /// <exception cref="ArgumentException">定义非法。</exception>
        public static BlobAssetReference<BuffCatalogBlob> Build(
            IReadOnlyList<BuffDefinitionData> definitions,
            Allocator allocator,
            out IMessage[] effects,
            out FormulaProgram[] conditions)
        {
            if (definitions == null) throw new ArgumentNullException(nameof(definitions));

            var lastIndex = new Dictionary<ulong, int>(definitions.Count);
            for (var index = 0; index < definitions.Count; index++)
            {
                var definition = definitions[index];
                if (definition == null) throw new ArgumentException("Buff 定义不能为 null。", nameof(definitions));

                Validate(definition);
                lastIndex[definition.Id.Value] = index;
            }

            var unique = new List<BuffDefinitionData>(lastIndex.Count);
            for (var index = 0; index < definitions.Count; index++)
            {
                var definition = definitions[index];
                if (lastIndex[definition.Id.Value] != index) continue;

                unique.Add(definition);
            }

            unique.Sort(DefinitionComparer.Instance);
            var hashes = new List<ulong>(unique.Count);
            for (var index = 0; index < unique.Count; index++)
                hashes.Add(HashDefinition(unique[index]));

            var tags = new List<TagId>();
            var effectBindings = new List<BuffEffectBinding>();
            var runtimeEffects = new List<IMessage>();
            var periodic = new List<BuffPeriodicTriggerDefinition>();
            BuffEvents.CollectLoaded();
            var events = new List<BuffEventTriggerDefinition>();
            var payloads = new List<byte>();
            var conditionPrograms = new List<FormulaProgram>();
            var built = new List<BuffDefinition>(unique.Count);
            var schema = FnvOffset;
            for (var index = 0; index < unique.Count; index++)
            {
                built.Add(Pack(
                    unique[index],
                    tags,
                    effectBindings,
                    runtimeEffects,
                    periodic,
                    events,
                    payloads,
                    conditionPrograms));
                schema = Mix(schema, hashes[index]);
            }

            using var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<BuffCatalogBlob>();
            root.SchemaHash = schema;
            var definitionArray =
                builder.Allocate(ref root.Definitions, built.Count);
            for (var index = 0; index < built.Count; index++) definitionArray[index] = built[index];

            Allocate(builder, ref root.Tags, tags);
            var effectArray =
                builder.Allocate(ref root.Effects, effectBindings.Count);
            for (var index = 0; index < effectBindings.Count; index++) effectArray[index] = effectBindings[index];

            var periodicArray =
                builder.Allocate(ref root.PeriodicTriggers, periodic.Count);
            for (var index = 0; index < periodic.Count; index++) periodicArray[index] = periodic[index];

            var eventArray =
                builder.Allocate(ref root.EventTriggers, events.Count);
            for (var index = 0; index < events.Count; index++) eventArray[index] = events[index];

            var payloadArray = builder.Allocate(ref root.Payloads, payloads.Count);
            for (var index = 0; index < payloads.Count; index++) payloadArray[index] = payloads[index];

            effects = runtimeEffects.ToArray();
            conditions = conditionPrograms.ToArray();
            return builder.CreateBlobAssetReference<BuffCatalogBlob>(allocator);
        }

        /// <summary>
        ///     在冻结目录中查找 Buff 定义下标。
        /// </summary>
        /// <param name="catalog">冻结目录。</param>
        /// <param name="id">Buff 标识。</param>
        /// <param name="index">找到的下标。</param>
        /// <returns>找到时为 true。</returns>
        public static bool TryFindDefinitionIndex(
            BlobAssetReference<BuffCatalogBlob> catalog,
            BuffId id,
            out int index)
        {
            if (!catalog.IsCreated)
            {
                index = -1;
                return false;
            }

            ref var definitions = ref catalog.Value.Definitions;
            var low = 0;
            var high = definitions.Length - 1;
            while (low <= high)
            {
                var middle = low + ((high - low) >> 1);
                var candidate = definitions[middle].Id;
                if (candidate == id)
                {
                    index = middle;
                    return true;
                }

                if (candidate.Value < id.Value)
                    low = middle + 1;
                else
                    high = middle - 1;
            }

            index = -1;
            return false;
        }

        private static void Allocate(
            BlobBuilder builder,
            ref BlobArray<TagId> target,
            List<TagId> source)
        {
            var array = builder.Allocate(ref target, source.Count);
            for (var index = 0; index < source.Count; index++) array[index] = source[index];
        }

        private static BuffDefinition Pack(
            BuffDefinitionData source,
            List<TagId> tags,
            List<BuffEffectBinding> effects,
            List<IMessage> runtimeEffects,
            List<BuffPeriodicTriggerDefinition> periodic,
            List<BuffEventTriggerDefinition> events,
            List<byte> payloads,
            List<FormulaProgram> conditions)
        {
            var definition = new BuffDefinition
            {
                Id = source.Id,
                DurationPolicy = source.DurationPolicy,
                Identity = source.Identity,
                MaxStacks = source.MaxStacks,
                Overflow = source.Overflow,
                DurationMode = source.DurationMode,
                RefreshPolicy = source.RefreshPolicy,
                PeriodReset = source.PeriodReset,
                ExclusiveGroup = source.ExclusiveGroup,
                ExclusivePriority = source.ExclusivePriority,
                DurationClockTag = source.DurationClockTag,
                DurationMatch = source.DurationMatch,
                DurationSteps = source.DurationSteps
            };
            var requirementMode = BuffGate.Requirement(source.RequirementMode, source.RequirementCondition);
            var immunityMode = BuffGate.Immunity(source.ImmunityMode);
            definition.RequirementMode = requirementMode;
            definition.RequirementCondition = requirementMode == BuffGateMode.Custom
                ? CompileCondition(source.RequirementCondition, conditions)
                : -1;
            definition.ImmunityMode = immunityMode;
            definition.ImmunityCondition = immunityMode == BuffGateMode.Custom
                ? CompileCondition(source.ImmunityCondition, conditions)
                : -1;
            definition.RequirementTagStart = tags.Count;
            AddTags(tags, source.RequirementTags);
            definition.RequirementTagCount = tags.Count - definition.RequirementTagStart;
            definition.ImmunityTagStart = tags.Count;
            AddTags(tags, source.ImmunityTags);
            definition.ImmunityTagCount = tags.Count - definition.ImmunityTagStart;
            definition.GrantedTagStart = tags.Count;
            AddTags(tags, source.GrantedTags);
            definition.GrantedTagCount = tags.Count - definition.GrantedTagStart;
            definition.CreateEffectStart = effects.Count;
            AddEffects(effects, runtimeEffects, payloads, source.CreateEffects, conditions, Array.Empty<string>());
            definition.CreateEffectCount = effects.Count - definition.CreateEffectStart;
            definition.UpdateEffectStart = effects.Count;
            AddEffects(effects, runtimeEffects, payloads, source.UpdateEffects, conditions, Array.Empty<string>());
            definition.UpdateEffectCount = effects.Count - definition.UpdateEffectStart;
            definition.RemoveEffectStart = effects.Count;
            AddEffects(effects, runtimeEffects, payloads, source.RemoveEffects, conditions, Array.Empty<string>());
            definition.RemoveEffectCount = effects.Count - definition.RemoveEffectStart;
            definition.PeriodicStart = periodic.Count;
            AddPeriodic(source.PeriodicTriggers, effects, runtimeEffects, payloads, periodic, conditions);
            definition.PeriodicCount = periodic.Count - definition.PeriodicStart;
            definition.EventStart = events.Count;
            AddEvents(source.EventTriggers, effects, runtimeEffects, payloads, events, conditions);
            definition.EventCount = events.Count - definition.EventStart;
            return definition;
        }

        private static void AddTags(List<TagId> target, List<TagId> source)
        {
            if (source == null) return;

            for (var index = 0; index < source.Count; index++) target.Add(source[index]);
        }

        private static void AddEffects(
            List<BuffEffectBinding> effects,
            List<IMessage> runtimeEffects,
            List<byte> payloads,
            List<BuffEffectAuthoring> source,
            List<FormulaProgram> conditions,
            string[] fields)
        {
            if (source == null) return;

            for (var index = 0; index < source.Count; index++)
            {
                var effect = source[index];
                var payload = PayloadBytes(effect.Payload);
                effects.Add(new BuffEffectBinding
                {
                    EffectId = effect.EffectId,
                    Version = effect.Version,
                    PayloadOffset = payloads.Count,
                    PayloadLength = payload.Length,
                    TargetParty = effect.TargetParty,
                    SourceParty = effect.SourceParty,
                    TargetFormula = CompileCondition(effect.Target, conditions, fields),
                    SourceFormula = CompileCondition(effect.Source, conditions, fields)
                });
                runtimeEffects.Add(effect.Payload);
                for (var byteIndex = 0; byteIndex < payload.Length; byteIndex++) payloads.Add(payload[byteIndex]);
            }
        }

        private static void AddPeriodic(
            List<BuffPeriodicTriggerAuthoring> source,
            List<BuffEffectBinding> effects,
            List<IMessage> runtimeEffects,
            List<byte> payloads,
            List<BuffPeriodicTriggerDefinition> periodic,
            List<FormulaProgram> conditions)
        {
            if (source == null) return;

            for (var index = 0; index < source.Count; index++)
            {
                var trigger = source[index];
                var start = effects.Count;
                AddEffects(effects, runtimeEffects, payloads, trigger.Effects, conditions, Array.Empty<string>());
                periodic.Add(new BuffPeriodicTriggerDefinition
                {
                    ClockTag = trigger.ClockTag,
                    Match = trigger.Match,
                    Interval = trigger.Interval,
                    TriggerOnCreate = trigger.TriggerOnCreate,
                    EffectStart = start,
                    EffectCount = effects.Count - start
                });
            }
        }

        private static void AddEvents(
            List<BuffEventTriggerAuthoring> source,
            List<BuffEffectBinding> effects,
            List<IMessage> runtimeEffects,
            List<byte> payloads,
            List<BuffEventTriggerDefinition> eventTriggers,
            List<FormulaProgram> conditions)
        {
            if (source == null) return;

            for (var index = 0; index < source.Count; index++)
            {
                var trigger = source[index];
                var effectStart = effects.Count;
                var definition = BuffEvents.Find(trigger.EventId);
                var fields = definition == null ? Array.Empty<string>() : FieldNames(definition.Fields);
                AddEffects(effects, runtimeEffects, payloads, trigger.Effects, conditions, fields);
                eventTriggers.Add(new BuffEventTriggerDefinition
                {
                    EventId = trigger.EventId,
                    Condition = CompileCondition(trigger.Condition, conditions, fields),
                    EffectStart = effectStart,
                    EffectCount = effects.Count - effectStart
                });
            }
        }

        private static string[] FieldNames(BuffEventField[] fields)
        {
            if (fields == null || fields.Length == 0) return Array.Empty<string>();

            var names = new string[fields.Length];
            for (var index = 0; index < fields.Length; index++) names[index] = fields[index].Name;

            return names;
        }

        private static int CompileCondition(string source, List<FormulaProgram> conditions)
        {
            return CompileCondition(source, conditions, Array.Empty<string>());
        }

        private static int CompileCondition(string source, List<FormulaProgram> conditions, string[] fields)
        {
            if (string.IsNullOrWhiteSpace(source)) return -1;

            if (!FormulaProgram.TryCompile(source, fields, out var program, out _)) return -1;

            conditions.Add(program);
            return conditions.Count - 1;
        }

        private static void Validate(BuffDefinitionData definition)
        {
            if (definition.Id.Value == 0
                || LibraryBuff.IsReserved(definition.Id.AuthorId, definition.Id.LocalId))
                throw new ArgumentException($"Buff {definition.Id} 占用无效或库保留编号。");

            if (definition.DurationPolicy == BuffDurationPolicy.None
                || definition.Identity == BuffStackIdentity.None
                || definition.Overflow == BuffStackOverflow.None
                || definition.DurationMode == BuffDurationMode.None
                || definition.RefreshPolicy == BuffRefreshPolicy.None
                || definition.PeriodReset == BuffPeriodResetPolicy.None)
                throw new ArgumentException($"Buff {definition.Id} 的策略未设置。");

            if (definition.DurationPolicy == BuffDurationPolicy.Instant)
            {
                ValidateInstant(definition);
            }
            else
            {
                if (definition.MaxStacks < 1 || definition.MaxStacks > LibraryBuff.MaxStacks)
                    throw new ArgumentException($"Buff {definition.Id} 的叠层上限非法。");
            }

            ValidateFormula(definition.Id, definition.RequirementCondition, "施加条件");
            ValidateFormula(definition.Id, definition.ImmunityCondition, "免疫条件");
            if (definition.DurationPolicy == BuffDurationPolicy.Duration)
            {
                if (definition.DurationSteps < 1
                    || definition.DurationSteps > LibraryBuff.MaxDurationSteps
                    || definition.DurationClockTag == LibraryTags.None)
                    throw new ArgumentException($"Buff {definition.Id} 的持续时钟非法。");
            }

            ValidateEffects(definition.Id, definition.CreateEffects,
                definition.DurationPolicy == BuffDurationPolicy.Instant);
            ValidateEffects(definition.Id, definition.UpdateEffects, false);
            ValidateEffects(definition.Id, definition.RemoveEffects, false);
            ValidateApplyFormulas(definition.Id, definition.CreateEffects, Array.Empty<string>());
            ValidateApplyFormulas(definition.Id, definition.UpdateEffects, Array.Empty<string>());
            ValidateApplyFormulas(definition.Id, definition.RemoveEffects, Array.Empty<string>());
            ValidateAim(definition.Id, definition.CreateEffects, Array.Empty<string>());
            ValidateAim(definition.Id, definition.UpdateEffects, Array.Empty<string>());
            ValidateAim(definition.Id, definition.RemoveEffects, Array.Empty<string>());
            ValidatePeriodic(definition);
            ValidateEvents(definition);
        }

        private static void ValidateInstant(BuffDefinitionData definition)
        {
            if (definition.MaxStacks != 0
                || definition.DurationSteps != 0
                || (definition.GrantedTags != null && definition.GrantedTags.Count > 0)
                || (definition.PeriodicTriggers != null && definition.PeriodicTriggers.Count > 0)
                || (definition.EventTriggers != null && definition.EventTriggers.Count > 0)
                || (definition.UpdateEffects != null && definition.UpdateEffects.Count > 0)
                || (definition.RemoveEffects != null && definition.RemoveEffects.Count > 0))
                throw new ArgumentException($"瞬时 Buff {definition.Id} 不能持有实例状态或结束效果。");
        }

        private static void ValidateEffects(
            BuffId owner,
            List<BuffEffectAuthoring> effects,
            bool instant)
        {
            if (effects == null) return;

            for (var index = 0; index < effects.Count; index++)
            {
                var effect = effects[index];
                if (effect.EffectId.Value == 0) throw new ArgumentException($"Buff {owner} 含有无效效果。");

                var library = LibraryBuff.IsReserved(effect.EffectId.AuthorId, effect.EffectId.LocalId);
                if (library && !IsBuiltinEffect(effect.EffectId))
                    throw new ArgumentException($"效果 {effect.EffectId} 占用未公开的库保留编号。");

                if (IsBuiltinEffect(effect.EffectId)
                    && effect.Version != LibraryBuff.BuiltinPayloadVersion)
                    throw new ArgumentException($"效果 {effect.EffectId} 的载荷版本不正确。");

                if (instant && effect.EffectId == LibraryBuff.GrantTagEffect)
                    throw new ArgumentException($"瞬时 Buff {owner} 不能登记 Tag。");

                ValidateBuiltinPayload(owner, effect);
            }
        }

        private static void ValidateBuiltinPayload(BuffId owner, BuffEffectAuthoring effect)
        {
            if (effect.EffectId == LibraryBuff.ApplyBuffEffect)
            {
                var apply = effect.Payload as ApplyBuffEffectConfig;
                if (apply == null
                    || !IsParty(apply.TargetParty)
                    || !IsParty(apply.SourceParty))
                    throw new ArgumentException($"Buff {owner} 的施加 Buff 参数无效。");

                if (apply.BuffId == 0)
                    throw new ArgumentException($"Buff {owner} 还没有选择要施加的 Buff。");

                return;
            }

            if (effect.EffectId == LibraryBuff.RemoveBuffEffect)
            {
                var remove = effect.Payload as RemoveBuffEffectConfig;
                if (remove == null
                    || remove.BuffId == 0
                    || !IsParty(remove.SubjectParty)
                    || remove.SourceFilter < (int)BuffSourceFilter.Any
                    || remove.SourceFilter > (int)BuffSourceFilter.EffectTarget)
                    throw new ArgumentException($"Buff {owner} 的按定义移除参数无效。");

                return;
            }

            if (effect.EffectId == LibraryBuff.DispelByTagEffect)
            {
                var dispel = effect.Payload as DispelByTagBuffEffectConfig;
                if (dispel == null
                    || dispel.Tag == 0
                    || !IsParty(dispel.SubjectParty)
                    || dispel.Limit < 0)
                    throw new ArgumentException($"Buff {owner} 的按标签驱散参数无效。");

                return;
            }

            if (effect.EffectId == LibraryBuff.ChangeStacksEffect)
            {
                var stacks = effect.Payload as ChangeStacksBuffEffectConfig;
                if (stacks == null
                    || !IsParty(stacks.SubjectParty)
                    || (string.IsNullOrWhiteSpace(stacks.Formula) && stacks.Delta == 0))
                    throw new ArgumentException($"Buff {owner} 的改层数参数无效。");

                return;
            }

            if (effect.EffectId == LibraryBuff.RefreshDurationEffect)
            {
                var refresh = effect.Payload as RefreshDurationBuffEffectConfig;
                if (refresh == null || !IsParty(refresh.SubjectParty))
                    throw new ArgumentException($"Buff {owner} 的刷新持续参数无效。");

                return;
            }

            if (effect.EffectId == LibraryBuff.SummonUnitEffect)
            {
                var summon = effect.Payload as SummonUnitBuffEffectConfig;
                if (summon == null
                    || summon.UnitId == 0
                    || !IsParty(summon.OwnerParty)
                    || !IsParty(summon.AnchorParty)
                    || (string.IsNullOrWhiteSpace(summon.Formula)
                        && (summon.Count < 1 || summon.Count > LibraryBuff.MaxSummonCount)))
                    throw new ArgumentException($"Buff {owner} 的召唤单位参数无效。");

                return;
            }

            if (effect.EffectId == LibraryBuff.CastSpellEffect)
            {
                var cast = effect.Payload as CastSpellBuffEffectConfig;
                if (cast == null
                    || cast.SpellId == 0
                    || !IsParty(cast.CasterParty)
                    || cast.TargetParty < (int)BuffCastAim.None
                    || cast.TargetParty > (int)BuffCastAim.Source
                    || (cast.TargetParty != (int)BuffCastAim.None && cast.TargetTag == 0))
                    throw new ArgumentException($"Buff {owner} 的使用技能参数无效。");

                return;
            }

            if (effect.EffectId == LibraryBuff.WriteEventFieldEffect)
            {
                var write = effect.Payload as WriteEventFieldBuffEffectConfig;
                if (write == null) return;

                for (var index = 0; index < write.Entries.Count; index++)
                {
                    var entry = write.Entries[index];
                    if (!string.IsNullOrWhiteSpace(entry.Formula) && string.IsNullOrWhiteSpace(entry.Field))
                        throw new ArgumentException($"Buff {owner} 的写入事件参数无效。");
                }
            }
        }

        private static bool IsParty(int party)
        {
            return party == (int)BuffEffectParty.Target || party == (int)BuffEffectParty.Source;
        }

        private static bool IsBuiltinEffect(BuffEffectId effect)
        {
            return effect == LibraryBuff.AddModifierEffect
                   || effect == LibraryBuff.RequestCurrentValueEffect
                   || effect == LibraryBuff.GrantTagEffect
                   || effect == LibraryBuff.RemoveTagEffect
                   || effect == LibraryBuff.ApplyBuffEffect
                   || effect == LibraryBuff.RemoveBuffEffect
                   || effect == LibraryBuff.DispelByTagEffect
                   || effect == LibraryBuff.ChangeStacksEffect
                   || effect == LibraryBuff.RefreshDurationEffect
                   || effect == LibraryBuff.SummonUnitEffect
                   || effect == LibraryBuff.CastSpellEffect
                   || effect == LibraryBuff.WriteEventFieldEffect;
        }

        private static void ValidatePeriodic(BuffDefinitionData definition)
        {
            if (definition.PeriodicTriggers == null) return;

            for (var index = 0; index < definition.PeriodicTriggers.Count; index++)
            {
                var trigger = definition.PeriodicTriggers[index];
                if (trigger.Interval < 1) throw new ArgumentException($"Buff {definition.Id} 的周期间隔必须为正数。");

                ValidateEffects(definition.Id, trigger.Effects, false);
                ValidateApplyFormulas(definition.Id, trigger.Effects, Array.Empty<string>());
                ValidateAim(definition.Id, trigger.Effects, Array.Empty<string>());
            }
        }

        private static void ValidateEvents(BuffDefinitionData definition)
        {
            if (definition.EventTriggers == null) return;

            for (var index = 0; index < definition.EventTriggers.Count; index++)
            {
                var trigger = definition.EventTriggers[index];
                var evt = BuffEvents.Find(trigger.EventId);
                if (trigger.EventId.Value == 0 || evt == null)
                    throw new ArgumentException($"Buff {definition.Id} 的事件没有登记。");

                var names = FieldNames(evt.Fields);
                ValidateFormula(definition.Id, trigger.Condition, "事件条件", names);
                ValidateEffects(definition.Id, trigger.Effects, false);
                ValidateWriteFormulas(definition.Id, trigger.Effects, names);
                ValidateApplyFormulas(definition.Id, trigger.Effects, names);
                ValidateAim(definition.Id, trigger.Effects, names);
            }
        }

        private static ulong HashDefinition(BuffDefinitionData definition)
        {
            var hash = FnvOffset;
            hash = Mix(hash, definition.Id.Value);
            hash = Mix(hash, (byte)definition.DurationPolicy);
            hash = Mix(hash, (byte)definition.Identity);
            hash = Mix(hash, (uint)definition.MaxStacks);
            hash = Mix(hash, (byte)definition.Overflow);
            hash = Mix(hash, (byte)definition.DurationMode);
            hash = Mix(hash, (byte)definition.RefreshPolicy);
            hash = Mix(hash, (byte)definition.PeriodReset);
            hash = Mix(hash, definition.ExclusiveGroup.Value);
            hash = Mix(hash, (uint)definition.ExclusivePriority);
            hash = Mix(hash, definition.DurationClockTag.Value);
            hash = Mix(hash, (byte)definition.DurationMatch);
            hash = Mix(hash, (uint)definition.DurationSteps);
            hash = Mix(hash, (byte)BuffGate.Requirement(definition.RequirementMode, definition.RequirementCondition));
            hash = HashText(hash, definition.RequirementCondition);
            hash = HashTags(hash, definition.RequirementTags);
            hash = Mix(hash, (byte)BuffGate.Immunity(definition.ImmunityMode));
            hash = HashText(hash, definition.ImmunityCondition);
            hash = HashTags(hash, definition.ImmunityTags);
            hash = HashTags(hash, definition.GrantedTags);
            hash = HashEffects(hash, definition.CreateEffects);
            hash = HashEffects(hash, definition.UpdateEffects);
            hash = HashEffects(hash, definition.RemoveEffects);
            if (definition.PeriodicTriggers != null)
                for (var index = 0; index < definition.PeriodicTriggers.Count; index++)
                {
                    var trigger = definition.PeriodicTriggers[index];
                    hash = Mix(hash, trigger.ClockTag.Value);
                    hash = Mix(hash, (byte)trigger.Match);
                    hash = Mix(hash, (uint)trigger.Interval);
                    hash = Mix(hash, trigger.TriggerOnCreate ? (byte)1 : (byte)0);
                    hash = HashEffects(hash, trigger.Effects);
                }

            if (definition.EventTriggers != null)
                for (var index = 0; index < definition.EventTriggers.Count; index++)
                {
                    var trigger = definition.EventTriggers[index];
                    hash = Mix(hash, trigger.EventId.Value);
                    hash = HashText(hash, trigger.Condition);
                    hash = HashEffects(hash, trigger.Effects);
                }

            return hash;
        }

        private static void ValidateApplyFormulas(BuffId owner, List<BuffEffectAuthoring> effects, string[] fields)
        {
            if (effects == null) return;

            for (var index = 0; index < effects.Count; index++)
            {
                var effect = effects[index];
                if (effect.EffectId != LibraryBuff.ApplyBuffEffect) continue;

                var apply = effect.Payload as ApplyBuffEffectConfig;
                if (apply == null) continue;

                ValidateFormula(owner, apply.Target, "施加对象", fields);
                ValidateFormula(owner, apply.Source, "施加来源", fields);
            }

            for (var index = 0; index < effects.Count; index++)
            {
                var effect = effects[index];
                if (effect.EffectId == LibraryBuff.RemoveBuffEffect)
                {
                    var remove = effect.Payload as RemoveBuffEffectConfig;
                    if (remove != null) ValidateFormula(owner, remove.Subject, "移除对象", fields);
                }
                else if (effect.EffectId == LibraryBuff.DispelByTagEffect)
                {
                    var dispel = effect.Payload as DispelByTagBuffEffectConfig;
                    if (dispel != null) ValidateFormula(owner, dispel.Subject, "驱散对象", fields);
                }
                else if (effect.EffectId == LibraryBuff.ChangeStacksEffect)
                {
                    var stacks = effect.Payload as ChangeStacksBuffEffectConfig;
                    if (stacks != null) ValidateFormula(owner, stacks.Subject, "层数对象", fields);
                }
                else if (effect.EffectId == LibraryBuff.RefreshDurationEffect)
                {
                    var refresh = effect.Payload as RefreshDurationBuffEffectConfig;
                    if (refresh != null) ValidateFormula(owner, refresh.Subject, "刷新对象", fields);
                }
                else if (effect.EffectId == LibraryBuff.SummonUnitEffect)
                {
                    var summon = effect.Payload as SummonUnitBuffEffectConfig;
                    if (summon == null) continue;

                    ValidateFormula(owner, summon.Owner, "召唤归属", fields);
                    ValidateFormula(owner, summon.Anchor, "召唤锚点", fields);
                }
                else if (effect.EffectId == LibraryBuff.CastSpellEffect)
                {
                    var cast = effect.Payload as CastSpellBuffEffectConfig;
                    if (cast != null) ValidateFormula(owner, cast.Caster, "施法者", fields);
                }
                else if (effect.EffectId == LibraryBuff.InterruptCastEffect)
                {
                    var interrupt = effect.Payload as InterruptCastBuffEffectConfig;
                    if (interrupt != null) ValidateFormula(owner, interrupt.Subject, "打断对象", fields);
                }
            }
        }

        private static void ValidateWriteFormulas(BuffId owner, List<BuffEffectAuthoring> effects, string[] fields)
        {
            if (effects == null) return;

            for (var index = 0; index < effects.Count; index++)
            {
                var effect = effects[index];
                if (effect.EffectId != LibraryBuff.WriteEventFieldEffect) continue;

                var write = effect.Payload as WriteEventFieldBuffEffectConfig;
                if (write == null) continue;

                for (var entryIndex = 0; entryIndex < write.Entries.Count; entryIndex++)
                    ValidateFormula(owner, write.Entries[entryIndex].Formula, "写入事件", fields);
            }
        }

        private static void ValidateAim(BuffId owner, List<BuffEffectAuthoring> effects, string[] fields)
        {
            if (effects == null) return;

            for (var index = 0; index < effects.Count; index++)
            {
                var effect = effects[index];
                if (effect.TargetParty < 0 || effect.TargetParty > 2 || effect.SourceParty < 0 || effect.SourceParty > 2)
                    throw new ArgumentException($"Buff {owner} 的施加目标或来源无效。");

                ValidateFormula(owner, effect.Target, "施加给", fields);
                ValidateFormula(owner, effect.Source, "施加来源", fields);
            }
        }

        private static void ValidateFormula(BuffId owner, string source, string name)
        {
            ValidateFormula(owner, source, name, Array.Empty<string>());
        }

        private static void ValidateFormula(BuffId owner, string source, string name, string[] fields)
        {
            if (string.IsNullOrWhiteSpace(source)) return;

            if (!FormulaProgram.TryCompile(source, fields, out _, out var error))
                throw new ArgumentException($"Buff {owner} 的{name}无法编译：{error}");
        }

        private static ulong HashText(ulong hash, string text)
        {
            if (string.IsNullOrEmpty(text)) return Mix(hash, 0);

            hash = Mix(hash, (uint)text.Length);
            for (var index = 0; index < text.Length; index++) hash = Mix(hash, text[index]);

            return hash;
        }

        private static ulong HashTags(ulong hash, List<TagId> tags)
        {
            if (tags == null) return Mix(hash, 0U);

            hash = Mix(hash, (uint)tags.Count);
            for (var index = 0; index < tags.Count; index++) hash = Mix(hash, tags[index].Value);

            return hash;
        }

        private static ulong HashEffects(ulong hash, List<BuffEffectAuthoring> effects)
        {
            if (effects == null) return Mix(hash, 0U);

            hash = Mix(hash, (uint)effects.Count);
            for (var index = 0; index < effects.Count; index++)
            {
                var effect = effects[index];
                hash = Mix(hash, effect.EffectId.Value);
                hash = Mix(hash, effect.Version);
                hash = Mix(hash, (uint)effect.TargetParty);
                hash = Mix(hash, (uint)effect.SourceParty);
                hash = HashText(hash, effect.Target);
                hash = HashText(hash, effect.Source);
                var payload = PayloadBytes(effect.Payload);
                var length = payload.Length;
                hash = Mix(hash, (uint)length);
                for (var byteIndex = 0; byteIndex < length; byteIndex++) hash = Mix(hash, payload[byteIndex]);
            }

            return hash;
        }

        private static ulong Mix(ulong hash, ulong value)
        {
            for (var index = 0; index < 8; index++) hash = Mix(hash, (byte)(value >> (8 * index)));

            return hash;
        }

        private static ulong Mix(ulong hash, uint value)
        {
            return Mix(hash, (ulong)value);
        }

        private static ulong Mix(ulong hash, byte value)
        {
            return (hash ^ value) * FnvPrime;
        }

        private static byte[] PayloadBytes(IMessage payload)
        {
            if (payload == null) return Array.Empty<byte>();

            return payload.ToByteArray();
        }

        private sealed class DefinitionComparer : IComparer<BuffDefinitionData>
        {
            internal static readonly DefinitionComparer Instance = new();

            public int Compare(BuffDefinitionData left, BuffDefinitionData right)
            {
                return left.Id.CompareTo(right.Id);
            }
        }
    }
}