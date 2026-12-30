using System.Reflection;
using HarmonyLib;
using StardewModdingAPI;
using StardewModdingAPI.Events;

namespace I18nOverrider
{
    /// <summary>模组入口点</summary>
    public class ModEntry : Mod
    {
        /*********
        ** Fields
        *********/
        /// <summary>SMAPI's internal translation helper type.</summary>
        private const string TranslationHelperTypeName = "StardewModdingAPI.Framework.ModHelpers.TranslationHelper";

        /// <summary>The Harmony instance used for the translation patches.</summary>
        private Harmony? _harmony;

        /// <summary>The mod helper.</summary>
        private IModHelper? _helper;

        /// <summary>The mod configuration.</summary>
        private ModConfig _config = new();

        /// <summary>The translation packs for each target, in default order.</summary>
        private Dictionary<string, IContentPack[]> _packsByTarget = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The unique IDs of the loader's own translation packs.</summary>
        private HashSet<string> _ownedPackIds = new(StringComparer.OrdinalIgnoreCase);


        /*********
        ** Public methods
        *********/
        /// <summary>模组的入口点，在首次加载模组后自动调用</summary>
        /// <param name="helper">对象 helper 提供用于编写模组的简化接口</param>
        public override void Entry(IModHelper helper)
        {
            _helper = helper;
            _config = this.LoadConfig(helper);
            AuditCommand.Register(helper, Monitor, () => _packsByTarget, () => _config);

            bool hasTargets = this.LoadTranslationPacks(helper);
            if (!hasTargets)
            {
                Monitor.Log("No usable translation packs were found; translation overrides are disabled.", LogLevel.Warn);
                return;
            }

            if (!this.TryInstallPatch())
                return;

            helper.Events.GameLoop.GameLaunched += this.OnGameLaunched;
        }

        /// <summary>Release the Harmony patches when the game exits.</summary>
        /// <param name="disposing">Whether the instance is being disposed explicitly.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && _harmony is not null)
            {
                try
                {
                    _harmony.UnpatchAll(_harmony.Id);
                }
                catch (Exception ex)
                {
                    Monitor?.Log($"Failed to remove the translation override patches. Technical details: {ex.Message}", LogLevel.Warn);
                }

                _harmony = null;
            }

            base.Dispose(disposing);
        }


        /*********
        ** Private methods
        *********/
        /// <summary>Register the config menu once all mods are loaded.</summary>
        private void OnGameLaunched(object? sender, GameLaunchedEventArgs e)
        {
            if (_helper is null)
                return;

            try
            {
                new GmcmIntegration(this, _helper, _config, _packsByTarget, this.ApplyOrder).Register();
            }
            catch (Exception ex)
            {
                Monitor.Log($"Couldn't register the config menu; the mod will keep working without it. Technical details: {ex}", LogLevel.Warn);
            }
        }

