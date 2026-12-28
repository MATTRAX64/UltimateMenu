// Moves the face of the local gorilla: alone, with the real face of the player, or both.

#region GorillaFaceTracking
namespace UltimateMenu
{
    using System;
    using System.Collections.Generic;
    using Photon.Pun;
    using Photon.Realtime;
    using UnityEngine;
    using Hashtable = ExitGames.Client.Photon.Hashtable;

    // What a living face can look at: the other gorillas and the cameras that film.
    internal static class FaceTargets
    {
        const float Far = 12f, Near = .3f, Side = 70f, Up = 55f;
        static readonly List<(VRRig rig, Transform head)> People = new List<(VRRig, Transform)>();
        static readonly List<Transform> Cameras = new List<Transform>();
        static readonly Dictionary<int, bool> Films = new Dictionary<int, bool>();
        static Camera[] _all = new Camera[16];
        static float _nextSearch;

        static void Search()
        {
            if (Time.unscaledTime < _nextSearch) return;
            _nextSearch = Time.unscaledTime + .5f;
            People.Clear(); Cameras.Clear();
            var local = VRRig.LocalRig;
            if (local != null) People.Add((local, RigParts.Head(local)));
            if (PhotonNetwork.InRoom)
                foreach (var rig in VRRigCache.ActiveRigs) if (rig != null && rig != local && rig.isActiveAndEnabled) People.Add((rig, RigParts.Head(rig)));
            // The camera of this player, then the ones that the other players show.
            if (Camera.allCamerasCount > _all.Length) _all = new Camera[Camera.allCamerasCount + 8];
            int count = Camera.GetAllCameras(_all);
            if (Films.Count > 200) Films.Clear();
            for (int i = 0; i < count; i++)
            {
                int id = _all[i].GetInstanceID();
                if (!Films.TryGetValue(id, out bool films)) Films[id] = films = _all[i].GetComponent("LckCamera") != null;
                if (films) Cameras.Add(_all[i].transform);
                _all[i] = null;
            }
            if (!PhotonNetwork.InRoom) return;
            foreach (var other in UnityEngine.Object.FindObjectsByType<LckSocialCamera>(FindObjectsSortMode.None))
            {
                try { if (other.VrRig != null && other.VrRig != local && other.visible && other.CameraVisuals != null) Cameras.Add(other.CameraVisuals.transform); }
                catch (InvalidOperationException) { } // still being created by the network
            }
        }

        static Vector3 Eyes(Transform head) => head.position + head.up * .06f;

        // The nearest one in front of the face. The one already looked at keeps a small advantage: the eyes do not hesitate between two people.
        public static Transform Nearest(VRRig self, Transform head, Transform current, out VRRig person, out Vector2 angles)
        {
            Search();
            Transform best = null; person = null; angles = Vector2.zero;
            float least = Far;
            foreach (var (rig, other) in People)
                if (rig != null && rig != self && other != null && See(head, Eyes(other), other == current, ref least, ref angles)) { best = other; person = rig; }
            foreach (var camera in Cameras)
                if (camera != null && camera.gameObject.activeInHierarchy && See(head, camera.position, camera == current, ref least, ref angles)) { best = camera; person = null; }
            return best;
        }

        static bool See(Transform head, Vector3 point, bool current, ref float least, ref Vector2 angles)
        {
            Vector3 way = Quaternion.Inverse(head.rotation) * (point - Eyes(head));
            float far = way.magnitude;
            if (far < Near || far > Far) return false; // nearer than this, the camera is the view of the player
            float yaw = Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg, pitch = Mathf.Atan2(way.y, new Vector2(way.x, way.z).magnitude) * Mathf.Rad2Deg;
            if (Mathf.Abs(yaw) > Side || Mathf.Abs(pitch) > Up) return false;
            if (current) far *= .75f;
            if (far >= least) return false;
            least = far; angles = new Vector2(yaw, pitch);
            return true;
        }
    }

    // What makes a face alive without any tracking: blinks, eyes that look at the nearest person or camera, and a mouth that follows the voice.
    internal sealed class FaceLife
    {
        const float SideReach = .017f, UpReach = .013f;
        float _nextBlink, _blinkStart = -1f, _nextGlance, _level, _peak = .2f, _shapeUntil;
        int _talkShape;
        Vector2 _glance, _look;
        Quaternion _lastHead = Quaternion.identity;
        GorillaSpeakerLoudness _speaker;
        float _nextSpeakerSearch;
        public Transform Target { get; private set; }
        public VRRig Person { get; private set; }
        public float Voice => _talkShape == 0 ? 0f : _level;

        // Before smoothing. Someone in front: the eyes stay on them, even when the head turns. Nobody: they go a little ahead of the head.
        public void Look(FacePose pose, VRRig self, Transform head, float now, float dt)
        {
            Vector2 goal = Vector2.zero;
            Target = null; Person = null;
            if (head != null && dt > 0f)
            {
                Vector3 turn = (Quaternion.Inverse(_lastHead) * head.rotation).eulerAngles;
                _lastHead = head.rotation;
                Target = FaceTargets.Nearest(self, head, _lastTarget, out var person, out Vector2 angles);
                _lastTarget = Target; Person = person;
                if (Target != null) goal = new Vector2(-Mathf.Clamp(angles.x / 45f, -1f, 1f) * SideReach, Mathf.Clamp(angles.y / 35f, -1f, 1f) * UpReach);
                else
                {
                    float yaw = Mathf.DeltaAngle(0f, turn.y) / dt, pitch = Mathf.DeltaAngle(0f, turn.x) / dt;
                    goal = new Vector2(Mathf.Clamp(-yaw / 260f, -1f, 1f) * .014f, Mathf.Clamp(-pitch / 260f, -1f, 1f) * .009f);
                }
            }
            if (now >= _nextGlance)
            {
                // Eyes that look at someone still move a little.
                float wide = Target != null ? .0012f : .007f;
                _glance = UnityEngine.Random.value < .45f ? Vector2.zero : new Vector2(UnityEngine.Random.Range(-wide, wide), UnityEngine.Random.Range(-wide, wide) * .6f);
                _nextGlance = now + UnityEngine.Random.Range(.9f, 3.2f);
            }
            _look = Vector2.Lerp(_look, goal, 1f - Mathf.Exp(-dt * (Target != null ? 20f : 9f)));
            Vector2 move = _look + _glance;
            pose[FaceBoneId.EyeL].X += move.x; pose[FaceBoneId.EyeR].X += move.x;
            pose[FaceBoneId.EyeL].Y += move.y; pose[FaceBoneId.EyeR].Y += move.y;
        }
        Transform _lastTarget;

        // After smoothing, so that a blink stays quick.
        public float Blink(FacePose pose, float now)
        {
            if (now >= _nextBlink)
            {
                _blinkStart = now;
                _nextBlink = now + (UnityEngine.Random.value < .12f ? .3f : UnityEngine.Random.Range(2.2f, 5.5f));
            }
            float t = (now - _blinkStart) / .19f;
            if (t < 0f || t >= 1f) return 0f;
            float amount = t < .32f ? t / .32f : t < .55f ? 1f : (1f - t) / .45f;
            pose.CloseEye(false, amount); pose.CloseEye(true, amount);
            return amount;
        }

        // Opens the mouth with the voice of this player.
        public bool Talk(FacePose pose, VRRig rig, float now, float dt)
        {
            if (_speaker == null && rig != null && now >= _nextSpeakerSearch)
            {
                _nextSpeakerSearch = now + 2f;
                _speaker = rig.GetComponentInChildren<GorillaSpeakerLoudness>();
            }
            float voice = _speaker != null && _speaker.IsSpeaking ? _speaker.LoudnessNormalized : 0f;
            _peak = Mathf.Max(_peak - dt * .04f, voice, .2f);
            float goal = Mathf.Clamp01(voice / _peak);
            _level = Mathf.Lerp(_level, goal, 1f - Mathf.Exp(-dt * (goal > _level ? 38f : 15f)));
            if (now >= _shapeUntil)
            {
                int shape = _level < .1f ? 0 : _level < .32f ? 1 : _level < .7f ? 6 : 5;
                if (shape != _talkShape) { _talkShape = shape; _shapeUntil = now + .07f; }
            }
            if (_talkShape == 0) return false;
            pose.MouthShape = _talkShape;
            ref FaceBone mouth = ref pose[FaceBoneId.Mouth];
            if (_talkShape > 1) { mouth.Y += .01f; mouth.ScaleY *= .85f + .25f * _level; }
            return true;
        }
    }

    // Picks the expression, draws the face, and shares it with other UltimateMenu players.
    public sealed class GorillaFaceTracking : MonoBehaviour
    {
        const string Title = "FaceTracking.Title";
        const int Cell = FaceRig.Size, Tiles = 4;
        const string ModePref = "MUM_FaceMode";
        // Live: the face lives alone. Track: only the real face of the player. Mix: the real face, and alive for what the tracking does not see.
        enum FaceMode { Live, Track, Mix }
        FaceMode _mode;
        bool Tracks => _mode != FaceMode.Live;
        readonly Color32[] _pixels = new Color32[Cell * Cell];
        readonly FacePose _goal = new FacePose(), _shown = new FacePose(), _drawn = new FacePose(), _last = new FacePose();
        readonly FaceLife _life = new FaceLife();
        Texture2D _cell, _atlas;
        MeshRenderer _face;
        Material _preview, _previous;
        int _textureSlot, _animatedFrame = -1;
        bool _drawnOnce, _rigTried, _registered;
        readonly FaceSignals _real = new FaceSignals();
        float _nextPaint;
        // What the page shows.
        float _closedL, _closedR, _mouthOpen;
        Vector2 _gazeShown;
        string _looksAt = "";
        bool Enabled => MenuUI.Instance != null && MenuUI.Instance.IsModEnabled(Title);

