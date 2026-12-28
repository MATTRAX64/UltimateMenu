// Manages room shortcuts, saved rooms and room changes.

using UnityEngine;
using System;
using System.Reflection;
using System.Linq;
using System.Collections.Generic;

namespace UltimateMenu
{
    public class GorillaRooms : MonoBehaviour
    {
        public static GorillaRooms? Instance;
        private string currentRoomCode = "", inputCode = "", statusMsg = "", _retryCode = "";
        private float refreshTimer, statusTimer, _connectingTimeout;
        private bool pageRegistered, _connecting;
        private int regTries, _retryCount;
        private const int MaxRetries = 3;
        private List<string> favoriteRooms = new List<string>();
        private object? _controller, _joinTypeVal;
        private System.Type? _controllerType, _photonType;
        private MethodInfo? _joinMethod;

        public bool Enabled => true;

        void Awake() { Instance = this; LoadFavorites(); }
        void Start() { Invoke(nameof(Init), 3f); }

        void Update()
        {
            if (!pageRegistered && regTries++ % 60 == 0 && regTries < 600 && MenuUI.Instance != null) { MenuUI.Instance.RegisterPage("Rooms.Title", DrawPage, MenuCategory.Gameplay, false); pageRegistered = true; }
            if ((refreshTimer += Time.deltaTime) >= 2f) { refreshTimer = 0f; currentRoomCode = GetCurrentRoom(); }
            if (statusTimer > 0f) statusTimer -= Time.deltaTime;
            if (!_connecting) return;

            // Only the requested room counts: the room we are leaving is still there for a moment.
            if (string.Equals(currentRoomCode, _retryCode, StringComparison.OrdinalIgnoreCase)) { _connecting = false; _retryCount = 0; statusTimer = 0f; }
            else if ((_connectingTimeout -= Time.deltaTime) <= 0f)
            {
                _connecting = false;
                if (_retryCount < MaxRetries) { _retryCount++; JoinRoom(_retryCode, true); }
                else SetStatus(I18n.T("Rooms.Failed"));
            }
        }

