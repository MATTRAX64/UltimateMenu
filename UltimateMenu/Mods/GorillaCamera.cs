// Controls the desktop camera: free camera, keyframes, casting and the LIV tablet.

#region GorillaCamera
namespace UltimateMenu
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Runtime.Serialization;
    using System.Runtime.Serialization.Json;
    using System.Text;
    using UnityEngine;
    using UnityEngine.InputSystem;

    // Free camera on PC, field of view and keyframe paths.
    public class GorillaCamera : MonoBehaviour
    {
        public static GorillaCamera Instance { get; private set; }

        public bool Enabled => MenuUI.Instance != null && MenuUI.Instance.IsModEnabled("Camera.Title");
        private bool _wasEnabled;

        // Free: moved with the keyboard and mouse. Player and Sky: GorillaCasting moves the camera.
        public enum FilmMode { Free = 0, Player = 1, Sky = 2 }
        const string ModePref = "MUM_CamMode";
        public FilmMode Film { get; private set; }

        public bool Active { get; private set; }
        public bool IsPlayingKeyframes { get; private set; }
        public bool LoopKeyframes { get; private set; }
        public GameObject LckCamera => lckCamera;
        public bool HasCamera => lckCamera != null && lckCamera.activeInHierarchy;

        private GameObject lckCamera;
        private float rotX, rotY;
        // What is shown follows the wanted direction and speed softly.
        const float TurnSoftness = 25f, MoveSoftness = 9f;
        float _shownX, _shownY, _movedAt = -100f;
        Vector3 _velocity;
        bool _looking;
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
        private float _findUntil, _nextKeyframeSave;
        private bool _flipped, _cameraMissing;

        void Awake() { Instance = this; MergeOldPages(); LoadConfig(); LoadKeyframes(); FindPlayerHead(); }
        void Start() { MenuUI.Instance?.RegisterPage("Camera.Title", DrawPage, MenuCategory.Camera); }

        // Casting used to be a separate mod with its own switch. Keep what was on, once.
        static void MergeOldPages()
        {
            if (MenuPrefs.HasKey(ModePref)) return;
            bool casting = MenuPrefs.GetInt("MUM_ModEnabled_Casting.Title", 0) == 1;
            MenuPrefs.SetInt(ModePref, casting ? 1 + Mathf.Clamp(MenuPrefs.GetInt("MUM_CastView", 0), 0, 1) : 0);
            if (casting) MenuPrefs.SetInt("MUM_ModEnabled_Camera.Title", 1);
            MenuPrefs.Save();
        }

        void SetFilm(FilmMode mode)
        {
            if (mode == Film) return;
            Film = mode;
            MenuPrefs.SetInt(ModePref, (int)mode); MenuPrefs.Save();
            if (mode != FilmMode.Free) { ReleaseControl(); return; }
            // The free camera starts from where the casting camera was.
            if (!Enabled) return;
            if (HasCamera) Enable(); else SpawnCameraClone();
        }

        // Direction of the picture. The tablet itself points elsewhere when its camera is flipped.
        Quaternion ViewRotation
        {
            get => lckCamera.transform.rotation * Quaternion.Inverse(LivCamera.FlipTurn(lckCamera));
            set => lckCamera.transform.rotation = value * LivCamera.FlipTurn(lckCamera);
        }

        void ReadAngles()
        {
            Vector3 angles = ViewRotation.eulerAngles;
            rotX = Mathf.Clamp(Mathf.DeltaAngle(0f, angles.x), -PITCH, PITCH); rotY = angles.y;
            _shownX = rotX; _shownY = rotY;
            _flipped = LivCamera.IsFlipped(lckCamera);
        }

        void FindPlayerHead()
        {
            var rig = GameObject.Find("Player Objects/Local VRRig/Local Gorilla Player");
            if (rig != null) playerHead = rig.transform.Find("rig/body_pivot/head_pivot/head");
            if (playerHead == null) playerHead = RigParts.Head(VRRig.LocalRig);
        }

        void LoadConfig()
        {
            speed = MenuPrefs.GetFloat("MUM_CamSpeed", 5f);
            sens = MenuPrefs.GetFloat("MUM_CamSens", 2f);
            keyAddKF = GetKey("MUM_CamAddKF", KeyCode.K);
            LoopKeyframes = MenuPrefs.GetInt("MUM_CamLoop", 0) == 1;
            Film = (FilmMode)Mathf.Clamp(MenuPrefs.GetInt(ModePref, 0), 0, 2);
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
            if (!HasCamera) { Disable(); return; }
            // Flipped by hand on the tablet: keep moving in the direction that is seen.
            if (_flipped != LivCamera.IsFlipped(lckCamera)) ReadAngles();
            bool typing = MenuUI.Typing;
            if (!typing && IsKeyDown(keyAddKF)) AddKF();
            if (!typing && IsKeyDown(KeyCode.Delete) && selectedKF >= 0 && selectedKF < Keyframes.Count) { Keyframes.RemoveAt(selectedKF); selectedKF = -1; }
            if (IsPlayingKeyframes) { _movedAt = Time.unscaledTime; _velocity = Vector3.zero; PlayKF(); return; }
            var mouse = Mouse.current;
            bool look = mouse?.rightButton?.isPressed == true;
            // The tablet may have been turned by hand since the last time.
            if (look && !_looking && Mathf.Approximately(_shownX, rotX) && Mathf.Approximately(_shownY, rotY)) ReadAngles();
            _looking = look;
            if (look) MouseLook(mouse);
            Glide(typing ? Vector3.zero : WantedVelocity(Keyboard.current));
            if (mouse == null) return;
            float scroll = mouse.scroll?.ReadValue().y ?? 0f;
            if (Mathf.Abs(scroll) > 0.01f) { speed = Mathf.Clamp(speed + scroll * 0.005f, 1f, 20f); SaveSpeedSens(); }
        }

        // True when the camera is there or on its way.
        public bool SpawnCameraClone()
        {
            if (_state == CamState.Ready && !HasCamera) _state = CamState.None;
            if (_state == CamState.Finding && Time.unscaledTime > _findUntil) _state = CamState.None;
            if (_state == CamState.None)
            {
                var existing = GameObject.Find("LCKTablet(Clone)");
                if (existing != null) GrabCamera(existing);
                else TriggerSpawn();
            }
            _cameraMissing = _state == CamState.None;
            return !_cameraMissing;
        }

        void ReleaseCameraClone()
        {
            IsPlayingKeyframes = false;
            if (Active) Disable();
            CancelInvoke(nameof(DelayedFind));
            LivCamera.Smooth(null, false, false, false);
            // The game owns the LCK tablet and its monitor lifecycle.
            lckCamera = null;
            _state = CamState.None;
            _cameraMissing = false;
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
                _findUntil = Time.unscaledTime + 10f;
                Invoke(nameof(DelayedFind), 0.5f);
            }
            catch (Exception e) { Log.Err("GorillaCamera.TriggerSpawn", e); }
        }

        void DelayedFind() { FindCamera(); if (_state == CamState.Finding && Time.unscaledTime < _findUntil) Invoke(nameof(DelayedFind), 0.5f); }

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
            _cameraMissing = false;
            LivCamera.UseTabletView(lckCamera);
            MoveToPlayer();
            _state = CamState.Ready;
            if (Film == FilmMode.Free) Enable();
        }

        void MoveToPlayer()
        {
            if (lckCamera == null) return;
            if (playerHead == null) FindPlayerHead();
            Transform head = playerHead != null ? playerHead : Camera.main != null ? Camera.main.transform : null;
            if (head == null) return;
            float size = VRRig.LocalRig != null ? Mathf.Clamp(VRRig.LocalRig.scaleFactor, .05f, 5f) : 1f;
            lckCamera.transform.position = head.position + head.forward * (1.5f * size);
            ViewRotation = Quaternion.LookRotation(-head.forward, Vector3.up);
            if (Active) { ReadAngles(); _velocity = Vector3.zero; }
        }

        Key? KCtoKey(KeyCode kc)
        {
            if (kc >= KeyCode.A && kc <= KeyCode.Z) return Key.A + (kc - KeyCode.A);
            if (kc == KeyCode.Alpha0) return Key.Digit0;
            if (kc >= KeyCode.Alpha1 && kc <= KeyCode.Alpha9) return Key.Digit1 + (kc - KeyCode.Alpha1);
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
            if (key == Key.Digit0) return KeyCode.Alpha0;
            if (key >= Key.Digit1 && key <= Key.Digit9) return KeyCode.Alpha1 + (key - Key.Digit1);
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

        Vector3 WantedVelocity(Keyboard kb)
        {
            var d = Vector3.zero;
            if (kb == null) return d;
            Quaternion view = ViewRotation;
            Vector3 forward = view * Vector3.forward, right = view * Vector3.right;
            Layout layout = KeyLayout.Current;

            Key fwd = KeyFor(MoveDir.Forward, layout), bck = KeyFor(MoveDir.Back, layout), lft = KeyFor(MoveDir.Left, layout);
            Key rgt = KeyFor(MoveDir.Right, layout), up = KeyFor(MoveDir.Up, layout), dwn = KeyFor(MoveDir.Down, layout);

            if (fwd != Key.None && kb[fwd]?.isPressed == true) d += forward;
            if (bck != Key.None && kb[bck]?.isPressed == true) d -= forward;
            if (lft != Key.None && kb[lft]?.isPressed == true) d -= right;
            if (rgt != Key.None && kb[rgt]?.isPressed == true) d += right;
            if (up != Key.None && kb[up]?.isPressed == true) d += Vector3.up;
            if (dwn != Key.None && kb[dwn]?.isPressed == true) d -= Vector3.up;
            if (kb.leftShiftKey?.isPressed == true) d *= 2f;
            if (kb.leftCtrlKey?.isPressed == true) d *= 0.5f;
            return d * speed;
        }

        void MouseLook(Mouse m)
        {
            var delta = m.delta.ReadValue();
            rotY += delta.x * sens * 0.1f;
            rotX = Mathf.Clamp(rotX - delta.y * sens * 0.1f, -PITCH, PITCH);
        }

        // Starts, turns and stops softly, at the same pace whatever the frame rate. A still camera is left alone, so it can be held by hand.
        void Glide(Vector3 wanted)
        {
            float dt = Mathf.Min(Time.deltaTime, .1f);
            _velocity = Vector3.Lerp(_velocity, wanted, 1f - Mathf.Exp(-MoveSoftness * dt));
            if (wanted == Vector3.zero && _velocity.sqrMagnitude < .0004f) _velocity = Vector3.zero;
            bool turning = _shownX != rotX || _shownY != rotY;
            if (turning)
            {
                float turn = 1f - Mathf.Exp(-TurnSoftness * dt);
                _shownX = Mathf.Lerp(_shownX, rotX, turn); _shownY = Mathf.Lerp(_shownY, rotY, turn);
                if (Mathf.Abs(_shownX - rotX) < .01f && Mathf.Abs(_shownY - rotY) < .01f) { _shownX = rotX; _shownY = rotY; }
                ViewRotation = Quaternion.Euler(_shownX, _shownY, 0f);
            }
            if (_velocity != Vector3.zero) lckCamera.transform.position += _velocity * dt;
            if (turning || _velocity != Vector3.zero) _movedAt = Time.unscaledTime;
        }

        public void Enable()
        {
            if (!HasCamera) { _state = CamState.None; return; }
            LivCamera.StopFollowing(lckCamera);
            ReadAngles(); _velocity = Vector3.zero;
            Cursor.lockState = CursorLockMode.Confined; Cursor.visible = true; Active = true;
        }

        // Gives the mouse back and leaves the camera where it is.
        public void ReleaseControl()
        {
            IsPlayingKeyframes = false;
            if (!Active) return;
            Active = false;
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
        }

        public void Disable()
        {
            IsPlayingKeyframes = false;
            if (lckCamera != null && playerHead != null) { lckCamera.transform.position = playerHead.position + playerHead.forward * -1f + Vector3.up * 0.2f; lckCamera.transform.rotation = playerHead.rotation; }
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true; Active = false;
            if (lckCamera != null && lckCamera.activeInHierarchy) _state = CamState.Ready;
            else { lckCamera = null; _state = CamState.None; }
        }

        public void TeleportCamera(Vector3 pos, Quaternion rot) { if (lckCamera == null) return; lckCamera.transform.position = pos; ViewRotation = rot; ReadAngles(); _velocity = Vector3.zero; }

        public void AddKF()
        {
            if (lckCamera == null) return;
            var kf = new CamKF(lckCamera.transform.position, ViewRotation, "KF " + (Keyframes.Count + 1));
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
            ViewRotation = Quaternion.Slerp(f.Rot, t.Rot, et);
            if (kfT >= 1f) { kfIndex++; kfT = 0f; }
        }

        Vector3 Bezier(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t) { float u = 1f - t; return u * u * u * p0 + 3f * u * u * t * p1 + 3f * u * t * t * p2 + t * t * t * p3; }

        bool _layoutHasCamera, _layoutWaitingRebind, _layoutMissing, _layoutZoom, _layoutCanFlip, _layoutOtherView;
        FilmMode _layoutFilm;
        int _zoom, _zoomMin, _zoomMax;

        // The tablet's own settings: changed here or by hand on the tablet, both show the same thing.
        void DrawPicture(MenuUI ui)
        {
            if (!_layoutZoom && !_layoutCanFlip && !_layoutOtherView) return;
            ui.BeginCard();
            ui.Label(I18n.T("Camera.Picture"), Theme.Text, 11, true);
            if (_layoutZoom)
            {
                int zoom = ui.IntSlider(I18n.T("Camera.Fov"), _zoom, _zoomMin, _zoomMax);
                if (Enabled && zoom != _zoom) LivCamera.SetZoom(lckCamera, _zoom = zoom);
            }
            if (_layoutCanFlip)
            {
                bool flipped = LivCamera.IsFlipped(lckCamera), wanted = ui.Toggle(I18n.T("Camera.Flip"), flipped);
                if (Enabled && wanted != flipped) LivCamera.SetFlipped(lckCamera, wanted);
            }
            if (_layoutOtherView)
            {
                ui.Label(I18n.T("Camera.OtherView"), Theme.Dim, 9);
                if (ui.Btn(I18n.T("Camera.UseTablet"), ui.TB3, Theme.Text) && Enabled) LivCamera.UseTabletView(lckCamera);
            }
            ui.EndCard();
        }

        CamKF[] _layoutKeyframes = Array.Empty<CamKF>();
        CamKF? _layoutSelected;

        void DrawPage(MenuUI ui)
        {
            if (Active && !HasCamera) Disable();

            if (Event.current.type == EventType.Layout)
            {
                _layoutFilm = Film;
                _layoutHasCamera = HasCamera;
                _layoutMissing = _cameraMissing && !HasCamera;
                _layoutZoom = _layoutHasCamera && LivCamera.Zoom(lckCamera, out _zoom, out _zoomMin, out _zoomMax);
                _layoutCanFlip = _layoutHasCamera && Film == FilmMode.Free && LivCamera.CanFlip(lckCamera);
                _layoutOtherView = _layoutHasCamera && LivCamera.CurrentView(lckCamera) != LivCamera.View.Selfie;
                _layoutWaitingRebind = waitingRebind;
                _layoutKeyframes = Keyframes.ToArray();
                _layoutSelected = selectedKF >= 0 && selectedKF < Keyframes.Count ? Keyframes[selectedKF] : null;
            }

            ui.BeginCard();
            int film = ui.ModePicker(new[] { I18n.T("Camera.ModeFree"), I18n.T("Casting.ViewPlayer"), I18n.T("Casting.ViewMap") }, (int)Film, 3);
            if (film != (int)Film) SetFilm((FilmMode)film);
            ui.EndCard();
            DrawPicture(ui);
            if (_layoutFilm != FilmMode.Free)
            {
                if (GorillaCasting.Instance != null) GorillaCasting.Instance.DrawPage(ui);
                return;
            }

            ui.BeginCard();
            ui.Label(I18n.T("Camera.Prepare"),Theme.Text,11,true);
            if (!_layoutHasCamera)
            {
                if (_layoutMissing) ui.Label(I18n.T("Casting.CamMissing"), Theme.Dim, 9);
                if(ui.Btn(I18n.T("Camera.Show"),ui.TB3,Theme.Text) && Enabled) SpawnCameraClone();
            }
            else
            {
                if(ui.Btn(I18n.T("Camera.PlaceFront"),ui.TB3,Theme.Text) && Enabled) MoveToPlayer();
                bool pc=ui.Toggle(I18n.T("Camera.PCControl"),Active);
                if(pc!=Active && Enabled){if(pc)Enable();else ReleaseControl();}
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
                ui.Label(I18n.T("Camera.EscapeCancel"), Theme.Dim, 9);
            }
            else if (ui.RebindBtn(I18n.T("Camera.AddKF"), keyAddKF) && Enabled) StartLocalRebind("CamAddKF");
            ui.EndCard();

            ui.Section(I18n.T("Camera.Keyframes") + " (" + _layoutKeyframes.Length + ")");
            ui.BeginCard();
            if (_layoutKeyframes.Length == 0) ui.Label(I18n.T("Camera.NoKeyframes"), Theme.Dim, 9);
            else
                foreach (var kf in _layoutKeyframes)
                {
                    bool sel = ReferenceEquals(kf, _layoutSelected);
                    GUILayout.BeginHorizontal();
                    if (ui.Btn((sel ? "> " : "   ") + kf.Label + " - " + kf.Duration.ToString("F1") + "s - " + I18n.T("Camera."+kf.Ease), sel ? ui.TA : ui.TB3, sel ? Color.white : Theme.Text) && Enabled) selectedKF = Keyframes.IndexOf(kf);
                    GUILayout.Space(8f*UI.Scale);
                    if (ui.SmallBtn(I18n.T("Camera.Go"), ui.TB3, Theme.Text, fit: true) && Enabled) TeleportCamera(kf.Pos, kf.Rot);
                    GUILayout.Space(8f*UI.Scale);
                    if (ui.SmallBtn("X", ui.TR, Color.white, fit: true) && Enabled)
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

            ui.BeginCard();
            bool newLoop = ui.Toggle(I18n.T("Camera.Loop"), LoopKeyframes, 140f);
            if (Enabled && newLoop != LoopKeyframes) SetLoop(newLoop);
            ui.Space(6);
            if (ui.Btn(IsPlayingKeyframes ? I18n.T("Camera.Stop") : I18n.T("Camera.Start"), IsPlayingKeyframes ? ui.TR : ui.TA, Color.white) && Enabled) { if (IsPlayingKeyframes) StopPlay(); else StartPlay(); }
            ui.EndCard();
        }

        // Unity's own JSON tool leaves out lists of a mod's classes: the points were saved as "{}" and lost at each start.
        [DataContract] sealed class CameraPreset { [DataMember] public List<StoredPoint> points; }
        [DataContract] sealed class StoredPoint { [DataMember] public string label; [DataMember] public float duration; [DataMember] public int ease; [DataMember] public float[] values; }
        string _lastKeyframesJson = "";
        void LoadKeyframes()
        {
            string json = MenuPrefs.GetString("MUM_CameraKeyframes", "");
            _lastKeyframesJson = json;
            if (string.IsNullOrEmpty(json)) return;
            try
            {
                CameraPreset preset;
                using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json))) preset = (CameraPreset)new DataContractJsonSerializer(typeof(CameraPreset)).ReadObject(stream);
                if (preset?.points == null) return;
                foreach (var point in preset.points.Take(256))
                {
                    float[] v = point?.values;
                    if (v == null || v.Length != 13 || v.Any(n => float.IsNaN(n) || float.IsInfinity(n))) continue;
                    var turn = new Quaternion(v[3], v[4], v[5], v[6]);
                    Keyframes.Add(new CamKF(new Vector3(v[0], v[1], v[2]), Quaternion.Dot(turn, turn) > .01f ? turn.normalized : Quaternion.identity, point.label ?? "")
                    {
                        TIn = new Vector3(v[7], v[8], v[9]), TOut = new Vector3(v[10], v[11], v[12]),
                        Duration = Mathf.Clamp(point.duration, .5f, 10f), Ease = (EaseT)Mathf.Clamp(point.ease, 0, 2)
                    });
                }
            }
            catch (Exception e) { Log.Err("Camera preset", e); }
        }
        int? _savedStamp;
        int KeyframesStamp()
        {
            int stamp = Keyframes.Count;
            foreach (var k in Keyframes) stamp = HashCode.Combine(stamp, k.Pos, k.Rot, k.TIn, k.TOut, k.Label, k.Duration, (int)k.Ease);
            return stamp;
        }
        void SaveKeyframes(bool always = false)
        {
            if (Keyframes.Count == 0 && _lastKeyframesJson.Length < 3) return;
            int stamp = KeyframesStamp();
            if (!always && stamp == _savedStamp) return;
            _savedStamp = stamp;
            var preset = new CameraPreset { points = Keyframes.Select(k => new StoredPoint
            {
                label = k.Label, duration = k.Duration, ease = (int)k.Ease,
                values = new[] { k.Pos.x, k.Pos.y, k.Pos.z, k.Rot.x, k.Rot.y, k.Rot.z, k.Rot.w, k.TIn.x, k.TIn.y, k.TIn.z, k.TOut.x, k.TOut.y, k.TOut.z }
            }).ToList() };
            string json;
            using (var stream = new MemoryStream()) { new DataContractJsonSerializer(typeof(CameraPreset)).WriteObject(stream, preset); json = Encoding.UTF8.GetString(stream.ToArray()); }
            if (json == _lastKeyframesJson) return;
            _lastKeyframesJson = json;
            MenuPrefs.SetString("MUM_CameraKeyframes", json);
        }
        void LateUpdate()
        {
            bool casting = Film != FilmMode.Free && GorillaCasting.Instance != null && GorillaCasting.Instance.Active;
            float still = Time.unscaledTime - _movedAt;
            LivCamera.Smooth(lckCamera, Enabled && HasCamera, casting || Active && still < .5f, casting || Active && still < 10f);
            if (Time.unscaledTime < _nextKeyframeSave) return;
            _nextKeyframeSave = Time.unscaledTime + 1f;
            SaveKeyframes();
        }
        void OnDestroy() { LivCamera.Smooth(null, false, false, false); SaveKeyframes(true); MenuPrefs.Save(); if (Active) Disable(); }
    }

    // One saved point of a camera path.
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

    // How the camera moves between two points.
    public enum EaseT { Linear, Smooth, Bezier }
}
#endregion

