// Applies chest and hip tracker poses to the local avatar and keeps the worn LIV camera on the chest.

#region GorillaTrackingSafe
namespace UltimateMenu
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Text;
    using GorillaLocomotion;
    using HarmonyLib;
    using UnityEngine;

    // Tracking modes: game body, smooth body, real trackers or custom.
    public class GorillaTrackingSafe : MonoBehaviour
    {
        public static GorillaTrackingSafe Instance { get; private set; }
        public bool Enabled => MenuUI.Instance != null && MenuUI.Instance.IsModEnabled("Tracking.Title");
        bool _wsE = true;

        public float smoothDelay = 0.1f;

        public enum TrackingMode { Fangame, Smooth, Trackers, Custom }
        public TrackingMode currentMode = TrackingMode.Fangame;

        public float customOffsetX, customOffsetY, customOffsetZ;
        public bool customPitch = true, customYaw = true, customRoll = true;
        public float trackerOffsetX, trackerOffsetY, trackerOffsetZ;

        bool _calib;
        Quaternion _calibChest = Quaternion.identity, _calibHip = Quaternion.identity;
        bool _calibHasHip;
        // _calibChest / _calibHip = "mount" of each tracker on the body (tilt + yaw of the strap), found at calibration.
        // _frameYaw = yaw between the SteamVR tracking space and the game's tracking space (child of turnParent).
        Quaternion _frameYaw = Quaternion.identity;
        string _cdText = "";
        bool _autoCalibDone;

        readonly GorillaTracking _backend = new GorillaTracking();
        bool _ready;
        float _devRefreshT;
        bool _backendFailed;

        TrackerData[] _tData = new TrackerData[64];
        uint[] _activeIds = new uint[64];
        int _activeCount, _lastActiveCount;
        static readonly Quaternion FlipCorr = Quaternion.Euler(0f, 180f, 0f);

        GameObject _trkParent, _trkGo, _chestF, _hipF;
        Harmony _harmony;

        // Tracking only makes sense with an active VR headset. On PC it must not touch anything,
        // or the rig spins on itself.
        static bool InVr => UnityEngine.XR.XRSettings.isDeviceActive;

        float SmoothFactor() => 1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(smoothDelay, 0.001f));

        void Awake()
        {
            if (AccessTools.Method(typeof(VRRig), "PostTick") == null)
            {
                Log.Info("Body tracking unavailable: VRRig.PostTick is missing.");
                enabled = false;
                return;
            }
            Instance = this;
            LiveCameraAnchor.Start();
            LoadConfig();
            for (int i = 0; i < 64; i++) _tData[i] = new TrackerData { DeviceId = (uint)i };
            _harmony = new Harmony("com.mattrax.playertracking");
            _harmony.PatchAll(typeof(Patches));
        }

        void Start()
        {
            GorillaTagger.OnPlayerSpawned(OnPlayerSpawned);
            RefreshTrackers();
            MenuUI.Instance?.RegisterPage("Tracking.Title", DrawPage, MenuCategory.Tracking);
        }

        void OnDestroy() { StopAllCoroutines(); LiveCameraAnchor.Stop(); _harmony?.UnpatchSelf(); if (_trkParent != null) Destroy(_trkParent); if (Instance == this) Instance = null; }
        void OnDisable() { StopAllCoroutines(); _calib = false; _autoCalibDone = false; }

        void OnPlayerSpawned()
        {
            var turnParent = GTPlayer.Instance?.turnParent?.transform;
            if (turnParent == null) return;

            if (_trkParent != null) Destroy(_trkParent);
            _trkParent = new GameObject("PT_TrackerParent");
            _trkParent.transform.SetParent(turnParent, false);
            _trkParent.transform.localPosition = Vector3.zero; _trkParent.transform.localRotation = Quaternion.identity;

            _trkGo = new GameObject("PT_ChestTracker");
            _trkGo.transform.SetParent(_trkParent.transform, false);
            _trkGo.transform.localPosition = Vector3.zero;

            _chestF = new GameObject("PT_ChestFollower");
            _chestF.transform.SetParent(_trkGo.transform, false);
            _chestF.transform.localPosition = Vector3.zero; _chestF.transform.localRotation = Quaternion.identity;

            _hipF = new GameObject("PT_HipFollower");
            _hipF.transform.SetParent(_trkParent.transform, false);
        }

        // The list of trackers is only shown in the menu, and only used when the mod is on.
        static bool MenuOpen => MenuUI.Instance != null && MenuUI.Instance.ScreenOpen || GorillaInterface.Instance != null && GorillaInterface.Instance.CastRequested;
        void Update()
        {
            bool nowEn = Enabled;
            if (nowEn != _wsE) { _wsE = nowEn; if (nowEn && currentMode == TrackingMode.Trackers) _autoCalibDone = false; }

            _devRefreshT += Time.deltaTime;
            if (_devRefreshT >= 3f && (nowEn || MenuOpen)) { _devRefreshT = 0f; if (currentMode != TrackingMode.Trackers) RefreshTrackers(); }
            if (currentMode == TrackingMode.Trackers && !_ready) UseSafeMode();

            if (nowEn && currentMode == TrackingMode.Trackers && !_autoCalibDone && _activeCount > 0) { _autoCalibDone = true; StartCalibration(); }

            if (!nowEn || !InVr || _chestF == null) return;

            switch (currentMode)
            {
                case TrackingMode.Fangame: UpdateFangame(); break;
                case TrackingMode.Smooth: UpdateSmooth(); break;
                case TrackingMode.Trackers: UpdateTrackers(); break;
                case TrackingMode.Custom: UpdateCustom(); break;
            }
        }

        void UpdateFangame()
        {
            var rig = VRRig.LocalRig; if (rig == null) return;
            _chestF.transform.rotation = Quaternion.Slerp(_chestF.transform.rotation, GetHeadRotation(rig), SmoothFactor());
            _trkParent.transform.position = rig.transform.position;
        }

        void UpdateSmooth()
        {
            var rig = VRRig.LocalRig; if (rig == null) return;
            Quaternion target = Quaternion.Euler(0f, GetHeadRotation(rig).eulerAngles.y, 0f);
            _chestF.transform.rotation = Quaternion.Slerp(_chestF.transform.rotation, target, SmoothFactor());
            _trkParent.transform.position = rig.transform.position;
        }

        void UpdateTrackers()
        {
            if (!RefreshTrackers()) { UseSafeMode(); return; }

            var chest = GetTrackerByRole(TrackerRole.Chest);
            if (chest == null || !chest.IsConnected || !chest.IsValid || !_calib) return;

            Quaternion target = TrackerToWorld(chest.SmoothedRotation, _calibChest) * Quaternion.Euler(trackerOffsetX, trackerOffsetY, trackerOffsetZ);
            if (Quaternion.Dot(_chestF.transform.rotation, target) < 0) target = new Quaternion(-target.x, -target.y, -target.z, -target.w);

            _chestF.transform.rotation = Quaternion.Slerp(_chestF.transform.rotation, target, SmoothFactor());

            var rig = VRRig.LocalRig;
            if (rig != null) _trkParent.transform.position = rig.transform.position;
        }

        void UpdateCustom()
        {
            var rig = VRRig.LocalRig; if (rig == null) return;
            Vector3 angles = GetHeadRotation(rig).eulerAngles;
            Quaternion target = Quaternion.Euler(customPitch ? angles.x : 0f, customYaw ? angles.y : 0f, customRoll ? angles.z : 0f) * Quaternion.Euler(customOffsetX, customOffsetY, customOffsetZ);
            _chestF.transform.rotation = Quaternion.Slerp(_chestF.transform.rotation, target, SmoothFactor());
            _trkParent.transform.position = rig.transform.position;
        }

        static float FlatYaw(Vector3 v) => Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;

        // Tracker rotation (SteamVR space) -> world rotation. The game's tracking space is a child of turnParent,
        // so the player's turning is applied on top; _frameYaw aligns SteamVR axes with the game's axes.
        Quaternion TrackerToWorld(Quaternion trackerRot, Quaternion mount)
        {
            var turnT = _trkParent != null ? _trkParent.transform.parent : null;
            Quaternion turn = turnT != null ? turnT.rotation : Quaternion.identity;
            return turn * _frameYaw * (trackerRot * FlipCorr) * mount;
        }

        // Starts the countdown before capturing the tracker calibration pose.
        void StartCalibration() => StartCoroutine(CalibrationCountdown());

        IEnumerator CalibrationCountdown()
        {
            _cdText = "3"; yield return new WaitForSeconds(1f);
            _cdText = "2"; yield return new WaitForSeconds(1f);
            _cdText = "1"; yield return new WaitForSeconds(1f);
            _cdText = "";

            var chest = GetTrackerByRole(TrackerRole.Chest);
            if (chest != null && chest.IsValid)
            {
                var rig = VRRig.LocalRig;
                var turnT = _trkParent != null ? _trkParent.transform.parent : null;
                Quaternion turn = turnT != null ? turnT.rotation : Quaternion.identity;
                Quaternion chestTrue = chest.SmoothedRotation * FlipCorr;

                // Head as the game sees it, relative to turnParent (so snap/smooth turn does not matter).
                Quaternion headWorld = rig != null ? GetHeadRotation(rig) : turn;
                if (Camera.main != null) headWorld = Camera.main.transform.rotation;
                Quaternion headLocal = Quaternion.Inverse(turn) * headWorld;

                // Yaw between SteamVR space and the game's space: same physical head seen by both.
                float yawOffset;
                if (_backend.TryGetHeadRotation(out Quaternion hmd))
                    yawOffset = FlatYaw((headLocal * Quaternion.Inverse(hmd)) * Vector3.forward);
                else
                    yawOffset = FlatYaw(headLocal * Vector3.forward) - FlatYaw(chestTrue * Vector3.forward);
                _frameYaw = Quaternion.Euler(0f, yawOffset, 0f);

                // Body reference at calibration = upright, facing where the head looks.
                Quaternion bodyRef = Quaternion.Euler(0f, FlatYaw(headLocal * Vector3.forward), 0f);
                _calibChest = Quaternion.Inverse(_frameYaw * chestTrue) * bodyRef;

                var hip = GetTrackerByRole(TrackerRole.Hip);
                if (hip != null && hip.IsValid) { _calibHip = Quaternion.Inverse(_frameYaw * (hip.SmoothedRotation * FlipCorr)) * bodyRef; _calibHasHip = true; }
                else _calibHasHip = false;

                _calib = true;
                _cdText = I18n.T("Tracking.Calibrated");
                SaveConfig();
            }
            else _cdText = I18n.T("Tracking.CalibFailed");

            yield return new WaitForSeconds(2f);
            _cdText = "";
        }

        // World pose of a hand target as the game computed it this frame (device based), kept so the rig rotation can never move it.
        struct MapPose { public Vector3 Pos; public Quaternion Rot; public bool Valid; }
        MapPose _poseRight, _poseLeft;

        static void CapturePose(VRMap map, ref MapPose pose)
        {
            if (map == null || map.rigTarget == null) { pose.Valid = false; return; }
            map.rigTarget.GetPositionAndRotation(out pose.Pos, out pose.Rot);
            pose.Valid = true;
        }

        static void RestorePose(VRMap map, in MapPose pose)
        {
            if (pose.Valid && map != null && map.rigTarget != null) map.rigTarget.SetPositionAndRotation(pose.Pos, pose.Rot);
        }

        // Runs BEFORE VRRig.PostTick. MapMine places a hand at: device position + (previous rigTarget rotation * trackingPositionOffset) * scale.
        // The targets are children of the rig, so last frame's chest rotation left them with a wrong "previous rotation" and the hand offset got rotated with it.
        // Give them back the world rotation they really had last frame, expressed relative to the rotation the game is about to set on the rig.
        internal void PrepareHands(VRRig rig)
        {
            if (!isActiveAndEnabled || !Enabled || !InVr || rig == null) return;
            Quaternion inverseBody = Quaternion.Inverse(GTPlayerTransform.BodyRotation);
            if (_poseRight.Valid && rig.rightHand.rigTarget != null) rig.rightHand.rigTarget.localRotation = inverseBody * _poseRight.Rot;
            if (_poseLeft.Valid && rig.leftHand.rigTarget != null) rig.leftHand.rigTarget.localRotation = inverseBody * _poseLeft.Rot;
        }

        internal void ApplyTracking(VRRig rig)
        {
            if (!isActiveAndEnabled || !Enabled || !InVr || rig == null || _chestF == null) { _poseRight.Valid = _poseLeft.Valid = false; return; }
            LiveCameraAnchor.BeforeTurn(rig.transform.rotation);

            // The game already ran its own MapMine for the hands this frame: these poses are the correct, device-based ones.
            CapturePose(rig.rightHand, ref _poseRight);
            CapturePose(rig.leftHand, ref _poseLeft);

            // The hoverboard is placed relative to the hand target by a callback that runs INSIDE VRRig.PostTick (before this postfix).
            // It is a child of the rig, so rotating the rig below would swing it around the body instead of keeping it in the hand.
            Transform boardT = rig.hoverboardVisual != null && rig.hoverboardVisual.IsHeld ? rig.hoverboardVisual.transform : null;
            Vector3 boardPos = default; Quaternion boardRot = default;
            if (boardT != null) boardT.GetPositionAndRotation(out boardPos, out boardRot);

            rig.transform.rotation = _chestF.transform.rotation;
            rig.head.MapMine(rig.scaleFactor, rig.playerOffsetTransform);
            ApplySpine(rig);

            // Rotating the rig (and the spine) dragged the hand targets along. Put them back exactly where the controllers are.
            // MapMine is no longer called again for the hands: it would read the rotated rigTarget and rotate the hand offset with it.
            RestorePose(rig.rightHand, _poseRight);
            RestorePose(rig.leftHand, _poseLeft);
            if (boardT != null) boardT.SetPositionAndRotation(boardPos, boardRot);
        }

        void ApplySpine(VRRig rig)
        {
            Quaternion headRot = GetHeadRotation(rig);
            Quaternion hipRot = rig.transform.rotation;
            bool hasHip = false;

            if (currentMode == TrackingMode.Trackers && _calib && _calibHasHip)
            {
                var hip = GetTrackerByRole(TrackerRole.Hip);
                if (hip != null && hip.IsValid)
                {
                    hipRot = TrackerToWorld(hip.SmoothedRotation, _calibHip);
                    hasHip = true;
                }
            }

            var spine = SpineIK.SolveSpine(_chestF.transform.rotation, hipRot, headRot, rig.transform.rotation, hasHip);
            var lowerSpine = rig.transform.Find("rig/body/spine");
            var upperSpine = rig.transform.Find("rig/body/spine/chest");
            if (lowerSpine != null) lowerSpine.rotation = spine.LowerSpineRotation;
            if (upperSpine != null) upperSpine.rotation = spine.UpperSpineRotation;

            if (Mathf.Abs(spine.HeadLeanAngle) > 0.5f)
            {
                var headBone = rig.transform.Find("rig/body/head");
                if (headBone != null) headBone.rotation = Quaternion.AngleAxis(spine.HeadLeanAngle, spine.HeadLeanAxis) * headBone.rotation;
            }
        }

        Quaternion GetHeadRotation(VRRig rig) => rig.head.rigTarget != null ? rig.head.rigTarget.rotation : rig.transform.rotation;

        bool RefreshTrackers()
        {
            if (_backendFailed) return false;
            try
            {
                _lastActiveCount = _activeCount;
                _activeCount = _backend.Read(_tData, _activeIds);
                _ready = _activeCount > 0;
                float sf = 1f / Mathf.Max(smoothDelay, .001f);
                for (int i = 0; i < _activeCount; i++) _tData[_activeIds[i]].UpdateSmoothing(sf, sf);
                if (_activeCount != _lastActiveCount) AutoAssignTrackers();
                return _ready;
            }
            catch (Exception error)
            {
                _backendFailed = true; _ready = false; _activeCount = 0; _backend.Stop();
                Log.Err("Tracking unavailable; safe modes remain active", error);
                UseSafeMode(); return false;
            }
        }
        void UseSafeMode()
        {
            _ready = false; _calib = false; _calibHasHip = false; _autoCalibDone = false;
            StopAllCoroutines(); _cdText = "";
            if (currentMode == TrackingMode.Trackers) { currentMode = TrackingMode.Smooth; SaveConfig(); }
        }

        TrackerData GetTrackerByRole(TrackerRole role)
        {
            for (int i = 0; i < _activeCount; i++) if (_tData[_activeIds[i]].Role == role) return _tData[_activeIds[i]];
            return null;
        }

        void AutoAssignTrackers()
        {
            for (int i = 0; i < 64; i++) _tData[i].Role = TrackerRole.None;
            var list = new List<TrackerData>();
            for (int i = 0; i < _activeCount; i++) { var t = _tData[_activeIds[i]]; if (t.IsValid) list.Add(t); }
            list.Sort((a, b) => b.RawPosition.y.CompareTo(a.RawPosition.y));
            if (list.Count >= 1) AssignRole(list[0].DeviceId, TrackerRole.Chest);
            if (list.Count >= 2) AssignRole(list[list.Count - 1].DeviceId, TrackerRole.Hip);
        }

        void AssignRole(uint deviceId, TrackerRole role)
        {
            for (int i = 0; i < 64; i++) if (_tData[i].Role == role) _tData[i].Role = TrackerRole.None;
            _tData[deviceId].Role = role;
        }

        void SaveConfig()
        {
            MenuPrefs.SetInt("MUM_TrackMode", (int)currentMode);
            MenuPrefs.SetInt("MUM_CustomPitch", customPitch ? 1 : 0); MenuPrefs.SetInt("MUM_CustomYaw", customYaw ? 1 : 0); MenuPrefs.SetInt("MUM_CustomRoll", customRoll ? 1 : 0);
            MenuPrefs.SetFloat("MUM_ChestSmooth", smoothDelay);
            MenuPrefs.SetFloat("MUM_CustomX", customOffsetX); MenuPrefs.SetFloat("MUM_CustomY", customOffsetY); MenuPrefs.SetFloat("MUM_CustomZ", customOffsetZ);
            MenuPrefs.SetFloat("MUM_TrkOffX", trackerOffsetX); MenuPrefs.SetFloat("MUM_TrkOffY", trackerOffsetY); MenuPrefs.SetFloat("MUM_TrkOffZ", trackerOffsetZ);
            MenuPrefs.Save();
        }

        void LoadConfig()
        {
            int storedMode = MenuPrefs.GetInt("MUM_TrackMode", 0);
            currentMode = storedMode >= 0 && storedMode <= 3 ? (TrackingMode)storedMode : TrackingMode.Fangame;
            customPitch = MenuPrefs.GetInt("MUM_CustomPitch", 1) == 1; customYaw = MenuPrefs.GetInt("MUM_CustomYaw", 1) == 1; customRoll = MenuPrefs.GetInt("MUM_CustomRoll", 1) == 1;
            smoothDelay = MenuPrefs.GetFloat("MUM_ChestSmooth", 0.1f);
            customOffsetX = MenuPrefs.GetFloat("MUM_CustomX", 0f); customOffsetY = MenuPrefs.GetFloat("MUM_CustomY", 0f); customOffsetZ = MenuPrefs.GetFloat("MUM_CustomZ", 0f);
            trackerOffsetX = MenuPrefs.GetFloat("MUM_TrkOffX", 0f); trackerOffsetY = MenuPrefs.GetFloat("MUM_TrkOffY", 0f); trackerOffsetZ = MenuPrefs.GetFloat("MUM_TrkOffZ", 0f);
        }

        void DrawPage(MenuUI ui)
        {
            ui.Section(I18n.T("Tracking.Section"));

            ui.BeginCard();
            ui.Label(I18n.T("Tracking.Mode"), Theme.Dim, 9, true);
            ui.Space(6);
            TrackingMode[] available = _ready ? new[] { TrackingMode.Fangame, TrackingMode.Smooth, TrackingMode.Trackers, TrackingMode.Custom } : new[] { TrackingMode.Fangame, TrackingMode.Smooth, TrackingMode.Custom };
            string[] keys = { "Tracking.ModeFangame", "Tracking.ModeSmooth", "Tracking.ModeTrackersShort", "Tracking.ModeCustomShort" };
            string[] modeNames = Array.ConvertAll(available, mode => I18n.T(keys[(int)mode]));
            int picked = ui.ModePicker(modeNames, Mathf.Max(0, Array.IndexOf(available, currentMode)));
            if (Enabled && available[picked] != currentMode) { currentMode = available[picked]; if (currentMode == TrackingMode.Trackers) _autoCalibDone = false; SaveConfig(); }
            ui.Space(6);
            string[] modeDescs = { I18n.T("Tracking.ModeFangameDesc"), I18n.T("Tracking.ModeSmoothDesc"), I18n.T("Tracking.ModeTrackersDesc"), I18n.T("Tracking.ModeCustomDesc") };
            ui.Label(modeDescs[(int)currentMode], Theme.Dim, 9);
            ui.EndCard();

            ui.BeginCard();
            float ms = smoothDelay * 1000f;
            float newMs = ui.Slider(I18n.T("Tracking.Smooth"), ms, 10f, 500f, "0");
            if (Enabled && !Mathf.Approximately(newMs, ms)) { smoothDelay = newMs / 1000f; SaveConfig(); }
            ui.EndCard();

            if (currentMode == TrackingMode.Trackers)
            {
                ui.Section(I18n.T("Tracking.Detected"));
                ui.BeginCard();
                var chest = GetTrackerByRole(TrackerRole.Chest);
                bool chestOk = chest != null && chest.IsValid;
                ui.StatusPill(chestOk ? I18n.T("Tracking.Chest") + " OK" : I18n.T("Tracking.NotDetected"), chestOk);
                ui.Space(4);
                if (chestOk) ui.InfoRow(I18n.T("Tracking.Chest"), "[" + chest.DeviceId + "] " + chest.Serial, 80f);
                ui.InfoRow(I18n.T("Tracking.ActiveDevices"), _activeCount.ToString(), 80f);
                ui.Space(6);
                if (ui.Btn(I18n.T("Tracking.Reassign"), ui.TB3, Theme.Text) && Enabled) ui.Later(AutoAssignTrackers);
                ui.EndCard();

                ui.BeginCard();
                GUILayout.BeginHorizontal();
                ui.Label(I18n.T("Tracking.Calibration"), Theme.Dim, 9, true);
                GUILayout.FlexibleSpace();
                ui.StatusPill(_calib ? I18n.T("Tracking.Calibrated") : I18n.T("Tracking.NotCalibrated"), _calib);
                GUILayout.EndHorizontal();

                if (!string.IsNullOrEmpty(_cdText)) { ui.Space(8); ui.CenterLabel(_cdText, Theme.Accent, 22, true); ui.Space(4); }
                else ui.Space(6);

                GUILayout.BeginHorizontal();
                if (ui.Btn(I18n.T("Tracking.CalibrateBtn"), ui.TA, Color.white) && Enabled) ui.Later(StartCalibration);
                if (_calib) { GUILayout.Space(8f*UI.Scale); if (ui.Btn(I18n.T("Tracking.ResetCalib"), ui.TR, Color.white) && Enabled) ui.Later(() => _calib = false); }
                GUILayout.EndHorizontal();
                ui.Space(4);
                ui.Label(I18n.T("Tracking.CalibrateHint"), Theme.Dim, 9);
                ui.EndCard();

                ui.Section(I18n.T("Tracking.Offset"));
                ui.BeginCard();
                float nx = ui.Slider(I18n.T("Tracking.OffsetX"), trackerOffsetX, -180f, 180f, "0");
                float ny = ui.Slider(I18n.T("Tracking.OffsetY"), trackerOffsetY, -180f, 180f, "0");
                float nz = ui.Slider(I18n.T("Tracking.OffsetZ"), trackerOffsetZ, -180f, 180f, "0");
                if (Enabled && (nx != trackerOffsetX || ny != trackerOffsetY || nz != trackerOffsetZ)) { trackerOffsetX = nx; trackerOffsetY = ny; trackerOffsetZ = nz; SaveConfig(); }
                ui.Space(4);
                if (ui.Btn(I18n.T("Tracking.ResetOffset"), ui.TB3, Theme.Dim) && Enabled) { trackerOffsetX = trackerOffsetY = trackerOffsetZ = 0f; SaveConfig(); }
                ui.EndCard();
            }

            if (currentMode == TrackingMode.Custom)
            {
                ui.BeginCard();
                bool pitch = ui.Toggle(I18n.T("Tracking.FollowPitch"), customPitch);
                bool yaw = ui.Toggle(I18n.T("Tracking.FollowYaw"), customYaw);
                bool roll = ui.Toggle(I18n.T("Tracking.FollowRoll"), customRoll);
                if (Enabled && (pitch != customPitch || yaw != customYaw || roll != customRoll)) { customPitch = pitch; customYaw = yaw; customRoll = roll; SaveConfig(); }
                ui.EndCard();
                ui.Section(I18n.T("Tracking.CustomOffset"));
                ui.BeginCard();
                float nx = ui.Slider(I18n.T("Tracking.OffsetX"), customOffsetX, -180f, 180f, "0");
                float ny = ui.Slider(I18n.T("Tracking.OffsetY"), customOffsetY, -180f, 180f, "0");
                float nz = ui.Slider(I18n.T("Tracking.OffsetZ"), customOffsetZ, -180f, 180f, "0");
                if (Enabled && (nx != customOffsetX || ny != customOffsetY || nz != customOffsetZ)) { customOffsetX = nx; customOffsetY = ny; customOffsetZ = nz; SaveConfig(); }
                ui.Space(4);
                if (ui.Btn(I18n.T("Tracking.ResetOffset"), ui.TB3, Theme.Dim) && Enabled) { customOffsetX = customOffsetY = customOffsetZ = 0f; SaveConfig(); }
                ui.EndCard();
            }
        }

        static class Patches
        {
            [HarmonyPrepare]
            static bool Prepare() => AccessTools.Method(typeof(VRRig), "PostTick") != null;

            [HarmonyPatch(typeof(VRRig), "PostTick")]
            [HarmonyPostfix]
            static void Postfix(VRRig __instance) { if (__instance.isOfflineVRRig && Instance != null) Instance.ApplyTracking(__instance); }

        [HarmonyPatch(typeof(VRRig), "PostTick")]
        [HarmonyPrefix]
        static void Prefix(VRRig __instance) { if (__instance.isOfflineVRRig && Instance != null) Instance.PrepareHands(__instance); }
        }
    }

    // What a tracker is worn on.
    public enum TrackerRole { None, Chest, Hip }

    // One tracker: where it is, raw and smoothed.
    public class TrackerData
    {
        public uint DeviceId; public TrackerRole Role;
        public string Serial = ""; public bool IsConnected, IsValid;
        public Vector3 RawPosition, SmoothedPosition; public Quaternion RawRotation, SmoothedRotation;
        bool _init;

        public void UpdateSmoothing(float ps, float rs)
        {
            if (!_init) { SmoothedPosition = RawPosition; SmoothedRotation = RawRotation; _init = true; return; }
            SmoothedPosition = Vector3.Lerp(SmoothedPosition, RawPosition, Mathf.Clamp01(ps * Time.deltaTime));
            SmoothedRotation = Quaternion.Slerp(SmoothedRotation, RawRotation, Mathf.Clamp01(rs * Time.deltaTime));
        }
    }

    // Chest and hip rotations found by SpineIK.
    public struct SpineResult
    {
        public Quaternion ChestRotation, UpperSpineRotation, LowerSpineRotation;
        public float HeadLeanAngle; public Vector3 HeadLeanAxis;
    }

    // Works out the spine from the head and the trackers.
    public static class SpineIK
    {
        public static SpineResult SolveSpine(Quaternion chestRot, Quaternion hipRot, Quaternion headRot, Quaternion baseRot, bool hasHip)
        {
            var res = new SpineResult { ChestRotation = chestRot };
            var hip = hasHip ? hipRot : baseRot;
            res.LowerSpineRotation = Quaternion.Slerp(hip, chestRot, 0.35f);
            res.UpperSpineRotation = Quaternion.Slerp(hip, chestRot, 0.70f);
            Vector3 hFwd = headRot * Vector3.forward, cFwd = chestRot * Vector3.forward;
            Vector3 hFlat = new Vector3(hFwd.x, 0f, hFwd.z).normalized, cFlat = new Vector3(cFwd.x, 0f, cFwd.z).normalized;
            if (hFlat.sqrMagnitude < 0.001f || cFlat.sqrMagnitude < 0.001f) { res.HeadLeanAngle = 0f; res.HeadLeanAxis = Vector3.forward; return res; }
            float yaw = Vector3.SignedAngle(cFlat, hFlat, Vector3.up);
            float pitch = (Mathf.Asin(Mathf.Clamp(hFwd.y, -1f, 1f)) - Mathf.Asin(Mathf.Clamp(cFwd.y, -1f, 1f))) * Mathf.Rad2Deg;
            res.HeadLeanAngle = Mathf.Clamp(Mathf.Sqrt(yaw * yaw + pitch * pitch) * 0.7f, 0f, 35f);
            Vector3 axis = new Vector3(pitch, 0f, -yaw).normalized;
            // The axis is expressed relative to where the chest faces, not in world axes (otherwise the head tilts sideways when facing another direction).
            axis = Quaternion.LookRotation(cFlat, Vector3.up) * axis;
            res.HeadLeanAxis = axis.sqrMagnitude < 0.001f ? Vector3.forward : axis;
            return res;
        }
    }
}
#endregion