        void Awake()
        {
            // Before 1.9.18 the eyes and the mouth had their own switch.
            bool tracked = MenuPrefs.GetInt("MUM_LiveFaceEyes") != 0 || MenuPrefs.GetInt("MUM_LiveFaceMouth") != 0;
            _mode = (FaceMode)Mathf.Clamp(MenuPrefs.GetInt(ModePref, (int)(tracked ? FaceMode.Mix : FaceMode.Live)), 0, 2);
        }

        void LateUpdate()
        {
            if (!_registered && MenuUI.Instance != null)
            {
                MenuUI.Instance.RegisterPage(Title, DrawPage, MenuCategory.Tracking);
                _registered = true;
            }
            if (!Enabled || !LoadRig())
            {
                _real.Stop();
                UpdateFaceNetwork(false);
                Restore();
                return;
            }
            if (Tracks) _real.Poll(Time.realtimeSinceStartup); else _real.Stop();
            Animate();
            UpdateFaceNetwork(true);
            if (GorillaFaces.Instance == null || !GorillaFaces.Instance.TryGetFaceSurface(out var face, out var original))
            { Restore(); return; }
            if (_face != face || _preview == null)
            {
                Restore();
                _face = face;
                _preview = new Material(original) { name = "UltimateMenu · Pixel Face" };
                if (_preview.HasProperty("_MouthMap")) _textureSlot = Shader.PropertyToID("_MouthMap");
                else if (_preview.HasProperty("_BaseMap")) _textureSlot = Shader.PropertyToID("_BaseMap");
                else if (_preview.HasProperty("_MainTex")) _textureSlot = Shader.PropertyToID("_MainTex");
                else { Restore(); return; }
                _preview.SetTexture(_textureSlot, _atlas);
            }
            if (!UsesTrackingTexture(_face.sharedMaterial))
            {
                _previous = _face.sharedMaterial;
                _face.sharedMaterial = _preview;
            }
        }

        // The real face of the player, then what moves by itself.
        void Animate()
        {
            if (_animatedFrame == Time.frameCount) return;
            _animatedFrame = Time.frameCount;
            float now = Time.unscaledTime, dt = Mathf.Min(Time.unscaledDeltaTime, .1f);
            _goal.Clear();
            bool gaze = Tracks && _real.Gaze, lids = Tracks && _real.Lids, mouth = Tracks && _real.Mouth, live = _mode != FaceMode.Track;
            if (gaze || lids) TrackEyes(_goal);
            if (mouth) TrackMouth(_goal);
            var rig = VRRig.LocalRig;
            if (live && !gaze) _life.Look(_goal, rig, RigParts.Head(rig), now, dt);
            if (live && !mouth) _life.Talk(_goal, rig, now, dt);
            _goal.KeepMouth();
            _shown.Approach(_goal, 1f - Mathf.Exp(-dt * 26f));
            _drawn.CopyFrom(_shown);
            _closedL = lids ? Weight("EyesClosedL") : 0f; _closedR = lids ? Weight("EyesClosedR") : 0f;
            if (lids) { _drawn.CloseEye(false, _closedR); _drawn.CloseEye(true, _closedL); }
            else if (live) _closedL = _closedR = _life.Blink(_drawn, now);
            _mouthOpen = mouth ? Weight("JawDrop") : live ? _life.Voice : 0f;
            _gazeShown = new Vector2((_shown[FaceBoneId.EyeL].X + _shown[FaceBoneId.EyeR].X) / .034f, (_shown[FaceBoneId.EyeL].Y + _shown[FaceBoneId.EyeR].Y) / .026f);
            _looksAt = gaze ? I18n.T("FaceRig.AtYou") : !live || _life.Target == null ? I18n.T("FaceRig.AtNobody") : _life.Person == null ? I18n.T("FaceRig.AtCamera") : NameOf(_life.Person);
            if (_drawnOnce && (now < _nextPaint || _drawn.Same(_last))) return;
            _drawnOnce = true;
            _nextPaint = now + .018f;
            _last.CopyFrom(_drawn);
            if (_cell == null) { _cell = NewCell(); _atlas = NewAtlas(); }
            Paint(_drawn, _cell, _atlas);
        }

        static string NameOf(VRRig rig)
        {
            string name = rig.Creator != null ? rig.Creator.NickName : null;
            return string.IsNullOrEmpty(name) ? I18n.T("FaceRig.AtSomeone") : name;
        }

        static Texture2D NewCell() => new Texture2D(Cell, Cell, TextureFormat.RGBA32, false)
        { name = "UltimateMenu Face", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };

        // The game shows one tile out of 16 and changes it with the voice: all the tiles are the same face.
        static Texture2D NewAtlas()
        {
            var atlas = new Texture2D(Cell * Tiles, Cell * Tiles, TextureFormat.RGBA32, false)
            { name = "UltimateMenu Face Atlas", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            atlas.Apply(false, true);
            return atlas;
        }

        void Paint(FacePose pose, Texture2D cell, Texture2D atlas)
        {
            FaceRig.Render(pose, _pixels);
            cell.SetPixels32(_pixels);
            cell.Apply(false, false);
            if (atlas == null) return;
            for (int y = 0; y < Tiles; y++) for (int x = 0; x < Tiles; x++)
                Graphics.CopyTexture(cell, 0, 0, 0, 0, Cell, Cell, atlas, 0, 0, x * Cell, y * Cell);
        }

        bool LoadRig()
        {
            if (_rigTried) return FaceRig.Ready;
            _rigTried = true;
            FaceRig.Load(LoadPixels("RigSkin", 128, 128), LoadPixels("RigLids", 128, 128),
                LoadPixels("Pupils", 128, 128), LoadPixels("RigMouths", 128 * FaceRig.MouthShapes, 128));
            return FaceRig.Ready;
        }

        static Color32[] LoadPixels(string asset, int width, int height)
        {
            Texture2D sheet = null;
            try
            {
                using var resource = typeof(GorillaFaceTracking).Assembly.GetManifestResourceStream("UltimateMenu.Assets.GorillaFaceTracking." + asset + ".png");
                if (resource == null) return null;
                using var bytes = new System.IO.MemoryStream();
                resource.CopyTo(bytes);
                sheet = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!sheet.LoadImage(bytes.ToArray()) || sheet.width != width || sheet.height != height) return null;
                return sheet.GetPixels32();
            }
            catch (Exception e) { Log.Err(asset, e); return null; }
            finally { if (sheet != null) Destroy(sheet); }
        }

        // Reading Renderer.material can clone the tracking material. Recognize copies
        // by the owned texture so a copy is never saved as the player's previous face.
        bool UsesTrackingTexture(Material material) => _preview != null && material != null
            && material.HasProperty(_textureSlot) && material.GetTexture(_textureSlot) == _atlas;

        void Restore()
        {
            if (_face != null && UsesTrackingTexture(_face.sharedMaterial))
                _face.sharedMaterial = _previous;
            if (_preview != null) Destroy(_preview);
            _face = null; _previous = _preview = null;
        }
        void OnDisable()
        {
            _real.Stop();
            StopFaceNetwork();
            Restore();
        }
        void OnDestroy()
        {
            _real.Stop();
            Restore();
            foreach (var texture in new[] { _cell, _atlas }) if (texture != null) Destroy(texture);
        }

        // ---------- menu ----------
        // The part of the picture that is on the face of the gorilla.
        static readonly Rect FaceArea = new Rect(9f / Cell, 1f / Cell, 43f / Cell, 45f / Cell);
        string[] _modeNames;
        Lang _modeNamesLang;

