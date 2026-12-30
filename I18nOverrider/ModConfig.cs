namespace I18nOverrider
{
    /// <summary>The mod configuration.</summary>
    internal sealed class ModConfig
    {
        /*********
        ** Accessors
        *********/
        /// <summary>
        /// The preferred candidate order for each target mod, as unique IDs from highest to lowest priority.
        /// Use <see cref="OrderBuilder.SelfId"/> for the target mod's own text.
        /// </summary>
        public Dictionary<string, string[]> Order { get; set; } = new();

        /// <summary>The translation packs which are temporarily disabled by their unique ID.</summary>
        public string[] DisabledPacks { get; set; } = Array.Empty<string>();


        /*********
        ** Public methods
        *********/
        /// <summary>Get whether a translation pack is disabled.</summary>
        /// <param name="packId">The translation pack's unique ID.</param>
        public bool IsPackDisabled(string? packId)
        {
            if (string.IsNullOrWhiteSpace(packId))
                return false;

            string id = packId.Trim();
            return (this.DisabledPacks ?? Array.Empty<string>()).Any(pack => string.Equals(pack, id, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Enable or disable a translation pack.</summary>
        /// <param name="packId">The translation pack's unique ID.</param>
        /// <param name="enabled">Whether the pack should be enabled.</param>
        public void SetPackEnabled(string? packId, bool enabled)
        {
            if (string.IsNullOrWhiteSpace(packId))
                return;

            string id = packId.Trim();
            HashSet<string> disabled = new(this.DisabledPacks ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);

            if (enabled)
                disabled.Remove(id);
            else
                disabled.Add(id);

            this.DisabledPacks = disabled.ToArray();
        }
    }
}