#region GorillaCasting
namespace UltimateMenu
{
    using System.Collections.Generic;
    using Photon.Pun;
    using UnityEngine;

    // Follows players with the camera, close up or from the sky.
    // - Player view: a player's position or head, with offsets and wall avoidance.
    // - Map view: from the sky, keeps every ticked player in the picture.
    internal class GorillaCasting : MonoBehaviour
    {
        public static GorillaCasting Instance { get; private set; }
        public bool Enabled => GorillaCamera.Instance != null && GorillaCamera.Instance.Film != GorillaCamera.FilmMode.Free && GorillaCamera.Instance.Enabled;
        public bool Active => _wasEnabled && _cam != null;

        enum ViewMode { Player = 0, Map = 1 }
        enum FollowMode { Fixed = 0, Smooth = 1 }

        // ---- Settings (saved in MenuPrefs) ----
        ViewMode _view = ViewMode.Player;
        bool _autoSwitch; float _switchEvery = 10f;
        FollowMode _follow = FollowMode.Smooth;
        bool _followHead = true;                    // false = follows the position, true = also follows the head rotation
        float _posSpeed = 8f, _rotSpeed = 6f;
        float _offX, _offY = 0.3f, _distance = 2.5f;
        float _pitchOff, _yawOff;
        bool _avoid = true;
        float _mapYaw, _mapMargin = 3f, _mapMinHeight = 6f, _mapSpeed = 3f;

