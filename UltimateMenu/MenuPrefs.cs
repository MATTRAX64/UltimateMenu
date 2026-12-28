// Reads Unity preferences and mirrors menu settings to the portable profile.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace UltimateMenu
{
    // Keep Unity preferences for compatibility; mirror menu settings to a portable profile.
    internal static class MenuPrefs
    {
        [DataContract] sealed class Entry { [DataMember] public string key; [DataMember] public string kind; [DataMember] public string value; internal int number; internal float real; internal bool set; }
        [DataContract] sealed class Profile { [DataMember] public string version = "1.7.114"; [DataMember] public bool complete; [DataMember] public List<Entry> values = new List<Entry>(); }
        static readonly Dictionary<string, Entry> Values = new Dictionary<string, Entry>();
        static string _path;
        static bool _dirty, _unityDirty, _authoritative, _closing;
        static int _changes, _seenChanges;
        static float _firstChange = -1f, _lastChange, _nextTry;
        static Task<Exception> _writing;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        internal static void Initialize()
        {
            string folder = Path.Combine(BepInEx.Paths.PluginPath, "UltimateMenu");
            Directory.CreateDirectory(folder);
            _path = Path.Combine(folder, "Profile.json");
            if (File.Exists(_path))
            {
                try
                {
                    if (new FileInfo(_path).Length > 4194304) throw new InvalidDataException("Profile too large");
                    Profile profile;
                    using (var stream = File.OpenRead(_path)) profile = (Profile)new DataContractJsonSerializer(typeof(Profile)).ReadObject(stream);
                    if (profile?.values == null || profile.values.Count > 4096) throw new InvalidDataException("Invalid profile");
                    _authoritative = profile.complete;
                    foreach (var entry in profile.values)
                    {
                        if (entry == null || entry.key == null || !entry.key.StartsWith("MUM_", StringComparison.Ordinal) || entry.key.Length > 256 || entry.value == null || entry.value.Length > 1048576) continue;
                        if (entry.kind == "int" && int.TryParse(entry.value, NumberStyles.Integer, Inv, out int number)) { PlayerPrefs.SetInt(entry.key, number); entry.number = number; }
                        else if (entry.kind == "float" && float.TryParse(entry.value, NumberStyles.Float, Inv, out float real) && !float.IsNaN(real) && !float.IsInfinity(real)) { PlayerPrefs.SetFloat(entry.key, real); entry.real = real; }
                        else if (entry.kind == "string") PlayerPrefs.SetString(entry.key, entry.value);
                        else continue;
                        entry.set = true;
                        Values[entry.key] = entry;
                    }
                }
                catch (Exception e) { Log.Err("Profile load", e); }
            }
            _dirty = _unityDirty = true;
            Flush();
            Application.quitting += () => { _closing = true; Flush(); };
        }

        static bool Ours(string key) => key.StartsWith("MUM_", StringComparison.Ordinal);
        // The value is kept ready to use: settings are read many times per frame.
        static bool Known(string key, string kind, out Entry entry) => Values.TryGetValue(key, out entry) && entry.kind == kind && (_authoritative || entry.set);
        static void Track(string key, string kind, string value, int number, float real, bool set)
        {
            if (!Ours(key)) return;
            if (Values.TryGetValue(key, out var old) && old.kind == kind && old.value == value) { old.set |= set; return; }
            Values[key] = new Entry { key = key, kind = kind, value = value, number = number, real = real, set = set }; _dirty = true; _changes++;
        }
        public static int GetInt(string key, int fallback = 0)
        {
            if (!Ours(key)) return PlayerPrefs.GetInt(key, fallback);
            if (Known(key, "int", out var entry)) return entry.number;
            int value = _authoritative ? fallback : PlayerPrefs.GetInt(key, fallback);
            Track(key, "int", value.ToString(Inv), value, 0f, false);
            return value;
        }
        public static float GetFloat(string key, float fallback = 0f)
        {
            if (!Ours(key)) return PlayerPrefs.GetFloat(key, fallback);
            if (Known(key, "float", out var entry)) return entry.real;
            float value = _authoritative ? fallback : PlayerPrefs.GetFloat(key, fallback);
            Track(key, "float", value.ToString("R", Inv), 0, value, false);
            return value;
        }
        public static string GetString(string key, string fallback = "")
        {
            if (!Ours(key)) return PlayerPrefs.GetString(key, fallback);
            if (Known(key, "string", out var entry)) return entry.value;
            string value = _authoritative ? fallback : PlayerPrefs.GetString(key, fallback);
            Track(key, "string", value, 0, 0f, false);
            return value;
        }
        public static bool HasKey(string key) => _authoritative && key.StartsWith("MUM_", StringComparison.Ordinal) ? Values.ContainsKey(key) : PlayerPrefs.HasKey(key);
        public static void SetInt(string key, int value)
        {
            if (Values.TryGetValue(key, out var entry) && entry.set && entry.kind == "int" && entry.number == value) return;
            PlayerPrefs.SetInt(key, value); Track(key, "int", value.ToString(Inv), value, 0f, true); Changed();
        }
        public static void SetFloat(string key, float value)
        {
            if (Values.TryGetValue(key, out var entry) && entry.set && entry.kind == "float" && entry.real.Equals(value)) return;
            PlayerPrefs.SetFloat(key, value); Track(key, "float", value.ToString("R", Inv), 0, value, true); Changed();
        }
        public static void SetString(string key, string value)
        {
            if (Values.TryGetValue(key, out var entry) && entry.set && entry.kind == "string" && entry.value == value) return;
            PlayerPrefs.SetString(key, value); Track(key, "string", value, 0, 0f, true); Changed();
        }
        public static void DeleteKey(string key) { PlayerPrefs.DeleteKey(key); if (Values.Remove(key)) _dirty = true; Changed(); }
        static void Changed() { _unityDirty = true; _changes++; if (_closing) Flush(); }

        // Called every frame. One write shortly after the last change, on another thread: moving a slider never slows the game down.
        internal static void Tick()
        {
            if (_writing != null) { if (!_writing.IsCompleted) return; EndWriting(); }
            if (!_dirty && !_unityDirty) return;
            float now = Time.unscaledTime;
            if (_changes != _seenChanges) { _seenChanges = _changes; _lastChange = now; if (_firstChange < 0f) _firstChange = now; }
            if (now < _nextTry || now - _lastChange < .4f && now - _firstChange < 2f) return;
            _firstChange = -1f;
            if (_unityDirty) { _unityDirty = false; PlayerPrefs.Save(); }
            if (!_dirty || _path == null) return;
            _dirty = false;
            var profile = Snapshot(); string path = _path;
            _writing = Task.Run(() => { try { Write(profile, path); return (Exception)null; } catch (Exception e) { return e; } });
        }
        static void EndWriting()
        {
            var error = _writing.GetAwaiter().GetResult(); _writing = null;
            if (error == null) return;
            _dirty = true; _nextTry = Time.unscaledTime + 2f; Log.Err("Profile save", error);
        }
        // Writes what is waiting right now: at launch and when the game closes.
        static void Flush()
        {
            if (_writing != null) EndWriting();
            if (_unityDirty) { _unityDirty = false; PlayerPrefs.Save(); }
            if (!_dirty || _path == null) return;
            try { Write(Snapshot(), _path); _dirty = false; }
            catch (Exception e) { Log.Err("Profile save", e); }
        }
        // Changes are written by Tick a moment later. Once the game is closing there is no later.
        public static void Save() { if (_closing) Flush(); }
        static Profile Snapshot() => new Profile { complete = true, version = Log.PluginVersion ?? "1.7.114", values = new List<Entry>(Values.Values) };
        // Writes changed settings through a temporary file so the saved profile can be replaced as a unit.
        static void Write(Profile profile, string path)
        {
            profile.values.Sort((a, b) => string.CompareOrdinal(a.key, b.key));
            using (var stream = File.Create(path + ".tmp"))
            using (var writer = JsonReaderWriterFactory.CreateJsonWriter(stream, Encoding.UTF8, false, true, "  "))
                new DataContractJsonSerializer(typeof(Profile)).WriteObject(writer, profile);
            if (File.Exists(path)) File.Replace(path + ".tmp", path, null);
            else File.Move(path + ".tmp", path);
        }
    }
}
