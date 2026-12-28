// Applies performance settings and tracks frame-rate history for the menu.

#region GorillaOptimizer
namespace UltimateMenu
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.InteropServices;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.Universal;
    using UnityEngine.XR;
    using Object = UnityEngine.Object;

    // Smooth edges (MSAA of Unity). The game ships with it off. Drawn in the menu settings.
    internal static class Antialiasing
    {
        const string Key = "MUM_Antialiasing";
        static readonly int[] Samples = { 1, 2, 4, 8 };
        static readonly Dictionary<Camera, bool> Cameras = new Dictionary<Camera, bool>();
        static UniversalRenderPipelineAsset _asset;
        static int _level = -1, _gameSamples;
        static float _next;
        static bool _open;
        static string[] _names;
        static Lang _namesLang;

        internal static void Run()
        {
            if (_level < 0) _level = Mathf.Clamp(MenuPrefs.GetInt(Key, 0), 0, 3);
            if (_level == 0) { Stop(); return; }
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 1f; // the game can change its quality or open a camera at any time
            var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null) return;
            if (asset != _asset) { Stop(); _asset = asset; _gameSamples = asset.msaaSampleCount; }
            if (asset.msaaSampleCount != Samples[_level]) asset.msaaSampleCount = Samples[_level];
            foreach (var camera in Camera.allCameras)
                if (camera.targetTexture == null && !camera.allowMSAA) { Cameras[camera] = false; camera.allowMSAA = true; }
        }

        internal static void Stop()
        {
            if (_asset == null) return;
            _asset.msaaSampleCount = _gameSamples; _asset = null;
            foreach (var entry in Cameras) if (entry.Key != null) entry.Key.allowMSAA = entry.Value;
            Cameras.Clear();
        }

        internal static void Draw(MenuUI ui)
        {
            if (_level < 0) return;
            if (_names == null || _namesLang != I18n.Current) { _namesLang = I18n.Current; _names = new[] { I18n.T("Optimizer.Off"), "x2", "x4", "x8" }; }
            ui.ExpandableSection(I18n.T("Antialiasing"), _names[_level], ref _open, () =>
            {
                int level = ui.ModePicker(_names, _level, 4);
                if (level != _level) { _level = level; _next = 0f; MenuPrefs.SetInt(Key, level); MenuPrefs.Save(); }
                ui.Label(I18n.T("Antialiasing.Info"), Theme.Text, 9);
            });
        }
    }

    // Not a page: MenuUI shows it in the menu settings.
    public sealed class GorillaOptimizer : MonoBehaviour
    {
        const string ModeKey = "MUM_Optimizer_Mode", PcKey = "MUM_Optimizer_PcShowsHeadset", OldPage = "MUM_ModEnabled_GorillaOptimizer", OldActive = "MUM_Optimizer_Active";
        internal static GorillaOptimizer Instance { get; private set; }
        internal static bool Works => Instance != null && Instance._mode != 0;

        // 0 = nothing changed, 3 = the lightest. Sharpness of the picture (screen and headset), then detail of far objects.
        static readonly float[] Scales = { 1f, .9f, .8f, .7f }, Lods = { 1f, .85f, .7f, .55f };
        // Auto in a headset: smaller steps, a blurry picture is seen much more there.
        static readonly float[] HeadsetScales = { 1f, .93f, .86f, .8f };
        const float Window = 2f, RetryUp = 60f, RestCpu = 180f;

        int _mode, _level;                      // mode: 0 off, 1 auto, 2 strong
        bool _showFps, _applied, _open, _useless, _pcShowsHeadset;
        readonly HiddenWork _hidden = new HiddenWork();
        float _windowTime, _beforeStep, _nextRaise, _restUntil; int _windowFrames, _slow, _smooth, _judge;
        float _gpuTotal; int _gpuFrames; bool _headset;
        readonly List<XRDisplaySubsystem> _displays = new List<XRDisplaySubsystem>();
        int _hudRevision=-1;
        string _hudNumber="—",_hudTiming="— ms";
        float _hudScale;
        GUIStyle _hudValueStyle,_hudCaptionStyle;
        UniversalRenderPipelineAsset _pipeline;
        bool _originalReflections;
        SkinWeights _originalSkin;
        float _originalScale, _originalLod, _setScale, _setLod, _nextCameraScan;
        readonly List<Camera> _livCameras = new List<Camera>();
        readonly Dictionary<Camera, bool> _originalOcclusion = new Dictionary<Camera, bool>();
        GameObject _tablet;
        readonly FpsHistory _fps=new FpsHistory();
        readonly FpsGraph _graph=new FpsGraph();

        void Awake()
        {
            Instance = this; useGUILayout = false; // the FPS card places itself
            _pcShowsHeadset = MenuPrefs.GetInt(PcKey, 0) == 1;
            _showFps=MenuPrefs.GetInt("MUM_Optimizer_ShowFps",1)==1;
            if (!MenuPrefs.HasKey(ModeKey))
            {
                // It used to be a mod with a switch: on becomes Auto.
                bool wasOn = MenuPrefs.GetInt(OldPage, 0) == 1 && MenuPrefs.GetInt(OldActive, 1) == 1;
                MenuPrefs.SetInt(ModeKey, wasOn ? 1 : 0); MenuPrefs.DeleteKey(OldPage); MenuPrefs.DeleteKey(OldActive); MenuPrefs.Save();
            }
            _mode = Mathf.Clamp(MenuPrefs.GetInt(ModeKey, 0), 0, 2);
        }

        void Update()
        {
            Antialiasing.Run();
            if (_mode == 2) SetLevel(3);
            else if (_mode == 0) SetLevel(0);
            else Adapt();
            if (_mode == 0) _hidden.Stop(); else _hidden.Run(_pcShowsHeadset || _headset && _mode == 1 && _level == 3); // last step of Auto: one drawing of the map less
            _fps.Record(Time.unscaledDeltaTime,Time.unscaledTime,_applied);
            if(_fps.Count>0&&_fps.Revision!=_hudRevision)
            {
                _hudRevision=_fps.Revision;
                float fps=_fps.At(_fps.Count-1).Fps;
                _hudNumber=fps.ToString("0");
                _hudTiming=(fps>0?1000f/fps:0).ToString("0.0")+" ms";
            }
            if (_applied && Time.unscaledTime >= _nextCameraScan) FreeTablet();
        }

        // What the screen or the headset can show per second: no need to go faster.
        float Target()
        {
            if (XRSettings.enabled)
            {
                SubsystemManager.GetSubsystems(_displays);
                foreach (var display in _displays)
                    if (display.running && display.TryGetDisplayRefreshRate(out float refresh) && refresh > 0) return refresh;
            }
            float target = 60f;
            if (QualitySettings.vSyncCount > 0) target = Mathf.Min(target, (float)Screen.currentResolution.refreshRateRatio.value / QualitySettings.vSyncCount);
            if (Application.targetFrameRate > 0) target = Mathf.Min(target, Application.targetFrameRate);
            return Mathf.Max(20f, target);
        }

        // In a headset the frame rate falls at once from 72 to 36: it does not say how much is missing, and a step looks useless until the last one.
        // The headset software tells how long the picture took to draw, that is what is followed there. Answer in milliseconds, 0 = not known.
        // (What Unity itself answers here is wrong with SteamVR: 0.6 ms for a picture of 15 ms.)
        float DrawingTime() => HeadsetClock.Read();
        float ScaleOf(int level) => _headset && _mode == 1 ? HeadsetScales[level] : Scales[level];

        void AdaptHeadset(float gpu, float fps, float target, float now)
        {
            if (_judge > 0) { _judge--; return; } // this window holds the change itself
            float budget = 1000f / target;
            // SteamVR needs a part of every picture for itself: a picture that takes the whole time is already late.
            if (gpu > budget * .84f || gpu > budget * .72f && fps < target * .95f)
            {
                _smooth = 0; _useless = false; if (_level >= 3) return;
                // As many steps as the time asks for, not one after the other.
                int level = _level + 1; while (level < 3 && gpu * Square(ScaleOf(level) / ScaleOf(_level)) > budget * .8f) level++;
                SetLevel(level); _judge = 1; _nextRaise = now + RetryUp; return;
            }
            _useless = fps < target * .88f; // the picture is ready in time: the processor is late
            float back = _level > 0 ? gpu * Square(ScaleOf(_level - 1) / ScaleOf(_level)) * (_level == 3 && !_pcShowsHeadset ? 1.3f : 1f) : 0f; // the PC screen comes back too
            if (_level == 0 || now < _nextRaise || back > budget * .75f) { _smooth = 0; return; }
            if (++_smooth >= 4) { SetLevel(_level - 1); _smooth = 0; _judge = 1; _nextRaise = now + RetryUp; }
        }
        static float Square(float value) => value * value;

        // Auto: one step down after 4 slow seconds, one step up after 20 good ones. A step that brings nothing is undone:
        // then the processor is the limit, not the picture.
        void Adapt()
        {
            float delta = Time.unscaledDeltaTime;
            if (!Application.isFocused && !XRSettings.enabled || delta > .5f) { _windowTime = 0f; _windowFrames = 0; return; } // hidden window or loading
            _windowTime += delta; _windowFrames++;
            if (_headset) { float gpu = DrawingTime(); if (gpu > 0f) { _gpuTotal += gpu; _gpuFrames++; } }
            if (_windowTime < Window) return;
            float fps = _windowFrames / _windowTime, target = Target(), now = Time.unscaledTime, drawing = _gpuFrames > 0 ? _gpuTotal / _gpuFrames : 0f;
            _windowTime = _gpuTotal = 0f; _windowFrames = _gpuFrames = 0;
            if (_headset != XRSettings.isDeviceActive) { _headset = !_headset; SetLevel(0); _slow = _smooth = _judge = 0; _useless = false; _restUntil = _nextRaise = 0f; return; }
            if (_headset && drawing > 0f) { AdaptHeadset(drawing, fps, target, now); return; }
            if (_judge > 0)
            {
                if (--_judge > 0) return; // the first window holds the change itself
                if (fps < target * .9f && fps < _beforeStep * 1.04f) { SetLevel(_level - 1); _useless = true; _restUntil = now + RestCpu; }
                _slow = _smooth = 0; return;
            }
            if (fps < target * .88f) { _slow++; _smooth = 0; } else if (fps > target * .97f) { _smooth++; _slow = 0; } else _slow = _smooth = 0;
            if (_slow >= 2 && _level < 3 && now >= _restUntil)
            {
                _useless = false; _beforeStep = fps; SetLevel(_level + 1); _judge = 2; _slow = 0; _nextRaise = now + RetryUp;
            }
            else if (_smooth >= 10 && _level > 0 && now >= _nextRaise) { SetLevel(_level - 1); _smooth = 0; _nextRaise = now + RetryUp; }
        }

        void SetLevel(int level)
        {
            level = Mathf.Clamp(level, 0, 3);
            if (level == _level && (level == 0 || _applied && Mathf.Approximately(_setScale, _originalScale * ScaleOf(level)))) return;
            if (level == 0) { Restore(); return; }
            if (!_applied)
            {
                _pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                _originalScale = _pipeline != null ? _pipeline.renderScale : 1f; _originalLod = QualitySettings.lodBias;
                _originalReflections = QualitySettings.realtimeReflectionProbes; _originalSkin = QualitySettings.skinWeights;
                _applied = true; _nextCameraScan = 0f;
            }
            _level = level;
            _setScale = _originalScale * ScaleOf(level); if (_pipeline != null) _pipeline.renderScale = _setScale;
            _setLod = _originalLod * Lods[level]; QualitySettings.lodBias = _setLod;
            QualitySettings.realtimeReflectionProbes = false;
            QualitySettings.skinWeights = level >= 2 && _originalSkin > SkinWeights.TwoBones ? SkinWeights.TwoBones : _originalSkin;
        }

        void Restore()
        {
            _level = 0;
            if (!_applied) return;
            // Something the game changed meanwhile is left alone.
            if (_pipeline != null && Mathf.Abs(_pipeline.renderScale - _setScale) < .01f) _pipeline.renderScale = _originalScale;
            if (Mathf.Approximately(QualitySettings.lodBias, _setLod)) QualitySettings.lodBias = _originalLod;
            if (!QualitySettings.realtimeReflectionProbes) QualitySettings.realtimeReflectionProbes = _originalReflections;
            QualitySettings.skinWeights = _originalSkin;
            foreach (var entry in _originalOcclusion)
                if (entry.Key != null && !entry.Key.useOcclusionCulling) entry.Key.useOcclusionCulling = entry.Value;
            _originalOcclusion.Clear(); _livCameras.Clear(); _applied = false;
        }

        // The game's tablet hides objects that are in front of it when its culling is on.
        void FreeTablet()
        {
            _nextCameraScan = Time.unscaledTime + 1f;
            if (_tablet == null) _tablet = GameObject.Find("LCKTablet(Clone)");
            if (_tablet == null) return;
            _livCameras.Clear(); _tablet.GetComponentsInChildren<Camera>(true, _livCameras);
            foreach (var camera in _livCameras)
            {
                if (camera == null || _originalOcclusion.ContainsKey(camera) || _originalOcclusion.Count >= 32) continue;
                _originalOcclusion[camera] = camera.useOcclusionCulling;
                camera.useOcclusionCulling = false;
            }
        }

        string[] _modes; Lang _modesLang;
        int _shownLevel; bool _shownUseless, _shownFast, _shownOn;
        internal void Dessiner(MenuUI ui)
        {
            if (Event.current.type == EventType.Layout) { _shownLevel = _level; _shownUseless = _useless; _shownFast = MenuStyle.FastInterface; _shownOn = _mode != 0; }
            ui.ExpandableSection(I18n.T("GorillaOptimizer"), _hudNumber + " FPS", ref _open, () =>
            {
                if (_modes == null || _modesLang != I18n.Current) { _modesLang = I18n.Current; _modes = new[] { I18n.T("Optimizer.Off"), I18n.T("Optimizer.Auto"), I18n.T("Optimizer.Strong") }; }
                int mode = ui.ModePicker(_modes, _mode, 3);
                if (mode != _mode)
                {
                    _mode = mode; _slow = _smooth = _judge = 0; _restUntil = _nextRaise = 0f; _useless = false; if (mode == 1) SetLevel(0);
                    MenuPrefs.SetInt(ModeKey, mode); MenuPrefs.Save();
                }
                ui.Label(I18n.T(_mode == 0 ? "Optimizer.OffInfo" : _mode == 1 ? "Optimizer.AutoInfo" : "Optimizer.StrongInfo"), Theme.Text, 9);
                ui.Label(_shownUseless && _mode == 1 ? I18n.T("Optimizer.CpuInfo") : string.Format(I18n.T("Optimizer.Sharpness"), Mathf.RoundToInt(ScaleOf(_shownLevel) * 100f)), Theme.Accent, 9, true);
                if (_shownOn)
                {
                    ui.Label(I18n.T("Optimizer.HiddenInfo"), Theme.Text, 9);
                    bool pc = ui.Toggle(I18n.T("Optimizer.PcView"), _pcShowsHeadset);
                    if (pc != _pcShowsHeadset) { _pcShowsHeadset = pc; MenuPrefs.SetInt(PcKey, pc ? 1 : 0); MenuPrefs.Save(); }
                    ui.Label(I18n.T("Optimizer.PcViewInfo"), Theme.Dim, 9);
                }
                bool fast=ui.Toggle(I18n.T("Optimizer.LightMenu"),MenuStyle.FastInterface);
                if(fast!=MenuStyle.FastInterface)ui.Later(()=>{MenuStyle.FastInterface=fast;MenuPrefs.SetInt("MUM_FastInterface",fast?1:0);MenuPrefs.Save();}); // the blur setting, higher on the page, appears or goes away
                bool show=ui.Toggle(I18n.T("Optimizer.ShowFps"),_showFps);
                if(show!=_showFps){_showFps=show;MenuPrefs.SetInt("MUM_Optimizer_ShowFps",show?1:0);MenuPrefs.Save();}
                if(!_shownFast)_graph.Draw(ui,_fps);
            });
        }
        void OnGUI()
        {
            if(!_showFps||Event.current.type!=EventType.Repaint)return;
            float scale=Mathf.Clamp(Screen.height/1080f,.7f,1.5f);
            if(_hudValueStyle==null||_hudScale!=scale)
            {
                _hudScale=scale;
                _hudValueStyle=new GUIStyle(GUI.skin.label){font=UI.Sty(Color.white,20,true).font,fontSize=Mathf.RoundToInt(27*scale),fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleLeft,normal={textColor=Color.white}};
                _hudCaptionStyle=new GUIStyle(GUI.skin.label){font=_hudValueStyle.font,fontSize=Mathf.RoundToInt(11*scale),alignment=TextAnchor.MiddleLeft,normal={textColor=new Color(.8f,.83f,.9f,1)}};
            }
            Matrix4x4 matrix=GUI.matrix;Color tint=GUI.color;int depth=GUI.depth;
            try
            {
                GUI.matrix=Matrix4x4.identity;GUI.color=Color.white;GUI.depth=-100;
                Rect card=new Rect(16*scale,16*scale,148*scale,69*scale);
                UI.DrawRounded(new Rect(card.x+2*scale,card.y+3*scale,card.width,card.height),new Color(0,0,0,.25f),Mathf.RoundToInt(12*scale));
                UI.DrawRounded(card,new Color(.035f,.045f,.065f,.9f),Mathf.RoundToInt(12*scale));
                UI.DrawRounded(new Rect(card.x+10*scale,card.y+15*scale,3*scale,39*scale),Theme.Accent,Mathf.RoundToInt(2*scale));
                GUI.Label(new Rect(card.x+23*scale,card.y+5*scale,83*scale,37*scale),_hudNumber,_hudValueStyle);
                GUI.Label(new Rect(card.x+105*scale,card.y+16*scale,35*scale,20*scale),"FPS",_hudCaptionStyle);
                GUI.Label(new Rect(card.x+24*scale,card.y+41*scale,116*scale,21*scale),_hudTiming,_hudCaptionStyle);
            }
            finally {GUI.matrix=matrix;GUI.color=tint;GUI.depth=depth;}
        }
        void OnDisable() { Restore(); _hidden.Stop(); }
        void OnDestroy() { Restore(); Antialiasing.Stop(); _hidden.Stop(); _graph.Dispose(); if (Instance == this) Instance = null; }
    }

    // Reads the drawing time of the last picture from SteamVR, already started by the game. Nothing is changed there.
    static class HeadsetClock
    {
        [StructLayout(LayoutKind.Explicit, Size = 184)] struct Timing { [FieldOffset(0)] public uint Size; [FieldOffset(4)] public uint Index; [FieldOffset(40)] public float Total; }
        [DllImport("openvr_api", EntryPoint = "VR_GetGenericInterface", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr Interface([MarshalAs(UnmanagedType.LPStr)] string name, ref int error);
        [DllImport("openvr_api", EntryPoint = "VR_IsInterfaceVersionValid", CallingConvention = CallingConvention.Cdecl)] static extern bool Valid([MarshalAs(UnmanagedType.LPStr)] string name);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] [return: MarshalAs(UnmanagedType.I1)] delegate bool GetTiming(ref Timing timing, uint framesAgo);
        const string Version = "IVRCompositor_026"; const int GetTimingSlot = 8;
        static GetTiming _get; static bool _tried; static uint _last;

        public static float Read()
        {
            try
            {
                if (!_tried)
                {
                    _tried = true; if (XRSettings.loadedDeviceName.IndexOf("OpenVR", StringComparison.OrdinalIgnoreCase) < 0 || !Valid(Version)) return 0f;
                    int error = 0; IntPtr table = Interface("FnTable:" + Version, ref error); if (error != 0 || table == IntPtr.Zero) return 0f;
                    _get = Marshal.GetDelegateForFunctionPointer<GetTiming>(Marshal.ReadIntPtr(table, GetTimingSlot * IntPtr.Size));
                }
                if (_get == null) return 0f; var timing = new Timing { Size = 184 };
                if (!_get(ref timing, 1) || timing.Index == _last) return 0f;
                _last = timing.Index; return timing.Total > .1f && timing.Total < 500f ? timing.Total : 0f;
            }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { _get = null; return 0f; } // no SteamVR: the frame rate is used instead
        }
    }
}
#endregion

