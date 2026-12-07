using Unity.Collections;
using Unity.Entities;

namespace RebornFrame.Spell
{
    public partial struct BuffLifecycleSystem
    {
        /// <summary>把等待中的事件封存到本批，并按主体、事件、请求号排序。</summary>
        private void DrainEvents(EntityManager entityManager, Entity singleton)
        {
            var pendingValues = entityManager.GetBuffer<PendingBuffEventValue>(singleton);
            var activeValues = entityManager.GetBuffer<BuffEventValue>(singleton);
            var baseOffset = activeValues.Length;
            for (var index = 0; index < pendingValues.Length; index++)
                activeValues.Add(new BuffEventValue { Value = pendingValues[index].Value });

            pendingValues.Clear();

            var pending = entityManager.GetBuffer<PendingBuffEventRequest>(singleton);
            _events.Clear();
            for (var index = 0; index < pending.Length; index++)
            {
                var request = pending[index].Value;
                request.ValueOffset += baseOffset;
                _events.Add(request);
            }

            pending.Clear();
            _events.Sort();
        }

        /// <summary>执行本轮封存的事件。内置效果当场跑，自定义效果交给当前入队缓冲。</summary>
        private void ProcessEvents(
            EntityManager entityManager,
            Entity singleton,
            BlobAssetReference<BuffCatalogBlob> catalog)
        {
            var values = entityManager.GetBuffer<BuffEventValue>(singleton);
            BuffEventAccess.DeferCustom = true;
            try
            {
                for (var index = 0; index < _events.Length; index++)
                    BuffEventAccess.Dispatch(entityManager, _events[index], values);

                var count = BuffEventAccess.CustomCount;
                for (var index = 0; index < count; index++)
                {
                    BuffEventAccess.CustomAt(index, out var start, out var effectCount, out var queue);
                    QueueEffects(entityManager, singleton, catalog, start, effectCount, queue);
                }
            }
            finally
            {
                BuffEventAccess.ClearCustom();
                BuffEventAccess.DeferCustom = false;
            }
        }
    }
}
