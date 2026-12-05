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

            List<OrderEntry> entries = OrderBuilder.Build(targetId, packs, this.Config);
            Dictionary<string, string> names = entries.ToDictionary(
                entry => entry.Id,
                entry => entry.IsSelf ? targetName : entry.Pack!.Manifest.Name,
                StringComparer.OrdinalIgnoreCase
            );
            string[] ranks = Enumerable.Range(1, entries.Count).Select(p => p.ToString()).ToArray();

            api.AddSectionTitle(this.Mod.ModManifest, () => $"目标：{targetName}", () => targetId);

            foreach (OrderEntry entry in entries)
            {
                string candidateId = entry.Id;
                string candidateName = names[candidateId];

                api.AddTextOption(
                    mod: this.Mod.ModManifest,
                    getValue: () => this.GetRank(targetId, candidateId).ToString(),
                    setValue: value => this.SetRank(targetId, candidateId, value),
                    name: () => candidateName,
                    tooltip: () => candidateId,
                    allowedValues: ranks,
                    formatAllowedValue: value => FormatRank(value, ranks.Length),
                    fieldId: $"order:{targetId}:{candidateId}"
                );
            }

            api.AddParagraph(
                this.Mod.ModManifest,
                () => "当前顺序：" + string.Join(" → ", this.GetOrder(targetId).Select(id => GetDisplayName(names, id)))
            );
        }

        /// <summary>Get the current candidate order for a target.</summary>
        /// <param name="targetId">The target mod's unique ID.</param>
        private List<string> GetOrder(string targetId)
        {
            return OrderBuilder
                .Build(targetId, this.PacksByTarget[targetId], this.Config)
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

        /// <summary>Move a candidate to a new rank.</summary>
        /// <param name="targetId">The target mod's unique ID.</param>
        /// <param name="candidateId">The candidate's unique ID.</param>
        /// <param name="rawRank">The new one-based rank.</param>
        private void SetRank(string targetId, string candidateId, string rawRank)
        {
            if (!int.TryParse(rawRank, out int rank))
                return;

            List<string> order = this.GetOrder(targetId);
            int index = order.FindIndex(id => string.Equals(id, candidateId, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
                return;

            order.RemoveAt(index);
            rank = Math.Clamp(rank, 1, order.Count + 1);
            order.Insert(rank - 1, candidateId);

            this.Config.Order[targetId] = order.ToArray();
            this.ApplyOrder();
        }

        /// <summary>Format a rank for display.</summary>
        /// <param name="value">The rank value.</param>
        /// <param name="count">The number of candidates.</param>
        private static string FormatRank(string value, int count)
        {
            if (value == "1")
                return $"{value}（最高）";

            if (value == count.ToString())
                return $"{value}（最低）";

            return value;
        }

        /// <summary>Get the display name for a candidate ID.</summary>
        /// <param name="names">The display names indexed by candidate ID.</param>
        /// <param name="id">The candidate ID.</param>
        private static string GetDisplayName(Dictionary<string, string> names, string id)
        {
            return names.TryGetValue(id, out string? name) ? name : id;
        }

        /// <summary>Reset the order settings to their defaults.</summary>
        private void ResetConfig()
        {
            this.Config.Order.Clear();
            this.ApplyOrder();
        }

        /// <summary>Save the configuration to disk.</summary>
        private void SaveConfig()
        {
            this.Helper.WriteConfig(this.Config);
        }
    }
}