        // The face is only shown: it moves by itself or with the player, never by hand.
        void DrawPage(MenuUI ui)
        {
            ui.Section(I18n.T("FaceTracking.Preview"));
            ui.BeginCard();
            if (!LoadRig())
            {
                ui.Label(I18n.T("Face.RigNotFound"), Theme.Dim, 9);
                ui.EndCard();
                return;
            }
            Animate();
            ui.DrawFacePicture(_cell, FaceArea);
            ui.Space(6);
            ui.FaceInfo(I18n.T("FaceRig.CloseL"), _closedL, false);
            ui.FaceInfo(I18n.T("FaceRig.CloseR"), _closedR, false);
            ui.FaceInfo(I18n.T("FaceRig.LookX"), _gazeShown.x, true);
            ui.FaceInfo(I18n.T("FaceRig.LookY"), _gazeShown.y, true);
            ui.FaceInfo(I18n.T("FaceRig.MouthOpen"), _mouthOpen, false);
            ui.FaceInfo(I18n.T("FaceRig.LooksAt"), _looksAt);
            ui.Label(I18n.T(!Enabled ? "FaceTracking.Enable" : _preview != null ? "FaceTracking.Ready" : "Face.RigNotFound"), Theme.Dim, 9);
            ui.EndCard();

            ui.Section(I18n.T("FaceRig.Mode"));
            ui.BeginCard();
            if (_modeNames == null || _modeNamesLang != I18n.Current)
            { _modeNamesLang = I18n.Current; _modeNames = new[] { I18n.T("FaceRig.ModeLive"), I18n.T("FaceRig.ModeTrack"), I18n.T("FaceRig.ModeMix") }; }
            int mode = ui.ModePicker(_modeNames, (int)_mode, 3);
            if (mode != (int)_mode) ui.Later(() => SetMode((FaceMode)mode)); // some rows appear or go away: done before the next drawing
            ui.Label(I18n.T(_mode == FaceMode.Live ? "FaceRig.ModeLiveInfo" : _mode == FaceMode.Track ? "FaceRig.ModeTrackInfo" : "FaceRig.ModeMixInfo"), Theme.Text, 9);
            if (Tracks)
            {
                ui.Separator();
                ui.Label(I18n.T(!Enabled ? "FaceTracking.Enable" : _real.Busy ? "FaceTracking.OscBusy" : _real.Eyes && _real.Mouth ? "FaceRig.TrackBoth"
                    : _real.Eyes ? "FaceRig.TrackEyes" : _real.Mouth ? "FaceRig.TrackMouth" : "FaceRig.TrackNone"), Theme.Text, 9);
            }
            ui.EndCard();
        }

        void SetMode(FaceMode mode)
        {
            _mode = mode;
            MenuPrefs.SetInt(ModePref, (int)mode);
            MenuPrefs.Save();
        }

        // ---------- the real face, from SteamVR ----------
        float Weight(string key) => _real.Weight(key);

        // The real eyes move the eye bones, the real eyebrows and cheeks move the eyelids: this face has no eyebrows.
        void TrackEyes(FacePose pose)
        {
            bool gaze = _real.Gaze;
            for (int i = 0; i < 2; i++)
            {
                bool left = i == 1;
                string side = left ? "L" : "R";
                ref FaceBone eye = ref pose[left ? FaceBoneId.EyeL : FaceBoneId.EyeR];
                ref FaceBone up = ref pose.Lid(left, true);
                ref FaceBone low = ref pose.Lid(left, false);
                if (gaze) { eye.X = -_real.LookX * .016f; eye.Y = _real.LookY * .013f; }
                float frown = Weight("BrowLowerer" + side), worry = Weight("InnerBrowRaiser" + side);
                float wide = Mathf.Max(Weight("UpperLidRaiser" + side), Weight("OuterBrowRaiser" + side) * .6f);
                float squint = Mathf.Max(Weight("LidTightener" + side), Weight("CheekRaiser" + side) * .7f);
                up.Rot += (left ? 1f : -1f) * (.42f * frown - .36f * worry);
                up.Y -= .013f * frown + .009f * worry;
                low.Y += .014f * squint;
                float size = 1f - .28f * wide;
                eye.ScaleX *= size; eye.ScaleY *= size;
            }
        }

        void TrackMouth(FacePose pose)
        {
            float jaw = Weight("JawDrop"), smileL = Weight("LipCornerPullerL"), smileR = Weight("LipCornerPullerR");
            float downL = Weight("LipCornerDepressorL"), downR = Weight("LipCornerDepressorR");
            float smile = (smileL + smileR) * .5f, frown = (downL + downR) * .5f;
            float round = Mathf.Max((Weight("LipPuckerL") + Weight("LipPuckerR")) * .5f, (Weight("LipFunnelerLT") + Weight("LipFunnelerRT")) * .5f);
            float wide = (Weight("LipStretcherL") + Weight("LipStretcherR")) * .5f;
            int shape;
            if (round > .35f) shape = jaw > .3f ? 6 : 9;
            else if (frown > .4f && jaw < .2f) shape = 8;
            else if (Weight("TongueOut") > .35f && jaw > .12f) shape = 4;
            else if (smile > .28f) shape = jaw > .4f ? 4 : jaw > .14f ? 2 : smile > .7f ? 3 : 0;
            else if (jaw > .6f) shape = wide > .35f ? 5 : 7;
            else shape = jaw > .16f ? 6 : jaw > .06f ? 1 : 0;
            pose.MouthShape = shape;
            // An open smile is already drawn with raised corners: lifting them again would squash the picture.
            float lift = shape >= 2 && shape <= 5 ? .004f : .014f, drop = shape == 8 ? .003f : .012f;
            pose[FaceBoneId.CornerL].Y += lift * smileL - drop * downL;
            pose[FaceBoneId.CornerR].Y += lift * smileR - drop * downR;
            ref FaceBone mouth = ref pose[FaceBoneId.Mouth];
            float side = Weight("MouthLeft") - Weight("MouthRight") + Weight("JawSidewaysLeft") - Weight("JawSidewaysRight");
            mouth.X += FaceRig.MouthSide * Mathf.Clamp(side, -1f, 1f);
            mouth.ScaleX *= 1f + .1f * wide;
            if (shape >= 4 && shape <= 7) { mouth.Y += .01f; mouth.ScaleY *= .88f + .22f * jaw; }
        }

        // ---------- multiplayer ----------
        // Blinks and the voice are not sent: each PC plays them itself, with the voice it hears.
        internal const string FacePoseKey = "UltimateMenu.Face2";
        const int PacketSize = 32;
        const byte AliveFlag = 1, VoiceFlag = 2, BlinkFlag = 4, LookFlag = 8; // alive: looks and blinks
        readonly Dictionary<int, RemoteFace> _remoteFaces = new Dictionary<int, RemoteFace>();
        readonly HashSet<int> _visibleFaces = new HashSet<int>();
        readonly List<int> _removedFaces = new List<int>();
        Room _faceRoom;
        float _nextFaceNetwork, _faceHeartbeat;
        byte _faceSequence;
        byte[] _publishedFace;
        readonly FacePose _sent = new FacePose();

        sealed class RemoteFace
        {
            public VRRig Rig;
            public MeshRenderer Renderer;
            public Material Original, Overlay;
            public Texture2D Cell, Atlas;
            public int Slot;
            public byte[] Packet;
            public float LastSeen, NextPaint, LastPaint;
            public bool Painted;
            public readonly FacePose Received = new FacePose(), Goal = new FacePose(), Shown = new FacePose(), Drawn = new FacePose(), Last = new FacePose();
            public readonly FaceLife Life = new FaceLife();
        }

        // Every bone fits in one byte per value. 127 is the middle, so a bone at rest arrives exactly at rest.
        static byte Pack(float value, float far) => (byte)Mathf.Clamp(Mathf.RoundToInt(value / far * 127f) + 127, 0, 254);
        static float Unpack(byte value, float far) => (value - 127) / 127f * far;

        static readonly FaceBoneId[] SentEyes = { FaceBoneId.EyeR, FaceBoneId.EyeL, FaceBoneId.Mouth };
        static readonly FaceBoneId[] SentLids = { FaceBoneId.UpperLidR, FaceBoneId.UpperLidL, FaceBoneId.LowerLidR, FaceBoneId.LowerLidL };

        static byte[] Pack(FacePose p, byte flags)
        {
            var data = new byte[PacketSize];
            int i = 1;
            data[i++] = flags; data[i++] = (byte)p.MouthShape;
            foreach (var id in SentEyes)
            {
                FaceBone b = p[id];
                data[i++] = Pack(b.X, .06f); data[i++] = Pack(b.Y, .06f); data[i++] = Pack(b.Rot, 1.6f);
                data[i++] = Pack(b.ScaleX - 1f, 1f); data[i++] = Pack(b.ScaleY - 1f, 1f);
            }
            foreach (var id in SentLids) { FaceBone b = p[id]; data[i++] = Pack(b.X, .03f); data[i++] = Pack(b.Y, .07f); data[i++] = Pack(b.Rot, 1.6f); }
            data[i++] = Pack(p[FaceBoneId.CornerL].Y, .04f); data[i] = Pack(p[FaceBoneId.CornerR].Y, .04f);
            return data;
        }

        static void Unpack(byte[] data, FacePose p)
        {
            p.Clear();
            int i = 2;
            p.MouthShape = data[i++];
            foreach (var id in SentEyes)
                p[id] = new FaceBone { X = Unpack(data[i++], .06f), Y = Unpack(data[i++], .06f), Rot = Unpack(data[i++], 1.6f), ScaleX = 1f + Unpack(data[i++], 1f), ScaleY = 1f + Unpack(data[i++], 1f) };
            foreach (var id in SentLids)
                p[id] = new FaceBone { X = Unpack(data[i++], .03f), Y = Unpack(data[i++], .07f), Rot = Unpack(data[i++], 1.6f), ScaleX = 1f, ScaleY = 1f };
            p[FaceBoneId.CornerL].Y = Unpack(data[i++], .04f); p[FaceBoneId.CornerR].Y = Unpack(data[i], .04f);
        }

        static bool ValidFacePose(byte[] p)
        {
            if (p == null || p.Length != PacketSize || p[2] >= FaceRig.MouthShapes) return false;
            for (int i = 3; i < PacketSize; i++) if (p[i] > 254) return false;
            return true;
        }

        static bool SameFacePose(byte[] first, byte[] second)
        {
            if (second == null) return false;
            for (int i = 1; i < PacketSize; i++) if (first[i] != second[i]) return false;
            return true;
        }

