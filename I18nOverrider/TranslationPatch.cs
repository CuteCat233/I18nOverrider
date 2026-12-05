using StardewModdingAPI;

namespace I18nOverrider
{
    /// <summary>Applies translation-pack overrides to SMAPI's per-mod translation helper.</summary>
    internal static class TranslationPatch
    {
        /*********
        ** Fields
        *********/
        /// <summary>The loader's monitor, used for patch errors.</summary>
        private static IMonitor? Monitor;

        /// <summary>
        /// The candidates to check for each target, in lookup order. A <c>null</c> entry is the target
        /// mod's own text; any other entry is a translation pack.
        /// </summary>
        private static IReadOnlyDictionary<string, IContentPack?[]> EntriesByTarget = new Dictionary<string, IContentPack?[]>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The unique IDs of the loader's own translation packs.</summary>
        private static HashSet<string> OwnedPackIds = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The number of patch errors logged so far.</summary>
        private static int ErrorCount;

        /// <summary>Whether the current thread is already resolving an override.</summary>
        [ThreadStatic]
        private static bool IsResolving;


        /*********
        ** Public methods
        *********/
        /// <summary>Set the data used by the patches.</summary>
        /// <param name="monitor">The loader's monitor.</param>
        /// <param name="entriesByTarget">The candidates for each target, in lookup order; a <c>null</c> entry is the target's own text.</param>
        /// <param name="ownedPackIds">The unique IDs of the loader's own translation packs.</param>
        public static void Configure(IMonitor monitor, IReadOnlyDictionary<string, IContentPack?[]> entriesByTarget, IEnumerable<string> ownedPackIds)
        {
            Monitor = monitor;
            EntriesByTarget = new Dictionary<string, IContentPack?[]>(entriesByTarget, StringComparer.OrdinalIgnoreCase);
            OwnedPackIds = new HashSet<string>(ownedPackIds, StringComparer.OrdinalIgnoreCase);
            ErrorCount = 0;
        }

        /// <summary>Apply overrides for the <c>Get(string)</c> overload.</summary>
        /// <param name="__instance">The translation helper instance.</param>
        /// <param name="key">The translation key.</param>
        /// <param name="__result">The original translation, replaced if an override is found.</param>
        public static void Postfix(object __instance, string key, ref Translation __result)
        {
            try
            {
                if (IsResolving || __result is null || __instance is not ITranslationHelper helper || key is null)
                    return;

                Translation? replacement = Resolve(helper, key, tokens: null);
                if (replacement is not null)
                    __result = replacement;
            }
            catch (Exception ex)
            {
                ReportError(ex);
            }
        }

        /// <summary>Apply overrides for the <c>Get(string, object?)</c> overload.</summary>
        /// <param name="__instance">The translation helper instance.</param>
        /// <param name="key">The translation key.</param>
        /// <param name="tokens">The tokens passed by the caller, if any.</param>
        /// <param name="__result">The original translation, replaced if an override is found.</param>
        public static void PostfixWithTokens(object __instance, string key, object? tokens, ref Translation __result)
        {
            try
            {
                if (IsResolving || __result is null || __instance is not ITranslationHelper helper || key is null)
                    return;

                Translation? replacement = Resolve(helper, key, tokens);
                if (replacement is not null)
                    __result = replacement;
            }
            catch (Exception ex)
            {
                ReportError(ex);
            }
        }

        /// <summary>Apply overrides for the <c>ContainsKey(string)</c> method.</summary>
        /// <param name="__instance">The translation helper instance.</param>
        /// <param name="key">The translation key.</param>
        /// <param name="__result">The original result, set to <c>true</c> if an override is found.</param>
        public static void ContainsKeyPostfix(object __instance, string key, ref bool __result)
        {
            try
            {
                if (__result || IsResolving || __instance is not ITranslationHelper helper || key is null)
                    return;

                if (Resolve(helper, key, tokens: null) is not null)
                    __result = true;
            }
            catch (Exception ex)
            {
                ReportError(ex);
            }
        }


        /*********
        ** Private methods
        *********/
        /// <summary>Get the override for a translation request, if any.</summary>
        /// <param name="helper">The translation helper handling the request.</param>
        /// <param name="key">The translation key.</param>
        /// <param name="tokens">The tokens passed by the caller, if any.</param>
        /// <returns>Returns the replacement translation, or <c>null</c> to keep the original.</returns>
        private static Translation? Resolve(ITranslationHelper helper, string key, object? tokens)
        {
            string modId = helper.ModID;
            if (string.IsNullOrWhiteSpace(modId))
                return null;
            if (OwnedPackIds.Contains(modId))
                return null;
            if (!EntriesByTarget.TryGetValue(modId, out IContentPack?[]? entries))
                return null;

            IsResolving = true;
            try
            {
                for (int i = 0; i < entries.Length; i++)
                {
                    IContentPack? pack = entries[i];

                    // the target's own text: it wins only when this slot is reached and the target
                    // really has a translation for the current language
                    if (pack is null)
                    {
                        if (i == entries.Length - 1 || HasOwnCurrentLocaleText(helper, key))
                            return null;

                        continue;
                    }

                    // the pack helper follows the game locale; skip it if it hasn't caught up yet
                    if (!string.Equals(pack.Translation.Locale, helper.Locale, StringComparison.OrdinalIgnoreCase))
                        continue;

                    Translation candidate = tokens is null
                        ? pack.Translation.Get(key)
                        : pack.Translation.Get(key, tokens);

                    if (candidate.HasValue())
                        return candidate;
                }
            }
            finally
            {
                IsResolving = false;
            }

            return null;
        }

        /// <summary>Get whether the target mod itself has a translation for the key in the game's current language (ignoring the default fallback).</summary>
        /// <param name="helper">The target's translation helper.</param>
        /// <param name="key">The translation key.</param>
        private static bool HasOwnCurrentLocaleText(ITranslationHelper helper, string key)
        {
            IDictionary<string, Translation> defined;
            try
            {
                defined = helper.GetInAllLocales(key, withFallback: false);
            }
            catch
            {
                return false;
            }

            string locale = helper.Locale;
            if (string.IsNullOrEmpty(locale))
                return HasLocale(defined, "default") || HasLocale(defined, "en");

            // follow the same locale fallback chain SMAPI uses (zh-CN -> zh), but never accept default
            while (!string.IsNullOrEmpty(locale))
            {
                if (string.Equals(locale, "default", StringComparison.OrdinalIgnoreCase))
                    break;

                if (HasLocale(defined, locale))
                    return true;

                int dash = locale.LastIndexOf('-');
                locale = dash > 0 ? locale[..dash] : string.Empty;
            }

            return false;
        }

        /// <summary>Get whether a translation dictionary defines the given locale (case-insensitive).</summary>
        /// <param name="translations">The translations indexed by locale.</param>
        /// <param name="locale">The locale code to check.</param>
        private static bool HasLocale(IDictionary<string, Translation> translations, string locale)
        {
            foreach (string key in translations.Keys)
            {
                if (string.Equals(key, locale, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>Log a patch error without affecting the patched mod.</summary>
        /// <param name="ex">The exception to log.</param>
        private static void ReportError(Exception ex)
        {
            if (Interlocked.Increment(ref ErrorCount) > 3)
                return;

            Monitor?.Log($"Translation override failed; keeping the original text. Technical details: {ex}", LogLevel.Error);
        }
    }
}
