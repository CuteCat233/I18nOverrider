using StardewModdingAPI;

namespace I18nOverrider
{
    /// <summary>Builds the effective lookup order for a target mod.</summary>
    internal static class OrderBuilder
    {
        /*********
        ** Fields
        *********/
        /// <summary>The reserved candidate ID for the target mod's own text.</summary>
        public const string SelfId = "@self";


        /*********
        ** Public methods
        *********/
        /// <summary>Build the lookup order for a target.</summary>
        /// <param name="targetId">The target mod's unique ID.</param>
        /// <param name="packs">The translation packs for the target, in default order.</param>
        /// <param name="config">The mod configuration.</param>
        /// <param name="includeDisabled">Whether to include packs disabled in the config.</param>
        /// <returns>Returns the ordered candidates, highest priority first.</returns>
        public static List<OrderEntry> Build(string targetId, IReadOnlyList<IContentPack> packs, ModConfig config, bool includeDisabled = false)
        {
            List<OrderEntry> entries = new();
            HashSet<string> added = new(StringComparer.OrdinalIgnoreCase);

            // configured candidates first, in the user's order
            if (config.Order.TryGetValue(targetId, out string[]? configured))
            {
                foreach (string rawId in configured ?? Array.Empty<string>())
                {
                    string id = rawId?.Trim() ?? string.Empty;
                    if (id.Length == 0 || !added.Add(id))
                        continue;

                    if (string.Equals(id, SelfId, StringComparison.OrdinalIgnoreCase))
                    {
                        entries.Add(OrderEntry.Self);
                        continue;
                    }

                    IContentPack? pack = packs.FirstOrDefault(p => string.Equals(p.Manifest.UniqueID, id, StringComparison.OrdinalIgnoreCase));
                    if (pack is null)
                    {
                        added.Remove(id);
                        continue;
                    }
                    if (!includeDisabled && config.IsPackDisabled(pack.Manifest.UniqueID))
                    {
                        added.Remove(id);
                        continue;
                    }

                    entries.Add(new OrderEntry(pack.Manifest.UniqueID, pack));
                }
            }

            // then any packs the user didn't list, in the default order
            foreach (IContentPack pack in packs)
            {
                if (!includeDisabled && config.IsPackDisabled(pack.Manifest.UniqueID))
                    continue;

                if (added.Add(pack.Manifest.UniqueID))
                    entries.Add(new OrderEntry(pack.Manifest.UniqueID, pack));
            }

            // the target's own text is the fallback unless the user placed it earlier
            if (added.Add(SelfId))
                entries.Add(OrderEntry.Self);

            return entries;
        }
    }
}
