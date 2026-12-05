using StardewModdingAPI;

namespace I18nOverrider
{
    /// <summary>One candidate in a target's lookup order.</summary>
    internal sealed class OrderEntry
    {
        /*********
        ** Accessors
        *********/
        /// <summary>The candidate representing the target mod's own text.</summary>
        public static OrderEntry Self { get; } = new(OrderBuilder.SelfId, null);

        /// <summary>The candidate's unique ID, or <see cref="OrderBuilder.SelfId"/> for the target's own text.</summary>
        public string Id { get; }

        /// <summary>The translation pack, or <c>null</c> for the target's own text.</summary>
        public IContentPack? Pack { get; }

        /// <summary>Whether this is the target's own text rather than a translation pack.</summary>
        public bool IsSelf => this.Pack is null;


        /*********
        ** Public methods
        *********/
        /// <summary>Construct an instance.</summary>
        /// <param name="id">The candidate's unique ID.</param>
        /// <param name="pack">The translation pack, or <c>null</c> for the target's own text.</param>
        public OrderEntry(string id, IContentPack? pack)
        {
            this.Id = id;
            this.Pack = pack;
        }
    }
}
