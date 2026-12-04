using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>执行库内置效果。只遍历初始化时登记到本系统的效果队列。</summary>
    [DisableAutoCreation]
    [UpdateInGroup(typeof(BuffEffectDispatchSystemGroup), OrderFirst = true)]
    public partial struct BuffBuiltinEffectSystem : ISystem
    {
        private int _dispatcherId;
        private EntityQuery _catalog;

        /// <summary>
        ///     登记模组 ID 0、本地编号 1 到 100 的内置效果。
        /// </summary>
        /// <param name="state">系统状态。</param>
        public void OnCreate(ref SystemState state)
        {
            _dispatcherId = BuffEffectDispatchRoutes.Register(
                state.World,
                LibraryBuff.AuthorId,
                1,
                LibraryBuff.ReservedLocalIdCount);
            _catalog = state.GetEntityQuery(ComponentType.ReadOnly<BuffCatalogReference>());
        }

        /// <summary>
        ///     按本系统队列中的入队顺序执行内置效果。
        /// </summary>
        /// <param name="state">系统状态。</param>
        public void OnUpdate(ref SystemState state)
        {
            if (!BuffEffectDispatchRoutes.TryGetIndices(
                    state.World,
                    _dispatcherId,
                    out var indices)
                || indices.Length == 0)
                return;

            var loopStart = SpellDebug.Clock();
            var entityManager = state.EntityManager;
            if (_catalog.CalculateEntityCount() != 1)
            {
                SpellDebug.Accumulate(ref SpellDebug.DispatchLoop, loopStart);
                return;
            }

            var singleton = _catalog.GetSingletonEntity();
            if (!entityManager.HasComponent<BuffRuntimeEffects>(singleton))
            {
                SpellDebug.Accumulate(ref SpellDebug.DispatchLoop, loopStart);
                return;
            }

            var items = entityManager.GetComponentData<BuffRuntimeEffects>(singleton).Items;
            var effects = entityManager.GetBuffer<BuffEffectRequest>(singleton);
            for (var index = 0; index < indices.Length; index++)
            {
                var effectIndex = indices[index];
                var request = effects[effectIndex];
                if (request.Handled != 0) continue;

                var bindingIndex = request.BindingIndex;
                if (items == null || (uint)bindingIndex >= (uint)items.Length) continue;

                var effect = BuffEffectBase.Create(request.EffectId);
                if (effect == null) continue;

                SpellDebug.Accumulate(ref SpellDebug.DispatchLoop, loopStart);
                effect.Execute(new BuffEffectContext(entityManager, request), items[bindingIndex]);
                loopStart = SpellDebug.Clock();
                effects.ElementAt(effectIndex).Handled = 1;
            }

            SpellDebug.Accumulate(ref SpellDebug.DispatchLoop, loopStart);
        }
    }
}