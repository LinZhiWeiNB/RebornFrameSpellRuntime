using System;
using Google.Protobuf;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     装载时按效果槽记下公式结果的存储类型。0 表示还不知道，执行时沿用读目标快照。
    ///     已知类型的编码是 <see cref="AttributeValueKind" /> 加 1。
    /// </summary>
    static class FormulaResults
    {
        static byte[] _table;
        static int _depth;

        /// <summary>
        ///     按当前属性目录给每条效果槽填写结果类型。没有属性目录时全部留空。
        /// </summary>
        /// <param name="entityManager">目录所在 World。</param>
        /// <param name="effects">与目录效果数组顺序一致的参数消息。</param>
        /// <returns>与效果数组等长的类型表。</returns>
        public static byte[] Build(EntityManager entityManager, IMessage[] effects)
        {
            if (effects == null || effects.Length == 0) return Array.Empty<byte>();

            var kinds = new byte[effects.Length];
            if (!TryGetAttributeCatalog(entityManager, out var catalog)) return kinds;

            for (var index = 0; index < effects.Length; index++)
                kinds[index] = Encode(catalog, effects[index]);

            return kinds;
        }

        /// <summary>这一阶段直接使用已经装载的类型表。</summary>
        /// <param name="entityManager">目录所在 World。</param>
        public static void Begin(EntityManager entityManager)
        {
            _depth++;
            if (_depth != 1) return;

            using var query =
                entityManager.CreateEntityQuery(ComponentType.ReadOnly<BuffRuntimeEffects>());
            if (query.CalculateEntityCount() != 1)
            {
                _table = null;
                return;
            }

            _table = query.GetSingleton<BuffRuntimeEffects>().ResultKinds;
        }

        /// <summary>结束这一阶段。嵌套的开始和结束按层数配对。</summary>
        public static void End()
        {
            if (_depth == 0) return;

            _depth--;
            if (_depth == 0) _table = null;
        }

        /// <summary>取这条效果在装载时记下的结果类型。</summary>
        /// <param name="bindingIndex">目录效果下标。</param>
        /// <param name="kind">存储类型。</param>
        /// <returns>装载时已经确定时为 true。</returns>
        public static bool TryGet(int bindingIndex, out AttributeValueKind kind)
        {
            var table = _table;
            if (table == null || (uint)bindingIndex >= (uint)table.Length)
            {
                kind = default;
                return false;
            }

            var stored = table[bindingIndex];
            if (stored == 0)
            {
                kind = default;
                return false;
            }

            kind = (AttributeValueKind)(stored - 1);
            return true;
        }

        static byte Encode(BlobAssetReference<AttributeCatalogBlob> catalog, IMessage message)
        {
            if (message is ChangeStacksBuffEffectConfig || message is SummonUnitBuffEffectConfig)
                return Integer;

            ulong attribute = 0;
            if (message is RequestCurrentValueBuffEffectConfig current) attribute = current.Attribute;
            else if (message is AddModifierBuffEffectConfig modifier) attribute = modifier.Attribute;
            else return 0;

            if (attribute == 0) return Integer;

            if (!AttributeCatalog.TryFindDefinition(catalog, new AttributeId(attribute), out var definition)
                || definition.ValueKind == AttributeValueKind.None)
                return 0;

            return (byte)(definition.ValueKind + 1);
        }

        const byte Integer = (byte)AttributeValueKind.Int64 + 1;

        static bool TryGetAttributeCatalog(
            EntityManager entityManager,
            out BlobAssetReference<AttributeCatalogBlob> catalog)
        {
            using var query =
                entityManager.CreateEntityQuery(ComponentType.ReadOnly<AttributeCatalogReference>());
            if (query.CalculateEntityCount() != 1)
            {
                catalog = default;
                return false;
            }

            catalog = query.GetSingleton<AttributeCatalogReference>().Value;
            return catalog.IsCreated;
        }
    }
}
