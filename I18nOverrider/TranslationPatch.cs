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

        /// <summary>The translation helpers observed at runtime, indexed by mod ID.</summary>
        private static readonly Dictionary<string, ITranslationHelper> HelpersByModId = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The number of patch errors logged so far.</summary>
        private static int ErrorCount;

        /// <summary>Whether the current thread is already resolving an override.</summary>
        [ThreadStatic]
        private static bool IsResolving;

        /// <summary>Whether the current thread is temporarily bypassing all overrides for auditing.</summary>
        [ThreadStatic]
        private static bool IsBypassing;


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

        /// <summary>Get a translation helper observed at runtime.</summary>
        /// <param name="modId">The mod's unique ID.</param>
        /// <param name="helper">The translation helper, if found.</param>
        /// <returns>Returns whether a helper was found.</returns>
        public static bool TryGetHelper(string modId, out ITranslationHelper helper)
        {
            lock (HelpersByModId)
                return HelpersByModId.TryGetValue(modId, out helper!);
        }

        /// <summary>Run an action with all translation overrides temporarily bypassed on this thread.</summary>
        /// <typeparam name="T">The return type.</typeparam>
        /// <param name="action">The action to run.</param>
        /// <returns>Returns the action's result.</returns>
        public static T RunWithoutOverrides<T>(Func<T> action)
        {
            bool previous = IsBypassing;
            IsBypassing = true;
            try
            {
                return action();
            }
            finally
            {
                IsBypassing = previous;
            }
        }

        /// <summary>Apply overrides for the <c>Get(string)</c> overload.</summary>
        /// <param name="__instance">The translation helper instance.</param>
        /// <param name="key">The translation key.</param>
        /// <param name="__result">The original translation, replaced if an override is found.</param>
        public static void Postfix(object __instance, string key, ref Translation __result)
        {
            try
            {
                if (__instance is not ITranslationHelper helper)
                    return;
                CaptureHelper(helper);

                if (IsResolving || IsBypassing || __result is null || key is null)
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
                if (__instance is not ITranslationHelper helper)
                    return;
                CaptureHelper(helper);

                if (IsResolving || IsBypassing || __result is null || key is null)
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
                if (__instance is not ITranslationHelper helper)
                    return;
                CaptureHelper(helper);

                if (__result || IsResolving || IsBypassing || key is null)
                    return;

                if (Resolve(helper, key, tokens: null) is not null)
                    __result = true;
            }
            catch (Exception ex)
            {
                ReportError(ex);
            }
        }

        /// <summary>Apply overrides for the <c>GetKeys()</c> method.</summary>
        /// <param name="__instance">The translation helper instance.</param>
        /// <param name="__result">The original keys, extended with override-only keys.</param>
        public static void GetKeysPostfix(object __instance, ref IEnumerable<string> __result)
        {
            try
            {
                if (__instance is not ITranslationHelper helper)
                    return;
                CaptureHelper(helper);

                if (IsResolving || IsBypassing || __result is null)
                    return;
                if (!TryGetEntries(helper, out IContentPack?[] entries))
                    return;

                List<string> keys = new(__result);
                HashSet<string> seen = new(keys, StringComparer.OrdinalIgnoreCase);
                List<string> packKeys = GetPackKeys(helper, entries);
                packKeys.Sort(StringComparer.OrdinalIgnoreCase);

                foreach (string key in packKeys)
                {
                    if (string.IsNullOrEmpty(key) || seen.Contains(key))
                        continue;

                    if (Resolve(helper, key, tokens: null) is not null)
                    {
                        keys.Add(key);
                        seen.Add(key);
                    }
                }

                __result = keys.ToArray();
            }
            catch (Exception ex)
            {
                ReportError(ex);
            }
        }

        /// <summary>Apply overrides for the <c>GetTranslations()</c> method.</summary>
        /// <param name="__instance">The translation helper instance.</param>
        /// <param name="__result">The original translations, with overridden values and new keys.</param>
        public static void GetTranslationsPostfix(object __instance, ref IEnumerable<Translation> __result)
        {
            try
            {
                if (__instance is not ITranslationHelper helper)
                    return;
                CaptureHelper(helper);

                if (IsResolving || IsBypassing || __result is null)
                    return;
                if (!TryGetEntries(helper, out IContentPack?[] entries))
                    return;

                List<Translation> original = new(__result);
                HashSet<string> originalKeys = new(original.Select(translation => translation.Key), StringComparer.OrdinalIgnoreCase);
                List<Translation> result = new(original.Count);

                foreach (Translation translation in original)
                {
                    Translation? replacement = Resolve(helper, translation.Key, tokens: null);
                    result.Add(replacement ?? translation);
                }

                List<string> packKeys = GetPackKeys(helper, entries);
                packKeys.Sort(StringComparer.OrdinalIgnoreCase);

                foreach (string key in packKeys)
                {
                    if (string.IsNullOrEmpty(key) || originalKeys.Contains(key))
                        continue;

                    Translation? replacement = Resolve(helper, key, tokens: null);
                    if (replacement is not null)
                        result.Add(replacement);
                }

                __result = result.ToArray();
            }
            catch (Exception ex)
            {
                ReportError(ex);
            }
        }

        /// <summary>Apply overrides for the <c>GetInAllLocales(string, bool)</c> method.</summary>
        /// <param name="__instance">The translation helper instance.</param>
        /// <param name="key">The translation key.</param>
        /// <param name="withFallback">Whether to include fallback translations.</param>
        /// <param name="__result">The original per-locale translations, merged with pack overrides.</param>
        public static void GetInAllLocalesPostfix(object __instance, string key, bool withFallback, ref IDictionary<string, Translation> __result)
        {
            try
            {
                if (__instance is not ITranslationHelper helper)
                    return;
                CaptureHelper(helper);

                if (IsResolving || IsBypassing || key is null || __result is null)
                    return;
                if (!TryGetEntries(helper, out IContentPack?[] entries))
                    return;

                Dictionary<string, Translation> original = new(__result, StringComparer.OrdinalIgnoreCase);
                Dictionary<string, Translation> targetExact;
                Dictionary<string, Translation>?[] packResults = new Dictionary<string, Translation>?[entries.Length];

                IsResolving = true;
                try
                {
                    // capture the target's own exact-locale values without re-entering this postfix
                    targetExact = new(helper.GetInAllLocales(key, withFallback: false), StringComparer.OrdinalIgnoreCase);

                    for (int i = 0; i < entries.Length; i++)
                    {
                        IContentPack? pack = entries[i];
                        if (pack is null)
                            continue;
                        if (!string.Equals(pack.Translation.Locale, helper.Locale, StringComparison.OrdinalIgnoreCase))
                            continue;

                        packResults[i] = new(pack.Translation.GetInAllLocales(key, withFallback), StringComparer.OrdinalIgnoreCase);
                    }
                }
                finally
                {
                    IsResolving = false;
                }

                // collect every locale any candidate can provide
                List<string> locales = new();
                HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
                foreach (string locale in original.Keys)
                {
                    if (seen.Add(locale))
                        locales.Add(locale);
                }
                foreach (Dictionary<string, Translation>? packResult in packResults)
                {
                    if (packResult is null)
                        continue;

                    foreach (string locale in packResult.Keys)
                    {
                        if (seen.Add(locale))
                            locales.Add(locale);
                    }
                }

                Dictionary<string, Translation> merged = new(StringComparer.OrdinalIgnoreCase);
                foreach (string locale in locales)
                {
                    Translation? selected = null;

                    for (int i = 0; i < entries.Length; i++)
                    {
                        IContentPack? pack = entries[i];
                        if (pack is null)
                        {
                            // the target's own slot: last always wins; earlier slots win only for
                            // locales where the target really defines its own text
                            if (i == entries.Length - 1)
                            {
                                original.TryGetValue(locale, out selected);
                                break;
                            }

                            if (targetExact.TryGetValue(locale, out Translation? exactValue))
                            {
                                selected = original.TryGetValue(locale, out Translation? originalValue)
                                    ? originalValue
                                    : exactValue;
                                break;
                            }

                            continue;
                        }

                        if (packResults[i]?.TryGetValue(locale, out Translation? candidate) == true && candidate.HasValue())
                        {
                            selected = candidate;
                            break;
                        }
                    }

                    // if no earlier candidate won, keep the target's own value (including fallback)
                    if (selected is null && original.TryGetValue(locale, out Translation? fallback))
                        selected = fallback;

                    if (selected is not null)
                        merged[locale] = selected;
                }

                __result = merged;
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
            return ResolveWithSource(helper, key, tokens).Translation;
        }

        /// <summary>Get the override for a translation request and its source, if any.</summary>
        /// <param name="helper">The translation helper handling the request.</param>
        /// <param name="key">The translation key.</param>
        /// <param name="tokens">The tokens passed by the caller, if any.</param>
        /// <returns>Returns the replacement translation and source ID; source <see cref="OrderBuilder.SelfId"/> means the target's own text.</returns>
        private static (Translation? Translation, string? Source) ResolveWithSource(ITranslationHelper helper, string key, object? tokens)
        {
            if (!TryGetEntries(helper, out IContentPack?[] entries))
                return (null, null);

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
                            return (null, OrderBuilder.SelfId);

                        continue;
                    }

                    // the pack helper follows the game locale; skip it if it hasn't caught up yet
                    if (!string.Equals(pack.Translation.Locale, helper.Locale, StringComparison.OrdinalIgnoreCase))
                        continue;

                    Translation candidate = tokens is null
                        ? pack.Translation.Get(key)
                        : pack.Translation.Get(key, tokens);

                    if (candidate.HasValue())
                        return (candidate, pack.Manifest.UniqueID);
                }
            }
            finally
            {
                IsResolving = false;
            }

            return (null, OrderBuilder.SelfId);
        }

        /// <summary>Get which candidate supplies the effective text for a key.</summary>
        /// <param name="helper">The target's translation helper.</param>
        /// <param name="key">The translation key.</param>
        /// <returns>Returns the winning pack ID or <see cref="OrderBuilder.SelfId"/>; <c>null</c> if the helper isn't a configured target.</returns>
        public static string? GetSource(ITranslationHelper helper, string key)
        {
            try
            {
                return ResolveWithSource(helper, key, tokens: null).Source;
            }
            catch (Exception ex)
            {
                ReportError(ex);
                return null;
            }
        }

        /// <summary>Get the candidates configured for a translation helper.</summary>
        /// <param name="helper">The translation helper to look up.</param>
        /// <param name="entries">The candidates in lookup order, if any.</param>
        /// <returns>Returns whether the helper belongs to a configured target.</returns>
        private static bool TryGetEntries(ITranslationHelper helper, out IContentPack?[] entries)
        {
            entries = Array.Empty<IContentPack?>();

            string modId = helper.ModID;
            if (string.IsNullOrWhiteSpace(modId) || OwnedPackIds.Contains(modId))
                return false;

            if (!EntriesByTarget.TryGetValue(modId, out IContentPack?[]? found))
                return false;

            entries = found;
            return true;
        }

        /// <summary>Remember a translation helper for audit commands.</summary>
        /// <param name="helper">The translation helper to remember.</param>
        private static void CaptureHelper(ITranslationHelper helper)
        {
            string modId = helper.ModID;
            if (string.IsNullOrWhiteSpace(modId))
                return;

            lock (HelpersByModId)
            {
                if (!HelpersByModId.ContainsKey(modId))
                    HelpersByModId[modId] = helper;
            }
        }

        /// <summary>Get the keys the translation packs can provide for the current locale.</summary>
        /// <param name="helper">The target's translation helper.</param>
        /// <param name="entries">The candidates in lookup order.</param>
        /// <returns>Returns the distinct pack keys.</returns>
        private static List<string> GetPackKeys(ITranslationHelper helper, IContentPack?[] entries)
        {
            List<string> keys = new();
            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

            IsResolving = true;
            try
            {
                foreach (IContentPack? pack in entries)
                {
                    if (pack is null)
                        continue;
                    if (!string.Equals(pack.Translation.Locale, helper.Locale, StringComparison.OrdinalIgnoreCase))
                        continue;

                    foreach (string key in pack.Translation.GetKeys())
                    {
                        if (!string.IsNullOrEmpty(key) && seen.Add(key))
                            keys.Add(key);
                    }
                }
            }
            finally
            {
                IsResolving = false;
            }

            return keys;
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
