// Controls the desktop camera, its input bindings and keyframe playback.

using UnityEngine;
using UnityEngine.InputSystem;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace UltimateMenu
{
    public class GorillaCamera : MonoBehaviour
    {
        public static GorillaCamera Instance { get; private set; }

        public bool Enabled => MenuUI.Instance != null && MenuUI.Instance.IsModEnabled("Camera.Title");
        private bool _wasEnabled;

        public bool Active { get; private set; }
        public bool IsPlayingKeyframes { get; private set; }
        public bool LoopKeyframes { get; private set; }
        public GameObject LckCamera => lckCamera;

        private GameObject lckCamera;
        private float rotX, rotY;
        public float speed = 5f, sens = 2f;
        private const float PITCH = 85f;

        private enum MoveDir { Forward, Back, Left, Right, Up, Down }

        static string LabelFor(MoveDir dir, Layout layout)
        {
            if (layout == Layout.Azerty)
                switch (dir)
                {
                    case MoveDir.Forward: return "Z";
                    case MoveDir.Back: return "S";
                    case MoveDir.Left: return "Q";
                    case MoveDir.Right: return "D";
                    case MoveDir.Up: return "E";
                    case MoveDir.Down: return "A";
                }
            else
                switch (dir)
                {
                    case MoveDir.Forward: return "W";
                    case MoveDir.Back: return "S";
                    case MoveDir.Left: return "A";
                    case MoveDir.Right: return "D";
                    case MoveDir.Up: return "E";
                    case MoveDir.Down: return "Q";
                }
            return "?";
        }

        static Key KeyFor(MoveDir dir, Layout layout)
        {
            switch(dir)
            {
                case MoveDir.Forward:return Key.W;case MoveDir.Back:return Key.S;
                case MoveDir.Left:return Key.A;case MoveDir.Right:return Key.D;
                case MoveDir.Up:return Key.E;case MoveDir.Down:return Key.Q;
                default:return Key.None;
            }
        }

        static Key? KCtoKeyStatic(KeyCode kc) => (kc >= KeyCode.A && kc <= KeyCode.Z) ? Key.A + (kc - KeyCode.A) : (Key?)null;

        static string DisplayFor(MoveDir dir, Layout layout)
        {
            if(layout==Layout.Azerty) return LabelFor(dir,layout);
            var keyboard=Keyboard.current;
            string label=keyboard!=null?keyboard[KeyFor(dir,layout)].displayName:null;
            return !string.IsNullOrEmpty(label)?label.ToUpperInvariant():LabelFor(dir,layout);
        }
        public static string MovementKeys
        {
            get {Layout layout=KeyLayout.Current;return DisplayFor(MoveDir.Forward,layout)+" "+DisplayFor(MoveDir.Back,layout)+" "+DisplayFor(MoveDir.Left,layout)+" "+DisplayFor(MoveDir.Right,layout)+" · "+DisplayFor(MoveDir.Down,layout)+" / "+DisplayFor(MoveDir.Up,layout);}
        }

        public List<CamKF> Keyframes = new List<CamKF>();
        public int selectedKF = -1;
        public KeyCode keyAddKF = KeyCode.K;

        private Transform playerHead;
        private bool waitingRebind;
        private int kfIndex; private float kfT;

        private enum CamState { None, Finding, Ready }
        private CamState _state = CamState.None;

        void Awake() { Instance = this; LoadConfig(); LoadKeyframes(); FindPlayerHead(); }
        void Start() { MenuUI.Instance?.RegisterPage("Camera.Title", DrawPage, MenuCategory.Camera); }

        void FindPlayerHead()
        {
            var rig = GameObject.Find("Player Objects/Local VRRig/Local Gorilla Player");
            if (rig != null) playerHead = rig.transform.Find("rig/body_pivot/head_pivot/head");
        }

        void LoadConfig()
        {
            speed = MenuPrefs.GetFloat("MUM_CamSpeed", 5f);
            sens = MenuPrefs.GetFloat("MUM_CamSens", 2f);
            keyAddKF = GetKey("MUM_CamAddKF", KeyCode.K);
            LoopKeyframes = MenuPrefs.GetInt("MUM_CamLoop", 0) == 1;
        }

        KeyCode GetKey(string p, KeyCode d) { try { return (KeyCode)Enum.Parse(typeof(KeyCode), MenuPrefs.GetString(p, d.ToString())); } catch { return d; } }
        public void SetKey(string n, KeyCode k) { MenuPrefs.SetString("MUM_" + n, k.ToString()); MenuPrefs.Save(); LoadConfig(); }
        public void ReloadConfig() => LoadConfig();

        void SaveSpeedSens() { MenuPrefs.SetFloat("MUM_CamSpeed", speed); MenuPrefs.SetFloat("MUM_CamSens", sens); MenuPrefs.Save(); }
        void SaveLoop() { MenuPrefs.SetInt("MUM_CamLoop", LoopKeyframes ? 1 : 0); MenuPrefs.Save(); }

        void Update()
        {
            bool nowEnabled = Enabled;
            if (nowEnabled != _wasEnabled)
            {
                _wasEnabled = nowEnabled;
                if (nowEnabled) SpawnCameraClone(); else ReleaseCameraClone();
            }

            if (Keyboard.current == null) return;
            HandleRebind();

            if (!Active) return;
            if (lckCamera == null || !lckCamera.activeInHierarchy) { Disable(); return; }
            if (IsKeyDown(keyAddKF)) AddKF();
            if (IsKeyDown(KeyCode.Delete) && selectedKF >= 0 && selectedKF < Keyframes.Count) { Keyframes.RemoveAt(selectedKF); selectedKF = -1; }
            if (IsPlayingKeyframes) { PlayKF(); return; }
            Move(Keyboard.current);
            var mouse = Mouse.current;
            if (mouse == null) return;
            if (mouse.rightButton?.isPressed == true) MouseLook(mouse);
            float scroll = mouse.scroll?.ReadValue().y ?? 0f;
            if (Mathf.Abs(scroll) > 0.01f) { speed = Mathf.Clamp(speed + scroll * 0.005f, 1f, 20f); SaveSpeedSens(); }
        }

        public void SpawnCameraClone()
        {
            if (_state != CamState.None) return;
            var existing = GameObject.Find("LCKTablet(Clone)");
            if (existing != null) GrabCamera(existing);
            else TriggerSpawn();
        }

        void ReleaseCameraClone()
        {
            IsPlayingKeyframes = false;
            if (Active) Disable();
            CancelInvoke(nameof(DelayedFind));
            // The game owns the LCK tablet and its monitor lifecycle.
            lckCamera = null;
            _state = CamState.None;
        }

        void TriggerSpawn()
        {
            try
            {
                var wallGO = GameObject.Find("WallSpawner");
                if (wallGO == null) return;
                var wallComp = wallGO.GetComponents<Component>().FirstOrDefault(c => c != null && c.GetType().Name == "LckWallCameraSpawner");
                if (wallComp == null) return;
                var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
                var getOrCreate = wallComp.GetType().GetMethod("GetOrCreateBodyCameraSpawner", flags);
                if (getOrCreate == null) return;
                var bodySpawner = getOrCreate.Invoke(wallComp, null);
                if (bodySpawner == null) return;
                var spawnMethod = bodySpawner.GetType().GetMethod("SpawnCamera", flags);
                if (spawnMethod == null) return;
                try { spawnMethod.Invoke(bodySpawner, new object[spawnMethod.GetParameters().Length]); } catch { }
                _state = CamState.Finding;
                Invoke(nameof(DelayedFind), 0.5f);
            }
            catch (Exception e) { Log.Err("GorillaCamera.TriggerSpawn", e); }
        }

        void DelayedFind() { FindCamera(); if (_state == CamState.Finding) Invoke(nameof(DelayedFind), 0.5f); }

        void FindCamera()
        {
            var found = GameObject.Find("LCKTablet(Clone)");
            if (found != null) GrabCamera(found);
        }

        void GrabCamera(GameObject go)
        {
            CancelInvoke(nameof(DelayedFind));
            lckCamera = go;
            lckCamera.transform.SetParent(null);
            MoveToPlayer();
            _state = CamState.Ready;
            Enable();
        }

        void MoveToPlayer()
        {
            if (lckCamera == null) return;
            if (playerHead != null) { lckCamera.transform.position = playerHead.position + playerHead.forward * 1.5f; lckCamera.transform.rotation = Quaternion.LookRotation(-playerHead.forward, Vector3.up); }
            else { var cam = Camera.main; if (cam != null) { lckCamera.transform.position = cam.transform.position + cam.transform.forward * 1.5f; lckCamera.transform.rotation = Quaternion.LookRotation(-cam.transform.forward, Vector3.up); } }
        }

        Key? KCtoKey(KeyCode kc)
        {
            if (kc >= KeyCode.A && kc <= KeyCode.Z) return Key.A + (kc - KeyCode.A);
            if (kc >= KeyCode.Alpha0 && kc <= KeyCode.Alpha9) return Key.Digit0 + (kc - KeyCode.Alpha0);
            if (kc >= KeyCode.F1 && kc <= KeyCode.F12) return Key.F1 + (kc - KeyCode.F1);
            if (kc >= KeyCode.Keypad0 && kc <= KeyCode.Keypad9) return Key.Numpad0 + (kc - KeyCode.Keypad0);
            switch (kc)
            {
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
                default: return null;
            }
        }

        KeyCode KeyToKC(Key key)
        {
            if (key >= Key.A && key <= Key.Z) return KeyCode.A + (key - Key.A);
            if (key >= Key.Digit0 && key <= Key.Digit9) return KeyCode.Alpha0 + (key - Key.Digit0);
            if (key >= Key.F1 && key <= Key.F12) return KeyCode.F1 + (key - Key.F1);
            if (key >= Key.Numpad0 && key <= Key.Numpad9) return KeyCode.Keypad0 + (key - Key.Numpad0);
            switch (key)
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

        bool IsKeyDown(KeyCode kc) { var kb = Keyboard.current; if (kb == null) return false; var k = KCtoKey(kc); return k.HasValue && kb[k.Value]?.wasPressedThisFrame == true; }

        string _currentRebindTarget = "";
        public void StartLocalRebind(string t) { waitingRebind = true; _currentRebindTarget = t; }

        // Processes keyboard input while the player is assigning a camera shortcut.
        void HandleRebind()
        {
            var keyboard = Keyboard.current;
            if (!waitingRebind || keyboard == null) return;
            if (keyboard.escapeKey?.wasPressedThisFrame != true)
            {
                foreach (var key in keyboard.allKeys)
                {
                    if (key?.wasPressedThisFrame != true) continue;
                    KeyCode code = KeyToKC(key.keyCode);
                    if (code == KeyCode.None || code == KeyCode.Escape) continue;
                    SetKey(_currentRebindTarget, code);
                    waitingRebind = false;
                    _currentRebindTarget = "";
                    return;
                }
                return;
            }
            waitingRebind = false;
            _currentRebindTarget = "";
        }

        void Move(Keyboard kb)
        {
            if (lckCamera == null || kb == null) return;
            var t = lckCamera.transform; var d = Vector3.zero;
            Layout layout = KeyLayout.Current;

            Key fwd = KeyFor(MoveDir.Forward, layout), bck = KeyFor(MoveDir.Back, layout), lft = KeyFor(MoveDir.Left, layout);
            Key rgt = KeyFor(MoveDir.Right, layout), up = KeyFor(MoveDir.Up, layout), dwn = KeyFor(MoveDir.Down, layout);

            if (fwd != Key.None && kb[fwd]?.isPressed == true) d += t.forward;
            if (bck != Key.None && kb[bck]?.isPressed == true) d -= t.forward;
            if (lft != Key.None && kb[lft]?.isPressed == true) d -= t.right;
            if (rgt != Key.None && kb[rgt]?.isPressed == true) d += t.right;
            if (up != Key.None && kb[up]?.isPressed == true) d += Vector3.up;
            if (dwn != Key.None && kb[dwn]?.isPressed == true) d -= Vector3.up;
            if (kb.leftShiftKey?.isPressed == true) d *= 2f;
            if (kb.leftCtrlKey?.isPressed == true) d *= 0.5f;
            t.position += d * speed * Time.deltaTime;
        }

        void MouseLook(Mouse m)
        {
            if (lckCamera == null) return;
            var delta = m.delta.ReadValue();
            rotY += delta.x * sens * 0.1f;
            rotX = Mathf.Clamp(rotX - delta.y * sens * 0.1f, -PITCH, PITCH);
            lckCamera.transform.rotation = Quaternion.Euler(rotX, rotY, 0f);
        }

        public void Enable()
        {
            if (lckCamera == null || !lckCamera.activeInHierarchy) { _state = CamState.None; return; }
            rotX = lckCamera.transform.eulerAngles.x; rotY = lckCamera.transform.eulerAngles.y;
            Cursor.lockState = CursorLockMode.Confined; Cursor.visible = true; Active = true;
        }

        public void Disable()
        {
            IsPlayingKeyframes = false;
            if (lckCamera != null && playerHead != null) { lckCamera.transform.position = playerHead.position + playerHead.forward * -1f + Vector3.up * 0.2f; lckCamera.transform.rotation = playerHead.rotation; }
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true; Active = false;
            if (lckCamera != null && lckCamera.activeInHierarchy) _state = CamState.Ready;
            else { lckCamera = null; _state = CamState.None; }
        }

        public void TeleportCamera(Vector3 pos, Quaternion rot) { if (lckCamera == null) return; lckCamera.transform.position = pos; lckCamera.transform.rotation = rot; rotX = rot.eulerAngles.x; rotY = rot.eulerAngles.y; }

        public void AddKF()
        {
            if (lckCamera == null) return;
            var kf = new CamKF(lckCamera.transform.position, lckCamera.transform.rotation, "KF " + (Keyframes.Count + 1));
            if (Keyframes.Count > 0) { var prev = Keyframes[^1]; var tang = (kf.Pos - prev.Pos) * 0.33f; prev.TOut = tang; kf.TIn = -tang; }
            Keyframes.Add(kf); selectedKF = Keyframes.Count - 1;
        }

        public void StartPlay() { if (lckCamera!=null && Keyframes.Count >= 2) { if(!Active)Enable();if(!Active)return;kfIndex = 0; kfT = 0f; IsPlayingKeyframes = true; } }
        public void StopPlay() => IsPlayingKeyframes = false;
        public void SetLoop(bool loop) { LoopKeyframes = loop; SaveLoop(); }

        void PlayKF()
        {
            if (kfIndex >= Keyframes.Count - 1)
            {
                if (LoopKeyframes && Keyframes.Count >= 2) { kfIndex = 0; kfT = 0f; }
                else { IsPlayingKeyframes = false; return; }
            }
            var f = Keyframes[kfIndex]; var t = Keyframes[kfIndex + 1];
            kfT += Time.deltaTime / Mathf.Max(0.01f, t.Duration);
            float e = Mathf.Clamp01(kfT), et = t.Ease == EaseT.Smooth ? Mathf.SmoothStep(0f, 1f, e) : e;
            lckCamera.transform.position = t.Ease == EaseT.Bezier ? Bezier(f.Pos, f.Pos + f.TOut, t.Pos + t.TIn, t.Pos, et) : Vector3.Lerp(f.Pos, t.Pos, et);
            lckCamera.transform.rotation = Quaternion.Slerp(f.Rot, t.Rot, et);
            if (kfT >= 1f) { kfIndex++; kfT = 0f; }
        }

        Vector3 Bezier(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t) { float u = 1f - t; return u * u * u * p0 + 3f * u * u * t * p1 + 3f * u * t * t * p2 + t * t * t * p3; }

        bool _layoutHasCamera, _layoutWaitingRebind;
        CamKF[] _layoutKeyframes = Array.Empty<CamKF>();
        CamKF? _layoutSelected;

        void DrawPage(MenuUI ui)
        {
            if (Active && (lckCamera == null || !lckCamera.activeInHierarchy)) Disable();

            if (Event.current.type == EventType.Layout)
            {
                _layoutHasCamera = lckCamera != null;
                _layoutWaitingRebind = waitingRebind;
                _layoutKeyframes = Keyframes.ToArray();
                _layoutSelected = selectedKF >= 0 && selectedKF < Keyframes.Count ? Keyframes[selectedKF] : null;
            }

            ui.Section(I18n.T("Camera.Title"));
            Layout layout = KeyLayout.Current;

            ui.Space(6);
            ui.BeginCard();
            ui.Label(I18n.T("Camera.Prepare"),Theme.Text,11,true);
            if (!_layoutHasCamera)
            {
                if(ui.Btn(I18n.T("Camera.Show"),ui.TB3,Theme.Text) && Enabled) SpawnCameraClone();
            }
            else
            {
                if(ui.Btn(I18n.T("Camera.PlaceFront"),ui.TB3,Theme.Text) && Enabled) MoveToPlayer();
                bool pc=ui.Toggle(I18n.T("Camera.PCControl"),Active);
                if(pc!=Active && Enabled){if(pc)Enable();else{StopPlay();Active=false;}}
            }
            float newSpeed = ui.Slider(I18n.T("Camera.Speed"), speed, 1f, 20f, "0.0");
            float newSens = ui.Slider(I18n.T("Camera.Sensitivity"), sens, 0.5f, 10f, "0.0");
            if (Enabled && (!Mathf.Approximately(newSpeed, speed) || !Mathf.Approximately(newSens, sens))) { speed = newSpeed; sens = newSens; SaveSpeedSens(); }
            ui.Space(6); ui.Separator(); ui.Space(6);

            ui.Label(
                I18n.T("Camera.MoveKeysLabel") + "  " +
                MovementKeys + " " + I18n.T("Camera.UpDownSuffix"),
                Theme.Dim, 9);
            ui.Space(4);

            if (_layoutWaitingRebind)
            {
                ui.Label(I18n.T("Camera.WaitingKey"), Theme.Accent, 10, true);
                ui.Label(I18n.T("Camera.EscapeCancel"), Theme.Dim, 8);
            }
            else if (ui.RebindBtn(I18n.T("Camera.AddKF"), keyAddKF) && Enabled) StartLocalRebind("CamAddKF");
            ui.EndCard();

            ui.Space(6); ui.Section(I18n.T("Camera.Keyframes") + " (" + _layoutKeyframes.Length + ")");
            ui.BeginCard();
            if (_layoutKeyframes.Length == 0) ui.Label(I18n.T("Camera.NoKeyframes"), Theme.Dim, 9);
            else
                foreach (var kf in _layoutKeyframes)
                {
                    bool sel = ReferenceEquals(kf, _layoutSelected);
                    GUILayout.BeginHorizontal();
                    if (ui.Btn((sel ? "> " : "   ") + kf.Label + " - " + kf.Duration.ToString("F1") + "s - " + I18n.T("Camera."+kf.Ease), sel ? ui.TA : ui.TB3, sel ? Color.white : Theme.Text) && Enabled) selectedKF = Keyframes.IndexOf(kf);
                    GUILayout.Space(4);
                    if (ui.SmallBtn(I18n.T("Camera.Go"), ui.TB3, Theme.Accent) && Enabled) TeleportCamera(kf.Pos, kf.Rot);
                    if (ui.SmallBtn("X", ui.TR, Color.white) && Enabled)
                    {
                        int actualIndex = Keyframes.IndexOf(kf);
                        if (actualIndex >= 0)
                        {
                            Keyframes.RemoveAt(actualIndex);
                            if (selectedKF == actualIndex) selectedKF = -1;
                            else if (selectedKF > actualIndex) selectedKF--;
                        }
                    }
                    GUILayout.EndHorizontal();

                    if (sel)
                    {
                        ui.Space(2);
                        float newDur = ui.Slider(I18n.T("Camera.Duration"), kf.Duration, 0.5f, 10f, "0.0", 70f);
                        if (Enabled && !Mathf.Approximately(newDur, kf.Duration)) kf.Duration = newDur;
                        ui.Label(I18n.T("Camera.Mode"), Theme.Dim, 9, false, TextAnchor.MiddleLeft);
                        string[] modes = { I18n.T("Camera.Linear"), I18n.T("Camera.Smooth"), I18n.T("Camera.Bezier") };
                        int easing = ui.ModePicker(modes, (int)kf.Ease);
                        if (Enabled && easing != (int)kf.Ease) kf.Ease = (EaseT)easing;
                    }
                    ui.Space(4);
                }
            ui.Space(4);
            if (ui.Btn(I18n.T("Camera.AddKF"), ui.TB3, Theme.Text) && Enabled) AddKF();
            ui.EndCard();

            ui.Space(6);
            ui.BeginCard();
            bool newLoop = ui.Toggle(I18n.T("Camera.Loop"), LoopKeyframes, 140f);
            if (Enabled && newLoop != LoopKeyframes) SetLoop(newLoop);
            ui.Space(6);
            if (ui.Btn(IsPlayingKeyframes ? I18n.T("Camera.Stop") : I18n.T("Camera.Start"), IsPlayingKeyframes ? ui.TR : ui.TA, Color.white) && Enabled) { if (IsPlayingKeyframes) StopPlay(); else StartPlay(); }
            ui.EndCard();
        }

        [Serializable] sealed class CameraPreset { public List<CamKF> frames = new List<CamKF>(); }
        string _lastKeyframesJson;
        void LoadKeyframes()
        {
            try
            {
                string json = MenuPrefs.GetString("MUM_CameraKeyframes", "");
                if (!string.IsNullOrEmpty(json))
                {
                    var preset = JsonUtility.FromJson<CameraPreset>(json);
                    if (preset?.frames != null && preset.frames.Count <= 256)
                        Keyframes = preset.frames.FindAll(frame => frame != null);
                }
            }
            catch (Exception e) { Log.Err("Camera preset", e); }
        }
        void SaveKeyframes()
        {
            string json = JsonUtility.ToJson(new CameraPreset { frames = Keyframes });
            if (json == _lastKeyframesJson) return;
            _lastKeyframesJson = json;
            MenuPrefs.SetString("MUM_CameraKeyframes", json);
        }
        void LateUpdate() { SaveKeyframes(); }
        void OnDestroy() { SaveKeyframes(); MenuPrefs.Save(); if (Active) Disable(); }
    }

    [Serializable]
    public class CamKF
    {
        public Vector3 Pos, TIn, TOut;
        public Quaternion Rot;
        public string Label;
        public float Duration = 2f;
        public EaseT Ease = EaseT.Smooth;
        public CamKF(Vector3 p, Quaternion r, string l) { Pos = p; Rot = r; Label = l; }
    }

    public enum EaseT { Linear, Smooth, Bezier }
}
