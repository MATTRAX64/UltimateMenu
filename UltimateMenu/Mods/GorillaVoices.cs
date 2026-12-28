// Audio and voice chat: game volume, microphone gain, and voices that fade with distance.

#region GorillaVoices
namespace UltimateMenu
{
    using System.Collections.Generic;
    using System.Reflection;
    using HarmonyLib;
    using UnityEngine;

    // Adjusts voice volume based on the distance between players.
    public class GorillaVoices : MonoBehaviour
    {
        public static GorillaVoices Instance { get; private set; }
        public bool Enabled => MenuUI.Instance != null && MenuUI.Instance.IsModEnabled("Voice.Title");
        // The voices can keep the normal game volume while the rest of the page is used.
        bool Fading => _distance && Enabled;
        bool _wasFading, _pgR, _distance = true;
        float _inR = 5f, _outR = 15f, _outV = 0.1f;
        const float MinR = 0.5f, MaxR = 50f;

        const float UpdateInterval = 0.1f;
        // A rig gets a new voice source for each player who uses it: every source is set up and restored on its own.
        sealed class Voice
        {
            public readonly AudioSource Source;
            public float Next, Volume;
            readonly float _blend, _min, _max, _volume;
            readonly AudioRolloffMode _rolloff;
            public Voice(AudioSource source)
            {
                Source = source; Volume = _volume = source.volume;
                _blend = source.spatialBlend; _rolloff = source.rolloffMode; _min = source.minDistance; _max = source.maxDistance;
                source.spatialBlend = 1f; source.rolloffMode = AudioRolloffMode.Linear; source.minDistance = 1000f; source.maxDistance = 1001f;
            }
            public void Restore()
            {
                if (Source == null) return;
                Source.spatialBlend = _blend; Source.rolloffMode = _rolloff; Source.minDistance = _min; Source.maxDistance = _max; Source.volume = _volume;
            }
        }
        readonly Dictionary<VRRig, Voice> _voices = new Dictionary<VRRig, Voice>();
        readonly Dictionary<VRRig, Transform> _hCache = new Dictionary<VRRig, Transform>();
        static readonly FieldInfo VAF = typeof(VRRig).GetField("voiceAudio", BindingFlags.NonPublic | BindingFlags.Instance) ?? typeof(VRRig).GetField("voiceAudio", BindingFlags.Public | BindingFlags.Instance);

        const float PreviewHold = 3f;
        float _pvT, _lHeadT;
        GameObject _pvIn, _pvOut;
        Transform _lHead;

        void Awake() { Instance = this; GorillaAudio.MergeOldPages(); _distance = MenuPrefs.GetInt(GorillaAudio.DistancePref, 1) == 1; _inR = MenuPrefs.GetFloat("MUM_VC_Inner", 5f); _outR = MenuPrefs.GetFloat("MUM_VC_Outer", 15f); _outV = MenuPrefs.GetFloat("MUM_VC_OuterVol", 0.1f); }

        void SaveSettings() { MenuPrefs.SetFloat("MUM_VC_Inner", _inR); MenuPrefs.SetFloat("MUM_VC_Outer", _outR); MenuPrefs.SetFloat("MUM_VC_OuterVol", _outV); MenuPrefs.Save(); }

        // Updates voice settings while the mod is active.
        void Update()
        {
            if (!_pgR && MenuUI.Instance != null) { MenuUI.Instance.RegisterPage("Voice.Title", DrawPage, MenuCategory.Social); _pgR = true; }

            _lHeadT -= Time.deltaTime;
            if (_lHead == null || _lHeadT <= 0f) { _lHeadT = 1f; RefreshLocalHead(); }

            bool fading = Fading;
            if (fading != _wasFading) { _wasFading = fading; if (!fading) RestoreAll(); }

            UpdatePreview();
        }

        void RefreshLocalHead() { var lr = VRRig.LocalRig; if (lr == null) return; var h = RigParts.Head(lr); if (h != null) _lHead = h; }

        Transform GetOtherHead(VRRig rig)
        {
            if (_hCache.TryGetValue(rig, out var c) && c != null) return c;
            var h = RigParts.Head(rig); if (h != null) _hCache[rig] = h;
            return h;
        }

        void NotifySettingsChanged() { _pvT = PreviewHold; EnsurePreviewObjects(); }

        void EnsurePreviewObjects() { if (_pvIn == null) _pvIn = BuildPreviewSphere("MUM_VoicePreview_Inner"); if (_pvOut == null) _pvOut = BuildPreviewSphere("MUM_VoicePreview_Outer"); }

        GameObject BuildPreviewSphere(string name)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere); go.name = name;
            var col = go.GetComponent<Collider>(); if (col != null) Destroy(col);

