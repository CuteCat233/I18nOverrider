using System;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;

namespace I18nOverrider
{
    /// <summary>Provides the console audit command for translation overrides.</summary>
    internal static class AuditCommand
    {
        /*********
        ** Fields
        *********/
        /// <summary>The maximum number of key details written to the log per target.</summary>
        private const int MaxDetailLines = 100;


        /*********
        ** Public methods
        *********/
        /// <summary>Register the console command.</summary>
        /// <param name="helper">The mod helper.</param>
        /// <param name="monitor">The mod monitor.</param>
        /// <param name="getPacksByTarget">Get the current packs by target.</param>
        /// <param name="getConfig">Get the current configuration.</param>
        public static void Register(IModHelper helper, IMonitor monitor, Func<IReadOnlyDictionary<string, IContentPack[]>> getPacksByTarget, Func<ModConfig> getConfig)
        {
            helper.ConsoleCommands.Add(
                "i18noverrider",
                "Audit translation overrides.\n\nUsage: i18noverrider audit [target mod ID]",
                (command, args) => Run(helper, monitor, getPacksByTarget(), getConfig(), args)
            );
        }

        /// <summary>Run the command.</summary>
        /// <param name="helper">The mod helper.</param>
        /// <param name="monitor">The mod monitor.</param>
        /// <param name="packsByTarget">The current packs by target.</param>
        /// <param name="config">The current configuration.</param>
        /// <param name="args">The console arguments.</param>
        public static void Run(IModHelper helper, IMonitor monitor, IReadOnlyDictionary<string, IContentPack[]> packsByTarget, ModConfig config, string[] args)
        {
            if (args.Length == 0 || !string.Equals(args[0], "audit", StringComparison.OrdinalIgnoreCase))
            {
                monitor.Log("Usage: i18noverrider audit [target mod ID]", LogLevel.Info);
                return;
            }

            string? targetId = args.Length > 1 && !string.IsNullOrWhiteSpace(args[1]) ? args[1].Trim() : null;
            if (targetId is not null)
            {
                if (!packsByTarget.TryGetValue(targetId, out IContentPack[]? packs))
                {
                    monitor.Log($"No translation packs target '{targetId}'.", LogLevel.Warn);
                    return;
                }

                AuditTarget(helper, monitor, targetId, packs, config);
                return;
            }

            IContentPack[][] allPacks = packsByTarget.Values.ToArray();
            if (allPacks.Length == 0)
            {
                monitor.Log("No translation packs are registered.", LogLevel.Info);
                return;
            }

            foreach (string id in packsByTarget.Keys.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                AuditTarget(helper, monitor, id, packsByTarget[id], config);
        }


        /*********
        ** Private methods
        *********/
        /// <summary>Audit one target mod.</summary>
        /// <param name="helper">The mod helper.</param>
        /// <param name="monitor">The mod monitor.</param>
        /// <param name="targetId">The target mod's unique ID.</param>
        /// <param name="packs">The packs targeting it.</param>
        /// <param name="config">The configuration.</param>
        private static void AuditTarget(IModHelper helper, IMonitor monitor, string targetId, IContentPack[] packs, ModConfig config)
        {
            if (!TranslationPatch.TryGetHelper(targetId, out ITranslationHelper targetHelper))
            {
                monitor.Log(
                    $"Audit skipped for '{targetId}': the target hasn't requested a translation yet. Open a screen that uses its text, then run the command again.",
                    LogLevel.Warn
                );
                return;
            }

            string targetName = helper.ModRegistry.Get(targetId)?.Manifest.Name ?? targetId;
            List<OrderEntry> entries = OrderBuilder.Build(targetId, packs, config);
            List<IContentPack> activePacks = entries.Where(entry => entry.Pack is not null).Select(entry => entry.Pack!).ToList();
            List<IContentPack> disabledPacks = packs.Where(pack => config.IsPackDisabled(pack.Manifest.UniqueID)).ToList();

            string[] ownKeys;
            Dictionary<string, Translation> ownTranslations;
            string[] effectiveKeys;
            Dictionary<string, Translation> effectiveTranslations;
            try
            {
                ownKeys = TranslationPatch.RunWithoutOverrides(() => targetHelper.GetKeys().ToArray());
                ownTranslations = TranslationPatch.RunWithoutOverrides(() => targetHelper.GetTranslations().ToDictionary(p => p.Key, p => p, StringComparer.OrdinalIgnoreCase));
                effectiveKeys = targetHelper.GetKeys().ToArray();
                effectiveTranslations = targetHelper.GetTranslations().ToDictionary(p => p.Key, p => p, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                monitor.Log($"Audit failed for '{targetId}': {ex.Message}", LogLevel.Error);
                return;
            }

            HashSet<string> ownKeySet = new(ownKeys, StringComparer.OrdinalIgnoreCase);
            Dictionary<IContentPack, Dictionary<string, Translation>> packTranslations = new();
            Dictionary<IContentPack, string[]> packKeys = new();
            foreach (IContentPack pack in activePacks)
            {
                try
                {
                    packKeys[pack] = TranslationPatch.RunWithoutOverrides(() => pack.Translation.GetKeys().ToArray());
                    packTranslations[pack] = TranslationPatch.RunWithoutOverrides(() => pack.Translation.GetTranslations().ToDictionary(p => p.Key, p => p, StringComparer.OrdinalIgnoreCase));
                }
                catch (Exception ex)
                {
                    monitor.Log($"Audit couldn't read pack '{pack.Manifest.UniqueID}': {ex.Message}", LogLevel.Error);
                }
            }

            List<string> packOnlyKeys = effectiveKeys.Where(key => !ownKeySet.Contains(key)).ToList();
            List<string> notCoveredKeys = ownKeys.Where(key => !activePacks.Any(pack => HasValue(pack, key, packTranslations))).ToList();
            List<string> conflictKeys = effectiveKeys.Where(key => activePacks.Count(pack => HasValue(pack, key, packTranslations)) > 1).ToList();
            List<string> emptyKeys = packKeys
                .SelectMany(pair => pair.Value.Where(key =>
                    !packTranslations.TryGetValue(pair.Key, out Dictionary<string, Translation>? values)
                    || !values.TryGetValue(key, out Translation? translation)
                    || !translation.HasValue()
                ))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            monitor.Log($"Audit for target '{targetId}' ({targetName}), locale '{targetHelper.Locale}'.", LogLevel.Info);
            monitor.Log($"  Active order: {FormatPacks(activePacks)}; disabled: {FormatPacks(disabledPacks)}.", LogLevel.Info);
            monitor.Log($"  Target keys: {ownKeys.Length}; effective keys: {effectiveKeys.Length}; pack-only keys: {packOnlyKeys.Count}; not covered by any active pack: {notCoveredKeys.Count}; conflicts: {conflictKeys.Count}; empty pack values: {emptyKeys.Count}.", LogLevel.Info);

            WriteLimited(monitor, "Not covered", notCoveredKeys);
            WriteLimited(monitor, "Conflicts", conflictKeys);
            WriteLimited(monitor, "Empty pack values", emptyKeys);

            int shown = 0;
            foreach (string key in effectiveKeys)
            {
                if (shown >= MaxDetailLines)
                {
                    monitor.Log($"  ... and {effectiveKeys.Length - shown} more key(s).", LogLevel.Info);
                    break;
                }

                string source = TranslationPatch.GetSource(targetHelper, key) ?? "unknown";
                string value = effectiveTranslations.TryGetValue(key, out Translation? translation) ? translation.ToString() ?? string.Empty : "<missing>";
                monitor.Log($"  {key} <- {source}: {Truncate(value, 120)}", LogLevel.Info);
                shown++;
            }
        }

        /// <summary>Get whether a pack provides a non-empty value for a key.</summary>
        /// <param name="pack">The pack.</param>
        /// <param name="key">The translation key.</param>
        /// <param name="translations">The materialized pack translations.</param>
        private static bool HasValue(IContentPack pack, string key, Dictionary<IContentPack, Dictionary<string, Translation>> translations)
        {
            return translations.TryGetValue(pack, out Dictionary<string, Translation>? values)
                && values.TryGetValue(key, out Translation? translation)
                && translation.HasValue();
        }

        /// <summary>Format a pack list for logs.</summary>
        /// <param name="packs">The packs.</param>
        private static string FormatPacks(IEnumerable<IContentPack> packs)
        {
            string text = string.Join(", ", packs.Select(pack => pack.Manifest.UniqueID));
            return text.Length > 0 ? text : "none";
        }

        /// <summary>Write a limited list to the log.</summary>
        /// <param name="monitor">The monitor.</param>
        /// <param name="label">The list label.</param>
        /// <param name="keys">The keys to write.</param>
        private static void WriteLimited(IMonitor monitor, string label, IReadOnlyList<string> keys)
        {
            if (keys.Count == 0)
                return;

            const int max = 50;
            string text = string.Join(", ", keys.Take(max));
            if (keys.Count > max)
                text += $", ... (+{keys.Count - max})";

            monitor.Log($"  {label}: {text}.", LogLevel.Info);
        }

        /// <summary>Truncate a string for logging.</summary>
        /// <param name="value">The value to truncate.</param>
        /// <param name="maxLength">The maximum length.</param>
        private static string Truncate(string value, int maxLength)
        {
            return value.Length <= maxLength ? value : value[..maxLength] + "...";
        }
    }
}