#region GorillaTracking
namespace UltimateMenu
{
    using System;
    using System.Reflection;
    using UnityEngine;

    // Reads the body trackers from SteamVR. Optional: no Valve types in the assembly metadata.
    internal sealed class GorillaTracking
    {
        object _system;
        Array _poses;
        MethodInfo _read, _deviceClass;
        FieldInfo _connected, _valid, _matrix;
        FieldInfo[] _elements;
        object[] _readArgs;
        readonly object[] _classArgs = new object[1];
        bool _stopped;

        internal void Stop() { _stopped = true; _system = null; _poses = null; }
        bool Initialize()
        {
            if (_stopped) return false;
            if (_system != null) return true;
            Type openVR = null;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                openVR = assembly.GetType("Valve.VR.OpenVR", false);
                if (openVR != null) break;
            }
            if (openVR == null) return false;
            var system = openVR.GetProperty("System", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            if (system == null) return false;
            var type = system.GetType();
            _read = type.GetMethod("GetDeviceToAbsoluteTrackingPose");
            _deviceClass = type.GetMethod("GetTrackedDeviceClass");
            if (_read == null || _deviceClass == null) return false;
            var parameters = _read.GetParameters();
            Type poseType = parameters[2].ParameterType.GetElementType();
            _poses = Array.CreateInstance(poseType, 64);
            _connected = poseType.GetField("bDeviceIsConnected"); _valid = poseType.GetField("bPoseIsValid");
            _matrix = poseType.GetField("mDeviceToAbsoluteTracking");
            _elements = new FieldInfo[12];
            for (int i = 0; i < 12; i++) _elements[i] = _matrix.FieldType.GetField("m" + i);
            _readArgs = new[] { Enum.ToObject(parameters[0].ParameterType, 1), (object)0f, _poses };
            _system = system;
            return true;
        }
        // Reads active tracker poses into the buffers supplied by the caller.
        internal int Read(TrackerData[] trackers, uint[] active)
        {
            if (!Initialize()) return 0;
            _read.Invoke(_system, _readArgs);
            int count = 0;
            for (int i = 0; i < Math.Min(_poses.Length, trackers.Length); i++)
            {
                var tracker = trackers[i]; tracker.IsConnected = false; tracker.IsValid = false;
                object pose = _poses.GetValue(i);
                if (!(bool)_connected.GetValue(pose) || !(bool)_valid.GetValue(pose)) continue;
                _classArgs[0] = (uint)i;
                // OpenVR GenericTracker = 3; controllers and the headset are not body trackers.
                if (Convert.ToInt32(_deviceClass.Invoke(_system, _classArgs)) != 3) continue;
                object matrix = _matrix.GetValue(pose);
                float M(int index) => (float)_elements[index].GetValue(matrix);
                Vector3 position = new Vector3(M(3), M(7), -M(11));
                Vector3 forward = new Vector3(M(2), M(6), -M(10)), up = new Vector3(M(1), M(5), -M(9));
                if (!Finite(position) || !Finite(forward) || !Finite(up) || forward.sqrMagnitude < .001f || up.sqrMagnitude < .001f) continue;
                tracker.RawPosition = position; tracker.RawRotation = Quaternion.LookRotation(forward, up);
                tracker.IsConnected = tracker.IsValid = true;
                if (string.IsNullOrEmpty(tracker.Serial)) tracker.Serial = "Tracker " + i;
                active[count++] = (uint)i;
            }
            return count;
        }
        // Headset (device 0) rotation in OpenVR tracking space, converted to Unity axes.
        // Used at calibration to find the yaw between the SteamVR space and the game's tracking space.
        internal bool TryGetHeadRotation(out Quaternion rotation)
        {
            rotation = Quaternion.identity;
            if (_system == null || _poses == null || _poses.Length == 0) return false;
            object pose = _poses.GetValue(0);
            if (!(bool)_connected.GetValue(pose) || !(bool)_valid.GetValue(pose)) return false;
            object matrix = _matrix.GetValue(pose);
            float M(int index) => (float)_elements[index].GetValue(matrix);
            // Correct right-handed -> left-handed conversion: forward = -column 2 (z flipped), up = column 1 (z flipped).
            Vector3 forward = new Vector3(-M(2), -M(6), M(10)), up = new Vector3(M(1), M(5), -M(9));
            if (!Finite(forward) || !Finite(up) || forward.sqrMagnitude < .001f || up.sqrMagnitude < .001f) return false;
            rotation = Quaternion.LookRotation(forward, up);
            return true;
        }
        static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);
        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
#endregion

#region LiveCameraAnchor
namespace UltimateMenu
{
    using System;
    using System.Reflection;
    using GorillaLocomotion;
    using HarmonyLib;
    using UnityEngine;

