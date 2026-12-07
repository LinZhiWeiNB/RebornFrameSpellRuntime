using Unity.Entities;

namespace RebornFrame.Spell
{
    /// <summary>按和 Buff 相同的时钟步进主动法术冷却。</summary>
    public static class SpellCooldownClock
    {
        /// <summary>
        ///     给这个单位上监听本次时钟的冷却减步。没有时钟的冷却不在这里动。
        /// </summary>
        /// <param name="entityManager">单位所在 World。</param>
        /// <param name="entity">单位实体。</param>
        /// <param name="tags">标签目录。</param>
        /// <param name="stepped">这次走动的时钟 Tag。</param>
        /// <param name="steps">前进步数。</param>
        public static void Advance(
            EntityManager entityManager,
            Entity entity,
            BlobAssetReference<TagCatalogBlob> tags,
            TagId stepped,
            int steps)
        {
            if (steps < 1 || !entityManager.HasBuffer<SpellCooldownElement>(entity)) return;

            var cooldowns = entityManager.GetBuffer<SpellCooldownElement>(entity);
            for (var index = cooldowns.Length - 1; index >= 0; index--)
            {
                var cooldown = cooldowns[index];
                if (cooldown.ClockTag.Value == 0) continue;

                var mode = cooldown.Match == TagMatch.None ? TagMatch.Downward : cooldown.Match;
                if (!TagCatalog.Matches(tags, stepped, cooldown.ClockTag, mode)) continue;

                if (cooldown.RemainFrames <= steps)
                {
                    cooldowns.RemoveAt(index);
                    continue;
                }

                cooldown.RemainFrames -= steps;
                cooldowns[index] = cooldown;
            }
        }
    }
}
