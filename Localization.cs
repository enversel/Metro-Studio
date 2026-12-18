using System;
using System.Collections.Generic;
using System.IO;
using Colossal;
using Colossal.Localization;
using Game.SceneFlow;
using Newtonsoft.Json;

namespace MetroStudio
{
    /// <summary>
    /// Loads Lang/*.json next to the DLL and registers the texts with
    /// the game under the "MetroStudio." prefix, so the UI can read
    /// them through cs2/l10n as "MetroStudio.&lt;key&gt;".
    ///
    /// The options page labels are generated here too: the game looks
    /// them up as Options.OPTION[&lt;pageId&gt;.Setting.&lt;Property&gt;]
    /// (and SECTION/TAB/GROUP variants), where pageId comes from the
    /// ModSetting instance. Our Lang files only carry the readable
    /// "settings.*" keys; this class maps them onto the game's keys
    /// for every supported locale, falling back to en-US.
    /// </summary>
    internal static class Localization
    {
        internal const string Prefix = "MetroStudio.";
        private const string Fallback = "en-US";

        private static readonly Dictionary<string, Dictionary<string, string>> Texts =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        internal static void Load(string dllPath)
        {
            Texts.Clear();
            var folder = string.IsNullOrEmpty(dllPath)
                ? string.Empty
                : Path.Combine(Path.GetDirectoryName(dllPath) ?? string.Empty, "Lang");
            if (!Directory.Exists(folder))
            {
                Mod.log.Error("Metro Studio: Lang folder missing: " + folder);
                return;
            }

            foreach (var file in Directory.GetFiles(folder, "*.json"))
            {
                var locale = Path.GetFileNameWithoutExtension(file);
                try
                {
                    var texts = JsonConvert.DeserializeObject<Dictionary<string, string>>(
                        File.ReadAllText(file));
                    if (texts == null) continue;
                    Texts[locale] = new Dictionary<string, string>(texts, StringComparer.Ordinal);
                    Mod.log.Info("Metro Studio: language " + locale
                        + " loaded (" + texts.Count + " texts).");
                }
                catch (Exception e)
                {
                    // A broken translation must not stop the mod.
                    Mod.log.Error("Metro Studio: cannot read "
                        + Path.GetFileName(file) + ": " + e.Message);
                }
            }
        }

        internal static void Register(Setting setting)
        {
            var manager = GameManager.instance?.localizationManager;
            if (manager == null) return;

            var locales = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Fallback };
            // Prefer the game's actual locale ID and fill any missing UI keys
            // from English before registering the dictionary.
            foreach (var locale in manager.GetSupportedLocales()) locales.Add(locale);
            foreach (var locale in Texts.Keys) locales.Add(locale);
            foreach (var locale in locales)
            {
                var prefixed = new Dictionary<string, string>(StringComparer.Ordinal);
                if (Texts.TryGetValue(Fallback, out var fallback))
                    foreach (var entry in fallback)
                        prefixed[Prefix + entry.Key] = entry.Value;
                if (Texts.TryGetValue(CatalogLocale(locale), out var translated))
                    foreach (var entry in translated)
                        prefixed[Prefix + entry.Key] = entry.Value;
                manager.AddSource(locale, new MemorySource(prefixed));
                manager.AddSource(locale, new OptionsLabels(setting, locale));
            }
        }

        private static string CatalogLocale(string locale)
        {
            // CS2 uses zh-HANS; accept the conventional equivalent ID without
            // mapping Traditional Chinese or other Portuguese variants to it.
            return string.Equals(locale, "zh-CN", StringComparison.OrdinalIgnoreCase)
                ? "zh-HANS"
                : locale;
        }

        private static string Text(string locale, string key)
        {
            if (Texts.TryGetValue(CatalogLocale(locale), out var texts)
                && texts.TryGetValue(key, out var value))
                return value;
            if (Texts.TryGetValue(Fallback, out var fallback)
                && fallback.TryGetValue(key, out value))
                return value;
            return key;
        }

        /// <summary>Maps "settings.*" Lang keys onto the game's Options.* keys.</summary>
        private sealed class OptionsLabels : IDictionarySource
        {
            private readonly Setting _setting;
            private readonly string _locale;

            internal OptionsLabels(Setting setting, string locale)
            {
                _setting = setting;
                _locale = locale;
            }

            private string S(string key) => Text(_locale, key);

            public IEnumerable<KeyValuePair<string, string>> ReadEntries(
                IList<IDictionaryEntryError> errors,
                Dictionary<string, int> indexCounts)
            {
                var page = _setting.id;
                var entries = new Dictionary<string, string>
                {
                    { "Options.SECTION[" + page + "]", S("settings.section") },
                    { "Options.TAB[" + page + "." + Setting.TabGeneral + "]",
                        S("settings.tab.General") },
                    { "Options.GROUP[" + page + "." + Setting.GroupStation + "]",
                        S("settings.group.Station") },
                    { "Options.GROUP[" + page + "." + Setting.GroupCost + "]",
                        S("settings.group.Cost") },
                    { "Options.GROUP[" + page + "." + Setting.GroupKeys + "]",
                        S("settings.group.Keys") },
                };

                foreach (var property in new[]
                {
                    nameof(Setting.ExitMaxDistance),
                    nameof(Setting.DepthStart),
                    nameof(Setting.DepthStep),
                    nameof(Setting.MaxExits),
                    nameof(Setting.ShaftClearance),
                    nameof(Setting.CostMultiplierPercent),
                    nameof(Setting.RotateLeftKey),
                    nameof(Setting.RotateRightKey),
                })
                {
                    var path = page + "." + nameof(Setting) + "." + property;
                    entries["Options.OPTION[" + path + "]"] =
                        S("settings." + property + ".label");
                    entries["Options.OPTION_DESCRIPTION[" + path + "]"] =
                        S("settings." + property + ".desc");
                }

                return entries;
            }

            public void Unload()
            {
            }
        }
    }
}