            var rend = go.GetComponent<Renderer>();
            Shader sh = Shader.Find("GorillaTag/UberTransparent") ?? Shader.Find("Unlit/Transparent") ?? Shader.Find("Sprites/Default");
            if (sh != null) rend.material = new Material(sh);
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; rend.receiveShadows = false;
            return go;
        }

        void UpdatePreview()
        {
            if (_pvT <= 0f) { if (_pvIn != null && _pvIn.activeSelf) HidePreview(); return; }
            _pvT -= Time.deltaTime;

            if (_lHead == null || !Fading) { HidePreview(); return; }

            EnsurePreviewObjects();
            float fade = Mathf.Clamp01(_pvT / 0.5f);
            PositionPreviewSphere(_pvIn, _inR, new Color(0.15f, 0.95f, 0.55f, 0.16f * fade), ref _lastInR);
            PositionPreviewSphere(_pvOut, _outR, new Color(0.95f, 0.45f, 0.10f, 0.10f * fade), ref _lastOutR);
        }

        float _lastInR = -1f, _lastOutR = -1f;

        void PositionPreviewSphere(GameObject go, float radius, Color color, ref float lastRadius)
        {
            if (go == null) return;
            if (!go.activeSelf) go.SetActive(true);
            go.transform.position = _lHead.position;
            if (!Mathf.Approximately(lastRadius, radius))
            {
                go.transform.localScale = Vector3.one * (radius * 2f);
                lastRadius = radius;
            }
            var rend = go.GetComponent<Renderer>();
            if (rend != null && rend.material != null)
            {
                rend.material.color = color;
                if (rend.material.HasProperty("_BaseColor")) rend.material.SetColor("_BaseColor", color);
            }
        }

        void HidePreview() { _pvT = 0f; if (_pvIn != null) _pvIn.SetActive(false); if (_pvOut != null) _pvOut.SetActive(false); }

        float ComputeVolumeFromDistance(float distance)
        {
            if (distance <= _inR) return 1f;
            if (distance >= _outR) return _outV;
            return Mathf.Lerp(1f, _outV, (distance - _inR) / Mathf.Max(_outR - _inR, 0.01f));
        }

        public void ApplyToRig(VRRig rig)
        {
            if (rig == null || rig.isOfflineVRRig || !Fading || VAF == null || _lHead == null) return;
            var source = VAF.GetValue(rig) as AudioSource;
            if (source == null) return;
            if (!_voices.TryGetValue(rig, out var voice) || voice.Source != source) _voices[rig] = voice = new Voice(source);

            if (Time.time >= voice.Next)
            {
                voice.Next = Time.time + UpdateInterval;
                var head = GetOtherHead(rig);
                voice.Volume = ComputeVolumeFromDistance(Vector3.Distance(_lHead.position, head != null ? head.position : rig.transform.position));
            }
            // Some cosmetics set the voice volume again every frame.
            source.volume = voice.Volume;
        }

        void RestoreAll()
        {
            foreach (var voice in _voices.Values) voice.Restore();
            _voices.Clear();
            HidePreview();
        }

        bool _layoutDistance;

        void DrawPage(MenuUI ui)
        {
            if (Event.current.type == EventType.Layout) _layoutDistance = _distance;
            var audio = GorillaAudio.Instance;
            if (audio != null) audio.DrawControls(ui);

            ui.BeginCard();
            ui.Label(I18n.T("Voice.Section"), Theme.Text, 11, true);
            bool distance = ui.Toggle(I18n.T("Voice.Distance"), _distance);
            if (distance != _distance) { _distance = distance; MenuPrefs.SetInt(GorillaAudio.DistancePref, distance ? 1 : 0); MenuPrefs.Save(); }
            if (_layoutDistance)
            {
                float nIn = ui.Slider(I18n.T("Voice.RadiusNear"), _inR, MinR, _outR - 0.5f, "0.0m");
                if (!Mathf.Approximately(nIn, _inR) && Enabled) { _inR = nIn; SaveSettings(); NotifySettingsChanged(); }

                float nOut = ui.Slider(I18n.T("Voice.RadiusFar"), _outR, _inR + 0.5f, MaxR, "0.0m");
                if (!Mathf.Approximately(nOut, _outR) && Enabled) { _outR = nOut; SaveSettings(); NotifySettingsChanged(); }

                float nVol = ui.Slider(I18n.T("Voice.FarVolume"), _outV * 100f, 0f, 100f, "0") / 100f;
                if (!Mathf.Approximately(nVol, _outV) && Enabled) { _outV = nVol; SaveSettings(); NotifySettingsChanged(); }
                ui.Label(I18n.T("Voice.PreviewHint"), Theme.Dim, 9);
            }
            ui.EndCard();

            if (audio != null && ui.Btn(I18n.T("Voice.Reset"), ui.TB3, Theme.Text) && Enabled)
            {
                audio.ResetSettings();
                _inR = 5f; _outR = 15f; _outV = 0.1f; SaveSettings();
            }
        }

        void OnDestroy() => RestoreAll();
    }

    // Sets the voice volume right after the game updates a player.
    [HarmonyPatch(typeof(VRRig))]
    [HarmonyPatch("PostTick")]
    internal class VoiceChatPatch
    {
        [HarmonyPrepare]
        static bool Prepare() => AccessTools.Method(typeof(VRRig), "PostTick") != null;

        static void Postfix(VRRig __instance) => GorillaVoices.Instance?.ApplyToRig(__instance);
    }
}
#endregion