        void UpdateFaceNetwork(bool publish)
        {
            if (!GorillaNetwork.SharingEnabled || !PhotonNetwork.InRoom || PhotonNetwork.LocalPlayer == null)
            {
                StopFaceNetwork();
                return;
            }
            if (_faceRoom != PhotonNetwork.CurrentRoom)
            {
                ClearRemoteFaces();
                _faceRoom = PhotonNetwork.CurrentRoom;
                _publishedFace = null;
                _nextFaceNetwork = 0f;
            }
            if (!publish) ClearPublishedFace();
            float now = Time.unscaledTime;
            if (now >= _nextFaceNetwork)
            {
                _nextFaceNetwork = now + .12f;
                if (publish) Publish(now);
                if (LoadRig()) RefreshRemoteFaces(now);
            }
            if (_remoteFaces.Count > 0) AnimateRemoteFaces(now);
        }

        void Publish(float now)
        {
            // Without tracking, nothing moves here: each PC plays the living face itself.
            bool gaze = Tracks && _real.Gaze, lids = Tracks && _real.Lids, mouth = Tracks && _real.Mouth, live = _mode != FaceMode.Track;
            _sent.Clear();
            if (gaze || lids) TrackEyes(_sent);
            if (lids) { _sent.CloseR = Weight("EyesClosedR"); _sent.CloseL = Weight("EyesClosedL"); }
            _sent.Shut();
            if (mouth) TrackMouth(_sent);
            _sent.KeepMouth();
            int alone = !live ? 0 : (gaze ? lids ? 0 : BlinkFlag : lids ? LookFlag : AliveFlag) | (mouth ? 0 : VoiceFlag);
            byte[] pose = Pack(_sent, (byte)alone);
            if (SameFacePose(pose, _publishedFace) && now < _faceHeartbeat) return;
            pose[0] = ++_faceSequence;
            if (!PhotonNetwork.LocalPlayer.SetCustomProperties(new Hashtable { [FacePoseKey] = pose })) return;
            _publishedFace = pose;
            _faceHeartbeat = now + 1f;
        }

        void RefreshRemoteFaces(float now)
        {
            _visibleFaces.Clear();
            foreach (var rig in VRRigCache.ActiveRigs)
            {
                if (rig == null || rig.Creator == null) continue;
                int actor = rig.Creator.ActorNumber;
                if (actor == PhotonNetwork.LocalPlayer.ActorNumber || string.IsNullOrEmpty(GorillaNetwork.VersionFor(actor))) continue;
                var player = _faceRoom.GetPlayer(actor);
                if (player == null || !(player.CustomProperties[FacePoseKey] is byte[] packet) || !ValidFacePose(packet)) continue;
                if (!_remoteFaces.TryGetValue(actor, out var remote))
                {
                    var renderer = FaceOf(rig);
                    if (renderer == null || renderer.sharedMaterial == null) continue;
                    var original = renderer.sharedMaterial;
                    int slot = original.HasProperty("_MouthMap") ? Shader.PropertyToID("_MouthMap")
                        : original.HasProperty("_BaseMap") ? Shader.PropertyToID("_BaseMap")
                        : original.HasProperty("_MainTex") ? Shader.PropertyToID("_MainTex") : -1;
                    if (slot == -1) continue;
                    remote = new RemoteFace { Rig = rig, Renderer = renderer, Original = original, Overlay = new Material(original), Cell = NewCell(), Atlas = NewAtlas(), Slot = slot };
                    remote.Overlay.SetTexture(slot, remote.Atlas);
                    _remoteFaces.Add(actor, remote);
                }
                if (remote.Renderer == null || !remote.Renderer.transform.IsChildOf(rig.transform)) continue;
                if (remote.Packet == null || packet[0] != remote.Packet[0] || !SameFacePose(packet, remote.Packet)) remote.LastSeen = now;
                if (!SameFacePose(packet, remote.Packet)) Unpack(packet, remote.Received);
                remote.Packet = packet;
                _visibleFaces.Add(actor);
                if (now - remote.LastSeen > 2.5f)
                {
                    if (Shows(remote)) remote.Renderer.sharedMaterial = remote.Original;
                    continue;
                }
                if (remote.Painted && !Shows(remote))
                {
                    remote.Original = remote.Renderer.sharedMaterial;
                    remote.Renderer.sharedMaterial = remote.Overlay;
                }
            }
            _removedFaces.Clear();
            foreach (var pair in _remoteFaces)
                if (!_visibleFaces.Contains(pair.Key)) _removedFaces.Add(pair.Key);
            foreach (int actor in _removedFaces)
            {
                ReleaseRemoteFace(_remoteFaces[actor]);
                _remoteFaces.Remove(actor);
            }
        }

        // The game copies the material when it moves the mouth: look at the picture, not at the material.
        static bool Shows(RemoteFace remote)
        {
            var material = remote.Renderer.sharedMaterial;
            return material != null && material.HasProperty(remote.Slot) && material.GetTexture(remote.Slot) == remote.Atlas;
        }

        static MeshRenderer FaceOf(VRRig rig)
        {
            var known = rig.transform.Find("rig/head/gorillaface");
            var renderer = known != null ? known.GetComponent<MeshRenderer>() : null;
            if (renderer != null) return renderer;
            foreach (var candidate in rig.GetComponentsInChildren<MeshRenderer>(true))
                if (string.Equals(candidate.name, "gorillaface", StringComparison.OrdinalIgnoreCase)) return candidate;
            return null;
        }

        // Close faces move about 30 times per second, the others slowly. One face at most is drawn per frame.
        void AnimateRemoteFaces(float now)
        {
            RemoteFace next = null;
            foreach (var remote in _remoteFaces.Values)
                if (remote.Renderer != null && now >= remote.NextPaint && (next == null || remote.NextPaint < next.NextPaint)) next = remote;
            if (next == null) return;
            var view = Camera.main;
            float distance = view != null ? Vector3.Distance(view.transform.position, next.Renderer.transform.position) : 0f;
            bool seen = next.Renderer.isVisible;
            next.NextPaint = now + (!seen || distance > 25f ? .5f : distance > 9f ? .1f : .033f);
            float dt = Mathf.Clamp(now - next.LastPaint, .001f, .25f);
            next.LastPaint = now;
            byte flags = next.Packet[1];
            next.Goal.CopyFrom(next.Received);
            if ((flags & (AliveFlag | LookFlag)) != 0) next.Life.Look(next.Goal, next.Rig, RigParts.Head(next.Rig), now, dt);
            if ((flags & VoiceFlag) != 0) next.Life.Talk(next.Goal, next.Rig, now, dt);
            next.Goal.KeepMouth();
            next.Shown.Approach(next.Goal, 1f - Mathf.Exp(-dt * 20f));
            next.Drawn.CopyFrom(next.Shown);
            if ((flags & (AliveFlag | BlinkFlag)) != 0) next.Life.Blink(next.Drawn, now);
            if (next.Painted && next.Drawn.Same(next.Last)) return;
            next.Painted = true;
            next.Last.CopyFrom(next.Drawn);
            Paint(next.Drawn, next.Cell, next.Atlas);
        }

        void ReleaseRemoteFace(RemoteFace remote)
        {
            if (remote.Renderer != null && Shows(remote))
                remote.Renderer.sharedMaterial = remote.Original;
            Destroy(remote.Overlay);
            Destroy(remote.Cell);
            Destroy(remote.Atlas);
        }

        void ClearRemoteFaces()
        {
            foreach (var remote in _remoteFaces.Values) ReleaseRemoteFace(remote);
            _remoteFaces.Clear();
        }

        void ClearPublishedFace()
        {
            if (_publishedFace != null && _faceRoom == PhotonNetwork.CurrentRoom && PhotonNetwork.InRoom)
                PhotonNetwork.LocalPlayer?.SetCustomProperties(new Hashtable { [FacePoseKey] = null });
            _publishedFace = null;
        }

        void StopFaceNetwork()
        {
            ClearPublishedFace();
            ClearRemoteFaces();
            _faceRoom = null;
        }
    }

    // Face preview and its controls in the menu page.
    public partial class MenuUI
    {
        // The face, only to look at.
        internal void DrawFacePicture(Texture2D face, Rect area)
        {
            float height = 250f * UI.Scale, width = height * area.width / area.height;
            Rect row = GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none, GUILayout.ExpandWidth(true), GUILayout.Height(height));
            if (Event.current.type == EventType.Repaint && face != null)
                GUI.DrawTextureWithTexCoords(new Rect(row.center.x - width * .5f, row.y, width, height), face, area, false);
        }

        // One line that moves by itself: a name, a bar and a number. From the middle: the bar goes to the left or to the right.
        internal void FaceInfo(string label, float value, bool middle)
        {
            value = Mathf.Clamp(value, middle ? -1f : 0f, 1f);
            Rect bar = FaceInfoRow(label, Mathf.RoundToInt(value * 100f) + "%", true);
            if (Event.current.type != EventType.Repaint) return;
            int round = Mathf.Max(1, Mathf.RoundToInt(bar.height * .5f));
            UI.DrawRounded(bar, new Color(0f, 0f, 0f, .35f), round);
            float from = middle ? bar.center.x + Mathf.Min(0f, value) * bar.width * .5f : bar.x, wide = Mathf.Abs(value) * bar.width * (middle ? .5f : 1f);
            if (wide >= 1f) UI.DrawRounded(new Rect(from, bar.y, Mathf.Max(wide, bar.height), bar.height), Theme.Accent, round);
        }

