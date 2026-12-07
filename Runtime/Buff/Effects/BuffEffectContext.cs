using System;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     项目分发器可用的只读效果快照和受控写入入口。
    /// </summary>
    public readonly struct BuffEffectContext
    {
        private readonly EntityManager _entityManager;

        /// <summary>
        ///     创建效果上下文。
        /// </summary>
        /// <param name="entityManager">当前 World 的实体管理器。</param>
        /// <param name="request">正在处理的效果请求。</param>
        public BuffEffectContext(EntityManager entityManager, BuffEffectRequest request)
        {
            _entityManager = entityManager;
            Request = request;
        }

        /// <summary>正在处理的效果请求。</summary>
        public BuffEffectRequest Request { get; }

        /// <summary>
        ///     向效果目标提交资源当前值请求。
        /// </summary>
        /// <param name="attributeId">资源属性。</param>
        /// <param name="deltaBits">原始变化量。</param>
        /// <returns>属性请求成功入队时为 true。</returns>
        public bool TryRequestCurrentValue(AttributeId attributeId, long deltaBits)
        {
            if (!TryFindTarget(out var target)) return false;

            var writeStart = SpellDebug.Clock();
            var wrote = AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                target,
                attributeId,
                deltaBits,
                Request.SourceStableId);
            SpellDebug.CurrentValueWrite += SpellDebug.Clock() - writeStart;
            if (!wrote) return false;

            SpellDebug.Report(new SpellDebugNotice
            {
                Step = SpellDebugStep.EffectValueRequest,
                DefinitionId = Request.DefinitionId.Value,
                InstanceId = Request.InstanceId,
                OwnerId = Request.SourceStableId,
                TargetId = Request.TargetStableId,
                TagId = attributeId.Value,
                After = deltaBits
            });
            return true;
        }

        /// <summary>
        ///     用当前 Buff 实例设置目标属性的一个通道，并把目标记入实例清理名单。
        /// </summary>
        /// <param name="attributeId">目标属性。</param>
        /// <param name="channel">七个通道之一。</param>
        /// <param name="valueBits">新贡献。加值是属性原始值，百分比是 Q32.32。</param>
        /// <param name="weight">重载权重。加值和百分比忽略该参数。</param>
        /// <returns>贡献已写入时为 true。</returns>
        public bool TrySetModifier(
            AttributeId attributeId,
            AttributeModifierChannel channel,
            long valueBits,
            int weight = 0)
        {
            var lookupBefore = SpellDebug.LookupTicks();
            var start = SpellDebug.Clock();
            try
            {
            if (Request.InstanceId <= 0
                || !TryFindTarget(out var target)
                || !AttributeModifierAccess.TrySetModifier(
                    _entityManager,
                    target,
                    attributeId,
                    Request.InstanceId,
                    channel,
                    valueBits,
                    weight,
                    out var alreadyApplied))
                return false;

            if (!alreadyApplied)
                BuffEffectSystems.RememberOwnedTarget(
                    _entityManager,
                    target,
                    Request.InstanceId,
                    Request.TargetStableId);
            SpellDebug.Report(new SpellDebugNotice
            {
                Step = SpellDebugStep.EffectModifier,
                DefinitionId = Request.DefinitionId.Value,
                InstanceId = Request.InstanceId,
                OwnerId = Request.SourceStableId,
                TargetId = Request.TargetStableId,
                Reason = (byte)channel,
                After = valueBits,
                Count = weight
            });
            return true;
            }
            finally
            {
                SpellDebug.AccumulateExceptLookup(ref SpellDebug.EffectModifier, start, lookupBefore);
            }
        }

        /// <summary>
        ///     给效果目标授予一条来自当前实例的 Tag。
        /// </summary>
        /// <param name="tag">要授予的 Tag。</param>
        /// <returns>实例和目标有效时为 true。</returns>
        public bool TryGrantTag(TagId tag)
        {
            var lookupBefore = SpellDebug.LookupTicks();
            var start = SpellDebug.Clock();
            try
            {
            if (Request.InstanceId <= 0 || !TryFindTarget(out var target)) return false;

            var tags =
                _entityManager.GetBuffer<GameplayTagContribution>(target);
            tags.Add(new GameplayTagContribution
            {
                Tag = tag,
                SourceKind = GameplayTagSourceKind.Buff,
                SourceId = Request.InstanceId
            });
            SpellDebug.Report(new SpellDebugNotice
            {
                Step = SpellDebugStep.TagAdded,
                DefinitionId = Request.DefinitionId.Value,
                InstanceId = Request.InstanceId,
                OwnerId = Request.SourceStableId,
                TargetId = Request.TargetStableId,
                TagId = tag.Value,
                Reason = (byte)GameplayTagSourceKind.Buff
            });
            return true;
            }
            finally
            {
                SpellDebug.AccumulateExceptLookup(ref SpellDebug.EffectTag, start, lookupBefore);
            }
        }

        /// <summary>
        ///     移除当前实例授予的一条 Tag。
        /// </summary>
        /// <param name="tag">要移除的 Tag。</param>
        /// <returns>找到并移除时为 true。</returns>
        public bool TryRemoveGrantedTag(TagId tag)
        {
            var lookupBefore = SpellDebug.LookupTicks();
            var start = SpellDebug.Clock();
            try
            {
            if (Request.InstanceId <= 0 || !TryFindTarget(out var target)) return false;

            var tags =
                _entityManager.GetBuffer<GameplayTagContribution>(target);
            for (var index = tags.Length - 1; index >= 0; index--)
            {
                var contribution = tags[index];
                if (contribution.SourceKind == GameplayTagSourceKind.Buff
                    && contribution.SourceId == Request.InstanceId
                    && contribution.Tag == tag)
                {
                    tags.RemoveAtSwapBack(index);
                    SpellDebug.Report(new SpellDebugNotice
                    {
                        Step = SpellDebugStep.TagRemoved,
                        DefinitionId = Request.DefinitionId.Value,
                        InstanceId = Request.InstanceId,
                        OwnerId = Request.SourceStableId,
                        TargetId = Request.TargetStableId,
                        TagId = tag.Value,
                        Reason = (byte)GameplayTagSourceKind.Buff
                    });
                    return true;
                }
            }

            return false;
            }
            finally
            {
                SpellDebug.AccumulateExceptLookup(ref SpellDebug.EffectTag, start, lookupBefore);
            }
        }

        /// <summary>
        ///     把创建请求放入 Pending。创建收集已经结束，留到下一次 UpdateOnce。
        /// </summary>
        /// <param name="buffId">Buff 定义。</param>
        /// <param name="targetStableId">目标稳定 ID。</param>
        /// <param name="sourceStableId">来源稳定 ID。</param>
        /// <returns>请求成功入队时为 true。</returns>
        public bool TryEnqueueCreate(BuffId buffId, ulong targetStableId, ulong sourceStableId)
        {
            return BuffAccess.TryCreate(_entityManager, buffId, targetStableId, sourceStableId);
        }

        /// <summary>
        ///     把销毁请求放入 Pending。销毁收集尚未执行时由本 tick 处理，否则留到下一次 UpdateOnce。
        /// </summary>
        /// <param name="instanceId">实例 ID。</param>
        /// <param name="reason">结束原因。</param>
        /// <returns>请求成功入队时为 true。</returns>
        public bool TryEnqueueDestroy(long instanceId, BuffRemoveReason reason)
        {
            return BuffAccess.TryDestroy(_entityManager, instanceId, reason);
        }

        /// <summary>
        ///     读取效果目标上的属性快照。
        /// </summary>
        /// <param name="attributeId">属性标识。</param>
        /// <param name="value">读到的快照。</param>
        /// <returns>目标存在且属性可读时为 true。</returns>
        public bool TryReadAttribute(AttributeId attributeId, out AttributeSnapshot value)
        {
            if (!TryFindTarget(out var target))
            {
                value = default;
                return false;
            }

            return AttributeAccess.TryRead(_entityManager, target, attributeId, out value);
        }

        /// <summary>一次公式计算前解析好的单位和标签目录。</summary>
        internal struct FormulaUnits
        {
            public Entity Target;
            public Entity Source;
            public bool HasTarget;
            public bool HasSource;
            public BlobAssetReference<TagCatalogBlob> Tags;
            public bool HasTags;
        }

        /// <summary>
        ///     按掩码解析单位。bit 0 是目标，bit 1 是来源。需要标签时目录只取一次。
        /// </summary>
        internal void PrepareFormula(byte unitMask, bool tags, out FormulaUnits units)
        {
            units = default;
            if ((unitMask & 1) != 0)
                units.HasTarget = TryFindUnit(Request.TargetStableId, out units.Target);

            if ((unitMask & 2) != 0)
                units.HasSource = TryFindUnit(Request.SourceStableId, out units.Source);

            if (tags)
                units.HasTags = TryGetTagCatalog(out units.Tags);
        }

        internal bool TryFindUnit(ulong stableId, out Entity entity)
        {
            entity = Entity.Null;
            if (stableId == 0) return false;

            return BuffEffectSystems.TryFindStableId(_entityManager, stableId, out entity);
        }

        internal bool TryReadUnitAttribute(Entity entity, AttributeId attributeId, out AttributeSnapshot value)
        {
            return AttributeAccess.TryRead(_entityManager, entity, attributeId, out value);
        }

        /// <summary>
        ///     按布局槽位读数值。单位初始化时已经有这条缓冲。
        /// </summary>
        /// <param name="entity">已经解析的单位。</param>
        /// <param name="slot">布局下标。</param>
        /// <param name="mode">0 当前，1 基础，2 最大。</param>
        /// <returns>该槽位上的原始位。</returns>
        internal long ReadAttributeBits(Entity entity, int slot, int mode)
        {
            var value = _entityManager.GetBuffer<AttributeValueSlot>(entity, true)[slot];
            if (mode == 1) return value.BaseBits;

            if (mode == 2) return value.MaxBits;

            return value.CurrentBits;
        }

        /// <summary>
        ///     按单位自己的布局取属性槽位。这套布局第一次被读到时才建立缓存。
        /// </summary>
        /// <param name="attributeId">属性标识。</param>
        /// <param name="entity">已经解析的单位。</param>
        /// <param name="slot">布局下标。</param>
        /// <param name="kind">值类型。</param>
        /// <returns>这套布局里有这个属性时为 true。</returns>
        internal bool TryAttributeSlot(
            ulong attributeId,
            Entity entity,
            out int slot,
            out AttributeValueKind kind)
        {
            slot = -1;
            kind = default;
            if (!UnitLayoutIndex.TryGet(_entityManager, entity, out var layout))
            {
                if (!_entityManager.HasComponent<AttributeLayoutReference>(entity)) return false;

                layout = _entityManager.GetComponentData<AttributeLayoutReference>(entity).Value;
                UnitLayoutIndex.Remember(_entityManager, entity, layout);
            }

            return AttributeLayoutIndex.TryGet(layout, attributeId, out slot, out kind, out _);
        }

        internal bool UnitHasTag(Entity entity, TagId query, BlobAssetReference<TagCatalogBlob> catalog)
        {
            return BuffAccess.HasTag(_entityManager, entity, query, catalog);
        }

        internal bool UnitMatchesTag(
            Entity entity,
            TagId query,
            TagMatch mode,
            BlobAssetReference<TagCatalogBlob> catalog)
        {
            return BuffAccess.MatchesTag(_entityManager, entity, query, mode, catalog);
        }

        bool TryGetTagCatalog(out BlobAssetReference<TagCatalogBlob> catalog)
        {
            catalog = default;
            using var catalogQuery =
                _entityManager.CreateEntityQuery(ComponentType.ReadOnly<TagCatalogReference>());
            if (catalogQuery.CalculateEntityCount() != 1) return false;

            catalog = _entityManager.GetComponentData<TagCatalogReference>(catalogQuery.GetSingletonEntity()).Value;
            return catalog.IsCreated;
        }

        /// <summary>
        ///     判断效果目标当前是否带有指定 Tag，包含父级匹配。
        /// </summary>
        /// <param name="query">查询 Tag。</param>
        /// <returns>命中时为 true。</returns>
        public bool HasTag(TagId query)
        {
            if (!TryFindTarget(out var target)) return false;

            using var catalogQuery =
                _entityManager.CreateEntityQuery(ComponentType.ReadOnly<TagCatalogReference>());
            if (catalogQuery.CalculateEntityCount() != 1) return false;

            var catalog =
                _entityManager.GetComponentData<TagCatalogReference>(catalogQuery.GetSingletonEntity()).Value;
            return BuffAccess.HasTag(_entityManager, target, query, catalog);
        }

        /// <summary>
        ///     给一方施加另一条 Buff。创建留到下一次收集。
        /// </summary>
        /// <param name="buffId">要施加的 Buff。</param>
        /// <param name="targetParty">新 Buff 的目标，<see cref="BuffEffectParty" />。</param>
        /// <param name="sourceParty">新 Buff 的来源，<see cref="BuffEffectParty" />。</param>
        /// <returns>请求成功入队时为 true。</returns>
        public bool TryApplyBuff(BuffId buffId, int targetParty, int sourceParty)
        {
            return TryParty(targetParty, out var target)
                   && TryApplyBuff(buffId, target, sourceParty);
        }

        /// <summary>
        ///     给指定稳定编号施加另一条 Buff。创建留到下一次收集。
        /// </summary>
        /// <param name="buffId">要施加的 Buff。</param>
        /// <param name="target">接收者的稳定编号。</param>
        /// <param name="sourceParty">新 Buff 的来源，<see cref="BuffEffectParty" />。</param>
        /// <returns>请求成功入队时为 true。</returns>
        public bool TryApplyBuff(BuffId buffId, ulong target, int sourceParty)
        {
            if (buffId.Value == 0 || target == 0 || !TryParty(sourceParty, out var source))
                return false;

            return TryEnqueueCreate(buffId, target, source);
        }

        /// <summary>
        ///     解析单位。公式非空时用结果的原始位，空公式用当前 Buff 的目标或来源。
        /// </summary>
        /// <param name="formula">算出稳定编号的式子。目标、来源和事件字段都可以。</param>
        /// <param name="party">公式为空时使用的一方，<see cref="BuffEffectParty" />。</param>
        /// <param name="stableId">接收者的稳定编号。</param>
        /// <returns>得到非 0 编号时为 true。</returns>
        public bool TryResolveUnit(string formula, int party, out ulong stableId)
        {
            if (string.IsNullOrWhiteSpace(formula)) return TryParty(party, out stableId);

            stableId = 0;
            if (!FormulaProgram.TryEvaluate(formula, in this, out var value)) return false;

            stableId = unchecked((ulong)value.m_rawValue);
            return stableId != 0;
        }

        /// <summary>
        ///     按定义把一方身上的活实例排进销毁。结束原因是脚本。
        /// </summary>
        /// <param name="buffId">要移除的定义。</param>
        /// <param name="subjectParty">在谁身上找，<see cref="BuffEffectParty" />。</param>
        /// <param name="sourceFilter">来源过滤，<see cref="BuffSourceFilter" />。</param>
        /// <returns>成功入队的实例数。</returns>
        public int TryRemoveBuff(BuffId buffId, int subjectParty, int sourceFilter)
        {
            return TryParty(subjectParty, out var subject)
                ? TryRemoveBuff(buffId, subject, sourceFilter)
                : 0;
        }

        /// <summary>
        ///     按定义把指定单位身上的活实例排进销毁。结束原因是脚本。
        /// </summary>
        /// <param name="buffId">要移除的定义。</param>
        /// <param name="subject">单位的稳定编号。</param>
        /// <param name="sourceFilter">来源过滤，<see cref="BuffSourceFilter" />。</param>
        /// <returns>成功入队的实例数。</returns>
        public int TryRemoveBuff(BuffId buffId, ulong subject, int sourceFilter)
        {
            if (buffId.Value == 0 || subject == 0) return 0;

            if (sourceFilter != (int)BuffSourceFilter.Any
                && sourceFilter != (int)BuffSourceFilter.EffectSource
                && sourceFilter != (int)BuffSourceFilter.EffectTarget)
                return 0;

            if (!TryFindUnit(subject, out var entity)
                || !_entityManager.HasBuffer<BuffInstanceElement>(entity))
                return 0;

            var removed = 0;
            var instances = _entityManager.GetBuffer<BuffInstanceElement>(entity);
            for (var index = 0; index < instances.Length; index++)
            {
                var instance = instances[index];
                if (instance.Alive == 0 || instance.DefinitionId != buffId) continue;

                if (sourceFilter == (int)BuffSourceFilter.EffectSource
                    && instance.SourceStableId != Request.SourceStableId)
                    continue;

                if (sourceFilter == (int)BuffSourceFilter.EffectTarget
                    && instance.SourceStableId != Request.TargetStableId)
                    continue;

                if (TryEnqueueDestroy(instance.InstanceId, BuffRemoveReason.Script)) removed++;
            }

            return removed;
        }

        /// <summary>
        ///     拆掉一方身上授予了指定 Tag 的活实例。结束原因是驱散。
        /// </summary>
        /// <param name="tag">查询 Tag。授予的 Tag 等于它或是它的子孙时命中。</param>
        /// <param name="subjectParty">在谁身上找，<see cref="BuffEffectParty" />。</param>
        /// <param name="limit">最多拆几条。小于 1 时用库上限。</param>
        /// <returns>成功入队的实例数。</returns>
        public int TryDispel(TagId tag, int subjectParty, int limit)
        {
            return TryParty(subjectParty, out var subject)
                ? TryDispel(tag, subject, limit)
                : 0;
        }

        /// <summary>
        ///     拆掉指定单位身上授予了指定 Tag 的活实例。结束原因是驱散。
        /// </summary>
        /// <param name="tag">查询 Tag。授予的 Tag 等于它或是它的子孙时命中。</param>
        /// <param name="subject">单位的稳定编号。</param>
        /// <param name="limit">最多拆几条。小于 1 时用库上限。</param>
        /// <returns>成功入队的实例数。</returns>
        public int TryDispel(TagId tag, ulong subject, int limit)
        {
            if (tag == LibraryTags.None || subject == 0) return 0;

            var cap = limit < 1 ? LibraryBuff.MaxDispelCount : limit;
            if (cap > LibraryBuff.MaxDispelCount) cap = LibraryBuff.MaxDispelCount;

            if (!TryFindUnit(subject, out var entity)
                || !_entityManager.HasBuffer<BuffInstanceElement>(entity))
                return 0;

            TryGetTagCatalog(out var catalog);
            var removed = 0;
            var instances = _entityManager.GetBuffer<BuffInstanceElement>(entity);
            for (var index = 0; index < instances.Length && removed < cap; index++)
            {
                var instance = instances[index];
                if (instance.Alive == 0 || !InstanceGrants(entity, instance.InstanceId, tag, catalog)) continue;

                if (TryEnqueueDestroy(instance.InstanceId, BuffRemoveReason.Dispel)) removed++;
            }

            return removed;
        }

        /// <summary>
        ///     提交层数变化。0 层变化直接跳过。buff 为 0 时改当前实例。
        /// </summary>
        /// <param name="buffId">要改的定义。0 表示当前实例。</param>
        /// <param name="subjectParty">实例在谁身上，<see cref="BuffEffectParty" />。</param>
        /// <param name="delta">正数加层，负数减层。</param>
        /// <returns>请求成功入队时为 true。</returns>
        public bool TryChangeStacks(BuffId buffId, int subjectParty, int delta)
        {
            return TryParty(subjectParty, out var subject)
                   && TryChangeStacks(buffId, subject, delta);
        }

        /// <summary>
        ///     提交层数变化。0 层变化直接跳过。buff 为 0 时改当前实例。
        /// </summary>
        /// <param name="buffId">要改的定义。0 表示当前实例。</param>
        /// <param name="subject">单位的稳定编号。</param>
        /// <param name="delta">正数加层，负数减层。</param>
        /// <returns>请求成功入队时为 true。</returns>
        public bool TryChangeStacks(BuffId buffId, ulong subject, int delta)
        {
            if (delta == 0 || subject == 0) return false;

            return BuffAccess.TryRequestStackChange(
                _entityManager,
                subject,
                buffId,
                Request.InstanceId,
                delta,
                Request.SourceStableId);
        }

        /// <summary>
        ///     提交刷新。buff 为 0 时刷新当前实例。
        /// </summary>
        /// <param name="buffId">要刷新的定义。0 表示当前实例。</param>
        /// <param name="subjectParty">实例在谁身上，<see cref="BuffEffectParty" />。</param>
        /// <returns>请求成功入队时为 true。</returns>
        public bool TryRefreshDuration(BuffId buffId, int subjectParty)
        {
            return TryParty(subjectParty, out var subject)
                   && TryRefreshDuration(buffId, subject);
        }

        /// <summary>
        ///     提交刷新。buff 为 0 时刷新当前实例。
        /// </summary>
        /// <param name="buffId">要刷新的定义。0 表示当前实例。</param>
        /// <param name="subject">单位的稳定编号。</param>
        /// <returns>请求成功入队时为 true。</returns>
        public bool TryRefreshDuration(BuffId buffId, ulong subject)
        {
            if (subject == 0) return false;

            return BuffAccess.TryRequestRefresh(_entityManager, subject, buffId, Request.InstanceId);
        }

        /// <summary>
        ///     提交召唤请求。个数小于 1 时跳过，超过库上限时截断。
        /// </summary>
        /// <param name="unitId">单位定义。</param>
        /// <param name="ownerParty">召唤物归属，<see cref="BuffEffectParty" />。</param>
        /// <param name="anchorParty">位置参照，<see cref="BuffEffectParty" />。</param>
        /// <param name="count">个数。</param>
        /// <returns>请求成功入队时为 true。</returns>
        public bool TrySummon(ulong unitId, int ownerParty, int anchorParty, int count)
        {
            return TryParty(ownerParty, out var owner)
                   && TryParty(anchorParty, out var anchor)
                   && TrySummon(unitId, owner, anchor, count);
        }

        /// <summary>
        ///     提交召唤请求。个数小于 1 时跳过，超过库上限时截断。
        /// </summary>
        /// <param name="unitId">单位定义。</param>
        /// <param name="owner">召唤物归属的稳定编号。</param>
        /// <param name="anchor">位置参照的稳定编号。</param>
        /// <param name="count">个数。</param>
        /// <returns>请求成功入队时为 true。</returns>
        public bool TrySummon(ulong unitId, ulong owner, ulong anchor, int count)
        {
            if (unitId == 0 || owner == 0 || anchor == 0 || count < 1) return false;

            if (count > LibraryBuff.MaxSummonCount) count = LibraryBuff.MaxSummonCount;

            return BuffAccess.TrySummon(_entityManager, unitId, owner, anchor, count);
        }

        /// <summary>
        ///     让一方施放法术。指定了目标时先分配施法标记并挂上 Tag。
        /// </summary>
        /// <param name="spellId">法术定义。</param>
        /// <param name="casterParty">施法者，<see cref="BuffEffectParty" />。</param>
        /// <param name="aim">施法目标，<see cref="BuffCastAim" />。</param>
        /// <param name="tag">挂到目标上的收集 Tag。</param>
        /// <returns>施法请求成功入队时为 true。</returns>
        public bool TryCastSpell(SpellId spellId, int casterParty, int aim, TagId tag)
        {
            return TryParty(casterParty, out var caster)
                   && TryCastSpell(spellId, caster, aim, tag);
        }

        /// <summary>
        ///     让指定单位施放法术。指定了目标时先分配施法标记并挂上 Tag。
        /// </summary>
        /// <param name="spellId">法术定义。</param>
        /// <param name="caster">施法者的稳定编号。</param>
        /// <param name="aim">施法目标，<see cref="BuffCastAim" />。</param>
        /// <param name="tag">挂到目标上的收集 Tag。</param>
        /// <returns>施法请求成功入队时为 true。</returns>
        public bool TryCastSpell(SpellId spellId, ulong caster, int aim, TagId tag)
        {
            if (spellId.Value == 0 || caster == 0) return false;

            var mark = 0L;
            if (aim != (int)BuffCastAim.None)
            {
                if (tag == LibraryTags.None) return false;

                ulong target;
                if (aim == (int)BuffCastAim.Target) target = Request.TargetStableId;
                else if (aim == (int)BuffCastAim.Source) target = Request.SourceStableId;
                else return false;

                if (target == 0
                    || !SpellAccess.TryAllocateCastMark(_entityManager, out mark)
                    || !SpellAccess.TryMarkTarget(_entityManager, mark, target, tag))
                    return false;
            }

            return SpellAccess.TryBeginCast(_entityManager, spellId, caster, mark);
        }

        /// <summary>
        ///     打断一名单位当前正在施放的主动法术。
        /// </summary>
        /// <param name="ownerStableId">施法者的稳定编号。</param>
        /// <returns>至少有一条施法被排进打断时为 true。</returns>
        public bool TryInterruptCast(ulong ownerStableId)
        {
            return ownerStableId != 0 && SpellAccess.TryInterrupt(_entityManager, ownerStableId);
        }

        private bool TryParty(int party, out ulong stableId)
        {
            if (party == (int)BuffEffectParty.Source)
            {
                stableId = Request.SourceStableId;
                return stableId != 0;
            }

            if (party == (int)BuffEffectParty.Target)
            {
                stableId = Request.TargetStableId;
                return stableId != 0;
            }

            stableId = 0;
            return false;
        }

        private bool InstanceGrants(
            Entity entity,
            long instanceId,
            TagId query,
            BlobAssetReference<TagCatalogBlob> catalog)
        {
            if (!_entityManager.HasBuffer<GameplayTagContribution>(entity)) return false;

            var tags = _entityManager.GetBuffer<GameplayTagContribution>(entity);
            for (var index = 0; index < tags.Length; index++)
            {
                var contribution = tags[index];
                if (contribution.SourceKind == GameplayTagSourceKind.Buff
                    && contribution.SourceId == instanceId
                    && TagCatalog.Covers(catalog, contribution.Tag, query))
                    return true;
            }

            return false;
        }

        private bool TryFindTarget(out Entity target)
        {
            return BuffEffectSystems.TryFindStableId(_entityManager, Request.TargetStableId, out target);
        }
    }
}