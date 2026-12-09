using System;
using System.Collections.Generic;
using FixedMathSharp;
using Unity.Collections;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     一场战斗的 Spell 启动器。多次加入的目录在 <see cref="Start" /> 时合并，
    ///     相同 ID 以后加入的定义为准。
    /// </summary>
    /// <remarks>
    ///     <see cref="Start" /> 不接收 Blob。它冻结已加入的定义，创建 Tag、属性、Buff 和法术
    ///     目录单例，并装配三条流水线和阵亡判断。Blob 由本对象持有，<see cref="Dispose" /> 时释放。
    ///     World 仍由调用方持有。
    /// </remarks>
    public sealed class SpellStartup : IDisposable
    {
        private readonly List<AttributeDefinition> _attributes = new();
        private readonly List<BuffDefinitionData> _buffs = new();
        private readonly List<UnitAttributePresetEntry> _layout = new();
        private readonly List<SpellProjectileLaunch> _projectiles = new();
        private readonly List<SpellDefinitionData> _spells = new();
        private readonly List<TagDefinition> _tags = new();
        private float _projectileSeconds = 1f / 30f;
        private BlobAssetReference<AttributeCatalogBlob> _attributeCatalog;
        private BlobAssetReference<AttributeLayoutBlob> _attributeLayout;
        private AttributePipeline _attributePipeline;
        private BlobAssetReference<BuffCatalogBlob> _buffCatalog;
        private BuffPipeline _buffPipeline;
        private BlobAssetReference<SpellCatalogBlob> _spellCatalog;
        private SpellPipeline _spellPipeline;
        private UnitDeathJudgmentSystemGroup _deathJudgment;
        private SystemHandle _recycleSystem;
        private SystemHandle _spaceSystem;
        private bool _disposed;
        private bool _started;
        private BlobAssetReference<TagCatalogBlob> _tagCatalog;

        private World _world;

        /// <summary>
        ///     销毁三条流水线和阵亡判断，并释放本对象持有的目录。重复调用不会产生效果。
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;

            _disposed = true;
            ProjectileRuntime.Clear();
            AttributeLayoutIndex.Clear();
            UnitLayoutIndex.Clear();
            AttributeModifierAccess.ClearApplied();
            _spellPipeline?.Dispose();
            _buffPipeline?.Dispose();
            _attributePipeline?.Dispose();
            _spellPipeline = null;
            _buffPipeline = null;
            _attributePipeline = null;
            if (_world != null && _world.IsCreated)
            {
                if (_deathJudgment != null) _world.DestroySystemManaged(_deathJudgment);

                if (_recycleSystem != SystemHandle.Null) _world.DestroySystem(_recycleSystem);

                if (_spaceSystem != SystemHandle.Null) _world.DestroySystem(_spaceSystem);
            }

            _deathJudgment = null;
            _recycleSystem = default;
            _spaceSystem = default;
            Dispose(ref _spellCatalog);
            Dispose(ref _buffCatalog);
            Dispose(ref _attributeLayout);
            Dispose(ref _attributeCatalog);
            Dispose(ref _tagCatalog);
        }

        /// <summary>
        ///     追加一批 Tag。可以多次调用，相同 ID 以后加入的定义为准。
        /// </summary>
        /// <param name="definitions">待加入的 Tag 定义。</param>
        /// <exception cref="ArgumentNullException">定义列表为 null。</exception>
        /// <exception cref="InvalidOperationException">已经启动或已经释放。</exception>
        public void AddTags(IReadOnlyList<TagDefinition> definitions)
        {
            ThrowIfClosed();
            if (definitions == null) throw new ArgumentNullException(nameof(definitions));

            for (var index = 0; index < definitions.Count; index++) _tags.Add(definitions[index]);
        }

        /// <summary>
        ///     追加一批属性定义。可以多次调用，相同 ID 以后加入的定义为准。
        /// </summary>
        /// <param name="definitions">待加入的属性定义。</param>
        /// <exception cref="ArgumentNullException">定义列表为 null。</exception>
        /// <exception cref="InvalidOperationException">已经启动或已经释放。</exception>
        public void AddAttributes(IReadOnlyList<AttributeDefinition> definitions)
        {
            ThrowIfClosed();
            if (definitions == null) throw new ArgumentNullException(nameof(definitions));

            for (var index = 0; index < definitions.Count; index++) _attributes.Add(definitions[index]);
        }

        /// <summary>
        ///     追加单位共享属性布局。可以多次调用，相同属性以后加入的默认值为准。
        /// </summary>
        /// <param name="preset">单位预设。</param>
        /// <exception cref="ArgumentNullException">预设列表为 null。</exception>
        /// <exception cref="InvalidOperationException">已经启动或已经释放。</exception>
        public void AddAttributeLayout(IReadOnlyList<UnitAttributePresetEntry> preset)
        {
            ThrowIfClosed();
            if (preset == null) throw new ArgumentNullException(nameof(preset));

            for (var index = 0; index < preset.Count; index++) _layout.Add(preset[index]);
        }

        /// <summary>
        ///     追加一批 Buff 定义。可以多次调用，相同 ID 以后加入的定义为准。
        /// </summary>
        /// <param name="definitions">待加入的 Buff 定义。</param>
        /// <exception cref="ArgumentNullException">定义列表为 null。</exception>
        /// <exception cref="ArgumentException">列表中含有 null 定义。</exception>
        /// <exception cref="InvalidOperationException">已经启动或已经释放。</exception>
        public void AddBuffs(IReadOnlyList<BuffDefinitionData> definitions)
        {
            ThrowIfClosed();
            if (definitions == null) throw new ArgumentNullException(nameof(definitions));

            for (var index = 0; index < definitions.Count; index++)
            {
                if (definitions[index] == null) throw new ArgumentException("Buff 定义不能为 null。", nameof(definitions));

                _buffs.Add(definitions[index]);
            }
        }

        /// <summary>
        ///     追加一批法术定义。可以多次调用，相同 ID 以后加入的定义为准。
        /// </summary>
        /// <param name="definitions">待加入的法术定义。</param>
        /// <exception cref="ArgumentNullException">定义列表为 null。</exception>
        /// <exception cref="ArgumentException">列表中含有 null 定义。</exception>
        /// <exception cref="InvalidOperationException">已经启动或已经释放。</exception>
        public void AddSpells(IReadOnlyList<SpellDefinitionData> definitions)
        {
            ThrowIfClosed();
            if (definitions == null) throw new ArgumentNullException(nameof(definitions));

            for (var index = 0; index < definitions.Count; index++)
            {
                if (definitions[index] == null) throw new ArgumentException("法术定义不能为 null。", nameof(definitions));

                _spells.Add(definitions[index]);
            }
        }

        /// <summary>
        ///     合并一份法术模块数据。项目可以多次调用，把不同开发者的数据加进来。
        /// </summary>
        /// <param name="data">法术模块数据。</param>
        /// <exception cref="ArgumentNullException">数据为 null。</exception>
        /// <exception cref="ArgumentException">效果版本超出范围。</exception>
        /// <exception cref="InvalidOperationException">已经启动或已经释放。</exception>
        public void AddModuleData(SpellModuleData data)
        {
            ThrowIfClosed();
            if (data == null) throw new ArgumentNullException(nameof(data));

            var tags = SpellModuleDataImport.Tags(data);
            var attributes = SpellModuleDataImport.Attributes(data);
            var layout = SpellModuleDataImport.AttributeLayout(data);
            var buffs = SpellModuleDataImport.Buffs(data);
            var spells = SpellModuleDataImport.Spells(data);
            AddTags(tags);
            AddAttributes(attributes);
            AddAttributeLayout(layout);
            AddBuffs(buffs);
            AddSpells(spells);
        }

        /// <summary>
        ///     合并一份序列化后的法术模块数据。
        /// </summary>
        /// <param name="bytes"><see cref="SpellModuleData" /> 的 protobuf 字节。</param>
        /// <exception cref="ArgumentNullException">字节为 null。</exception>
        /// <exception cref="ArgumentException">效果版本超出范围。</exception>
        /// <exception cref="InvalidOperationException">已经启动或已经释放。</exception>
        public void AddModuleData(byte[] bytes)
        {
            ThrowIfClosed();
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));

            AddModuleData(SpellModuleData.Parser.ParseFrom(bytes));
        }

        /// <summary>
        ///     登记技能帧上的弹道发射。运动数值来自这些发射，不读弹道定义上的预览数值。
        ///     必须在 <see cref="Start" /> 之前调用。
        /// </summary>
        /// <param name="launches">发射表。null 表示这一场没有弹道。</param>
        /// <param name="secondsPerFrame">一个逻辑帧的秒数，用来换算创建、命中和销毁表现的长度。</param>
        /// <exception cref="InvalidOperationException">已经启动或已经释放。</exception>
        public void AddProjectileLaunches(IReadOnlyList<SpellProjectileLaunch> launches, float secondsPerFrame)
        {
            ThrowIfClosed();
            if (_started) throw new InvalidOperationException("Spell 已经启动。");

            _projectiles.Clear();
            if (launches != null)
            {
                for (var index = 0; index < launches.Count; index++)
                {
                    if (launches[index] != null)
                        _projectiles.Add(launches[index]);
                }
            }

            if (secondsPerFrame > 0f)
                _projectileSeconds = secondsPerFrame;
        }

        /// <summary>
        ///     冻结已加入的目录，创建目录单例，并装配法术、属性和 Buff 流水线。
        /// </summary>
        /// <param name="world">承载本场战斗的有效 World。</param>
        /// <exception cref="ArgumentNullException">World 为 null。</exception>
        /// <exception cref="ArgumentException">World 已销毁，或目录定义非法。</exception>
        /// <exception cref="InvalidOperationException">已经启动、已经释放，或 World 里已有对应目录。</exception>
        public void Start(World world)
        {
            ThrowIfClosed();
            if (_started) throw new InvalidOperationException("Spell 已经启动。");

            if (world == null) throw new ArgumentNullException(nameof(world));

            if (!world.IsCreated) throw new ArgumentException("World 已被销毁。", nameof(world));

            BlobAssetReference<TagCatalogBlob> tags = default;
            BlobAssetReference<AttributeCatalogBlob> attributes = default;
            BlobAssetReference<AttributeLayoutBlob> layout = default;
            BlobAssetReference<BuffCatalogBlob> buffs = default;
            BlobAssetReference<SpellCatalogBlob> spells = default;
            var tagEntity = Entity.Null;
            var attributeEntity = Entity.Null;
            var buffEntity = Entity.Null;
            var spellEntity = Entity.Null;
            AttributePipeline attributePipeline = null;
            BuffPipeline buffPipeline = null;
            SpellPipeline spellPipeline = null;
            UnitDeathJudgmentSystemGroup deathJudgment = null;
            var recycleSystem = SystemHandle.Null;
            var spaceSystem = SystemHandle.Null;
            var unitLifecycle = Entity.Null;
            try
            {
                tags = TagCatalog.Build(_tags, Allocator.Persistent);
                attributes = AttributeCatalog.Build(_attributes, Allocator.Persistent);
                layout = AttributeCatalog.BuildLayout(attributes, _layout, Allocator.Persistent);
                buffs = BuffCatalog.Build(_buffs, Allocator.Persistent, out var runtimeEffects, out var buffConditions);
                spells = SpellCatalog.Build(_spells, KnownBuffIds(), Allocator.Persistent, out var conditionPrograms);

                var entityManager = world.EntityManager;
                tagEntity = AttributeAccess.CreateTagCatalogSingleton(entityManager, tags);
                attributeEntity = AttributeAccess.CreateCatalogSingleton(entityManager, attributes);
                buffEntity = BuffAccess.CreateCatalogSingleton(entityManager, buffs, runtimeEffects, buffConditions);
                spellEntity = SpellAccess.CreateCatalogSingleton(entityManager, spells, conditionPrograms);
                attributePipeline = AttributePipeline.Create(world);
                buffPipeline = BuffPipeline.Create(world);
                spellPipeline = SpellPipeline.Create(world);
                unitLifecycle = UnitAccess.CreateSingleton(entityManager);
                deathJudgment = world.GetOrCreateSystemManaged<UnitDeathJudgmentSystemGroup>();
                recycleSystem = world.GetOrCreateSystem<UnitRecycleSystem>();
                spaceSystem = world.GetOrCreateSystem<SpellSpaceSystem>();
                SpellPresentation.Prepare(spells);
            }
            catch
            {
                AttributeLayoutIndex.Clear();
                UnitLayoutIndex.Clear();
                AttributeModifierAccess.ClearApplied();
                spellPipeline?.Dispose();
                buffPipeline?.Dispose();
                attributePipeline?.Dispose();
                if (world.IsCreated)
                {
                    var entityManager = world.EntityManager;
                    if (deathJudgment != null) world.DestroySystemManaged(deathJudgment);

                    if (recycleSystem != SystemHandle.Null) world.DestroySystem(recycleSystem);

                    if (spaceSystem != SystemHandle.Null) world.DestroySystem(spaceSystem);

                    DestroyIfExists(entityManager, unitLifecycle);
                    DestroyIfExists(entityManager, spellEntity);
                    DestroyIfExists(entityManager, buffEntity);
                    DestroyIfExists(entityManager, attributeEntity);
                    DestroyIfExists(entityManager, tagEntity);
                }

                Dispose(ref spells);
                Dispose(ref buffs);
                Dispose(ref layout);
                Dispose(ref attributes);
                Dispose(ref tags);
                throw;
            }

            ProjectileRuntime.Install(_projectiles, _projectileSeconds);
            _world = world;
            _tagCatalog = tags;
            _attributeCatalog = attributes;
            _attributeLayout = layout;
            _buffCatalog = buffs;
            _spellCatalog = spells;
            _attributePipeline = attributePipeline;
            _buffPipeline = buffPipeline;
            _spellPipeline = spellPipeline;
            _deathJudgment = deathJudgment;
            _recycleSystem = recycleSystem;
            _spaceSystem = spaceSystem;
            _started = true;
        }

        /// <summary>
        ///     推进一个逻辑 tick：先判断并回收阵亡单位，再让有目标的单位直线移动，
        ///     然后落地创建请求并写上初始属性、Tag 和 Buff，处理施法，再推进弹道，接着处理 Buff 的创建、信号和步进，结算属性，最后收尾 Buff。
        /// </summary>
        /// <param name="logicTick">当前逻辑 tick，必须大于等于 0。</param>
        /// <exception cref="InvalidOperationException">尚未启动或已经释放。</exception>
        public void Tick(int logicTick)
        {
            ThrowIfNotStarted();
            SpellDebug.Tick = logicTick;
            _deathJudgment.Update();
            RunRecycle();
            SpellSpaceAccess.Advance(_world.EntityManager);
            AdmitPendingCreates();
            _spellPipeline.Update(logicTick);
            ProjectileRuntime.Tick(_world.EntityManager, _tagCatalog);
            _buffPipeline.BeginUpdate(logicTick);
            _attributePipeline.UpdateOnce();
            _buffPipeline.CompleteAfterAttributes();
        }

        /// <summary>
        ///     指定一个单位阵亡。不立即改动单位。
        ///     判断窗口里的调用会在同一次 <see cref="Tick" /> 随后的回收中执行；回收开始之后的调用留到下一次 Tick。
        /// </summary>
        /// <param name="stableId">单位稳定 ID。</param>
        /// <returns>单位当前在模拟中，或已经排进尚未执行的回收时为 true。</returns>
        /// <exception cref="InvalidOperationException">尚未启动或已经释放。</exception>
        public bool TryDeclareDead(ulong stableId)
        {
            ThrowIfNotStarted();
            return UnitAccess.TryDeclareDead(_world.EntityManager, stableId);
        }

        /// <summary>
        ///     提交一次创建。不立即改动单位。
        ///     这一帧移动结束之后、施法开始之前落地，同一帧可以接着施法。
        /// </summary>
        /// <param name="unit">完整的单位数据。属性、Buff 和 Tag 先写入公用列表。</param>
        /// <returns>请求入队，或同一个稳定 ID 已经在排队时为 true。</returns>
        /// <exception cref="InvalidOperationException">尚未启动或已经释放。</exception>
        public bool TryRequestCreate(in UnitCreateData unit)
        {
            ThrowIfNotStarted();
            return UnitAccess.TryRequestCreate(_world.EntityManager, unit);
        }

        /// <summary>
        ///     用启动时冻结的共享布局初始化单位，并写入 Buff 稳定 ID。
        ///     由创建请求落地时调用。
        /// </summary>
        /// <param name="entity">待初始化的单位。</param>
        /// <param name="stableId">非零且当前战斗内唯一的稳定 ID。</param>
        /// <exception cref="InvalidOperationException">尚未启动或已经释放。</exception>
        internal void InitializeUnit(Entity entity, ulong stableId)
        {
            InitializeUnit(entity, stableId, null);
        }

        /// <summary>
        ///     初始化单位，并覆盖资源的初始当前值。覆盖不会产生结算事件。
        /// </summary>
        /// <param name="entity">待初始化的单位。</param>
        /// <param name="stableId">非零且当前战斗内唯一的稳定 ID。</param>
        /// <param name="currentOverrides">资源初始当前值；null 表示不覆盖。</param>
        /// <exception cref="InvalidOperationException">尚未启动或已经释放。</exception>
        internal void InitializeUnit(
            Entity entity,
            ulong stableId,
            IReadOnlyList<UnitResourceCurrentOverride> currentOverrides)
        {
            ThrowIfNotStarted();
            var entityManager = _world.EntityManager;
            ValidateNewUnit(entityManager, entity, stableId);
            SpellUnitComponents.Add(entityManager, entity);
            WriteNewUnit(entityManager, entity, stableId, currentOverrides);
            SpellStableIdIndex.Remember(entityManager, stableId, entity);
        }

        private void AdmitPendingCreates()
        {
            var entityManager = _world.EntityManager;
            using var query =
                entityManager.CreateEntityQuery(ComponentType.ReadOnly<UnitLifecycleSingleton>());
            if (query.CalculateEntityCount() != 1) return;

            var singleton = query.GetSingletonEntity();
            using var pending = CopyBuffer(entityManager.GetBuffer<UnitCreateData>(singleton));
            entityManager.GetBuffer<UnitCreateData>(singleton).Clear();
            using var attributes = CopyBuffer(entityManager.GetBuffer<UnitCreateAttribute>(singleton));
            entityManager.GetBuffer<UnitCreateAttribute>(singleton).Clear();
            using var buffs = CopyBuffer(entityManager.GetBuffer<UnitCreateBuff>(singleton));
            entityManager.GetBuffer<UnitCreateBuff>(singleton).Clear();
            using var tags = CopyBuffer(entityManager.GetBuffer<UnitCreateTag>(singleton));
            entityManager.GetBuffer<UnitCreateTag>(singleton).Clear();
            if (pending.Length == 0) return;

            for (var index = 0; index < pending.Length; index++)
            {
                var request = pending[index];
                if (request.StableId == 0
                    || request.Radius < Fixed64.Zero
                    || !entityManager.Exists(request.Entity)
                    || entityManager.HasComponent<SpellStableId>(request.Entity)
                    || SpellStableIdIndex.Contains(entityManager, request.StableId))
                    continue;

                InitializeUnit(request.Entity, request.StableId);
                if (!SpellSpaceAccess.TryPlace(
                        entityManager,
                        request.StableId,
                        request.Position,
                        request.Facing,
                        request.Radius))
                    throw new InvalidOperationException("单位没有挂进空间划分。");

                UnitAccess.ApplyAdmitted(entityManager, request, attributes, buffs, tags);
            }
        }

        private static NativeArray<T> CopyBuffer<T>(DynamicBuffer<T> buffer)
            where T : unmanaged
        {
            return buffer.ToNativeArray(Allocator.Temp);
        }

        private void ValidateNewUnit(EntityManager entityManager, Entity entity, ulong stableId)
        {
            if (!entityManager.Exists(entity)) throw new ArgumentException("单位实体不存在。", nameof(entity));

            if (stableId == 0) throw new ArgumentException("稳定 ID 不能为 0。", nameof(stableId));

            if (entityManager.HasComponent<AttributeLayoutReference>(entity))
                throw new InvalidOperationException("单位已经初始化属性。");

            if (entityManager.HasComponent<SpellStableId>(entity))
                throw new InvalidOperationException("单位已经初始化 Buff。");

            if (SpellStableIdIndex.Contains(entityManager, stableId))
                throw new ArgumentException($"稳定 ID {stableId} 已经存在。", nameof(stableId));
        }

        private void WriteNewUnit(
            EntityManager entityManager,
            Entity entity,
            ulong stableId,
            IReadOnlyList<UnitResourceCurrentOverride> currentOverrides)
        {
            entityManager.SetComponentData(entity, new SpellStableId { Value = stableId });
            AttributeAccess.WriteNewUnit(entityManager, entity, _attributeLayout, currentOverrides, stableId);
        }

        private void ThrowIfClosed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(SpellStartup));

            if (_started) throw new InvalidOperationException("Spell 已经启动，不能再加入目录。");
        }

        private void ThrowIfNotStarted()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(SpellStartup));

            if (!_started) throw new InvalidOperationException("Spell 尚未启动。");
        }

        private List<BuffId> KnownBuffIds()
        {
            var ids = new List<BuffId>(_buffs.Count);
            for (var index = 0; index < _buffs.Count; index++) ids.Add(_buffs[index].Id);

            return ids;
        }

        private void RunRecycle()
        {
            ref var system = ref _world.Unmanaged.GetUnsafeSystemRef<UnitRecycleSystem>(_recycleSystem);
            ref var state = ref _world.Unmanaged.ResolveSystemStateRef(_recycleSystem);
            system.OnUpdate(ref state);
        }

        private static void DestroyIfExists(EntityManager entityManager, Entity entity)
        {
            if (entityManager.Exists(entity)) entityManager.DestroyEntity(entity);
        }

        private static void Dispose<T>(ref BlobAssetReference<T> blob)
            where T : unmanaged
        {
            if (blob.IsCreated)
            {
                blob.Dispose();
                blob = default;
            }
        }

    }
}