        void Init()
        {
            var go = GameObject.Find("Networking Scripts/Photon Manager");
            if (go != null) foreach (var c in go.GetComponents<Component>()) if (c.GetType().Name == "PhotonNetworkController") { _controller = c; _controllerType = c.GetType(); break; }
            if (_controller == null) foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None)) if (mb.GetType().Name == "PhotonNetworkController") { _controller = mb; _controllerType = mb.GetType(); break; }
            if (_controllerType == null) { Log.Info("Rooms: PhotonNetworkController not found"); return; }
            foreach (var m in _controllerType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)) if (m.Name == "AttemptToAutoJoinSpecificRoom") { _joinMethod = m; break; }
            if (_joinMethod != null) { var prms = _joinMethod.GetParameters(); if (prms.Length >= 2 && prms[1].ParameterType.IsEnum) _joinTypeVal = Enum.GetValues(prms[1].ParameterType).GetValue(0); }
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies()) { Type[] types; try { types = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); } catch { continue; } foreach (var t in types) if (t.Name == "PhotonNetwork") { _photonType = t; break; } if (_photonType != null) break; }
            if (_joinMethod == null) Log.Info("Rooms: AttemptToAutoJoinSpecificRoom not found");
        }

        string GetCurrentRoom()
        {
            if (_photonType == null) return "";
            try
            {
                var inRoom = _photonType.GetProperty("InRoom", BindingFlags.Public | BindingFlags.Static);
                if (inRoom == null || !(bool)inRoom.GetValue(null)) return I18n.T("Rooms.Menu");
                var room = _photonType.GetProperty("CurrentRoom", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
                return room?.GetType().GetProperty("Name")?.GetValue(room)?.ToString() ?? "";
            }
            catch { return ""; }
        }

        void JoinRoom(string code, bool isRetry = false)
        {
            if (string.IsNullOrEmpty(code) || _joinMethod == null || _controller == null) { SetStatus(I18n.T("Rooms.NotReady")); return; }
            code = code.Trim().ToUpper();
            if (!isRetry) { _retryCount = 0; _retryCode = code; }
            try
            {
                var args = new object[_joinMethod.GetParameters().Length];
                args[0] = code;
                if (args.Length >= 2) args[1] = _joinTypeVal;
                _joinMethod.Invoke(_controller, args);
                _connecting = true; _connectingTimeout = 8f;
                SetStatus(I18n.T("Rooms.Joining") + " " + code); statusTimer = 9f;
            }
            catch (Exception e) { Fail(e); }
        }

        void LeaveRoom()
        {
            _connecting = false;
            // The game's own way out: it also puts its lists and scores back in order.
            var network = NetworkSystem.Instance;
            if (network != null) { try { _ = network.ReturnToSinglePlayer(); SetStatus(I18n.T("Rooms.Leaving")); } catch (Exception e) { Fail(e); } return; }
            if (_photonType == null) return;
            try { foreach (var m in _photonType.GetMethods(BindingFlags.Public | BindingFlags.Static)) if (m.Name == "LeaveRoom") { m.Invoke(null, new object[m.GetParameters().Length]); SetStatus(I18n.T("Rooms.Leaving")); return; } }
            catch (Exception e) { Fail(e); }
        }

        // Combines the optional room prefix with a random four-digit suffix.
        string GenerateRoomCode() => (string.IsNullOrEmpty(inputCode) ? "" : inputCode.Trim().ToUpper()) + UnityEngine.Random.Range(1000, 9999);
        void Fail(Exception e) { Log.Err("Rooms", e); SetStatus(I18n.T("Rooms.Failed")); }
        void SetStatus(string msg) { statusMsg = msg; statusTimer = 4f; }

        void LoadFavorites()
        {
            favoriteRooms.Clear();
            string raw = MenuPrefs.GetString("MUM_FavRooms", "");
            if (!string.IsNullOrEmpty(raw)) favoriteRooms.AddRange(raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
            favoriteRooms.Sort(StringComparer.OrdinalIgnoreCase);
        }

        void SaveFavorites() { favoriteRooms.Sort(StringComparer.OrdinalIgnoreCase); MenuPrefs.SetString("MUM_FavRooms", string.Join(",", favoriteRooms)); MenuPrefs.Save(); }
        void AddFavorite(string code) { code = code.Trim().ToUpper(); if (!string.IsNullOrEmpty(code) && !favoriteRooms.Contains(code)) { favoriteRooms.Add(code); SaveFavorites(); } }
        void RemoveFavorite(string code) { if (favoriteRooms.Remove(code)) SaveFavorites(); }

        System.Action? _deferred; bool _snapReady, _snapInRoom, _snapShowStatus, _snapKept; string[] _snapFavs = new string[0];
        const int FavsPerPage = 6; int _favPage, _snapPlayers, _snapMax;
        void BeginSnapshot()
        {
            if (_snapReady && !(Event.current != null && Event.current.type == EventType.Layout)) return;
            var d = _deferred; _deferred = null; d?.Invoke();
            _snapInRoom = !string.IsNullOrEmpty(currentRoomCode) && currentRoomCode != I18n.T("Rooms.Menu") && currentRoomCode != "Menu";
            _snapShowStatus = statusTimer > 0 && !string.IsNullOrEmpty(statusMsg);
            _snapFavs = favoriteRooms.ToArray();
            _snapKept = _snapInRoom && favoriteRooms.Contains(currentRoomCode.Trim().ToUpper());
            var room = _snapInRoom ? Photon.Pun.PhotonNetwork.CurrentRoom : null;
            _snapPlayers = room != null ? room.PlayerCount : 0; _snapMax = room != null ? room.MaxPlayers : 0;
            _favPage = Mathf.Clamp(_favPage, 0, Mathf.Max(0, (_snapFavs.Length - 1) / FavsPerPage));
            _snapReady = true;
        }
        void DrawPage(MenuUI ui) { BeginSnapshot(); DrawPageBody(ui); }
        void DrawPageBody(MenuUI ui)
        {
            bool inRoom=_snapInRoom;
            // 1) where you are
            ui.BeginCard();
            ui.Label(I18n.T(inRoom?"Rooms.Here":"Rooms.Alone"),Theme.Dim,10);
            if(inRoom)
            {
                ui.Label(currentRoomCode,Theme.Text,22,true);
                if(_snapMax>0)ui.Label(string.Format(I18n.T("Rooms.Players"),_snapPlayers,_snapMax),Theme.Accent,10,true);
                GUILayout.BeginHorizontal();
                if(ui.Btn(I18n.T("Rooms.Copy"),ui.TB3,Theme.Text)){string copied=currentRoomCode;_deferred=()=>{GUIUtility.systemCopyBuffer=copied;SetStatus(I18n.T("Rooms.Copied"));};}
                if(!_snapKept)
                {
                    GUILayout.Space(8f*UI.Scale);
                    if(ui.Btn(I18n.T("Rooms.Keep"),ui.TB3,Theme.Text)){string kept=currentRoomCode;_deferred=()=>AddFavorite(kept);}
                }
                GUILayout.EndHorizontal();
                if(ui.Btn(I18n.T("Rooms.Leave"),ui.TR,Color.white)&&Enabled)_deferred=LeaveRoom;
            }
            if(_snapShowStatus)ui.Label(statusMsg,Theme.Text,10,true);
            ui.EndCard();
            // 2) go to a room
            ui.Section(I18n.T("Rooms.Join"));
            ui.BeginCard();
            inputCode=ui.TextField(inputCode,hint:I18n.T("Rooms.CodeHint")).Trim().ToUpperInvariant();
            if(inputCode.Length>16)inputCode=inputCode.Substring(0,16);
            GUILayout.BeginHorizontal();
            if(ui.Btn(_connecting?I18n.T("Rooms.Joining"):I18n.T("Rooms.JoinBtn"))&&Enabled&&!_connecting){string jc=inputCode;_deferred=()=>JoinRoom(jc);}
            GUILayout.Space(8f*UI.Scale);
            if(ui.Btn(I18n.T("Rooms.Random"),ui.TB3,Theme.Text)&&Enabled&&!_connecting){string rc=GenerateRoomCode();_deferred=()=>JoinRoom(rc);}
            GUILayout.EndHorizontal();
            ui.EndCard();
            // 3) rooms kept
            ui.Section(I18n.T("Rooms.Favorites"));
            if(_snapFavs.Length==0){ui.BeginCard();ui.Label(I18n.T("Rooms.FavHint"),Theme.Text,10);ui.EndCard();}
            int first=_favPage*FavsPerPage;
            for(int i=first;i<Mathf.Min(first+FavsPerPage,_snapFavs.Length);i++)
            {
                string code=_snapFavs[i];
                bool join=ui.FavoriteRow(code,out bool remove);
                if(join&&Enabled&&!_connecting)_deferred=()=>JoinRoom(code);
                if(remove)_deferred=()=>RemoveFavorite(code);
            }
            int pages=(_snapFavs.Length+FavsPerPage-1)/FavsPerPage;
            if(pages>1){int next=ui.PlaylistPager(_favPage,pages);if(next!=_favPage)_deferred=()=>_favPage=next;}
        }
    }
}