        const float SnapDistance = 8f;     // beyond this (teleport, respawn, far target): no sliding
        const float WallRadius = 0.15f;    // thickness of the wall test
        const float WallMargin = 0.15f;    // the camera stops a little before the wall

        // ---- State ----
        const int LocalActor = -1;
        class Entry { public int actor; public string name = ""; public VRRig rig; public Transform head; }
        List<Entry> _players = new List<Entry>();
        List<Entry> _sel = new List<Entry>();                       // ticked players present in the room
        HashSet<int> _selected = new HashSet<int> { LocalActor };   // ticked actors (the local player by default)
        int _currentActor = LocalActor;                             // player filmed in player view
        float _nextRefresh, _nextSwitch;

        GameObject _cam;
        Camera _lens;
        Transform _tabletParent;
        bool _tabletWasParented;
        Vector3 _tabletPosition;
        Quaternion _tabletRotation;
        Vector3 _tabletScale;
        float _nextFind, _nextSpawnTry;

        bool _wasEnabled, _settingsOpen;
        string _statusKey = ""; float _statusTimer;

        // Player view
        bool _init;
        Quaternion _frame = Quaternion.identity;
        Vector3 _pivot;
        float _lastYaw;
        float _wallK = 1f;                 // 1 = camera at its place, < 1 = moved closer to the player because of a wall
        static readonly RaycastHit[] Hits = new RaycastHit[8];

