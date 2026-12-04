using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>
    ///     单位到属性布局的字典。单位出生时写入，卸下运行时组件时删除。
    ///     同一场战斗里按实体序号和版本查找，不再每次读布局组件。
    /// </summary>
    static class UnitLayoutIndex
    {
        static ulong _world;
        static readonly Dictionary<long, BlobAssetReference<AttributeLayoutBlob>> Units = new();

        /// <summary>卸下全部记录。布局块释放前调用。</summary>
        public static void Clear()
        {
            Units.Clear();
            _world = 0;
        }

        /// <summary>记下这个单位使用的布局。</summary>
        public static void Remember(
            EntityManager entityManager,
            Entity entity,
            BlobAssetReference<AttributeLayoutBlob> layout)
        {
            var world = entityManager.World.SequenceNumber;
            if (world != _world)
            {
                Units.Clear();
                _world = world;
            }

            Units[Key(entity)] = layout;
        }

        /// <summary>这个单位不再使用布局。</summary>
        public static void Forget(EntityManager entityManager, Entity entity)
        {
            if (entityManager.World.SequenceNumber != _world) return;

            Units.Remove(Key(entity));
        }

        /// <summary>这一批单位不再使用布局。</summary>
        public static void Forget(EntityManager entityManager, NativeArray<Entity> entities)
        {
            if (entityManager.World.SequenceNumber != _world) return;

            for (var index = 0; index < entities.Length; index++)
                Units.Remove(Key(entities[index]));
        }

        /// <summary>取这个单位出生时记下的布局。</summary>
        public static bool TryGet(
            EntityManager entityManager,
            Entity entity,
            out BlobAssetReference<AttributeLayoutBlob> layout)
        {
            if (entityManager.World.SequenceNumber != _world)
            {
                layout = default;
                return false;
            }

            return Units.TryGetValue(Key(entity), out layout);
        }

        static long Key(Entity entity)
        {
            return ((long)entity.Index << 32) | (uint)entity.Version;
        }
    }
}
