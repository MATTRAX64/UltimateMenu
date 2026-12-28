// Collects automatic crash reports after consent and handles manual reports.

#region CrashReporter
namespace UltimateMenu
{
    using System;
    using System.Collections;
    using System.Collections.Concurrent;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;
    using UnityEngine;
    using UnityEngine.Networking;
    using UnityEngine.XR;

    // Asks once, then sends the errors of the mod. Manual reports are in the settings.
    public sealed class CrashReporter : MonoBehaviour
    {
        public static CrashReporter Instance { get; private set; }
        const string Pref="MUM_CrashReportsConsent";
        readonly ConcurrentQueue<string> _errors=new ConcurrentQueue<string>();
        string _folder,_session,_lastRecorded="",_token="";
        const string LoginPref = "MUM_GitHubLoginProtected";
        const string ClientId = "Iv23liqlL6EKgeGesn6C";
        string _candidateToken, _deviceCodeText, _authStatus;
        Coroutine _authorization;
        [Serializable] sealed class DeviceReply
        {
            public string device_code, user_code, access_token, error;
            public int expires_in, interval;
        }
        internal bool CanConfirmLogin => !string.IsNullOrEmpty(_candidateToken);
        bool _copiedDeviceCode;
        internal string LoginStatus => _deviceCodeText != null && !CanConfirmLogin
            ? (_copiedDeviceCode ? string.Format(I18n.T("Crash.CodeCopied"), _deviceCodeText) : _deviceCodeText)
            : (_authStatus == null ? "" : I18n.T(_authStatus));

        internal void BeginLogin()
        {
            if (_authorization != null || CanConfirmLogin) return;
            _authStatus = "Crash.LoginWaiting";
            _authorization = StartCoroutine(Authorize());
        }

        internal void CancelLogin()
        {
            if (_authorization != null) StopCoroutine(_authorization);
            _authorization = null;
            _candidateToken = _deviceCodeText = _authStatus = null;
        }

        internal bool ConfirmLogin()
        {
            if (!CanConfirmLogin) return false;
            _token = _candidateToken;
            try { MenuPrefs.SetString(LoginPref, ReportLoginProtection.Protect(_token)); }
            catch (Exception) { Log.Info("GitHub login will remain active for this session only."); }
            CancelLogin();
            return true;
        }

        static UnityWebRequest DeviceRequest(string endpoint, string fields)
        {
            var request = new UnityWebRequest("https://github.com/login/" + endpoint, "POST");
            request.timeout = 15;
            request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(fields));
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/x-www-form-urlencoded");
            request.SetRequestHeader("Accept", "application/json");
            return request;
        }

