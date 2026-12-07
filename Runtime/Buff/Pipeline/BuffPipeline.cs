using System;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     在调用方提供的 World 中装配并手动推进 Buff 流水线。
    /// </summary>
    /// <remarks>
    ///     一个 World 只能创建一个实例。释放时销毁它创建的系统，不销毁 World。
    ///     生命周期系统只使用可复用的原生容器，不在热路径分配托管对象。
    ///     项目自定义效果由主线程分发器处理，不进入 Burst。
    /// </remarks>
    public sealed class BuffPipeline : IDisposable
    {
        private readonly SystemHandle _builtinEffectSystem;
        private readonly SystemHandle _cleanupSystem;
        private readonly SystemHandle _clearSystem;
        private readonly BuffClockSystemGroup _clockGroup;
        private readonly BuffEffectDispatchSystemGroup _dispatchGroup;
        private readonly BuffEventConsumerSystemGroup _eventGroup;
        private readonly SystemHandle _lifecycleSystem;
        private readonly BuffPipelineSystemGroup _pipelineGroup;
        private readonly SystemHandle _indexSync;
        private readonly SystemHandle _unhandledEffectSystem;
        private readonly World _world;
        private bool _disposed;

        private BuffPipeline(World world)
        {
            _world = world;
            world.GetOrCreateSystem<SpellStableIdIndexSystem>();
            _pipelineGroup = world.GetOrCreateSystemManaged<BuffPipelineSystemGroup>();
            _clockGroup = world.GetOrCreateSystemManaged<BuffClockSystemGroup>();
            _dispatchGroup = world.GetOrCreateSystemManaged<BuffEffectDispatchSystemGroup>();
            _eventGroup = world.GetOrCreateSystemManaged<BuffEventConsumerSystemGroup>();
            _indexSync = world.GetOrCreateSystem<SpellStableIdIndexSyncSystem>();
            _eventGroup.AddSystemToUpdateList(_indexSync);
            _eventGroup.SortSystems();
            _lifecycleSystem = world.GetOrCreateSystem<BuffLifecycleSystem>();
            _builtinEffectSystem = world.GetOrCreateSystem<BuffBuiltinEffectSystem>();
            _unhandledEffectSystem = world.GetOrCreateSystem<BuffUnhandledEffectSystem>();
            _cleanupSystem = world.GetOrCreateSystem<BuffCleanupSystem>();
            _clearSystem = world.GetOrCreateSystem<BuffClearSystem>();

            _dispatchGroup.AddSystemToUpdateList(_builtinEffectSystem);
            _dispatchGroup.AddSystemToUpdateList(_unhandledEffectSystem);
            _dispatchGroup.SortSystems();

            _pipelineGroup.AddSystemToUpdateList(_clockGroup);
            _pipelineGroup.AddSystemToUpdateList(_lifecycleSystem);
            _pipelineGroup.AddSystemToUpdateList(_dispatchGroup);
            _pipelineGroup.AddSystemToUpdateList(_cleanupSystem);
            _pipelineGroup.AddSystemToUpdateList(_eventGroup);
            _pipelineGroup.AddSystemToUpdateList(_clearSystem);
            _pipelineGroup.SortSystems();
        }

        /// <summary>
        ///     销毁本门面创建的 Buff 系统。重复调用不会产生效果。
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;

            _disposed = true;
            BuffEffectDispatchRoutes.DisposeWorld(_world);
            if (!_world.IsCreated) return;

            if (_indexSync != SystemHandle.Null) _world.DestroySystem(_indexSync);

            _world.DestroySystemManaged(_pipelineGroup);
            _world.DestroySystemManaged(_clockGroup);
            _world.DestroySystemManaged(_eventGroup);
            _world.DestroySystemManaged(_dispatchGroup);
            _world.DestroySystem(_clearSystem);
            _world.DestroySystem(_cleanupSystem);
            _world.DestroySystem(_unhandledEffectSystem);
            _world.DestroySystem(_builtinEffectSystem);
            _world.DestroySystem(_lifecycleSystem);
            BuffEffectDispatchRoutes.DisposeWorld(_world);
        }

        /// <summary>
        ///     在指定 World 中创建并装配唯一的 Buff 流水线。
        /// </summary>
        /// <param name="world">承载 Buff 实体和系统的有效 World。</param>
        /// <returns>由上层手动推进的 Buff 流水线。</returns>
        /// <exception cref="ArgumentNullException">World 为 null。</exception>
        /// <exception cref="ArgumentException">World 已被销毁。</exception>
        /// <exception cref="InvalidOperationException">指定 World 已存在 Buff 流水线系统。</exception>
        public static BuffPipeline Create(World world)
        {
            if (world == null) throw new ArgumentNullException(nameof(world));

            if (!world.IsCreated) throw new ArgumentException("World 已被销毁。", nameof(world));

            if (HasPipelineSystems(world)) throw new InvalidOperationException("指定 World 已存在 Buff 流水线系统。");

            return new BuffPipeline(world);
        }

        /// <summary>
        ///     执行一次完整 Buff 批次。logicTick 只用于标记新实例，不自动减少剩余步数。
        ///     需要把销毁插到属性结算之后时，改用 <see cref="BeginUpdate" /> 和 <see cref="CompleteAfterAttributes" />。
        /// </summary>
        /// <param name="logicTick">当前逻辑 tick，必须大于等于 0。</param>
        /// <exception cref="ObjectDisposedException">流水线或其 World 已被释放。</exception>
        /// <exception cref="ArgumentOutOfRangeException">逻辑 tick 小于 0。</exception>
        /// <exception cref="InvalidOperationException">流水线重入，或 World 没有 Buff 目录。</exception>
        public void UpdateOnce(int logicTick)
        {
            BeginUpdate(logicTick);
            CompleteAfterAttributes();
        }

        /// <summary>
        ///     开始一次 Buff 批次。先移出上一拍留在列表里的实例行，再跑时钟组，然后处理创建、事件和步进。
        ///     销毁、清理和清空留到属性结算之后。
        /// </summary>
        /// <param name="logicTick">当前逻辑 tick，必须大于等于 0。</param>
        /// <exception cref="ObjectDisposedException">流水线或其 World 已被释放。</exception>
        /// <exception cref="ArgumentOutOfRangeException">逻辑 tick 小于 0。</exception>
        /// <exception cref="InvalidOperationException">流水线重入，或 World 没有 Buff 目录。</exception>
        public void BeginUpdate(int logicTick)
        {
            if (_disposed || !_world.IsCreated) throw new ObjectDisposedException(nameof(BuffPipeline));

            if (logicTick < 0) throw new ArgumentOutOfRangeException(nameof(logicTick), "逻辑 tick 不能小于 0。");

            var entityManager = _world.EntityManager;
            var singleton = GetSingleton(entityManager);
            BuffCleanupSystem.ReleaseRows(entityManager, singleton);
            var state = entityManager.GetComponentData<BuffSimulationState>(singleton);
            if (state.Running != 0) throw new InvalidOperationException("Buff 流水线不能重入。");

            state.Running = 1;
            state.LogicTick = logicTick;
            state.EffectSequence = 0;
            entityManager.SetComponentData(singleton, state);
            try
            {
                _clockGroup.SortSystems();
                _clockGroup.Update();
                Run<BuffLifecycleSystem>(_lifecycleSystem);
            }
            catch
            {
                ClearRunning(entityManager, singleton);
                throw;
            }
        }

        /// <summary>
        ///     属性结算完成后，处理销毁、最后一轮事件，再清理墓碑并清空本 tick 缓冲。
        /// </summary>
        /// <exception cref="ObjectDisposedException">流水线或其 World 已被释放。</exception>
        /// <exception cref="InvalidOperationException">尚未调用 <see cref="BeginUpdate" />。</exception>
        public void CompleteAfterAttributes()
        {
            if (_disposed || !_world.IsCreated) throw new ObjectDisposedException(nameof(BuffPipeline));

            var entityManager = _world.EntityManager;
            var singleton = Entity.Null;
            try
            {
                singleton = GetSingleton(entityManager);
                var state = entityManager.GetComponentData<BuffSimulationState>(singleton);
                if (state.Running == 0) throw new InvalidOperationException("Buff 前半段尚未开始。");

                RunComplete(_lifecycleSystem);
                Run<BuffCleanupSystem>(_cleanupSystem);
                _eventGroup.Update();
                Run<BuffClearSystem>(_clearSystem);
            }
            finally
            {
                ClearRunning(entityManager, singleton);
            }
        }

        private static Entity GetSingleton(EntityManager entityManager)
        {
            using var query =
                entityManager.CreateEntityQuery(ComponentType.ReadOnly<BuffSimulationState>());
            if (query.CalculateEntityCount() != 1) throw new InvalidOperationException("当前 World 没有 Buff 目录。");

            return query.GetSingletonEntity();
        }

        private static void ClearRunning(EntityManager entityManager, Entity singleton)
        {
            if (!entityManager.Exists(singleton)) return;

            var completed = entityManager.GetComponentData<BuffSimulationState>(singleton);
            completed.Running = 0;
            entityManager.SetComponentData(singleton, completed);
        }

        private void Run<T>(SystemHandle handle)
            where T : unmanaged, ISystem
        {
            ref var system = ref _world.Unmanaged.GetUnsafeSystemRef<T>(handle);
            ref var state = ref _world.Unmanaged.ResolveSystemStateRef(handle);
            system.OnUpdate(ref state);
        }

        private void RunComplete(SystemHandle handle)
        {
            ref var system =
                ref _world.Unmanaged.GetUnsafeSystemRef<BuffLifecycleSystem>(handle);
            ref var state = ref _world.Unmanaged.ResolveSystemStateRef(handle);
            system.OnCompleteAfterAttributes(ref state);
        }

        private static bool HasPipelineSystems(World world)
        {
            return world.GetExistingSystemManaged<BuffPipelineSystemGroup>() != null
                   || world.GetExistingSystemManaged<BuffClockSystemGroup>() != null
                   || world.GetExistingSystemManaged<BuffEffectDispatchSystemGroup>() != null
                   || world.GetExistingSystemManaged<BuffEventConsumerSystemGroup>() != null
                   || world.GetExistingSystem<BuffLifecycleSystem>() != default
                   || world.GetExistingSystem<BuffBuiltinEffectSystem>() != default
                   || world.GetExistingSystem<BuffUnhandledEffectSystem>() != default
                   || world.GetExistingSystem<BuffCleanupSystem>() != default
                   || world.GetExistingSystem<BuffClearSystem>() != default;
        }
    }
}