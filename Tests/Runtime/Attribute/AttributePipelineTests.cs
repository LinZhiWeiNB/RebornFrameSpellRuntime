using System;
using System.Collections.Generic;
using FixedMathSharp;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;

namespace RebornFrame.Spell.Tests
{
    internal struct QueueModifierFromEvent : IComponentData
    {
        public byte Completed;
    }

    internal struct CancelAttributeRequests : IComponentData
    {
    }

    internal struct NegotiateMissCancel : IComponentData
    {
    }

    internal struct NegotiateNoMiss : IComponentData
    {
    }

    internal struct InvalidateAttributeRequests : IComponentData
    {
    }

    internal struct ReverseAttributeRequests : IComponentData
    {
    }

    internal struct ReverseAttributeResolvedEvents : IComponentData
    {
    }

    internal static class AttributeTestTags
    {
        internal static readonly TagId Attack = TagId.Combine(1, 1);
        internal static readonly TagId Miss = TagId.Combine(1, 2);
        internal static readonly TagId NoMiss = TagId.Combine(1, 3);
    }

    internal struct QueueRequestFromListener : IComponentData
    {
        public byte Completed;
    }

    internal struct CapturedAttributeResolvedEvent : IBufferElementData
    {
        public AttributeResolvedEvent Value;
    }

    internal struct CapturedAttributeResolvedEventTag : IBufferElementData
    {
        public AttributeResolvedEventTag Value;
    }