        internal void FaceInfo(string label, string value) => FaceInfoRow(label, value, false);

        // Returns the place of the bar.
        Rect FaceInfoRow(string label, string value, bool bar)
        {
            var left = UI.Sty(Theme.Text, 10, false, TextAnchor.MiddleLeft);
            var right = UI.Sty(Theme.Text, 10, false, TextAnchor.MiddleRight);
            right.wordWrap = false; right.clipping = TextClipping.Clip;
            float high = Mathf.Max(24f * UI.Scale, left.lineHeight + 4f * UI.Scale), number = 54f * UI.Scale;
            Rect row = GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none, GUILayout.ExpandWidth(true), GUILayout.Height(high));
            float column = Mathf.Min(LabelColumn(label, left), row.width * .5f), thick = 7f * UI.Scale;
            DrawSingleLineLabel(new Rect(row.x, row.y, column, high), label, left);
            GUI.Label(bar ? new Rect(row.xMax - number, row.y, number, high) : new Rect(row.x + column, row.y, row.width - column, high), value, right);
            return new Rect(row.x + column + 8f * UI.Scale, row.center.y - thick * .5f, Mathf.Max(20f, row.width - column - number - 16f * UI.Scale), thick);
        }
    }
}
#endregion

#region FaceRig
namespace UltimateMenu
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;

    // Draws the pixel face with the bones and formulas of the Blender rig.
    internal struct FaceBone
    {
        public float X, Y, Rot, ScaleX, ScaleY;
        public static FaceBone Rest => new FaceBone { ScaleX = 1f, ScaleY = 1f };
    }

    // The bones of the face.
    internal enum FaceBoneId
    {
        Eyes, EyeR, EyeL, UpperLids, UpperLidR, UpperLidL, LowerLids, LowerLidR, LowerLidL,
        Mouth, CornerL, CornerR
    }

    // Where every bone of the face is right now.
    internal sealed class FacePose
    {
        public const int BoneCount = 12;
        public readonly FaceBone[] Bones = new FaceBone[BoneCount];
        public int MouthShape;
        // How much each eye is closed by hand, from 0 (open) to 1 (closed). The eye keeps moving behind the lid.
        public float CloseR, CloseL;
        public FacePose() { Clear(); }
        public ref FaceBone this[FaceBoneId id] => ref Bones[(int)id];
        public void Clear()
        {
            for (int i = 0; i < BoneCount; i++) Bones[i] = FaceBone.Rest;
            MouthShape = 0;
            CloseR = CloseL = 0f;
        }
        public void CopyFrom(FacePose other)
        {
            Array.Copy(other.Bones, Bones, BoneCount);
            MouthShape = other.MouthShape;
            CloseR = other.CloseR; CloseL = other.CloseL;
        }

        public bool Same(FacePose other)
        {
            if (MouthShape != other.MouthShape || CloseR != other.CloseR || CloseL != other.CloseL) return false;
            for (int i = 0; i < BoneCount; i++)
            {
                FaceBone a = Bones[i], b = other.Bones[i];
                if (a.X != b.X || a.Y != b.Y || a.Rot != b.Rot || a.ScaleX != b.ScaleX || a.ScaleY != b.ScaleY) return false;
            }
            return true;
        }

        public ref FaceBone Lid(bool left, bool upper) => ref this[upper
            ? left ? FaceBoneId.UpperLidL : FaceBoneId.UpperLidR
            : left ? FaceBoneId.LowerLidL : FaceBoneId.LowerLidR];

        // Closes one eye, from its current opening (0) to a flat line (1). Only on a folded pose.
        public void CloseEye(bool left, float amount)
        {
            if (amount <= 0f) return;
            if (amount > 1f) amount = 1f;
            ref FaceBone up = ref Lid(left, true);
            ref FaceBone low = ref Lid(left, false);
            up.Y += (FaceRig.ClosedUpper - up.Y) * amount; up.Rot += (0f - up.Rot) * amount;
            low.Y += (FaceRig.ClosedLower - low.Y) * amount; low.Rot += (0f - low.Rot) * amount;
        }

        // Gives the eyes closed by hand to the eyelids. Only on a folded pose.
        public void Shut()
        {
            CloseEye(false, CloseR); CloseEye(true, CloseL);
            CloseR = CloseL = 0f;
        }

        // The mouth only moves and stretches a little, whatever moves it.
        public void KeepMouth()
        {
            ref FaceBone mouth = ref this[FaceBoneId.Mouth];
            mouth.X = Math.Clamp(mouth.X, -FaceRig.MouthSide, FaceRig.MouthSide);
            mouth.Y = Math.Clamp(mouth.Y, -FaceRig.MouthLift, FaceRig.MouthLift);
            mouth.ScaleX = Math.Clamp(mouth.ScaleX, 1f - FaceRig.MouthStretch, 1f + FaceRig.MouthStretch);
            mouth.ScaleY = Math.Clamp(mouth.ScaleY, 1f - FaceRig.MouthStretch, 1f + FaceRig.MouthStretch);
        }

        // Moves toward another pose. Returns false once it is there.
        public bool Approach(FacePose goal, float part)
        {
            bool moved = MouthShape != goal.MouthShape;
            MouthShape = goal.MouthShape;
            for (int i = 0; i < BoneCount; i++)
            {
                ref FaceBone b = ref Bones[i];
                FaceBone g = goal.Bones[i];
                moved |= Step(ref b.X, g.X, part, .0002f) | Step(ref b.Y, g.Y, part, .0002f) | Step(ref b.Rot, g.Rot, part, .004f)
                    | Step(ref b.ScaleX, g.ScaleX, part, .004f) | Step(ref b.ScaleY, g.ScaleY, part, .004f);
            }
            return moved;
        }

        static bool Step(ref float value, float goal, float part, float near)
        {
            if (value == goal) return false;
            float left = goal - value;
            value = Math.Abs(left) <= near ? goal : value + left * part;
            return true;
        }
    }

    // Turns a pose into the pixels of the face.
    internal static class FaceRig
    {
        public const int Size = 64, MouthShapes = 10;
        // 20 out of 100 of what the bone of the rig can do.
        public const float MouthSide = .005f, MouthLift = .01f, MouthStretch = .15f;
        internal const float ClosedUpper = -.0436f, ClosedLower = .0162f;
        const int Texels = 128;
        static readonly float[] ToLinear = new float[256];
        static readonly byte[] ToSrgb = new byte[4097];
        static float[] _skin, _lids;           // 64 x 64, rgb linear + alpha
        static float[] _eyesLinear, _mouthsLinear;
        static int _mouthWidth;
        static readonly float[] _sample = new float[4];
        static readonly int[] _faceFrom = new int[Size], _faceTo = new int[Size]; // inside of the black outline, per row

        static FaceRig()
        {
            for (int i = 0; i < 256; i++)
            {
                float c = i / 255f;
                ToLinear[i] = c <= .04045f ? c / 12.92f : (float)Math.Pow((c + .055f) / 1.055f, 2.4f);
            }
            for (int i = 0; i <= 4096; i++)
            {
                float c = i / 4096f;
                c = c <= .0031308f ? c * 12.92f : 1.055f * (float)Math.Pow(c, 1f / 2.4f) - .055f;
                ToSrgb[i] = (byte)Math.Min(255, (int)(c * 255f + .5f));
            }
        }

        public static bool Ready => _still != null;

        // All images are given bottom row first, like Texture2D.GetPixels32.
        public static void Load(Color32[] skin, Color32[] lids, Color32[] eyes, Color32[] mouths)
        {
            if (skin == null || lids == null || eyes == null || mouths == null
                || skin.Length != Texels * Texels || lids.Length != Texels * Texels || eyes.Length != Texels * Texels
                || mouths.Length != Texels * Texels * MouthShapes) return;
            _skin = Shrink(skin); _lids = Shrink(lids);
            FindOutline();
            _mouthWidth = Texels * MouthShapes;
            _eyesLinear = Premultiplied(eyes); _mouthsLinear = Premultiplied(mouths);
            SplitPixels();
        }

        // The face is shown on a 64 x 64 grid, one texel out of two of the source image.
        static float[] Shrink(Color32[] source)
        {
            var result = new float[Size * Size * 4];
            for (int y = 0; y < Size; y++) for (int x = 0; x < Size; x++)
            {
                Color32 c = source[(y * 2 + 1) * Texels + x * 2 + 1];
                int i = (y * Size + x) * 4;
                result[i] = ToLinear[c.r]; result[i + 1] = ToLinear[c.g]; result[i + 2] = ToLinear[c.b]; result[i + 3] = c.a / 255f;
            }
            return result;
        }

        // The mouth never shows on the black outline of the face: fill the face from the muzzle,
        // stop at the black pixels, and keep the first and last column of each row.
        static void FindOutline()
        {
            const float Dark = .021f; // 40 / 255
            for (int y = 0; y < Size; y++) { _faceFrom[y] = Size; _faceTo[y] = -1; }
            var seen = new bool[Size * Size];
            var open = new Stack<int>();
            open.Push(10 * Size + 30);
            while (open.Count > 0)
            {
                int i = open.Pop(), x = i % Size, y = i / Size;
                if (seen[i] || _lids[i * 4] < Dark) continue;
                seen[i] = true;
                _faceFrom[y] = Math.Min(_faceFrom[y], x); _faceTo[y] = Math.Max(_faceTo[y], x);
                if (x > 0) open.Push(i - 1);
                if (x < Size - 1) open.Push(i + 1);
                if (y > 0) open.Push(i - Size);
                if (y < Size - 1) open.Push(i + Size);
            }
        }

        static float[] Premultiplied(Color32[] source)
        {
            var result = new float[source.Length * 4];
            for (int i = 0; i < source.Length; i++)
            {
                float a = source[i].a / 255f;
                result[i * 4] = ToLinear[source[i].r] * a; result[i * 4 + 1] = ToLinear[source[i].g] * a;
                result[i * 4 + 2] = ToLinear[source[i].b] * a; result[i * 4 + 3] = a;
            }
            return result;
        }

        // Smooth (B-spline) texture reading, transparent outside of the image: the "Cubic" + "Clip" of Blender.
        static float Cubic(float[] pixels, int width, float u, float v)
        {
            float px = u * width - .5f, py = v * Texels - .5f;
            int ix = (int)Math.Floor(px), iy = (int)Math.Floor(py);
            _sample[0] = _sample[1] = _sample[2] = _sample[3] = 0f;
            if (ix < -2 || iy < -2 || ix > width || iy > Texels || u < 0f || u > 1f || v < 0f || v > 1f) return 0f;
            Weights(px - ix, _wx); Weights(py - iy, _wy);
            for (int j = 0; j < 4; j++)
            {
                int y = iy + j - 1;
                if (y < 0 || y >= Texels) continue;
                for (int i = 0; i < 4; i++)
                {
                    int x = ix + i - 1;
                    if (x < 0 || x >= width) continue;
                    int k = (y * width + x) * 4;
                    if (pixels[k + 3] == 0f) continue;
                    float w = _wy[j] * _wx[i];
                    _sample[0] += pixels[k] * w; _sample[1] += pixels[k + 1] * w; _sample[2] += pixels[k + 2] * w; _sample[3] += pixels[k + 3] * w;
                }
            }
            float a = _sample[3];
            if (a > 1e-6f) { _sample[0] /= a; _sample[1] /= a; _sample[2] /= a; }
            return a;
        }

        static readonly float[] _wx = new float[4], _wy = new float[4];
        static void Weights(float t, float[] w)
        {
            float s = 1f - t;
            w[0] = s * s * s / 6f;
            w[1] = (.5f * t - 1f) * t * t + 2f / 3f;
            w[2] = ((-.5f * t + .5f) * t + .5f) * t + 1f / 6f;
            w[3] = t * t * t / 6f;
        }

        struct Placement { public float X, Y, Cos, Sin, ScaleX, ScaleY; }

        static Placement Place(float x, float y, float rot, float scaleX, float scaleY) => new Placement
        {
            X = x, Y = y, Cos = (float)Math.Cos(rot), Sin = (float)Math.Sin(rot), ScaleX = scaleX, ScaleY = scaleY
        };

        static float Clamp(float v, float min, float max) => v < min ? min : v > max ? max : v;

        static float MapRange(float v, float fromMin, float fromMax, float toMin, float toMax) =>
            toMin + (toMax - toMin) * Clamp((v - fromMin) / (fromMax - fromMin), 0f, 1f);

        // The two eyes and lids follow the shared bones exactly like the constraints of the rig.
        static Placement Eye(FacePose p, bool left)
        {
            FaceBone all = p[FaceBoneId.Eyes], own = p[left ? FaceBoneId.EyeL : FaceBoneId.EyeR];
            float x = own.X + all.X + EyeTurn(all.Rot, left), y = own.Y + all.Y;
            return Place(x * 4f + (left ? .599f : .35f), y * 4f + .524f, own.Rot, own.ScaleX * all.ScaleX, own.ScaleY * all.ScaleY);
        }

        static Placement Lid(FacePose p, bool left, bool upper)
        {
            FaceBone all = p[upper ? FaceBoneId.UpperLids : FaceBoneId.LowerLids];
            FaceBone own = p[upper ? left ? FaceBoneId.UpperLidL : FaceBoneId.UpperLidR : left ? FaceBoneId.LowerLidL : FaceBoneId.LowerLidR];
            return Place((own.X + all.X) * 4f + (left ? .599f : .35f), (own.Y + all.Y + LidLift(all.Rot, left)) * 4f + (upper ? .644f : .423f),
                own.Rot + LidTilt(all.ScaleY, left, upper), 1f, 1f);
        }

        // What turning or stretching a shared bone does to each side.
        internal static float EyeTurn(float rot, bool left) => MapRange(rot, -1.5708f, 1.5708f, -.02f, .02f) * (left ? -1f : 1f);
        internal static float LidLift(float rot, bool left) => MapRange(rot, -.7854f, .7854f, .01f, -.01f) * (left ? -1f : 1f);
        internal static float LidTilt(float scale, bool left, bool upper) => scale == 1f ? 0f
            : MapRange(scale, .2f, 2f, -.5585f, .6981f) * (upper == left ? -1f : 1f);

        static Color32[] _still;       // everything that never moves
        static int[] _eyePixels, _mouthPixels;

        static void SplitPixels()
        {
            Prepare(new FacePose());
            var still = new Color32[Size * Size];
            var eyes = new List<int>(); var mouth = new List<int>();
            for (int i = 0; i < still.Length; i++)
            {
                int k = i * 4, x = i % Size, y = i / Size;
                EyePixel(still, i);
                bool inside = x >= _faceFrom[y] && x <= _faceTo[y], moving = _skin[k + 3] < 1f;
                for (int c = 0; c < 3 && inside && !moving; c++) moving = _skin[k + c] != _lids[k + c];
                if (moving) eyes.Add(i);
                else if (inside && y < 30) mouth.Add(i);
            }
            _still = still; _eyePixels = eyes.ToArray(); _mouthPixels = mouth.ToArray();
        }

        // Draws the pose in a 64 x 64 image, bottom row first.
        public static void Render(FacePose pose, Color32[] target)
        {
            if (!Ready) return;
            Prepare(pose);
            Array.Copy(_still, target, target.Length);
            foreach (int i in _eyePixels) EyePixel(target, i);
            foreach (int i in _mouthPixels)
            {
                float r = _skin[i * 4], g = _skin[i * 4 + 1], b = _skin[i * 4 + 2];
                if (Mouth(i % Size, i / Size, ref r, ref g, ref b)) target[i] = new Color32(Encode(r), Encode(g), Encode(b), 255);
            }
        }

        static Placement _eyeL, _eyeR, _upL, _upR, _lowL, _lowR, _mouth;
        static float _cornerL, _cornerR;
        static int _shape;

        static void Prepare(FacePose pose)
        {
            _eyeL = Eye(pose, true); _eyeR = Eye(pose, false);
            _upL = Lid(pose, true, true); _upR = Lid(pose, false, true);
            _lowL = Lid(pose, true, false); _lowR = Lid(pose, false, false);
            FaceBone m = pose[FaceBoneId.Mouth];
            _mouth = Place(m.X * 3.6f + .476f, m.Y * 3f + .134f, m.Rot, m.ScaleX, m.ScaleY);
            _cornerL = -pose[FaceBoneId.CornerL].Y * 550f; _cornerR = -pose[FaceBoneId.CornerR].Y * 550f;
            _shape = pose.MouthShape < 0 ? 0 : pose.MouthShape >= MouthShapes ? MouthShapes - 1 : pose.MouthShape;
        }

        static void EyePixel(Color32[] target, int index)
        {
            int x = index % Size, y = index / Size;
            float u = (float)x / Size + .007f, v = (float)y / Size + .007f;
            bool left = u > .5f;
            // Eyelids: how much of the closed skin covers the eye.
            Placement up = left ? _upL : _upR, low = left ? _lowL : _lowR;
            float dx = u - up.X, dy = v - up.Y;
            float upper = -dx * up.Sin + dy * up.Cos + .644f;
            dx = u - low.X; dy = v - low.Y;
            float lower = -dx * low.Sin + dy * low.Cos + .45f;
            if (left) { upper = Math.Max(upper, 0f); lower = Math.Max(lower, 0f); }
            else { upper = Math.Min(upper, 1f); lower = Math.Min(lower, 1f); }
            float cover = Math.Max(upper * 42.7154f - 27.81f, (1f - lower) * 42.6654f - 24.51f) + .29f;
            float lash = Clamp(cover * 2.415405f + 1.659996f, 0f, 1f);
            float closed = Clamp(cover, 0f, 1f);
            int k = index * 4;
            float alpha = _skin[k + 3] + (_lids[k + 3] - _skin[k + 3]) * closed;
            float r = 0f, g = 0f, b = 0f;
            if (alpha < 1f)
            {
                r = g = b = 1f;
                if (lash < 1f)
                {
                    Placement eye = left ? _eyeL : _eyeR;
                    dx = u - eye.X; dy = v - eye.Y;
                    float ex = Divide(dx * eye.Cos + dy * eye.Sin, eye.ScaleX) + (left ? .599f : .35f);
                    float ey = Divide(-dx * eye.Sin + dy * eye.Cos, eye.ScaleY) + .524f;
                    if (left) { ex = Math.Max(ex, .5f); ey = Math.Max(ey, 0f); }
                    else { ex = Math.Min(ex, .5f); ey = Math.Min(ey, 1f); }
                    float a = Cubic(_eyesLinear, Texels, ex, ey);
                    r += (_sample[0] - 1f) * a; g += (_sample[1] - 1f) * a; b += (_sample[2] - 1f) * a;
                }
                r *= 1f - lash; g *= 1f - lash; b *= 1f - lash;
            }
            r += (_skin[k] + (_lids[k] - _skin[k]) * closed - r) * alpha;
            g += (_skin[k + 1] + (_lids[k + 1] - _skin[k + 1]) * closed - g) * alpha;
            b += (_skin[k + 2] + (_lids[k + 2] - _skin[k + 2]) * closed - b) * alpha;
            target[index] = new Color32(Encode(r), Encode(g), Encode(b), 255);
        }

        static float Divide(float a, float b) => b == 0f ? 0f : a / b;
        static byte Encode(float v) => ToSrgb[(int)(Clamp(v, 0f, 1f) * 4096f + .5f)];

        static bool Mouth(int x, int y, ref float r, ref float g, ref float b)
        {
            float dx = (float)x / Size + .00781f - _mouth.X, dy = (float)y / Size + .00781f - _mouth.Y;
            float px = Divide(dx * _mouth.Cos + dy * _mouth.Sin, _mouth.ScaleX);
            float py = Divide(-dx * _mouth.Sin + dy * _mouth.Cos, _mouth.ScaleY);
            // The corners bend the picture more and more away from its middle.
            float bend = (float)Math.Sin(Clamp(px, -1.33f, .67f) + 1.57f);
            float side = Clamp(px / .001f, 0f, 1f);
            float corner = _cornerR + (_cornerL - _cornerR) * side;
            px *= bend; py = corner + (py - corner) * bend;
            px = Clamp(px, -.16f, .37f) + .476f; py = Clamp(py, -1f, 1f) + .134f;
            if (py < 0f || py > .24f || px < .3f || px > .65f) return false; // nothing is drawn there in any mouth
            float a = Clamp(Cubic(_mouthsLinear, _mouthWidth, (px + _shape) / MouthShapes, py), 0f, 1f);
            if (a <= 0f) return false;
            r += (_sample[0] - r) * a; g += (_sample[1] - g) * a; b += (_sample[2] - b) * a;
            return true;
        }
    }
}
#endregion