        IEnumerator Authorize()
        {
            try
            {
                const string client = "client_id=" + ClientId;
                DeviceReply challenge;
                using (var request = DeviceRequest("device/code", client))
                {
                    yield return request.SendWebRequest();
                    if (request.result != UnityWebRequest.Result.Success) yield break;
                    challenge = JsonUtility.FromJson<DeviceReply>(request.downloadHandler.text);
                    if (string.IsNullOrEmpty(challenge?.device_code) || string.IsNullOrEmpty(challenge.user_code)) yield break;
                }
                _deviceCodeText = challenge.user_code;
                _copiedDeviceCode = false;
                try
                {
                    GUIUtility.systemCopyBuffer = _deviceCodeText;
                    _copiedDeviceCode = true;
                }
                catch (Exception) { /* Keep the code visible for manual entry. */ }
                Application.OpenURL("https://github.com/login/device");
                int interval = Mathf.Max(5, challenge.interval);
                float expires = Time.realtimeSinceStartup + challenge.expires_in;
                string fields = client + "&grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Adevice_code&device_code=" +
                    Uri.EscapeDataString(challenge.device_code);
                while (Time.realtimeSinceStartup + interval < expires)
                {
                    yield return new WaitForSecondsRealtime(interval);
                    using var request = DeviceRequest("oauth/access_token", fields);
                    yield return request.SendWebRequest();
                    var reply = JsonUtility.FromJson<DeviceReply>(request.downloadHandler.text);
                    if (!string.IsNullOrEmpty(reply?.access_token))
                    {
                        _candidateToken = reply.access_token;
                        yield break;
                    }
                    if (reply?.error == "slow_down") interval += 5;
                    else if (reply?.error != "authorization_pending") yield break;
                }
            }
            finally
            {
                _authorization = null;
                if (!CanConfirmLogin) _deviceCodeText = null;
                _authStatus = CanConfirmLogin ? "Crash.LoginReady" : "Crash.AuthError";
            }
        }
        const string Api="https://api.github.com";
        [Serializable] sealed class Installation { public long id; }
        [Serializable] sealed class AccessToken { public string token; }
        [Serializable] sealed class Issue { public string title,body; }
        volatile bool _enabled;
        bool _sending,_manualOpen;
        internal bool ConsentPending { get; private set; }
        string _manualReason="", _manualText="", _manualStatus="", _drawManualStatus="";
        float _nextManualSend;
        readonly System.Collections.Generic.HashSet<string> _seen=new System.Collections.Generic.HashSet<string>();
        float _nextSnapshot,_nextSend,_nextError;
        public string StatusKey {get;private set;}="Crash.Ready";
        [Serializable] public sealed class Report
        {
            public int schema=1;
            public string id,date,modVersion,gameVersion,unityVersion,distribution,runtime,cpu,gpu,os,error,kind;
            public int cpuThreads,ramMB,vramMB;
        }
        void Awake()
        {
            Instance=this;
            _folder=Path.Combine(ReleaseUpdater.DataFolder,"CrashReports");
            _session=Path.Combine(_folder,"session.json");
            int choice=MenuPrefs.GetInt(Pref,-1);
            string saved = MenuPrefs.GetString(LoginPref, "");
            if (saved.Length != 0)
            {
                try { _token = ReportLoginProtection.Unprotect(saved); }
                catch (Exception) { MenuPrefs.SetString(LoginPref, ""); }
            }
            _enabled = choice == 1 && _token.Length != 0;
            ConsentPending = choice != 0 && !_enabled;
            if(_enabled)
            {
                if(File.Exists(_session))
                {
                    try { File.Delete(_session); }
                    catch(Exception error){Debug.LogWarning("[UltimateMenu] Crash session: "+error.Message);}
                }
                Snapshot();
            }
            if(_enabled)PurgeOutdated();
            Application.logMessageReceivedThreaded+=Capture;
        }
        public void SetEnabled(bool value)
        {
            if (value && string.IsNullOrEmpty(_token)) return;
            if(!ConsentPending&&value==_enabled)return;
            ConsentPending=false;
            _enabled=value;MenuPrefs.SetInt(Pref,value?1:0);MenuPrefs.Save();
            if(value){Snapshot();_nextSend=0;}
            else {_token="";MenuPrefs.SetString(LoginPref, "");CancelLogin();while(_errors.TryDequeue(out _)){};ClearSession();}
        }
        // A report belongs to the version that recorded it (modVersion). Once a newer version runs, older reports are stale (the bug may be fixed), so they are deleted instead of sent.
        // An unreadable report or one without a valid version is useless and counts as outdated. If the running version itself is unknown, nothing is deleted.
        static bool IsOlderThanCurrent(string recorded)
        {
            if(!Version.TryParse(Log.PluginVersion,out var current))return false;
            return !Version.TryParse(recorded,out var old)||old<current;
        }
        void PurgeOutdated()
        {
            try
            {
                foreach(var file in Directory.GetFiles(_folder,"report-*.json*"))
                {
                    string recorded=null;
                    try{recorded=JsonUtility.FromJson<Report>(File.ReadAllText(file))?.modVersion;}catch{}
                    if(!IsOlderThanCurrent(recorded))continue;
                    try{File.Delete(file);}catch{}
                }
            }
            catch(Exception error){Debug.LogWarning("[UltimateMenu] Crash purge: "+error.Message);}
        }
        public static void Record(string context,Exception error)
        {
            var reporter=Instance;
            if(reporter!=null)reporter.Enqueue(context+"\n"+error);
        }
        // Filters Unity log events before they enter the report queue.
        void Capture(string condition,string stack,LogType type)
        {
            if(type!=LogType.Exception&&type!=LogType.Error&&type!=LogType.Assert)return;
            string text=condition+"\n"+stack;
            if(stack!=null&&stack.IndexOf("UltimateMenu.",StringComparison.Ordinal)>=0)Enqueue(text);
        }
        void Enqueue(string value){if(_enabled&&_errors.Count<16)_errors.Enqueue(Redact(value));}
        void Update()
        {
            if(!_enabled)return;
            if(Time.unscaledTime>=_nextError&&_errors.TryDequeue(out string error))
            {
                _nextError=Time.unscaledTime+30;
                if(error==_lastRecorded||!_seen.Add(error))return;
                _lastRecorded=error;
                var report=Describe();report.kind="exception";report.error=Redact(error);
                Store(report);
            }
            if(Time.unscaledTime>=_nextSnapshot){_nextSnapshot=Time.unscaledTime+30;Snapshot();}
            if(!_sending&&Time.unscaledTime>=_nextSend)
            {
                _nextSend=Time.unscaledTime+60;
                string[] files;
                try
                {
                    Directory.CreateDirectory(_folder);
                    files = Directory.GetFiles(_folder, "report-*.json");
                }
                catch (Exception folderError) when (folderError is IOException || folderError is UnauthorizedAccessException)
                {
                    Debug.LogWarning("[UltimateMenu] Crash report folder: " + folderError.Message);
                    return;
                }
                Array.Sort(files, StringComparer.Ordinal);
                if (files.Length > 0) StartCoroutine(Send(files[0]));
            }
        }
        Report Describe()
        {
            string path=BepInEx.Paths.GameRootPath;
            string distribution=path.IndexOf("steamapps",StringComparison.OrdinalIgnoreCase)>=0?"Steam":path.IndexOf("Oculus",StringComparison.OrdinalIgnoreCase)>=0?"Meta/Oculus":"Unknown";
            return new Report {id=Guid.NewGuid().ToString("N"),date=DateTimeOffset.Now.ToString("O"),modVersion=Log.PluginVersion,
                gameVersion=Application.version,unityVersion=Application.unityVersion,distribution=distribution,runtime=XRSettings.loadedDeviceName??"Unknown",
                cpu=SystemInfo.processorType,cpuThreads=SystemInfo.processorCount,gpu=SystemInfo.graphicsDeviceName,ramMB=SystemInfo.systemMemorySize,vramMB=SystemInfo.graphicsMemorySize,os=SystemInfo.operatingSystem};
        }
        // Writes the local crash-session snapshot used by the reporter.
        void Snapshot()
        {
            try { Directory.CreateDirectory(_folder);var report=Describe();report.kind="session";report.error=Redact(_lastRecorded);File.WriteAllText(_session,JsonUtility.ToJson(report)); }
            catch(Exception error){Debug.LogWarning("[UltimateMenu] Crash snapshot: "+error.Message);}
        }
        void Store(Report report)
        {
            try
            {
                report.id=Guid.NewGuid().ToString("N");report.error=Redact(report.error??"");
                Directory.CreateDirectory(_folder);
                if(Directory.GetFiles(_folder,"report-*.json").Length>=20){StatusKey="Crash.Pending";return;}
                File.WriteAllText(Path.Combine(_folder,"report-"+DateTime.UtcNow.ToString("yyyyMMddHHmmssfff")+"-"+report.id+".json"),JsonUtility.ToJson(report,true));
                StatusKey="Crash.Pending";
            }
            catch(Exception error){Debug.LogWarning("[UltimateMenu] Crash report: "+error.Message);}
        }
        UnityWebRequest Request(string url,string method,string authentication,string body=null)
        {
            var request=new UnityWebRequest(url,method);request.timeout=15;
            request.downloadHandler=new DownloadHandlerBuffer();
            if(body!=null){request.uploadHandler=new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));request.SetRequestHeader("Content-Type","application/json");}
            request.SetRequestHeader("User-Agent","UltimateMenu/"+Log.PluginVersion);
            request.SetRequestHeader("Accept","application/vnd.github+json");
            request.SetRequestHeader("Authorization","Bearer "+authentication);
            return request;
        }
        // Builds and submits a queued crash report or a manual bug report.
        IEnumerator Send(string file, Report manual = null)
        {
            _sending=true;StatusKey="Crash.Sending";
            try
            {
                var steps = SendCore(file, manual);
                using var operation = (IDisposable)steps;
                while (true)
                {
                    bool next;
                    try { next=steps.MoveNext(); }
                    catch (Exception) { StatusKey="Crash.AuthError"; break; }
                    if(!next) break;
                    yield return steps.Current;
                }
            }
            finally { _sending=false; }
        }
        IEnumerator SendCore(string file, Report manual)
        {
            Report report = manual;
            if (report == null)
            {
                try { report=JsonUtility.FromJson<Report>(File.ReadAllText(file)); } catch { }
                if(report==null||IsOlderThanCurrent(report.modVersion)) { try{File.Delete(file);}catch{} yield break; }
            }
            if (string.IsNullOrEmpty(_token)) { StatusKey="Crash.AuthError"; yield break; }
            if(manual==null&&!_enabled)yield break;
            string body="UltimateMenu: "+report.modVersion+"\nCPU: "+report.cpu+" ("+report.cpuThreads+" threads)\nGPU: "+report.gpu+
                "\nRAM: "+report.ramMB+" MB\nType: "+report.kind+"\n\nError:\n"+Redact(report.error??"");
            var issue=new Issue{title="[Auto report] UltimateMenu "+report.modVersion+" — "+report.kind,body=body};
            if (manual!=null)
            {
                issue.title="[Bug] "+report.kind+" — UltimateMenu "+report.modVersion;
                issue.body="UltimateMenu: "+report.modVersion+"\nGame: "+report.gameVersion+
                    "\nDistribution: "+report.distribution+"\nVR runtime: "+report.runtime+"\n\nDescription:\n```text\n"+
                    report.error.Replace("```", "[code fence]")+"\n```";
            }
            using(var request=Request(Api+"/repos/MATTRAX64/UltimateMenu/issues","POST",_token,JsonUtility.ToJson(issue)))
            {
                yield return request.SendWebRequest();
                if(request.result==UnityWebRequest.Result.Success)
                {StatusKey="Crash.Sent";if(file!=null)try{File.Move(file,file+".sent");}catch{}}
                else {StatusKey="Crash.Pending";if(request.responseCode==401 || request.responseCode==403 || request.responseCode==404) { _token=""; MenuPrefs.SetString(LoginPref, ""); _enabled=false; StatusKey="Crash.AuthError"; }}
            }
            _sending=false;
        }
        internal static string Redact(string text)=>CrashPrivacy.Redact(text);
        void ClearSession(){try{if(File.Exists(_session))File.Delete(_session);}catch{}}
        void OnApplicationQuit()=>ClearSession();
        void OnDestroy(){Application.logMessageReceivedThreaded-=Capture;if(Instance==this)Instance=null;}
        IEnumerator SendManual(string reason, string description)
        {
            _manualStatus="Crash.Sending";
            var report=Describe();report.kind=Redact(reason);report.error=Redact(description);
            yield return Send(null, report);
            if(StatusKey=="Crash.Sent")
            {
                _manualStatus="Crash.Sent";
                if(_manualText.Trim()==description)_manualReason=_manualText="";
            }
            else _manualStatus="Crash.ManualFailed";
        }

        void SendManualFromPage()
        {
            _nextManualSend = Time.unscaledTime + 30f;
            StartCoroutine(SendManual(_manualReason.Trim(), _manualText.Trim()));
        }

        bool _manualLogin, _drawAutomaticLogin, _drawManualLogin;
        void DrawLoginActions(MenuUI ui, Action confirmed)
        {
            ui.Label(LoginStatus, Theme.Text, 14, true, TextAnchor.MiddleCenter);
            if (Event.current.type == EventType.Layout && ConfirmLogin()) confirmed();
        }

        public void Draw(MenuUI ui)
        {
            if (Event.current.type == EventType.Layout)
            {
                _drawAutomaticLogin = !_enabled && !_manualLogin && LoginStatus.Length > 0;
                _drawManualLogin = _manualLogin && LoginStatus.Length > 0;
                _drawManualStatus = _manualStatus;
            }
            ui.Section(I18n.T("Crash.Title"));
            ui.ExpandableSection(I18n.T("Crash.Manual"), "", ref _manualOpen, () =>
            {
                _manualReason=ui.TextField(_manualReason, hint: I18n.T("Crash.Reason"));
                if(_manualReason.Length>80)_manualReason=_manualReason.Substring(0,80);
                _manualText=ui.TextArea(_manualText, I18n.T("Crash.Description"));
                if(_manualText.Length>1000)_manualText=_manualText.Substring(0,1000);
                ui.Label(I18n.T("Crash.Public"),Theme.Dim,9);
                bool ready=!_sending && Time.unscaledTime>=_nextManualSend && !string.IsNullOrWhiteSpace(_manualReason) && !string.IsNullOrWhiteSpace(_manualText);
                if(ui.Btn(I18n.T("Crash.Send"),ready?ui.TA:ui.TB3,ready?Theme.Text:Theme.Dim) && ready)
                {
                    if (string.IsNullOrEmpty(_token))
                    {
                        if (!_manualLogin) CancelLogin();
                        _manualLogin = true;
                        BeginLogin();
                    }
                    else SendManualFromPage();
                }
                if (_drawManualLogin) DrawLoginActions(ui, () => { _manualLogin=false; if (ready) SendManualFromPage(); });
                if (_drawManualStatus.Length > 0) ui.Label(I18n.T(_drawManualStatus),Theme.Dim,9);
            });
            ui.BeginCard();
            bool automatic = ui.Toggle(I18n.T("Crash.Automatic"), _enabled);
            if (automatic && !_enabled) BeginLogin();
            else if (!automatic && _enabled) SetEnabled(false);
            if (_drawAutomaticLogin) DrawLoginActions(ui, () => SetEnabled(true));
            ui.EndCard();
        }
    }
}
#endregion

