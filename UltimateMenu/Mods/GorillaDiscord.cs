// Updates Discord Rich Presence from the current game activity.

using UnityEngine;
using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading.Tasks;
using System.Collections;
namespace UltimateMenu
{
    public class GorillaDiscord : MonoBehaviour
    {
        public static GorillaDiscord? Instance;
        public bool Enabled => MenuUI.Instance != null && MenuUI.Instance.IsModEnabled("Discord.Title");
        private bool _wasEnabled = true;
        private const string PREFS_APP_ID = "MUM_DiscordAppID";
        private const int STEAM_APP_ID = 1533390;
        private const float UPDATE_INTERVAL = 15f;
        private bool _pageRegistered, _connected, _helpOpen, _editId;
        private int _regTries, _nonce = 1;
        private float _updateTimer;
        private string _appId = "", _currentRoom = "", _lastStatus = "", _customPrefix = "", _prefixText = "";
        private int _playerCount = 1;
        private long _startTimestamp;
        private NamedPipeClientStream? _pipe;
        void Awake()
        {
            Instance = this;
            _appId = MenuPrefs.GetString(PREFS_APP_ID, "");
            _editId=string.IsNullOrEmpty(_appId);
            _prefixText=_customPrefix=SafeText(MenuPrefs.GetString("MUM_DiscordPrefix",""));
            _lastStatus = I18n.T("Discord.NotConnected");
        }
        void Start()
        {
            _startTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (Enabled && !string.IsNullOrEmpty(_appId)) StartCoroutine(Connect());
        }
        void Update()
        {
            if (!_pageRegistered && _regTries++ % 60 == 0 && _regTries < 600) TryRegister();
            bool nowEnabled = Enabled;
            if (nowEnabled != _wasEnabled)
            {
                _wasEnabled = nowEnabled;
                if (!nowEnabled) Disconnect();
                else if (!string.IsNullOrEmpty(_appId)) StartCoroutine(Connect());
            }
            if (!nowEnabled) return;
            if (_connected && (_updateTimer += Time.deltaTime) >= UPDATE_INTERVAL) { _updateTimer = 0f; RefreshAndSend(); }
        }
        void TryRegister() { if (!_pageRegistered && MenuUI.Instance != null) { MenuUI.Instance.RegisterPage("Discord.Title", DrawPage, MenuCategory.Social); _pageRegistered = true; } }
        void Disconnect()
        {
            _link++;
            _pipe?.Close();
            _pipe = null;
            _connected = false;
            _lastStatus = I18n.T("Discord.Disconnected");
        }

        // Everything that waits for Discord runs outside the game's thread: a closed or slow Discord must never freeze the game.
        int _link; bool _connecting, _sending;
        IEnumerator Connect()
        {
            if (!Enabled || _connecting) yield break;
            _connecting = true;
            _lastStatus = I18n.T("Discord.Connecting"); _pipe?.Close(); _pipe = null; _connected = false;
            int link = ++_link;
            string hello = "{\"v\":1,\"client_id\":\"" + JsonEscape(_appId.Trim()) + "\"}";
            var open = Task.Run(() => Open(hello));
            float limit = Time.unscaledTime + 6f;
            while (!open.IsCompleted && Time.unscaledTime < limit) yield return null;
            _connecting = false;
            if (!open.IsCompleted) { _ = open.ContinueWith(late => { if (late.Status == TaskStatus.RanToCompletion) open.Result.pipe?.Close(); }); _lastStatus = I18n.T("Discord.PipeNotFound"); yield break; }
            var (pipe, answer) = open.Status == TaskStatus.RanToCompletion ? open.Result : ((NamedPipeClientStream?)null, "");
            if (!Enabled || link != _link) { pipe?.Close(); yield break; }
            if (pipe == null) { _lastStatus = I18n.T("Discord.PipeNotFound"); yield break; }
            if (!answer.Contains("READY"))
            {
                pipe.Close();
                _lastStatus = I18n.T(answer.Contains("nvalid") ? "Discord.InvalidAppID" : "Discord.Error");
                Log.Info("Discord refused the connection");
                yield break;
            }
            _pipe = pipe; _connected = true; _lastStatus = I18n.T("Discord.Connected");
            RefreshAndSend();
        }

        static (NamedPipeClientStream? pipe, string answer) Open(string hello)
        {
            for (int i = 0; i < 10; i++)
            {
                NamedPipeClientStream? pipe = null;
                try
                {
                    pipe = new NamedPipeClientStream(".", "discord-ipc-" + i, PipeDirection.InOut);
                    pipe.Connect(200);
                    return (pipe, Exchange(pipe, 0, hello));
                }
                catch { pipe?.Dispose(); }
            }
            return (null, "");
        }

        // One message, one answer.
        static string Exchange(NamedPipeClientStream pipe, int op, string json)
        {
            byte[] text = Encoding.UTF8.GetBytes(json), packet = new byte[8 + text.Length];
            BitConverter.GetBytes(op).CopyTo(packet, 0); BitConverter.GetBytes(text.Length).CopyTo(packet, 4); text.CopyTo(packet, 8);
            pipe.Write(packet, 0, packet.Length); pipe.Flush();
            byte[] head = ReadExactly(pipe, 8);
            int length = BitConverter.ToInt32(head, 4);
            if (length < 0 || length > 1 << 20) throw new IOException("Unexpected Discord answer");
            return Encoding.UTF8.GetString(ReadExactly(pipe, length));
        }
        static byte[] ReadExactly(Stream stream, int count)
        {
            var data = new byte[count];
            for (int done = 0; done < count;)
            {
                int read = stream.Read(data, done, count - done);
                if (read <= 0) throw new EndOfStreamException();
                done += read;
            }
            return data;
        }