        /// <summary>Read the mod configuration, normalizing the order keys.</summary>
        /// <param name="helper">The mod helper.</param>
        private ModConfig LoadConfig(IModHelper helper)
        {
            ModConfig? config = null;
            try
            {
                config = helper.ReadConfig<ModConfig>();
            }
            catch (Exception ex)
            {
                Monitor.Log($"Couldn't read config.json; using the default order. Technical details: {ex.Message}", LogLevel.Warn);
            }

            config ??= new ModConfig();
            config.Order ??= new Dictionary<string, string[]>();
            config.DisabledPacks ??= Array.Empty<string>();

            Dictionary<string, string[]> normalized = new(StringComparer.OrdinalIgnoreCase);
            foreach ((string targetId, string[] order) in config.Order)
            {
                if (!string.IsNullOrWhiteSpace(targetId))
                    normalized[targetId.Trim()] = order ?? Array.Empty<string>();
            }

            config.Order = normalized;
            config.DisabledPacks = config.DisabledPacks
                .Where(packId => !string.IsNullOrWhiteSpace(packId))
                .Select(packId => packId.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            return config;
        }

        /// <summary>Discover the loader's translation packs and build the target map.</summary>
        /// <param name="helper">The mod helper.</param>
        /// <returns>Returns whether at least one usable target was found.</returns>
        private bool LoadTranslationPacks(IModHelper helper)
        {
            IContentPack[] packs;
            try
            {
                packs = helper.ContentPacks.GetOwned().ToArray();
            }
            catch (Exception ex)
            {
                Monitor.Log($"Failed to discover the loader's content packs. Technical details: {ex}", LogLevel.Error);
                TranslationPatch.Configure(Monitor, new Dictionary<string, IContentPack?[]>(), Array.Empty<string>());
                return false;
            }

            // collect the loader's pack IDs before reading targets, so packs targeting other packs can be skipped
            HashSet<string> ownedPackIds = new(StringComparer.OrdinalIgnoreCase);
            foreach (IContentPack pack in packs)
            {
                string? packId = pack.Manifest.UniqueID;
                if (!string.IsNullOrWhiteSpace(packId))
                    ownedPackIds.Add(packId.Trim());
            }

            Dictionary<string, List<IContentPack>> packsByTarget = new(StringComparer.OrdinalIgnoreCase);
            int skipped = 0;

            foreach (IContentPack pack in packs)
            {
                string? targetId = this.GetTargetModId(pack);
                if (targetId is null)
                {
                    skipped++;
                    continue;
                }

                // another I18n translation pack never requests its own translations; skip it to avoid recursion
                if (ownedPackIds.Contains(targetId))
                {
                    if (string.Equals(targetId, pack.Manifest.UniqueID, StringComparison.OrdinalIgnoreCase))
                        Monitor.Log($"Translation pack '{pack.Manifest.UniqueID}' targets itself; ignoring it.", LogLevel.Warn);
                    else
                        Monitor.Log($"Translation pack '{pack.Manifest.UniqueID}' targets another I18n translation pack '{targetId}'; ignoring it.", LogLevel.Warn);

                    skipped++;
                    continue;
                }

                IModInfo? targetInfo = helper.ModRegistry.Get(targetId);
                if (targetInfo is null)
                {
                    Monitor.Log($"Translation pack '{pack.Manifest.UniqueID}' targets '{targetId}', but that mod isn't loaded. The pack is ignored.", LogLevel.Warn);
                    skipped++;
                    continue;
                }

                // the loader itself is a valid target for translating its own config menu
                if (string.Equals(targetId, ModManifest.UniqueID, StringComparison.OrdinalIgnoreCase))
                    Monitor.Log($"Translation pack '{pack.Manifest.UniqueID}' targets the loader itself; it can override I18n Overrider's own UI text.", LogLevel.Info);

                // content pack targets are supported: Content Patcher resolves a pack's {{i18n}} tokens
                // through that pack's own translation helper, so the same postfix can override them
                else if (targetInfo.IsContentPack)
                    Monitor.Log($"Translation pack '{pack.Manifest.UniqueID}' targets content pack '{targetId}'. Only text the pack loads through {{i18n}} can be overridden.", LogLevel.Trace);

                if (!packsByTarget.TryGetValue(targetId, out List<IContentPack>? targetPacks))
                {
                    targetPacks = new List<IContentPack>();
                    packsByTarget[targetId] = targetPacks;
                }

                targetPacks.Add(pack);
            }

            // sort each target's packs by unique ID as the default order
            this._ownedPackIds = ownedPackIds;
            this._packsByTarget = new Dictionary<string, IContentPack[]>(StringComparer.OrdinalIgnoreCase);
            foreach ((string targetId, List<IContentPack> targetPacks) in packsByTarget)
            {
                targetPacks.Sort((left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.Manifest.UniqueID, right.Manifest.UniqueID));
                this._packsByTarget[targetId] = targetPacks.ToArray();

                if (targetPacks.Count > 1)
                {
                    string order = string.Join(", ", targetPacks.Select(pack => pack.Manifest.UniqueID));
                    Monitor.Log($"Multiple translation packs target '{targetId}'. Default precedence: {order}. The first pack with a value wins.", LogLevel.Info);
                }
            }

            this.ApplyOrder();

            Monitor.Log($"Discovered {packs.Length} owned content pack(s); {this._packsByTarget.Count} target mod(s) have overrides; {skipped} pack(s) skipped.", LogLevel.Info);
            return this._packsByTarget.Count > 0;
        }

        /// <summary>Rebuild the lookup order (packs and the target's own text) from the configuration.</summary>
        private void ApplyOrder()
        {
            Dictionary<string, IContentPack?[]> entriesByTarget = new(StringComparer.OrdinalIgnoreCase);
            foreach ((string targetId, IContentPack[] packs) in _packsByTarget)
            {
                List<OrderEntry> entries = OrderBuilder.Build(targetId, packs, _config);
                entriesByTarget[targetId] = entries.Select(entry => entry.Pack).ToArray();

                string order = string.Join(" → ", entries.Select(entry => entry.IsSelf ? OrderBuilder.SelfId : entry.Id));
                Monitor.Log($"Lookup order for '{targetId}': {order}.", LogLevel.Trace);
            }

            TranslationPatch.Configure(Monitor, entriesByTarget, _ownedPackIds);
        }

        /// <summary>Read a translation pack's target mod ID.</summary>
        /// <param name="pack">The translation pack.</param>
        /// <returns>Returns the target mod ID, or <c>null</c> if the pack is invalid.</returns>
        private string? GetTargetModId(IContentPack pack)
        {
            ManifestModel? manifest;
            try
            {
                manifest = pack.ReadJsonFile<ManifestModel>("manifest.json");
            }
            catch (Exception ex)
            {
                Monitor.Log($"Can't read the manifest for content pack '{pack.Manifest.UniqueID}'. Technical details: {ex.Message}", LogLevel.Error);
                return null;
            }

            string? targetId = manifest?.Custom?.I18nOverrider?.TargetModID;
            if (string.IsNullOrWhiteSpace(targetId))
            {
                Monitor.Log($"Content pack '{pack.Manifest.UniqueID}' doesn't declare Custom.I18nOverrider.TargetModID; ignoring it.", LogLevel.Warn);
                return null;
            }

            targetId = targetId.Trim();
            if (targetId.Contains(',') || targetId.Contains(';'))
            {
                Monitor.Log($"Content pack '{pack.Manifest.UniqueID}' declares more than one target mod ID ('{targetId}'). Only a single target is supported; ignoring it.", LogLevel.Warn);
                return null;
            }

            return targetId;
        }

        /// <summary>Install the Harmony postfixes on SMAPI's translation helper.</summary>
        /// <returns>Returns whether the patches were installed.</returns>
        private bool TryInstallPatch()
        {
            try
            {
                Type? helperType = typeof(Mod).Assembly.GetType(TranslationHelperTypeName, throwOnError: false);
                if (helperType is null)
                {
                    Monitor.Log($"Couldn't find SMAPI's translation helper type '{TranslationHelperTypeName}'; translation overrides are disabled.", LogLevel.Error);
                    return false;
                }

                MethodInfo? getMethod = helperType.GetMethod("Get", BindingFlags.Public | BindingFlags.Instance, binder: null, types: new[] { typeof(string) }, modifiers: null);
                MethodInfo? getTokensMethod = helperType.GetMethod("Get", BindingFlags.Public | BindingFlags.Instance, binder: null, types: new[] { typeof(string), typeof(object) }, modifiers: null);
                MethodInfo? containsKeyMethod = helperType.GetMethod("ContainsKey", BindingFlags.Public | BindingFlags.Instance, binder: null, types: new[] { typeof(string) }, modifiers: null);
                MethodInfo? getKeysMethod = helperType.GetMethod("GetKeys", BindingFlags.Public | BindingFlags.Instance, binder: null, types: Type.EmptyTypes, modifiers: null);
                MethodInfo? getTranslationsMethod = helperType.GetMethod("GetTranslations", BindingFlags.Public | BindingFlags.Instance, binder: null, types: Type.EmptyTypes, modifiers: null);
                MethodInfo? getInAllLocalesMethod = helperType.GetMethod("GetInAllLocales", BindingFlags.Public | BindingFlags.Instance, binder: null, types: new[] { typeof(string), typeof(bool) }, modifiers: null);
                if (getMethod is null || getTokensMethod is null || containsKeyMethod is null || getKeysMethod is null || getTranslationsMethod is null || getInAllLocalesMethod is null)
                {
                    Monitor.Log("Couldn't find all required TranslationHelper methods (Get overloads, ContainsKey, GetKeys, GetTranslations, GetInAllLocales); translation overrides are disabled.", LogLevel.Error);
                    return false;
                }

                HarmonyMethod postfix = CreatePatchMethod(nameof(TranslationPatch.Postfix));
                HarmonyMethod postfixWithTokens = CreatePatchMethod(nameof(TranslationPatch.PostfixWithTokens));
                HarmonyMethod containsKeyPostfix = CreatePatchMethod(nameof(TranslationPatch.ContainsKeyPostfix));
                HarmonyMethod getKeysPostfix = CreatePatchMethod(nameof(TranslationPatch.GetKeysPostfix));
                HarmonyMethod getTranslationsPostfix = CreatePatchMethod(nameof(TranslationPatch.GetTranslationsPostfix));
                HarmonyMethod getInAllLocalesPostfix = CreatePatchMethod(nameof(TranslationPatch.GetInAllLocalesPostfix));
                Harmony harmony = new(ModManifest.UniqueID);

                try
                {
                    harmony.Patch(getMethod, postfix: postfix);
                    harmony.Patch(getTokensMethod, postfix: postfixWithTokens);
                    harmony.Patch(containsKeyMethod, postfix: containsKeyPostfix);
                    harmony.Patch(getKeysMethod, postfix: getKeysPostfix);
                    harmony.Patch(getTranslationsMethod, postfix: getTranslationsPostfix);
                    harmony.Patch(getInAllLocalesMethod, postfix: getInAllLocalesPostfix);
                }
                catch
                {
                    TryUnpatch(harmony, getMethod);
                    TryUnpatch(harmony, getTokensMethod);
                    TryUnpatch(harmony, containsKeyMethod);
                    TryUnpatch(harmony, getKeysMethod);
                    TryUnpatch(harmony, getTranslationsMethod);
                    TryUnpatch(harmony, getInAllLocalesMethod);
                    throw;
                }

                _harmony = harmony;
                Monitor.Log("Applied Harmony postfixes to TranslationHelper.Get, ContainsKey, GetKeys, GetTranslations, and GetInAllLocales.", LogLevel.Trace);
                return true;
            }
            catch (Exception ex)
            {
                Monitor.Log($"Failed to install the translation override patch; translation overrides are disabled. Technical details: {ex}", LogLevel.Error);
                return false;
            }
        }

        /// <summary>Create a Harmony patch wrapper for one of the patch methods.</summary>
        /// <param name="methodName">The patch method name.</param>
        /// <returns>Returns the Harmony patch wrapper.</returns>
        private static HarmonyMethod CreatePatchMethod(string methodName)
        {
            MethodInfo? method = typeof(TranslationPatch).GetMethod(methodName, BindingFlags.Public | BindingFlags.Static);
            if (method is null)
                throw new MissingMethodException($"Couldn't find the patch method '{methodName}'.");

            return new HarmonyMethod(method);
        }

        /// <summary>Remove a postfix that may have been applied before a later patch failed.</summary>
        /// <param name="harmony">The Harmony instance.</param>
        /// <param name="original">The patched method.</param>
        private void TryUnpatch(Harmony harmony, MethodBase original)
        {
            try
            {
                harmony.Unpatch(original, HarmonyPatchType.Postfix, harmony.Id);
            }
            catch (Exception ex)
            {
                Monitor.Log($"Failed to roll back a Harmony patch on '{original.Name}'. Technical details: {ex.Message}", LogLevel.Warn);
            }
        }


        /*********
        ** Nested types
        *********/
        /// <summary>The subset of a translation pack manifest used by the loader.</summary>
        private sealed class ManifestModel
        {
            /// <summary>The custom manifest data.</summary>
            public CustomModel? Custom { get; set; }
        }

        /// <summary>The custom manifest data.</summary>
        private sealed class CustomModel
        {
            /// <summary>The I18n Overrider data.</summary>
            public I18nOverriderModel? I18nOverrider { get; set; }
        }

        /// <summary>The I18n Overrider manifest data.</summary>
        private sealed class I18nOverriderModel
        {
            /// <summary>The target mod's unique ID.</summary>
            public string? TargetModID { get; set; }
        }
    }
}