        // Map view
        bool _mapInit;
        Vector3 _mapPos;
        Quaternion _mapRot = Quaternion.identity;
        readonly List<Vector3> _mapPts = new List<Vector3>();

        // ================= Cycle de vie =================
        void Awake()
        {
            Instance = this;
            LoadConfig();
        }

        void Update()
        {
            if (_statusTimer > 0f) _statusTimer -= Time.deltaTime;
            bool now = Enabled;
            if (now != _wasEnabled)
            {
                _wasEnabled = now;
                if (now) BeginCasting(); else EndCasting();
            }
            if (!now) return;
            var wanted = GorillaCamera.Instance.Film == GorillaCamera.FilmMode.Sky ? ViewMode.Map : ViewMode.Player;
            if (_view != wanted) SetView(wanted);
            if (Time.unscaledTime >= _nextRefresh) { _nextRefresh = Time.unscaledTime + 1.5f; RefreshPlayers(); }
            MaintainCamera();
            ReleaseCameraMod();

            if (_view == ViewMode.Player && _autoSwitch && _sel.Count > 1)
            {
                if (Time.unscaledTime >= _nextSwitch) CycleTarget(1);
            }
            else _nextSwitch = Time.unscaledTime + _switchEvery;
        }

        // Starts a casting session and sets up its camera view.
        void BeginCasting()
        {
            _nextFind = 0f; _nextSpawnTry = 0f;
            ResetView();
            _nextSwitch = Time.unscaledTime + _switchEvery;
            RefreshPlayers();
        }

        void EndCasting()
        {
            // Only switched to the free camera: it goes on from here.
            ReleaseTablet(GorillaCamera.Instance == null || !GorillaCamera.Instance.Enabled);
            ResetView();
            MenuPrefs.Save();
        }

        void OnDestroy()
        {
            ReleaseTablet(true);
            MenuPrefs.Save();
            if (Instance == this) Instance = null;
        }

        void ReleaseTablet(bool putBack)
        {
            if (putBack && _cam != null && (!_tabletWasParented || _tabletParent != null))
            {
                var tablet = _cam.transform;
                tablet.SetParent(_tabletParent, false);
                tablet.SetLocalPositionAndRotation(_tabletPosition, _tabletRotation);
                tablet.localScale = _tabletScale;
            }
            _cam = null;
            _lens = null;
            _tabletParent = null;
        }

        void ResetView() { _init = false; _mapInit = false; _wallK = 1f; }
        void SetStatus(string key) { _statusKey = key; _statusTimer = 4f; }

        // ================= Camera (same LCK tablet as GorillaCamera) =================
        void MaintainCamera()
        {
            if (_cam != null && !_cam.activeInHierarchy) { ReleaseTablet(true); ResetView(); }
            if (_cam != null || Time.unscaledTime < _nextFind) return;
            _nextFind = Time.unscaledTime + 0.5f;
            var camera = GorillaCamera.Instance;
            if (camera == null) return;
            if (camera.HasCamera) { Adopt(camera.LckCamera); return; }
            if (Time.unscaledTime < _nextSpawnTry) return;
            _nextSpawnTry = Time.unscaledTime + 3f;
            SetStatus(camera.SpawnCameraClone() ? "Casting.CamSpawning" : "Casting.CamMissing");
        }

        // The free camera drives the same tablet: turn its PC controls off,
        // or the two fight each frame.
        void ReleaseCameraMod()
        {
            var gc = GorillaCamera.Instance;
            if (gc == null || _cam == null || !gc.Active || gc.LckCamera != _cam) return;
            gc.ReleaseControl();
        }

        void Adopt(GameObject go)
        {
            _cam = go;
            var tablet = go.transform;
            _tabletParent = tablet.parent;
            _tabletWasParented = _tabletParent != null;
            _tabletPosition = tablet.localPosition;
            _tabletRotation = tablet.localRotation;
            _tabletScale = tablet.localScale;
            tablet.SetParent(null);
            _lens = null;
            ResetView();
            SetStatus("Casting.CamReady");
        }

        // ================= Joueurs =================
        void RefreshPlayers()
        {
            var list = new List<Entry>();
            var present = new HashSet<int>();
            bool inRoom = PhotonNetwork.InRoom;
            var localRig = VRRig.LocalRig;
            if (localRig != null) list.Add(new Entry { actor = LocalActor, name = I18n.T("Casting.Me"), rig = localRig });
            if (inRoom)
            {
                foreach (var player in PhotonNetwork.PlayerList) if (player != null) present.Add(player.ActorNumber);
                foreach (var rig in VRRigCache.ActiveRigs)
                {
                    var creator = rig != null && rig != localRig ? rig.Creator : null;
                    if (creator == null || !present.Contains(creator.ActorNumber)) continue;
                    list.Add(new Entry { actor = creator.ActorNumber, name = creator.NickName ?? "", rig = rig });
                }
                _selected.RemoveWhere(a => a != LocalActor && !present.Contains(a));
            }
            else
            {
                _selected.RemoveWhere(a => a != LocalActor);
            }
            _players = list;
            RebuildSelection();
        }

        Transform HeadOf(Entry e)
        {
            if (e == null || e.rig == null) return null;
            if (e.head == null)
            {
                e.head = RigParts.Head(e.rig);
                if (e.head == null) e.head = e.rig.transform;
            }
            return e.head;
        }

        // ================= Selection + changement de joueur =================
        void RebuildSelection()
        {
            if (_selected.Count == 0) _selected.Add(LocalActor);
            _sel.Clear();
            for (int i = 0; i < _players.Count; i++) if (_selected.Contains(_players[i].actor)) _sel.Add(_players[i]);
        }

        void SetSelected(int actor, bool on)
        {
            if (on) _selected.Add(actor);
            else if (_selected.Count > 1) _selected.Remove(actor);   // at least one always remains
            RebuildSelection();
        }

        void SelectAll()
        {
            for (int i = 0; i < _players.Count; i++) _selected.Add(_players[i].actor);
            RebuildSelection();
        }

        void SelectOnlyMe()
        {
            _selected.Clear(); _selected.Add(LocalActor);
            RebuildSelection();
            SetCurrent(LocalActor);
        }

        void SetCurrent(int actor)
        {
            _currentActor = actor; _wallK = 1f;
            _nextSwitch = Time.unscaledTime + _switchEvery;
        }

        // Player filmed in player view. If no longer ticked or gone, take the first ticked one.
        Entry CurrentEntry()
        {
            Entry first = null;
            for (int i = 0; i < _sel.Count; i++)
            {
                var e = _sel[i];
                if (e.rig == null) continue;
                if (e.actor == _currentActor) return e;
                if (first == null) first = e;
            }
            if (first != null) { SetCurrent(first.actor); return first; }
            for (int i = 0; i < _players.Count; i++) if (_players[i].actor == LocalActor && _players[i].rig != null) return _players[i];
            return null;
        }

        string NameOf(int actor)
        {
            for (int i = 0; i < _players.Count; i++) if (_players[i].actor == actor) return _players[i].name;
            return "";
        }

        public void CycleTarget(int dir)
        {
            if (_sel.Count == 0) return;
            int idx = 0;
            for (int i = 0; i < _sel.Count; i++) if (_sel[i].actor == _currentActor) { idx = i; break; }
            idx = ((idx + dir) % _sel.Count + _sel.Count) % _sel.Count;
            SetCurrent(_sel[idx].actor);
        }

        void SetView(ViewMode v)
        {
            _view = v; MenuPrefs.SetInt("MUM_CastView", (int)v);
            ResetView();
            _nextSwitch = Time.unscaledTime + _switchEvery;
        }

