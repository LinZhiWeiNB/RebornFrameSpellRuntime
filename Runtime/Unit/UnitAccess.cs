using System;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>单位进出模拟的单例。阵亡请求挂在这里，直到回收系统取走。</summary>
    internal struct UnitLifecycleSingleton : IComponentData
    {
    }

    /// <summary>一次尚未回收的阵亡。只记录稳定 ID，不记录死因。</summary>
    internal struct PendingUnitDeath : IBufferElementData
    {
        /// <summary>阵亡单位的稳定 ID。</summary>
        public ulong StableId;
    }

    /// <summary>
    ///     指定单位阵亡。运行时不判断死因，也不卸载单位资源。
    /// </summary>
    public static class UnitAccess
    {
        /// <summary>
        ///     在 World 中创建阵亡请求的单例。
        /// </summary>
        /// <param name="entityManager">目标 World 的实体管理器。</param>
        /// <returns>承载阵亡请求的实体。</returns>
        /// <exception cref="InvalidOperationException">World 中已经存在单位生命周期单例。</exception>
        internal static Entity CreateSingleton(EntityManager entityManager)
        {
            using var query =
                entityManager.CreateEntityQuery(ComponentType.ReadOnly<UnitLifecycleSingleton>());
            if (!query.IsEmptyIgnoreFilter) throw new InvalidOperationException("当前 World 已经存在单位生命周期。");

            var entity = entityManager.CreateEntity();
            entityManager.AddComponent<UnitLifecycleSingleton>(entity);
            entityManager.AddBuffer<PendingUnitDeath>(entity);
            return entity;
        }

        /// <summary>
        ///     指定一个单位阵亡。不立即改动单位。
        ///     判断窗口里的调用会在同一次 Tick 随后的回收中执行；回收开始之后的调用留到下一次 Tick。
        ///     重复指定同一次尚未回收的阵亡仍然成功。
        /// </summary>
        /// <param name="entityManager">单位所在 World 的实体管理器。</param>
        /// <param name="stableId">单位稳定 ID。</param>
        /// <returns>单位当前在模拟中，或已经排进尚未执行的回收时为 true。</returns>
        public static bool TryDeclareDead(EntityManager entityManager, ulong stableId)
        {
            if (stableId == 0 || !TryGetSingleton(entityManager, out var singleton)) return false;

            if (!BuffEffectSystems.TryFindStableId(entityManager, stableId, out _)) return false;

            var pending = entityManager.GetBuffer<PendingUnitDeath>(singleton);
            for (var index = 0; index < pending.Length; index++)
                if (pending[index].StableId == stableId)
                    return true;

            pending.Add(new PendingUnitDeath { StableId = stableId });
            return true;
        }

        private static bool TryGetSingleton(EntityManager entityManager, out Entity entity)
        {
            using var query =
                entityManager.CreateEntityQuery(ComponentType.ReadOnly<UnitLifecycleSingleton>());
            if (query.CalculateEntityCount() != 1)
            {
                entity = Entity.Null;
                return false;
            }

            entity = query.GetSingletonEntity();
            return true;
        }
    }
}