#region CrashPrivacy
namespace UltimateMenu
{
    using System.Text.RegularExpressions;

    // Removes keys, passwords and the Windows user name from a report.
    internal static class CrashPrivacy
    {
        internal static string Redact(string text)
        {
            text=Regex.Replace(text,@"-----BEGIN [^-]*PRIVATE KEY-----.*?-----END [^-]*PRIVATE KEY-----","[private key removed]",RegexOptions.Singleline);
            if(text.Length>16000)text=text.Substring(0,16000);
            text=Regex.Replace(text,@"(?i)[A-Z]:[\\/]Users[\\/][^\\/\r\n]+(?=[\\/])",@"C:\Users\[user]");
            text=Regex.Replace(text,@"(?i)(?:gh[pousr]_[a-z0-9_]+|github_pat_[a-z0-9_]+)","[token removed]");
            text=Regex.Replace(text,@"(?i)(authorization|password|secret|token)\s*[:=]\s*[^\s,;]+","$1=[removed]");
            return text;
        }
    }
}
#endregion

#region ReportLoginProtection
namespace UltimateMenu
{
    using System;
    using System.ComponentModel;
    using System.Runtime.InteropServices;
    using System.Text;

    // Protects the saved report login with the Windows account.
    internal static class ReportLoginProtection
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Blob { public int Size; public IntPtr Data; }

