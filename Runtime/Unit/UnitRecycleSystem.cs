using Unity.Collections;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     收回已经声明阵亡的单位上、由技能运行时管理的内容。
    ///     不销毁实体，单位资源由外部卸载。
    ///     同一拍的归属登记和施法标记只扫一遍全场，运行时组件按固定集合批量卸下。
    /// </summary>
    [DisableAutoCreation]
    public partial struct UnitRecycleSystem : ISystem
    {
        /// <summary>
        ///     取走全部阵亡请求。先解除它挂到其他单位上的修改器和施法标记，再卸下自己的运行时组件。
        /// </summary>
        /// <param name="state">系统状态。</param>
        public void OnUpdate(ref SystemState state)
        {
            var entityManager = state.EntityManager;
            using var query =
                entityManager.CreateEntityQuery(ComponentType.ReadOnly<UnitLifecycleSingleton>());
            if (query.CalculateEntityCount() != 1) return;

            var singleton = query.GetSingletonEntity();
            var pending = entityManager.GetBuffer<PendingUnitDeath>(singleton);
            using var requested = new NativeHashSet<ulong>(pending.Length, Allocator.Temp);
            using var deaths = new NativeList<ulong>(pending.Length, Allocator.Temp);
            for (var index = 0; index < pending.Length; index++)
            {
                var stableId = pending[index].StableId;
                if (stableId == 0 || !requested.Add(stableId)) continue;

                deaths.Add(stableId);
            }

            pending.Clear();
            if (deaths.Length == 0) return;

            using var entities = new NativeList<Entity>(deaths.Length, Allocator.Temp);
            using var recycledIds = new NativeList<ulong>(deaths.Length, Allocator.Temp);
            using var deadIds = new NativeHashSet<ulong>(deaths.Length, Allocator.Temp);
            using var marks = new NativeHashSet<long>(4, Allocator.Temp);
            for (var index = 0; index < deaths.Length; index++)
            {
                var stableId = deaths[index];
                if (!BuffEffectSystems.TryFindStableId(entityManager, stableId, out var entity)) continue;

                entities.Add(entity);
                recycledIds.Add(stableId);
                deadIds.Add(stableId);
                CollectCastMarks(entityManager, entity, marks);
                ReleaseOwnedModifiers(entityManager, entity);
            }

            if (entities.Length == 0) return;

            if (!marks.IsEmpty || !deadIds.IsEmpty)
            {
                using var liveQuery =
                    entityManager.CreateEntityQuery(ComponentType.ReadOnly<SpellStableId>());
                using var candidates = liveQuery.ToEntityArray(Allocator.Temp);
                if (!marks.IsEmpty) ReleaseCastMarks(entityManager, candidates, marks);
                if (!deadIds.IsEmpty) ScrubOwnedTargets(entityManager, candidates, deadIds);
            }

            for (var index = 0; index < recycledIds.Length; index++)
                SpellSpaceAccess.Forget(entityManager, recycledIds[index]);

            SpellUnitComponents.Remove(entityManager, entities.AsArray());
            for (var index = 0; index < recycledIds.Length; index++)
                SpellStableIdIndex.Forget(entityManager, recycledIds[index]);
        }

        private static void CollectCastMarks(EntityManager entityManager, Entity entity, NativeHashSet<long> marks)
        {
            if (!entityManager.HasBuffer<SpellInstanceElement>(entity)) return;

            var instances = entityManager.GetBuffer<SpellInstanceElement>(entity);
            for (var index = 0; index < instances.Length; index++)
            {
                var mark = instances[index].CastMark;
                if (mark <= 0) continue;

                marks.Add(mark);
            }
        }

        /// <summary>按这个单位登记过的修改器归属，从目标身上摘掉对应 Buff 的贡献。</summary>
        private static void ReleaseOwnedModifiers(EntityManager entityManager, Entity entity)
        {
            if (!entityManager.HasBuffer<BuffOwnedAttributeTarget>(entity)) return;

            var owned = entityManager.GetBuffer<BuffOwnedAttributeTarget>(entity);
            using var records =
                new NativeList<BuffOwnedAttributeTarget>(owned.Length, Allocator.Temp);
            for (var index = 0; index < owned.Length; index++) records.Add(owned[index]);

            for (var index = 0; index < records.Length; index++)
            {
                var record = records[index];
                if (record.InstanceId <= 0
                    || record.TargetStableId == 0
                    || !BuffEffectSystems.TryFindStableId(
                        entityManager,
                        record.TargetStableId,
                        out var target))
                    continue;

                AttributeAccess.TryRemoveModifiersByBuff(entityManager, target, record.InstanceId);
            }
        }

        /// <summary>清掉所有单位上属于这些施法标记的 Tag。标记集合已经去重，全场只走一遍。</summary>
        private static void ReleaseCastMarks(
            EntityManager entityManager,
            NativeArray<Entity> candidates,
            NativeHashSet<long> marks)
        {
            for (var entityIndex = 0; entityIndex < candidates.Length; entityIndex++)
            {
                var candidate = candidates[entityIndex];
                if (!entityManager.HasBuffer<GameplayTagContribution>(candidate)) continue;

                var tags = entityManager.GetBuffer<GameplayTagContribution>(candidate);
                for (var index = tags.Length - 1; index >= 0; index--)
                {
                    var contribution = tags[index];
                    if (contribution.SourceKind != GameplayTagSourceKind.SpellCast
                        || !marks.Contains(contribution.SourceId))
                        continue;

                    tags.RemoveAt(index);
                }
            }
        }

        /// <summary>其他单位对这批稳定 ID 的修改器归属已经没有目标，从登记里去掉。全场只走一遍。</summary>
        private static void ScrubOwnedTargets(
            EntityManager entityManager,
            NativeArray<Entity> candidates,
            NativeHashSet<ulong> deadIds)
        {
            for (var entityIndex = 0; entityIndex < candidates.Length; entityIndex++)
            {
                var candidate = candidates[entityIndex];
                if (!entityManager.HasBuffer<BuffOwnedAttributeTarget>(candidate)) continue;

                var owned = entityManager.GetBuffer<BuffOwnedAttributeTarget>(candidate);
                for (var index = owned.Length - 1; index >= 0; index--)
                    if (deadIds.Contains(owned[index].TargetStableId))
                        owned.RemoveAtSwapBack(index);
            }
        }
    }
}