#region HiddenWork
namespace UltimateMenu
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.Universal;
    using UnityEngine.SceneManagement;
    using UnityEngine.Scripting;
    using UnityEngine.XR;

    // Stops the drawing nobody can see. The picture stays the same, and everything is put back by Stop().
    internal sealed class HiddenWork
    {
        // Share of the picture's height under which a small object is skipped. The game's detail setting (2) halves it: about 4 pixels.
        const float Tiny = .005f, BiggestRadius = .6f, ScanBudget = .35f, ScanAgain = 120f;
        // Nothing disappears closer than about 12 m, whatever the level (a headset sees 2.4 m of height per metre of distance; the detail setting goes down to 1.1).
        const float NearShare = 1.1f / (2.4f * 12f), Mark = .123f; // Mark: written in our groups, to find the copies the game makes of them
        // Everything you read or press stays, at any distance.
        static readonly string[] Interface = { "button", "key", "screen", "monitor", "sign", "board", "panel", "display", "computer", "text", "label", "icon", "arrow", "poster", "menu", "canvas", "ui_", "watch", "scanner", "terminal", "atm" };
        const ulong VrGarbageSlice = 1000000; // 1 ms
        static readonly string[] Shining = { "light", "flame", "candle", "fire", "lamp", "glow", "lantern", "star", "neon", "bulb", "torch", "laser", "spark" };

        bool _on;

        internal void Run(bool pcShowsHeadset)
        {
            if (!_on)
            {
                _on = true; _scanAt = Time.unscaledTime + 1f;
                RenderPipelineManager.beginCameraRendering += Begin; RenderPipelineManager.endCameraRendering += End;
                SceneManager.sceneLoaded += SceneLoaded; ZoneManagement.OnZoneChange += ZoneChanged;
            }
            if (_masked != null) Unmask(); // the end of its drawing was never announced
            ScanTiny(); PcScreen(pcShowsHeadset); Garbage();
        }

        internal void Stop()
        {
            if (!_on) return;
            _on = false;
            RenderPipelineManager.beginCameraRendering -= Begin; RenderPipelineManager.endCameraRendering -= End;
            SceneManager.sceneLoaded -= SceneLoaded; ZoneManagement.OnZoneChange -= ZoneChanged;
            Unmask(); ReleaseTiny(); PcScreen(false); GiveGarbageBack();
        }

        // ---- Without a headset the game draws the whole map twice: a second camera covers the first one completely.
        Camera[] _cameras = new Camera[16];
        Camera _masked; int _mask;

        void Begin(ScriptableRenderContext context, Camera camera)
        {
            if (_masked != null || camera == null || camera.cullingMask == 0 || !OnScreen(camera) || !Covered(camera)) return;
            _masked = camera; _mask = camera.cullingMask; camera.cullingMask = 0; // only while it draws: the game never sees it
        }
        void End(ScriptableRenderContext context, Camera camera) { if (_masked != null && camera == _masked) Unmask(); }
        void Unmask() { if (_masked != null) _masked.cullingMask = _mask; _masked = null; }

        static bool OnScreen(Camera camera) => camera.cameraType == CameraType.Game && camera.targetTexture == null && !camera.stereoEnabled
            && (!camera.TryGetComponent(out UniversalAdditionalCameraData data) || data.renderType == CameraRenderType.Base);

        bool Covered(Camera camera)
        {
            int count = AllCameras(); bool covered = false;
            for (int i = 0; i < count && !covered; i++)
            {
                var other = _cameras[i];
                covered = other != camera && other.depth > camera.depth && other.targetDisplay == camera.targetDisplay && OnScreen(other)
                    && (other.clearFlags == CameraClearFlags.Skybox || other.clearFlags == CameraClearFlags.SolidColor)
                    && other.rect.x <= 0f && other.rect.y <= 0f && other.rect.width >= 1f && other.rect.height >= 1f;
            }
            Array.Clear(_cameras, 0, count); return covered;
        }
        int AllCameras()
        {
            if (Camera.allCamerasCount > _cameras.Length) _cameras = new Camera[Camera.allCamerasCount + 8];
            return Camera.GetAllCameras(_cameras);
        }

        // ---- In VR the PC screen costs one more drawing of the map. Without its camera, Unity shows there what the headset sees.
        Camera _screen; GameObject _tablet; float _nextTablet; bool _screenOff;

        void PcScreen(bool wanted)
        {
            if (wanted) wanted = XRSettings.isDeviceActive && !Filming();
            if (!wanted && !_screenOff) return;
            if (_screen == null)
            {
                _screenOff = false; var tagger = GorillaTagger.hasInstance ? GorillaTagger.Instance : null;
                if (!wanted || tagger == null || tagger.thirdPersonCamera == null) return;
                _screen = tagger.thirdPersonCamera.GetComponentInChildren<Camera>(true);
                if (_screen == null) return;
            }
            if (wanted) { if (_screen.enabled) { _screen.enabled = false; _screenOff = true; } }
            else { _screenOff = false; if (!FilmShown()) _screen.enabled = true; }
        }
        // The game's tablet is out: the PC screen shows the film, it must stay.
        bool Filming()
        {
            if (_tablet == null && Time.unscaledTime >= _nextTablet) { _nextTablet = Time.unscaledTime + 1f; _tablet = GameObject.Find("LCKTablet(Clone)"); }
            return _tablet != null && _tablet.activeInHierarchy;
        }
        // The game copies the film on the screen with an empty camera, and turns its own back on by itself afterwards.
        bool FilmShown()
        {
            int count = AllCameras(); bool shown = false;
            for (int i = 0; i < count && !shown; i++) shown = _cameras[i].cullingMask == 0 && _cameras[i] != _screen && OnScreen(_cameras[i]);
            Array.Clear(_cameras, 0, count); return shown;
        }

        // ---- The memory cleaner takes up to 3 ms of a frame: too long for a headset, so it works in smaller steps there.
        ulong _garbageBefore; bool _garbageSet;
        void Garbage()
        {
            bool wanted = XRSettings.isDeviceActive && GarbageCollector.isIncremental;
            if (wanted == _garbageSet) return;
            if (!wanted) { GiveGarbageBack(); return; }
            _garbageBefore = GarbageCollector.incrementalTimeSliceNanoseconds; _garbageSet = true;
            if (_garbageBefore > VrGarbageSlice) GarbageCollector.incrementalTimeSliceNanoseconds = VrGarbageSlice;
        }
        void GiveGarbageBack()
        {
            if (_garbageSet && GarbageCollector.incrementalTimeSliceNanoseconds == VrGarbageSlice) GarbageCollector.incrementalTimeSliceNanoseconds = _garbageBefore;
            _garbageSet = false;
        }

        // ---- The maps have no culling of their own: every button, screw and candle is drawn, even far away where it is smaller than a few pixels.
        // Unity's own level-of-detail component skips them, for each camera separately. Lights and flames stay: they are seen from far.
        readonly List<LODGroup> _groups = new List<LODGroup>();
        readonly HashSet<int> _ours = new HashSet<int>();
        readonly Stack<Transform> _todo = new Stack<Transform>();
        readonly List<GameObject> _roots = new List<GameObject>();
        readonly Renderer[] _one = new Renderer[1];
        readonly LOD[] _lods = new LOD[1];
        readonly System.Diagnostics.Stopwatch _clock = new System.Diagnostics.Stopwatch();
        float _scanAt;

        void SceneLoaded(Scene scene, LoadSceneMode mode) => _scanAt = Time.unscaledTime + 2f;
        void ZoneChanged(ZoneData[] zones) => _scanAt = Time.unscaledTime + 2f;

        void ScanTiny()
        {
            if (_todo.Count == 0)
            {
                if (Time.unscaledTime < _scanAt) return;
                _scanAt = Time.unscaledTime + ScanAgain;
                _ours.Clear(); _groups.RemoveAll(g => g == null); foreach (var g in _groups) _ours.Add(g.GetInstanceID());
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    var scene = SceneManager.GetSceneAt(i); if (!scene.isLoaded) continue;
                    scene.GetRootGameObjects(_roots); foreach (var root in _roots) _todo.Push(root.transform);
                }
                _roots.Clear();
            }
            _clock.Restart();
            while (_todo.Count > 0 && _clock.Elapsed.TotalMilliseconds < ScanBudget)
                for (int i = 0; i < 8 && _todo.Count > 0; i++) Look(_todo.Pop());
        }

        void Look(Transform item)
        {
            if (item == null || !item.gameObject.activeSelf) return;
            bool known = item.TryGetComponent(out LODGroup group);
            if (known && !_ours.Contains(group.GetInstanceID())) return; // the game already handles this one
            // Players, things that can be thrown and reserves are left alone, with everything they hold.
            if (item.TryGetComponent(out Rigidbody _) || item.TryGetComponent(out VRRig _) || item.TryGetComponent(out GorillaLocomotion.GTPlayer _) || item.TryGetComponent(out ObjectPools _)) return;
            if (!known && item.TryGetComponent(out MeshRenderer renderer) && !IsInterface(item, renderer)) Shrink(item, renderer);
            if (item.TryGetComponent(out Canvas _) || item.TryGetComponent(out GorillaPressableButton _) || item.TryGetComponent(out GorillaNetworking.GorillaKeyboardButton _)) return; // interfaces, with everything they hold
            for (int i = item.childCount - 1; i >= 0; i--) _todo.Push(item.GetChild(i));
        }

        static bool IsInterface(Transform item, MeshRenderer renderer)
        {
            if (item.TryGetComponent(out TMPro.TMP_Text _) || item.TryGetComponent(out TMPro.TMP_SubMesh _) || item.TryGetComponent(out GorillaPressableButton _) || item.TryGetComponent(out GorillaNetworking.GorillaKeyboardButton _)) return true;
            var material = renderer.sharedMaterial; if (material != null && material.renderQueue >= 2900) return true; // drawn text and see-through pictures
            string name = item.name; foreach (string word in Interface) if (name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return name.IndexOf("monkey", StringComparison.OrdinalIgnoreCase) < 0 || word != "key";
            return false;
        }

        void Shrink(Transform item, MeshRenderer renderer)
        {
            if (!item.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null) return;
            Bounds bounds = renderer.bounds; float radius = bounds.extents.magnitude;
            if (radius < .003f || radius > BiggestRadius) return;
            Vector3 scale = item.lossyScale; float biggest = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            if (biggest < .0001f || Mathf.Min(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)) < .0001f) return;
            string name = item.name; foreach (string word in Shining) if (name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return;
            var group = item.gameObject.AddComponent<LODGroup>(); if (group == null) return;
            _one[0] = renderer; _lods[0] = new LOD(Mathf.Min(Tiny, 2f * radius * NearShare), _one) { fadeTransitionWidth = Mark }; group.SetLODs(_lods); _one[0] = null;
            group.localReferencePoint = item.InverseTransformPoint(bounds.center); group.size = 2f * radius / biggest;
            _groups.Add(group); _ours.Add(group.GetInstanceID());
        }

        void ReleaseTiny()
        {
            foreach (var group in _groups) if (group != null) UnityEngine.Object.Destroy(group);
            _groups.Clear(); _ours.Clear(); _todo.Clear();
            // Copies the game made meanwhile of an object that carried ours.
            foreach (var group in UnityEngine.Object.FindObjectsByType<LODGroup>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (group.lodCount == 1 && Mathf.Abs(group.GetLODs()[0].fadeTransitionWidth - Mark) < .001f) UnityEngine.Object.Destroy(group);
        }
    }
}
#endregion