        void RefreshAndSend()
        {
            if (!Enabled || _pipe == null || _sending) return;
            var room = Photon.Pun.PhotonNetwork.CurrentRoom;
            _currentRoom = room != null ? room.Name : "";
            _playerCount = room != null ? Mathf.Max(1, room.PlayerCount) : 1;
            StartCoroutine(SendPresence(room != null ? Mathf.Max(_playerCount, room.MaxPlayers) : 1));
        }
        IEnumerator SendPresence(int places)
        {
            var pipe = _pipe!; int link = _link;
            bool inRoom = _currentRoom.Length > 0;
            string json = "{\"cmd\":\"SET_ACTIVITY\",\"args\":{\"pid\":" + System.Diagnostics.Process.GetCurrentProcess().Id + ",\"activity\":{" +
                "\"details\":\"" + JsonEscape((_customPrefix.Length>0?_customPrefix+" · ":"")+(inRoom?I18n.T("Discord.Room")+" "+SafeText(_currentRoom):I18n.T("Rooms.Menu"))) + "\"," +
                "\"state\":\"" + JsonEscape(inRoom?_playerCount+" "+I18n.T("Stream.Players"):I18n.T("Rooms.Menu")) + "\"," +
                "\"timestamps\":{\"start\":" + _startTimestamp + "}" +
                (inRoom ? ",\"party\":{\"id\":\"" + JsonEscape(SafeText(_currentRoom)) + "\",\"size\":[" + _playerCount + "," + places + "]}" : "") +
                (inRoom ? ",\"buttons\":[{\"label\":\"Gorilla Tag\",\"url\":\"https://store.steampowered.com/app/" + STEAM_APP_ID + "\"}]" : "") +
                ",\"instance\":" + (inRoom ? "true" : "false") +
            "}},\"nonce\":\"" + (_nonce++) + "\"}";
            _sending = true;
            var send = Task.Run(() => Exchange(pipe, 1, json));
            while (!send.IsCompleted && link == _link) yield return null;
            _sending = false;
            if (link != _link) { _ = send.ContinueWith(late => late.Exception); yield break; }
            if (send.Status != TaskStatus.RanToCompletion) { Disconnect(); yield break; }
            if (send.Result.Contains("\"evt\":\"ERROR\"")) Log.Info("Discord did not accept the status");
        }
        void OnDisable() { _connecting = _sending = false; if (_pipe != null) Disconnect(); }
        void OnDestroy() { _pipe?.Close(); }
        static string SafeText(string text)
        {
            if(string.IsNullOrEmpty(text))return "";
            var value=new StringBuilder(64);
            foreach(char c in text){if(!char.IsControl(c))value.Append(c);if(value.Length>=64)break;}
            return value.ToString().Trim();
        }
        static string JsonEscape(string text)=>text.Replace("\\","\\\\").Replace("\"","\\\"");
        void DrawPage(MenuUI ui)
        {
            ui.BeginCard();
            ui.StatusPill(_lastStatus,_connected);
            ui.Label(I18n.T("UI.CustomMessage"),Theme.Text,10,true);
            // The text keeps its spaces while it is typed.
            _prefixText=ui.TextField(_prefixText);
            if(_prefixText.Length>64)_prefixText=_prefixText.Substring(0,64);
            string prefix=SafeText(_prefixText);
            if(prefix!=_customPrefix){_customPrefix=prefix;MenuPrefs.SetString("MUM_DiscordPrefix",prefix);}
            ui.Label((_customPrefix.Length>0?_customPrefix+" · ":"")+I18n.T("Discord.Room")+" "+(string.IsNullOrEmpty(_currentRoom)?"ABCD":_currentRoom),Theme.Dim,9);
            if(_connected)
            {
                GUILayout.BeginHorizontal();
                if(ui.Btn(I18n.T("Discord.ForceUpdate"),ui.TB3,Theme.Text)&&Enabled)RefreshAndSend();
                GUILayout.Space(8f*UI.Scale);
                if(ui.Btn(I18n.T("Discord.DisconnectBtn"),ui.TB3,Theme.Text)&&Enabled)Disconnect();
                GUILayout.EndHorizontal();
            }
            ui.EndCard();
            ui.BeginCard();
            if(_editId)
            {
                ui.Label(I18n.T("Discord.AppID"),Theme.Text,10,true);
                _appId=ui.TextField(_appId);
                if(ui.Btn(I18n.T("Discord.SaveConnect"),ui.TB3,Theme.Text)&&Enabled)
                    ui.Later(()=>{MenuPrefs.SetString(PREFS_APP_ID,_appId.Trim());MenuPrefs.Save();_editId=false;StartCoroutine(Connect());});
            }
            else
            {
                ui.InfoRow(I18n.T("Discord.AppID"),"••••••••");
                if(ui.Btn(I18n.T("UI.Edit"),ui.TB3,Theme.Text))ui.Later(()=>_editId=true);
            }
            ui.EndCard();
            ui.ExpandableSection(I18n.T("Discord.HowTo"),"",ref _helpOpen,()=>
            {
                ui.Label(I18n.T("Discord.Step1"),Theme.Dim,9);
                ui.Label(I18n.T("Discord.Step2"),Theme.Dim,9);
                ui.Label(I18n.T("Discord.Step3"),Theme.Dim,9);
                ui.Label(I18n.T("Discord.Step4"),Theme.Dim,9);
                ui.Label(I18n.T("Discord.Step5"),Theme.Dim,9);
            });
        }
    }
}
