// Manages menu pages, their settings and the desktop and VR menu lifecycle.

using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR;

namespace UltimateMenu
{
    // Menu themes.
    public enum ThemePreset { SombreVert = 0, Clair = 1, SombreViolet = 2, SombreBleu = 3, Custom = 4 }

    // Categories used to sort the mods.
    public enum MenuCategory
    {
        Gameplay,
        Camera,
        Apparence,
        Technique,
        Social,
        Environnement,
        Experimental,
        Mocap,
        Stream,
        Cosmetique,
        Tracking
    }

    // Menu sounds.
    public static class SoundFX
    {
        public enum Sound { Aigue, Moyen, Grave }

        private static readonly Dictionary<Sound, AudioClip> _clips = new Dictionary<Sound, AudioClip>();
        private static AudioSource _source;
        private static bool _loaded;

        public static bool Enabled
        {
            get => MenuPrefs.GetInt("MUM_SoundEnabled", 1) == 1;
            set { MenuPrefs.SetInt("MUM_SoundEnabled", value ? 1 : 0); MenuPrefs.Save(); }
        }

        public static float Volume
        {
            get => MenuPrefs.GetFloat("MUM_SoundVolume", 0.5f);
            set { MenuPrefs.SetFloat("MUM_SoundVolume", Mathf.Clamp01(value)); MenuPrefs.Save(); }
        }

        static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;

            var go = new GameObject("MUM_SoundFX");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _source = go.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.spatialBlend = 0f;

            LoadClip(Sound.Aigue, "Assets.Menu.Sounds.Aigue.wav");
            LoadClip(Sound.Moyen, "Assets.Menu.Sounds.Moyen.wav");
            LoadClip(Sound.Grave, "Assets.Menu.Sounds.Grave.wav");
        }

        static void LoadClip(Sound key, string logicalNameSuffix)
        {
            try
            {
                var asm = typeof(SoundFX).Assembly;
                string resName = null;
                foreach (var n in asm.GetManifestResourceNames())
                {
                    if (n.EndsWith(logicalNameSuffix, System.StringComparison.OrdinalIgnoreCase))
                    { resName = n; break; }
                }
                if (resName == null)
                {
                    Log.Err("SoundFX.LoadClip", new System.Exception("Ressource introuvable: " + logicalNameSuffix));
                    return;
                }

                byte[] data;
                using (var stream = asm.GetManifestResourceStream(resName))
                using (var ms = new System.IO.MemoryStream())
                {
                    stream.CopyTo(ms);
                    data = ms.ToArray();
                }

                var clip = WavToAudioClip(data, key.ToString());
                if (clip != null) _clips[key] = clip;
            }
            catch (System.Exception e) { Log.Err("SoundFX.LoadClip", e); }
        }

        static AudioClip WavToAudioClip(byte[] wav, string name)
        {
            try
            {
                int pos = 12;
                int channels = 1, bitsPerSample = 16, sampleRate = 44100;
                byte[] dataChunk = null;

                while (pos + 8 <= wav.Length)
                {
                    string chunkId = System.Text.Encoding.ASCII.GetString(wav, pos, 4);
                    int chunkSize = System.BitConverter.ToInt32(wav, pos + 4);
                    int chunkStart = pos + 8;

                    if (chunkId == "fmt ")
                    {
                        channels = System.BitConverter.ToInt16(wav, chunkStart + 2);
                        sampleRate = System.BitConverter.ToInt32(wav, chunkStart + 4);
                        bitsPerSample = System.BitConverter.ToInt16(wav, chunkStart + 14);
                    }
                    else if (chunkId == "data")
                    {
                        dataChunk = new byte[chunkSize];
                        System.Array.Copy(wav, chunkStart, dataChunk, 0, chunkSize);
                    }

                    pos = chunkStart + chunkSize + (chunkSize % 2);
                }

                if (dataChunk == null) return null;

                int bytesPerSample = Mathf.Max(1, bitsPerSample / 8);
                int sampleCount = dataChunk.Length / bytesPerSample;
                var samples = new float[sampleCount];

                for (int i = 0; i < sampleCount; i++)
                {
                    int offset = i * bytesPerSample;
                    switch (bitsPerSample)
                    {
                        case 16:
                            samples[i] = System.BitConverter.ToInt16(dataChunk, offset) / 32768f;
                            break;
                        case 8:
                            samples[i] = (dataChunk[offset] - 128) / 128f;
                            break;
                        case 32:
                            samples[i] = System.BitConverter.ToInt32(dataChunk, offset) / 2147483648f;
                            break;
                        default:
                            samples[i] = 0f;
                            break;
                    }
                }

                var clip = AudioClip.Create(name, sampleCount / Mathf.Max(1, channels), Mathf.Max(1, channels), sampleRate, false);
                clip.SetData(samples, 0);
                return clip;
            }
            catch (System.Exception e) { Log.Err("SoundFX.WavToAudioClip", e); return null; }
        }

