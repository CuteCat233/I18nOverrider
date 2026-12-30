using System;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;

namespace I18nOverrider
{
    /// <summary>Adds the translation-pack order settings to Generic Mod Config Menu, if it's installed.</summary>
    internal sealed class GmcmIntegration
    {
        /*********
        ** Fields
        *********/
        /// <summary>The Generic Mod Config Menu mod ID.</summary>
        private const string ApiId = "spacechase0.GenericModConfigMenu";

        /// <summary>The mod instance.</summary>
        private readonly Mod Mod;

        /// <summary>The mod helper.</summary>
        private readonly IModHelper Helper;

        /// <summary>The mod configuration.</summary>
        private readonly ModConfig Config;

        /// <summary>The translation packs for each target, in default order.</summary>
        private readonly IReadOnlyDictionary<string, IContentPack[]> PacksByTarget;

        /// <summary>Rebuild the translation lookup after the order changes.</summary>
        private readonly Action ApplyOrder;

        /// <summary>The rank the user selected for each candidate, applied when the menu is saved.</summary>
        private readonly Dictionary<string, Dictionary<string, int>> PendingRanks = new(StringComparer.OrdinalIgnoreCase);


        /*********
        ** Public methods
        *********/
        /// <summary>Construct an instance.</summary>
        /// <param name="mod">The mod instance.</param>
        /// <param name="helper">The mod helper.</param>
        /// <param name="config">The mod configuration.</param>
        /// <param name="packsByTarget">The translation packs for each target.</param>
        /// <param name="applyOrder">Rebuild the translation lookup after the order changes.</param>
        public GmcmIntegration(Mod mod, IModHelper helper, ModConfig config, IReadOnlyDictionary<string, IContentPack[]> packsByTarget, Action applyOrder)
        {
            this.Mod = mod;
            this.Helper = helper;
            this.Config = config;
            this.PacksByTarget = packsByTarget;
            this.ApplyOrder = applyOrder;
        }

