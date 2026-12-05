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
    }
}