        public static void PlaySound(string name)
        {
            if (Volume <= 0f) return;
            EnsureLoaded();
            if (_source == null) return;

            if (!System.Enum.TryParse(name, true, out Sound key)) return;
            if (!_clips.TryGetValue(key, out var clip) || clip == null) return;

            _source.PlayOneShot(clip, Volume);
        }
    }

    // Translated names of the categories.
    public static class CategoryNames
    {
        public static string Get(MenuCategory category) => I18n.T("Category." + category.ToString());
    }

    // Keyboard shortcuts of the menu and the mods.
    public static class Keys
    {
        static readonly Dictionary<string, KeyCode> _def = new Dictionary<string, KeyCode>();

        public static KeyCode CreateKey(string name, KeyCode def)
        {
            if (!_def.ContainsKey(name)) _def[name] = def;
            return GetKey(name);
        }

        public static void ModifyKey(string name, KeyCode kc)
        { MenuPrefs.SetString("MUM_" + name, kc.ToString()); MenuPrefs.Save(); }

        public static KeyCode GetKey(string name)
        {
            KeyCode def = _def.TryGetValue(name, out var d) ? d : KeyCode.None;
            // The menu key is read every frame: turn the text into a key only when it changes.
            if (!_read.TryGetValue(name, out var last) || last.Def != def)
                _read[name] = last = new KeyRead { Pref = "MUM_" + name, Def = def, DefText = def.ToString() };
            string raw = MenuPrefs.GetString(last.Pref, last.DefText);
            if (last.Raw == null || raw != last.Raw) { last.Key = Parse(name, raw, def); last.Raw = raw; }
            return last.Key;
        }
        sealed class KeyRead { public string Pref, DefText, Raw; public KeyCode Def, Key; }
        static readonly Dictionary<string, KeyRead> _read = new Dictionary<string, KeyRead>();
        static KeyCode Parse(string name, string raw, KeyCode def)
        {
            try { var key=(KeyCode)System.Enum.Parse(typeof(KeyCode), raw);
                return name=="KeyMenu" && (key==KeyCode.None || !System.Enum.IsDefined(typeof(KeyCode),key)) ? KeyCode.F1 : key; }
            catch { return def; }
        }

        public static IEnumerable<KeyValuePair<string, KeyCode>> All()
        {
            foreach (var kv in _def)
                yield return new KeyValuePair<string, KeyCode>(kv.Key, GetKey(kv.Key));
        }
    }

    public enum Layout { Unset = 0, Azerty = 1, Qwerty = 2, Qwertz = 3, Jcuken = 4 }

    // Shows the right letter for each keyboard (AZERTY, QWERTY...).
    public static class KeyLayout
    {
        public static Layout Current
        {
            get => (Layout)MenuPrefs.GetInt("MUM_Layout", (int)Layout.Unset);
            set { MenuPrefs.SetInt("MUM_Layout", (int)value); MenuPrefs.Save(); }
        }

        public static void DetectAndApply()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null) return;

            string w=keyboard.wKey?.displayName?.ToLowerInvariant();
            string a=keyboard.aKey?.displayName?.ToLowerInvariant();
            string z=keyboard.zKey?.displayName?.ToLowerInvariant();
            Layout physical=w=="z" && a=="q"?Layout.Azerty:z=="y"?Layout.Qwertz:w=="ц"?Layout.Jcuken:w=="w" && a=="a"?Layout.Qwerty:Layout.Unset;
            Layout named=FromSystemName(keyboard.keyboardLayout ?? "");
            if(named!=Layout.Unset) physical=named;
            if(physical!=Layout.Unset){if(Current!=physical)Current=physical;return;}

            string layoutName = keyboard.keyboardLayout;
            if (string.IsNullOrEmpty(layoutName)) return;

            Layout detected = FromSystemName(layoutName);
            if (detected == Layout.Unset) return;

            if (Current != detected)
                Current = detected;
        }

        static Layout FromSystemName(string name)
        {
            string n = name.ToLowerInvariant();
            if(n.Contains("canad")) return Layout.Qwerty;

            if (n.Contains("french") || n.Contains("français") || n.Contains("francais") || n.Contains("azerty") || n.Contains("belg"))
                return Layout.Azerty;
            if (n.Contains("german") || n.Contains("swiss") || n.Contains("austria") || n.Contains("qwertz"))
                return Layout.Qwertz;
            if (n.Contains("russian") || n.Contains("jcuken") || n.Contains("йцукен"))
                return Layout.Jcuken;
            if (n.Contains("us") || n.Contains("english") || n.Contains("united") || n.Contains("uk") || n.Contains("qwerty"))
                return Layout.Qwerty;

            return Layout.Unset;
        }

        static readonly Dictionary<KeyCode, string> _azerty = new Dictionary<KeyCode, string>
        {
            { KeyCode.Q, "A" }, { KeyCode.W, "Z" }, { KeyCode.A, "Q" }, { KeyCode.Z, "W" },
            { KeyCode.M, "," }, { KeyCode.Semicolon, "M" }, { KeyCode.Comma, ";" },
            { KeyCode.Period, ":" }, { KeyCode.Slash, "!" },
        };

        static readonly Dictionary<KeyCode, string> _qwertz = new Dictionary<KeyCode, string>
        {
            { KeyCode.Y, "Z" }, { KeyCode.Z, "Y" },
        };

        static readonly Dictionary<KeyCode, string> _jcuken = new Dictionary<KeyCode, string>
        {
            { KeyCode.Q, "Й" }, { KeyCode.W, "Ц" }, { KeyCode.E, "У" }, { KeyCode.R, "К" },
            { KeyCode.T, "Е" }, { KeyCode.Y, "Н" }, { KeyCode.U, "Г" }, { KeyCode.I, "Ш" },
            { KeyCode.O, "Щ" }, { KeyCode.P, "З" },
            { KeyCode.A, "Ф" }, { KeyCode.S, "Ы" }, { KeyCode.D, "В" }, { KeyCode.F, "А" },
            { KeyCode.G, "П" }, { KeyCode.H, "Р" }, { KeyCode.J, "О" }, { KeyCode.K, "Л" },
            { KeyCode.L, "Д" }, { KeyCode.Semicolon, "Ж" }, { KeyCode.Quote, "Э" },
            { KeyCode.Z, "Я" }, { KeyCode.X, "Ч" }, { KeyCode.C, "С" }, { KeyCode.V, "М" },
            { KeyCode.B, "И" }, { KeyCode.N, "Т" }, { KeyCode.M, "Ь" },
            { KeyCode.Comma, "Б" }, { KeyCode.Period, "Ю" },
        };

        static Dictionary<KeyCode, string> TableFor(Layout layout)
        {
            switch (layout)
            {
                case Layout.Azerty: return _azerty;
                case Layout.Qwertz: return _qwertz;
                case Layout.Jcuken: return _jcuken;
                default: return null;
            }
        }

        public static string Display(KeyCode kc)
        {
            var table = TableFor(Current);
            if (table != null && table.TryGetValue(kc, out string mapped)) return mapped;
            return kc.ToString();
        }

    }

    // Saves, exports and imports the settings.
    public static class ModConfig
    {
        private static string[] _pendingLines;
        public static bool HasPending => _pendingLines != null;

        public static void Load() => Log.Info("Config Loaded !");
        public static void Save() => MenuPrefs.Save();

        public static void Export()
        {
            var sb = new System.Text.StringBuilder("[MattraxUltimateMenu v1.2]\n");
            foreach (var kv in Keys.All()) sb.AppendLine("MUM_" + kv.Key + "=" + kv.Value);
            sb.AppendLine("MUM_CamSpeed=" + MenuPrefs.GetFloat("MUM_CamSpeed", 5f).ToString(Inv));
            sb.AppendLine("MUM_CamSens=" + MenuPrefs.GetFloat("MUM_CamSens", 2f).ToString(Inv));
            sb.AppendLine("MUM_names=" + MenuPrefs.GetString("MUM_names", "{}"));
            sb.AppendLine("MUM_UIScale=" + MenuPrefs.GetFloat("MUM_UIScale", 1f).ToString(Inv));
            sb.AppendLine("MUM_ThemePreset=" + MenuPrefs.GetInt("MUM_ThemePreset", 0));
            sb.AppendLine("MUM_BgAlpha=" + MenuPrefs.GetFloat("MUM_BgAlpha", 0.97f).ToString(Inv));
            sb.AppendLine("MUM_Layout=" + MenuPrefs.GetInt("MUM_Layout", 0));
            sb.AppendLine("MUM_Lang=" + MenuPrefs.GetInt("MUM_Lang", 0));
            sb.AppendLine("MUM_TextOverlays=" + MenuPrefs.GetString("MUM_TextOverlays", "{}"));
            string content = sb.ToString();
            var t = new System.Threading.Thread(() =>
            {
                try
                {
                    var d = new System.Windows.Forms.SaveFileDialog
                    { Title = "Exporter config", FileName = "MattraxConfig.txt", Filter = "txt|*.txt|*|*.*" };
                    if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    { System.IO.File.WriteAllText(d.FileName, content); Log.Info("Exporté : " + d.FileName); }
                }
                catch (System.Exception e) { Log.Err("Export", e); }
            });
            t.SetApartmentState(System.Threading.ApartmentState.STA); t.Start();
        }

        public static void Import()
        {
            var t = new System.Threading.Thread(() =>
            {
                try
                {
                    var d = new System.Windows.Forms.OpenFileDialog
                    { Title = "Importer config", Filter = "txt|*.txt|*|*.*" };
                    if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                        _pendingLines = System.IO.File.ReadAllLines(d.FileName);
                }
                catch (System.Exception e) { Log.Err("Import", e); }
            });
            t.SetApartmentState(System.Threading.ApartmentState.STA); t.Start();
        }

        public static void ApplyPendingImport()
        {
            if (_pendingLines == null) return;
            var lines = _pendingLines; _pendingLines = null;
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (!line.Contains("=") || line.StartsWith("[")) continue;
                var p = line.Split(new char[] { '=' }, 2);
                string k = p[0].Trim(), v = p[1].Trim();
                if (!k.StartsWith("MUM_")) continue;
                string keyName = k.Substring(4);
                bool isKey = false;
                foreach (var kv in Keys.All()) { if (kv.Key == keyName) { isKey = true; break; } }
                if (isKey) { try { Keys.ModifyKey(keyName, (KeyCode)System.Enum.Parse(typeof(KeyCode), v)); } catch { } continue; }
                if (k == "MUM_CamSpeed" || k == "MUM_CamSens" || k == "MUM_UIScale" || k == "MUM_BgAlpha")
                { if (float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float fv)) MenuPrefs.SetFloat(k, fv); }
                else if (k == "MUM_ThemePreset" || k == "MUM_Layout" || k == "MUM_Lang") { if (int.TryParse(v, out int iv)) MenuPrefs.SetInt(k, iv); }
                else MenuPrefs.SetString(k, v);
            }
            MenuPrefs.Save();
            GorillaCamera.Instance?.ReloadConfig();
            Theme.LoadSaved();
            MenuUI.Instance?.RebuildTex();
            Log.Info("Config importée !");
        }
        static System.Globalization.CultureInfo Inv => System.Globalization.CultureInfo.InvariantCulture;
    }

    // ================================================================
    // SETTING: one description of a mod setting, whatever draws it.
    // A mod lists its settings once (Page.Settings or
    // MenuUI.RegisterPageWithSettings), then the PC (IMGUI)
    // and VR (VRow) menus each show them with their own
    // controls, from the same Get/Set.
    // ================================================================
    public class Setting
    {
        public enum Kind { Slider, Toggle, Button, Info, IntSlider }

        public Kind Type;
        public string Label;

        // Slider / IntSlider
        public Func<float> GetFloat;
        public Action<float> SetFloat;
        public float Min, Max;
        public string Format = "0.00";
        public float Step = 0.05f; // not used by the VR arrows (< >) and the PC IntSlider

        // Toggle
        public Func<bool> GetBool;
        public Action<bool> SetBool;

        // Button / Info
        public Func<string> GetValueText;
        public Action OnActivate;

        public static Setting Slider(string label, Func<float> get, Action<float> set, float min, float max, string fmt = "0.00", float step = 0.05f)
            => new Setting { Type = Kind.Slider, Label = label, GetFloat = get, SetFloat = set, Min = min, Max = max, Format = fmt, Step = step };

        public static Setting IntSlider(string label, Func<float> get, Action<float> set, int min, int max)
            => new Setting { Type = Kind.IntSlider, Label = label, GetFloat = get, SetFloat = set, Min = min, Max = max, Format = "0", Step = 1f };

        public static Setting Toggle(string label, Func<bool> get, Action<bool> set)
            => new Setting { Type = Kind.Toggle, Label = label, GetBool = get, SetBool = set };

        public static Setting Button(string label, Action onActivate, Func<string> getValueText = null)
            => new Setting { Type = Kind.Button, Label = label, OnActivate = onActivate, GetValueText = getValueText };

        public static Setting Info(string label, Func<string> getValueText)
            => new Setting { Type = Kind.Info, Label = label, GetValueText = getValueText };

        /// <summary>PC drawing (IMGUI) with the MenuUI helpers (ui.Slider, ui.Toggle, ui.Btn...).</summary>
        public void DrawPC(MenuUI ui)
        {
            switch (Type)
            {
                case Kind.Slider:
                    {
                        float nv = ui.Slider(Label, GetFloat(), Min, Max, Format);
                        if (!Mathf.Approximately(nv, GetFloat())) SetFloat(nv);
                        break;
                    }
                case Kind.IntSlider:
                    {
                        int nv = ui.IntSlider(Label, Mathf.RoundToInt(GetFloat()), Mathf.RoundToInt(Min), Mathf.RoundToInt(Max));
                        if (nv != Mathf.RoundToInt(GetFloat())) SetFloat(nv);
                        break;
                    }
                case Kind.Toggle:
                    {
                        bool nv = ui.Toggle(Label, GetBool());
                        if (nv != GetBool()) SetBool(nv);
                        break;
                    }
                case Kind.Button:
                    {
                        string vt = GetValueText != null ? GetValueText() : "";
                        if (ui.Btn(string.IsNullOrEmpty(vt) ? Label : Label + " : " + vt))
                            OnActivate?.Invoke();
                        break;
                    }
                case Kind.Info:
                    {
                        ui.InfoRow(Label, GetValueText());
                        break;
                    }
            }
        }

        /// <summary>Converts to a VRow for the VR menu (GorillaInterface), with the same Get/Set.</summary>

    }

    // One mod page in the menu.
    public class Page
    {
        public string Icon, Title;
        public MenuCategory Category;
        public bool IsCustom;
        public bool HasActivation = true;
        public int TopPlace; // 0: listed in its category; 1, 2...: always first in the list, in this order
        public string DescriptionKey;
        public System.Func<bool> ReadActivation;
        public System.Action<bool> WriteActivation;
        public System.Action<MenuUI> Draw;

        /// <summary>
        /// Shared settings (optional). When set, the PC and VR menus both use them
        /// to show the same settings with controls
        /// suited to each one (mouse slider or stick and arrows),
        /// so a mod writes its settings only once.
        /// </summary>
        public List<Setting> Settings = new List<Setting>();

        public Page(string icon, string title, System.Action<MenuUI> draw,
                    MenuCategory category = MenuCategory.Gameplay, bool isCustom = false)
        { Icon = icon; Title = title; Draw = draw; Category = category; IsCustom = isCustom; }

        string PrefKey => _prefKey ??= "MUM_ModEnabled_" + Title;
        string _prefKey;

        public bool Enabled
        {
            get => ReadActivation != null ? ReadActivation() : MenuPrefs.GetInt(PrefKey, 0) == 1;
            set
            {
                if(WriteActivation!=null){WriteActivation(value);return;}
                MenuPrefs.SetInt(PrefKey, value ? 1 : 0);
                MenuPrefs.Save();
            }
        }
    }

    // The menu itself: windows, tabs, home page, mod pages and settings.
    [DefaultExecutionOrder(10000)]
    public partial class MenuUI : MonoBehaviour
    {
        public static MenuUI Instance { get; private set; }

        private List<Page> _pages = new List<Page>();
        // Asked many times per frame by every mod. When two pages share a title, the first one counts.
        readonly Dictionary<string, Page> _pageByTitle = new Dictionary<string, Page>();
        void AddPage(Page page) { _pages.Add(page); if (page.Title != null && !_pageByTitle.ContainsKey(page.Title)) _pageByTitle[page.Title] = page; }
        Page PageOf(string title) => title != null && _pageByTitle.TryGetValue(title, out var page) ? page : null;

        // In the headset a press arrives while the page is being measured. A change that adds or removes rows waits for the
        // next frame, otherwise the drawing step finds more rows than were measured and the menu closes.
        readonly List<System.Action> _later = new List<System.Action>();
        internal void Later(System.Action change) => _later.Add(change);
        void RunLater()
        {
            if (_later.Count == 0) return;
            var changes = _later.ToArray(); _later.Clear();
            foreach (var change in changes) try { change(); } catch (Exception e) { Log.Err("Menu change", e); }
        }
        private int _nav = -1;
        private Vector2 _scrollModes, _scrollPage;
        private bool _visible;
        private float _scale = 1f;
        private Rect _rect;
        private bool _dragging;
        private Vector2 _dragOff;
        private Vector2 _dragTarget;
        private bool _dragSettling;
        private int _lastScreenW, _lastScreenH;
        private bool _langOpen;
        private bool _fontOpen;

        private float _animT;
        private bool _animOpening;
        private const float AnimDur = 0.10f;

        static readonly string[] NavigationIconNames = { "Home", "Mods", "Settings", "Arrow", "Donation", "Minus", "Plus", "Cross", "Download", "VR", "Sound", "Language", "Sun", "Moon", "Play", "StatCube", "StatActive", "OrbitDot", "Search", "Person", "RangeRing", "Stop", "Pause", "Folder", "Music", "Camera", "Casting", "Discord", "Face", "FaceTracking", "MotionCapture", "Mirror", "NameTag", "Network", "Performance", "Rooms", "Ragdoll", "VisualEffects", "Stream", "TextOverlay", "Tracking", "Weather", "Voice", "Restart" };
        private readonly Texture2D[] _navigationIcons = new Texture2D[NavigationIconNames.Length];

        static readonly Dictionary<string, string> ModIconNames = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Camera.Title"] = "Camera",
            ["Discord.Title"] = "Discord", ["Face.Title"] = "Face", ["FaceTracking.Title"] = "FaceTracking",
            ["Mocap.Title"] = "MotionCapture", ["Names.Title"] = "Person",
            ["NameTags.Title"] = "NameTag", ["UltimateMenu - Multijoueur"] = "Network",
            ["GorillaOptimizer"] = "Performance", ["Playlist.Title"] = "Music", ["Rooms.Title"] = "Rooms",
            ["Ragdoll.Title"] = "Ragdoll", ["Lumo.Title"] = "Sun", ["Spawner.Title"] = "StatCube",
            ["Texts.Title"] = "TextOverlay", ["Tracking.Title"] = "Tracking",
            ["Voice.Title"] = "Voice"
        };

        static int NavigationIcon(string name) => Array.IndexOf(NavigationIconNames, name);
        private int? _pendingNav;
        private int _selectedConfig = -3; // -3: aucune, -4: general, >=0: mod
        private Vector2 _scrollSettings;
        private float _settingsContentH = 1f;
        private GUISkin _scrollSkin;
        private float _scrollSkinScale;
        private readonly Stack<GUISkin> _scrollSkinStack = new Stack<GUISkin>();

        public bool WaitingKey { get; private set; }
        public string RebindTarget { get; private set; }
        private List<string> _keyHistory = new List<string>();

        public Texture2D TA, TB, TB2, TB3, TW, TG, TR, TY;
        private KeyCode _keyMenu;

        private string _search = "";

        private float _homeContentH = 1f;
        private float _modesContentH = 1f;
        private float _pageContentH = 1f;

        // Patreon URL, used by the Donate button of the footer
        private const string DonateUrl = "https://www.patreon.com/cw/MATTRAXER64xp";

        // GorillaInterface (the in-game VR menu) is part of MenuUI, not a separate mod.
        // It is created here and runs as long as MenuUI exists.
        private GorillaInterface _gorillaInterface;

        void Awake()
        {
            if (Instance != null && Instance != this) { enabled = false; Destroy(this); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            Trad.Register();
            _scale = MenuPrefs.GetFloat("MUM_UIScale", 1f);
            _keyMenu = Keys.CreateKey("KeyMenu", KeyCode.F1);
            if (MenuPrefs.GetInt("MUM_GlassLayout", 0) == 0)
            {
                Theme.Current = ThemePreset.SombreBleu;
                Theme.BgAlpha = 0.88f;
                MenuPrefs.SetInt("MUM_GlassLayout", 1);
            }
            Theme.LoadSaved();
            RebuildTex();
            LoadNavigationIcons();

            // Creates the VR menu: its own component on a separate
            // persistent GameObject, started and driven by MenuUI.
            _gorillaInterface = GorillaInterface.Instance;
            if (_gorillaInterface == null)
            {
                var giGO = new GameObject("MUM_GorillaInterface");
                DontDestroyOnLoad(giGO);
                _gorillaInterface = giGO.AddComponent<GorillaInterface>();
            }

            // No RegisterPage here: GorillaInterface is part of MenuUI.
            // Its settings are drawn in the PC home page (DrawHome)
            // and in the "VR interface" section of the VR home page,
            // never in the list of mods.
        }

        void Start() { ComputeRect(); }

        void OnDestroy()
        {
            MenuEmoji.Clear();
            if (Instance != this) return;
            Instance = null;
            if (_gorillaInterface != null) Destroy(_gorillaInterface.gameObject);
            ReleaseVrTexture();
            FrostedBackdrop.Dispose();
            VectorGlassUI.Dispose();
            foreach (var icon in _navigationIcons) if (icon != null) Destroy(icon);
            if (_scrollSkin != null) Destroy(_scrollSkin);
        }

        public void RebuildTex()
        {
            if (_scrollSkin != null) { Destroy(_scrollSkin); _scrollSkin = null; }
            UI.ClearRoundedCache();
            foreach (var texture in new[] { TA, TB, TB2, TB3, TW, TG, TR, TY })
                if (texture != null) Destroy(texture);
            TA = UI.MakeTex(Theme.Accent); TB = UI.MakeTex(Theme.BG);
            TB2 = UI.MakeTex(Theme.BG2); TB3 = UI.MakeTex(Theme.BG3);
            TW = UI.MakeTex(Color.white); TG = UI.MakeTex(Theme.Green);
            TR = UI.MakeTex(Theme.Red); TY = UI.MakeTex(Theme.Yellow);
        }

        public void RegisterPage(string icon, string title, System.Action<MenuUI> draw, MenuCategory category = MenuCategory.Gameplay)
            => AddPage(new Page(icon, title, draw, category, false));
        public void RegisterPage(string icon, string title, System.Action<MenuUI> draw, MenuCategory category, bool isCustom)
            => AddPage(new Page(icon, title, draw, category, isCustom));
        public void RegisterPage(string title, System.Action<MenuUI> draw, MenuCategory category = MenuCategory.Gameplay, bool hasActivation = true)
            => AddPage(new Page("", title, draw, category, false) { HasActivation = hasActivation });

        /// <summary>
        /// Registers a page from a list of Setting only: the PC and VR menus
        /// show the same settings (same Get/Set), each with its own
        /// control. `draw` can still add free content
        /// before the settings, but is not required.
        /// </summary>
        public void RegisterPageWithSettings(string title, List<Setting> settings, MenuCategory category = MenuCategory.Gameplay, System.Action<MenuUI> draw = null)
        {
            var page = new Page("", title, draw, category, false);
            page.Settings = settings ?? new List<Setting>();
            AddPage(page);
        }

        public void ConfigurePageActivation(string title, System.Func<bool> read, System.Action<bool> write, string description)
        {
            var page=PageOf(title);
            if(page==null)return;
            page.HasActivation=true;page.ReadActivation=read;page.WriteActivation=write;page.DescriptionKey=description;
        }

        public void PlaceOnTop(string title, int place)
        {
            var page = PageOf(title);
            if (page != null) page.TopPlace = place;
        }

        public bool IsModEnabled(string title)
        {
            var page = PageOf(title);
            return page != null ? page.Enabled : MenuPrefs.GetInt("MUM_ModEnabled_" + title, 0) == 1;
        }

        public void StartRebind(string keyName)
        {
            RebindTarget = keyName; WaitingKey = true;
            if (GorillaInterface.Instance != null && GorillaInterface.Instance.CastRequested)
            { _vrKeyboardTarget = "@rebind"; _vrFocus = null; }
        }

        // Until the menu is opened once, on the PC or in the headset, the help that says how to open it stays.
        const string OpenedPref = "MUM_OpenedOnce";
        internal static bool OpenedOnce => MenuPrefs.HasKey(OpenedPref) ? MenuPrefs.GetInt(OpenedPref, 0) == 1 : I18n.HasLanguageChoice;
        internal static void MarkOpened()
        {
            if (MenuPrefs.GetInt(OpenedPref, 0) == 1) return;
            MenuPrefs.SetInt(OpenedPref, 1); MenuPrefs.Save();
        }
        internal bool ScreenOpen => _visible;
        bool _replayHelp;
        // Closes the menu and shows the first-start help again, on the PC and in the headset.
        void ReplayHelp()
        {
            _replayHelp = false;
            if (_visible && _animOpening) ToggleVisible();
            _gorillaInterface?.RestartTutorial();
            MenuPrefs.SetInt(OpenedPref, 0); MenuPrefs.Save();
            foreach (var old in FindObjectsByType<Notif>(FindObjectsSortMode.None)) Destroy(old);
            gameObject.AddComponent<Notif>();
        }

        public void ToggleVisible()
        {
            bool willOpen = !_visible || !_animOpening;
            SoundFX.PlaySound(willOpen ? "Aigue" : "Grave");
            if (willOpen)
            {
                MarkOpened();
                _visible = true;
                _animOpening = true;
                ComputeRect();
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else
            {
                _animOpening = false;
            }
        }
        public void HideForCapture()
        {
            _animOpening=false;
            _gorillaInterface?.CloseForCapture();
        }
        internal bool ContainsScreenMenu(Vector2 point)=>_visible&&_rect.Contains(point);

        void ComputeRect()
        {
            _lastScreenW = Screen.width; _lastScreenH = Screen.height;
            float w = Mathf.Clamp(600f * _scale, Mathf.Min(360f, Mathf.Max(1f, Screen.width - 90f)), Screen.width > 0 ? Mathf.Max(1f, Screen.width - 90f) : 600);
            float h = Mathf.Clamp(660f * _scale, Mathf.Min(420f, Mathf.Max(1f, Screen.height - 20f)), Screen.height > 0 ? Mathf.Max(1f, Screen.height - 20f) : 660);

            float x, y;
            if (MenuPrefs.HasKey("MUM_PosX") && MenuPrefs.HasKey("MUM_PosY"))
            {
                x = Mathf.Clamp(MenuPrefs.GetFloat("MUM_PosX"), 0, Mathf.Max(0, Screen.width - w));
                y = Mathf.Clamp(MenuPrefs.GetFloat("MUM_PosY"), 0, Mathf.Max(0, Screen.height - h));
            }
            else
            {
                x = Screen.width * 0.05f;
                y = (Screen.height - h) / 2f;
            }
            float dockSpace = 0f;
            x = Mathf.Clamp(x, dockSpace + 10f, Mathf.Max(dockSpace + 10f, Screen.width - w - 10f));
            _rect = new Rect(x, y, w, h);
        }

        void SavePosition()
        {
            MenuPrefs.SetFloat("MUM_PosX", _rect.x);
            MenuPrefs.SetFloat("MUM_PosY", _rect.y);
            MenuPrefs.Save();
        }

        float _nextLayoutCheck;
        void Update()
        {
            RunLater();
            if (_dragging || _dragSettling)
            {
                float blend = MenuStyle.FastInterface ? 1f : 1f - Mathf.Exp(-Time.unscaledDeltaTime / .045f);
                _rect.position = Vector2.Lerp(_rect.position, _dragTarget, blend);
                if (!_dragging && Vector2.Distance(_rect.position, _dragTarget) < .2f)
                {
                    _rect.position = _dragTarget;
                    _dragSettling = false;
                    SavePosition();
                }
            }
            if (Time.unscaledTime >= _nextLayoutCheck) { _nextLayoutCheck = Time.unscaledTime + 1f; KeyLayout.DetectAndApply(); }
            if (_replayHelp) ReplayHelp();

            var vrInterface = GorillaInterface.Instance;
            if ((_visible || (vrInterface != null && vrInterface.CastRequested)) && (Screen.width != _lastScreenW || Screen.height != _lastScreenH))
            { _lastScreenW = Screen.width; _lastScreenH = Screen.height; ComputeRect(); }

            if (_visible)
            {
                float target = _animOpening ? 1f : 0f;
                _animT = MenuStyle.FastInterface ? target : Mathf.MoveTowards(_animT, target, Time.unscaledDeltaTime / AnimDur);
                if (!_animOpening && _animT <= 0f)
                {
                    _visible = false;
                }

            }

            _keyMenu = Keys.GetKey("KeyMenu");
            var keyboard = Keyboard.current;
            if (keyboard == null) return;

            Key menuKey = ToInputKey(_keyMenu);
            if (menuKey != Key.None && !(Typing && menuKey <= Key.Digit0) && keyboard[menuKey]?.wasPressedThisFrame == true) ToggleVisible();

            if (WaitingKey && _vrKeyboardTarget != "@rebind")
            {
                if (keyboard.escapeKey?.wasPressedThisFrame == true)
                { WaitingKey = false; RebindTarget = null; return; }

                foreach (var control in keyboard.allKeys)
                {
                    if (control?.wasPressedThisFrame != true) continue;
                    KeyCode kc = FromInputKey(control.keyCode);
                    if (kc == KeyCode.None) continue;

                    Keys.ModifyKey(RebindTarget, kc);
                    WaitingKey = false; RebindTarget = null;
                    _keyHistory.Insert(0, kc.ToString());
                    if (_keyHistory.Count > 5) _keyHistory.RemoveAt(5);
                    break;
                }
            }
        }

        static readonly Dictionary<KeyCode, Key> InputKeys = new Dictionary<KeyCode, Key>();
        static Key ToInputKey(KeyCode kc)
        {
            if (!InputKeys.TryGetValue(kc, out Key key)) InputKeys[kc] = key = FindInputKey(kc);
            return key;
        }
        static Key FindInputKey(KeyCode kc)
        {
            string n = kc.ToString();
            if (n.Length == 1 && char.IsLetter(n[0]))
                return (Key)System.Enum.Parse(typeof(Key), n.ToUpper());
            if (n.StartsWith("Alpha") && n.Length == 6)
                return (Key)System.Enum.Parse(typeof(Key), "Digit" + n.Substring(5));
            if (n.StartsWith("Keypad") && n.Length == 7 && char.IsDigit(n[6]))
                return (Key)System.Enum.Parse(typeof(Key), "Numpad" + n.Substring(6));
            switch (kc)
            {
                case KeyCode.F1: return Key.F1;
                case KeyCode.F2: return Key.F2;
                case KeyCode.F3: return Key.F3;
                case KeyCode.F4: return Key.F4;
                case KeyCode.F5: return Key.F5;
                case KeyCode.F6: return Key.F6;
                case KeyCode.F7: return Key.F7;
                case KeyCode.F8: return Key.F8;
                case KeyCode.F9: return Key.F9;
                case KeyCode.F10: return Key.F10;
                case KeyCode.F11: return Key.F11;
                case KeyCode.F12: return Key.F12;
                case KeyCode.Space: return Key.Space;
                case KeyCode.Return: return Key.Enter;
                case KeyCode.Escape: return Key.Escape;
                case KeyCode.Tab: return Key.Tab;
                case KeyCode.Backspace: return Key.Backspace;
                case KeyCode.Delete: return Key.Delete;
                case KeyCode.LeftShift: return Key.LeftShift;
                case KeyCode.RightShift: return Key.RightShift;
                case KeyCode.LeftControl: return Key.LeftCtrl;
                case KeyCode.RightControl: return Key.RightCtrl;
                case KeyCode.LeftAlt: return Key.LeftAlt;
                case KeyCode.RightAlt: return Key.RightAlt;
                case KeyCode.UpArrow: return Key.UpArrow;
                case KeyCode.DownArrow: return Key.DownArrow;
                case KeyCode.LeftArrow: return Key.LeftArrow;
                case KeyCode.RightArrow: return Key.RightArrow;
                case KeyCode.CapsLock: return Key.CapsLock;
                case KeyCode.Comma: return Key.Comma;
                case KeyCode.Period: return Key.Period;
                case KeyCode.Slash: return Key.Slash;
                case KeyCode.Semicolon: return Key.Semicolon;
                case KeyCode.Quote: return Key.Quote;
                case KeyCode.LeftBracket: return Key.LeftBracket;
                case KeyCode.RightBracket: return Key.RightBracket;
                case KeyCode.Backslash: return Key.Backslash;
                case KeyCode.Minus: return Key.Minus;
                case KeyCode.Equals: return Key.Equals;
                case KeyCode.BackQuote: return Key.Backquote;
                default: return Key.None;
            }
        }

        static KeyCode FromInputKey(Key k)
        {
            if (k >= Key.A && k <= Key.Z) return KeyCode.A + (k - Key.A);
            if (k == Key.Digit0) return KeyCode.Alpha0;
            if (k >= Key.Digit1 && k <= Key.Digit9) return KeyCode.Alpha1 + (k - Key.Digit1);
            if (k >= Key.F1 && k <= Key.F12) return KeyCode.F1 + (k - Key.F1);
            if (k >= Key.Numpad0 && k <= Key.Numpad9) return KeyCode.Keypad0 + (k - Key.Numpad0);
            switch (k)
            {
                case Key.Space: return KeyCode.Space;
                case Key.Enter: case Key.NumpadEnter: return KeyCode.Return;
                case Key.Escape: return KeyCode.Escape;
                case Key.Tab: return KeyCode.Tab;
                case Key.Backspace: return KeyCode.Backspace;
                case Key.Delete: return KeyCode.Delete;
                case Key.LeftShift: return KeyCode.LeftShift;
                case Key.RightShift: return KeyCode.RightShift;
                case Key.LeftCtrl: return KeyCode.LeftControl;
                case Key.RightCtrl: return KeyCode.RightControl;
                case Key.LeftAlt: return KeyCode.LeftAlt;
                case Key.RightAlt: return KeyCode.RightAlt;
                case Key.UpArrow: return KeyCode.UpArrow;
                case Key.DownArrow: return KeyCode.DownArrow;
                case Key.LeftArrow: return KeyCode.LeftArrow;
                case Key.RightArrow: return KeyCode.RightArrow;
                case Key.CapsLock: return KeyCode.CapsLock;
                case Key.Comma: return KeyCode.Comma;
                case Key.Period: return KeyCode.Period;
                case Key.Slash: return KeyCode.Slash;
                case Key.Semicolon: return KeyCode.Semicolon;
                case Key.Quote: return KeyCode.Quote;
                case Key.LeftBracket: return KeyCode.LeftBracket;
                case Key.RightBracket: return KeyCode.RightBracket;
                case Key.Backslash: return KeyCode.Backslash;
                case Key.Minus: return KeyCode.Minus;
                case Key.Equals: return KeyCode.Equals;
                case Key.Backquote: return KeyCode.BackQuote;
                default: return KeyCode.None;
            }
        }

        internal const int WindowRadius = 28;
        const int RowRadius = 12;

        void LoadNavigationIcons()
        {
            var names = NavigationIconNames;
            var assembly = typeof(MenuUI).Assembly;
            for (int i = 0; i < names.Length; i++)
            {
                try
                {
                    string name = names[i];
                    string group = i >= NavigationIcon("Music") && name != "Restart" ? "Mods." : "";
                    using (var stream = assembly.GetManifestResourceStream("UltimateMenu.Assets.Menu.Icons." + group + name + ".png"))
                    {
                        if (stream == null)
                        {
                            Log.Err("MenuUI.LoadNavigationIcons", new System.IO.FileNotFoundException("Missing embedded icon: " + names[i]));
                            continue;
                        }
                        using (var bytes = new System.IO.MemoryStream())
                        {
                            stream.CopyTo(bytes);
                            var icon = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                            if (!icon.LoadImage(bytes.ToArray())) { Destroy(icon); continue; }
                            icon = CenterIconContent(icon);
                            icon.Apply(true, true);
                            icon.filterMode = FilterMode.Trilinear;
                            icon.wrapMode = TextureWrapMode.Clamp;
                            _navigationIcons[i] = icon;
                        }
                    }
                }
                catch (Exception e) { Log.Err("MenuUI.LoadNavigationIcons", e); }
            }
        }

        static Texture2D CenterIconContent(Texture2D source)
        {
            var pixels = source.GetPixels32();
            int left = source.width, right = -1, bottom = source.height, top = -1;
            for (int y = 0; y < source.height; y++)
                for (int x = 0; x < source.width; x++)
                    if (pixels[y * source.width + x].a > 8)
                    {
                        left = Mathf.Min(left, x); right = Mathf.Max(right, x);
                        bottom = Mathf.Min(bottom, y); top = Mathf.Max(top, y);
                    }
            if (right < left || (left == 0 && bottom == 0 && right == source.width - 1 && top == source.height - 1)) return source;
            var centered = new Texture2D(right - left + 1, top - bottom + 1, TextureFormat.RGBA32, true);
            centered.SetPixels(source.GetPixels(left, bottom, centered.width, centered.height));
            Destroy(source);
            return centered;
        }

        void DrawMenuIcon(Rect rect, int icon, float angle = 0f)
        {
            if (Event.current.type != EventType.Repaint || _navigationIcons[icon] == null) return;
            var previous = GUI.matrix;
            Color previousColor = GUI.color;
            GUI.color = previousColor * Theme.Text;
            try
            {
                if (icon == 3 && Mathf.Approximately(angle, 180f))
                {
                    var texture = _navigationIcons[icon];
                    float scale = Mathf.Min(rect.width / texture.width, rect.height / texture.height);
                    var fitted = new Rect(rect.center.x - texture.width * scale * 0.5f,
                        rect.center.y - texture.height * scale * 0.5f, texture.width * scale, texture.height * scale);
                    GUI.DrawTextureWithTexCoords(fitted, texture, new Rect(1f, 0f, -1f, 1f), true);
                }
                else
                {
                    if (angle != 0f) GUIUtility.RotateAroundPivot(angle, rect.center);
                    GUI.DrawTexture(rect, _navigationIcons[icon], ScaleMode.ScaleToFit);
                }
            }
            finally { GUI.matrix = previous; GUI.color = previousColor; }
        }

        bool IconButton(Rect rect, int icon, string tooltip, float angle = 0f)
        {
            bool hover = rect.Contains(Event.current.mousePosition);
            UI.DrawRounded(rect, hover ? Theme.BG3 : Theme.BG2, Mathf.RoundToInt(rect.height * 0.5f));
            float inset = rect.height * 0.23f;
            DrawMenuIcon(new Rect(rect.x + inset, rect.y + inset, rect.width - 2f * inset, rect.height - 2f * inset), icon, angle);
            return ControlButton(rect, new GUIContent(_navigationIcons[icon] == null ? tooltip : "", tooltip), GUIStyle.none);
        }

        void NavigateTo(int target)
        {
            CancelVrInput();
            _pendingNav = target;
            GUI.FocusControl(null);
            SoundFX.PlaySound("Moyen");
        }

        RenderTexture _vrMenuTexture, _vrBackTexture;
        Rect _backCrop;
        Color _backTheme, _backText;
        bool _backFast, _backLegacy;
        void ReleaseVrTexture()
        {
            if (_vrBackTexture != null) { _vrBackTexture.Release(); Destroy(_vrBackTexture); _vrBackTexture = null; }
            if (_vrMenuTexture == null) return;
            _vrMenuTexture.Release(); Destroy(_vrMenuTexture); _vrMenuTexture = null;
        }
        // Draws the active menu into the desktop view or the VR render texture.
        bool _menuLayoutReady, _menuLayoutCast, _layoutTutorial, _layoutLanguage, _layoutConsent;
        float _lastLayoutMiss = -10f;
        int _layoutMisses;
        void OnGUI()
        {
            var vr = GorillaInterface.Instance;
            bool cast = vr != null && vr.CastRequested;
            FrostedBackdrop.Request(_visible && !cast && !MenuStyle.FastInterface && !MenuStyle.LegacyGlass);
            bool frozenCast = cast && (vr.FrozenCast || vr.ClosingCast);
            if (!cast) ReleaseVrTexture();
            if (!_visible && !cast) { _menuLayoutReady = false; _crashConsentShownAt = -1f; return; }
            if (!_visible && frozenCast) { _menuLayoutReady = false; return; }
            if (!_visible && Event.current.type != EventType.Layout && Event.current.type != EventType.Repaint) return;
            if (!_visible && KeepVrPicture(vr)) return;
            if (Event.current.type == EventType.Layout)
            {
                _menuLayoutReady = true;
                _menuLayoutCast = cast;
                _layoutTutorial = cast && vr.TutorialActive;
                _layoutLanguage = !_layoutTutorial && !I18n.HasLanguageChoice;
                _layoutConsent = !_layoutTutorial && !_layoutLanguage && CrashReporter.Instance?.ConsentPending == true && !_crashConsentChoice.HasValue;
            }
            // IMGUI must draw the same screen until Unity starts a new layout pass.
            if (!_menuLayoutReady || _menuLayoutCast != cast) return;
            RenderTexture previousTarget = RenderTexture.active;
            bool renderingCast = cast && !frozenCast && Event.current.type == EventType.Repaint;
            try
            {
                if (renderingCast)
                {
                    int width = Mathf.Max(1, Screen.width), height = Mathf.Max(1, Screen.height);
                    if (width > SystemInfo.maxTextureSize || height > SystemInfo.maxTextureSize)
                        throw new InvalidOperationException("VR menu texture exceeds GPU limits.");
                    if (_vrMenuTexture == null || _vrMenuTexture.width != width || _vrMenuTexture.height != height)
                    {
                        ReleaseVrTexture();
                        _vrMenuTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
                        {
                            name = "UltimateMenu VR mirror", hideFlags = HideFlags.HideAndDontSave,
                            filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
                            useMipMap = false, autoGenerateMips = false, antiAliasing = 1
                        };
                    }
                    if (!_vrMenuTexture.IsCreated() && !_vrMenuTexture.Create())
                        throw new InvalidOperationException("Cannot create VR menu texture.");
                    RenderTexture.active = _vrMenuTexture;
                    GL.Clear(true, true, Color.clear);
                }
                _vrInDraw = cast;
                _vrOccurrences.Clear(); _vrScrollStack.Clear();
                if (Event.current.type == EventType.Repaint) {_vrControls.Clear();_vrScrollViews.Clear();}
                DrawMenu(cast);
                DrawVrKeyboard();
                FinishVrFrame();
                if (Event.current.type == EventType.Repaint) _typing = IsTextFocused();
                if (renderingCast)
                {
                    float unit = UI.Scale;
                    Rect crop = Rect.MinMaxRect(Mathf.Max(0, _rect.x - 6f * unit), Mathf.Max(0, _rect.y - 6f * unit),
                        Mathf.Min(Screen.width, _rect.xMax + 6f * unit), Mathf.Min(Screen.height, _rect.yMax + 6f * unit));
                    vr.PresentCast(_vrMenuTexture, crop, _rect);
                    if (_vrBackTexture == null || _backCrop != crop || _backTheme != Theme.BG || _backText != Theme.Text || _backFast != MenuStyle.FastInterface || _backLegacy != MenuStyle.LegacyGlass)
                    {
                        RenderBackFace(vr, crop);
                        _backCrop = crop; _backTheme = Theme.BG; _backText = Theme.Text; _backFast = MenuStyle.FastInterface; _backLegacy = MenuStyle.LegacyGlass;
                    }
                }
            }
            catch (ExitGUIException) { throw; }
            catch (Exception error)
            {
                if (!cast) throw;
                // The drawing found more rows than were measured: the next frame is right again, so the menu stays open.
                if (Time.unscaledTime - _lastLayoutMiss > 2f) _layoutMisses = 0;
                _lastLayoutMiss = Time.unscaledTime;
                if (error is ArgumentException && Event.current.type == EventType.Repaint && ++_layoutMisses <= 3) Log.Err("VR menu layout", error);
                else vr.FailCast(error);
            }
            finally { _vrInDraw = false; _vrScrollStack.Clear(); RenderTexture.active = previousTarget; }
            if (renderingCast && _visible && _vrMenuTexture != null)
            {
                Color color = GUI.color;
                try { GUI.color = Color.white; GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), _vrMenuTexture); }
                finally { GUI.color = color; }
            }
        }
        static Texture2D _backLogo; static bool _backLogoTried;
        // The mod logo (the same embedded image as the name tags), loaded once.
        static Texture2D BackLogo()
        {
            if (_backLogoTried) return _backLogo;
            _backLogoTried = true;
            try
            {
                using (var stream = typeof(MenuUI).Assembly.GetManifestResourceStream("UltimateMenu.Assets.GorillaNameTags.UltimateMenu.png"))
                {
                    if (stream == null) return null;
                    using (var memory = new System.IO.MemoryStream())
                    {
                        stream.CopyTo(memory);
                        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
                        if (texture.LoadImage(memory.ToArray())) _backLogo = texture;
                    }
                }
            }
            catch (Exception error) { Log.Info("Back logo: " + error.Message); }
            return _backLogo;
        }
        // Back of the VR panel: the same window as the front (shadow, outline, glass, corner radius, panel colour) drawn into its own texture, with only the name and the version inside.
        void RenderBackFace(GorillaInterface vr, Rect crop)
        {
            int width = _vrMenuTexture.width, height = _vrMenuTexture.height;
            if (_vrBackTexture == null || _vrBackTexture.width != width || _vrBackTexture.height != height)
            {
                if (_vrBackTexture != null) { _vrBackTexture.Release(); Destroy(_vrBackTexture); }
                _vrBackTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
                {
                    name = "UltimateMenu VR back", hideFlags = HideFlags.HideAndDontSave,
                    filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
                    useMipMap = false, autoGenerateMips = false, antiAliasing = 1
                };
            }
            if (!_vrBackTexture.IsCreated() && !_vrBackTexture.Create()) return;
            RenderTexture previous = RenderTexture.active;
            Color previousColor = GUI.color;
            try
            {
                RenderTexture.active = _vrBackTexture;
                GL.Clear(true, true, Color.clear);
                GUI.color = Color.white;
                float unit = UI.Scale;
                int radius = Mathf.RoundToInt(WindowRadius * unit);
                UI.DrawShadow(_rect, radius, 5f * unit, 0.20f);
                UI.DrawOutline(_rect, new Color(Theme.Text.r, Theme.Text.g, Theme.Text.b, !MenuStyle.LegacyGlass && !MenuStyle.Light ? .065f : .16f), radius, 1f);
                Color panelFill = MenuStyle.Panel; panelFill.a = MenuStyle.LegacyGlass || MenuStyle.FastInterface ? 1f : (MenuStyle.Light ? .37f : .72f);
                UI.DrawGlass(_rect, panelFill, radius, panel: true);
                float middle = _rect.center.y;
                Texture2D logo = BackLogo();
                float logoSize = 96f * unit;
                if (logo != null) GUI.DrawTexture(new Rect(_rect.center.x - logoSize * 0.5f, middle - 87f * unit, logoSize, logoSize), logo, ScaleMode.ScaleToFit, true);
                float shift = logo != null ? 67f * unit : 0f; // keeps logo + name + version centred in the window
                GUI.Label(new Rect(_rect.x, middle + shift - 44f * unit, _rect.width, 40f * unit),
                    Log.PluginName ?? "UltimateMenu", UI.SharedSty(Theme.Text, 26, true, TextAnchor.LowerCenter));
                GUI.Label(new Rect(_rect.x, middle + shift + 2f * unit, _rect.width, 24f * unit),
                    "v" + (Log.PluginVersion ?? "?"), UI.SharedSty(UI.SecondaryText, 13, false, TextAnchor.UpperCenter));
            }
            finally { GUI.color = previousColor; RenderTexture.active = previous; }
            vr.PresentBackCast(_vrBackTexture, crop, _rect);
        }
        float _pageTransitionStarted = -100f;
        // Draws onboarding or the selected page and commits the reporting choice on Home.
        void DrawMenu(bool cast)
        {
            if (_rect.width < 10) ComputeRect();
            if (Event.current.type == EventType.Layout && _pendingNav.HasValue)
            {
                if (_nav != _pendingNav.Value)
                {
                    _pageTransitionStarted = Time.unscaledTime;
                    _sectionGeneration++;
                    _langOpen = _pendingNav.Value == -4 && _settingsAnchor == "Core.language";
                    if (_pendingNav.Value != -4) _settingsAnchor = null;
                }
                _nav = _pendingNav.Value;
                if (_nav == -4 || (_nav >= 0 && _nav < _pages.Count)) _selectedConfig = _nav;
                _pendingNav = null;
                _scrollPage = Vector2.zero;
                _pcScrollVelocity = 0f; _pcScrollExpectedValid = false; _pcBarDragging = false;
                _pcContentTracking = _pcContentDragging = false;
                MenuStyle.ClearLayout();
                ResetVrFocus();
            }
            UI.Scale = Mathf.Min(_rect.width / 600f, _rect.height / 660f);
            float unit = UI.Scale;
            UI.FontFor(true)?.RequestCharactersInTexture("v" + (Log.PluginVersion ?? "?") + " · Test", UI.Px(13), FontStyle.Normal);
            float margin = 22f * unit;
            var ev = Event.current;
            Rect dragRect = new Rect(_rect.x, _rect.y, _rect.width, 58f * unit);
            if (ev.type == EventType.MouseDown && ev.button == 0 && dragRect.Contains(ev.mousePosition))
            { _dragging = true; _dragSettling = false; _dragTarget = _rect.position; _dragOff = ev.mousePosition - _rect.position; ev.Use(); }
            if (_dragging && ev.type == EventType.MouseDrag)
            {
                _dragTarget.x = Mathf.Clamp(ev.mousePosition.x - _dragOff.x, 10f * unit, Mathf.Max(10f * unit, Screen.width - _rect.width - 10f));
                _dragTarget.y = Mathf.Clamp(ev.mousePosition.y - _dragOff.y, 0f, Mathf.Max(0f, Screen.height - _rect.height));
                ev.Use();
            }
            if (_dragging && ev.type == EventType.MouseUp) { _dragging = false; _dragSettling = true; ev.Use(); }

            Color previousColor = GUI.color;
            GUISkin previousSkin = GUI.skin;
            Color previousContent = GUI.contentColor;
            Color previousBackground = GUI.backgroundColor;
            bool previousEnabled = GUI.enabled;
            GUI.contentColor = GUI.backgroundColor = Color.white;
            GUI.enabled = _vrKeyboardTarget == null;
            GUI.color = new Color(1f, 1f, 1f, cast ? 1f : Mathf.Clamp01(_animT));
            try
            {
                var tutorialVr = GorillaInterface.Instance;
                bool showTutorial = _layoutTutorial;
                var reporter = CrashReporter.Instance;
                bool showConsent = _layoutConsent;
                int radius = Mathf.RoundToInt(WindowRadius * unit);
                UI.DrawShadow(_rect, radius, 5f * unit, 0.20f);
                UI.DrawOutline(_rect, new Color(Theme.Text.r, Theme.Text.g, Theme.Text.b, !MenuStyle.LegacyGlass && !MenuStyle.Light ? .065f : .16f), radius, 1f);
                Color panelFill = MenuStyle.Panel;
                if (!MenuStyle.LegacyGlass && !MenuStyle.FastInterface) panelFill.a = MenuStyle.Light ? .37f : .72f;
                else if (cast) panelFill.a = 1f;
                if (cast || !FrostedBackdrop.Draw(_rect, panelFill, radius))
                    UI.DrawGlass(_rect, panelFill, radius, panel: true);
                GUI.Label(new Rect(_rect.x + margin, _rect.y + 15f * unit, _rect.width - margin * 2f, 32f * unit),
                    Log.PluginName ?? "UltimateMenu", UI.SharedSty(Theme.Text, 18, true, TextAnchor.MiddleCenter));

                if (showTutorial) { if (tutorialVr != null) DrawFirstRunTutorial(tutorialVr, margin, unit); return; }
                if (_layoutLanguage) { DrawFirstRunLanguage(margin, unit); return; }
                if (showConsent) { DrawCrashConsent(margin, unit); return; }

                if (_nav == -1 && ev.type == EventType.Repaint && _crashConsentChoice.HasValue && reporter != null)
                {
                    reporter.SetEnabled(_crashConsentChoice.Value);
                    _crashConsentChoice = null;
                }

                bool restartPrompt = !_dismissRestartPrompt && Log.DownloadStatusKey == "Release.Restart";
                bool menuInputEnabled = GUI.enabled;
                if (restartPrompt) GUI.enabled = false;

                Rect bar = new Rect(_rect.x + margin, _rect.y + 58f * unit, _rect.width - margin * 2f, 44f * unit);
                UI.DrawGlass(bar, MenuStyle.Surface, Mathf.RoundToInt(22f * unit));
                int activeTab = _nav == -1 ? 0 : _nav == -2 || _nav >= 0 ? 1 : 2; // a mod page belongs to the mods tab
                string[] labels = { I18n.T("Core.tab_home"), I18n.T("Core.tab_modes"), I18n.T("Core.vr_settings") };
                float tabWidth = (bar.width - 6f * unit) / 3f;
                float selectedPosition = MenuStyle.Animate("navigation-tab", activeTab, 20f);
                Rect selectedTab = new Rect(bar.x + 3f * unit + tabWidth * selectedPosition,
                    bar.y + 3f * unit, tabWidth, bar.height - 6f * unit);
                UI.DrawGlass(selectedTab, Theme.Accent, Mathf.RoundToInt(selectedTab.height * 0.5f));
                for (int i = 0; i < 3; i++)
                {
                    Rect tab = new Rect(bar.x + 3f * unit + tabWidth * i, bar.y + 3f * unit, tabWidth, bar.height - 6f * unit);
                    GUI.Label(tab, labels[i], UI.SharedSty(i == activeTab ? MenuStyle.OnAccent : Theme.Text, 11, i == activeTab, TextAnchor.MiddleCenter));
                    if (ControlButton(tab, new GUIContent("", labels[i]), GUIStyle.none)) NavigateTo(i == 0 ? -1 : i == 1 ? -2 : -4);
                }
                float footerHeight = FooterHeight(unit);
                Rect content = new Rect(_rect.x + margin, _rect.y + 118f * unit, _rect.width - margin * 2f,
                    _rect.height - 118f * unit - footerHeight - 10f * unit);
                float pageProgress = Mathf.Clamp01((Time.unscaledTime - _pageTransitionStarted) / 0.22f);
                float pageEase = 1f - Mathf.Pow(1f - pageProgress, 3f);
                Color pageColor = GUI.color;
                bool pageEnabled = GUI.enabled;
                GUI.color = new Color(pageColor.r, pageColor.g, pageColor.b, pageColor.a * pageEase);
                GUI.enabled = pageEnabled && pageProgress >= 0.35f;
                content.y += (1f - pageEase) * 10f * unit;
                BeginLabelColumn();
                GUILayout.BeginArea(content);
                try
                {
                    if (_nav == -2) DrawModes(content);
                    else if (_nav == -4) DrawPreferences(content);
                    else if (_nav == -3)
                    {
                        Section(I18n.T("Core.vr_settings"));
                        Label(I18n.T("Core.glass_select_mod"), Theme.Dim, 12);
                        Space(12);
                        if (Btn(I18n.T("Core.mods_list"))) NavigateTo(-2);
                    }
                    else if (_nav >= 0 && _nav < _pages.Count) DrawActivePage(_pages[_nav], content);
                    else DrawHome(content);
                }
                finally { GUILayout.EndArea(); GUI.color = pageColor; GUI.enabled = pageEnabled; }

                DrawFooter(margin, unit);
                GUI.enabled = menuInputEnabled;
                if (restartPrompt) DrawRestartPrompt();

            }
            finally
            {
                GUI.color = previousColor;
                GUI.skin = previousSkin;
                _scrollSkinStack.Clear();
                GUI.contentColor = previousContent;
                GUI.backgroundColor = previousBackground;
                GUI.enabled = previousEnabled;
            }
        }

        long _clockMinute=-1;
        string _clockText="";
        string FooterClock()
        {
            DateTime now=DateTime.Now;
            long minute=now.Ticks/TimeSpan.TicksPerMinute;
            if(minute!=_clockMinute){_clockMinute=minute;_clockText=now.ToString("H'h'mm",System.Globalization.CultureInfo.InvariantCulture);}
            return _clockText;
        }
        internal static Color ReleaseVersionColor(int comparison)
            => comparison > 0 ? new Color(.76f, .55f, 1f)
                : comparison < 0 ? new Color(1f, .6f, .2f) : Theme.Text;

        bool _dismissRestartPrompt;

        const float FooterRow = 32f; // shared by the key, the version and the clock
        static float FooterHeight(float unit) => Mathf.Max(40f * unit, UI.Px(13f) + 16f * unit);
        void DrawFooter(float margin, float unit)
        {
            float y = _rect.yMax - FooterHeight(unit);
            DrawVersionFooter(y, unit);
            GUI.Label(new Rect(_rect.x + margin, y, 150f * unit, FooterRow * unit),
                KeyLayout.Display(_keyMenu) + "  ·  " + I18n.T("Core.close_footer"), UI.SharedSty(Theme.Dim, 9));
            GUI.Label(new Rect(_rect.xMax - margin - 76f * unit, y, 76f * unit, FooterRow * unit), FooterClock(), UI.SharedSty(Theme.Text, 11, false, TextAnchor.MiddleRight));
        }
        static readonly Action<GUIStyle> FooterText = style =>
        {
            style.padding = new RectOffset(0, 0, 0, 0);
            style.margin = new RectOffset(0, 0, 0, 0);
            style.wordWrap = false;
            style.clipping = TextClipping.Overflow;
        };
        void DrawVersionFooter(float y, float unit)
        {
            bool test = Log.ReleaseStatusKey == "Release.Test";
            bool outdated = Log.ReleaseStatusKey == "Release.Update";
            Color color = ReleaseVersionColor(test ? 1 : outdated ? -1 : 0);
            string text = "v" + (Log.PluginVersion ?? "?") + (test ? " · Test" : "");
            if (Log.DownloadStatusKey.Length > 0) text = I18n.T(Log.DownloadStatusKey);
            var style = UI.SharedSty(color, 13, true, TextAnchor.MiddleCenter);
            var keyStyle = UI.SharedSty(Theme.Dim, 9);
            string keyText = KeyLayout.Display(_keyMenu) + "  ·  " + I18n.T("Core.close_footer");
            float minX = _rect.x + 22f * unit + Mathf.Max(150f * unit, keyStyle.CalcSize(new GUIContent(keyText)).x) + 12f * unit;
            float maxX = _rect.xMax - 22f * unit - 76f * unit - 12f * unit;
            float available = Mathf.Max(10f, maxX - minX);
            bool ready = Log.DownloadStatusKey == "Release.Restart";
            bool showAction = outdated || ready;
            float iconSize = showAction ? 24f * unit : 0f;
            float gap = showAction ? 6f * unit : 0f;
            // Fit the full status in its reserved footer area, including the download icon.
            while (style.fontSize > 9 && style.CalcSize(new GUIContent(text)).x + iconSize + gap > available)
                style = UI.SharedSty(color, 13, true, TextAnchor.MiddleCenter, 0, style.fontSize - 1);
            style = UI.Variant(style, 3, default, FooterText);
            float width = Mathf.Ceil(style.CalcSize(new GUIContent(text)).x) + 4f * unit;
            float total = width + iconSize + gap;
            float left = Mathf.Clamp(_rect.center.x - total * .5f, minX, Mathf.Max(minX, maxX - total));
            float labelHeight = Mathf.Max(style.CalcHeight(new GUIContent(text), width), 28f * unit);
            float rowHeight = Mathf.Max(labelHeight, FooterRow * unit);
            Rect versionLink = new Rect(left, y, width, rowHeight);
            GUI.Label(versionLink, text, style);
            if (ControlButton(versionLink, new GUIContent("", "GitHub"), GUIStyle.none))
                Application.OpenURL("https://github.com/MATTRAX64/UltimateMenu");
            if (showAction)
            {
                Rect icon = new Rect(left + width + gap, y + (rowHeight - iconSize) * .5f, iconSize, iconSize);
                Color old = GUI.color;
                GUI.color = new Color(color.r, color.g, color.b, old.a);
                try { DrawMenuIcon(icon, NavigationIcon(ready ? "Restart" : "Download")); }
                finally { GUI.color = old; }
                if (Log.DownloadStatusKey != "Release.Downloading" && ControlButton(icon, new GUIContent("", I18n.T(ready ? "Release.RestartNow" : "Release.Download")), GUIStyle.none))
                {
                    if (ready) { if (ReleaseUpdater.RestartAfterUpdate()) Application.Quit(); }
                    else Log.DownloadUpdate();

                }
            }
        }

        void DrawRestartPrompt()
        {
            if (_dismissRestartPrompt || Log.DownloadStatusKey != "Release.Restart") return;
            float unit = UI.Scale;
            var box = new Rect(_rect.center.x - 180f * unit, _rect.yMax - 135f * unit, 360f * unit, 88f * unit);
            var fill = MenuStyle.Panel;
            fill.a = 1f;
            int radius = Mathf.RoundToInt(MenuStyle.Radius * unit);
            UI.DrawOutline(box, new Color(Theme.Text.r, Theme.Text.g, Theme.Text.b, .16f), radius, 1f);
            UI.DrawRounded(box, fill, radius);
            GUI.Label(new Rect(box.x, box.y, box.width, 36f * unit),
                I18n.T("Release.RestartNow"), UI.SharedSty(Theme.Text, 13, true, TextAnchor.MiddleCenter));
            var no = new Rect(box.x + 12f * unit, box.y + 40f * unit, 164f * unit, 36f * unit);
            var yes = new Rect(no.xMax + 8f * unit, no.y, no.width, no.height);
            bool decline = ButtonAt(no, I18n.T("Crash.ConsentNo"), false), accept = ButtonAt(yes, I18n.T("Crash.ConsentYes"), true);
            if (decline)
            {
                _dismissRestartPrompt = true;
                CancelVrInput();
            }
            if (accept && ReleaseUpdater.RestartAfterUpdate()) Application.Quit();
        }

        GUISkin GetScrollSkin()
        {
            if (_scrollSkin != null && Mathf.Approximately(_scrollSkinScale, UI.Scale)) return _scrollSkin;
            if (_scrollSkin != null) Destroy(_scrollSkin);
            _scrollSkin = Instantiate(GUI.skin);
            _scrollSkin.hideFlags = HideFlags.HideAndDontSave;
            _scrollSkinScale = UI.Scale;
            int radius = Mathf.Max(3, Mathf.RoundToInt(4f * UI.Scale));
            int size = radius * 2 + 4;
            var track = new GUIStyle(GUIStyle.none)
            {
                name = "verticalScrollbar",
                fixedWidth = Mathf.Max(8f, 9f * UI.Scale),
                stretchHeight = true,
                margin = new RectOffset(Mathf.RoundToInt(10f * UI.Scale), 0, 2, 2),
                border = new RectOffset(radius, radius, radius, radius)
            };
            var thumb = new GUIStyle(GUIStyle.none)
            {
                name = "verticalScrollbarThumb",
                stretchHeight = true,
                border = new RectOffset(radius, radius, radius, radius)
            };
            var trackTexture = UI.MakeRoundedTex(Color.Lerp(Theme.BG, Theme.Text, 0.07f), size, size, radius);
            var thumbTexture = UI.MakeRoundedTex(Color.Lerp(Theme.BG3, Theme.Text, 0.35f), size, size, radius);
            var hoverTexture = UI.MakeRoundedTex(Color.Lerp(Theme.BG3, Theme.Text, 0.55f), size, size, radius);
            var activeTexture = UI.MakeRoundedTex(Theme.Accent, size, size, radius);
            track.normal.background = track.hover.background = track.active.background = track.focused.background = trackTexture;
            thumb.normal.background = thumb.onNormal.background = thumbTexture;
            thumb.hover.background = thumb.onHover.background = hoverTexture;
            thumb.active.background = thumb.onActive.background = activeTexture;
            thumb.focused.background = thumb.onFocused.background = hoverTexture;
            _scrollSkin.verticalScrollbar = track;
            _scrollSkin.verticalScrollbarThumb = thumb;
            _scrollSkin.verticalScrollbarUpButton = new GUIStyle(GUIStyle.none) { fixedHeight = 0f, stretchHeight = false };
            _scrollSkin.verticalScrollbarDownButton = new GUIStyle(GUIStyle.none) { fixedHeight = 0f, stretchHeight = false };
            return _scrollSkin;
        }

        float _pcScrollVelocity, _pcScrollExpected;
        float _pcBarVelocity, _pcBarPosition, _pcBarSampleTime;
        bool _pcBarDragging;
        int _pcScrollFrame = -1;
        bool _pcScrollExpectedValid;
        const float WheelSpeed = 260f; // the same on every page
        Vector2 SmoothPcScroll(Vector2 scroll, Rect outerRect)
        {
            if (_vrInDraw) { _pcScrollVelocity = 0f; _pcScrollExpectedValid = false; return scroll; }
            var ev = Event.current;
            Rect viewport = new Rect(GUIUtility.GUIToScreenPoint(Vector2.zero), outerRect.size);
            Vector2 mouse = GUIUtility.GUIToScreenPoint(ev.mousePosition);
            if (MenuStyle.FastInterface)
            {
                _pcScrollVelocity = 0f; _pcScrollExpectedValid = false;
                if (ev.type == EventType.ScrollWheel && viewport.Contains(mouse))
                {
                    scroll.y = Mathf.Max(0f, scroll.y + ev.delta.y * (WheelSpeed / 9f) * UI.Scale);
                    ev.Use();
                }
                return scroll;
            }
            if (ev.type == EventType.MouseDown) { _pcScrollVelocity = 0f; _pcScrollExpectedValid = false; }
            if (ev.type == EventType.ScrollWheel && viewport.Contains(mouse))
            {
                _pcScrollVelocity = Mathf.Clamp(_pcScrollVelocity + ev.delta.y * WheelSpeed * UI.Scale, -4000f * UI.Scale, 4000f * UI.Scale);
                _pcScrollExpectedValid = false;
                ev.Use();
            }
            if (!_pcBarDragging && !_pcContentTracking && ev.type == EventType.Layout && _pcScrollFrame != Time.frameCount)
            {
                _pcScrollFrame = Time.frameCount;
                if (_pcScrollExpectedValid && Mathf.Abs(scroll.y - _pcScrollExpected) > 1f) _pcScrollVelocity = 0f;
                float decay = Mathf.Exp(-9f * Mathf.Min(Time.unscaledDeltaTime, 0.05f));
                scroll.y = Mathf.Max(0f, scroll.y + _pcScrollVelocity * (1f - decay) / 9f);
                _pcScrollVelocity *= decay;
                if (Mathf.Abs(_pcScrollVelocity) < 5f || scroll.y <= 0f) _pcScrollVelocity = 0f;
                _pcScrollExpected = scroll.y; _pcScrollExpectedValid = true;
            }
            return scroll;
        }

        Vector2 BeginCustomScroll(Vector2 scroll, Rect outerRect, float measuredContentH)
        {
            // Unity measures the full layout, including wrapped labels and dynamic mod controls.
            // Preserve Unity input handling; only the scrollbar visuals are customized.
            GUISkin scrollSkin = GetScrollSkin();
            _scrollSkinStack.Push(GUI.skin);
            GUI.skin = scrollSkin;
            EventType inputType = Event.current.type;
            if (!_vrInDraw && inputType == EventType.MouseDown && Event.current.button == 0)
            {
                Rect viewport = new Rect(GUIUtility.GUIToScreenPoint(Vector2.zero), outerRect.size);
                Vector2 mouse = GUIUtility.GUIToScreenPoint(Event.current.mousePosition);
                _pcBarDragging = viewport.Contains(mouse) && mouse.x >= viewport.xMax - 22f * UI.Scale;
                _pcBarVelocity = 0f; _pcBarPosition = scroll.y; _pcBarSampleTime = Time.unscaledTime;
            }
            scroll = HandlePcContentGesture(scroll, outerRect);
            scroll = SmoothPcScroll(scroll, outerRect);
            scroll = BeginVrScrollState(scroll);
            scroll = GUILayout.BeginScrollView(scroll, false, true, GUIStyle.none, GUI.skin.verticalScrollbar,
                GUILayout.Width(outerRect.width), GUILayout.Height(outerRect.height));
            if (!_vrInDraw && _pcBarDragging)
            {
                _pcScrollExpectedValid = false;
                if (inputType == EventType.MouseDrag)
                {
                    float dt = Mathf.Max(0.001f, Time.unscaledTime - _pcBarSampleTime);
                    float speed = Mathf.Clamp((scroll.y - _pcBarPosition) / dt, -4000f * UI.Scale, 4000f * UI.Scale);
                    _pcBarVelocity = Mathf.Lerp(_pcBarVelocity, speed, 1f - Mathf.Exp(-dt / 0.04f));
                    _pcBarPosition = scroll.y; _pcBarSampleTime = Time.unscaledTime;
                }
                if (inputType == EventType.MouseUp || inputType == EventType.Ignore)
                {
                    _pcBarDragging = false;
                    _pcScrollVelocity = Time.unscaledTime - _pcBarSampleTime < 0.1f ? _pcBarVelocity : 0f;
                }
            }
            // Keep the glass rim and shadow inside the scroll viewport on both sides.
            int inset = Mathf.CeilToInt(12f * UI.Scale);
            GUILayout.BeginVertical(UI.Spaced(0, inset, inset), GUILayout.ExpandWidth(true));
            return scroll;
        }

        float EndCustomScroll(Vector2 scroll, Rect outerRect, ref float contentHRef, int scrollId)
        {
            GUILayout.Space(12f * UI.Scale);
            GUILayout.EndVertical();
            if (Event.current.type == EventType.Repaint)
                contentHRef = GUILayoutUtility.GetLastRect().height;
            GUILayout.EndScrollView();
            EndVrScrollState();
            GUI.skin = _scrollSkinStack.Pop();
            return contentHRef;
        }

        void DrawHome(Rect outerRect)
        {
            _scrollPage = BeginCustomScroll(_scrollPage, outerRect, _homeContentH);
            Space(4);
            Label(I18n.T("Core.glass_welcome"), Theme.Text, 25, true);
            Space(20);
            DrawHomeOverview(_pages.Count, _pages.Count(page => !page.HasActivation || page.Enabled)); // a page without a switch is always on
            Space(18);
            DrawHomeShortcut(1, I18n.T("Core.mods_list"), I18n.T("Core.glass_mods_hint"), -2);
            Space(8);
            DrawHomeShortcut(2, I18n.T("Core.glass_general_settings"), I18n.T("Core.glass_settings_hint"), -4);
            Space(18);
            Label(I18n.T("Core.quick_access"), Theme.Dim, 9);
            Space(6);

            DrawQuickMod("UltimateMenu - Multijoueur");
            DrawQuickMod("Lumo.Title");
            DrawQuickAction(I18n.T("Core.quick_theme"), ThemeName(Theme.Current), () => { _settingsAnchor = "Core.quick_theme"; NavigateTo(-4); }, Theme.Current == ThemePreset.Clair ? 12 : 13);
            ExpandableSection(I18n.T("Core.home_news"), string.IsNullOrEmpty(Log.PublishedVersion) ? "" : "v" + Log.PublishedVersion, ref _newsOpen, () =>
            {
                bool hasNotes = !string.IsNullOrWhiteSpace(Log.ReleaseNotes);
                if (hasNotes) DrawReleaseMarkdown(Log.ReleaseNotes, I18n.T("Core.home_news"));
                else Label(I18n.T("Core.home_news_empty"), Theme.Dim, 10);
            });
            DrawSupporters();
            EndCustomScroll(_scrollPage, outerRect, ref _homeContentH, 1);
        }

        // A main mod: the switch turns it on, the rest of the line opens its page.
        void DrawQuickMod(string title)
        {
            int index = _pages.FindIndex(page => page.Title == title);
            if (index < 0) return;
            var mod = _pages[index];
            Rect row = GUILayoutUtility.GetRect(GUIContent.none, UI.RowStyle, GUILayout.Height(39f * UI.Scale), GUILayout.ExpandWidth(true));
            UI.DrawGlass(row, MenuStyle.Surface, Mathf.RoundToInt(row.height * 0.5f));
            DrawMenuIcon(new Rect(row.x + 12f * UI.Scale, row.center.y - 9f * UI.Scale, 18f * UI.Scale, 18f * UI.Scale), NavigationIcon(ModIconNames[title]));
            float arrow = 14f * UI.Scale, right = row.xMax - 12f * UI.Scale - arrow;
            var toggle = new Rect(right - 58f * UI.Scale, row.center.y - 11.5f * UI.Scale, 46f * UI.Scale, 23f * UI.Scale);
            GUI.Label(new Rect(row.x + 39f * UI.Scale, row.y, toggle.x - row.x - 45f * UI.Scale, row.height), I18n.T(title), UI.SharedSty(Theme.Text, 10, false, TextAnchor.MiddleLeft));
            UI.DrawChevron(new Rect(right, row.center.y - arrow * .5f, arrow, arrow), 0f, Theme.Text);
            if (mod.HasActivation)
            {
                DrawSwitchAt(toggle, mod.Enabled);
                if (ControlButton(toggle, new GUIContent("", title + ": quick toggle"), GUIStyle.none))
                {
                    mod.Enabled = !mod.Enabled;
                    SoundFX.PlaySound(mod.Enabled ? "Aigue" : "Grave");
                }
            }
            bool open = ControlButton(new Rect(row.x, row.y, toggle.x - row.x - 4f * UI.Scale, row.height), new GUIContent("", title + ": quick"), GUIStyle.none);
            if (ControlButton(new Rect(toggle.xMax + 4f * UI.Scale, row.y, row.xMax - toggle.xMax - 4f * UI.Scale, row.height), new GUIContent("", title + ": quick settings"), GUIStyle.none) || open) NavigateTo(index);
        }

        void DrawQuickAction(string label, string value, Action action, int icon = -1)
        {
            Rect row = GUILayoutUtility.GetRect(GUIContent.none, UI.RowStyle, GUILayout.Height(39f * UI.Scale), GUILayout.ExpandWidth(true));
            UI.DrawGlass(row, MenuStyle.Surface, Mathf.RoundToInt(row.height * 0.5f));
            if (icon >= 0) DrawMenuIcon(new Rect(row.x + 12f * UI.Scale, row.center.y - 9f * UI.Scale, 18f * UI.Scale, 18f * UI.Scale), icon);
            GUI.Label(new Rect(row.x + (icon >= 0 ? 39f : 13f) * UI.Scale, row.y, row.width * 0.4f - 26f * UI.Scale, row.height), label, UI.SharedSty(Theme.Text, 10, false, TextAnchor.MiddleLeft));
            float arrow = 14f * UI.Scale, right = row.xMax - 12f * UI.Scale - arrow;
            UI.DrawChevron(new Rect(right, row.center.y - arrow * .5f, arrow, arrow), 0f, Theme.Text);
            GUI.Label(new Rect(row.x + row.width * 0.4f, row.y, right - 10f * UI.Scale - row.x - row.width * 0.4f, row.height), value, UI.SharedSty(Theme.Dim, 10, false, TextAnchor.MiddleRight));
            if (ControlButton(row, new GUIContent("", label), GUIStyle.none)) action();
        }

        void DrawHomeShortcut(int icon, string title, string subtitle, int target)
        {
            Rect row = GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none, GUILayout.Height(76f * UI.Scale), GUILayout.ExpandWidth(true));
            bool hover = row.Contains(Event.current.mousePosition);
            UI.DrawGlass(row, hover ? MenuStyle.Raised : MenuStyle.Surface, Mathf.RoundToInt(20f * UI.Scale));
            float size = 30f * UI.Scale;
            var image = new Rect(row.x + 18f * UI.Scale, row.center.y - size * 0.5f, size, size);
            DrawMenuIcon(image, icon);
            float x = image.xMax + 16f * UI.Scale;
            GUI.Label(new Rect(x, row.y + 13f * UI.Scale, row.xMax - x - 30f * UI.Scale, 25f * UI.Scale), title, UI.SharedSty(Theme.Text, 13, true));
            GUI.Label(new Rect(x, row.y + 39f * UI.Scale, row.xMax - x - 30f * UI.Scale, 23f * UI.Scale), subtitle, UI.SharedSty(Theme.Dim, 10));
            DrawMenuIcon(new Rect(row.xMax - 30f * UI.Scale, row.center.y - 9f * UI.Scale, 18f * UI.Scale, 18f * UI.Scale), 3, 180f);
            if (ControlButton(row, new GUIContent("", title), GUIStyle.none)) NavigateTo(target);
        }

        static readonly string[] GlassLooks = { "1.9", "1.7" };
        string _settingsAnchor;
        bool _newsOpen;
        bool _settingsWaitingKey, _settingsBold;
        string? _settingsLastKey;
        void DrawPreferences(Rect outerRect)
        {
            _scrollSettings = BeginCustomScroll(_scrollSettings, outerRect, _settingsContentH);

            Section(I18n.T("Core.personalization"));
            BeginCard();
            float scale = UI.Scale;
            var sizeStyle = UI.SharedSty(Theme.Text, 10, false, TextAnchor.MiddleLeft);
            var scaleStyle = UI.SharedSty(Theme.Text, 10, true, TextAnchor.MiddleCenter);
            string sizeLabel = I18n.T("Core.size_label");
            string scaleLabel = _scale.ToString("0.0x");
            float buttonSize = StandardRoundBtnSize;
            float gap = 6f * scale;
            float valueWidth = Mathf.Max(40f * scale, scaleStyle.CalcSize(new GUIContent(scaleLabel)).x);
            float rowHeight = Mathf.Max(buttonSize, sizeStyle.lineHeight + 4f * scale);
            Rect row = GUILayoutUtility.GetRect(0f, rowHeight, GUILayout.ExpandWidth(true));
            // Buttons on the right edge, like the other rows.
            Rect plus = new Rect(row.xMax - buttonSize, row.center.y - buttonSize * .5f, buttonSize, buttonSize);
            Rect value = new Rect(plus.x - gap - valueWidth, row.y, valueWidth, row.height);
            Rect minus = new Rect(value.x - gap - buttonSize, plus.y, buttonSize, buttonSize);
            DrawSingleLineLabel(new Rect(row.x, row.y, Mathf.Max(0f, minus.x - gap - row.x), row.height), Caption(sizeLabel), sizeStyle);
            DrawSingleLineLabel(value, scaleLabel, scaleStyle);
            bool decrease = IconButton(minus, 5, "-");
            bool increase = IconButton(plus, 6, "+");
            if (decrease || increase)
            {
                _scale = Mathf.Clamp(_scale + (increase ? .1f : -.1f), .5f, 2f);
                MenuPrefs.SetFloat("MUM_UIScale", _scale);
                MenuPrefs.Save();
                ComputeRect();
                SoundFX.PlaySound(increase ? "Aigue" : "Grave");
            }
            Space(4);
            UI.TextScale = Slider(I18n.T("Core.text_size"), UI.TextScale, .5f, 1.5f, "0.00x", 120f);
            Space(4);
            if (Event.current.type == EventType.Layout)
            {
                _settingsWaitingKey = WaitingKey;
                _settingsBold = UI.HasBold(UI.FontFamily);
                _settingsLastKey = _keyHistory.Count > 0 ? _keyHistory[0] : null;
            }
            if (_settingsWaitingKey) { Label(I18n.T("Core.waiting_key"), Theme.Accent, 12, true); if (Btn(I18n.T("Core.cancel"), TB3, Color.white)) { WaitingKey = false; RebindTarget = null; } }
            else { if (RebindBtn(I18n.T("Core.menu_key"), _keyMenu)) StartRebind("KeyMenu"); }
            if (_settingsLastKey != null) { Space(4); Label(I18n.T("Core.last_key") + " " + _settingsLastKey, Theme.Accent, 10, true); }
            Space(4);
            SoundFX.Volume = Slider(I18n.T("Core.sound_volume_label"), SoundFX.Volume, 0f, 1f, "0.00", 120f);
            EndCard();

            Section(I18n.T("Category.Apparence"));
            BeginCard();
            Label(I18n.T("Core.quick_theme"), Theme.Text, 11, true);
            if (Event.current.type == EventType.Repaint) ScrollToAnchor(I18n.T("Core.quick_theme"), GUILayoutUtility.GetLastRect().y);
            DrawThemeChoices();
            EndCard();

            BeginCard();
            Label(I18n.T("Core.glass_look"), Theme.Text, 11, true);
            int look = MenuStyle.FastInterface ? -1 : MenuStyle.LegacyGlass ? 1 : 0;
            int chosenLook = ModePicker(GlassLooks, look, 2);
            // The blur below appears or goes away: done before the next drawing.
            if (chosenLook != look) Later(() =>
            {
                MenuStyle.LegacyGlass = chosenLook == 1;
                MenuPrefs.SetInt("MUM_LegacyGlass", chosenLook);
                if (MenuStyle.FastInterface) { MenuStyle.FastInterface = false; MenuPrefs.SetInt("MUM_FastInterface", 0); }
                MenuPrefs.Save();
            });
            if (!MenuStyle.LegacyGlass && !MenuStyle.FastInterface)
            {
                Space(6);
                Label(I18n.T("Core.blur_strength"), Theme.Text, 11, true);
                // The blur really has four steps, so it gets four buttons.
                string[] steps = { I18n.T("Core.blur_light"), I18n.T("Core.blur_medium"), I18n.T("Core.blur_strong"), I18n.T("Core.blur_max") };
                int blur = ModePicker(steps, MenuBlur.Level, steps.Length);
                if (blur != MenuBlur.Level) MenuBlur.Level = blur;
            }
            EndCard();

            ExpandableSection(I18n.T("Core.language"), LangName(I18n.Current), ref _langOpen, () =>
            {
                var grid = GUILayoutUtility.GetRect(1f, 37f * UI.Scale * (LanguageFlags.Length / 2), GUILayout.ExpandWidth(true));
                Lang selected = DrawLanguageGrid(grid, I18n.Current, "settings-language");
                if (selected != I18n.Current) I18n.Current = selected;
            });

            ExpandableSection(I18n.T("Core.font_family"), UI.FontFamilies[UI.FontFamily], ref _fontOpen, () =>
            {
                const int columns = 3;
                for (int first = 0; first < UI.FontFamilies.Length; first += columns)
                {
                    GUILayout.BeginHorizontal();
                    for (int family = first; family < Mathf.Min(first + columns, UI.FontFamilies.Length); family++)
                    {
                        if (family > first) GUILayout.Space(8f * UI.Scale);
                        if (Btn(UI.FontFamilies[family], UI.FontFamily == family ? TA : TB3, Theme.Text, font: UI.FontForFamily(family, true))) UI.FontFamily = family;
                    }
                    GUILayout.EndHorizontal();
                }
                if (!_settingsBold) return;
                bool bold = Toggle(I18n.T("Core.bold_text_label"), Theme.BoldText, 150f);
                if (bold != Theme.BoldText) Theme.BoldText = bold;
            });

            Antialiasing.Draw(this);
            GorillaOptimizer.Instance?.Dessiner(this);

            // ---- VR interface (in-game menu): settings shown directly in
            // the PC settings, never as a separate mod page. ----
            if (_gorillaInterface != null)
            {
                Space(8);
                _gorillaInterface.DrawSettingsPage(this);
            }

            CrashReporter.Instance?.Draw(this);
            Space(4);
            if (Btn(I18n.T("Core.replay_help"))) _replayHelp = true;
            DrawExplorerButton("", I18n.T("Core.open_data_folder"));
            EndCustomScroll(_scrollSettings, outerRect, ref _settingsContentH, 1);
        }

        internal void DrawExplorerButton(string name, string label = null)
        {
            if (!Btn(label ?? I18n.T("Core.open_folder"))) return;
            try
            {
                string path = System.IO.Path.Combine(ReleaseUpdater.DataFolder, name);
                System.IO.Directory.CreateDirectory(path);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                    Arguments = "\"" + path + "\"",
                    UseShellExecute = true
                })?.Dispose();
            }
            catch (Exception error) { Log.Err("Open UltimateMenu data", error); }
        }

        static readonly string[] LanguageFlags = { "fr", "gb", "de", "es", "it", "pt", "jp", "ru", "nl", "pl", "tr", "ua", "cz", "ro", "se", "dk", "fi", "hu" };
        static readonly string[] ConfirmLanguage = { "Valider", "Confirm", "Bestätigen", "Confirmar", "Conferma", "Confirmar", "決定", "Подтвердить", "Bevestigen", "Potwierdź", "Onayla", "Підтвердити", "Potvrdit", "Confirmă", "Bekräfta", "Bekræft", "Vahvista", "Megerősítés" };
        readonly Texture2D[] _languageFlags = new Texture2D[LanguageFlags.Length];
        Lang _pendingLanguage = I18n.Current;

        Lang DrawLanguageGrid(Rect area, Lang current, string animationKey)
        {
            float unit = UI.Scale;
            Lang choice = current;
            float rowHeight = area.height / (LanguageFlags.Length / 2);
            float half = area.width * .5f;
            float column = MenuStyle.Animate(animationKey + "-column", (int)current % 2, 20f);
            float line = MenuStyle.Animate(animationKey + "-row", (int)current / 2, 20f);
            int radius = Mathf.RoundToInt(rowHeight * .42f);
            for (int i = 0; i < LanguageFlags.Length / 2; i++)
                UI.DrawGlass(new Rect(area.x, area.y + i * rowHeight, area.width, rowHeight - 4f * unit),
                    MenuStyle.Input, radius);
            UI.DrawGlass(new Rect(area.x + column * half + 3f * unit, area.y + line * rowHeight + 2f * unit,
                half - 6f * unit, rowHeight - 8f * unit), Theme.Accent, radius);
            for (int i = 0; i < LanguageFlags.Length; i++)
            {
                Lang lang = (Lang)i;
                var row = new Rect(area.x + i % 2 * half, area.y + i / 2 * rowHeight, half, rowHeight - 4f * unit);
                bool selected = current == lang;
                string label = LangName(lang);
                var text = new Rect(row.x + 12f * unit, row.y, row.width - 52f * unit, row.height);
                var labelStyle = UI.Sty(selected ? MenuStyle.OnAccent : Theme.Text, 10, true, TextAnchor.MiddleLeft);
                labelStyle.font?.RequestCharactersInTexture(label, labelStyle.fontSize, labelStyle.fontStyle);
                if (label.Any(c => labelStyle.font != null && !labelStyle.font.HasCharacter(c)))
                    labelStyle.font = GUI.skin.font;
                GUI.Label(text, label, labelStyle);
                if (_languageFlags[i] == null) _languageFlags[i] = LoadEmbeddedPng("Flags." + LanguageFlags[i]);
                if (_languageFlags[i] != null)
                    GUI.DrawTexture(new Rect(row.xMax - 36f * unit, row.center.y - 8f * unit, 24f * unit, 16f * unit),
                        _languageFlags[i], ScaleMode.ScaleToFit, true);
                if (ControlButton(row, new GUIContent("", label), GUIStyle.none)) choice = lang;
            }
            return choice;
        }

        internal static string LangName(Lang l)
        {
            switch (l)
            {
                case Lang.Fr: return "Français";
                case Lang.En: return "English";
                case Lang.De: return "Deutsch";
                case Lang.Es: return "Español";
                case Lang.It: return "Italiano";
                case Lang.Pt: return "Português";
                case Lang.Ja: return "日本語";
                case Lang.Ru: return "Русский";
                case Lang.Nl: return "Nederlands";
                case Lang.Pl: return "Polski";
                case Lang.Tr: return "Türkçe";
                case Lang.Uk: return "Українська";
                case Lang.Cs: return "Čeština";
                case Lang.Ro: return "Română";
                case Lang.Sv: return "Svenska";
                case Lang.Da: return "Dansk";
                case Lang.Fi: return "Suomi";
                case Lang.Hu: return "Magyar";
                default: return "English";
            }
        }

        static string ThemeName(ThemePreset p)
        {
            if (p != ThemePreset.Custom) return I18n.T(p == ThemePreset.Clair ? "Core.theme_light" : "Core.theme_dark");
            switch (p)
            {
                case ThemePreset.SombreVert: return I18n.T("Core.theme_sombre_vert");
                case ThemePreset.Clair: return I18n.T("Core.theme_clair");
                case ThemePreset.SombreViolet: return I18n.T("Core.theme_sombre_violet");
                case ThemePreset.SombreBleu: return I18n.T("Core.theme_sombre_bleu");
                default: return I18n.T("Core.theme_custom");
            }
        }

        void DrawModes(Rect outerRect)
        {

            _scrollModes = BeginCustomScroll(_scrollModes, outerRect, _modesContentH);

            Space(12);
            Label(I18n.T("Core.mods_list"), Theme.Text, 16, true);
            Space(10);

            float searchH = Mathf.Max(42f * UI.Scale, UI.Px(11) + 20f * UI.Scale);
            GUILayout.BeginHorizontal(GUILayout.Height(searchH));
            Rect searchBg = GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none, GUILayout.ExpandWidth(true), GUILayout.Height(searchH));
            float focus = MenuStyle.Animate("search-focus", GUI.GetNameOfFocusedControl() == "mum_search" ? 1f : 0f);
            UI.DrawGlass(searchBg, Color.Lerp(MenuStyle.Input, MenuStyle.ActiveSurface, focus * .5f), Mathf.RoundToInt(searchH * 0.5f));
            float iconSize = 19f * UI.Scale;
            DrawMenuIcon(new Rect(searchBg.x + 14f * UI.Scale, searchBg.center.y - iconSize * .5f, iconSize, iconSize), 18);
            GUILayout.EndHorizontal();
            Rect searchInner = new Rect(searchBg.x + 44f * UI.Scale, searchBg.y, Mathf.Max(10f, searchBg.width - 54f * UI.Scale - searchH), searchBg.height);
            GUI.SetNextControlName("mum_search");
            var searchFieldStyle = new GUIStyle(GUI.skin.textField)
            {
                fontSize = UI.Px(11),
                fontStyle = FontStyle.Normal,
                font = UI.FontFor(Theme.BoldText),
                alignment = TextAnchor.MiddleLeft,
                normal = { textColor = Theme.Text, background = null },
                focused = { textColor = Theme.Text, background = null },
                hover = { textColor = Theme.Text, background = null },
                active = { textColor = Theme.Text, background = null },
                border = new RectOffset(0, 0, 0, 0),
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0)
            };
            searchFieldStyle.onNormal.textColor = Theme.Text;
            searchFieldStyle.onFocused.textColor = Theme.Text;
            searchFieldStyle.onHover.textColor = Theme.Text;
            searchFieldStyle.onActive.textColor = Theme.Text;
            _search = ControlTextField(searchInner, _search, searchFieldStyle, false);
            if (string.IsNullOrEmpty(_search))
                GUI.Label(searchInner, Caption(I18n.T("Core.search_label")), UI.SharedSty(UI.SecondaryText, 11, false, TextAnchor.MiddleLeft));
            if (!string.IsNullOrEmpty(_search))
            {
                Rect xRect = new Rect(searchBg.x + searchBg.width - searchH, searchBg.y, searchH, searchH);
                if (IconButton(xRect, 7, I18n.T("Core.clear_search")))
                    _search = "";
            }
            Space(10);

            string s = _search.Trim().ToLowerInvariant();
            bool sortPages = Event.current.type == EventType.Layout || _modOrder == null;
            var indices = sortPages ? _modOrder = new List<int>() : _modOrder;
            for (int i = 0; sortPages && i < _pages.Count; i++)
            {
                var p = _pages[i];
                string catDisplay = CategoryNames.Get(p.Category).ToLower();
                string titleDisplay = I18n.T(p.Title).ToLower();
                if (!string.IsNullOrEmpty(s) &&
                    !titleDisplay.Contains(s) &&
                    !catDisplay.Contains(s)) continue;
                indices.Add(i);
            }
            if (sortPages) indices.Sort((a, b) =>
            {
                int topA = _pages[a].TopPlace, topB = _pages[b].TopPlace;
                if (topA != topB) return topA == 0 ? 1 : topB == 0 ? -1 : topA.CompareTo(topB);
                int catCmp = _pages[a].Category.CompareTo(_pages[b].Category);
                return catCmp != 0 ? catCmp : string.Compare(I18n.T(_pages[a].Title), I18n.T(_pages[b].Title), System.StringComparison.OrdinalIgnoreCase);
            });

            bool any = indices.Count > 0;
            int shown = 0;
            MenuCategory lastCategory = (MenuCategory)(-1);
            GUIStyle categoryStyle = null, rowSizeStyle = null, rowStyle = null; // the same for every line
            foreach (int i in indices)
            {
                if (i >= _pages.Count) break;
                var p = _pages[i];

                // The mods placed on top stand alone, without a category name.
                if (p.TopPlace == 0 && p.Category != lastCategory)
                {
                    lastCategory = p.Category;
                    shown++;
                    {
                        Space(shown > 1 ? 8f : 0f);
                        Color catTitleCol = UI.SecondaryText;
                        GUILayout.Label(CategoryNames.Get(p.Category), categoryStyle ??= new GUIStyle(GUI.skin.label)
                        {
                            fontSize = UI.Px(10),
                            fontStyle = FontStyle.Normal,
                            font = UI.FontFor(true),
                            normal = { textColor = catTitleCol }
                        });
                        Space(2);
                    }
                }
                else shown++;

                GUILayout.BeginHorizontal();

                string pTitleDisplay = I18n.T(p.Title);

                float rightReserved = 96f * UI.Scale;
                int modIcon = NavigationIcon(ModIconNames.TryGetValue(p.Title, out string iconName) ? iconName : "Mods");
                int leftPadding = Mathf.RoundToInt(44f * UI.Scale);

                Rect rowRect = GUILayoutUtility.GetRect(new GUIContent(pTitleDisplay),
                    rowSizeStyle ??= new GUIStyle(GUI.skin.button)
                    {
                        fontSize = UI.Px(11),
                        fontStyle = FontStyle.Normal,
                        font = UI.FontFor(Theme.BoldText),
                        padding = new RectOffset(leftPadding, 14, 9, 9),
                        wordWrap = true
                    }, GUILayout.ExpandWidth(true), GUILayout.MinHeight(46 * UI.Scale));

                bool modEnabled = p.Enabled;
                Color rowBg = modEnabled ? MenuStyle.ActiveSurface : MenuStyle.Surface;
                bool rowHover = Event.current != null && rowRect.Contains(Event.current.mousePosition);
                if (rowHover) rowBg = Color.Lerp(rowBg, Theme.Text, 0.06f);
                UI.DrawGlass(rowRect, rowBg, Mathf.RoundToInt(MenuStyle.Radius * UI.Scale));

                Color rowText = Theme.Text;
                rowStyle ??= new GUIStyle(GUI.skin.label)
                {
                    fontSize = UI.Px(11),
                    fontStyle = FontStyle.Normal,
                    font = UI.FontFor(Theme.BoldText),
                    alignment = TextAnchor.MiddleLeft,
                    padding = new RectOffset(leftPadding, Mathf.RoundToInt(rightReserved + 6f * UI.Scale), 9, 9),
                    wordWrap = true,
                    normal = { textColor = rowText }
                };
                float modIconSize = 20f * UI.Scale;
                DrawMenuIcon(new Rect(rowRect.x + 13f * UI.Scale, rowRect.center.y - modIconSize * .5f, modIconSize, modIconSize), modIcon);
                GUI.Label(rowRect, pTitleDisplay, rowStyle);

                Rect stateRect = new Rect(rowRect.xMax - rightReserved + 8f * UI.Scale, rowRect.center.y - 11f * UI.Scale, 42f * UI.Scale, 22f * UI.Scale);
                if(p.HasActivation) DrawSwitchAt(stateRect, modEnabled);
                if (p.HasActivation && ControlButton(stateRect, new GUIContent("", p.Title + ": toggle"), GUIStyle.none))
                {
                    p.Enabled = !modEnabled;
                    SoundFX.PlaySound(p.Enabled ? "Aigue" : "Grave");
                    if (Event.current.type != EventType.Layout && Event.current.type != EventType.Repaint) Event.current.Use();
                }
                DrawMenuIcon(new Rect(rowRect.xMax - 25f * UI.Scale, rowRect.center.y - 8f * UI.Scale, 16f * UI.Scale, 16f * UI.Scale), 3, 180f);
                Rect settingsRect = new Rect(rowRect.x,rowRect.y,Mathf.Max(0f,stateRect.x-rowRect.x-4f*UI.Scale),rowRect.height);
                Rect arrowRect = new Rect(stateRect.xMax+4f*UI.Scale,rowRect.y,rowRect.xMax-stateRect.xMax-4f*UI.Scale,rowRect.height);
                bool openSettings = ControlButton(settingsRect, new GUIContent("", p.Title), GUIStyle.none);
                bool openArrow = ControlButton(arrowRect, new GUIContent("", p.Title + ": settings"), GUIStyle.none);
                if (openSettings || openArrow) NavigateTo(i);

                GUILayout.EndHorizontal();
                Space(4);
            }
            if (!any) { BeginCard(); Label(I18n.T("Core.no_mod_found"), Theme.Dim, 10); EndCard(); }

            EndCustomScroll(_scrollModes, outerRect, ref _modesContentH, 2);
        }

        List<int> _modOrder;
        string _drawingPageTitle;

        void DrawActivePage(Page page, Rect outerRect)
        {
            string backLabel = I18n.T("Core.vr_back_mods");
            var titleStyle = UI.SharedSty(Theme.Text, 22, true, look: UI.OneLine);
            float titleWidth = Mathf.Max(40f, outerRect.width - 195f * UI.Scale);
            string title = I18n.T(page.Title);
            while (titleStyle.fontSize > 11 && titleStyle.CalcSize(new GUIContent(title)).x > titleWidth) titleStyle = UI.SharedSty(Theme.Text, 22, true, look: UI.OneLine, px: titleStyle.fontSize - 1);
            float titleHeight = Mathf.Max(60f * UI.Scale, titleStyle.CalcHeight(new GUIContent(title), titleWidth) + 24f * UI.Scale);
            // Same left and right edges as the cards below (the scrollbar takes 19 units).
            Rect header = new Rect(12f * UI.Scale, 4f * UI.Scale, outerRect.width - 43f * UI.Scale, titleHeight);
            UI.DrawGlass(header, MenuStyle.Surface, Mathf.RoundToInt(18f * UI.Scale));
            float backHeight = 36f * UI.Scale;
            Rect back = new Rect(header.x + 10f * UI.Scale, header.center.y - backHeight * .5f, backHeight, backHeight);
            if (IconButton(back, 3, backLabel)) NavigateTo(-2);
            Color divider = Theme.Text; divider.a = .18f;
            UI.DrawRounded(new Rect(back.xMax + 7f * UI.Scale, header.center.y - 12f * UI.Scale, UI.Scale, 24f * UI.Scale), divider, 0);
            titleStyle = UI.SharedSty(Theme.Text, 22, true, look: UI.OneLine | UI.NoPadding, px: titleStyle.fontSize);
            GUI.Label(new Rect(back.xMax + 20f * UI.Scale, header.y, titleWidth, header.height), title, titleStyle);
            Rect toggle = new Rect(header.xMax - 62f * UI.Scale, header.center.y - 13f * UI.Scale, 48f * UI.Scale, 26f * UI.Scale);
            bool enabled = page.Enabled;
            if(page.HasActivation) DrawSwitchAt(toggle, enabled);
            if (page.HasActivation && ControlButton(toggle, new GUIContent("", I18n.T("Core.vr_mod_enabled")), GUIStyle.none))
            {
                page.Enabled = !enabled;
                SoundFX.PlaySound(page.Enabled ? "Aigue" : "Grave");
            }
            float headerHeight = header.yMax + 3f * UI.Scale;
            Rect body = new Rect(0f, headerHeight, outerRect.width, Mathf.Max(40f, outerRect.height - headerHeight));
            GUILayout.BeginArea(body);
            _scrollPage = BeginCustomScroll(_scrollPage, body, _pageContentH);
            DrawModPresentation(page.Title);

            _drawingPageTitle = page.Title;
            try { page.Draw?.Invoke(this); }
            finally { _drawingPageTitle = null; }

            // Draws the shared settings (same source as VR): every mod
            // that uses RegisterPageWithSettings gets its settings here
            // without any IMGUI code.
            if (page.Settings != null && page.Settings.Count > 0)
            {
                BeginCard();
                foreach (var s in page.Settings)
                {
                    s.DrawPC(this);
                    Space(4);
                }
                EndCard();
            }
            EndCustomScroll(_scrollPage, body, ref _pageContentH, 3);
            GUILayout.EndArea();
        }

        public Texture2D T(Color c) => UI.MakeTex(c);
    }

    // ================================================================
    // GORILLAINTERFACE: in-game VR menu, kept in this file
    // with the rest of the menu.
    // ================================================================
    [DefaultExecutionOrder(10001)]
    public partial class GorillaInterface : MonoBehaviour
    {
        public static GorillaInterface Instance { get; private set; }
        public bool Enabled => true;
        const string PREF_SCALE = "MUM_GI_Scale", PREF_DISTANCE = "MUM_GI_Distance", PREF_ANIMSPEED = "MUM_GI_AnimSpeed", PREF_STICKSENS = "MUM_GI_StickSens";
        const string PREF_SHAKE_THRESHOLD = "MUM_GI_ShakeThreshold", PREF_SHAKE_WINDOW = "MUM_GI_ShakeWindow";
        const float MinUserScale = 0.75f, MaxUserScale = 1.25f, MinDistance = 0.5f, MaxDistance = 1.25f;
        const float MinAnimSpeed = 1f, MaxAnimSpeed = 8f, MinStickSens = 0.3f, MaxStickSens = 0.9f;
        const float MinShakeThreshold = 0.2f, MaxShakeThreshold = 0.9f, MinShakeWindow = 0.1f, MaxShakeWindow = 1f;
        const float StickDeadzone = 0.2f, PanelW = 640f;
        bool _doubleSided; // true when the culling panel shader is available: both faces always exist, each visible only from its own side
        float _userScale = .55f, _spawnDistance = 1f, _animSpeed = 3.5f, _stickSens = 0.6f;
        public bool MenuLeft => MenuPrefs.GetInt("MUM_VR_MenuLeft", 0) == 1;
        public void SetMenuLeft(bool left)
        {
            MenuPrefs.SetInt("MUM_VR_MenuLeft", left ? 1 : 0);
            _shakeState = ShakeState.Neutral; _shakeStateTime = 0f;
        }
        float _shakeThreshold = 0.5f, _shakeWindow = 0.35f, _shakeStateTime;
        readonly float _followSmooth = 8f, _heightOffset = -0.05f;
        enum ShakeState { Neutral, WentDown, WentUp }
        ShakeState _shakeState;
        bool _open, _anchored, _triggerHeld, _backHeld;
        Transform _playerHead;
        bool _openingActive;
        float _openingTime;
        Vector3 _targetPos;
        Quaternion _targetRot;
        GameObject _root;
        RawImage _castImage;
        Image _vrBackdrop;
        // Back side of the VR panel: the UI texture would be mirrored when seen from behind.
        RectTransform _vrBack;
        CanvasGroup _vrBackGroup;
        Image _vrBackOutline, _vrBackFill;
        UnityEngine.UI.Text _vrBackTitle, _vrBackVersion;
        bool _viewingBack, _backReady;
        RawImage _backCast;
        const float BackBorder = 1.5f;
        float _vrWindowRadius = 28f, _vrUnitScale = 1f;
        // The front is drawn into a texture, the back with UI Images. In a linear colour-space project UI vertex colours are not gamma-corrected, so the same colour shows up much lighter on the back.
        static Color UiColor(Color c) => QualitySettings.activeColorSpace == ColorSpace.Linear ? c.linear : c;
        Material _vrPanelMaterial, _vrFrostMaterial;
        Sprite _vrBackdropSprite;
        Vector2 _debugStickL, _debugStickR;
        const float VrCloseDuration = .18f;
        float _vrCloseUntil;
        CanvasGroup _vrRootGroup;
        internal bool ClosingCast => _vrCloseUntil > 0f;
        internal bool CastRequested => (_open || ClosingCast) && _playerHead != null;
        void Awake()
        {
            if (Instance != null && Instance != this) { enabled = false; Destroy(this); return; }
            Instance = this; DontDestroyOnLoad(gameObject); LoadSettings();
            _pointerLeft = MenuPrefs.GetInt("MUM_VR_PointerLeft", 0) == 1;
        }
        void Start()
        {
            _root = new GameObject("UltimateMenu_VR", typeof(RectTransform), typeof(Canvas));
            DontDestroyOnLoad(_root);
            _vrRootGroup = _root.AddComponent<CanvasGroup>();
            var canvas = _root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace; canvas.overrideSorting = true; canvas.sortingOrder = short.MaxValue - 10; // the finger pointer (MenuUI.VrControls.cs) sits just above
            { var sortingLayers = SortingLayer.layers; if (sortingLayers.Length > 0) canvas.sortingLayerID = sortingLayers[sortingLayers.Length - 1].id; } // drawn after every other sorting layer
            _root.GetComponent<RectTransform>().sizeDelta = new Vector2(PanelW, PanelW);
            var backdrop = new GameObject("MenuBackdrop", typeof(RectTransform), typeof(Image));
            backdrop.transform.SetParent(_root.transform, false);
            _vrBackdrop = backdrop.GetComponent<Image>(); _vrBackdrop.raycastTarget = false;
            var roundTexture = UI.MakeRoundedTex(Color.white, 64, 64, 8);
            _vrBackdropSprite = Sprite.Create(roundTexture, new Rect(0f, 0f, 64f, 64f), new Vector2(0.5f, 0.5f),
                100f, 0, SpriteMeshType.FullRect, new Vector4(8f, 8f, 8f, 8f));
            _vrBackdrop.sprite = _vrBackdropSprite; _vrBackdrop.type = Image.Type.Sliced;
            var image = new GameObject("MenuUI", typeof(RectTransform), typeof(RawImage));
            image.transform.SetParent(_root.transform, false);
            _castImage = image.GetComponent<RawImage>(); _castImage.raycastTarget = false;
            // Private material: do not change Unity's shared UI material or other mods.
            var panelShader = VectorGlassUI.FindShader("Hidden/UltimateMenu/PanelCullUI");
            _doubleSided = panelShader != null;
            if (!_doubleSided) Log.Info("PanelCullUI shader not found in the bundle: back face is toggled from script (rebuild liquidglass-ui.bundle to enable the two-sided panel)");
            _vrPanelMaterial = _doubleSided ? new Material(panelShader) { renderQueue = 4000 } : new Material(_castImage.material) { renderQueue = 4000 };
            _vrPanelMaterial.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.LessEqual);
            _castImage.material = _vrPanelMaterial; _vrBackdrop.material = _vrPanelMaterial;
            _vrFrostMaterial = FrostedBackdrop.MakeWorldMaterial();
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += PrepareVrFrost;
            UnityEngine.Rendering.RenderPipelineManager.endCameraRendering += RestoreVrFrost;
            BuildBackFace();
            SetupMenuBody();
            _root.SetActive(false);
            GorillaTagger.OnPlayerSpawned(FindHead); FindHead();
        }
        void PrepareVrFrost(UnityEngine.Rendering.ScriptableRenderContext context, Camera camera)
        {
            if (_vrFrostMaterial != null) _vrFrostMaterial.SetFloat("_SceneReady", 0f);
            if (!CastRequested || camera == null || camera.cameraType != CameraType.Game) return;
            bool glass = _vrFrostMaterial != null && !MenuStyle.LegacyGlass && !MenuStyle.FastInterface, blurred = Lumo.LumoMoteur.Actif != null && Lumo.LumoMoteur.Actif.FlouAllume;
            if (!glass && !blurred) return; // nothing to draw apart
            if (!camera.TryGetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>(out var data)
                || data.renderType != UnityEngine.Rendering.Universal.CameraRenderType.Base) return;
            bool instanced = camera.stereoEnabled && UnityEngine.XR.XRSettings.stereoRenderingMode == UnityEngine.XR.XRSettings.StereoRenderingMode.SinglePassInstanced;
            if (!glass) { MenuBlur.Begin(camera, data, instanced, false); return; }
            if (instanced) _vrFrostMaterial.EnableKeyword("UM_STEREO"); else _vrFrostMaterial.DisableKeyword("UM_STEREO");
            _vrFrostMaterial.SetFloat("_LightTheme", MenuStyle.Light ? 1f : 0f);
            _vrFrostMaterial.SetFloat("_SceneReady", MenuBlur.Begin(camera, data, instanced) ? 1f : 0f);
        }

        void RestoreVrFrost(UnityEngine.Rendering.ScriptableRenderContext context, Camera camera)
        {
            if (camera == null) MenuBlur.End(); else MenuBlur.End(camera);
            if (_vrFrostMaterial != null) _vrFrostMaterial.SetFloat("_SceneReady", 0f);
        }

        internal void PresentCast(RenderTexture texture, Rect crop, Rect menuRect)
        {
            if (_castImage == null || !CastRequested || crop.width <= 0 || crop.height <= 0) return;
            _castImage.texture = texture;
            _castImage.uvRect = new Rect(crop.x / texture.width, 1f - crop.yMax / texture.height, crop.width / texture.width, crop.height / texture.height);
            _castImage.rectTransform.sizeDelta = new Vector2(PanelW, PanelW * crop.height / crop.width);
            _pointerCrop = crop;
            var panelRect = _castImage.rectTransform.rect;
            _vrBackdrop.rectTransform.sizeDelta = new Vector2(menuRect.width / crop.width * panelRect.width,
                menuRect.height / crop.height * panelRect.height);
            _vrBackdrop.rectTransform.anchoredPosition = new Vector2(
                panelRect.xMin + (menuRect.center.x - crop.x) / crop.width * panelRect.width,
                panelRect.yMin + (1f - (menuRect.center.y - crop.y) / crop.height) * panelRect.height);
            _vrBackdrop.enabled = MenuStyle.LegacyGlass || MenuStyle.FastInterface || _vrFrostMaterial != null;
            _vrBackdrop.material = !MenuStyle.LegacyGlass && !MenuStyle.FastInterface && _vrFrostMaterial != null ? _vrFrostMaterial : _vrPanelMaterial;
            _vrBackdrop.color = UiColor(new Color(Theme.BG.r, Theme.BG.g, Theme.BG.b, 1f));
            // The window is drawn with radius WindowRadius * scale (UI units); give the backdrop the same corner radius in canvas units, otherwise its smaller corners show behind the window.
            _vrUnitScale = panelRect.width / crop.width;
            _vrWindowRadius = Mathf.Max(1f, MenuUI.WindowRadius * UI.Scale * _vrUnitScale);
            _vrBackdrop.pixelsPerUnitMultiplier = 8f / _vrWindowRadius;
            _menuCollider.size = new Vector3(panelRect.width, panelRect.height, 20f);
        }
        internal void PresentBackCast(RenderTexture texture, Rect crop, Rect menuRect)
        {
            if (_backCast == null || crop.width <= 0 || crop.height <= 0) return;
            _backCast.texture = texture;
            _backCast.uvRect = new Rect(crop.x / texture.width, 1f - crop.yMax / texture.height, crop.width / texture.width, crop.height / texture.height);
            // The texture covers the window plus its shadow margin: stretch it over the back (same size as the window) and extend by that margin.
            float k = _vrUnitScale;
            var rect = _backCast.rectTransform;
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(-(menuRect.x - crop.x) * k, -(crop.yMax - menuRect.yMax) * k);
            rect.offsetMax = new Vector2((crop.xMax - menuRect.xMax) * k, (menuRect.y - crop.y) * k);
            _backReady = true;
            if (_viewingBack) UpdateBackFace();
        }
        Image MakeBackImage(string name)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(_vrBack, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var img = go.GetComponent<Image>();
            img.sprite = _vrBackdropSprite; img.type = Image.Type.Sliced;
            img.raycastTarget = false; img.material = _vrPanelMaterial;
            return img;
        }
        UnityEngine.UI.Text MakeBackText(string name, float y, float height, int maxSize)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(UnityEngine.UI.Text));
            go.transform.SetParent(_vrBack, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0.05f, 0.5f); rect.anchorMax = new Vector2(0.95f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(0f, height); rect.anchoredPosition = new Vector2(0f, y);
            var text = go.GetComponent<UnityEngine.UI.Text>();
            text.alignment = TextAnchor.MiddleCenter; text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Wrap; text.verticalOverflow = VerticalWrapMode.Truncate;
            text.resizeTextForBestFit = true; text.resizeTextMinSize = 10; text.resizeTextMaxSize = maxSize;
            text.fontSize = maxSize; text.material = _vrPanelMaterial;
            return text;
        }
        void BuildBackFace()
        {
            var go = new GameObject("MenuBack", typeof(RectTransform), typeof(CanvasGroup));
            go.transform.SetParent(_root.transform, false);
            _vrBack = (RectTransform)go.transform;
            // Turned 180° so the content reads correctly from behind the panel.
            _vrBack.localRotation = Quaternion.Euler(0f, 180f, 0f);
            _vrBackGroup = go.GetComponent<CanvasGroup>();
            _vrBackGroup.interactable = false; _vrBackGroup.blocksRaycasts = false;
            _vrBackOutline = MakeBackImage("BackOutline");
            _vrBackFill = MakeBackImage("BackFill");
            _vrBackFill.rectTransform.offsetMin = new Vector2(BackBorder, BackBorder);
            _vrBackFill.rectTransform.offsetMax = new Vector2(-BackBorder, -BackBorder);
            _vrBackTitle = MakeBackText("BackTitle", 20f, 70f, 40);
            _vrBackVersion = MakeBackText("BackVersion", -34f, 36f, 22);
            // Texture of the back, drawn by the same code as the front window (see MenuUI.RenderBackFace). The simple elements above are only a fallback until it is ready.
            var backCastGo = new GameObject("BackCast", typeof(RectTransform), typeof(RawImage));
            backCastGo.transform.SetParent(_vrBack, false);
            _backCast = backCastGo.GetComponent<RawImage>();
            _backCast.raycastTarget = false; _backCast.material = _vrPanelMaterial; _backCast.enabled = false;
            go.SetActive(false);
        }
        void UpdateBackFace()
        {
            var front = _vrBackdrop.rectTransform;
            _vrBack.sizeDelta = front.sizeDelta; _vrBack.anchoredPosition = front.anchoredPosition;
            _vrBackGroup.alpha = _menuFadeAlpha;
            Color fill = new Color(Theme.BG.r, Theme.BG.g, Theme.BG.b, MenuStyle.LegacyGlass || MenuStyle.FastInterface ? 1f : (MenuStyle.Light ? .37f : .72f));
            _vrBackFill.color = UiColor(fill);
            // Same look as the front: with the fast interface (default) the front draws no outline at all, and its corners use the window radius.
            bool outlined = !MenuStyle.FastInterface;
            float border = outlined ? Mathf.Max(0.5f, _vrUnitScale) : 0f; // the front outline is 1 px wide
            _vrBackOutline.enabled = outlined;
            _vrBackOutline.color = UiColor(Color.Lerp(fill, Theme.Text, 0.16f));
            _vrBackOutline.pixelsPerUnitMultiplier = 8f / _vrWindowRadius;
            _vrBackFill.pixelsPerUnitMultiplier = 8f / Mathf.Max(1f, _vrWindowRadius - border);
            _vrBackFill.rectTransform.offsetMin = new Vector2(border, border);
            _vrBackFill.rectTransform.offsetMax = new Vector2(-border, -border);
            _vrBackTitle.font = UI.FontFor(true); _vrBackTitle.color = UiColor(Theme.Text);
            _vrBackTitle.text = Log.PluginName ?? "UltimateMenu";
            _vrBackVersion.font = UI.FontFor(false); _vrBackVersion.color = UiColor(UI.SecondaryText);
            _vrBackVersion.text = "v" + (Log.PluginVersion ?? "?");
            // Once the front-style texture of the back is ready it replaces the simple fallback elements.
            bool textured = _backReady && _backCast != null;
            _backCast.enabled = textured;
            _vrBackOutline.gameObject.SetActive(!textured); _vrBackFill.gameObject.SetActive(!textured);
            _vrBackTitle.gameObject.SetActive(!textured); _vrBackVersion.gameObject.SetActive(!textured);
        }
        // Shows the mirrored-proof back side instead of the UI texture when the viewer is behind the panel.
        void UpdateViewingSide(bool visible)
        {
            bool back = false;
            if (visible && _playerHead != null)
            {
                float side = Vector3.Dot(_root.transform.forward, _playerHead.position - _root.transform.position);
                // Small dead zone so the panel does not flicker when seen edge-on.
                back = _viewingBack ? side > -0.002f * _size : side > 0.002f * _size;
            }
            _viewingBack = back;
            bool showFront = _doubleSided || !back, showBack = _doubleSided || back; // two-sided: the shader culls the face turned away from the viewer
            if (_castImage.gameObject.activeSelf != showFront) _castImage.gameObject.SetActive(showFront);
            if (_vrBackdrop.gameObject.activeSelf != showFront) _vrBackdrop.gameObject.SetActive(showFront);
            if (_vrBack.gameObject.activeSelf != showBack) _vrBack.gameObject.SetActive(showBack);
            if (back) UpdateBackFace();
        }
        internal void FailCast(Exception error)
        {
            Log.Err("VR menu projection", error); CloseMenu(immediate: true);
        }
        void Update()
        {
            if (_root == null) return;
            if (ClosingCast) { UpdateVrCloseFade(); return; }
            if (_playerHead == null && !IsInvoking(nameof(FindHead))) FindHead();
            var input = ControllerInputPoller.instance;
            _debugStickL = input != null ? ApplyDeadzone(input.leftControllerPrimary2DAxis) : Vector2.zero;
            _debugStickR = input != null ? ApplyDeadzone(input.rightControllerPrimary2DAxis) : Vector2.zero;
            SelectPointerHand(input);
            bool menuInputBlocked = MenuInputBlocked(input);
            if (menuInputBlocked) MenuUI.Instance?.CancelVrInput();
            UpdateFirstRunTutorial();
            if (!_tutorial && (_open || !menuInputBlocked)) UpdateShakeToggle(MenuLeft ? _debugStickL : _debugStickR, _pointerHasHit && _pointerLeft == MenuLeft);
            bool trigger = input != null && input.leftControllerTriggerButton;
            bool back = input != null && input.leftControllerPrimaryButton;
            if (CastRequested && !FrozenCast && !menuInputBlocked && _menuHeldHand == null)
            {
                if (back && !_backHeld) { if (!_tutorial) { if (MenuUI.Instance != null && !MenuUI.Instance.BackVr()) { CloseMenu(); _backHeld = true; } } else if (TutorialCanWait) PostponeTutorial(); }
            }
            _triggerHeld = trigger; _backHeld = back;
            if (ClosingCast) { UpdateVrCloseFade(); return; }
            bool visible = CastRequested && _castImage.texture != null;
            _root.SetActive(visible);
            if (visible) { UpdateFollow(); FollowTutorial(); UpdateOpeningAnimation(); ApplyMenuSize(); }
            UpdateMenuGrab(visible, input);
            UpdateViewingSide(visible);
            UpdateFingerPointer(visible && !_tutorial, input);
            if(_open&&_anchored&&_playerHead!=null&&
                (_playerHead.position-_root.transform.position).magnitude>Mathf.Max(3f,20f*_size))
                CloseMenu();
        }
        // The view of a small player shrinks around the head: the menu shrinks the same way, so it keeps its place and its size for the eyes.
        const float SizeSettle = 1f; // after a change the body still falls or rises to the ground: the menu goes along
        float _size = 1f, _sizeFollowUntil;
        Vector3 _menuFromHead;
        static float PlayerSize()
        {
            var player = GorillaLocomotion.GTPlayer.Instance;
            // What the game really applies to the view, which is a little later than the size it wants.
            return player != null && player.turnParent != null ? Mathf.Clamp(player.turnParent.transform.localScale.x, .02f, 20f) : 1f;
        }
        void ApplyMenuSize() => _root.transform.localScale = Vector3.one * (0.001f * _userScale * _size * (_tutorial ? TutorialScale : 1f));
        // After the game moved the head for this frame.
        void LateUpdate() { if (_root != null) FollowPlayerSize(PlayerSize()); }
        void FollowPlayerSize(float size)
        {
            float ratio = size / _size;
            bool changed = Mathf.Abs(ratio - 1f) > .0005f;
            if (changed) { _size = size; _sizeFollowUntil = Time.unscaledTime + SizeSettle; } else ratio = 1f;
            if (!_open || !_anchored || _playerHead == null) return;
            if (changed) { ApplyMenuSize(); _pointerDragOffset *= ratio; }
            // In a hand it already follows the hand, and once thrown it falls by itself.
            if (_menuHeldHand != null || _menuDropDeadline > 0f) return;
            Vector3 head = _playerHead.position;
            if (Time.unscaledTime < _sizeFollowUntil && !_pointerDragging && !_tutorial)
            {
                Vector3 opening = (_root.transform.position - _targetPos) * ratio;
                _targetPos = head + _menuFromHead * ratio;
                SetMenuPose(_targetPos + opening, _root.transform.rotation);
            }
            _menuFromHead = _targetPos - head;
        }
        void OpenMenu()
        {
            _vrCloseUntil = 0f;
            if (_vrRootGroup != null) _vrRootGroup.alpha = 1f;
            ResetMenuBody();
            _pointerPinned = _pointerDragging = false;
            _open = true; _anchored = false;
            _openingActive = true; _openingTime = -1f;
            if (!_tutorial) MenuUI.MarkOpened();
            MenuUI.Instance?.ResetVrFocus(); SoundFX.PlaySound("Aigue");
        }
        internal void CloseForCapture(){if(_open || ClosingCast)CloseMenu(immediate: true);}
        void CloseMenu(bool immediate = false, bool silent = false)
        {
            if (ClosingCast && !immediate) return;
            bool fade = !immediate && _open && _root != null && _root.activeSelf && _castImage != null && _castImage.texture != null;
            ResetMenuBody();
            _open = false; _openingActive = false;
            _vrCloseUntil = fade ? Time.unscaledTime + VrCloseDuration : 0f;
            if (!fade && _root != null) _root.SetActive(false);
            HideFingerPointer();
            MenuUI.Instance?.CancelVrInput(); if (!silent) SoundFX.PlaySound("Grave");
        }
        void UpdateVrCloseFade()
        {
            float remaining = Mathf.Clamp01((_vrCloseUntil - Time.unscaledTime) / VrCloseDuration);
            if (_vrRootGroup != null) _vrRootGroup.alpha = Mathf.SmoothStep(0f, 1f, remaining);
            if (remaining > 0f) { UpdateViewingSide(true); return; }
            _vrCloseUntil = 0f;
            _root.SetActive(false);
        }
        void OnDestroy()
        {
            DestroyFingerPointer();
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= PrepareVrFrost;
            UnityEngine.Rendering.RenderPipelineManager.endCameraRendering -= RestoreVrFrost;
            RestoreVrFrost(default, null);
            if (_vrFrostMaterial != null) Destroy(_vrFrostMaterial);
            RestoreFrozenMenu();
            if (_vrPanelMaterial != null) Destroy(_vrPanelMaterial);
            if (_vrBackdropSprite != null) Destroy(_vrBackdropSprite);
            CancelInvoke(); if (Instance == this) Instance = null;
            if (_root != null) { _root.SetActive(false); Destroy(_root); }
        }
        void LoadSettings()
        {
            _userScale = .55f * Mathf.Clamp(MenuPrefs.GetFloat("MUM_GI_ScaleFactor", 1f), MinUserScale, MaxUserScale);
            _spawnDistance = Mathf.Clamp(MenuPrefs.GetFloat(PREF_DISTANCE, 1f), MinDistance, MaxDistance);
            _animSpeed = MenuPrefs.GetFloat(PREF_ANIMSPEED, 3.5f);
            _stickSens = MenuPrefs.GetFloat(PREF_STICKSENS, 0.6f);
            _shakeThreshold = MenuPrefs.GetFloat(PREF_SHAKE_THRESHOLD, 0.5f);
            _shakeWindow = MenuPrefs.GetFloat(PREF_SHAKE_WINDOW, 0.35f);
            LoadTutorialState();
        }
        void SaveSettings()
        {
            MenuPrefs.SetFloat("MUM_GI_ScaleFactor", _userScale / .55f);
            MenuPrefs.SetFloat(PREF_DISTANCE, _spawnDistance);
            MenuPrefs.SetFloat(PREF_ANIMSPEED, _animSpeed);
            MenuPrefs.SetFloat(PREF_STICKSENS, _stickSens);
            MenuPrefs.SetFloat(PREF_SHAKE_THRESHOLD, _shakeThreshold);
            MenuPrefs.SetFloat(PREF_SHAKE_WINDOW, _shakeWindow);
            MenuPrefs.Save();
        }
        void FindHead()
        {
            if (this == null || Instance != this) return;
            CancelInvoke(nameof(FindHead));
            _anchored = false;
            try
            {
                var tagger = GorillaTagger.Instance;
                if (tagger != null && tagger.headCollider != null) { _playerHead = tagger.headCollider.transform; return; }
                var rig = VRRig.LocalRig;
                if (rig != null) _playerHead = rig.transform.Find("rig/head");
            }
            catch (Exception e) { Log.Err("GorillaInterface.FindHead", e); }
            if (_playerHead == null) Invoke(nameof(FindHead), 1f);
        }
        // Positions the VR panel at the configured distance and keeps its rotation stable above the player.
        void UpdateFollow()
        {
            if (_pointerPinned) return;
            if (_playerHead == null) return;
            PoseInFront(out Vector3 desiredPos, out Quaternion desiredRot);

            if (!_anchored || MenuStyle.FastInterface)
            {
                _targetPos = desiredPos;
                _targetRot = desiredRot;
                _anchored = true;
            }
            else
            {
                _targetPos = Vector3.Lerp(_targetPos, desiredPos, Time.unscaledDeltaTime * _followSmooth * (_animSpeed / 3.5f));
                _targetRot = Quaternion.Slerp(_targetRot, desiredRot, Time.unscaledDeltaTime * _followSmooth * (_animSpeed / 3.5f));
            }

            SetMenuPose(_targetPos, _targetRot);
            _menuFromHead = _targetPos - _playerHead.position;
            _pointerPinned = true;
        }
        void PoseInFront(out Vector3 desiredPos, out Quaternion desiredRot)
        {
            Vector3 gaze = _playerHead.forward;
            Vector3 horizontalRight = Vector3.ProjectOnPlane(_playerHead.right, Vector3.up);
            // The right axis keeps the same heading as the gaze passes over the ceiling.
            Vector3 heading = horizontalRight.sqrMagnitude >= 0.001f
                ? Vector3.Cross(horizontalRight.normalized, Vector3.up)
                : Vector3.ProjectOnPlane(gaze, Vector3.up).normalized;
            if (heading.sqrMagnitude < 0.001f) heading = Vector3.forward;

            float pitch = Mathf.Atan2(gaze.y, Vector3.Dot(gaze, heading)) * Mathf.Rad2Deg;
            bool faceGaze = pitch >= 45f;
            Vector3 forward = faceGaze ? gaze : heading;
            Vector3 right = Vector3.Cross(Vector3.up, heading);
            Vector3 panelUp = Vector3.Cross(forward, right);
            if (panelUp.sqrMagnitude < 0.001f) panelUp = _playerHead.up;

            desiredPos = _playerHead.position + forward * (_spawnDistance * _size);
            if (!faceGaze) desiredPos += Vector3.up * (_heightOffset * _size);
            desiredRot = Quaternion.LookRotation(forward, panelUp);
        }
        void UpdateOpeningAnimation()
        {
            if (MenuStyle.FastInterface) { _openingActive = false; if (_anchored) SetMenuPose(_targetPos, _targetRot); return; }
            if (!_openingActive || !_anchored || _menuHeldHand != null || _menuDropDeadline > 0f) return;
            if (_openingTime < 0f) _openingTime = Time.unscaledTime;
            float t = Mathf.Clamp01((Time.unscaledTime - _openingTime) / 0.22f);
            float remaining = Mathf.Pow(1f - t, 3f);
            SetMenuPose(_targetPos - Vector3.up * (0.12f * _size * remaining), _targetRot);
            if (t >= 1f) _openingActive = false;
        }

        // After the menu opened or closed, the stick has to come back to the middle before the next gesture.
        bool _shakeWaitCenter;
        float _shakeReadyAt;
        void EndShake(float pause = 0f)
        {
            _shakeState = ShakeState.Neutral; _shakeStateTime = 0f;
            _shakeWaitCenter = true; _shakeReadyAt = Time.unscaledTime + pause;
        }

        // Down then up opens. Once open, both ways close: up then down, or the same gesture again.
        // "scrolls" = the same stick also scrolls the page under the laser: there, only a quick flick closes.
        const float FlickHold = .25f;
        float _shakeHeld;
        void UpdateShakeToggle(Vector2 stick, bool scrolls)
        {
            if (_shakeWaitCenter && Mathf.Abs(stick.y) < _shakeThreshold * .5f) _shakeWaitCenter = false;
            if (_shakeWaitCenter || Time.unscaledTime < _shakeReadyAt) return;
            float window = _open && !scrolls ? _shakeWindow * 1.4f : _shakeWindow;
            int side = stick.y >= _shakeThreshold ? 1 : stick.y <= -_shakeThreshold ? -1 : 0;
            int first = _shakeState == ShakeState.WentUp ? 1 : _shakeState == ShakeState.WentDown ? -1 : 0;
            // The delay starts when the stick leaves the first position, however long it was held there.
            if (side != 0 && side == first) { _shakeStateTime = window; _shakeHeld += Time.unscaledDeltaTime; return; }
            if (first != 0 && (_shakeStateTime -= Time.unscaledDeltaTime) <= 0f) { _shakeState = ShakeState.Neutral; first = 0; }
            if (side == 0) return;
            if (first != 0 && (_open || side > 0) && !(scrolls && _shakeHeld > FlickHold))
            {
                EndShake(.3f);
                if (_open) CloseMenu(); else { TutorialLearned(); OpenMenu(); }
                return;
            }
            _shakeState = side > 0 ? ShakeState.WentUp : ShakeState.WentDown; _shakeStateTime = window; _shakeHeld = 0f;
        }
        Vector2 ApplyDeadzone(Vector2 raw)
        {
            float mag = raw.magnitude;
            if (mag < StickDeadzone) return Vector2.zero;
            float scaled = (mag - StickDeadzone) / (1f - StickDeadzone);
            return raw.normalized * scaled;
        }
        bool _advancedSettingsOpen;
        public void DrawSettingsPage(MenuUI ui)
        {
            ui.Section(I18n.T("Core.vr_section"));

            ui.BeginCard();
            float newScale = ui.Slider(I18n.T("Core.vr_size_short"), _userScale / .55f, MinUserScale, MaxUserScale, "0.00x");
            if (!Mathf.Approximately(newScale * .55f, _userScale)) { _userScale = newScale * .55f; SaveSettings(); }

            ui.Space(4);
            float newDist = ui.Slider(I18n.T("Core.vr_distance_short"), _spawnDistance, MinDistance, MaxDistance, "0.00m");
            if (!Mathf.Approximately(newDist, _spawnDistance)) { _spawnDistance = newDist; SaveSettings(); }
            ui.EndCard();

            ui.ExpandableSection(I18n.T("VR.Advanced"), "", ref _advancedSettingsOpen, () =>
            {
                float anim = ui.Slider(I18n.T("Core.vr_animspeed_short"), _animSpeed, MinAnimSpeed, MaxAnimSpeed, "0.0");
                float threshold = ui.Slider(I18n.T("VR.GestureThreshold"), _shakeThreshold, MinShakeThreshold, MaxShakeThreshold, "0.00", 135f);
                float window = ui.Slider(I18n.T("VR.GestureDelay"), _shakeWindow, MinShakeWindow, MaxShakeWindow, "0.00s", 135f);
                if (!Mathf.Approximately(anim, _animSpeed) || !Mathf.Approximately(threshold, _shakeThreshold) || !Mathf.Approximately(window, _shakeWindow))
                { _animSpeed = anim; _shakeThreshold = threshold; _shakeWindow = window; SaveSettings(); }
                ui.Space(10);
                ui.DrawJoystickTutorial(_debugStickL, _debugStickR);
            });
        }
    }
}