#region GorillaAudio
namespace UltimateMenu
{
    using System;
    using System.Reflection;
    using HarmonyLib;
    using Photon.Voice;
    using UnityEngine;

    // Game volume and microphone settings, shown in the same page.
    public sealed class GorillaAudio : MonoBehaviour
    {
        const string OldPage = "MUM_ModEnabled_Audio - Volume et micro", Page = "MUM_ModEnabled_Voice.Title", Pref = "MUM_Audio_";
        internal const string DistancePref = "MUM_VC_Distance";
        public static GorillaAudio Instance { get; private set; }

        bool _active, _mute, _dirty, _errorLogged;
        float _volume = 1f, _gain = 1f, _originalVolume, _lastVolume, _nextFind, _saveAt;
        const float MinGain = .75f, MaxGain = 3f;
        LocalVoice _voice;
        string _status = "Micro en attente";

        void Awake()
        {
            Instance = this;
            MergeOldPages();
            _volume = Mathf.Clamp01(MenuPrefs.GetFloat(Pref + "Volume", 1f));
            _gain = Mathf.Clamp(MenuPrefs.GetFloat(Pref + "Gain", 1f), MinGain, MaxGain);
            // Never persist mute: reconnecting should not silently keep a previous mute.
        }

        // Audio and voice chat used to be two mods with their own switch. Keep exactly what was on, once.
        internal static void MergeOldPages()
        {
            if (MenuPrefs.HasKey(DistancePref)) return;
            bool audio = MenuPrefs.GetInt(OldPage, 0) == 1, voice = MenuPrefs.GetInt(Page, 0) == 1;
            MenuPrefs.SetInt(DistancePref, voice || !audio ? 1 : 0);
            if (audio) MenuPrefs.SetInt(Page, 1);
            else if (voice) { MenuPrefs.SetFloat(Pref + "Volume", 1f); MenuPrefs.SetFloat(Pref + "Gain", 1f); }
            MenuPrefs.Save();
        }

        void Update()
        {
            bool active = GorillaVoices.Instance != null && GorillaVoices.Instance.Enabled;
            if (active && !_active)
            {
                _originalVolume = AudioListener.volume; _active = true; ApplyVolume(); ApplyGain(); _nextFind = 0f;
            }
            else if (!active && _active) Restore();
            if (_active && Time.unscaledTime >= _nextFind)
            {
                _nextFind = Time.unscaledTime + 0.5f; FindMicrophone();
            }
            if (_dirty && Time.unscaledTime >= _saveAt) Save();
        }

        // The game hears the microphone twice: the voice sent to the other players, and the LIV camera with its own capture.
        // Both go through MicGain, so the gain and the mute work the same way everywhere.
        void FindMicrophone()
        {
            try
            {
                MicGain.PatchCamera();
                var recorder = GorillaTagger.Instance != null ? GorillaTagger.Instance.myRecorder : null;
                LocalVoice voice = recorder != null ? recorder.Voice : null;
                _status = recorder == null ? "Micro en attente" : "Micro connecte";
                if (voice == _voice) return;
                _voice = voice;
                MicGain.Attach(voice); // The game makes a new voice in each room.
            }
            catch (Exception e)
            {
                _status = "Micro indisponible : voir le journal BepInEx";
                if (!_errorLogged) { _errorLogged = true; Log.Err("GorillaAudio microphone", e); }
            }
        }

        void ApplyVolume() { if (_active) { _lastVolume = _volume; AudioListener.volume = _lastVolume; } }
        void ApplyGain() => MicGain.Value = !_active ? 1f : _mute ? 0f : _gain;

        void Restore()
        {
            if (_active && Mathf.Approximately(AudioListener.volume, _lastVolume)) AudioListener.volume = _originalVolume;
            _active = false; ApplyGain(); _status = "Reglages desactives";
        }
        void Changed() { _dirty = true; _saveAt = Time.unscaledTime + 0.5f; }
        void Save()
        {
            MenuPrefs.SetFloat(Pref + "Volume", _volume); MenuPrefs.SetFloat(Pref + "Gain", _gain);
            MenuPrefs.Save(); _dirty = false;
        }