        /// <summary>Register the config menu if Generic Mod Config Menu is installed.</summary>
        public void Register()
        {
            IGenericModConfigMenuApi? api = this.Helper.ModRegistry.GetApi<IGenericModConfigMenuApi>(ApiId);
            if (api is null)
                return;

            api.Register(this.Mod.ModManifest, this.ResetConfig, this.SaveConfig);

            api.AddParagraph(this.Mod.ModManifest, () => this.Helper.Translation.Get("config.note"));

            foreach (string targetId in this.PacksByTarget.Keys.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                this.AddTarget(api, targetId);

            this.Mod.Monitor.Log("Registered the translation order settings with Generic Mod Config Menu.", LogLevel.Trace);
        }


        /*********
        ** Private methods
        *********/
        /// <summary>Add the order settings for one target.</summary>
        /// <param name="api">The Generic Mod Config Menu API.</param>
        /// <param name="targetId">The target mod's unique ID.</param>
        private void AddTarget(IGenericModConfigMenuApi api, string targetId)
        {
            IReadOnlyList<IContentPack> packs = this.PacksByTarget[targetId];
            IModInfo? targetInfo = this.Helper.ModRegistry.Get(targetId);
            string targetName = targetInfo?.Manifest.Name ?? targetId;

            List<OrderEntry> entries = OrderBuilder.Build(targetId, packs, this.Config, includeDisabled: true);
            string[] ranks = Enumerable.Range(1, entries.Count).Select(p => p.ToString()).ToArray();

            api.AddSectionTitle(this.Mod.ModManifest, () => this.Helper.Translation.Get("config.section.target", new { name = targetName }), () => targetId);

            foreach (IContentPack pack in packs.OrderBy(p => p.Manifest.Name, StringComparer.OrdinalIgnoreCase))
            {
                string packId = pack.Manifest.UniqueID;
                api.AddBoolOption(
                    mod: this.Mod.ModManifest,
                    getValue: () => !this.Config.IsPackDisabled(packId),
                    setValue: value => this.Config.SetPackEnabled(packId, value),
                    name: () => this.Helper.Translation.Get("config.pack.enabled", new { name = pack.Manifest.Name }),
                    tooltip: () => this.Helper.Translation.Get("config.pack.tooltip", new { id = packId }),
                    fieldId: $"enabled:{targetId}:{packId}"
                );
            }

            foreach (OrderEntry entry in entries)
            {
                string candidateId = entry.Id;
                string candidateName = entry.IsSelf ? targetName : entry.Pack!.Manifest.Name;
                string candidateTooltip = entry.IsSelf ? targetId : candidateId;

                api.AddTextOption(
                    mod: this.Mod.ModManifest,
                    getValue: () => this.GetRank(targetId, candidateId).ToString(),
                    setValue: value => this.SetRank(targetId, candidateId, value),
                    name: () => candidateName,
                    tooltip: () => candidateTooltip,
                    allowedValues: ranks,
                    formatAllowedValue: value => this.FormatRank(value, ranks.Length),
                    fieldId: $"order:{targetId}:{candidateId}"
                );
            }
        }

        /// <summary>Get the current candidate order for a target.</summary>
        /// <param name="targetId">The target mod's unique ID.</param>
        private List<string> GetOrder(string targetId)
        {
            return OrderBuilder
                .Build(targetId, this.PacksByTarget[targetId], this.Config, includeDisabled: true)
                .Select(entry => entry.Id)
                .ToList();
        }

        /// <summary>Get the one-based rank for a candidate.</summary>
        /// <param name="targetId">The target mod's unique ID.</param>
        /// <param name="candidateId">The candidate's unique ID.</param>
        private int GetRank(string targetId, string candidateId)
        {
            int index = this.GetOrder(targetId).FindIndex(id => string.Equals(id, candidateId, StringComparison.OrdinalIgnoreCase));
            return index + 1;
        }

        /// <summary>Record the rank the user selected for a candidate, applied when the menu is saved.</summary>
        /// <param name="targetId">The target mod's unique ID.</param>
        /// <param name="candidateId">The candidate's unique ID.</param>
        /// <param name="rawRank">The new one-based rank.</param>
        private void SetRank(string targetId, string candidateId, string rawRank)
        {
            if (!int.TryParse(rawRank, out int rank))
                return;

            if (!this.PendingRanks.TryGetValue(targetId, out Dictionary<string, int>? ranks))
            {
                ranks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                this.PendingRanks[targetId] = ranks;
            }

            ranks[candidateId] = rank;
        }

        /// <summary>Format a rank for display.</summary>
        /// <param name="value">The rank value.</param>
        /// <param name="count">The number of candidates.</param>
        private string FormatRank(string value, int count)
        {
            if (count <= 1)
                return value;

            if (value == "1")
                return this.Helper.Translation.Get("config.rank.highest", new { rank = value });

            if (value == count.ToString())
                return this.Helper.Translation.Get("config.rank.lowest", new { rank = value });

            return value;
        }


        /// <summary>Reset the order settings to their defaults.</summary>
        private void ResetConfig()
        {
            this.PendingRanks.Clear();
            this.Config.Order.Clear();
            this.Config.DisabledPacks = Array.Empty<string>();
            this.ApplyOrder();
        }

        /// <summary>Apply the ranks selected in the menu, then save the configuration to disk.</summary>
        private void SaveConfig()
        {
            this.ApplyPendingRanks();
            this.ApplyOrder();
            this.Helper.WriteConfig(this.Config);
        }

        /// <summary>Apply the pending ranks, breaking ties by unique ID.</summary>
        private void ApplyPendingRanks()
        {
            foreach ((string targetId, Dictionary<string, int> pending) in this.PendingRanks)
            {
                List<string> current = this.GetOrder(targetId);
                string[] ordered = current
                    .Select((id, index) => new
                    {
                        Id = id,
                        Rank = Math.Clamp(pending.TryGetValue(id, out int rank) ? rank : index + 1, 1, current.Count),
                        IsSelf = string.Equals(id, OrderBuilder.SelfId, StringComparison.OrdinalIgnoreCase)
                    })
                    .OrderBy(entry => entry.Rank)
                    .ThenBy(entry => entry.IsSelf) // the target's own text goes last when ranks tie
                    .ThenBy(entry => entry.Id, StringComparer.OrdinalIgnoreCase)
                    .Select(entry => entry.Id)
                    .ToArray();

                this.Config.Order[targetId] = ordered;
            }

            this.PendingRanks.Clear();
        }
    }
}



