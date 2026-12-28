// Loads the selected language and falls back to English when a translation is missing.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.Serialization.Json;

namespace UltimateMenu
{
    // Languages of the menu.
    public enum Lang { Fr = 0, En = 1, De = 2, Es = 3, It = 4, Pt = 5, Ja = 6, Ru = 7, Nl = 8, Pl = 9, Tr = 10, Uk = 11, Cs = 12, Ro = 13, Sv = 14, Da = 15, Fi = 16, Hu = 17 }

    // Gives a text in the chosen language, or in English if it is missing.
    public static class I18n
    {
        static Dictionary<string, string> _selected;
        static Dictionary<string, string> _english;
        static Lang _loaded = (Lang)(-1);
        static readonly Dictionary<string, string[]> Overrides = new Dictionary<string, string[]>();
        internal static bool HasLanguageChoice => MenuPrefs.GetInt("MUM_LanguageOnboardingDone", 0) == 1 && (uint)MenuPrefs.GetInt("MUM_Lang", -1) <= (uint)Lang.Hu;
        // Before the first choice, use the language of Windows (the enum names are the ISO codes).
        static Lang SystemLanguage => Enum.TryParse(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, true, out Lang system)
            && Enum.IsDefined(typeof(Lang), system) ? system : Lang.En;
        public static Lang Current
        {
            get
            {
                int value = MenuPrefs.GetInt("MUM_Lang", -1);
                return value >= 0 && value <= (int)Lang.Hu ? (Lang)value : SystemLanguage;
            }
            set
            {
                MenuPrefs.SetInt("MUM_Lang", (int)value >= 0 && (int)value <= (int)Lang.Hu ? (int)value : (int)Lang.Fr);
                MenuPrefs.Save();
            }
        }
        public static void Initialize() => EnsureLanguage();
        static void EnsureLanguage()
        {
            Lang current = Current;
            if (_loaded == current && _selected != null) return;
            _selected = current == Lang.En && _english != null ? _english : Load(current);
            if (current == Lang.En) _english = _selected;
            _loaded = current;
        }
        static Dictionary<string,string> Load(Lang language)
        {
            try
            {
                string resource = "UltimateMenu.Assets.Menu.Translations." + language + ".json.gz";
                using (var stream = typeof(I18n).Assembly.GetManifestResourceStream(resource))
                {
                    if (stream == null) throw new FileNotFoundException(resource);
                    using (var compressed = new GZipStream(stream, CompressionMode.Decompress))
                    {
                        var serializer = new DataContractJsonSerializer(typeof(Dictionary<string,string>),
                            new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true });
                        return (Dictionary<string,string>)serializer.ReadObject(compressed);
                    }
                }
            }
            catch (Exception error) { Log.Err("Translation " + language, error); return new Dictionary<string,string>(); }
        }
        // Remembers the last texts handed out, so a section keeps its identity when the language changes.
        static readonly string[] RecentKeys = new string[8], RecentTexts = new string[8];
        static int _recent;
        internal static string IdOf(string text)
        {
            for (int i = 0; i < RecentTexts.Length; i++)
            {
                int slot = (_recent + RecentTexts.Length - i) % RecentTexts.Length;
                if (text != null && ReferenceEquals(RecentTexts[slot], text)) return RecentKeys[slot];
            }
            return text;
        }
        public static string T(string key)
        {
            string text = Find(key);
            _recent = (_recent + 1) % RecentTexts.Length;
            RecentKeys[_recent] = key; RecentTexts[_recent] = text;
            return text;
        }
        static string Find(string key)
        {
            if (key == null) return "";
            EnsureLanguage();
            if (Overrides.TryGetValue(key, out var values))
            {
                int index = (int)_loaded;
                if (index < values.Length && !string.IsNullOrEmpty(values[index])) return values[index];
                if (_selected.TryGetValue(key, out string own) && !string.IsNullOrEmpty(own)) return own;
                if (values.Length > 1 && !string.IsNullOrEmpty(values[1])) return values[1];
            }
            if (_selected.TryGetValue(key, out string text) && !string.IsNullOrEmpty(text)) return text;
            if (_english == null) _english = Load(Lang.En);
            return _english.TryGetValue(key, out text) && !string.IsNullOrEmpty(text) ? text : key;
        }
        public static void Register(string key, params string[] translations) => Overrides[key] = translations;
    }
    // Starts the translations.
    public static class Trad
    {
        public static void Register() => I18n.Initialize();
    }
}