        internal void DrawControls(MenuUI ui)
        {
            ui.BeginCard();
            float volume = ui.Slider(I18n.T("Volume (%)"), _volume * 100f, 0f, 100f, "0") / 100f;
            if (!Mathf.Approximately(volume, _volume)) { _volume = volume; ApplyVolume(); Changed(); }
            ui.EndCard();

            ui.BeginCard();
            ui.Label(I18n.T("UI.Micro"), Theme.Text, 11, true);
            ui.Label(I18n.T(_status), Theme.Dim, 9);
            float gain = ui.Slider(I18n.T("Gain du micro"), _gain, MinGain, MaxGain, "0.00x");
            if (!Mathf.Approximately(gain, _gain)) { _gain = gain; ApplyGain(); Changed(); }
            bool mute = ui.Toggle(I18n.T("Couper mon micro"), _mute);
            if (mute != _mute) { _mute = mute; ApplyGain(); }
            ui.EndCard();
        }

        internal void ResetSettings()
        {
            _volume = _active ? _originalVolume : 1f;
            _gain = 1f; _mute = false; ApplyVolume(); ApplyGain(); Changed();
        }

        void OnDisable() { Restore(); if (_dirty) Save(); }
        void OnDestroy() { Restore(); if (_dirty) Save(); if (Instance == this) Instance = null; }
    }

    // Makes the microphone louder or quieter. The voice part runs on the audio threads: it must stay small and never throw.
    static class MicGain
    {
        internal static volatile float Value = 1f;
        static bool _patched, _cameraError;

        // Loud parts are rounded off instead of being cut: a cut wave crackles.
        internal static float Shape(float x)
        {
            float size = Math.Abs(x);
            if (size <= 0.7f) return x;
            return Math.Sign(x) * (0.7f + 0.3f * (float)Math.Tanh((size - 0.7f) / 0.3f));
        }

        internal static void Apply(float[] data, int count, float gain)
        {
            if (gain == 1f || data == null) return;
            count = Math.Min(count, data.Length);
            for (int i = 0; i < count; i++) data[i] = Shape(data[i] * gain);
        }

        internal static void Apply(short[] data, float gain)
        {
            if (gain == 1f || data == null) return;
            for (int i = 0; i < data.Length; i++) data[i] = (short)(Shape(data[i] / 32768f * gain) * 32767f);
        }

        sealed class Floats : IProcessor<float>
        {
            public float[] Process(float[] data) { if (data != null) Apply(data, data.Length, Value); return data; }
            public void Dispose() { }
        }

        // The amplifier that comes with Photon rounds the gain to a whole number for this kind of voice: 1.5 became 1, so nothing changed.
        sealed class Shorts : IProcessor<short>
        {
            public short[] Process(short[] data) { Apply(data, Value); return data; }
            public void Dispose() { }
        }

        // Before the level meter and the voice detection of the game: they hear the microphone at its new volume.
        internal static void Attach(LocalVoice voice)
        {
            if (voice is LocalVoiceAudioFloat floats) floats.AddPreProcessor(new Floats());
            else if (voice is LocalVoiceAudioShort shorts) shorts.AddPreProcessor(new Shorts());
        }

        // The LIV camera records the microphone by itself and measures its bar before its own gain: change the sound as it arrives.
        internal static void PatchCamera()
        {
            if (_patched) return;
            _patched = true;
            Type mixer = AccessTools.TypeByName("Liv.Lck.LckAudioMixer");
            MethodInfo target = mixer != null ? AccessTools.Method(mixer, "MicrophoneAudioDataCallback") : null;
            if (target == null) { Log.Info("Microphone: LIV camera not found, only the voice chat uses the gain"); return; }
            new Harmony("com.mattrax.ultimatemenu.microphone").Patch(target, prefix: new HarmonyMethod(typeof(MicGain), nameof(CameraPrefix)));
        }

        static MethodInfo _buffer, _count;
        static void CameraPrefix(object[] __args)
        {
            float gain = Value;
            if (gain == 1f || _cameraError) return;
            try
            {
                object sound = __args[0];
                if (sound == null) return;
                if (_buffer == null)
                {
                    _count = AccessTools.PropertyGetter(sound.GetType(), "Count");
                    _buffer = AccessTools.PropertyGetter(sound.GetType(), "Buffer");
                }
                Apply((float[])_buffer.Invoke(sound, null), (int)_count.Invoke(sound, null), gain);
            }
            catch (Exception e) { _cameraError = true; Log.Err("Microphone of the LIV camera", e); }
        }
    }
}
#endregion
