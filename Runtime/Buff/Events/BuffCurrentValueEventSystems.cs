using FixedMathSharp;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>当前值写回之前，让订阅改这次变化量。</summary>
    [DisableAutoCreation]
    [UpdateInGroup(typeof(AttributeRequestListenerSystemGroup))]
    public partial struct BuffCurrentValueChangingSystem : ISystem
    {
        /// <inheritdoc />
        public void OnUpdate(ref SystemState state)
        {
            var entityManager = state.EntityManager;
            foreach (var (stableId, layoutReference, values, requests) in SystemAPI.Query<
                         RefRO<SpellStableId>,
                         RefRO<AttributeLayoutReference>,
                         DynamicBuffer<AttributeValueSlot>,
                         DynamicBuffer<AttributeCurrentValueRequest>>())
            {
                if (requests.Length == 0 || !layoutReference.ValueRO.Value.IsCreated) continue;

                ref var layout = ref layoutReference.ValueRO.Value.Value;
                var pending = requests;
                for (var index = 0; index < pending.Length; index++)
                {
                    var request = pending[index];
                    var slot = request.Slot;
                    if ((uint)slot >= (uint)values.Length || (uint)slot >= (uint)layout.Entries.Length)
                        continue;

                    var definition = layout.Entries[slot].Definition;
                    if (definition.Id != request.AttributeId
                        || definition.Behavior != AttributeBehavior.Resource)
                        continue;

                    var kind = definition.ValueKind;
                    var numbers = new long[4];
                    numbers[CurrentValueChangingEvent.Attribute] = unchecked((long)request.AttributeId.Value);
                    numbers[CurrentValueChangingEvent.Current] = Raw(values[slot].CurrentBits, kind);
                    numbers[CurrentValueChangingEvent.Delta] = Raw(request.DeltaBits, kind);
                    numbers[CurrentValueChangingEvent.Source] = unchecked((long)request.SourceStableId);
                    BuffEventAccess.Fire(
                        entityManager,
                        LibraryBuff.CurrentValueChangingEvent,
                        0,
                        stableId.ValueRO.Value,
                        numbers);
                    request.DeltaBits = Unraw(numbers[CurrentValueChangingEvent.Delta], kind);
                    pending[index] = request;
                }
            }
        }

        static long Raw(long bits, AttributeValueKind kind)
        {
            if (kind == AttributeValueKind.Fixed64) return bits;

            if (kind == AttributeValueKind.Bool)
                return bits == 0 ? Fixed64.Zero.m_rawValue : Fixed64.One.m_rawValue;

            return ((Fixed64)bits).m_rawValue;
        }

        static long Unraw(long raw, AttributeValueKind kind)
        {
            if (kind == AttributeValueKind.Fixed64) return raw;

            if (kind == AttributeValueKind.Bool) return Fixed64.FromRaw(raw).m_rawValue > 0 ? 1 : 0;

            return (long)Fixed64.FromRaw(raw);
        }
    }

    /// <summary>当前值写回之后，把结果放进事件队列。</summary>
    [DisableAutoCreation]
    [UpdateInGroup(typeof(AttributeEventConsumerSystemGroup))]
    public partial struct BuffCurrentValueChangedSystem : ISystem
    {
        /// <inheritdoc />
        public void OnUpdate(ref SystemState state)
        {
            var entityManager = state.EntityManager;
            foreach (var (stableId, events) in SystemAPI.Query<
                         RefRO<SpellStableId>,
                         DynamicBuffer<AttributeResolvedEvent>>())
            {
                for (var index = 0; index < events.Length; index++)
                {
                    var evt = events[index];
                    if (evt.Kind != AttributeResolvedEventKind.RequestApplied
                        || evt.Target != AttributeValueTarget.Current)
                        continue;

                    var kind = evt.ValueKind;
                    var numbers = new long[5];
                    numbers[CurrentValueChangedEvent.Attribute] = unchecked((long)evt.AttributeId.Value);
                    numbers[CurrentValueChangedEvent.Before] = Raw(evt.OldBits, kind);
                    numbers[CurrentValueChangedEvent.After] = Raw(evt.NewBits, kind);
                    numbers[CurrentValueChangedEvent.Delta] = Raw(evt.DeltaBits, kind);
                    numbers[CurrentValueChangedEvent.Source] = unchecked((long)evt.SourceStableId);
                    BuffEventAccess.Fire(
                        entityManager,
                        LibraryBuff.CurrentValueChangedEvent,
                        0,
                        stableId.ValueRO.Value,
                        numbers);
                }
            }
        }

        static long Raw(long bits, AttributeValueKind kind)
        {
            if (kind == AttributeValueKind.Fixed64) return bits;

            if (kind == AttributeValueKind.Bool)
                return bits == 0 ? Fixed64.Zero.m_rawValue : Fixed64.One.m_rawValue;

            return ((Fixed64)bits).m_rawValue;
        }
    }
}