        // ================= Camera follow =================
        void LateUpdate()
        {
            if (!_wasEnabled || _cam == null) return;
            if (_view == ViewMode.Map) UpdateMapView(Time.deltaTime);
            else UpdatePlayerView(Time.deltaTime);
        }

        static float Rate(float speed, float dt) => 1f - Mathf.Exp(-speed * dt);

        // ---------- Player view ----------
        // Placed at (X, Y, -distance) from the player (or from the world when only the position is followed),
        // looks at the player's head, then adds the rotation offset.
        void UpdatePlayerView(float dt)
        {
            var entry = CurrentEntry();
            var head = HeadOf(entry);
            if (head == null) return;
            // A tiny or giant player is filmed from a distance that fits.
            float size = Mathf.Clamp(entry.rig.transform.lossyScale.y, .05f, 10f);
            bool smooth = _follow == FollowMode.Smooth;

            Quaternion frameTarget = FrameRotationOf(head);
            Vector3 pivotTarget = head.position;
            if (!_init || !smooth || Vector3.Distance(_pivot, pivotTarget) > SnapDistance)
            {
                _frame = frameTarget; _pivot = pivotTarget; _init = true; _wallK = 1f;
            }
            else
            {
                _frame = Quaternion.Slerp(_frame, frameTarget, Rate(_rotSpeed, dt));
                _pivot = Vector3.Lerp(_pivot, pivotTarget, Rate(_posSpeed, dt));
            }

            Vector3 desired = _pivot + _frame * new Vector3(_offX, _offY, -_distance) * size;

            // Wall avoidance: one test. If a wall is in between, the camera moves closer.
            float k = (_avoid && _distance > 0.3f) ? WallFactor(_pivot, desired, size) : 1f;
            _wallK = Mathf.Lerp(_wallK, k, Rate(k < _wallK ? 25f : 4f, dt));   // fast towards the player, slow to go back
            Vector3 pos = _pivot + (desired - _pivot) * _wallK;

            Vector3 toPivot = _pivot - pos;
            Quaternion look = toPivot.sqrMagnitude > 0.0025f * size * size ? Quaternion.LookRotation(toPivot.normalized, Vector3.up) : _frame;
            _cam.transform.SetPositionAndRotation(pos, look * Quaternion.Euler(_pitchOff, _yawOff, 0f) * LivCamera.FlipTurn(_cam));
        }

        // 1 = nothing in the way, otherwise the share of the distance (0..1) before the wall.
        float WallFactor(Vector3 from, Vector3 to, float size)
        {
            Vector3 d = to - from;
            float len = d.magnitude;
            if (len < 0.05f * size) return 1f;
            int n = Physics.SphereCastNonAlloc(from, WallRadius * size, d / len, Hits, len, Mask(), QueryTriggerInteraction.Ignore);
            float nearest = len;
            for (int i = 0; i < n; i++)
            {
                var h = Hits[i];
                if (h.collider == null || h.distance <= 0.001f) continue;          // already inside a collider at the start: ignored
                if (h.collider.GetComponentInParent<VRRig>() != null) continue;     // players are ignored
                if (h.distance < nearest) nearest = h.distance;
            }
            return Mathf.Clamp01((nearest - WallMargin * size) / len);
        }

        static int Mask()
        {
            int mask = ~0;
            var player = GorillaLocomotion.GTPlayer.Instance;
            if (player != null && player.locomotionEnabledLayers.value != 0) mask = player.locomotionEnabledLayers.value;
            return mask;
        }

        Quaternion FrameRotationOf(Transform head)
        {
            if (!_followHead) return Quaternion.identity;
            // Flat head rotation (yaw only): stable even when the player looks up or down.
            Vector3 f = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            if (f.sqrMagnitude < 0.02f)
            {
                f = Vector3.ProjectOnPlane(head.up, Vector3.up);
                if (head.forward.y > 0f) f = -f;
            }
            if (f.sqrMagnitude > 0.0001f) _lastYaw = Quaternion.LookRotation(f.normalized, Vector3.up).eulerAngles.y;
            return Quaternion.Euler(0f, _lastYaw, 0f);
        }

        // ---------- Map view (from the sky) ----------
        void ReadLens(out float vfov, out float aspect)
        {
            vfov = 60f; aspect = 16f / 9f;
            // Read every time: zoom and view can be changed by hand on the tablet.
            _lens = LivCamera.Lens(_cam);
            if (_lens == null) return;
            vfov = Mathf.Clamp(_lens.fieldOfView, 20f, 120f);
            float a = _lens.aspect;
            if (a > 0.5f && a < 4f) aspect = a;
        }

        // Target: middle of the ticked players, looking down, at the lowest height
        // that keeps every player (plus the margin) in view.
        bool ComputeMapTarget(out Vector3 pos, out Quaternion rot)
        {
            pos = Vector3.zero;
            rot = Quaternion.Euler(90f, _mapYaw, 0f);
            _mapPts.Clear();
            for (int i = 0; i < _sel.Count; i++)
            {
                var h = HeadOf(_sel[i]);
                if (h != null) _mapPts.Add(h.position);
            }
            if (_mapPts.Count == 0)
            {
                var h = HeadOf(CurrentEntry());
                if (h == null) return false;
                _mapPts.Add(h.position);
            }

            Vector3 center = Vector3.zero;
            for (int i = 0; i < _mapPts.Count; i++) center += _mapPts[i];
            center /= _mapPts.Count;

            // While smoothing the camera lags behind the center: frame from its real position.
            Vector3 from = (_follow == FollowMode.Smooth && _mapInit) ? _mapPos : center;

            ReadLens(out float vfov, out float aspect);
            float tanV = Mathf.Tan(vfov * 0.5f * Mathf.Deg2Rad);
            float tanH = tanV * aspect;
            Vector3 right = rot * Vector3.right, up = rot * Vector3.up;

            float height = float.NegativeInfinity, highest = float.NegativeInfinity;
            for (int i = 0; i < _mapPts.Count; i++)
            {
                Vector3 p = _mapPts[i];
                Vector3 d = p - from; d.y = 0f;
                float needX = (Mathf.Abs(Vector3.Dot(d, right)) + _mapMargin) / tanH;
                float needZ = (Mathf.Abs(Vector3.Dot(d, up)) + _mapMargin) / tanV;
                height = Mathf.Max(height, p.y + Mathf.Max(needX, needZ));
                highest = Mathf.Max(highest, p.y);
            }
            height = Mathf.Clamp(Mathf.Max(height, highest + _mapMinHeight), -1000f, 1000f);
            pos = new Vector3(center.x, height, center.z);
            return true;
        }

        void UpdateMapView(float dt)
        {
            if (!ComputeMapTarget(out Vector3 targetPos, out Quaternion targetRot)) return;
            bool smooth = _follow == FollowMode.Smooth;
            if (!_mapInit)
            {
                _mapInit = true;
                if (smooth) { _mapPos = _cam.transform.position; _mapRot = _cam.transform.rotation * Quaternion.Inverse(LivCamera.FlipTurn(_cam)); }
                else { _mapPos = targetPos; _mapRot = targetRot; }
            }
            else if (!smooth) { _mapPos = targetPos; _mapRot = targetRot; }
            else
            {
                Vector3 p = _mapPos;
                float k = Rate(_mapSpeed, dt);
                p.x = Mathf.Lerp(p.x, targetPos.x, k);
                p.z = Mathf.Lerp(p.z, targetPos.z, k);
                // Zooms out faster than in: a player who runs never leaves the picture.
                p.y = Mathf.Lerp(p.y, targetPos.y, Rate(targetPos.y > p.y ? _mapSpeed * 2f : _mapSpeed, dt));
                _mapPos = p;
                _mapRot = Quaternion.Slerp(_mapRot, targetRot, Rate(_mapSpeed * 1.5f, dt));
            }
            _cam.transform.SetPositionAndRotation(_mapPos, _mapRot * LivCamera.FlipTurn(_cam));
        }