#region FaceSignals
namespace UltimateMenu
{
    using System;
    using System.Collections.Generic;
    using System.Net;
    using System.Net.Sockets;
    using System.Text;

    // Receives the real face from SteamVR. Only messages sent from this PC can arrive here.
    internal sealed class FaceSignals
    {
        // The two outputs that SteamVR offers for Steam Link: "Direct" and "Alt". Other programs use the first one too.
        static readonly int[] Ports = { 9000, 9015 };
        // Some programs only send what changes: a value stays good while its program still talks.
        const float Silence = 1.5f, Old = 10f;
        const int MostPackets = 2000;

        enum Kind { Nothing, Plain, Signed, Open, GazeX, GazeY, SteamGaze, Vector, Angles }

        // What to do with one address.
        sealed class Route
        {
            public Kind Kind;
            public int Rank;                // Steam first, then a value of one side, then a value that mixes several
            public int Floats = 1;
            public float Full = 1f;         // Open: the value of an eye that is normally open
            public bool Left = true, Right = true;
            public string[] Up = Array.Empty<string>(), Down = Array.Empty<string>();
        }
        static readonly Route Ignored = new Route();

        // The movements are kept under the names of Steam Link. A star is the side.
        static readonly HashSet<string> Known = new HashSet<string>(StringComparer.Ordinal)
        {
            "EyesClosedL", "EyesClosedR", "UpperLidRaiserL", "UpperLidRaiserR", "LidTightenerL", "LidTightenerR",
            "CheekRaiserL", "CheekRaiserR", "InnerBrowRaiserL", "InnerBrowRaiserR", "OuterBrowRaiserL", "OuterBrowRaiserR",
            "BrowLowererL", "BrowLowererR", "JawDrop", "JawSidewaysLeft", "JawSidewaysRight", "MouthLeft", "MouthRight",
            "LipCornerPullerL", "LipCornerPullerR", "LipCornerDepressorL", "LipCornerDepressorR", "LipPuckerL", "LipPuckerR",
            "LipFunnelerLT", "LipFunnelerRT", "LipStretcherL", "LipStretcherR", "TongueOut"
        };
        // The names that the other programs share, with "Left", "Right" or nothing at the end.
        static readonly Dictionary<string, string> Sided = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["EyeBlink"] = "EyesClosed*", ["EyeClosed"] = "EyesClosed*", ["EyeWide"] = "UpperLidRaiser*", ["EyeSquint"] = "LidTightener*",
            ["CheekSquint"] = "CheekRaiser*", ["BrowDown"] = "BrowLowerer*", ["BrowLowerer"] = "BrowLowerer*",
            ["BrowInnerUp"] = "InnerBrowRaiser*", ["BrowOuterUp"] = "OuterBrowRaiser*",
            ["MouthSmile"] = "LipCornerPuller*", ["MouthCornerPull"] = "LipCornerPuller*", ["MouthFrown"] = "LipCornerDepressor*",
            ["MouthStretch"] = "LipStretcher*", ["MouthPucker"] = "LipPucker*", ["LipPucker"] = "LipPucker*", ["LipPuckerUpper"] = "LipPucker*",
            ["MouthFunnel"] = "LipFunneler*T", ["LipFunnel"] = "LipFunneler*T", ["LipFunnelUpper"] = "LipFunneler*T"
        };
        static readonly Dictionary<string, (string up, string down)> SidedBoth = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase)
        {
            ["SmileSad"] = ("LipCornerPuller*", "LipCornerDepressor*"), ["SmileFrown"] = ("LipCornerPuller*", "LipCornerDepressor*"),
            ["BrowExpression"] = ("InnerBrowRaiser*", "BrowLowerer*")
        };

        readonly Socket[] _sockets = new Socket[Ports.Length];
        readonly byte[] _packet = new byte[8192];
        readonly float[] _numbers = new float[6];
        readonly Dictionary<ulong, Route> _routes = new Dictionary<ulong, Route>();
        readonly Dictionary<string, (float value, int rank, float time)> _values = new Dictionary<string, (float, int, float)>(StringComparer.Ordinal);
        readonly float[] _lookX = new float[2], _lookY = new float[2]; // left, right
        float _now, _retry, _last = -100f, _gazeTime = -100f, _lidsTime = -100f, _mouthTime = -100f;
        int _gazeRank;

        public bool Busy { get; private set; }
        public bool Gaze => Alive(_gazeTime);
        public bool Lids => Alive(_lidsTime);
        public bool Eyes => Gaze || Lids;
        public bool Mouth => Alive(_mouthTime);
        // -1 to 1, right and up.
        public float LookX => (_lookX[0] + _lookX[1]) * .5f;
        public float LookY => (_lookY[0] + _lookY[1]) * .5f;
        public float Weight(string key) => _values.TryGetValue(key, out var v) && Alive(v.time) ? v.value : 0f;
        bool Alive(float time) => _now - _last < Silence && _now - time < Old;

        public void Poll(float now)
        {
            _now = now;
            if (now >= _retry) Listen(now);
            for (int i = 0; i < _sockets.Length; i++)
            {
                if (_sockets[i] == null) continue;
                try
                {
                    // A face is about 70 small messages, up to 120 times per second: read everything that waits.
                    for (int count = 0; count < MostPackets && _sockets[i].Available > 0; count++)
                        Read(_packet, 0, _sockets[i].Receive(_packet), 0);
                }
                catch (SocketException e) when (e.SocketErrorCode == SocketError.MessageSize) { } // not a message for a face
                catch (SocketException) { Close(i); _retry = now + 2f; }
            }
        }

        // One output can already be used by another program: the other one still works.
        void Listen(float now)
        {
            _retry = now + 2f;
            bool open = false;
            for (int i = 0; i < Ports.Length; i++)
            {
                if (_sockets[i] == null)
                {
                    var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                    try { socket.Bind(new IPEndPoint(IPAddress.Loopback, Ports[i])); socket.ReceiveBufferSize = 1 << 18; _sockets[i] = socket; }
                    catch (SocketException) { socket.Close(); }
                }
                open |= _sockets[i] != null;
            }
            Busy = !open;
        }

        void Close(int i) { _sockets[i]?.Close(); _sockets[i] = null; }

        public void Stop()
        {
            for (int i = 0; i < _sockets.Length; i++) Close(i);
            _values.Clear();
            _last = _gazeTime = _lidsTime = _mouthTime = -100f;
            _retry = 0f; _gazeRank = 0;
            Busy = false;
        }

        // ---------- messages ----------
        static int Int(byte[] data, int at) => data[at] << 24 | data[at + 1] << 16 | data[at + 2] << 8 | data[at + 3];

        // A text ends with a zero and fills whole groups of 4 bytes.
        static bool Text(byte[] data, ref int at, int end, out int start, out int length)
        {
            start = at; length = 0;
            while (at < end && data[at] != 0) at++;
            if (at == end) return false;
            length = at - start;
            at = start + ((length + 4) & ~3);
            return at <= end;
        }

        void Read(byte[] data, int start, int end, int depth)
        {
            if (depth > 3 || start >= end || !Text(data, ref start, end, out int name, out int size) || size == 0) return;
            if (data[name] == (byte)'#') // several messages together
            {
                start += 8;
                while (end - start >= 4)
                {
                    int length = Int(data, start);
                    start += 4;
                    if (length <= 0 || (length & 3) != 0 || length > end - start) return;
                    Read(data, start, start + length, depth + 1);
                    start += length;
                }
                return;
            }
            if (!Text(data, ref start, end, out int types, out int count) || count < 2 || data[types] != (byte)',') return;
            // The address is only turned into a text the first time.
            ulong key = 14695981039346656037UL;
            for (int i = name; i < name + size; i++) key = (key ^ data[i]) * 1099511628211UL;
            if (!_routes.TryGetValue(key, out var route))
            {
                if (_routes.Count > 4000) _routes.Clear();
                _routes[key] = route = Find(Encoding.ASCII.GetString(data, name, size));
            }
            if (route.Kind == Kind.Nothing || count - 1 != route.Floats || end - start < route.Floats * 4) return;
            for (int i = 0; i < route.Floats; i++)
            {
                if (data[types + 1 + i] != (byte)'f') return;
                float value = BitConverter.Int32BitsToSingle(Int(data, start + i * 4));
                if (float.IsNaN(value) || float.IsInfinity(value)) return;
                _numbers[i] = value;
            }
            Apply(route);
        }

        static Route Find(string address)
        {
            switch (address)
            {
                case "/sl/eyeTrackedGazePoint": return new Route { Kind = Kind.SteamGaze, Rank = 3, Floats = 3 };
                case "/tracking/eye/CenterVec": case "/tracking/eye/CenterVecFull": return new Route { Kind = Kind.Vector, Rank = 2, Floats = 3 };
                case "/tracking/eye/LeftRightVec": return new Route { Kind = Kind.Vector, Rank = 2, Floats = 6 };
                case "/tracking/eye/CenterPitchYaw": return new Route { Kind = Kind.Angles, Rank = 2, Floats = 2 };
                case "/tracking/eye/CenterPitchYawDist": return new Route { Kind = Kind.Angles, Rank = 2, Floats = 3 };
                case "/tracking/eye/LeftRightPitchYaw": return new Route { Kind = Kind.Angles, Rank = 2, Floats = 4 };
                case "/tracking/eye/EyesClosedAmount": return new Route { Kind = Kind.Plain, Rank = 1, Up = Both("EyesClosed*") };
            }
            string name = address.Substring(address.LastIndexOf('/') + 1);
            if (address.StartsWith("/sl/xrfb/facew/", StringComparison.Ordinal))
            {
                if (name == "ToungeOut") name = "TongueOut"; // written this way by some versions of Steam Link
                return Known.Contains(name) ? new Route { Kind = Kind.Plain, Rank = 3, Up = new[] { name } } : Ignored;
            }
            // The other programs: "/avatar/parameters/v2/JawOpen", "/jawOpen"...
            if (address.LastIndexOf('/') != 0 && !address.StartsWith("/avatar/parameters/", StringComparison.Ordinal)) return Ignored;
            switch (name.ToLowerInvariant())
            {
                case "jawopen": return Plain("JawDrop");
                case "jawleft": return Plain("JawSidewaysLeft");
                case "jawright": return Plain("JawSidewaysRight");
                case "mouthleft": return Plain("MouthLeft");
                case "mouthright": return Plain("MouthRight");
                case "tongueout": return Plain("TongueOut");
                case "jawx": return new Route { Kind = Kind.Signed, Rank = 1, Up = new[] { "JawSidewaysRight" }, Down = new[] { "JawSidewaysLeft" } };
                case "mouthx": return new Route { Kind = Kind.Signed, Rank = 1, Up = new[] { "MouthRight" }, Down = new[] { "MouthLeft" } };
                case "eyex": case "eyesx": return new Route { Kind = Kind.GazeX, Rank = 1 };
                case "eyey": case "eyesy": return new Route { Kind = Kind.GazeY, Rank = 1 };
                case "eyeleftx": case "lefteyex": return new Route { Kind = Kind.GazeX, Rank = 2, Right = false };
                case "eyelefty": case "lefteyey": return new Route { Kind = Kind.GazeY, Rank = 2, Right = false };
                case "eyerightx": case "righteyex": return new Route { Kind = Kind.GazeX, Rank = 2, Left = false };
                case "eyerighty": case "righteyey": return new Route { Kind = Kind.GazeY, Rank = 2, Left = false };
                case "lefteyelid": return Open(1f, "L");
                case "righteyelid": return Open(1f, "R");
            }
            string side = name.EndsWith("Left", StringComparison.OrdinalIgnoreCase) ? "L" : name.EndsWith("Right", StringComparison.OrdinalIgnoreCase) ? "R" : null;
            string part = side == null ? name : name.Substring(0, name.Length - (side == "L" ? 4 : 5));
            if (part.Equals("EyeLid", StringComparison.OrdinalIgnoreCase)) return Open(.75f, side); // above, the eye is wide open
            if (part.Equals("EyeOpen", StringComparison.OrdinalIgnoreCase)) return Open(1f, side);
            if (Sided.TryGetValue(part, out string one)) return new Route { Kind = Kind.Plain, Rank = side == null ? 1 : 2, Up = Keys(one, side) };
            if (SidedBoth.TryGetValue(part, out var two)) return new Route { Kind = Kind.Signed, Rank = side == null ? 0 : 1, Up = Keys(two.up, side), Down = Keys(two.down, side) };
            return Ignored;
        }

        static Route Plain(string key) => new Route { Kind = Kind.Plain, Rank = 2, Up = new[] { key } };
        static Route Open(float full, string side) => new Route { Kind = Kind.Open, Rank = side == null ? 1 : 2, Full = full, Down = Keys("EyesClosed*", side), Up = full < 1f ? Keys("UpperLidRaiser*", side) : Array.Empty<string>() };
        static string[] Both(string key) => new[] { key.Replace("*", "L"), key.Replace("*", "R") };
        static string[] Keys(string key, string side) => side == null ? Both(key) : new[] { key.Replace("*", side) };

        void Apply(Route r)
        {
            float a = _numbers[0], b = _numbers[1], c = _numbers[2];
            const float Degrees = (float)(Math.PI / 180);
            switch (r.Kind)
            {
                case Kind.Plain: Set(r.Up, a, r.Rank); break;
                case Kind.Signed: Set(r.Up, a, r.Rank); Set(r.Down, -a, r.Rank); break;
                case Kind.Open:
                    Set(r.Down, 1f - a / r.Full, r.Rank);
                    if (r.Up.Length > 0) Set(r.Up, (a - r.Full) / (1f - r.Full), r.Rank);
                    break;
                case Kind.GazeX: if (Looks(r)) { if (r.Left) _lookX[0] = Reach(a); if (r.Right) _lookX[1] = Reach(a); } break;
                case Kind.GazeY: if (Looks(r)) { if (r.Left) _lookY[0] = Reach(a); if (r.Right) _lookY[1] = Reach(a); } break;
                // Steam Link looks towards -z, the others towards +z.
                case Kind.SteamGaze: if (c < -.0001f && Looks(r)) Look(0, a, b, -c, true); break;
                case Kind.Vector:
                    if (c <= .0001f || (r.Floats == 6 && _numbers[5] <= .0001f) || !Looks(r)) break;
                    Look(0, a, b, c, r.Floats == 3);
                    if (r.Floats == 6) Look(1, _numbers[3], _numbers[4], _numbers[5], false);
                    break;
                case Kind.Angles: // down, then right
                    if (!Looks(r)) break;
                    _lookX[0] = _lookX[1] = Reach(b * Degrees); _lookY[0] = _lookY[1] = Reach(-a * Degrees);
                    if (r.Floats == 4) { _lookX[1] = Reach(_numbers[3] * Degrees); _lookY[1] = Reach(-c * Degrees); }
                    break;
            }
        }

        static float Reach(float radians) => Math.Max(-1f, Math.Min(1f, radians / .45f));

        void Look(int eye, float x, float y, float far, bool both)
        {
            _lookX[eye] = Reach((float)Math.Atan2(x, far)); _lookY[eye] = Reach((float)Math.Atan2(y, far));
            if (both) { _lookX[1] = _lookX[0]; _lookY[1] = _lookY[0]; }
        }

        bool Looks(Route r)
        {
            if (_gazeRank > r.Rank && Alive(_gazeTime)) return false;
            _gazeRank = r.Rank;
            _gazeTime = _last = _now;
            return true;
        }

        void Set(string[] keys, float value, int rank)
        {
            foreach (string key in keys)
            {
                if (_values.TryGetValue(key, out var old) && old.rank > rank && Alive(old.time)) continue;
                _values[key] = (Math.Max(0f, Math.Min(1f, value)), rank, _now);
                _last = _now;
                if (key.StartsWith("EyesClosed", StringComparison.Ordinal)) _lidsTime = _now;
                else if (key[0] == 'J' || key[0] == 'M' || key[0] == 'T' || key.StartsWith("Lip", StringComparison.Ordinal)) _mouthTime = _now;
            }
        }
    }
}
#endregion
