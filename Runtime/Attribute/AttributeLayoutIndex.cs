using System.Collections.Generic;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     按单位布局记住属性槽位。第一次用到某套布局时才建立，不在开场对全部布局预计算。
    /// </summary>
    static class AttributeLayoutIndex
    {
        static readonly Dictionary<BlobAssetReference<AttributeLayoutBlob>, Table> Tables =
            new Dictionary<BlobAssetReference<AttributeLayoutBlob>, Table>();

        /// <summary>卸下全部布局缓存。布局块释放前调用。</summary>
        public static void Clear()
        {
            Tables.Clear();
        }

        /// <summary>
        ///     按这套布局取属性槽位。这套布局还没有缓存时，用布局里的顺序建一份。
        /// </summary>
        /// <param name="layout">单位身上的属性布局。</param>
        /// <param name="attributeId">属性标识。</param>
        /// <param name="slot">布局下标。</param>
        /// <param name="kind">值类型。</param>
        /// <param name="behavior">行为分类。</param>
        /// <returns>这套布局里有这个属性时为 true。</returns>
        public static bool TryGet(
            BlobAssetReference<AttributeLayoutBlob> layout,
            ulong attributeId,
            out int slot,
            out AttributeValueKind kind,
            out AttributeBehavior behavior)
        {
            var table = TableFor(layout);
            if (table == null)
            {
                slot = -1;
                kind = default;
                behavior = default;
                return false;
            }

            return table.TryGet(attributeId, out slot, out kind, out behavior);
        }

        static Table TableFor(BlobAssetReference<AttributeLayoutBlob> layout)
        {
            if (!layout.IsCreated) return null;

            if (Tables.TryGetValue(layout, out var table)) return table;

            ref var entries = ref layout.Value.Entries;
            table = new Table(entries.Length);
            for (var index = 0; index < entries.Length; index++)
            {
                var definition = entries[index].Definition;
                table.Ids[index] = definition.Id.Value;
                table.Kinds[index] = (byte)definition.ValueKind;
                table.Behaviors[index] = (byte)definition.Behavior;
            }

            Tables.Add(layout, table);
            return table;
        }

        sealed class Table
        {
            public readonly ulong[] Ids;
            public readonly byte[] Kinds;
            public readonly byte[] Behaviors;

            public Table(int length)
            {
                Ids = new ulong[length];
                Kinds = new byte[length];
                Behaviors = new byte[length];
            }

            public bool TryGet(
                ulong attributeId,
                out int slot,
                out AttributeValueKind kind,
                out AttributeBehavior behavior)
            {
                var low = 0;
                var high = Ids.Length - 1;
                while (low <= high)
                {
                    var middle = low + ((high - low) >> 1);
                    var candidate = Ids[middle];
                    if (candidate == attributeId)
                    {
                        slot = middle;
                        kind = (AttributeValueKind)Kinds[middle];
                        behavior = (AttributeBehavior)Behaviors[middle];
                        return true;
                    }

                    if (candidate < attributeId) low = middle + 1;
                    else high = middle - 1;
                }

                slot = -1;
                kind = default;
                behavior = default;
                return false;
            }
        }
    }
}