        // ================= Config =================
        void LoadConfig()
        {
            _view = (ViewMode)Mathf.Clamp(MenuPrefs.GetInt("MUM_CastView", 0), 0, 1);
            _autoSwitch = MenuPrefs.GetInt("MUM_CastAuto", 0) == 1;
            _switchEvery = MenuPrefs.GetFloat("MUM_CastEvery", 10f);
            _follow = (FollowMode)Mathf.Clamp(MenuPrefs.GetInt("MUM_CastFollow", 1), 0, 1);
            _followHead = MenuPrefs.GetInt("MUM_CastHead", 1) == 1;
            _posSpeed = MenuPrefs.GetFloat("MUM_CastPosSpeed", 8f);
            _rotSpeed = MenuPrefs.GetFloat("MUM_CastRotSpeed", 6f);
            _offX = MenuPrefs.GetFloat("MUM_CastOffX", 0f);
            _offY = MenuPrefs.GetFloat("MUM_CastOffY", 0.3f);
            _distance = MenuPrefs.GetFloat("MUM_CastDist", 2.5f);
            _pitchOff = MenuPrefs.GetFloat("MUM_CastPitchOff", 0f);
            _yawOff = MenuPrefs.GetFloat("MUM_CastYawOff", 0f);
            _avoid = MenuPrefs.GetInt("MUM_CastAvoid", 1) == 1;
            _mapYaw = MenuPrefs.GetFloat("MUM_CastMapYaw", 0f);
            _mapMargin = MenuPrefs.GetFloat("MUM_CastMapMargin", 3f);
            _mapMinHeight = MenuPrefs.GetFloat("MUM_CastMapMinH", 6f);
            _mapSpeed = MenuPrefs.GetFloat("MUM_CastMapSpeed", 3f);
        }

        void SaveAll()
        {
            MenuPrefs.SetInt("MUM_CastView", (int)_view); MenuPrefs.SetInt("MUM_CastAuto", _autoSwitch ? 1 : 0); MenuPrefs.SetFloat("MUM_CastEvery", _switchEvery);
            MenuPrefs.SetInt("MUM_CastFollow", (int)_follow); MenuPrefs.SetInt("MUM_CastHead", _followHead ? 1 : 0);
            MenuPrefs.SetFloat("MUM_CastPosSpeed", _posSpeed); MenuPrefs.SetFloat("MUM_CastRotSpeed", _rotSpeed);
            MenuPrefs.SetFloat("MUM_CastOffX", _offX); MenuPrefs.SetFloat("MUM_CastOffY", _offY); MenuPrefs.SetFloat("MUM_CastDist", _distance);
            MenuPrefs.SetFloat("MUM_CastPitchOff", _pitchOff); MenuPrefs.SetFloat("MUM_CastYawOff", _yawOff);
            MenuPrefs.SetInt("MUM_CastAvoid", _avoid ? 1 : 0);
            MenuPrefs.SetFloat("MUM_CastMapYaw", _mapYaw); MenuPrefs.SetFloat("MUM_CastMapMargin", _mapMargin);
            MenuPrefs.SetFloat("MUM_CastMapMinH", _mapMinHeight); MenuPrefs.SetFloat("MUM_CastMapSpeed", _mapSpeed);
        }

        void ResetSettings()
        {
            _autoSwitch = false; _switchEvery = 10f;
            _follow = FollowMode.Smooth; _followHead = true; _posSpeed = 8f; _rotSpeed = 6f;
            _offX = 0f; _offY = 0.3f; _distance = 2.5f; _pitchOff = 0f; _yawOff = 0f; _avoid = true;
            _mapYaw = 0f; _mapMargin = 3f; _mapMinHeight = 6f; _mapSpeed = 3f;
            SaveAll(); ResetView();
            _nextSwitch = Time.unscaledTime + _switchEvery;
        }

        // ================= Menu page =================
        bool Sl(MenuUI ui, string key, ref float value, float min, float max, string fmt, string pref)
        {
            float v = ui.Slider(I18n.T(key), value, min, max, fmt);
            if (!Enabled || Mathf.Approximately(v, value)) return false;
            value = v; MenuPrefs.SetFloat(pref, v);
            return true;
        }

        List<Entry>? _layoutPlayers;
        bool _layoutPlayerView, _layoutSmooth, _layoutAutoSwitch, _layoutCountdown, _layoutSpawn;
        string? _layoutStatus;

        internal void DrawPage(MenuUI ui)
        {
            // Unity reuses the Layout control tree for input and Repaint.
            if (Event.current.type == EventType.Layout || _layoutPlayers == null)
            {
                _layoutPlayers = _players;
                _layoutPlayerView = GorillaCamera.Instance == null || GorillaCamera.Instance.Film != GorillaCamera.FilmMode.Sky;
                _layoutSmooth = _follow == FollowMode.Smooth;
                _layoutAutoSwitch = _autoSwitch;
                _layoutCountdown = _sel.Count > 1;
                _layoutSpawn = _cam == null;
                _layoutStatus = _statusTimer > 0f ? _statusKey : null;
            }
            bool playerView = _layoutPlayerView;

            // --- State + camera ---
            ui.BeginCard();
            ui.StatusPill(Active ? I18n.T("Casting.Active") : I18n.T("Casting.Inactive"), Active);
            if (!string.IsNullOrEmpty(_layoutStatus)) ui.Label(I18n.T(_layoutStatus), Theme.Dim, 9);
            if (_layoutSpawn && ui.Btn(I18n.T("Casting.SpawnCam"), ui.TB3, Theme.Text) && Enabled) { _nextFind = 0f; _nextSpawnTry = 0f; }
            ui.EndCard();

            // --- Joueurs coches ---
            ui.Section(I18n.T("Casting.Players") + " (" + _sel.Count + ")");
            ui.BeginCard();
            ui.Label(I18n.T("Casting.SelectionHint"), Theme.Dim, 9);
            var list = _layoutPlayers;
            for (int i = 0; i < list.Count; i++)
            {
                var e = list[i];
                string label = e.name.Length > 28 ? e.name.Substring(0, 28) : e.name;
                bool on = _selected.Contains(e.actor);
                if (playerView && on && e.actor == _currentActor) label = "> " + label;
                bool now = ui.Toggle(label, on);
                if (Enabled && now != on) SetSelected(e.actor, now);
            }
            ui.Space(4);
            GUILayout.BeginHorizontal();
            if (ui.SmallBtn(I18n.T("Casting.SelectAll"), ui.TB3, Theme.Text) && Enabled) SelectAll();
            GUILayout.Space(8f*UI.Scale);
            if (ui.SmallBtn(I18n.T("Casting.SelectMe"), ui.TB3, Theme.Text) && Enabled) SelectOnlyMe();
            GUILayout.EndHorizontal();
            ui.EndCard();

            // --- Player switch (player view) ---
            if (playerView)
            {
                ui.Section(I18n.T("Casting.Switching"));
                ui.BeginCard();
                ui.Label(I18n.T("Casting.Current") + " : " + NameOf(_currentActor), Theme.Dim, 9);
                bool auto = ui.Toggle(I18n.T("Casting.AutoSwitch"), _autoSwitch);
                if (Enabled && auto != _autoSwitch) { _autoSwitch = auto; MenuPrefs.SetInt("MUM_CastAuto", auto ? 1 : 0); _nextSwitch = Time.unscaledTime + _switchEvery; }
                if (_layoutAutoSwitch)
                {
                    if (Sl(ui, "Casting.SwitchEvery", ref _switchEvery, 2f, 120f, "0", "MUM_CastEvery"))
                        _nextSwitch = Mathf.Min(_nextSwitch, Time.unscaledTime + _switchEvery);
                    if (_layoutCountdown)
                        ui.Label(I18n.T("Casting.NextIn") + " " + Mathf.CeilToInt(Mathf.Max(0f, _nextSwitch - Time.unscaledTime)) + " s", Theme.Dim, 9);
                }
                ui.Space(4);
                GUILayout.BeginHorizontal();
                if (ui.SmallBtn(I18n.T("Casting.Prev"), ui.TB3, Theme.Text) && Enabled) CycleTarget(-1);
                GUILayout.Space(8f*UI.Scale);
                if (ui.SmallBtn(I18n.T("Casting.Next"), ui.TB3, Theme.Text) && Enabled) CycleTarget(1);
                GUILayout.EndHorizontal();
                ui.EndCard();
            }

            ui.ExpandableSection(I18n.T("Casting.Settings"), "", ref _settingsOpen, () => DrawSettings(ui, playerView));
        }