        [DllImport("crypt32.dll", SetLastError = true)]
        static extern bool CryptProtectData(ref Blob input, IntPtr description, IntPtr entropy,
            IntPtr reserved, IntPtr prompt, uint flags, out Blob output);

        [DllImport("crypt32.dll", SetLastError = true)]
        static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy,
            IntPtr reserved, IntPtr prompt, uint flags, out Blob output);

        [DllImport("kernel32.dll")]
        static extern IntPtr LocalFree(IntPtr memory);

        internal static string Protect(string token) =>
            Convert.ToBase64String(Transform(Encoding.UTF8.GetBytes(token), true));

        internal static string Unprotect(string encrypted) =>
            Encoding.UTF8.GetString(Transform(Convert.FromBase64String(encrypted), false));

        static byte[] Transform(byte[] data, bool encrypt)
        {
            var input = new Blob { Size = data.Length, Data = Marshal.AllocHGlobal(data.Length) };
            Blob output = default;
            try
            {
                Marshal.Copy(data, 0, input.Data, data.Length);
                var none = IntPtr.Zero;
                const uint uiForbidden = 1;
                bool success = encrypt
                    ? CryptProtectData(ref input, none, none, none, none, uiForbidden, out output)
                    : CryptUnprotectData(ref input, none, none, none, none, uiForbidden, out output);
                if (!success) throw new Win32Exception(Marshal.GetLastWin32Error());
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, result.Length);
                return result;
            }
            finally
            {
                Marshal.FreeHGlobal(input.Data);
                if (output.Data != IntPtr.Zero) LocalFree(output.Data);
            }
        }
    }
}
#endregion