    // Keeps the LIV camera and its strap on the real chest when the body leans or turns.
    internal static class LiveCameraAnchor
    {
        // Same place on the chest as the game (LckBodyCameraSpawner.Tick).
        static readonly Vector3 OnChest = new Vector3(0f, -0.05f, 0.1f);

        static bool _following, _error, _ready;
        static LckBodyCameraSpawner _holder;
        static FieldInfo _spawner;
        static Action<LckBodyCameraSpawner> _drawStrap;
        static Transform _anchor, _chest, _bonesOf;
        static Quaternion _upright, _gameRotation;
        static int _turnedFrame = -1;

        internal static void Start() { Application.onBeforeRender -= Follow; Application.onBeforeRender += Follow; }

        internal static void Stop()
        {
            Application.onBeforeRender -= Follow;
            if (!_following) return;
            _following = false;
            try { if (_holder != null && Body != null) _holder.SetFollowTransform(Body); }
            catch (Exception e) { _error = true; Log.Err("LIV camera on the chest", e); }
        }

        // How the game placed the player this frame, before the tracking of this mod turned it.
        internal static void BeforeTurn(Quaternion gameRotation) { _gameRotation = gameRotation; _turnedFrame = Time.frameCount; }

        static Transform Body => GTPlayer.Instance != null && GTPlayer.Instance.bodyCollider != null ? GTPlayer.Instance.bodyCollider.transform : null;