#region FpsHistory
namespace UltimateMenu
{
    using System;

    // Remembers the last frame times.
    internal sealed class FpsHistory
    {
        internal struct Sample { internal float Time, Fps, Duration; internal bool Active; }
        const int Capacity=256;
        readonly Sample[] _samples=new Sample[Capacity];
        int _next,_count,_frames;
        float _elapsed;
        bool _active;
        internal int Revision {get;private set;}
        internal int Count=>_count;
        internal Sample At(int index)=>_samples[(_next-_count+index+Capacity)%Capacity];
        internal void Record(float delta,float now,bool active)
        {
            if(delta<=0 || float.IsNaN(delta) || float.IsInfinity(delta)) return;
            if(active!=_active){_frames=0;_elapsed=0;_active=active;}
            _frames++;_elapsed+=delta;
            if(_elapsed<.25f) return;
            _samples[_next]=new Sample{Time=now,Fps=_frames/_elapsed,Duration=_elapsed,Active=active};
            _next=(_next+1)%Capacity;_count=Math.Min(_count+1,Capacity);Revision++;
            _frames=0;_elapsed=0;
        }
        internal void Stats(float now,out float current,out float average,out float minimum,out float maximum)
        {
            current=average=maximum=0;minimum=float.MaxValue;
            float duration=0,frames=0;
            for(int i=0;i<_count;i++)
            {
                Sample sample=At(i);if(now-sample.Time>60f) continue;
                current=sample.Fps;minimum=Math.Min(minimum,sample.Fps);maximum=Math.Max(maximum,sample.Fps);
                duration+=sample.Duration;frames+=sample.Fps*sample.Duration;
            }
            if(duration>0) average=frames/duration;else minimum=0;
        }
        internal static float ScaleMaximum(float value)
        {
            if(value<=72f) return 72f;
            double magnitude=Math.Pow(10,Math.Floor(Math.Log10(value/4)));
            float step=(float)(Math.Ceiling(value/4/magnitude)*magnitude);
            return (float)Math.Ceiling(value/step)*step;
        }
    }
}
#endregion