    [DisableAutoCreation]
    internal partial struct CancelAttributeRequestsSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            foreach (var (requests, tags)
                     in SystemAPI.Query<
                             DynamicBuffer<AttributeCurrentValueRequest>,
                             DynamicBuffer<AttributeRequestTag>>()
                         .WithAll<CancelAttributeRequests>())
                for (var index = 0; index < requests.Length; index++)
                {
                    var requestId = requests[index].RequestId;
                    AttributeRequestTags.TryAdd(
                        tags,
                        requestId,
                        AttributeRequestTagSet.Cancel,
                        AttributeTestTags.Miss);
                }
        }
    }

    [DisableAutoCreation]
    internal partial struct QueueModifierFromEventSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            foreach (var (events, marker, entity)
                     in SystemAPI.Query<
                             DynamicBuffer<AttributeResolvedEvent>,
                             RefRW<QueueModifierFromEvent>>()
                         .WithEntityAccess())
            {
                if (marker.ValueRO.Completed != 0 || events.Length == 0) continue;

                AttributeAccess.TrySetModifier(
                    state.EntityManager,
                    entity,
                    AttributeId.Combine(0, 1),
                    999,
                    AttributeModifierChannel.ExtraAdd,
                    5);
                marker.ValueRW.Completed = 1;
            }
        }
    }

    [DisableAutoCreation]
    internal partial struct QueueRequestFromListenerSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            foreach (var (requests, marker, entity)
                     in SystemAPI.Query<
                             DynamicBuffer<AttributeCurrentValueRequest>,
                             RefRW<QueueRequestFromListener>>()
                         .WithEntityAccess())
            {
                if (marker.ValueRO.Completed != 0 || requests.Length == 0) continue;

                AttributeAccess.TryRequestCurrentValueChange(
                    state.EntityManager,
                    entity,
                    AttributeId.Combine(0, 2),
                    -10);
                marker.ValueRW.Completed = 1;
            }
        }
    }

    [DisableAutoCreation]
    internal partial struct AddMissCancelTagSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            if (!SystemAPI.HasSingleton<TagCatalogReference>()) return;

            var catalog =
                SystemAPI.GetSingleton<TagCatalogReference>().Value;
            foreach (var (requests, tags)
                     in SystemAPI.Query<
                             DynamicBuffer<AttributeCurrentValueRequest>,
                             DynamicBuffer<AttributeRequestTag>>()
                         .WithAll<NegotiateMissCancel>())
                for (var index = 0; index < requests.Length; index++)
                {
                    var requestId = requests[index].RequestId;
                    if (!AttributeRequestTags.Matches(
                            tags,
                            requestId,
                            AttributeRequestTagSet.Reason,
                            AttributeTestTags.NoMiss,
                            catalog))
                        AttributeRequestTags.TryAdd(
                            tags,
                            requestId,
                            AttributeRequestTagSet.Cancel,
                            AttributeTestTags.Miss);
                }
        }
    }

    [DisableAutoCreation]
    [UpdateAfter(typeof(AddMissCancelTagSystem))]
    internal partial struct RemoveMissWriteNoMissSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            foreach (var (requests, tags)
                     in SystemAPI.Query<
                             DynamicBuffer<AttributeCurrentValueRequest>,
                             DynamicBuffer<AttributeRequestTag>>()
                         .WithAll<NegotiateNoMiss>())
                for (var index = 0; index < requests.Length; index++)
                {
                    var requestId = requests[index].RequestId;
                    if (AttributeRequestTags.Contains(
                            tags,
                            requestId,
                            AttributeRequestTagSet.Cancel,
                            AttributeTestTags.Miss))
                    {
                        AttributeRequestTags.Remove(
                            tags,
                            requestId,
                            AttributeRequestTagSet.Cancel,
                            AttributeTestTags.Miss);
                        AttributeRequestTags.TryAdd(
                            tags,
                            requestId,
                            AttributeRequestTagSet.Reason,
                            AttributeTestTags.NoMiss);
                    }
                }
        }
    }

    [DisableAutoCreation]
    internal partial struct InvalidateAttributeRequestsSystem : ISystem
    {
        /// <summary>
        ///     模拟监听者把 Int32 请求的变化量改成越界值。
        /// </summary>
        /// <param name="state">系统状态。</param>
        public void OnUpdate(ref SystemState state)
        {
            foreach (var (requests, _)
                     in SystemAPI.Query<DynamicBuffer<AttributeCurrentValueRequest>>()
                         .WithAll<InvalidateAttributeRequests>()
                         .WithEntityAccess())
                for (var index = 0; index < requests.Length; index++)
                {
                    ref var request =
                        ref requests.ElementAt(index);
                    request.DeltaBits = long.MaxValue;
                }
        }
    }

    [DisableAutoCreation]
    internal partial struct ReverseAttributeRequestsSystem : ISystem
    {
        /// <summary>
        ///     反转请求缓冲，用于验证 Tag 不依赖缓冲下标。
        /// </summary>
        /// <param name="state">系统状态。</param>
        public void OnUpdate(ref SystemState state)
        {
            foreach (var (requests, _)
                     in SystemAPI.Query<DynamicBuffer<AttributeCurrentValueRequest>>()
                         .WithAll<ReverseAttributeRequests>()
                         .WithEntityAccess())
                for (int left = 0, right = requests.Length - 1;
                     left < right;
                     left++, right--)
                {
                    ref var leftValue =
                        ref requests.ElementAt(left);
                    ref var rightValue =
                        ref requests.ElementAt(right);
                    var value = leftValue;
                    leftValue = rightValue;
                    rightValue = value;
                }
        }
    }

    [DisableAutoCreation]
    [UpdateBefore(typeof(CaptureAttributeResolvedEventsSystem))]
    internal partial struct ReverseAttributeResolvedEventsSystem : ISystem
    {
        /// <summary>
        ///     在测试消费者捕获前反转事件缓冲，用于验证 Tag 按 EventId 关联。
        /// </summary>
        /// <param name="state">系统状态。</param>
        public void OnUpdate(ref SystemState state)
        {
            foreach (var (events, _)
                     in SystemAPI.Query<DynamicBuffer<AttributeResolvedEvent>>()
                         .WithAll<ReverseAttributeResolvedEvents>()
                         .WithEntityAccess())
                for (int left = 0, right = events.Length - 1;
                     left < right;
                     left++, right--)
                {
                    ref var leftValue =
                        ref events.ElementAt(left);
                    ref var rightValue =
                        ref events.ElementAt(right);
                    var value = leftValue;
                    leftValue = rightValue;
                    rightValue = value;
                }
        }
    }

    [DisableAutoCreation]
    internal partial struct CaptureAttributeResolvedEventsSystem : ISystem
    {
        /// <summary>
        ///     在生产事件缓冲被清空前，把事件复制到测试专用缓冲。
        /// </summary>
        /// <param name="state">系统状态。</param>
        public void OnUpdate(ref SystemState state)
        {
            foreach (var (events, eventTags, captured, capturedTags)
                     in SystemAPI.Query<
                         DynamicBuffer<AttributeResolvedEvent>,
                         DynamicBuffer<AttributeResolvedEventTag>,
                         DynamicBuffer<CapturedAttributeResolvedEvent>,
                         DynamicBuffer<CapturedAttributeResolvedEventTag>>())
            {
                for (var index = 0; index < events.Length; index++)
                    captured.Add(new CapturedAttributeResolvedEvent
                    {
                        Value = events[index]
                    });

                for (var index = 0; index < eventTags.Length; index++)
                {
                    var tag = eventTags[index];
                    capturedTags.Add(new CapturedAttributeResolvedEventTag
                    {
                        Value = new AttributeResolvedEventTag
                        {
                            EventId = tag.EventId,
                            Set = tag.Set,
                            Tag = tag.Tag
                        }
                    });
                }
            }
        }
    }

    /// <summary>
    ///     修改器、资源请求和回滚行为的流水线测试。
    /// </summary>
    public sealed class AttributePipelineTests
    {
        private static readonly AttributeId AttackId = AttributeId.Combine(0, 1);
        private static readonly AttributeId HealthId = AttributeId.Combine(0, 2);
        private static readonly AttributeId HiddenId = AttributeId.Combine(0, 3);
        private static readonly AttributeId UnscaledHealthId = AttributeId.Combine(0, 4);
        private static readonly AttributeId ZeroHealthId = AttributeId.Combine(0, 5);
        private static readonly AttributeId LongAttackId = AttributeId.Combine(0, 6);
        private BlobAssetReference<AttributeCatalogBlob> _catalog;
        private EntityManager _entityManager;
        private BlobAssetReference<AttributeLayoutBlob> _layout;
        private AttributePipeline _pipeline;
        private BlobAssetReference<TagCatalogBlob> _tagCatalog;
        private Entity _unit;

        private World _world;

        /// <summary>
        ///     为每个用例建立独立 World、冻结目录、共享布局和手动属性流水线。
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _catalog = AttributeCatalog.Build(
                new[]
                {
                    new AttributeDefinition
                    {
                        Id = AttackId,
                        ValueKind = AttributeValueKind.Int32,
                        Behavior = AttributeBehavior.Numeric
                    },
                    new AttributeDefinition
                    {
                        Id = HealthId,
                        ValueKind = AttributeValueKind.Int32,
                        Behavior = AttributeBehavior.Resource,
                        NonNegative = 1,
                        ScaleCurrentWithMax = 1
                    },
                    new AttributeDefinition
                    {
                        Id = HiddenId,
                        ValueKind = AttributeValueKind.Bool,
                        Behavior = AttributeBehavior.Marker
                    },
                    new AttributeDefinition
                    {
                        Id = UnscaledHealthId,
                        ValueKind = AttributeValueKind.Int32,
                        Behavior = AttributeBehavior.Resource,
                        NonNegative = 1,
                        ScaleCurrentWithMax = 0
                    },
                    new AttributeDefinition
                    {
                        Id = ZeroHealthId,
                        ValueKind = AttributeValueKind.Int32,
                        Behavior = AttributeBehavior.Resource,
                        NonNegative = 1,
                        ScaleCurrentWithMax = 1
                    },
                    new AttributeDefinition
                    {
                        Id = LongAttackId,
                        ValueKind = AttributeValueKind.Int64,
                        Behavior = AttributeBehavior.Numeric
                    }
                },
                Allocator.Persistent);
            _layout = AttributeCatalog.BuildLayout(
                _catalog,
                new[]
                {
                    new UnitAttributePresetEntry { Id = AttackId },
                    new UnitAttributePresetEntry { Id = HealthId },
                    new UnitAttributePresetEntry { Id = HiddenId },
                    new UnitAttributePresetEntry { Id = UnscaledHealthId },
                    new UnitAttributePresetEntry { Id = ZeroHealthId },
                    new UnitAttributePresetEntry { Id = LongAttackId }
                },
                Allocator.Persistent);

            var tagDefinitions = new List<TagDefinition>
            {
                new()
                {
                    Id = AttributeTestTags.Attack,
                    ParentId = LibraryTags.None
                },
                new()
                {
                    Id = AttributeTestTags.Miss,
                    ParentId = AttributeTestTags.Attack
                },
                new()
                {
                    Id = AttributeTestTags.NoMiss,
                    ParentId = LibraryTags.None
                }
            };
            for (uint localId = 10; localId < 26; localId++)
                tagDefinitions.Add(new TagDefinition
                {
                    Id = TagId.Combine(1, localId),
                    ParentId = LibraryTags.None
                });

            _tagCatalog = TagCatalog.Build(tagDefinitions, Allocator.Persistent);

            _world = new World(nameof(AttributePipelineTests));
            _entityManager = _world.EntityManager;
            AttributeAccess.CreateCatalogSingleton(_entityManager, _catalog);
            AttributeAccess.CreateTagCatalogSingleton(_entityManager, _tagCatalog);
            _unit = _entityManager.CreateEntity();
            AttributeAccess.InitializeUnit(_entityManager, _unit, _layout);
            AttributeAccess.ApplyInitials(
                _entityManager,
                _unit,
                new[]
                {
                    new UnitAttributeInitial { Id = AttackId, Raw = 10 },
                    new UnitAttributeInitial
                    {
                        Id = HealthId,
                        Raw = 100,
                        HasMax = true,
                        Max = 100
                    },
                    new UnitAttributeInitial { Id = HiddenId, Raw = 0 },
                    new UnitAttributeInitial
                    {
                        Id = UnscaledHealthId,
                        Raw = 100,
                        HasMax = true,
                        Max = 100
                    },
                    new UnitAttributeInitial
                    {
                        Id = ZeroHealthId,
                        Raw = 0,
                        HasMax = true,
                        Max = 0
                    },
                    new UnitAttributeInitial { Id = LongAttackId, Raw = 0 }
                });
            _entityManager.AddBuffer<CapturedAttributeResolvedEvent>(_unit);
            _entityManager.AddBuffer<CapturedAttributeResolvedEventTag>(_unit);

            _pipeline = AttributePipeline.Create(_world);
            var eventGroup =
                _world.GetExistingSystemManaged<AttributeEventConsumerSystemGroup>();
            eventGroup.AddSystemToUpdateList(
                _world.GetOrCreateSystem<CaptureAttributeResolvedEventsSystem>());
            eventGroup.SortSystems();
        }

        /// <summary>
        ///     释放测试 World 和手动创建的 BlobAsset。
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _pipeline?.Dispose();
            _world?.Dispose();
            if (_layout.IsCreated) _layout.Dispose();

            if (_catalog.IsCreated) _catalog.Dispose();

            if (_tagCatalog.IsCreated) _tagCatalog.Dispose();
        }

        /// <summary>
        ///     验证加法与百分比先分别合计，再只乘一次。
        /// </summary>
        [Test]
        public void Numeric_AddAndPercent_WritesAuthoritativeCurrent()
        {
            Assert.IsTrue(AttributeAccess.TrySetModifier(
                _entityManager,
                _unit,
                AttackId,
                10,
                AttributeModifierChannel.ExtraAdd,
                5));
            Assert.IsTrue(AttributeAccess.TrySetModifier(
                _entityManager,
                _unit,
                AttackId,
                10,
                AttributeModifierChannel.ExtraPercent,
                (Fixed64.One / new Fixed64(5)).m_rawValue));

            _pipeline.UpdateOnce();

            Assert.IsTrue(AttributeAccess.TryRead(
                _entityManager,
                _unit,
                AttackId,
                out var snapshot));
            Assert.AreEqual(18, snapshot.CurrentBits);

            var captured =
                _entityManager.GetBuffer<CapturedAttributeResolvedEvent>(_unit, true);
            Assert.AreEqual(1, captured.Length);
            var recalculated = captured[0].Value;
            Assert.AreEqual(AttributeResolvedEventKind.Recalculated, recalculated.Kind);
            Assert.AreEqual(1UL, recalculated.EventId);
            Assert.AreEqual(0UL, recalculated.RequestId);
            Assert.AreEqual(0, recalculated.DeltaBits);
            Assert.IsTrue(CapturedEventHasTag(_unit, 0, LibraryTags.Recalculation));
        }

        /// <summary>
        ///     验证多个百分比先相加，再对起点只乘一次。
        /// </summary>
        [Test]
        public void Numeric_ThreePercentModifiers_AddBeforeMultiply()
        {
            var twentyPercent = (Fixed64.One / new Fixed64(5)).m_rawValue;
            SetAttack(11, AttributeModifierChannel.ExtraPercent, twentyPercent);
            SetAttack(12, AttributeModifierChannel.ExtraPercent, twentyPercent);
            SetAttack(13, AttributeModifierChannel.ExtraPercent, twentyPercent);

            _pipeline.UpdateOnce();

            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                AttackId,
                out var snapshot);
            Assert.AreEqual(16, snapshot.CurrentBits);
        }

        /// <summary>
        ///     验证加法合计只在最终饱和，不受修改器物理遍历顺序影响。
        /// </summary>
        [Test]
        public void Numeric_WideAddSum_IsOrderIndependent()
        {
            Assert.IsTrue(AttributeAccess.TrySetModifier(
                _entityManager,
                _unit,
                LongAttackId,
                12,
                AttributeModifierChannel.ExtraAdd,
                long.MaxValue));
            Assert.IsTrue(AttributeAccess.TrySetModifier(
                _entityManager,
                _unit,
                LongAttackId,
                13,
                AttributeModifierChannel.ExtraAdd,
                1));
            Assert.IsTrue(AttributeAccess.TrySetModifier(
                _entityManager,
                _unit,
                LongAttackId,
                14,
                AttributeModifierChannel.ExtraAdd,
                -1));

            _pipeline.UpdateOnce();

            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                LongAttackId,
                out var snapshot);
            Assert.AreEqual(long.MaxValue, snapshot.CurrentBits);
        }

        /// <summary>
        ///     验证同一 Buff、属性和通道再次设置会替换贡献，并可以在结算前查到。
        /// </summary>
        [Test]
        public void ModifierSubmission_ReplacesSameChannelAndCanBeQueried()
        {
            Assert.IsTrue(AttributeAccess.TrySetModifier(
                _entityManager,
                _unit,
                AttackId,
                13,
                AttributeModifierChannel.ExtraAdd,
                5));
            Assert.IsTrue(AttributeAccess.TryGetModifierContribution(
                _entityManager,
                _unit,
                13,
                AttackId,
                AttributeModifierChannel.ExtraAdd,
                out var firstValue,
                out var firstWeight));
            Assert.AreEqual(5, firstValue);
            Assert.AreEqual(0, firstWeight);
            Assert.IsTrue(AttributeAccess.TrySetModifier(
                _entityManager,
                _unit,
                AttackId,
                13,
                AttributeModifierChannel.ExtraAdd,
                7));
            Assert.IsTrue(AttributeAccess.TryGetModifierContribution(
                _entityManager,
                _unit,
                13,
                AttackId,
                AttributeModifierChannel.ExtraAdd,
                out var replacedValue,
                out _));
            Assert.AreEqual(7, replacedValue);
            Assert.IsFalse(AttributeAccess.TryGetModifierContribution(
                _entityManager,
                _unit,
                13,
                AttackId,
                AttributeModifierChannel.ExtraPercent,
                out _,
                out _));
            Assert.IsFalse(AttributeAccess.TryRemoveModifiersByBuff(
                _entityManager,
                _unit,
                999));

            _pipeline.UpdateOnce();

            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                AttackId,
                out var snapshot);
            Assert.AreEqual(17, snapshot.CurrentBits);
        }

        /// <summary>
        ///     验证同通道覆盖存在时，加法和百分比全部失效。
        /// </summary>
        [Test]
        public void Numeric_Override_DisablesChannelArithmetic()
        {
            SetAttack(1, AttributeModifierChannel.ExtraAdd, 50);
            SetAttack(1, AttributeModifierChannel.ExtraOverride, 10, 3);
            SetAttack(2, AttributeModifierChannel.ExtraAdd, 5);
            SetAttack(
                1,
                AttributeModifierChannel.ExtraPercent,
                (Fixed64.One / new Fixed64(5)).m_rawValue);

            _pipeline.UpdateOnce();

            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                AttackId,
                out var snapshot);
            Assert.AreEqual(10, snapshot.CurrentBits);
        }

        /// <summary>
        ///     验证删除最后一个布尔覆盖后，标记回到默认值。
        /// </summary>
        [Test]
        public void Marker_RemoveBuff_RollsBackToDefault()
        {
            Assert.IsTrue(AttributeAccess.TrySetModifier(
                _entityManager,
                _unit,
                HiddenId,
                20,
                AttributeModifierChannel.FinalOverride,
                1,
                1));
            _pipeline.UpdateOnce();

            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                HiddenId,
                out var enabled);
            Assert.AreEqual(1, enabled.CurrentBits);

            Assert.IsTrue(AttributeAccess.TryRemoveModifiersByBuff(
                _entityManager,
                _unit,
                20));
            _pipeline.UpdateOnce();

            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                HiddenId,
                out var disabled);
            Assert.AreEqual(0, disabled.CurrentBits);
        }

        /// <summary>
        ///     验证 Marker 的 Base 覆盖会成为无 Value 覆盖时的 Current。
        /// </summary>
        [Test]
        public void Marker_BaseOverride_FlowsIntoCurrent()
        {
            Assert.IsTrue(AttributeAccess.TrySetModifier(
                _entityManager,
                _unit,
                HiddenId,
                21,
                AttributeModifierChannel.BaseOverride,
                1,
                1));

            _pipeline.UpdateOnce();

            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                HiddenId,
                out var snapshot);
            Assert.AreEqual(1, snapshot.BaseBits);
            Assert.AreEqual(1, snapshot.CurrentBits);
        }

        /// <summary>
        ///     验证 Marker 在入队前拒绝 Add 和 Percent。
        /// </summary>
        [Test]
        public void Marker_ArithmeticModifier_IsRejected()
        {
            Assert.IsFalse(AttributeAccess.TrySetModifier(
                _entityManager,
                _unit,
                HiddenId,
                22,
                AttributeModifierChannel.ExtraAdd,
                1));
            Assert.IsFalse(AttributeAccess.TrySetModifier(
                _entityManager,
                _unit,
                HiddenId,
                22,
                AttributeModifierChannel.ExtraPercent,
                Fixed64.One.m_rawValue));
        }

        /// <summary>
        ///     验证删除一个攻击 Buff 后会恢复剩余修改器，再删除后回到默认值。
        /// </summary>
        [Test]
        public void Numeric_RemoveBuff_RecalculatesRemainingModifiers()
        {
            SetAttack(23, AttributeModifierChannel.ExtraAdd, 5);
            SetAttack(24, AttributeModifierChannel.ExtraAdd, 7);
            _pipeline.UpdateOnce();

            Assert.IsTrue(AttributeAccess.TryRemoveModifiersByBuff(
                _entityManager,
                _unit,
                24));
            _pipeline.UpdateOnce();
            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                AttackId,
                out var remaining);
            Assert.AreEqual(15, remaining.CurrentBits);

            Assert.IsTrue(AttributeAccess.TryRemoveModifiersByBuff(
                _entityManager,
                _unit,
                23));
            _pipeline.UpdateOnce();
            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                AttackId,
                out var reset);
            Assert.AreEqual(10, reset.CurrentBits);
        }

        /// <summary>
        ///     验证资源最大值、伤害请求和 Buff 删除后的比例缩放。
        /// </summary>
        [Test]
        public void Resource_MaxModifierAndDamage_PreserveRatioOnRemoval()
        {
            Assert.IsTrue(AttributeAccess.TrySetModifier(
                _entityManager,
                _unit,
                HealthId,
                30,
                AttributeModifierChannel.ExtraPercent,
                (Fixed64.One / new Fixed64(5)).m_rawValue));
            _pipeline.UpdateOnce();

            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                HealthId,
                out var increased);
            Assert.AreEqual(120, increased.MaxBits);
            Assert.AreEqual(120, increased.CurrentBits);

            Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                HealthId,
                -40));
            _pipeline.UpdateOnce();

            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                HealthId,
                out var damaged);
            Assert.AreEqual(120, damaged.MaxBits);
            Assert.AreEqual(80, damaged.CurrentBits);

            Assert.IsTrue(AttributeAccess.TryRemoveModifiersByBuff(
                _entityManager,
                _unit,
                30));
            _pipeline.UpdateOnce();

            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                HealthId,
                out var removed);
            Assert.AreEqual(100, removed.MaxBits);
            Assert.AreEqual(67, removed.CurrentBits);
        }

        /// <summary>
        ///     验证单位自己的初始值会在结算后保留。
        /// </summary>
        [Test]
        public void ApplyInitials_SurvivesResolve()
        {
            var unit = _entityManager.CreateEntity();
            AttributeAccess.InitializeUnit(_entityManager, unit, _layout);
            AttributeAccess.ApplyInitials(
                _entityManager,
                unit,
                new[]
                {
                    new UnitAttributeInitial
                    {
                        Id = AttackId,
                        Raw = 25
                    },
                    new UnitAttributeInitial
                    {
                        Id = HealthId,
                        Raw = 40,
                        HasMax = true,
                        Max = 80
                    }
                });
            _pipeline.UpdateOnce();

            AttributeAccess.TryRead(_entityManager, unit, AttackId, out var attack);
            Assert.AreEqual(25, attack.CurrentBits);
            AttributeAccess.TryRead(_entityManager, unit, HealthId, out var health);
            Assert.AreEqual(80, health.MaxBits);
            Assert.AreEqual(40, health.CurrentBits);
        }

        /// <summary>
        ///     验证初始化重载可无事件地设置资源 Current。
        /// </summary>
        [Test]
        public void Resource_InitialCurrentOverride_ClampsWithoutEvent()
        {
            var unit = _entityManager.CreateEntity();
            AttributeAccess.InitializeUnit(_entityManager, unit, _layout);
            AttributeAccess.ApplyInitials(
                _entityManager,
                unit,
                new[]
                {
                    new UnitAttributeInitial
                    {
                        Id = HealthId,
                        Raw = 30,
                        HasMax = true,
                        Max = 100
                    }
                });
            _entityManager.AddBuffer<CapturedAttributeResolvedEvent>(unit);
            _entityManager.AddBuffer<CapturedAttributeResolvedEventTag>(unit);

            AttributeAccess.TryRead(
                _entityManager,
                unit,
                HealthId,
                out var snapshot);
            Assert.AreEqual(30, snapshot.CurrentBits);
            Assert.AreEqual(
                0,
                _entityManager.GetBuffer<AttributeResolvedEvent>(unit, true).Length);

            Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                unit,
                HealthId,
                -50));
            _pipeline.UpdateOnce();

            AttributeAccess.TryRead(
                _entityManager,
                unit,
                HealthId,
                out var damaged);
            Assert.AreEqual(0, damaged.CurrentBits);
            var captured =
                _entityManager.GetBuffer<CapturedAttributeResolvedEvent>(unit, true);
            Assert.AreEqual(1, captured.Length);
            Assert.AreEqual(30, captured[0].Value.OldBits);
            Assert.AreEqual(0, captured[0].Value.NewBits);
        }

        /// <summary>
        ///     验证未开启比例联动时，Max 降低仍会限制 Current。
        /// </summary>
        [Test]
        public void Resource_UnscaledMaxDecrease_ClampsCurrent()
        {
            Assert.IsTrue(AttributeAccess.TrySetModifier(
                _entityManager,
                _unit,
                UnscaledHealthId,
                31,
                AttributeModifierChannel.ExtraAdd,
                -40));

            _pipeline.UpdateOnce();

            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                UnscaledHealthId,
                out var snapshot);
            Assert.AreEqual(60, snapshot.MaxBits);
            Assert.AreEqual(60, snapshot.CurrentBits);
        }

        /// <summary>
        ///     验证旧 Max 为 0 时跳过比例除法，并保持 Current 在新范围内。
        /// </summary>
        [Test]
        public void Resource_ZeroOldMax_SkipsRatioDivision()
        {
            Assert.IsTrue(AttributeAccess.TrySetModifier(
                _entityManager,
                _unit,
                ZeroHealthId,
                32,
                AttributeModifierChannel.ExtraAdd,
                100));

            _pipeline.UpdateOnce();

            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                ZeroHealthId,
                out var snapshot);
            Assert.AreEqual(100, snapshot.MaxBits);
            Assert.AreEqual(0, snapshot.CurrentBits);
        }

        /// <summary>
        ///     验证资源请求会被限制到 0 与 Max 之间。
        /// </summary>
        [Test]
        public void Resource_Request_ClampsToBounds()
        {
            Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                HealthId,
                -150));
            _pipeline.UpdateOnce();
            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                HealthId,
                out var empty);
            Assert.AreEqual(0, empty.CurrentBits);

            Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                HealthId,
                150));
            _pipeline.UpdateOnce();
            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                HealthId,
                out var full);
            Assert.AreEqual(100, full.CurrentBits);
        }

        /// <summary>
        ///     验证数值型和标记型拒绝变化请求。
        /// </summary>
        [Test]
        public void NonResource_Request_IsRejected()
        {
            Assert.IsFalse(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                AttackId,
                1));
            Assert.IsFalse(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                HiddenId,
                1));
        }

        /// <summary>
        ///     验证监听窗口取消的请求不写值，并产生带最终 Tag 快照的取消事件。
        /// </summary>
        [Test]
        public void Resource_CancelledRequest_DoesNotApply()
        {
            _entityManager.AddComponent<CancelAttributeRequests>(_unit);
            var listenerGroup =
                _world.GetExistingSystemManaged<AttributeRequestListenerSystemGroup>();
            listenerGroup.AddSystemToUpdateList(
                _world.GetOrCreateSystem<CancelAttributeRequestsSystem>());
            listenerGroup.SortSystems();

            Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                HealthId,
                -50,
                AttributeTestTags.Attack));

            _pipeline.UpdateOnce();

            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                HealthId,
                out var snapshot);
            Assert.AreEqual(100, snapshot.CurrentBits);
            var captured =
                _entityManager.GetBuffer<CapturedAttributeResolvedEvent>(_unit, true);
            Assert.AreEqual(1, captured.Length);
            var cancelled = captured[0].Value;
            Assert.AreEqual(AttributeResolvedEventKind.RequestCancelled, cancelled.Kind);
            Assert.AreEqual(cancelled.OldBits, cancelled.NewBits);
            Assert.AreEqual(-50, cancelled.DeltaBits);
            Assert.IsTrue(CapturedEventHasTag(_unit, 0, AttributeTestTags.Attack));
            Assert.IsTrue(CapturedEventHasTag(
                _unit,
                0,
                AttributeTestTags.Miss,
                AttributeRequestTagSet.Cancel));
        }

        /// <summary>
        ///     验证合法但限幅后未变化的请求产生 NoChange 事件。
        /// </summary>
        [Test]
        public void Resource_UnchangedRequest_ProducesNoChange()
        {
            Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                HealthId,
                0));

            _pipeline.UpdateOnce();

            var captured =
                _entityManager.GetBuffer<CapturedAttributeResolvedEvent>(_unit, true);
            Assert.AreEqual(1, captured.Length);
            var noChange = captured[0].Value;
            Assert.AreEqual(AttributeResolvedEventKind.RequestNoChange, noChange.Kind);
            Assert.AreEqual(1UL, noChange.RequestId);
            Assert.AreEqual(noChange.OldBits, noChange.NewBits);
            Assert.AreEqual(0, noChange.DeltaBits);
        }

        /// <summary>
        ///     验证监听者写入越界变化量后，请求被拒绝且不会修改资源。
        /// </summary>
        [Test]
        public void Resource_InvalidListenerDelta_ProducesRejected()
        {
            _entityManager.AddComponent<InvalidateAttributeRequests>(_unit);
            var listenerGroup =
                _world.GetExistingSystemManaged<AttributeRequestListenerSystemGroup>();
            listenerGroup.AddSystemToUpdateList(
                _world.GetOrCreateSystem<InvalidateAttributeRequestsSystem>());
            listenerGroup.SortSystems();

            Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                HealthId,
                -1));

            _pipeline.UpdateOnce();

            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                HealthId,
                out var snapshot);
            Assert.AreEqual(100, snapshot.CurrentBits);
            var captured =
                _entityManager.GetBuffer<CapturedAttributeResolvedEvent>(_unit, true);
            Assert.AreEqual(1, captured.Length);
            var rejected = captured[0].Value;
            Assert.AreEqual(AttributeResolvedEventKind.RequestRejected, rejected.Kind);
            Assert.AreEqual(rejected.OldBits, rejected.NewBits);
            Assert.AreEqual(long.MaxValue, rejected.DeltaBits);
        }

        /// <summary>
        ///     验证 miss 监听者写入取消 Tag 后，必定命中监听者可撤消并补写 nomiss。
        /// </summary>
        [Test]
        public void Resource_CancelTags_CanBeClearedByLaterListener()
        {
            _entityManager.AddComponent<NegotiateMissCancel>(_unit);
            _entityManager.AddComponent<NegotiateNoMiss>(_unit);
            var listenerGroup =
                _world.GetExistingSystemManaged<AttributeRequestListenerSystemGroup>();
            listenerGroup.AddSystemToUpdateList(
                _world.GetOrCreateSystem<AddMissCancelTagSystem>());
            listenerGroup.AddSystemToUpdateList(
                _world.GetOrCreateSystem<RemoveMissWriteNoMissSystem>());
            listenerGroup.SortSystems();

            Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                HealthId,
                -10,
                AttributeTestTags.Attack));

            _pipeline.UpdateOnce();

            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                HealthId,
                out var snapshot);
            Assert.AreEqual(90, snapshot.CurrentBits);

            Assert.IsTrue(CapturedEventHasTag(_unit, 0, AttributeTestTags.Attack));
            Assert.IsTrue(CapturedEventHasTag(_unit, 0, AttributeTestTags.NoMiss));
            Assert.IsFalse(CapturedEventHasTag(_unit, 0, AttributeTestTags.Miss));
        }

        /// <summary>
        ///     验证未注册的原因 Tag 不会入队。
        /// </summary>
        [Test]
        public void Resource_UnknownTag_IsRejected()
        {
            Assert.IsFalse(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                HealthId,
                -1,
                TagId.Combine(9, 9)));
        }

        /// <summary>
        ///     验证监听窗口中新提交的请求留在 Pending，下一属性批次才会应用。
        /// </summary>
        [Test]
        public void ListenerSubmittedRequest_AppliesOnNextBatch()
        {
            _entityManager.AddComponentData(_unit, new QueueRequestFromListener());
            var listenerGroup =
                _world.GetExistingSystemManaged<AttributeRequestListenerSystemGroup>();
            listenerGroup.AddSystemToUpdateList(
                _world.GetOrCreateSystem<QueueRequestFromListenerSystem>());
            listenerGroup.SortSystems();

            Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                HealthId,
                -10));

            _pipeline.UpdateOnce();
            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                HealthId,
                out var firstBatch);
            Assert.AreEqual(90, firstBatch.CurrentBits);

            _pipeline.UpdateOnce();
            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                HealthId,
                out var secondBatch);
            Assert.AreEqual(80, secondBatch.CurrentBits);
        }

        /// <summary>
        ///     验证 RequestId 跨批次递增。EventId 只在本批排序后从 1 编号。
        /// </summary>
        [Test]
        public void StableIds_IncrementAcrossBatches()
        {
            Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                HealthId,
                -1));
            var pending =
                _entityManager.GetBuffer<PendingAttributeCurrentValueRequest>(_unit, true);
            Assert.AreEqual(1UL, pending[0].Value.RequestId);

            _pipeline.UpdateOnce();

            Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                HealthId,
                -1));
            pending =
                _entityManager.GetBuffer<PendingAttributeCurrentValueRequest>(_unit, true);
            Assert.AreEqual(2UL, pending[0].Value.RequestId);

            _pipeline.UpdateOnce();

            var captured =
                _entityManager.GetBuffer<CapturedAttributeResolvedEvent>(_unit, true);
            Assert.AreEqual(2, captured.Length);
            Assert.AreEqual(1UL, captured[0].Value.RequestId);
            Assert.AreEqual(1UL, captured[0].Value.EventId);
            Assert.AreEqual(2UL, captured[1].Value.RequestId);
            Assert.AreEqual(1UL, captured[1].Value.EventId);
        }

        /// <summary>
        ///     验证每个单位拥有独立序列，并各自从 1 开始分配 RequestId。
        /// </summary>
        [Test]
        public void StableIds_DifferentUnitsStartFromOne()
        {
            var secondUnit = _entityManager.CreateEntity();
            AttributeAccess.InitializeUnit(_entityManager, secondUnit, _layout);

            Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                HealthId,
                -1));
            Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                secondUnit,
                HealthId,
                -1));

            var firstId = _entityManager
                .GetBuffer<PendingAttributeCurrentValueRequest>(_unit, true)[0]
                .Value.RequestId;
            var secondId = _entityManager
                .GetBuffer<PendingAttributeCurrentValueRequest>(secondUnit, true)[0]
                .Value.RequestId;
            Assert.AreEqual(1UL, firstId);
            Assert.AreEqual(1UL, secondId);
        }

        /// <summary>
        ///     验证请求序列在最大值后回绕到 1，且事件序号按本批从 1 开始。
        /// </summary>
        [Test]
        public void StableIds_WrapFromMaxValueToOne()
        {
            _entityManager.SetComponentData(
                _unit,
                new AttributeRequestEventSequence
                {
                    LastRequestId = ulong.MaxValue
                });

            Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                HealthId,
                0));
            var pending =
                _entityManager.GetBuffer<PendingAttributeCurrentValueRequest>(_unit, true);
            Assert.AreEqual(1UL, pending[0].Value.RequestId);

            _pipeline.UpdateOnce();

            var captured =
                _entityManager.GetBuffer<CapturedAttributeResolvedEvent>(_unit, true);
            Assert.AreEqual(1, captured.Length);
            Assert.AreEqual(1UL, captured[0].Value.EventId);
            Assert.AreNotEqual(0UL, captured[0].Value.RequestId);
        }

        /// <summary>
        ///     验证请求缓冲换序后，Reason Tag 仍跟随 RequestId。
        /// </summary>
        [Test]
        public void StableTags_RequestReorder_DoesNotRebindTags()
        {
            _entityManager.AddComponent<ReverseAttributeRequests>(_unit);
            var listenerGroup =
                _world.GetExistingSystemManaged<AttributeRequestListenerSystemGroup>();
            listenerGroup.AddSystemToUpdateList(
                _world.GetOrCreateSystem<ReverseAttributeRequestsSystem>());
            listenerGroup.SortSystems();

            Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                HealthId,
                -10,
                AttributeTestTags.Attack));
            Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                HealthId,
                -20));

            _pipeline.UpdateOnce();

            var captured =
                _entityManager.GetBuffer<CapturedAttributeResolvedEvent>(_unit, true);
            Assert.AreEqual(1UL, captured[0].Value.RequestId);
            Assert.AreEqual(2UL, captured[1].Value.RequestId);
            Assert.IsTrue(CapturedEventHasTag(_unit, 0, AttributeTestTags.Attack));
            Assert.IsFalse(CapturedEventHasTag(_unit, 1, AttributeTestTags.Attack));
        }

        /// <summary>
        ///     验证事件缓冲换序后，Tag 仍按 EventId 关联到原事件。
        /// </summary>
        [Test]
        public void StableTags_EventReorder_DoesNotRebindTags()
        {
            _entityManager.AddComponent<ReverseAttributeResolvedEvents>(_unit);
            var eventGroup =
                _world.GetExistingSystemManaged<AttributeEventConsumerSystemGroup>();
            eventGroup.AddSystemToUpdateList(
                _world.GetOrCreateSystem<ReverseAttributeResolvedEventsSystem>());
            eventGroup.SortSystems();

            Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                HealthId,
                -10,
                AttributeTestTags.Attack));
            Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                HealthId,
                -20,
                AttributeTestTags.NoMiss));

            _pipeline.UpdateOnce();

            var captured =
                _entityManager.GetBuffer<CapturedAttributeResolvedEvent>(_unit, true);
            Assert.AreEqual(2UL, captured[0].Value.EventId);
            Assert.AreEqual(1UL, captured[1].Value.EventId);
            Assert.IsTrue(CapturedEventHasTag(_unit, 0, AttributeTestTags.NoMiss));
            Assert.IsFalse(CapturedEventHasTag(_unit, 0, AttributeTestTags.Attack));
            Assert.IsTrue(CapturedEventHasTag(_unit, 1, AttributeTestTags.Attack));
            Assert.IsFalse(CapturedEventHasTag(_unit, 1, AttributeTestTags.NoMiss));
        }

        /// <summary>
        ///     验证资源限幅事件记录真实写入值，而不是原始请求量。
        /// </summary>
        [Test]
        public void Resource_ClampedRequest_EventStoresAppliedValues()
        {
            Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                HealthId,
                -150,
                AttributeTestTags.Attack));

            _pipeline.UpdateOnce();

            var captured =
                _entityManager.GetBuffer<CapturedAttributeResolvedEvent>(_unit, true);
            Assert.AreEqual(1, captured.Length);
            var applied = captured[0].Value;
            Assert.AreEqual(AttributeResolvedEventKind.RequestApplied, applied.Kind);
            Assert.AreEqual(1UL, applied.EventId);
            Assert.AreEqual(1UL, applied.RequestId);
            Assert.AreEqual(HealthId, applied.AttributeId);
            Assert.AreEqual(AttributeValueTarget.Current, applied.Target);
            Assert.AreEqual(-150, applied.DeltaBits);
            Assert.AreEqual(100, applied.OldBits);
            Assert.AreEqual(0, applied.NewBits);
            Assert.IsTrue(CapturedEventHasTag(_unit, 0, AttributeTestTags.Attack));
        }

        /// <summary>
        ///     验证提交时的来源稳定编号原样留在结算事件上。
        /// </summary>
        [Test]
        public void Resource_RequestSource_ReachesResolvedEvent()
        {
            const ulong source = 42UL;
            Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                HealthId,
                -10,
                source));

            _pipeline.UpdateOnce();

            var captured =
                _entityManager.GetBuffer<CapturedAttributeResolvedEvent>(_unit, true);
            Assert.AreEqual(1, captured.Length);
            Assert.AreEqual(source, captured[0].Value.SourceStableId);
            Assert.AreEqual(AttributeResolvedEventKind.RequestApplied, captured[0].Value.Kind);
        }

        /// <summary>
        ///     验证消费者能读取事件，且消费窗口结束后生产事件缓冲已经清空。
        /// </summary>
        [Test]
        public void ResolvedEvents_AreConsumedThenCleared()
        {
            Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                HealthId,
                -1));
            _pipeline.UpdateOnce();
            Assert.AreEqual(
                1,
                _entityManager
                    .GetBuffer<CapturedAttributeResolvedEvent>(_unit, true)
                    .Length);
            Assert.AreEqual(
                0,
                _entityManager.GetBuffer<AttributeResolvedEvent>(_unit, true).Length);
        }

        /// <summary>
        ///     验证相同权重时 Buff 实例 ID 更大的重载胜出。
        /// </summary>
        [Test]
        public void Override_SameWeight_HigherBuffIdWins()
        {
            SetAttack(1, AttributeModifierChannel.ExtraOverride, 20, 4);
            SetAttack(2, AttributeModifierChannel.ExtraOverride, 30, 4);

            _pipeline.UpdateOnce();

            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                AttackId,
                out var snapshot);
            Assert.AreEqual(30, snapshot.CurrentBits);
        }

        /// <summary>
        ///     验证事件消费窗口提交的修改器不会重入当前属性批次。
        /// </summary>
        [Test]
        public void EventSubmittedModifier_AppliesOnNextBatch()
        {
            _entityManager.AddComponentData(_unit, new QueueModifierFromEvent());
            var eventGroup =
                _world.GetExistingSystemManaged<AttributeEventConsumerSystemGroup>();
            eventGroup.AddSystemToUpdateList(
                _world.GetOrCreateSystem<QueueModifierFromEventSystem>());
            eventGroup.SortSystems();

            Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                _entityManager,
                _unit,
                HealthId,
                -1));
            _pipeline.UpdateOnce();

            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                AttackId,
                out var firstBatch);
            Assert.AreEqual(10, firstBatch.CurrentBits);

            _pipeline.UpdateOnce();

            AttributeAccess.TryRead(
                _entityManager,
                _unit,
                AttackId,
                out var secondBatch);
            Assert.AreEqual(15, secondBatch.CurrentBits);
        }

        /// <summary>
        ///     验证原因 Tag 数量不受固定容量限制。
        /// </summary>
        [Test]
        public void Resource_ManyReasonTags_AllCopiedToEvent()
        {
            var tags = new NativeArray<TagId>(16, Allocator.Temp);
            try
            {
                for (var index = 0; index < tags.Length; index++) tags[index] = TagId.Combine(1, (uint)(10 + index));

                Assert.IsTrue(AttributeAccess.TryRequestCurrentValueChange(
                    _entityManager,
                    _unit,
                    HealthId,
                    -1,
                    tags));
            }
            finally
            {
                tags.Dispose();
            }

            _pipeline.UpdateOnce();

            for (uint localId = 10; localId < 26; localId++)
                Assert.IsTrue(CapturedEventHasTag(_unit, 0, TagId.Combine(1, localId)));
        }

        /// <summary>
        ///     验证同一个 World 不允许重复创建属性流水线。
        /// </summary>
        [Test]
        public void Pipeline_CreateTwice_Throws()
        {
            Assert.Throws<InvalidOperationException>(
                () => AttributePipeline.Create(_world));
        }

        /// <summary>
        ///     验证释放门面会销毁其系统，并禁止继续推进。
        /// </summary>
        [Test]
        public void Pipeline_Dispose_RemovesSystemsAndStopsUpdates()
        {
            _pipeline.Dispose();

            Assert.IsNull(
                _world.GetExistingSystemManaged<AttributePipelineSystemGroup>());
            Assert.AreEqual(
                default(SystemHandle),
                _world.GetExistingSystem<AttributeInputSealSystem>());
            Assert.Throws<ObjectDisposedException>(() => _pipeline.UpdateOnce());
        }

        private bool CapturedEventHasTag(
            Entity entity,
            int capturedEventIndex,
            TagId tag,
            AttributeRequestTagSet set = AttributeRequestTagSet.Reason)
        {
            var events =
                _entityManager.GetBuffer<CapturedAttributeResolvedEvent>(entity, true);
            var eventId = events[capturedEventIndex].Value.EventId;
            var tags =
                _entityManager.GetBuffer<CapturedAttributeResolvedEventTag>(entity, true);
            for (var index = 0; index < tags.Length; index++)
            {
                var element = tags[index].Value;
                if (element.EventId == eventId
                    && element.Set == set
                    && element.Tag == tag)
                    return true;
            }

            return false;
        }

        private void SetAttack(
            long buffInstanceId,
            AttributeModifierChannel channel,
            long valueBits,
            int weight = 0)
        {
            Assert.IsTrue(AttributeAccess.TrySetModifier(
                _entityManager,
                _unit,
                AttackId,
                buffInstanceId,
                channel,
                valueBits,
                weight));
        }
    }
}