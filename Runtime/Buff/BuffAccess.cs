using System;
using Google.Protobuf;
using Unity.Collections;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     初始化 Buff 单位，并在两次批次之间提交请求。
    /// </summary>
    public static class BuffAccess
    {
        /// <summary>
        ///     在 World 中创建冻结 Buff 目录，并挂上流水线使用的请求缓冲。
        /// </summary>
        /// <param name="entityManager">目标 World 的实体管理器。</param>
        /// <param name="catalog">冻结 Buff 目录。</param>
        /// <param name="effects">与目录效果数组顺序一致的已解析实例。</param>
        /// <param name="conditions">施加条件和信号条件编译好的公式。</param>
        /// <returns>承载目录和请求的实体。</returns>
        /// <exception cref="ArgumentException">目录尚未创建。</exception>
        /// <exception cref="InvalidOperationException">World 中已经存在 Buff 目录。</exception>
        public static Entity CreateCatalogSingleton(
            EntityManager entityManager,
            BlobAssetReference<BuffCatalogBlob> catalog,
            IMessage[] effects,
            FormulaProgram[] conditions)
        {
            if (!catalog.IsCreated) throw new ArgumentException("Buff 目录尚未创建。", nameof(catalog));

            using var query =
                entityManager.CreateEntityQuery(ComponentType.ReadOnly<BuffCatalogReference>());
            if (!query.IsEmptyIgnoreFilter) throw new InvalidOperationException("当前 World 已经存在 Buff 目录。");

            var entity = entityManager.CreateEntity();
            entityManager.AddComponentData(entity, new BuffCatalogReference { Value = catalog });
            entityManager.AddComponentData(entity, new BuffConditionPrograms
            {
                Items = conditions ?? Array.Empty<FormulaProgram>()
            });
            var messages = effects ?? Array.Empty<IMessage>();
            entityManager.AddComponentData(entity, new BuffRuntimeEffects
            {
                Items = messages,
                ResultKinds = FormulaResults.Build(entityManager, messages)
            });
            entityManager.AddComponentData(entity, new BuffSimulationState());
            entityManager.AddBuffer<PendingBuffCreateRequest>(entity);
            entityManager.AddBuffer<BuffCreateRequest>(entity);
            entityManager.AddBuffer<PendingBuffDestroyRequest>(entity);
            entityManager.AddBuffer<BuffDestroyRequest>(entity);
            entityManager.AddBuffer<PendingBuffIterateRequest>(entity);
            entityManager.AddBuffer<BuffIterateRequest>(entity);
            entityManager.AddBuffer<PendingBuffSignalRequest>(entity);
            entityManager.AddBuffer<BuffSignalRequest>(entity);
            entityManager.AddBuffer<PendingBuffSignalByte>(entity);
            entityManager.AddBuffer<BuffSignalByte>(entity);
            entityManager.AddBuffer<BuffEffectRequest>(entity);
            entityManager.AddBuffer<BuffTombstone>(entity);
            entityManager.AddBuffer<BuffResolvedEvent>(entity);
            entityManager.AddBuffer<PendingBuffStackRequest>(entity);
            entityManager.AddBuffer<PendingBuffRefreshRequest>(entity);
            entityManager.AddBuffer<BuffSummonRequest>(entity);
            return entity;
        }

        /// <summary>
        ///     开始一个阶段的 Buff 命令批次。这一阶段里的创建、销毁、步进、信号、改层、刷新和召唤共用缓冲和序号。
        /// </summary>
        /// <param name="entityManager">目录所在 World。</param>
        public static void BeginCommandBatch(EntityManager entityManager)
        {
            BuffCommandBatch.Begin(entityManager);
        }

        /// <summary>
        ///     结束 Buff 命令批次，并把请求序号写回一次。
        /// </summary>
        /// <param name="entityManager">目录所在 World。</param>
        public static void EndCommandBatch(EntityManager entityManager)
        {
            BuffCommandBatch.End(entityManager);
        }

        /// <summary>
        ///     给单位挂上稳定 ID 和 Buff 流水线需要的缓冲。
        /// </summary>
        /// <param name="entityManager">单位所在 World 的实体管理器。</param>
        /// <param name="entity">单位实体。</param>
        /// <param name="stableId">非零且当前战斗内唯一的稳定 ID。</param>
        /// <exception cref="ArgumentException">实体不存在或稳定 ID 无效、重复。</exception>
        /// <exception cref="InvalidOperationException">单位已经初始化 Buff。</exception>
        public static void InitializeUnit(EntityManager entityManager, Entity entity, ulong stableId)
        {
            if (!entityManager.Exists(entity)) throw new ArgumentException("单位实体不存在。", nameof(entity));

            if (stableId == 0) throw new ArgumentException("稳定 ID 不能为 0。", nameof(stableId));

            if (entityManager.HasComponent<SpellStableId>(entity)) throw new InvalidOperationException("单位已经初始化 Buff。");

            if (SpellStableIdIndex.Contains(entityManager, stableId))
                throw new ArgumentException($"稳定 ID {stableId} 已经存在。", nameof(stableId));

            entityManager.AddComponentData(entity, new SpellStableId { Value = stableId });
            entityManager.AddBuffer<BuffInstanceElement>(entity);
            entityManager.AddBuffer<BuffLayerStateElement>(entity);
            entityManager.AddBuffer<BuffTriggerStateElement>(entity);
            entityManager.AddBuffer<GameplayTagContribution>(entity);
            entityManager.AddBuffer<BuffOwnedAttributeTarget>(entity);
            entityManager.AddBuffer<BuffResolvedEvent>(entity);
            SpellStableIdIndex.Remember(entityManager, stableId, entity);
        }

        /// <summary>
        ///     给单位增加一条固有 Tag。固有 Tag 不随 Buff 实例移除。
        /// </summary>
        /// <param name="entityManager">单位所在 World 的实体管理器。</param>
        /// <param name="entity">已经初始化 Buff 的单位。</param>
        /// <param name="tag">要授予的 Tag。</param>
        /// <returns>单位有效且 Tag 有效时为 true。</returns>
        public static bool TryAddIntrinsicTag(EntityManager entityManager, Entity entity, TagId tag)
        {
            if (!entityManager.HasBuffer<GameplayTagContribution>(entity) || tag == LibraryTags.None) return false;

            var tags =
                entityManager.GetBuffer<GameplayTagContribution>(entity);
            for (var index = 0; index < tags.Length; index++)
            {
                var contribution = tags[index];
                if (contribution.SourceKind == GameplayTagSourceKind.Intrinsic
                    && contribution.Tag == tag)
                    return true;
            }

            tags.Add(new GameplayTagContribution
            {
                Tag = tag,
                SourceKind = GameplayTagSourceKind.Intrinsic,
                SourceId = 0
            });
            SpellDebug.Report(new SpellDebugNotice
            {
                Step = SpellDebugStep.TagAdded,
                TargetId = entityManager.HasComponent<SpellStableId>(entity)
                    ? entityManager.GetComponentData<SpellStableId>(entity).Value
                    : 0,
                TagId = tag.Value,
                Reason = (byte)GameplayTagSourceKind.Intrinsic
            });
            return true;
        }

        /// <summary>
        ///     给单位挂上一条属于某次施法的 Tag。施法结束时随这次识别码一起移除。
        /// </summary>
        /// <param name="entityManager">单位所在 World 的实体管理器。</param>
        /// <param name="entity">已经初始化 Buff 的单位。</param>
        /// <param name="tag">要授予的 Tag。</param>
        /// <param name="castMark">这次施法的识别码。</param>
        /// <returns>单位有效、Tag 有效且识别码有效时为 true。</returns>
        public static bool TryAddCastTag(EntityManager entityManager, Entity entity, TagId tag, long castMark)
        {
            if (!entityManager.HasBuffer<GameplayTagContribution>(entity)
                || tag == LibraryTags.None
                || castMark <= 0)
                return false;

            var tags = entityManager.GetBuffer<GameplayTagContribution>(entity);
            for (var index = 0; index < tags.Length; index++)
            {
                var contribution = tags[index];
                if (contribution.SourceKind == GameplayTagSourceKind.SpellCast
                    && contribution.SourceId == castMark
                    && contribution.Tag == tag)
                    return true;
            }

            tags.Add(new GameplayTagContribution
            {
                Tag = tag,
                SourceKind = GameplayTagSourceKind.SpellCast,
                SourceId = castMark
            });
            SpellDebug.Report(new SpellDebugNotice
            {
                Step = SpellDebugStep.TagAdded,
                TargetId = entityManager.HasComponent<SpellStableId>(entity)
                    ? entityManager.GetComponentData<SpellStableId>(entity).Value
                    : 0,
                TagId = tag.Value,
                CastMark = castMark,
                Reason = (byte)GameplayTagSourceKind.SpellCast
            });
            return true;
        }

        /// <summary>
        ///     提交创建 Buff 的请求。请求进入 Pending，由下一次尚未执行的创建收集处理。
        /// </summary>
        /// <param name="entityManager">目标 World 的实体管理器。</param>
        /// <param name="buffId">Buff 定义。</param>
        /// <param name="targetStableId">目标稳定 ID。</param>
        /// <param name="sourceStableId">来源稳定 ID。</param>
        /// <returns>请求成功入队时为 true。</returns>
        public static bool TryCreate(
            EntityManager entityManager,
            BuffId buffId,
            ulong targetStableId,
            ulong sourceStableId)
        {
            if (buffId.Value == 0 || targetStableId == 0
                || !TryPrepareCommand(entityManager, out var requestId, out var singleton))
                return false;

            var writeStart = SpellDebug.Clock();
            if (BuffCommandBatch.IsActive(entityManager))
            {
                BuffCommandBatch.AppendCreate(
                    entityManager, requestId, buffId, targetStableId, sourceStableId);
                SpellDebug.Accumulate(ref SpellDebug.BuffCommandWrite, writeStart);
                return true;
            }

            entityManager.GetBuffer<PendingBuffCreateRequest>(singleton).Add(new PendingBuffCreateRequest
            {
                Value = new BuffCreateRequest
                {
                    RequestId = requestId,
                    BuffId = buffId,
                    TargetStableId = targetStableId,
                    SourceStableId = sourceStableId
                }
            });
            SpellDebug.Accumulate(ref SpellDebug.BuffCommandWrite, writeStart);
            return true;
        }

        /// <summary>
        ///     提交按实例 ID 销毁 Buff 的请求。请求进入 Pending，由下一次尚未执行的销毁收集处理。
        /// </summary>
        /// <param name="entityManager">目标 World 的实体管理器。</param>
        /// <param name="instanceId">要销毁的实例。</param>
        /// <param name="reason">结束原因。</param>
        /// <returns>请求成功入队时为 true。</returns>
        public static bool TryDestroy(
            EntityManager entityManager,
            long instanceId,
            BuffRemoveReason reason)
        {
            if (instanceId <= 0
                || reason == BuffRemoveReason.None
                || !TryPrepareCommand(entityManager, out var requestId, out var singleton))
                return false;

            var writeStart = SpellDebug.Clock();
            if (BuffCommandBatch.IsActive(entityManager))
            {
                BuffCommandBatch.AppendDestroy(entityManager, requestId, instanceId, reason);
                SpellDebug.Accumulate(ref SpellDebug.BuffCommandWrite, writeStart);
                return true;
            }

            entityManager.GetBuffer<PendingBuffDestroyRequest>(singleton).Add(new PendingBuffDestroyRequest
            {
                Value = new BuffDestroyRequest
                {
                    RequestId = requestId,
                    InstanceId = instanceId,
                    Reason = reason
                }
            });
            SpellDebug.Accumulate(ref SpellDebug.BuffCommandWrite, writeStart);
            return true;
        }

        /// <summary>
        ///     提交一次时钟步进。调用方已经筛好单位。这个单位上，时长和周期各自用自己的 Tag 和匹配方式决定要不要前进。
        /// </summary>
        /// <param name="entityManager">目标 World 的实体管理器。</param>
        /// <param name="clockTag">这次走动的时钟 Tag。</param>
        /// <param name="steps">前进步数。</param>
        /// <param name="unitStableId">参加步进的单位。</param>
        /// <returns>请求成功入队时为 true。</returns>
        public static bool TryIterate(EntityManager entityManager, TagId clockTag, int steps, ulong unitStableId)
        {
            if (clockTag == LibraryTags.None
                || unitStableId == 0
                || steps < 1
                || steps > LibraryBuff.MaxStepsPerRequest
                || !TryPrepareCommand(entityManager, out var requestId, out var singleton))
                return false;

            var writeStart = SpellDebug.Clock();
            if (BuffCommandBatch.IsActive(entityManager))
            {
                BuffCommandBatch.AppendIterate(entityManager, requestId, clockTag, steps, unitStableId);
                SpellDebug.Accumulate(ref SpellDebug.BuffCommandWrite, writeStart);
                return true;
            }

            entityManager.GetBuffer<PendingBuffIterateRequest>(singleton).Add(new PendingBuffIterateRequest
            {
                Value = new BuffIterateRequest
                {
                    RequestId = requestId,
                    Kind = 1,
                    ClockTag = clockTag,
                    UnitStableId = unitStableId,
                    Steps = steps
                }
            });
            SpellDebug.Accumulate(ref SpellDebug.BuffCommandWrite, writeStart);
            return true;
        }

        /// <summary>
        ///     提交一条外部信号。载荷按调用方已经写好的字节保存，热路径不解析字段名。
        ///     请求进入 Pending，由下一次尚未执行的信号收集处理。
        /// </summary>
        /// <param name="entityManager">目标 World 的实体管理器。</param>
        /// <param name="signalId">信号标识。</param>
        /// <param name="sourceStableId">来源稳定 ID。</param>
        /// <param name="subjectStableId">主体稳定 ID。</param>
        /// <param name="payload">固定格式载荷，可以为 null。</param>
        /// <returns>请求成功入队时为 true。</returns>
        public static bool TrySignal(
            EntityManager entityManager,
            BuffSignalId signalId,
            ulong sourceStableId,
            ulong subjectStableId,
            byte[] payload)
        {
            var length = payload == null ? 0 : payload.Length;
            if (signalId.Value == 0
                || subjectStableId == 0
                || length > LibraryBuff.MaxSignalPayloadBytes
                || !TryPrepareCommand(entityManager, out var requestId, out var singleton))
                return false;

            var writeStart = SpellDebug.Clock();
            if (BuffCommandBatch.IsActive(entityManager))
            {
                BuffCommandBatch.AppendSignal(
                    entityManager,
                    requestId,
                    signalId,
                    sourceStableId,
                    subjectStableId,
                    payload,
                    length);
                SpellDebug.Accumulate(ref SpellDebug.BuffCommandWrite, writeStart);
                return true;
            }

            var bytes =
                entityManager.GetBuffer<PendingBuffSignalByte>(singleton);
            var offset = bytes.Length;
            for (var index = 0; index < length; index++)
                bytes.Add(new PendingBuffSignalByte { Value = payload[index] });

            entityManager.GetBuffer<PendingBuffSignalRequest>(singleton).Add(new PendingBuffSignalRequest
            {
                Value = new BuffSignalRequest
                {
                    RequestId = requestId,
                    SignalId = signalId,
                    SourceStableId = sourceStableId,
                    SubjectStableId = subjectStableId,
                    PayloadOffset = offset,
                    PayloadLength = length
                }
            });
            SpellDebug.Accumulate(ref SpellDebug.BuffCommandWrite, writeStart);
            return true;
        }

        /// <summary>
        ///     提交一次层数变化。分发结束后由生命周期系统改实例。
        /// </summary>
        /// <param name="entityManager">目标 World 的实体管理器。</param>
        /// <param name="subjectStableId">实例所在单位。</param>
        /// <param name="buffId">要改的定义。0 表示当前实例。</param>
        /// <param name="selfInstanceId">当前效果的实例。</param>
        /// <param name="delta">正数加层，负数减层。</param>
        /// <param name="layerSourceStableId">新层的来源。</param>
        /// <returns>请求成功入队时为 true。</returns>
        public static bool TryRequestStackChange(
            EntityManager entityManager,
            ulong subjectStableId,
            BuffId buffId,
            long selfInstanceId,
            int delta,
            ulong layerSourceStableId)
        {
            if (subjectStableId == 0
                || delta == 0
                || (buffId.Value == 0 && selfInstanceId <= 0)
                || !TryPrepareCommand(entityManager, out var requestId, out var singleton))
                return false;

            var writeStart = SpellDebug.Clock();
            if (BuffCommandBatch.IsActive(entityManager))
            {
                BuffCommandBatch.AppendStack(
                    entityManager,
                    requestId,
                    subjectStableId,
                    buffId,
                    selfInstanceId,
                    delta,
                    layerSourceStableId);
                SpellDebug.Accumulate(ref SpellDebug.BuffCommandWrite, writeStart);
                return true;
            }

            entityManager.GetBuffer<PendingBuffStackRequest>(singleton).Add(new PendingBuffStackRequest
            {
                RequestId = requestId,
                SubjectStableId = subjectStableId,
                BuffId = buffId,
                SelfInstanceId = selfInstanceId,
                Delta = delta,
                LayerSourceStableId = layerSourceStableId
            });
            SpellDebug.Accumulate(ref SpellDebug.BuffCommandWrite, writeStart);
            return true;
        }

        /// <summary>
        ///     提交一次刷新。分发结束后把剩余步数写回定义时长。
        /// </summary>
        /// <param name="entityManager">目标 World 的实体管理器。</param>
        /// <param name="subjectStableId">实例所在单位。</param>
        /// <param name="buffId">要刷新的定义。0 表示当前实例。</param>
        /// <param name="selfInstanceId">当前效果的实例。</param>
        /// <returns>请求成功入队时为 true。</returns>
        public static bool TryRequestRefresh(
            EntityManager entityManager,
            ulong subjectStableId,
            BuffId buffId,
            long selfInstanceId)
        {
            if (subjectStableId == 0
                || (buffId.Value == 0 && selfInstanceId <= 0)
                || !TryPrepareCommand(entityManager, out var requestId, out var singleton))
                return false;

            var writeStart = SpellDebug.Clock();
            if (BuffCommandBatch.IsActive(entityManager))
            {
                BuffCommandBatch.AppendRefresh(
                    entityManager, requestId, subjectStableId, buffId, selfInstanceId);
                SpellDebug.Accumulate(ref SpellDebug.BuffCommandWrite, writeStart);
                return true;
            }

            entityManager.GetBuffer<PendingBuffRefreshRequest>(singleton).Add(new PendingBuffRefreshRequest
            {
                RequestId = requestId,
                SubjectStableId = subjectStableId,
                BuffId = buffId,
                SelfInstanceId = selfInstanceId
            });
            SpellDebug.Accumulate(ref SpellDebug.BuffCommandWrite, writeStart);
            return true;
        }

        /// <summary>
        ///     提交一次召唤。请求留在目录实体上，直到本 tick 清空。
        /// </summary>
        /// <param name="entityManager">目标 World 的实体管理器。</param>
        /// <param name="unitId">单位定义。</param>
        /// <param name="ownerStableId">召唤物归属。</param>
        /// <param name="anchorStableId">位置参照。</param>
        /// <param name="count">个数，必须为正数。</param>
        /// <returns>请求成功入队时为 true。</returns>
        public static bool TrySummon(
            EntityManager entityManager,
            ulong unitId,
            ulong ownerStableId,
            ulong anchorStableId,
            int count)
        {
            if (unitId == 0
                || ownerStableId == 0
                || anchorStableId == 0
                || count < 1
                || !TryPrepareCommand(entityManager, out var requestId, out var singleton))
                return false;

            var writeStart = SpellDebug.Clock();
            if (BuffCommandBatch.IsActive(entityManager))
            {
                BuffCommandBatch.AppendSummon(
                    entityManager, requestId, unitId, ownerStableId, anchorStableId, count);
                SpellDebug.Accumulate(ref SpellDebug.BuffCommandWrite, writeStart);
                return true;
            }

            entityManager.GetBuffer<BuffSummonRequest>(singleton).Add(new BuffSummonRequest
            {
                RequestId = requestId,
                UnitId = unitId,
                OwnerStableId = ownerStableId,
                AnchorStableId = anchorStableId,
                Count = count
            });
            SpellDebug.Accumulate(ref SpellDebug.BuffCommandWrite, writeStart);
            return true;
        }

        /// <summary>
        ///     判断单位当前 Tag 贡献是否命中查询 Tag。
        /// </summary>
        /// <param name="entityManager">单位所在 World 的实体管理器。</param>
        /// <param name="entity">已经初始化 Buff 的单位。</param>
        /// <param name="query">查询 Tag。</param>
        /// <param name="catalog">用于父子匹配的 Tag 目录。</param>
        /// <returns>至少一条贡献命中时为 true。</returns>
        public static bool HasTag(
            EntityManager entityManager,
            Entity entity,
            TagId query,
            BlobAssetReference<TagCatalogBlob> catalog)
        {
            if (!entityManager.HasBuffer<GameplayTagContribution>(entity)) return false;

            var tags =
                entityManager.GetBuffer<GameplayTagContribution>(entity);
            for (var index = 0; index < tags.Length; index++)
                if (TagCatalog.Covers(catalog, tags[index].Tag, query))
                    return true;

            return false;
        }

        /// <summary>
        ///     判断单位携带的任一 Tag 是否按指定方式命中查询 Tag。
        /// </summary>
        /// <param name="entityManager">单位所在 World 的实体管理器。</param>
        /// <param name="entity">已经初始化 Buff 的单位。</param>
        /// <param name="query">查询 Tag。</param>
        /// <param name="mode">精确、向上、向下或任意。</param>
        /// <param name="catalog">用于层级匹配的 Tag 目录。</param>
        /// <returns>至少一条贡献命中时为 true。</returns>
        public static bool MatchesTag(
            EntityManager entityManager,
            Entity entity,
            TagId query,
            TagMatch mode,
            BlobAssetReference<TagCatalogBlob> catalog)
        {
            if (!TagCatalog.IsHierarchy(mode) || query == LibraryTags.None) return false;

            if (!entityManager.HasBuffer<GameplayTagContribution>(entity)) return false;

            var tags = entityManager.GetBuffer<GameplayTagContribution>(entity);
            for (var index = 0; index < tags.Length; index++)
                if (TagCatalog.Matches(catalog, tags[index].Tag, query, mode))
                    return true;

            return false;
        }

        /// <summary>
        ///     判断单位是否带着某一次施法标记挂上的、并按指定方式命中查询 Tag 的贡献。
        /// </summary>
        /// <param name="entityManager">单位所在 World 的实体管理器。</param>
        /// <param name="entity">已经初始化 Buff 的单位。</param>
        /// <param name="query">查询 Tag。</param>
        /// <param name="mode">精确、向上、向下或任意。</param>
        /// <param name="castMark">施法标记。0 不能命中。</param>
        /// <param name="catalog">用于层级匹配的 Tag 目录。</param>
        /// <returns>这一次施法的贡献命中时为 true。</returns>
        public static bool MatchesCastTag(
            EntityManager entityManager,
            Entity entity,
            TagId query,
            TagMatch mode,
            long castMark,
            BlobAssetReference<TagCatalogBlob> catalog)
        {
            if (castMark <= 0 || !TagCatalog.IsHierarchy(mode) || query == LibraryTags.None)
                return false;

            if (!entityManager.HasBuffer<GameplayTagContribution>(entity)) return false;

            var tags = entityManager.GetBuffer<GameplayTagContribution>(entity);
            for (var index = 0; index < tags.Length; index++)
            {
                var contribution = tags[index];
                if (contribution.SourceKind != GameplayTagSourceKind.SpellCast
                    || contribution.SourceId != castMark)
                    continue;

                if (TagCatalog.Matches(catalog, contribution.Tag, query, mode)) return true;
            }

            return false;
        }

        /// <summary>
        ///     读取目录的一致性哈希。
        /// </summary>
        /// <param name="entityManager">目标 World 的实体管理器。</param>
        /// <param name="schemaHash">目录哈希。</param>
        /// <returns>存在有效目录时为 true。</returns>
        public static bool TryGetSchemaHash(EntityManager entityManager, out ulong schemaHash)
        {
            if (!TryGetSingleton(entityManager, out var singleton))
            {
                schemaHash = 0;
                return false;
            }

            var catalog =
                entityManager.GetComponentData<BuffCatalogReference>(singleton).Value;
            if (!catalog.IsCreated)
            {
                schemaHash = 0;
                return false;
            }

            schemaHash = catalog.Value.SchemaHash;
            return true;
        }

        private static bool TryPrepareCommand(
            EntityManager entityManager,
            out ulong requestId,
            out Entity singleton)
        {
            if (BuffCommandBatch.IsActive(entityManager))
            {
                singleton = Entity.Null;
                requestId = BuffCommandBatch.Allocate();
                return true;
            }

            if (!TryGetSingleton(entityManager, out singleton))
            {
                requestId = 0;
                return false;
            }

            requestId = AllocateRequestId(entityManager, singleton);
            return true;
        }

        private static bool TryGetSingleton(EntityManager entityManager, out Entity entity)
        {
            var start = SpellDebug.Clock();
            using var query =
                entityManager.CreateEntityQuery(ComponentType.ReadOnly<BuffCatalogReference>());
            if (query.CalculateEntityCount() != 1)
            {
                entity = Entity.Null;
                SpellDebug.Accumulate(ref SpellDebug.BuffCommandQuery, start);
                return false;
            }

            entity = query.GetSingletonEntity();
            SpellDebug.Accumulate(ref SpellDebug.BuffCommandQuery, start);
            return true;
        }

        private static ulong AllocateRequestId(EntityManager entityManager, Entity singleton)
        {
            var start = SpellDebug.Clock();
            var state = entityManager.GetComponentData<BuffSimulationState>(singleton);
            if (state.LastRequestId == ulong.MaxValue) throw new InvalidOperationException("Buff 请求 ID 已耗尽。");

            state.LastRequestId++;
            entityManager.SetComponentData(singleton, state);
            SpellDebug.Accumulate(ref SpellDebug.BuffCommandId, start);
            return state.LastRequestId;
        }
    }
}