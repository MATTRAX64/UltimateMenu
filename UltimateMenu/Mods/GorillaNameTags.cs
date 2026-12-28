// Places name tags over player rigs and refreshes their labels and platform icons.

using System.Collections.Generic;
using System.IO;
using Photon.Pun;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace UltimateMenu
{
    public class GorillaNameTags : MonoBehaviour, Photon.Realtime.IInRoomCallbacks, Photon.Realtime.IMatchmakingCallbacks
    {
        public static GorillaNameTags Instance { get; private set; }
        enum Platform { Quest, Steam }
        enum IconMode { Off, Left, Right }

        public bool Enabled => MenuUI.Instance != null && MenuUI.Instance.IsModEnabled("NameTags.Title");
        private bool _wasEnabled = true, _pageRegistered;

        float _baseSize = 0.3f, _maxRenderDistance = 40f, _heightOffset = 0.6f, _iconGap = 8f;
        IconMode _iconMode = IconMode.Left;

        const float NearDistance = 3f, FarDistance = 20f, MinScaleMul = 0.4f;
        const float MinBaseSize = 0.1f, MaxBaseSize = 1f, MaxFar = 50f;
        const float MinHeightOffset = 0.5f, MaxHeightOffset = 1.5f, MinIconGap = 0f, MaxIconGap = 40f, IconSize = 28f;

        const float FollowLerp = 8f;

        const string PREF_BASE_SIZE = "MUM_NT_BaseSize", PREF_MAXDIST = "MUM_NT_MaxDist", PREF_HEIGHTOFFSET = "MUM_NT_HeightOffset", PREF_ICONMODE = "MUM_NT_IconMode", PREF_ICONGAP = "MUM_NT_IconGap";

        readonly Dictionary<VRRig, Transform> _headCache = new Dictionary<VRRig, Transform>();
        readonly Dictionary<VRRig, TagInstance> _tags = new Dictionary<VRRig, TagInstance>();
        readonly List<VRRig> _toRemove = new List<VRRig>();
        readonly HashSet<VRRig> _activeRigsSet = new HashSet<VRRig>();

        Transform _localHead;
        Vector3 _gravityUp = Vector3.up;
        bool _gravityApiUnavailable;
        float _localHeadRefreshTimer;

        const string METAICON_RESOURCE = "UltimateMenu.Assets.GorillaNameTags.Meta.png";
        const string STEAMICON_RESOURCE = "UltimateMenu.Assets.GorillaNameTags.Steam.png";
        static Sprite _metaIconSprite, _steamIconSprite, _menuLogoSprite;
        static bool _platformIconsLoaded;
        static TMP_FontAsset _font;
        static bool _fontResolved;

        class TagInstance
        {
            public GameObject Root;
            public Canvas Canvas;
            public TextMeshProUGUI Text, ShadowText;
            public float NextInfoRefresh;
            public Image Icon;
            public RectTransform IconRect;
            public string LastName = "";
            public string LastNameSource;
            public string LastNickname;
            public Platform? LastPlatform;
            public IconMode LastIconMode = (IconMode)(-1);
            public float LastIconGap = float.NaN;
            public bool Initialized, LastMenuConnected;
            // Who this tag was built for. A pooled rig can be handed to another player: when this changes the tag is reset.
            public int LastActor = int.MinValue;
            public string LastUserId;
            public bool LastRigActive;
            public Transform BodyPivot;
            public Vector3 SmoothedHeadPosition;
            public Quaternion SmoothedRot;
        }

        // Set by Photon callbacks (below), consumed on the next RefreshTags. No per-frame polling of who owns which rig.
        //  _rebuildAll: we joined or left a room, every tag belongs to the previous room.
        //  _recheckAll: a player entered, left or changed properties (nickname, menu marker): re-read each tag's owner.
        bool _rebuildAll, _recheckAll;
        float _recheckTimer;   // safety net: recheck every 10 s in case the game assigns a player to a rig after the event

        void OnEnable() { try { PhotonNetwork.AddCallbackTarget(this); } catch { } _rebuildAll = true; }
        void OnDisable() { try { PhotonNetwork.RemoveCallbackTarget(this); } catch { } }

        void Photon.Realtime.IMatchmakingCallbacks.OnJoinedRoom() { _rebuildAll = true; }
        void Photon.Realtime.IMatchmakingCallbacks.OnLeftRoom() { _rebuildAll = true; }
        void Photon.Realtime.IMatchmakingCallbacks.OnPreLeavingRoom() { _rebuildAll = true; }
        void Photon.Realtime.IMatchmakingCallbacks.OnFriendListUpdate(System.Collections.Generic.List<Photon.Realtime.FriendInfo> friendList) { }
        void Photon.Realtime.IMatchmakingCallbacks.OnCreatedRoom() { }
        void Photon.Realtime.IMatchmakingCallbacks.OnCreateRoomFailed(short returnCode, string message) { }
        void Photon.Realtime.IMatchmakingCallbacks.OnJoinRoomFailed(short returnCode, string message) { }
        void Photon.Realtime.IMatchmakingCallbacks.OnJoinRandomFailed(short returnCode, string message) { }

        void Photon.Realtime.IInRoomCallbacks.OnPlayerEnteredRoom(Photon.Realtime.Player newPlayer) { _recheckAll = true; }
        void Photon.Realtime.IInRoomCallbacks.OnPlayerLeftRoom(Photon.Realtime.Player otherPlayer) { _recheckAll = true; }
        void Photon.Realtime.IInRoomCallbacks.OnPlayerPropertiesUpdate(Photon.Realtime.Player targetPlayer, ExitGames.Client.Photon.Hashtable changedProps) { _recheckAll = true; }
        void Photon.Realtime.IInRoomCallbacks.OnRoomPropertiesUpdate(ExitGames.Client.Photon.Hashtable propertiesThatChanged) { }
        void Photon.Realtime.IInRoomCallbacks.OnMasterClientSwitched(Photon.Realtime.Player newMasterClient) { }

        static void ReadIdentity(VRRig rig, out int actor, out string userId)
        {
            actor = -1; userId = "";
            try { var creator = rig.Creator; if (creator != null) { actor = creator.ActorNumber; userId = creator.UserId ?? ""; } } catch { }
        }

        // Forget everything shown so the next refresh rewrites name, platform and icon, and the tag snaps to its place.
        static void ResetTag(TagInstance tag)
        {
            tag.LastName = ""; tag.LastPlatform = null; tag.LastIconMode = (IconMode)(-1); tag.LastIconGap = float.NaN;
            tag.Initialized = false; tag.NextInfoRefresh = 0f;
        }

        void Awake() { Instance = this; LoadSettings(); }

        void LoadSettings()
        {
            _baseSize = MenuPrefs.GetFloat(PREF_BASE_SIZE, 0.3f);
            _maxRenderDistance = MenuPrefs.GetFloat(PREF_MAXDIST, 40f);
            _heightOffset = MenuPrefs.GetFloat(PREF_HEIGHTOFFSET, 0.6f);
            _iconMode = (IconMode)MenuPrefs.GetInt(PREF_ICONMODE, (int)IconMode.Left);
            _iconGap = MenuPrefs.GetFloat(PREF_ICONGAP, 8f);
        }

        void SaveSettings()
        {
            MenuPrefs.SetFloat(PREF_BASE_SIZE, _baseSize);
            MenuPrefs.SetFloat(PREF_MAXDIST, _maxRenderDistance);
            MenuPrefs.SetFloat(PREF_HEIGHTOFFSET, _heightOffset);
            MenuPrefs.SetInt(PREF_ICONMODE, (int)_iconMode);
            MenuPrefs.SetFloat(PREF_ICONGAP, _iconGap);
            MenuPrefs.Save();
        }

        void Update()
        {
            if (!_pageRegistered && MenuUI.Instance != null) { MenuUI.Instance.RegisterPage("NameTags.Title", DrawPage, MenuCategory.Social); _pageRegistered = true; }

            _localHeadRefreshTimer -= Time.deltaTime;
            if (_localHead == null || _localHeadRefreshTimer <= 0f) { _localHeadRefreshTimer = 1f; RefreshLocalHead(); }

            bool nowEnabled = Enabled;
            if (nowEnabled != _wasEnabled) { _wasEnabled = nowEnabled; if (!nowEnabled) DestroyAllTags(); }

            // Joined or left a room (Photon callback): drop every tag so nothing from the previous room survives.
            if (_rebuildAll) { _rebuildAll = false; _recheckAll = false; DestroyAllTags(); }

            if (!Enabled) return;

            EnsureFont();
            EnsurePlatformIcons();
            RefreshTags();
        }

        void RefreshLocalHead()
        {
            var localRig = VRRig.LocalRig;
            if (localRig == null) return;
            var head = localRig.transform.Find("rig/head");
            if (head != null) _localHead = head;
        }

        Transform GetOtherHead(VRRig rig)
        {
            if (_headCache.TryGetValue(rig, out var cached) && cached != null) return cached;
            var head = rig.transform.Find("rig/body_pivot/head_pivot") ?? rig.transform.Find("rig/head");
            if (head != null) _headCache[rig] = head;
            return head;
        }

        Vector3 ReadGravityUp()
        {
            if (!_gravityApiUnavailable)
            {
                try
                {
                    Vector3 up = ReadLocalGravityController();
                    if (up.sqrMagnitude > 0.000001f) return up.normalized;
                }
                catch (System.TypeLoadException) { _gravityApiUnavailable = true; }
                catch (System.MissingMemberException) { _gravityApiUnavailable = true; }
            }

            Vector3 gravity = Physics.gravity;
            return gravity.sqrMagnitude > 0.000001f ? -gravity.normalized : _gravityUp;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static Vector3 ReadLocalGravityController()
        {
            var player = GorillaLocomotion.GTPlayer.Instance;
            if (player == null || player.bodyCollider == null) return Vector3.zero;
            var (found, controller) = GorillaTag.Gravity.MonkeGravityManager.GetMonkeGravityController(player.bodyCollider);
            if (!found || controller == null)
                controller = player.GetComponentInChildren<GorillaTag.Gravity.MonkeGravityController>();
            return controller != null ? controller.GravityUp : Vector3.zero;
        }

        void RefreshTags()
        {
            if (_localHead == null) return;
            _gravityUp = ReadGravityUp();
            _activeRigsSet.Clear();

            // Recheck who owns each rig only when something was reported (player joined/left/changed properties) or every 10 s as a safety net.
            bool recheck = _recheckAll;
            _recheckAll = false;
            _recheckTimer -= Time.unscaledDeltaTime;
            if (_recheckTimer <= 0f) { _recheckTimer = 10f; recheck = true; }

            foreach (var rig in VRRigCache.ActiveRigs)
            {
                if (rig == null || rig == VRRig.LocalRig) continue;
                _activeRigsSet.Add(rig);

                var otherHead = GetOtherHead(rig);
                if (otherHead == null)
                {
                    // Head not found (rig still being set up): never leave the old tag frozen on screen.
                    if (_tags.TryGetValue(rig, out var frozen) && frozen.Root != null && frozen.Root.activeSelf) frozen.Root.SetActive(false);
                    continue;
                }

                if (!_tags.TryGetValue(rig, out var tag) || tag.Root == null)
                {
                    tag = BuildTag(rig); _tags[rig] = tag;
                    tag.BodyPivot = rig.transform.Find("rig/body_pivot");
                    ReadIdentity(rig, out tag.LastActor, out tag.LastUserId); tag.LastRigActive = rig.isActiveAndEnabled;
                }
                UpdateTag(rig, tag, otherHead, recheck);
            }

            _toRemove.Clear();
            foreach (var kv in _tags) if (!_activeRigsSet.Contains(kv.Key)) _toRemove.Add(kv.Key);
            foreach (var rig in _toRemove)
            {
                if (_tags.TryGetValue(rig, out var tag) && tag.Root != null) Destroy(tag.Root);
                _tags.Remove(rig);
                _headCache.Remove(rig);
            }
        }

        void DestroyAllTags()
        {
            foreach (var kv in _tags) if (kv.Value.Root != null) Destroy(kv.Value.Root);
            _tags.Clear();
            _headCache.Clear();
        }

        static void EnsureFont()
        {
            if (_fontResolved) return;
            _fontResolved = true;
            _font = TMP_Settings.defaultFontAsset;
            if (_font == null) { var all = Resources.FindObjectsOfTypeAll<TMP_FontAsset>(); if (all != null && all.Length > 0) _font = all[0]; }
        }

        static void EnsurePlatformIcons()
        {
            if (_platformIconsLoaded) return;
            _platformIconsLoaded = true;
            _metaIconSprite = LoadEmbeddedSprite(METAICON_RESOURCE, "Meta");
            _steamIconSprite = LoadEmbeddedSprite(STEAMICON_RESOURCE, "Steam");
            _menuLogoSprite = LoadEmbeddedSprite("UltimateMenu.Assets.GorillaNameTags.UltimateMenu.png", "UltimateMenu");
        }

        static Sprite LoadEmbeddedSprite(string resourceName, string label)
        {
            try
            {
                var asm = typeof(GorillaNameTags).Assembly;
                using (var stream = asm.GetManifestResourceStream(resourceName))
                {
                    if (stream == null) return null;
                    using (var ms = new MemoryStream())
                    {
                        stream.CopyTo(ms);
                        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                        tex.LoadImage(ms.ToArray());
                        tex.filterMode = FilterMode.Bilinear;
                        return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
                    }
                }
            }
            catch (System.Exception e) { Log.Err("GorillaNameTags.LoadEmbeddedSprite(" + label + ")", e); return null; }
        }

        TagInstance BuildTag(VRRig rig)
        {
            var root = new GameObject("MUM_NameTag");
            var canvasGO = root;
            var canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 500;

            var scaler = canvasGO.AddComponent<CanvasScaler>();
            scaler.dynamicPixelsPerUnit = 24f;

            var canvasRect = canvasGO.GetComponent<RectTransform>();
            canvasRect.sizeDelta = new Vector2(400f, 100f);
            canvasRect.localScale = Vector3.one * 0.01f;

            var textGO = new GameObject("Text");
            textGO.transform.SetParent(canvasRect, false);
            var tmp = textGO.AddComponent<TextMeshProUGUI>();
            if (_font != null) tmp.font = _font;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 10f;
            tmp.fontSizeMax = 42f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = Color.white;
            tmp.outlineWidth = 0.2f;
            tmp.outlineColor = new Color(0f, 0f, 0f, 0.9f);
            tmp.raycastTarget = false;
            tmp.richText = false;
            tmp.enableWordWrapping = false;
            tmp.overflowMode = TextOverflowModes.Overflow;
            var textRect = textGO.GetComponent<RectTransform>();
            textRect.anchorMin = new Vector2(0.5f, 0.5f);
            textRect.anchorMax = new Vector2(0.5f, 0.5f);
            textRect.pivot = new Vector2(0.5f, 0.5f);
            textRect.sizeDelta = new Vector2(340f, 44f);
            textRect.anchoredPosition = Vector2.zero;

            var shadowGO = new GameObject("TextShadow");
            shadowGO.transform.SetParent(canvasRect, false);
            shadowGO.transform.SetSiblingIndex(textGO.transform.GetSiblingIndex());
            var shadowTmp = shadowGO.AddComponent<TextMeshProUGUI>();
            if (_font != null) shadowTmp.font = _font;
            shadowTmp.alignment = TextAlignmentOptions.Center;
            shadowTmp.enableAutoSizing = true;
            shadowTmp.fontSizeMin = 10f;
            shadowTmp.fontSizeMax = 42f;
            shadowTmp.fontStyle = FontStyles.Bold;
            shadowTmp.color = new Color(0f, 0f, 0f, 0.8f);
            shadowTmp.raycastTarget = false;
            shadowTmp.richText = false;
            shadowTmp.enableWordWrapping = false;
            shadowTmp.overflowMode = TextOverflowModes.Overflow;
            var shadowRect = shadowGO.GetComponent<RectTransform>();
            shadowRect.anchorMin = new Vector2(0.5f, 0.5f);
            shadowRect.anchorMax = new Vector2(0.5f, 0.5f);
            shadowRect.pivot = new Vector2(0.5f, 0.5f);
            shadowRect.sizeDelta = new Vector2(340f, 44f);
            shadowRect.anchoredPosition = new Vector2(1.5f, -1.5f);

            var iconGO = new GameObject("PlatformIcon");
            iconGO.transform.SetParent(canvasRect, false);
            var iconImg = iconGO.AddComponent<Image>();
            iconImg.raycastTarget = false;
            iconImg.preserveAspect = true;
            var iconRect = iconGO.GetComponent<RectTransform>();
            iconRect.anchorMin = new Vector2(0.5f, 0.5f);
            iconRect.anchorMax = new Vector2(0.5f, 0.5f);
            iconRect.pivot = new Vector2(0.5f, 0.5f);
            iconRect.sizeDelta = new Vector2(IconSize, IconSize);
            iconGO.SetActive(false);

            return new TagInstance { Root = root, Canvas = canvas, Text = tmp, ShadowText = shadowTmp, Icon = iconImg, IconRect = iconRect };
        }

        void UpdateTag(VRRig rig, TagInstance tag, Transform otherHead, bool recheck)
        {
            if (tag.Root == null) return;

            // Only on a reported change (or the 10 s safety net): who does this rig belong to now?
            // A different player (pooled rig reused), or the rig being activated again, means everything the tag shows is stale and is rebuilt now.
            bool rigActive = rig.isActiveAndEnabled;
            bool activityChanged = rigActive != tag.LastRigActive;
            string nameSource = rig.playerText1 != null ? rig.playerText1.text : null;
            string nickname = rig.Creator?.NickName;
            bool nameSourceChanged = nameSource != tag.LastNameSource || nickname != tag.LastNickname;
            if (recheck || activityChanged || nameSourceChanged)
            {
                ReadIdentity(rig, out int actor, out string userId);
                if (tag.LastActor != actor || tag.LastUserId != userId || (rigActive && !tag.LastRigActive)) ResetTag(tag);
                else tag.NextInfoRefresh = 0f;   // same player: still re-read name / platform / menu logo right away
                tag.LastActor = actor; tag.LastUserId = userId; tag.LastRigActive = rigActive;
            }

            if (!rigActive)
            {
                if (tag.Root.activeSelf) tag.Root.SetActive(false);
                return;
            }

            var tagTransform = tag.Root.transform;
            Vector3 headPos = _localHead.position;
            Vector3 otherPos = otherHead.position;
            float dist = Vector3.Distance(headPos, otherPos);

            if (dist > _maxRenderDistance) { if (tag.Root.activeSelf) tag.Root.SetActive(false); return; }
            if (!tag.Root.activeSelf) { tag.Root.SetActive(true); ResetTag(tag); }

            // Some maps make players tiny or giant: the tag keeps the same size compared to its player.
            float size = Mathf.Clamp(rig.transform.lossyScale.y, .02f, 20f);
            Transform body = tag.BodyPivot != null ? tag.BodyPivot : rig.transform;
            float blend = 1f - Mathf.Exp(-FollowLerp * Time.unscaledDeltaTime);
            bool snap = !tag.Initialized || (otherPos - tag.SmoothedHeadPosition).sqrMagnitude > 4f;
            tag.SmoothedHeadPosition = snap ? otherPos : Vector3.Lerp(tag.SmoothedHeadPosition, otherPos, blend);
            Vector3 targetPos = tag.SmoothedHeadPosition + body.up * (_heightOffset * size);
            Vector3 facing = targetPos - headPos;
            if (facing.sqrMagnitude > 0.000001f)
            {
                facing.Normalize();
                Vector3 billboardUp = Vector3.ProjectOnPlane(_gravityUp, facing);
                if (billboardUp.sqrMagnitude < 0.0001f && tag.Initialized)
                    billboardUp = Vector3.ProjectOnPlane(tag.SmoothedRot * Vector3.up, facing);
                if (billboardUp.sqrMagnitude < 0.000001f)
                    billboardUp = Vector3.ProjectOnPlane(Vector3.forward, facing);

                Quaternion targetRot = Quaternion.LookRotation(facing, billboardUp);
                tag.SmoothedRot = snap ? targetRot : Quaternion.Slerp(tag.SmoothedRot, targetRot, blend);
                tagTransform.rotation = tag.SmoothedRot;
                tag.Initialized = true;
            }

            tagTransform.position = targetPos;

            float scaleT = Mathf.InverseLerp(NearDistance, FarDistance, dist);
            float scaleMul = Mathf.Lerp(1f, MinScaleMul, scaleT);
            tagTransform.localScale = Vector3.one * (0.01f * _baseSize * scaleMul * size);

            // Refresh metadata on changes, with a periodic fallback for late network updates.
            if (Time.unscaledTime < tag.NextInfoRefresh) return;
            tag.NextInfoRefresh = Time.unscaledTime + 10f;
            tag.LastNameSource = nameSource;
            tag.LastNickname = nickname;
            string version = "";
            try { if (rig.Creator != null) version = GorillaNetwork.VersionFor(rig.Creator.ActorNumber); } catch { }
            string name = GetDisplayName(rig);
            Platform? platform = GetPlatform(rig);
            bool nameChanged = tag.LastName != name;
            bool platformChanged = tag.LastPlatform != platform;
            bool iconModeChanged = tag.LastIconMode != _iconMode;
            bool iconGapChanged = !Mathf.Approximately(tag.LastIconGap, _iconGap);

            if (nameChanged) { tag.Text.text = name; if (tag.ShadowText != null) tag.ShadowText.text = name; tag.LastName = name; }

            bool menuConnected=version.Length>0;
            if (nameChanged || platformChanged || iconModeChanged || iconGapChanged || tag.LastMenuConnected!=menuConnected)
            {
                tag.LastMenuConnected=menuConnected;
                tag.LastPlatform = platform;
                tag.LastIconMode = _iconMode;
                tag.LastIconGap = _iconGap;

                Sprite iconSprite = menuConnected && _menuLogoSprite != null ? _menuLogoSprite : platform switch
                {
                    Platform.Steam => _steamIconSprite,
                    Platform.Quest => _metaIconSprite,
                    _ => null
                };
                bool showIcon = _iconMode != IconMode.Off && tag.Icon != null && iconSprite != null;

                if (tag.Icon != null) { tag.Icon.sprite = iconSprite; tag.Icon.gameObject.SetActive(showIcon); }

                if (showIcon)
                {
                    float half = tag.Text.GetPreferredValues(name, 0f, 0f).x * 0.5f;
                    float iconX = _iconMode == IconMode.Left ? -half - _iconGap - IconSize * 0.5f : half + _iconGap + IconSize * 0.5f;
                    tag.IconRect.anchoredPosition = new Vector2(iconX, 0f);
                }
            }
        }

        string GetDisplayName(VRRig rig)
        {
            try { if (rig.playerText1 != null && !string.IsNullOrEmpty(rig.playerText1.text)) return SafeName(rig.playerText1.text); }
            catch { }
            try { return SafeName(rig.Creator.NickName); } catch { return "???"; }
        }

        static string SafeName(string value)
        {
            if (string.IsNullOrEmpty(value)) return "???";
            int length = System.Math.Min(value.Length, 32);
            var chars = new char[length];
            for (int i = 0; i < length; i++) chars[i] = char.IsControl(value[i]) ? ' ' : value[i];
            return new string(chars);
        }

        static Platform? GetPlatform(VRRig rig)
        {
            // Ranked tiers do not identify the platform used for the current session.
            string platform = rig.Creator?.Platform?.Trim();
            switch (platform?.ToUpperInvariant())
            {
                case "PLATFORM_STEAM":
                case "STEAM":
                    return Platform.Steam;
                case "PLATFORM_QUEST":
                case "QUEST":
                case "PLATFORM_OCULUS_PC":
                case "OCULUS_PC":
                    return Platform.Quest;
                default:
                    return null;
            }
        }

        // Removes the generated name tags when the component is destroyed.
        void OnDestroy() => DestroyAllTags();

        void DrawPage(MenuUI ui)
        {
            ui.Section(I18n.T("NameTags.Section"));

            ui.BeginCard();
            float newBase = ui.Slider(I18n.T("NameTags.BaseSizeShort"), _baseSize, MinBaseSize, MaxBaseSize, "0.00x");
            if (!Mathf.Approximately(newBase, _baseSize) && Enabled) { _baseSize = newBase; SaveSettings(); }

            ui.Space(4);
            float newHeight = ui.Slider(I18n.T("NameTags.HeightOffsetShort"), _heightOffset, MinHeightOffset, MaxHeightOffset, "0.00m");
            if (!Mathf.Approximately(newHeight, _heightOffset) && Enabled) { _heightOffset = newHeight; SaveSettings(); }

            ui.Space(4);
            float newMaxDist = ui.Slider(I18n.T("NameTags.MaxRenderDistanceShort"), _maxRenderDistance, NearDistance, MaxFar, "0.0m");
            if (!Mathf.Approximately(newMaxDist, _maxRenderDistance) && Enabled) { _maxRenderDistance = newMaxDist; SaveSettings(); }
            ui.EndCard();

            ui.BeginCard();
            ui.Label(I18n.T("NameTags.IconMode"), Theme.Dim, 9);
            ui.Space(4);
            DrawIconModeSelector(ui);

            if (_iconMode != IconMode.Off)
            {
                ui.Space(4);
                float newGap = ui.Slider(I18n.T("NameTags.IconGapShort"), _iconGap, MinIconGap, MaxIconGap, "0.0");
                if (!Mathf.Approximately(newGap, _iconGap) && Enabled) { _iconGap = newGap; SaveSettings(); }
            }
            ui.EndCard();
        }

        void DrawIconModeSelector(MenuUI ui)
        {
            string[] labels = { I18n.T("NameTags.IconOff"), I18n.T("NameTags.IconLeft"), I18n.T("NameTags.IconRight") };
            int selected = ui.ModePicker(labels, (int)_iconMode);
            if (Enabled && selected != (int)_iconMode) { _iconMode = (IconMode)selected; SaveSettings(); }
        }

    }
}