#region FpsGraph
namespace UltimateMenu
{
    using UnityEngine;

    // Draws the frame rate curve in the menu.
    internal sealed class FpsGraph
    {
        const int Width=512,Height=160;
        Texture2D _texture;
        readonly Color32[] _pixels=new Color32[Width*Height];
        int _revision=-1;
        float _maximum;
        Color _color;
        Color _inactiveColor;
        internal void Draw(MenuUI ui,FpsHistory history)
        {
            history.Stats(Time.unscaledTime,out float current,out float average,out float minimum,out float maximum);
            float scale=FpsHistory.ScaleMaximum(maximum);
            ui.Label(current.ToString("0")+" FPS",Theme.Text,20,true);
            ui.Label(I18n.T("FPS.Average")+" "+average.ToString("0")+"  ·  "+I18n.T("FPS.Min")+" "+minimum.ToString("0")+"  ·  "+I18n.T("FPS.Max")+" "+maximum.ToString("0"),Theme.Dim,10);
            float height=176f*UI.Scale;
            Rect row=GUILayoutUtility.GetRect(GUIContent.none,GUIStyle.none,GUILayout.ExpandWidth(true),GUILayout.Height(height));
            Rect plot=new Rect(row.x+48f*UI.Scale,row.y+8f*UI.Scale,Mathf.Max(1,row.width-56f*UI.Scale),height-34f*UI.Scale);
            UI.DrawRounded(plot,MenuStyle.Input,8);
            for(int i=0;i<=4;i++)
            {
                float y=plot.y+plot.height*i/4f;
                Color grid=Theme.Text;grid.a=.1f;
                UI.DrawRounded(new Rect(plot.x,y,plot.width,UI.Scale),grid,0);
                GUI.Label(new Rect(row.x,y-9f*UI.Scale,40f*UI.Scale,20f*UI.Scale),(scale*(1f-i/4f)).ToString("0"),UI.Sty(UI.SecondaryText,8,false,TextAnchor.MiddleRight));
            }
            if(Event.current.type==EventType.Repaint)
            {
                if(_texture==null) _texture=new Texture2D(Width,Height,TextureFormat.RGBA32,false){filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.HideAndDontSave};
                if(_revision!=history.Revision || _maximum!=scale || _color!=Theme.Accent || _inactiveColor!=Theme.Dim)
                {Build(history,scale);_revision=history.Revision;_maximum=scale;_color=Theme.Accent;_inactiveColor=Theme.Dim;}
                GUI.DrawTexture(plot,_texture);
            }
            GUI.Label(new Rect(plot.x,plot.yMax+4f*UI.Scale,80f*UI.Scale,20f*UI.Scale),"60 s",UI.Sty(Theme.Dim,9));
            GUI.Label(new Rect(plot.center.x-40f*UI.Scale,plot.yMax+4f*UI.Scale,80f*UI.Scale,20f*UI.Scale),"30 s",UI.Sty(Theme.Dim,9,false,TextAnchor.MiddleCenter));
            GUI.Label(new Rect(plot.xMax-80f*UI.Scale,plot.yMax+4f*UI.Scale,80f*UI.Scale,20f*UI.Scale),"0 s",UI.Sty(Theme.Dim,9,false,TextAnchor.MiddleRight));
        }
        void Build(FpsHistory history,float scale)
        {
            System.Array.Clear(_pixels,0,_pixels.Length);
            if(history.Count>0)
            {
                float now=history.At(history.Count-1).Time;
                bool hasPrevious=false;Vector2 previous=Vector2.zero;bool previousActive=false;
                for(int i=0;i<history.Count;i++)
                {
                    var sample=history.At(i);float age=now-sample.Time;if(age>60) continue;
                    Vector2 point=new Vector2((1-age/60f)*(Width-1),Mathf.Clamp01(sample.Fps/scale)*(Height-1));
                    if(hasPrevious) Line(previous,point,sample.Active?Theme.Accent:Theme.Dim);
                    if(hasPrevious && previousActive!=sample.Active)
                        Line(new Vector2(point.x,0),new Vector2(point.x,Height-1),new Color(1,1,1,.18f));
                    previous=point;previousActive=sample.Active;hasPrevious=true;
                }
            }
            _texture.SetPixels32(_pixels);_texture.Apply(false,false);
        }
        void Line(Vector2 from,Vector2 to,Color color)
        {
            int steps=Mathf.Max(1,Mathf.CeilToInt(Mathf.Max(Mathf.Abs(to.x-from.x),Mathf.Abs(to.y-from.y))));
            for(int i=0;i<=steps;i++)
            {
                Vector2 p=Vector2.Lerp(from,to,(float)i/steps);int x=Mathf.FloorToInt(p.x),y=Mathf.FloorToInt(p.y);
                float dx=p.x-x,dy=p.y-y;
                Pixel(x,y,color,(1-dx)*(1-dy));Pixel(x+1,y,color,dx*(1-dy));Pixel(x,y+1,color,(1-dx)*dy);Pixel(x+1,y+1,color,dx*dy);
            }
        }
        void Pixel(int x,int y,Color color,float weight)
        {
            if(x<0||x>=Width||y<0||y>=Height||weight<=0) return;
            int index=y*Width+x;float alpha=Mathf.Clamp01(color.a*weight*1.8f);
            Color old=_pixels[index];if(alpha>old.a) _pixels[index]=new Color(color.r,color.g,color.b,alpha);
        }
        internal void Dispose(){if(_texture!=null) Object.Destroy(_texture);_texture=null;}
    }
}
#endregion