        // Runs once everything has moved the body, right before the picture is drawn.
        static void Follow()
        {
            if (_error) return;
            try { Move(); }
            catch (Exception e) { _error = true; Log.Err("LIV camera on the chest", e); }
        }

        static void Move()
        {
            if (!_ready)
            {
                _ready = true;
                _spawner = AccessTools.Field(typeof(LckWallCameraSpawner), "_bodySpawner");
                MethodInfo strap = AccessTools.Method(typeof(LckBodyCameraSpawner), "UpdateCameraStrap");
                if (strap != null) _drawStrap = (Action<LckBodyCameraSpawner>)Delegate.CreateDelegate(typeof(Action<LckBodyCameraSpawner>), strap);
                if (_spawner == null) Log.Info("LIV camera on the chest: not found in this version of the game.");
            }
            var current = _spawner?.GetValue(null) as LckBodyCameraSpawner;
            if (current != _holder) { _holder = current; _following = false; }
            VRRig rig = VRRig.LocalRig;
            if (_holder == null || rig == null) return;
            Transform body = Body, holder = _holder.transform, root = rig.transform, parent = holder.parent;
            if (body == null || parent == null) return;
            if (_bonesOf != root || _chest == null)
            {
                _bonesOf = root;
                var ik = rig.GetComponentInChildren<GorillaIK>(true);
                _chest = ik != null && ik.bodyBone != null ? ik.bodyBone : root.Find("rig/body_pivot");
                if (_chest == null) { _error = true; Log.Info("LIV camera on the chest: the chest of the player was not found."); return; }
                _upright = AccessTools.Field(typeof(GorillaIK), "bodyInitialRot")?.GetValue(ik) is Quaternion start && ik != null ? start : _chest.localRotation;
            }

            if (_anchor == null) { _anchor = new GameObject("UM_LiveCameraAnchor").transform; _following = false; }
            if (_anchor.parent != parent) { _anchor.SetParent(parent, false); _following = false; }
            Quaternion game = _turnedFrame == Time.frameCount ? _gameRotation : root.rotation;
            ChestPose.Solve(root, _chest, _upright, game, body.position, body.rotation, out Vector3 position, out Quaternion rotation);
            _anchor.SetPositionAndRotation(position, rotation);

            // The game reads the anchor itself, so grabbing the camera and putting it back work at the real place too.
            if (!_following) { _following = true; _holder.SetFollowTransform(_anchor); }
            // The game already placed the camera and drew the strap earlier in this frame: do both again at the right place.
            holder.SetPositionAndRotation(parent.TransformPoint(_anchor.localPosition + _anchor.localRotation * OnChest), _anchor.rotation);
            if (_holder.isActiveAndEnabled) _drawStrap?.Invoke(_holder);
        }
    }
}
#endregion

#region ChestPose
namespace UltimateMenu
{
    using UnityEngine;

    // Moves something held on an upright body to the same place on the real chest.
    internal static class ChestPose
    {
        // Something held at a fixed place on an upright body, moved to the same place on the chest as it really is.
        // upright = local rotation of the chest when the player stands straight. gameRotation = rotation the game gave to the player.
        internal static void Solve(Transform root, Transform chest, Quaternion upright, Quaternion gameRotation, Vector3 at, Quaternion facing, out Vector3 position, out Quaternion rotation)
        {
            Quaternion toRoot = Quaternion.Inverse(root.rotation);
            Vector3 chestUpright = root.position + gameRotation * (toRoot * (chest.position - root.position));
            Quaternion turnUpright = gameRotation * (toRoot * chest.parent.rotation) * upright;
            Quaternion turn = chest.rotation * Quaternion.Inverse(turnUpright);
            position = chest.position + turn * (at - chestUpright);
            rotation = turn * facing;
        }
    }
}
#endregion