        void DrawSettings(MenuUI ui, bool playerView)
        {
            // --- Mouvement (fixe / smooth) ---
            ui.Label(I18n.T("Casting.Follow"), Theme.Text, 11, true);
            int f = ui.ModePicker(new[] { I18n.T("Casting.FollowFixed"), I18n.T("Casting.FollowSmooth") }, (int)_follow);
            if (Enabled && f != (int)_follow) { _follow = (FollowMode)f; MenuPrefs.SetInt("MUM_CastFollow", f); ResetView(); }
            if (_layoutSmooth)
            {
                if (playerView)
                {
                    Sl(ui, "Casting.PosSpeed", ref _posSpeed, 1f, 30f, "0.0", "MUM_CastPosSpeed");
                    Sl(ui, "Casting.RotSpeed", ref _rotSpeed, 1f, 30f, "0.0", "MUM_CastRotSpeed");
                }
                else Sl(ui, "Casting.MapSpeed", ref _mapSpeed, 0.5f, 20f, "0.0", "MUM_CastMapSpeed");
            }

            if (!playerView)
            {
                ui.Label(I18n.T("Casting.MapHint"), Theme.Dim, 9);
                Sl(ui, "Casting.MapYaw", ref _mapYaw, -180f, 180f, "0", "MUM_CastMapYaw");
                Sl(ui, "Casting.MapMargin", ref _mapMargin, 0f, 15f, "0.0", "MUM_CastMapMargin");
                Sl(ui, "Casting.MapMinHeight", ref _mapMinHeight, 2f, 60f, "0", "MUM_CastMapMinH");
            }
            else
            {
                // --- What the camera follows ---
                ui.Label(I18n.T("Casting.FollowTarget"), Theme.Text, 11, true);
                int fm = ui.ModePicker(new[] { I18n.T("Casting.FollowPosition"), I18n.T("Casting.FollowHead") }, _followHead ? 1 : 0);
                if (Enabled && (fm == 1) != _followHead) { _followHead = fm == 1; MenuPrefs.SetInt("MUM_CastHead", fm); _init = false; }

                // --- Decalage de position (de - a +) ---
                ui.Label(I18n.T("Casting.OffsetPos"), Theme.Text, 11, true);
                Sl(ui, "Casting.OffX", ref _offX, -3f, 3f, "0.00", "MUM_CastOffX");
                Sl(ui, "Casting.OffY", ref _offY, -2f, 4f, "0.00", "MUM_CastOffY");
                Sl(ui, "Casting.Distance", ref _distance, 0f, 10f, "0.0", "MUM_CastDist");

                // --- Decalage de rotation (de - a +) ---
                ui.Label(I18n.T("Casting.OffsetRot"), Theme.Text, 11, true);
                Sl(ui, "Casting.PitchOff", ref _pitchOff, -45f, 45f, "0", "MUM_CastPitchOff");
                Sl(ui, "Casting.YawOff", ref _yawOff, -45f, 45f, "0", "MUM_CastYawOff");
                bool av = ui.Toggle(I18n.T("Casting.Avoid"), _avoid);
                if (Enabled && av != _avoid) { _avoid = av; MenuPrefs.SetInt("MUM_CastAvoid", av ? 1 : 0); _wallK = 1f; }
            }
            if (ui.Btn(I18n.T("Casting.Reset"), ui.TB3, Theme.Text) && Enabled) ResetSettings();
        }
    }
}
#endregion

#region LivCamera
namespace UltimateMenu
{
    using System;
    using System.Linq;
    using System.Reflection;
    using UnityEngine;

    // Reads and changes the settings of the game's LIV tablet. The menu always shows the tablet's own values.
    internal static class LivCamera
    {
        // Same order as the game.
        internal enum View { Selfie, FirstPerson, ThirdPerson, Headset, Drone }

        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static GameObject _tablet;
        static MonoBehaviour _controller;
        static float _nextSearch;
        static bool _errorLogged;

        static FieldInfo _mode, _front, _stabilizer, _frontPose, _backPose, _poseRotation, _following, _followToggle;
        static readonly FieldInfo[] _zoomFields = new FieldInfo[3];
        static MethodInfo _setMode, _flip, _activeCamera;
        static PropertyInfo _zoomValue, _toggleValue;
        static FieldInfo _zoomMin, _zoomMax;

        // The LIV classes are read by name: another game version may miss one, and the camera must keep working without it.
        static bool Find(GameObject tablet)
        {
            if (tablet == null) return false;
            if (_tablet == tablet && _controller != null) return true;
            if (_tablet == tablet && Time.unscaledTime < _nextSearch) return false;
            _tablet = tablet;
            _nextSearch = Time.unscaledTime + 1f;
            _controller = tablet.GetComponentsInChildren<MonoBehaviour>(true).FirstOrDefault(part => part != null && part.GetType().Name == "GTLckController");
            if (_controller == null) return false;
            Type type = _controller.GetType();
            _mode = type.GetField("_currentCameraMode", Any);
            _front = type.GetField("_isSelfieFront", Any);
            _stabilizer = type.GetField("_selfieStabilizer", Any);
            _frontPose = type.GetField("_selfieFrontTransform", Any);
            _backPose = type.GetField("_selfieBackTransform", Any);
            _poseRotation = _frontPose?.FieldType.GetField("rotation", Any);
            _following = type.GetField("_isTabletFollowingPlayer", Any);
            _followToggle = type.GetField("_tabletFollowsPlayerToggle", Any);
            _toggleValue = _followToggle?.FieldType.GetProperty("IsFirstSelected", Any);
            _zoomFields[0] = type.GetField("_selfieFovCounter", Any);
            _zoomFields[1] = type.GetField("_firstPersonFovCounter", Any);
            _zoomFields[2] = type.GetField("_thirdPersonFovCounter", Any);
            Type counter = _zoomFields[0]?.FieldType;
            _zoomValue = counter?.GetProperty("Value", Any);
            _zoomMin = counter?.GetField("_minValue", Any);
            _zoomMax = counter?.GetField("_maxValue", Any);
            _setMode = type.GetMethod("SetCameraMode", Any);
            _flip = type.GetMethod("ProcessSelfieFlip", Any, null, Type.EmptyTypes, null);
            _activeCamera = type.GetMethod("GetActiveCamera", Any, null, Type.EmptyTypes, null);
            _service = type.GetField("_lckService", Any);
            Type stabilizer = _stabilizer?.FieldType;
            _moveDelay = stabilizer?.GetProperty("PositionalSmoothing", Any);
            _turnDelay = stabilizer?.GetProperty("RotationalSmoothing", Any);
            _delayTiming = stabilizer?.GetProperty("StabilizationUpdateTimingMode", Any);
            return true;
        }

        static void Report(Exception error)
        {
            if (_errorLogged) return;
            _errorLogged = true;
            Log.Err("LIV camera", error);
        }

        internal static View CurrentView(GameObject tablet) =>
            Find(tablet) && _mode != null ? (View)Convert.ToInt32(_mode.GetValue(_controller)) : View.Selfie;

        // The camera held by the tablet: the only one the menu can move.
        internal static void UseTabletView(GameObject tablet)
        {
            try
            {
                if (!Find(tablet) || _setMode == null || CurrentView(tablet) == View.Selfie) return;
                _setMode.Invoke(_controller, new[] { Enum.ToObject(_setMode.GetParameters()[0].ParameterType, (int)View.Selfie) });
            }
            catch (Exception error) { Report(error); }
        }

        internal static bool IsFlipped(GameObject tablet) =>
            Find(tablet) && _front != null && _front.GetValue(_controller) is bool front && !front && CurrentView(tablet) == View.Selfie;

        internal static bool CanFlip(GameObject tablet) => Find(tablet) && _flip != null && _front != null && CurrentView(tablet) == View.Selfie;

        internal static void SetFlipped(GameObject tablet, bool flipped)
        {
            try { if (CanFlip(tablet) && IsFlipped(tablet) != flipped) _flip.Invoke(_controller, null); }
            catch (Exception error) { Report(error); }
        }

        // Turn to add to the tablet so that its picture looks the wanted way, also when the camera was flipped by hand.
        internal static Quaternion FlipTurn(GameObject tablet)
        {
            if (!IsFlipped(tablet) || _poseRotation == null || _backPose == null) return Quaternion.identity;
            var holder = _stabilizer?.GetValue(_controller) as Component;
            if (holder == null || holder.transform.parent == null) return Quaternion.Euler(0f, 180f, 0f);
            Quaternion mount = Quaternion.Inverse(tablet.transform.rotation) * holder.transform.parent.rotation;
            Quaternion front = Quaternion.Euler((Vector3)_poseRotation.GetValue(_frontPose.GetValue(_controller)));
            Quaternion back = Quaternion.Euler((Vector3)_poseRotation.GetValue(_backPose.GetValue(_controller)));
            return mount * front * Quaternion.Inverse(mount * back);
        }

