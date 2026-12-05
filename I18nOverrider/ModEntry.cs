using System.Reflection;
using HarmonyLib;
using StardewModdingAPI;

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


        /*********
        ** Public methods
        *********/
        /// <summary>模组的入口点，在首次加载模组后自动调用</summary>
        /// <param name="helper">对象 helper 提供用于编写模组的简化接口</param>
        public override void Entry(IModHelper helper)
        {
            bool hasTargets = LoadTranslationPacks(helper);
            if (!hasTargets)
            {
                Monitor.Log("No usable translation packs were found; translation overrides are disabled.", LogLevel.Warn);
                return;
            }

            TryInstallPatch();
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
                TranslationPatch.Configure(Monitor, new Dictionary<string, IContentPack[]>(), Array.Empty<string>());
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
                string? targetId = GetTargetModId(pack);
                if (targetId is null)
                {
                    skipped++;
                    continue;
                }

                if (string.Equals(targetId, ModManifest.UniqueID, StringComparison.OrdinalIgnoreCase))
                {
                    Monitor.Log($"Translation pack '{pack.Manifest.UniqueID}' targets the loader itself; ignoring it.", LogLevel.Warn);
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

                // content pack targets are supported: Content Patcher resolves a pack's {{i18n}} tokens
                // through that pack's own translation helper, so the same postfix can override them
                if (targetInfo.IsContentPack)
                    Monitor.Log($"Translation pack '{pack.Manifest.UniqueID}' targets content pack '{targetId}'. Only text the pack loads through {{i18n}} can be overridden.", LogLevel.Trace);

                if (!packsByTarget.TryGetValue(targetId, out List<IContentPack>? targetPacks))
                {
                    targetPacks = new List<IContentPack>();
                    packsByTarget[targetId] = targetPacks;
                }

                targetPacks.Add(pack);
            }

            // sort each target's packs for a deterministic precedence
            Dictionary<string, IContentPack[]> finalMap = new(StringComparer.OrdinalIgnoreCase);
            foreach ((string targetId, List<IContentPack> targetPacks) in packsByTarget)
            {
                targetPacks.Sort((left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.Manifest.UniqueID, right.Manifest.UniqueID));
                finalMap[targetId] = targetPacks.ToArray();

                if (targetPacks.Count > 1)
                {
                    string order = string.Join(", ", targetPacks.Select(pack => pack.Manifest.UniqueID));
                    Monitor.Log($"Multiple translation packs target '{targetId}'. Precedence order: {order}. The first pack with a value wins.", LogLevel.Info);
                }
            }

            TranslationPatch.Configure(Monitor, finalMap, ownedPackIds);

            Monitor.Log($"Discovered {packs.Length} owned content pack(s); {finalMap.Count} target mod(s) have overrides; {skipped} pack(s) skipped.", LogLevel.Info);
            return finalMap.Count > 0;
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
                if (getMethod is null || getTokensMethod is null || containsKeyMethod is null)
                {
                    Monitor.Log("Couldn't find all required TranslationHelper methods (Get overloads and ContainsKey); translation overrides are disabled.", LogLevel.Error);
                    return false;
                }

                HarmonyMethod postfix = CreatePatchMethod(nameof(TranslationPatch.Postfix));
                HarmonyMethod postfixWithTokens = CreatePatchMethod(nameof(TranslationPatch.PostfixWithTokens));
                HarmonyMethod containsKeyPostfix = CreatePatchMethod(nameof(TranslationPatch.ContainsKeyPostfix));
                Harmony harmony = new(ModManifest.UniqueID);

                try
                {
                    harmony.Patch(getMethod, postfix: postfix);
                    harmony.Patch(getTokensMethod, postfix: postfixWithTokens);
                    harmony.Patch(containsKeyMethod, postfix: containsKeyPostfix);
                }
                catch
                {
                    TryUnpatch(harmony, getMethod);
                    TryUnpatch(harmony, getTokensMethod);
                    TryUnpatch(harmony, containsKeyMethod);
                    throw;
                }

                _harmony = harmony;
                Monitor.Log("Applied Harmony postfixes to TranslationHelper.Get(string), Get(string, object), and ContainsKey(string).", LogLevel.Trace);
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