#region GameTexts
namespace UltimateMenu
{
    using System.Collections.Generic;
    using System.Reflection.Emit;
    using GorillaTag;
    using HarmonyLib;
    using UnityEngine;

    // Keeps the game's boards and buttons visible a little further, without flashing at the limit.
    [HarmonyPatch(typeof(StaticLodManager), nameof(StaticLodManager.Register))]
    static class GameTextsFurther
    {
        const float Far = 18f;
        static readonly AccessTools.FieldRef<StaticLodGroup, float> Distance = Find();
        static AccessTools.FieldRef<StaticLodGroup, float> Find()
        {
            try { return AccessTools.FieldRefAccess<StaticLodGroup, float>("uiFadeDistanceMax"); }
            catch (System.Exception e) { Log.Err("Game texts", e); return null; } // the game renamed it: its own distance is kept
        }

        // A group the game keeps very short on purpose is only doubled.
        static void Prefix(StaticLodGroup lodGroup)
        {
            if (lodGroup == null || Distance == null) return;
            ref float distance = ref Distance(lodGroup);
            if (distance > 0f && distance < Far) distance = Mathf.Min(distance * 2f, Far);
        }
    }

    // Applies the change to the game code that hides far texts.
    [HarmonyPatch(typeof(StaticLodManager), nameof(StaticLodManager.SliceUpdate))]
    static class GameTextsSteady
    {
        const float GameMargin = .01f, Margin = 60f; // squared metres: 18 m to appear, about 19.6 m to disappear (the game: half a millimetre)

        // The first margin of the method is the one of the boards, the second one belongs to the buttons' touch: left as it is.
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)
        {
            bool done = false;
            foreach (var line in code)
            {
                if (!done && line.opcode == OpCodes.Ldc_R4 && line.operand is float value && Mathf.Abs(value - GameMargin) < .0001f) { line.operand = Margin; done = true; }
                yield return line;
            }
            if (!done) Log.Info("[Texts] the game changed: its own distance is kept");
        }
    }
}
#endregion