        // "Follow the player" on the tablet pulls it back while the menu moves it.
        internal static void StopFollowing(GameObject tablet)
        {
            try
            {
                if (!Find(tablet) || !(_following?.GetValue(_controller) is bool following) || !following) return;
                object toggle = _followToggle?.GetValue(_controller);
                if (toggle as UnityEngine.Object != null) _toggleValue?.SetValue(toggle, false);
            }
            catch (Exception error) { Report(error); }
        }

        // Zoom of the view in use, with the same limits as the buttons of the tablet.
        internal static bool Zoom(GameObject tablet, out int value, out int min, out int max)
        {
            value = min = max = 0;
            object counter = ZoomCounter(tablet);
            if (counter == null || _zoomValue == null || _zoomMin == null || _zoomMax == null) return false;
            value = (int)_zoomValue.GetValue(counter); min = (int)_zoomMin.GetValue(counter); max = (int)_zoomMax.GetValue(counter);
            return max > min;
        }

        internal static void SetZoom(GameObject tablet, int value)
        {
            try
            {
                object counter = ZoomCounter(tablet);
                if (counter != null) _zoomValue?.SetValue(counter, value);
            }
            catch (Exception error) { Report(error); }
        }

        static object ZoomCounter(GameObject tablet)
        {
            if (!Find(tablet)) return null;
            int view = (int)CurrentView(tablet);
            if (view < 0 || view >= _zoomFields.Length) return null;
            object counter = _zoomFields[view]?.GetValue(_controller);
            return counter as UnityEngine.Object != null ? counter : null;
        }

        // ---- Smooth picture ----
        // Three things of the game make a camera moved by the menu look slow: a delay made for a hand-held tablet,
        // a tablet screen limited to 30 pictures per second, and a PC screen that follows the pace of the recording.
        const uint TabletRate = 60;
        const float HeavyPause = 60f;
        static FieldInfo _service, _reuseCapture;
        static PropertyInfo _moveDelay, _turnDelay, _delayTiming, _idleRate;
        static object _fastPreview, _timingBefore;
        static uint _rateBefore;
        static Component _direct;
        static float _moveBefore, _turnBefore, _frameTime, _checkFrom, _heavyUntil, _nextPreview, _nextOutput;
        static MonoBehaviour _pcOutput, _ownView;
        static bool _smoothing;

        // on: the tablet is out and the camera page is used. moving: the menu moves the tablet. pcView: it did a moment ago.
        internal static void Smooth(GameObject tablet, bool on, bool moving, bool pcView)
        {
            try
            {
                if (_smoothing && (!on || tablet != _tablet)) { SetFastPreview(false); SetDirect(false); SetOwnView(false); _smoothing = false; }
                if (!on || !Find(tablet)) return;
                if (!_smoothing) { _smoothing = true; _checkFrom = Time.unscaledTime + 3f; _frameTime = 0f; }
                bool light = !TooHeavy();
                SetDirect(moving);
                SetFastPreview(light);
                SetOwnView(pcView && light);
            }
            catch (Exception error) { Report(error); }
        }

        // The extra pictures are given up for a minute when the PC (or the headset) cannot keep up.
        static bool TooHeavy()
        {
            _frameTime = Mathf.Lerp(_frameTime, Mathf.Min(Time.unscaledDeltaTime, .1f), .03f);
            if (Time.unscaledTime < _heavyUntil) return true;
            if (Time.unscaledTime < _checkFrom) return false;
            float headset = UnityEngine.XR.XRSettings.isDeviceActive ? UnityEngine.XR.XRDevice.refreshRate : 0f;
            if (_frameTime <= 1f / (headset > 1f ? headset * .85f : 50f)) return false;
            _heavyUntil = Time.unscaledTime + HeavyPause; _checkFrom = _heavyUntil + 3f;
            return true;
        }

        static void SetDirect(bool on)
        {
            if (_moveDelay == null || _turnDelay == null) return;
            if (on)
            {
                var stabilizer = _stabilizer.GetValue(_controller) as Component;
                if (stabilizer == null || stabilizer == _direct) return;
                _moveBefore = (float)_moveDelay.GetValue(stabilizer); _turnBefore = (float)_turnDelay.GetValue(stabilizer);
                _moveDelay.SetValue(stabilizer, 0f); _turnDelay.SetValue(stabilizer, 0f);
                _timingBefore = _delayTiming?.GetValue(stabilizer);
                if (_timingBefore != null) _delayTiming.SetValue(stabilizer, Enum.Parse(_delayTiming.PropertyType, "LateUpdate"));
                _direct = stabilizer;
                return;
            }
            // A value changed by hand on the tablet in the meantime stays.
            if (_direct != null)
            {
                if ((float)_moveDelay.GetValue(_direct) == 0f) _moveDelay.SetValue(_direct, _moveBefore);
                if ((float)_turnDelay.GetValue(_direct) == 0f) _turnDelay.SetValue(_direct, _turnBefore);
                if (_timingBefore != null) _delayTiming.SetValue(_direct, _timingBefore);
            }
            _direct = null;
        }

        static void SetFastPreview(bool on)
        {
            if (on == (_fastPreview != null)) return;
            if (!on)
            {
                if (_idleRate.GetValue(_fastPreview) is uint rate && rate == TabletRate) _idleRate.SetValue(_fastPreview, _rateBefore);
                _fastPreview = null;
                return;
            }
            if (Time.unscaledTime < _nextPreview) return;
            _nextPreview = Time.unscaledTime + 1f;
            object service = _service?.GetValue(_controller);
            object preview = service?.GetType().GetField("_previewer", Any)?.GetValue(service);
            _idleRate = preview?.GetType().GetProperty("IdlePreviewFramerate", Any);
            if (_idleRate == null || !(_idleRate.GetValue(preview) is uint before) || before == 0 || before >= TabletRate) return;
            _rateBefore = before;
            _idleRate.SetValue(preview, TabletRate);
            _fastPreview = preview;
        }

        // While recording, the game copies the recorded picture to the PC screen. Its other way, a view of its own, stays smooth.
        static void SetOwnView(bool on)
        {
            if (!on)
            {
                if (_ownView != null) _reuseCapture.SetValue(_ownView, true);
                _ownView = null;
                return;
            }
            if (_ownView != null) return;
            if (_pcOutput == null)
            {
                if (Time.unscaledTime < _nextOutput) return;
                _nextOutput = Time.unscaledTime + 2f;
                Type type = typeof(VRRig).Assembly.GetType("MonitorOutputController");
                if (type == null) return;
                _reuseCapture = type.GetField("_reuseCapture", Any);
                _pcOutput = UnityEngine.Object.FindFirstObjectByType(type) as MonoBehaviour;
            }
            if (_pcOutput == null || _reuseCapture == null || !(_reuseCapture.GetValue(_pcOutput) is bool reuse) || !reuse) return;
            _reuseCapture.SetValue(_pcOutput, false);
            _ownView = _pcOutput;
        }

        // The Unity camera that makes the picture right now.
        internal static Camera Lens(GameObject tablet)
        {
            if (Find(tablet) && _activeCamera != null)
            {
                try { if (_activeCamera.Invoke(_controller, null) is Camera camera && camera != null) return camera; }
                catch (Exception error) { Report(error); }
            }
            if (tablet == null) return null;
            Camera first = null;
            foreach (var camera in tablet.GetComponentsInChildren<Camera>(true))
            {
                if (camera.targetTexture != null) return camera;
                if (first == null) first = camera;
            }
            return first;
        }
    }
}
#endregion

#region RigParts
#nullable disable
namespace UltimateMenu
{
    using UnityEngine;

    // Finds the parts of a player's body, also when a game update moves them. Shared with the other mods.
    internal static class RigParts
    {
        internal static Transform Head(VRRig rig)
        {
            if (rig == null) return null;
            var head = rig.transform.Find("rig/head");
            if (head == null && rig.head != null) head = rig.head.rigTarget;
            if (head == null) head = rig.transform.Find("rig/body_pivot/head_pivot/head");
            return head;
        }
    }
}
#nullable restore
#endregion
