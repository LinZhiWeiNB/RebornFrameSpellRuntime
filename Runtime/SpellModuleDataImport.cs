using System;
using System.Collections.Generic;
using System.Reflection;
using Google.Protobuf;
using Google.Protobuf.Collections;
using Google.Protobuf.Reflection;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     把 <see cref="SpellModuleData" /> 转成启动器使用的托管定义。
    /// </summary>
    internal static class SpellModuleDataImport
    {
        /// <summary>
        ///     读出模块里的 Tag。
        /// </summary>
        /// <param name="data">一份法术模块数据。</param>
        /// <returns>Tag 定义。</returns>
        public static List<TagDefinition> Tags(SpellModuleData data)
        {
            var tags = new List<TagDefinition>(data.Tags.Count);
            for (var index = 0; index < data.Tags.Count; index++)
            {
                var source = data.Tags[index];
                tags.Add(new TagDefinition
                {
                    Id = new TagId(source.Id),
                    ParentId = new TagId(source.ParentId)
                });
            }

            return tags;
        }

        /// <summary>
        ///     读出模块里的属性定义。
        /// </summary>
        /// <param name="data">一份法术模块数据。</param>
        /// <returns>属性定义。</returns>
        public static List<AttributeDefinition> Attributes(SpellModuleData data)
        {
            var attributes = new List<AttributeDefinition>(data.Attributes.Count);
            for (var index = 0; index < data.Attributes.Count; index++)
            {
                var source = data.Attributes[index];
                attributes.Add(new AttributeDefinition
                {
                    Id = new AttributeId(source.Id),
                    ValueKind = (AttributeValueKind)source.ValueKind,
                    Behavior = (AttributeBehavior)source.Behavior,
                    NonNegative = (byte)(source.NonNegative ? 1 : 0),
                    ScaleCurrentWithMax = (byte)(source.ScaleCurrentWithMax ? 1 : 0)
                });
            }

            return attributes;
        }

        /// <summary>
        ///     读出模块里全体单位拥有的属性。旧数据里的数值会被忽略。
        /// </summary>
        /// <param name="data">一份法术模块数据。</param>
        /// <returns>属性列表。</returns>
        public static List<UnitAttributePresetEntry> AttributeLayout(SpellModuleData data)
        {
            var layout = new List<UnitAttributePresetEntry>(data.AttributeLayout.Count);
            for (var index = 0; index < data.AttributeLayout.Count; index++)
            {
                layout.Add(new UnitAttributePresetEntry
                {
                    Id = new AttributeId(data.AttributeLayout[index].AttributeId)
                });
            }

            return layout;
        }

        /// <summary>
        ///     读出模块里的 Buff。
        /// </summary>
        /// <param name="data">一份法术模块数据。</param>
        /// <returns>Buff 定义。</returns>
        /// <exception cref="ArgumentException">效果版本超出 16 位。</exception>
        public static List<BuffDefinitionData> Buffs(SpellModuleData data)
        {
            var buffs = new List<BuffDefinitionData>(data.Buffs.Count);
            for (var index = 0; index < data.Buffs.Count; index++) buffs.Add(Buff(data.Buffs[index]));

            return buffs;
        }

        /// <summary>
        ///     读出模块里的法术。
        /// </summary>
        /// <param name="data">一份法术模块数据。</param>
        /// <returns>法术定义。</returns>
        public static List<SpellDefinitionData> Spells(SpellModuleData data)
        {
            var spells = new List<SpellDefinitionData>(data.Spells.Count);
            for (var index = 0; index < data.Spells.Count; index++) spells.Add(Spell(data.Spells[index]));

            return spells;
        }

        private static SpellDefinitionData Spell(SpellData source)
        {
            var definition = new SpellDefinitionData
            {
                Id = new SpellId(source.Id),
                Activation = (SpellActivation)source.Activation,
                DurationFrames = source.DurationFrames,
                CooldownFrames = source.CooldownFrames,
                CooldownSteps = source.CooldownSteps ?? string.Empty,
                AdmissionCondition = source.AdmissionCondition ?? string.Empty,
                CooldownClockTag = new TagId(source.CooldownClockTag),
                CooldownMatch = (TagMatch)source.CooldownMatch,
                Events = SpellEvents(source.Events),
                PresentationTracks = PresentationTracks(source.PresentationTracks)
            };
            if (source.EndEvent != null && source.EndEvent.Trigger != 0) definition.EndEvent = SpellEvent(source.EndEvent);

            if (source.CooldownEvent != null && source.CooldownEvent.Trigger != 0)
                definition.CooldownEvent = SpellEvent(source.CooldownEvent);

            if (source.InterruptEvent != null && source.InterruptEvent.Trigger != 0)
                definition.InterruptEvent = SpellEvent(source.InterruptEvent);

            return definition;
        }

        private static List<SpellEventAuthoring> SpellEvents(RepeatedField<SpellEventConfig> source)
        {
            var events = new List<SpellEventAuthoring>(source.Count);
            for (var index = 0; index < source.Count; index++) events.Add(SpellEvent(source[index]));

            return events;
        }

        private static SpellEventAuthoring SpellEvent(SpellEventConfig source)
        {
            return new SpellEventAuthoring
            {
                Trigger = (SpellEventTrigger)source.Trigger,
                Frame = source.Frame,
                SignalId = new BuffSignalId(source.SignalId),
                CooldownFrames = source.CooldownFrames,
                Tags = TagIds(source.Tags),
                Match = (TagMatch)source.Match,
                IgnoreCastMask = source.IgnoreCastMask,
                TargetCondition = source.TargetCondition ?? string.Empty,
                Buffs = BuffIds(source.BuffIds)
            };
        }

        private static List<SpellPresentationTrackAuthoring> PresentationTracks(
            RepeatedField<SpellPresentationTrack> source)
        {
            var tracks = new List<SpellPresentationTrackAuthoring>(source.Count);
            for (var index = 0; index < source.Count; index++)
            {
                var track = source[index];
                tracks.Add(new SpellPresentationTrackAuthoring
                {
                    TypeId = new SpellPresentationTrackId(track.TypeId),
                    StartSeconds = track.StartSeconds,
                    DurationSeconds = track.DurationSeconds,
                    Parameters = track.Parameters.Length == 0
                        ? Array.Empty<byte>()
                        : track.Parameters.ToByteArray()
                });
            }

            return tracks;
        }

        private static List<BuffId> BuffIds(RepeatedField<ulong> source)
        {
            var buffs = new List<BuffId>(source.Count);
            for (var index = 0; index < source.Count; index++) buffs.Add(new BuffId(source[index]));

            return buffs;
        }

        private static BuffDefinitionData Buff(BuffDefinitionConfig source)
        {
            return new BuffDefinitionData
            {
                Id = new BuffId(source.Id),
                DurationPolicy = (BuffDurationPolicy)source.DurationPolicy,
                Identity = (BuffStackIdentity)source.Identity,
                MaxStacks = source.MaxStacks,
                Overflow = (BuffStackOverflow)source.Overflow,
                DurationMode = (BuffDurationMode)source.DurationMode,
                RefreshPolicy = (BuffRefreshPolicy)source.RefreshPolicy,
                PeriodReset = (BuffPeriodResetPolicy)source.PeriodReset,
                ExclusiveGroup = new TagId(source.ExclusiveGroup),
                ExclusivePriority = source.ExclusivePriority,
                DurationClockTag = new TagId(source.DurationClockTag),
                DurationMatch = (TagMatch)source.DurationMatch,
                DurationSteps = source.DurationSteps,
                RequirementCondition = source.RequirementCondition ?? string.Empty,
                RequirementMode = (BuffGateMode)source.RequirementMode,
                RequirementTags = TagIds(source.RequirementTags),
                ImmunityCondition = source.ImmunityCondition ?? string.Empty,
                ImmunityMode = (BuffGateMode)source.ImmunityMode,
                ImmunityTags = TagIds(source.ImmunityTags),
                GrantedTags = TagIds(source.GrantedTags),
                CreateEffects = Effects(source.CreateEffects),
                UpdateEffects = Effects(source.UpdateEffects),
                RemoveEffects = Effects(source.RemoveEffects),
                PeriodicTriggers = Periodics(source.PeriodicTriggers),
                EventTriggers = Events(source.EventTriggers)
            };
        }

        private static List<TagId> TagIds(RepeatedField<ulong> source)
        {
            var tags = new List<TagId>(source.Count);
            for (var index = 0; index < source.Count; index++) tags.Add(new TagId(source[index]));

            return tags;
        }

        private static List<BuffEffectAuthoring> Effects(RepeatedField<BuffEffectConfig> source)
        {
            var effects = new List<BuffEffectAuthoring>(source.Count);
            for (var index = 0; index < source.Count; index++)
            {
                var effect = source[index];
                if (effect.Version > ushort.MaxValue) throw new ArgumentException($"效果 {effect.EffectId} 的载荷版本超出范围。");

                var payload = effect.Parameters.Length == 0
                    ? Array.Empty<byte>()
                    : effect.Parameters.ToByteArray();
                effects.Add(new BuffEffectAuthoring
                {
                    EffectId = new BuffEffectId(effect.EffectId),
                    Version = (ushort)effect.Version,
                    Payload = ParsePayload(new BuffEffectId(effect.EffectId), payload),
                    TargetParty = effect.TargetParty,
                    SourceParty = effect.SourceParty,
                    Target = effect.Target ?? string.Empty,
                    Source = effect.Source ?? string.Empty
                });
            }

            return effects;
        }

        private static IMessage ParsePayload(BuffEffectId effectId, byte[] payload)
        {
            if (effectId == LibraryBuff.AddModifierEffect) return AddModifierBuffEffectConfig.Parser.ParseFrom(payload);

            if (effectId == LibraryBuff.RequestCurrentValueEffect)
                return RequestCurrentValueBuffEffectConfig.Parser.ParseFrom(payload);

            if (effectId == LibraryBuff.GrantTagEffect) return GrantTagBuffEffectConfig.Parser.ParseFrom(payload);

            if (effectId == LibraryBuff.RemoveTagEffect) return RemoveTagBuffEffectConfig.Parser.ParseFrom(payload);

            if (effectId == LibraryBuff.ApplyBuffEffect) return ApplyBuffEffectConfig.Parser.ParseFrom(payload);

            if (effectId == LibraryBuff.RemoveBuffEffect) return RemoveBuffEffectConfig.Parser.ParseFrom(payload);

            if (effectId == LibraryBuff.DispelByTagEffect) return DispelByTagBuffEffectConfig.Parser.ParseFrom(payload);

            if (effectId == LibraryBuff.ChangeStacksEffect) return ChangeStacksBuffEffectConfig.Parser.ParseFrom(payload);

            if (effectId == LibraryBuff.RefreshDurationEffect)
                return RefreshDurationBuffEffectConfig.Parser.ParseFrom(payload);

            if (effectId == LibraryBuff.SummonUnitEffect) return SummonUnitBuffEffectConfig.Parser.ParseFrom(payload);

            if (effectId == LibraryBuff.CastSpellEffect) return CastSpellBuffEffectConfig.Parser.ParseFrom(payload);

            if (effectId == LibraryBuff.InterruptCastEffect)
                return InterruptCastBuffEffectConfig.Parser.ParseFrom(payload);

            if (effectId == LibraryBuff.WriteEventFieldEffect)
                return WriteEventFieldBuffEffectConfig.Parser.ParseFrom(payload);

            if (payload.Length == 0) return null;

            return new RawEffectMessage(payload);
        }

        private static List<BuffPeriodicTriggerAuthoring> Periodics(RepeatedField<BuffPeriodicTriggerConfig> source)
        {
            var triggers = new List<BuffPeriodicTriggerAuthoring>(source.Count);
            for (var index = 0; index < source.Count; index++)
            {
                var trigger = source[index];
                triggers.Add(new BuffPeriodicTriggerAuthoring
                {
                    ClockTag = new TagId(trigger.ClockTag),
                    Match = (TagMatch)trigger.Match,
                    Interval = trigger.Interval,
                    TriggerOnCreate = trigger.TriggerOnCreate,
                    Effects = Effects(trigger.Effects)
                });
            }

            return triggers;
        }

        private static List<BuffEventTriggerAuthoring> Events(RepeatedField<BuffEventTriggerConfig> source)
        {
            var triggers = new List<BuffEventTriggerAuthoring>(source.Count);
            for (var index = 0; index < source.Count; index++)
            {
                var trigger = source[index];
                triggers.Add(new BuffEventTriggerAuthoring
                {
                    EventId = new BuffEventId(trigger.EventId),
                    Condition = trigger.Condition ?? string.Empty,
                    Effects = Effects(trigger.Effects)
                });
            }

            return triggers;
        }

        private sealed class RawEffectMessage : IMessage
        {
            private static readonly MethodInfo WriteRawBytesMethod = typeof(CodedOutputStream).GetMethod(
                "WriteRawBytes",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(byte[]) },
                null);

            private readonly byte[] _bytes;

            public RawEffectMessage(byte[] bytes)
            {
                _bytes = bytes;
            }

            public MessageDescriptor Descriptor => throw new NotSupportedException("未识别的效果参数没有消息描述。");

            public int CalculateSize()
            {
                return _bytes.Length;
            }

            public void WriteTo(CodedOutputStream output)
            {
                // 项目自定义效果的字节原样进入目录，不能再包一层字段。
                WriteRawBytesMethod.Invoke(output, new object[] { _bytes });
            }

            public void MergeFrom(CodedInputStream input)
            {
                throw new NotSupportedException("未识别的效果参数不能合并。");
            }
        }
    }
}