// Scans local music folders and controls playback, seeking and queue order.

#region GorillaPlaylist
namespace UltimateMenu
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using UnityEngine;

    // The music player: folders, queue, play, pause and seek.
    public sealed class GorillaPlaylist : MonoBehaviour
    {
        const string Title = "Playlist.Title";
        const string Pref = "MUM_Playlist";
        const int PageSize = 8;
        static readonly char[] PathSeparators = { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar };
        static readonly string[] Extensions = { ".mp3", ".wav", ".m4a", ".aac", ".wma", ".flac" };
        AudioSource _source;
        AudioClip _clip;
        Texture2D _artwork;
        CancellationTokenSource _decodeCancellation;
        Task<(PlaylistAudioDecoder.Track audio, Exception error)> _decode;
        Task<(string[] tracks, string[] folders, Exception error)> _scan;
        string[] _tracks = Array.Empty<string>();
        string[] _folders = Array.Empty<string>();
        int[] _filteredTracks = Array.Empty<int>();
        string[] _visibleFolders = Array.Empty<string>();
        string _libraryRoot = "", _browseFolder = "";
        readonly HashSet<int> _playedInShuffle = new HashSet<int>();
        readonly HashSet<int> _failedTracks = new HashSet<int>();
        readonly Stack<int> _shuffleHistory = new Stack<int>();
        string _search = "";
        string _folder = "", _status = "", _currentName = "";
        string _pendingBrowseFolder;
        int _index = -1, _page;
        bool _recursive, _shuffle, _repeat, _muted, _playing, _registered, _choosing, _optionsOpen;
        float _volume, _speed;

        bool Enabled => MenuUI.Instance != null && MenuUI.Instance.IsModEnabled(Title);

        void Awake()
        {
            _folder = MenuPrefs.GetString(Pref + "Folder", "");
            _recursive = MenuPrefs.GetInt(Pref + "Recursive", 1) != 0;
            _shuffle = MenuPrefs.GetInt(Pref + "Shuffle", 0) != 0;
            _repeat = MenuPrefs.GetInt(Pref + "Repeat", 0) != 0;
            _volume = Mathf.Clamp01(MenuPrefs.GetFloat(Pref + "Volume", .5f));
            _speed = Mathf.Clamp(MenuPrefs.GetFloat(Pref + "Speed", 1f), .5f, 2f);
        }

        void Update()
        {
            if (!_registered && MenuUI.Instance != null)
            {
                MenuUI.Instance.RegisterPage(Title, DrawPage, MenuCategory.Social);
                _registered = true;
                if (!string.IsNullOrWhiteSpace(_folder)) RefreshTracks();
            }
            if (_choosing && !FolderPicker.IsOpen) UseChosenFolder();
            if (_pendingBrowseFolder != null)
            {
                _browseFolder = _pendingBrowseFolder;
                _pendingBrowseFolder = null;
                FilterTracks();
            }
            if (_scan?.IsCompleted == true)
            {
                var result = _scan.GetAwaiter().GetResult();
                _scan = null;
                _tracks = result.tracks;
                _folders = result.folders;
                _failedTracks.Clear();
                _index = -1;
                _playedInShuffle.Clear();
                _shuffleHistory.Clear();
                FilterTracks();
                _status = result.error != null ? "Playlist.BadFolder" : _tracks.Length == 0 ? "Playlist.Empty" : "";
            }
            if (!Enabled)
            {
                if (_decode != null || _clip != null) StopTrack();
                return;
            }
            if (_decode?.IsCompleted == true)
            {
                var result = _decode.GetAwaiter().GetResult();
                _decode = null;
                _decodeCancellation?.Dispose();
                _decodeCancellation = null;
                if (result.error != null)
                {
                    _status = "Playlist.Error";
                    Log.Info("[Playlist] Unable to decode track: " + result.error.Message);
                    if (_index >= 0) _failedTracks.Add(_index);
                    Skip(1, true);
                }
                else if (result.audio != null) PlayDecoded(result.audio);
            }
            if (_playing && _source != null && !_source.isPlaying)
            {
                _playing = false;
                Skip(1, true);
            }
        }

        void ChooseFolder()
        {
            _choosing = true;
            FolderPicker.Open(I18n.T("Playlist.Folder"), PlaylistAudioDecoder.DisplayPath(_folder.Trim().Trim('"')));
        }

        void UseChosenFolder()
        {
            _choosing = false;
            string chosen = FolderPicker.TakeResult(out Exception error);
            if (error != null) { _status = "Playlist.PickerError"; Log.Err("Playlist folder window", error); return; }
            if (string.IsNullOrEmpty(chosen)) return;
            _folder = chosen;
            _search = "";
            MenuPrefs.SetString(Pref + "Folder", _folder);
            RefreshTracks();
        }

        void RefreshTracks()
        {
            StopTrack();
            _tracks = Array.Empty<string>();
            _folders = Array.Empty<string>();
            _filteredTracks = Array.Empty<int>();
            _visibleFolders = Array.Empty<string>();
            _index = -1;
            string folder = _folder.Trim().Trim('"');
            folder = PlaylistAudioDecoder.DisplayPath(folder);
            _pendingBrowseFolder = null;
            _libraryRoot = _browseFolder = folder;
            bool recursive = _recursive;
            _status = "Playlist.Scanning";
            _scan = Task.Run<(string[], string[], Exception)>(() =>
            {
                try
                {
                    var options = new EnumerationOptions {
                        RecurseSubdirectories = recursive, IgnoreInaccessible = true,
                        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System
                    };
                    string root = PlaylistAudioDecoder.ExtendedPath(folder);
                    var tracks = Directory.EnumerateFiles(root, "*", options)
                        .Where(file => Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                        .Select(PlaylistAudioDecoder.DisplayPath)
                        .OrderBy(file => file, StringComparer.OrdinalIgnoreCase).ToArray();
                    var folders = recursive
                        ? Directory.EnumerateDirectories(root, "*", options).Select(PlaylistAudioDecoder.DisplayPath).ToArray()
                        : Array.Empty<string>();
                    return (tracks, folders, null);
                }
                catch (Exception error) { return (Array.Empty<string>(), Array.Empty<string>(), error); }
            });
        }

        void StartTrack(int index, bool rememberPrevious = true)
        {
            if (!Enabled || index < 0 || index >= _tracks.Length) return;
            if (_shuffle && rememberPrevious && _index >= 0 && _index != index)
                _shuffleHistory.Push(_index);
            StopTrack();
            _index = index;
            int visibleIndex = Array.IndexOf(_filteredTracks, index);
            if (visibleIndex >= 0) _page = (_visibleFolders.Length + visibleIndex) / PageSize;
            _playedInShuffle.Add(index);
            string path = _tracks[index];
            _currentName = Path.GetFileNameWithoutExtension(path);
            _status = "Playlist.Loading";
            _decodeCancellation = new CancellationTokenSource();
            var token = _decodeCancellation.Token;
            _decode = Task.Run<(PlaylistAudioDecoder.Track, Exception)>(() =>
            {
                try { return (PlaylistAudioDecoder.Decode(path, token), null); }
                catch (OperationCanceledException) { return (null, null); }
                catch (Exception error) { return (null, error); }
            });
        }

        void PlayDecoded(PlaylistAudioDecoder.Track track)
        {
            if (_source == null)
            {
                var audioObject = new GameObject("UltimateMenu.PlaylistAudio");
                audioObject.transform.SetParent(transform, false);
                _source = audioObject.AddComponent<AudioSource>();
                _source.playOnAwake = false;
                _source.spatialBlend = 0f;
                _source.ignoreListenerVolume = true;
                _source.ignoreListenerPause = true;
                _source.priority = 0;
                _source.volume = _volume;
                _source.pitch = _speed;
                _source.mute = _muted;
            }
            _clip = AudioClip.Create(_currentName, track.Samples.Length / track.Channels, track.Channels, track.Rate, false);
            if (_clip == null || !_clip.SetData(track.Samples, 0))
            {
                StopTrack();
                _status = "Playlist.Error";
                return;
            }
            _source.clip = _clip;
            if (track.Artwork != null)
            {
                _artwork = new Texture2D(2, 2);
                if (!_artwork.LoadImage(track.Artwork, true)) { Destroy(_artwork); _artwork = null; }
            }
            _status = "";
            Play();
        }

        void Play()
        {
            if (!Enabled) return;
            if (_clip == null)
            {
                if (_decode == null && _tracks.Length > 0)
                {
                    int first = _shuffle ? UnityEngine.Random.Range(0, _tracks.Length)
                        : _index >= 0 ? _index : _filteredTracks.Length > 0 ? _filteredTracks[0] : 0;
                    StartTrack(first);
                }
                return;
            }
            _source.Play();
            _playing = true;
        }

        void StopTrack()
        {
            _decodeCancellation?.Cancel();
            _decodeCancellation?.Dispose();
            _decodeCancellation = null;
            _decode = null;
            _playing = false;
            _paused = false;
            if (_source != null) { _source.Stop(); _source.clip = null; }
            if (_clip != null) Destroy(_clip);
            _clip = null;
            if (_artwork != null) Destroy(_artwork);
            _artwork = null;
            _currentName = "";
            if (_status == "Playlist.Loading") _status = "";
        }

        bool _paused;

        void TogglePlayback()
        {
            if (!Enabled) return;
            if (_playing)
            {
                _source.Pause();
                _playing = false;
                _paused = true;
            }
            else if (_paused)
            {
                _source.UnPause();
                _playing = true;
                _paused = false;
            }
            else Play();
        }

        void Skip(int direction, bool automatic = false)
        {
            if (!Enabled || _tracks.Length == 0) return;
            if (direction < 0 && _clip != null && _source.time > 3f)
            {
                Seek(0f);
                return;
            }
            if (direction < 0 && _shuffle && _shuffleHistory.Count > 0)
            {
                StartTrack(_shuffleHistory.Pop(), false);
                return;
            }
            if (_shuffle && direction > 0)
            {
                int[] remaining = Enumerable.Range(0, _tracks.Length)
                    .Where(index => !_playedInShuffle.Contains(index) && !_failedTracks.Contains(index)).ToArray();
                if (remaining.Length == 0 && (!automatic || _repeat))
                {
                    _playedInShuffle.Clear();
                    remaining = Enumerable.Range(0, _tracks.Length)
                        .Where(index => !_failedTracks.Contains(index) && (index != _index || _tracks.Length == 1)).ToArray();
                }
                if (remaining.Length > 0)
                {
                    StartTrack(remaining[UnityEngine.Random.Range(0, remaining.Length)]);
                    return;
                }
            }
            else
            {
                int next = _index < 0 ? 0 : _index + direction;
                for (int scanned = 0; scanned < _tracks.Length; scanned++, next += direction)
                {
                    if (next < 0 || next >= _tracks.Length)
                    {
                        if (automatic && !_repeat) break;
                        next = (next + _tracks.Length) % _tracks.Length;
                    }
                    if (_failedTracks.Contains(next)) continue;
                    StartTrack(next);
                    return;
                }
            }
            StopTrack();
            _index = -1;
        }

        void Seek(float seconds)
        {
            if (_clip != null)
                _source.timeSamples = Mathf.Clamp(Mathf.RoundToInt(seconds * _clip.frequency), 0, _clip.samples - 1);
        }

        static string Clock(float seconds) => TimeSpan.FromSeconds(seconds).ToString(@"m\:ss");

        void FilterTracks()
        {
            string query = _search.Trim();
            var folders = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            var tracks = new List<int>();
            if (query.Length == 0)
            {
                foreach (string folder in _folders)
                {
                    string relative = Path.GetRelativePath(_browseFolder, folder);
                    if (relative != "." && relative != ".." && !Path.IsPathRooted(relative)
                        && relative.IndexOfAny(PathSeparators) < 0)
                        folders.Add(relative);
                }
            }
            for (int index = 0; index < _tracks.Length; index++)
            {
                string path = _tracks[index];
                if (Path.GetFileNameWithoutExtension(path).IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                string relative = Path.GetRelativePath(_browseFolder, path);
                int separator = relative.IndexOfAny(PathSeparators);
                if (Path.IsPathRooted(relative) || (separator >= 0 && relative.Substring(0, separator) == ".."))
                    continue;
                if (separator < 0) tracks.Add(index);
                else folders.Add(relative.Substring(0, separator));
            }
            _visibleFolders = folders.ToArray();
            _filteredTracks = tracks.ToArray();
            _page = 0;
        }

        int _shownPages = 1;
        string _shownStatus = "";
        bool _shownLibrary;

        void DrawPage(MenuUI ui)
        {
            // Decided during Layout only: the number of controls must stay the same until the end of the frame.
            if (Event.current.type == EventType.Layout)
            {
                _shownLibrary = _tracks.Length > 0;
                _shownStatus = _choosing ? "Playlist.Choosing" : !Enabled ? "Playlist.Enable"
                    : _folder.Length == 0 && _status.Length == 0 ? "Playlist.ChooseHint" : _status;
            }
            DrawFolder(ui);
            if (_shownLibrary)
            {
                DrawPlayer(ui);
                DrawLibrary(ui);
            }
            DrawOptions(ui);
        }

        void DrawFolder(MenuUI ui)
        {
            ui.BeginCard();
            string path = _folder.Trim().Trim('"').TrimEnd(PathSeparators);
            string name = path.Length == 0 ? I18n.T("Playlist.Folder") : Path.GetFileName(path);
            if (name.Length == 0) name = path; // a whole drive has no name
            ui.PlaylistFolder(name);
            if (_shownStatus.Length > 0) ui.Label(I18n.T(_shownStatus), Theme.Dim, 9);
            if (ui.Btn(I18n.T("Playlist.Choose"), path.Length == 0 ? ui.TA : ui.TB3, path.Length == 0 ? Color.white : Theme.Text) && !_choosing) ChooseFolder();
            ui.EndCard();
        }

        void DrawPlayer(MenuUI ui)
        {
            ui.BeginCard();
            Rect header = GUILayoutUtility.GetRect(0f, 42f * UI.Scale, GUILayout.ExpandWidth(true));
            float position = _clip != null ? _source.time : 0f;
            float duration = _clip != null ? _clip.length : 0f;
            if (Event.current.type == EventType.Repaint)
            {
                if (_artwork != null)
                {
                    float size = header.height;
                    GUI.DrawTexture(new Rect(header.x, header.y, size, size), _artwork, ScaleMode.ScaleToFit);
                    header.xMin += size + 8f * UI.Scale;
                }
                string clock = Clock(position) + " / " + Clock(duration);
                var clockStyle = UI.Sty(Theme.Dim, 10, false, TextAnchor.MiddleRight);
                clockStyle.wordWrap = false;
                GUI.Label(header, clock, clockStyle);
                header.xMax -= clockStyle.CalcSize(new GUIContent(clock)).x + 8f * UI.Scale;
                var titleStyle = new GUIStyle(UI.Sty(Theme.Text, 11, true, TextAnchor.MiddleLeft)) { clipping = TextClipping.Clip, wordWrap = false };
                GUI.Label(header, string.IsNullOrEmpty(_currentName) ? I18n.T("Playlist.NoTrack") : _currentName, titleStyle);
            }
            float target = ui.PlaylistProgress(position, Mathf.Max(duration, .01f));
            if (_clip != null && !Mathf.Approximately(target, position)) Seek(target);
            ui.Space(6);
            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (ui.PlaylistIconButton("Arrow", I18n.T("Playlist.Previous"))) Skip(-1);
            ui.Space(10);
            if (ui.PlaylistIconButton(_playing ? "Pause" : "Play", I18n.T(_playing ? "Playlist.Pause" : "Playlist.Play"))) TogglePlayback();
            ui.Space(10);
            if (ui.PlaylistIconButton("Stop", I18n.T("Playlist.Stop"))) StopTrack();
            ui.Space(10);
            if (ui.PlaylistIconButton("Arrow", I18n.T("Playlist.Next"), angle: 180f)) Skip(1);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            ui.Space(6);
            float volume = ui.PlaylistVolume(_volume, ref _muted);
            if (volume != _volume) MenuPrefs.SetFloat(Pref + "Volume", _volume = volume);
            ApplySound();
            ui.EndCard();
        }

        void ApplySound()
        {
            if (_source == null) return;
            _source.volume = _volume; _source.pitch = _speed; _source.mute = _muted;
        }

        void DrawLibrary(MenuUI ui)
        {
            ui.BeginCard();
            string search = ui.TextField(_search, hint: I18n.T("Playlist.Search"));
            if (search != _search)
            {
                _search = search;
                FilterTracks();
            }
            bool hasParent = _tracks.Length > 0 && !string.Equals(
                Path.GetFullPath(_browseFolder).TrimEnd(PathSeparators),
                Path.GetFullPath(_libraryRoot).TrimEnd(PathSeparators), StringComparison.OrdinalIgnoreCase);
            int count = _visibleFolders.Length + _filteredTracks.Length;
            int first = _page * PageSize;
            int rows = Mathf.Clamp(count - first, 0, PageSize) + (hasParent ? 1 : 0);
            float height = 29f * UI.Scale;
            Rect library = GUILayoutUtility.GetRect(0f, Mathf.Max(1, rows) * height, GUILayout.ExpandWidth(true));
            int capacity = Mathf.Max(0, Mathf.RoundToInt(library.height / height));
            int row = 0;
            if (hasParent && row < capacity)
            {
                if (ui.PlaylistLibraryRow(new Rect(library.x, library.y, library.width, height), I18n.T("Playlist.Back"), false, 0f))
                {
                    _pendingBrowseFolder = Path.GetDirectoryName(_browseFolder);
                }
                row++;
            }
            if (count == 0 && row < capacity)
                GUI.Label(new Rect(library.x, library.y + row * height, library.width, height), I18n.T("Playlist.NoMatches"), UI.Sty(Theme.Dim, 9));
            for (int i = first; i < Mathf.Min(first + PageSize, count) && row < capacity; i++, row++)
            {
                Rect rect = new Rect(library.x, library.y + row * height, library.width, height);
                if (i < _visibleFolders.Length)
                {
                    string folder = _visibleFolders[i];
                    if (ui.PlaylistLibraryRow(rect, folder, false, 180f))
                    {
                        _pendingBrowseFolder = Path.Combine(_browseFolder, folder);
                    }
                }
                else
                {
                    int index = _filteredTracks[i - _visibleFolders.Length];
                    if (ui.PlaylistLibraryRow(rect, Path.GetFileNameWithoutExtension(_tracks[index]), index == _index))
                        StartTrack(index);
                }
            }
            int pageCount = Mathf.Max(1, (count + PageSize - 1) / PageSize);
            // Decided during Layout only: a search typed in the same event must not change the number of rows.
            if (Event.current.type == EventType.Layout) _shownPages = pageCount;
            if (_shownPages > 1) _page = ui.PlaylistPager(Mathf.Min(_page, pageCount - 1), pageCount);
            ui.EndCard();
        }

        void DrawOptions(MenuUI ui)
        {
            ui.ExpandableSection(I18n.T("Playlist.Options"), "", ref _optionsOpen, () =>
            {
                float speed = ui.Slider(I18n.T("Playlist.Speed"), _speed, .5f, 2f, "0.00×");
                if (speed != _speed) { MenuPrefs.SetFloat(Pref + "Speed", _speed = speed); ApplySound(); }
                bool shuffle = ui.Toggle(I18n.T("Playlist.Shuffle"), _shuffle);
                if (shuffle != _shuffle)
                {
                    MenuPrefs.SetInt(Pref + "Shuffle", (_shuffle = shuffle) ? 1 : 0);
                    _playedInShuffle.Clear();
                    _shuffleHistory.Clear();
                    if (_index >= 0) _playedInShuffle.Add(_index);
                }
                bool repeat = ui.Toggle(I18n.T("Playlist.Repeat"), _repeat);
                if (repeat != _repeat) MenuPrefs.SetInt(Pref + "Repeat", (_repeat = repeat) ? 1 : 0);
                bool recursive = ui.Toggle(I18n.T("Playlist.Recursive"), _recursive);
                bool refresh = ui.Btn(I18n.T("Playlist.Scan"), ui.TB3, Theme.Text);
                if (recursive == _recursive && !refresh) return;
                _recursive = recursive;
                MenuPrefs.SetInt(Pref + "Recursive", _recursive ? 1 : 0);
                if (_folder.Length > 0) RefreshTracks();
            });
        }

        void OnDisable() => StopTrack();

        void OnDestroy()
        {
            StopTrack();
            if (_source != null) Destroy(_source.gameObject);
        }
    }

    // Buttons and bars of the music page.
    public partial class MenuUI
    {
        // Converts playback time into a progress value for the menu.
        internal float PlaylistProgress(float time, float duration) =>
            DrawStyledSlider(time, 0f, duration, "Playlist.Progress");

        internal void PlaylistFolder(string name)
        {
            Rect row = GUILayoutUtility.GetRect(GUIContent.none, UI.RowStyle, GUILayout.ExpandWidth(true), GUILayout.Height(26f * UI.Scale));
            float size = 18f * UI.Scale;
            DrawMenuIcon(new Rect(row.x, row.center.y - size * .5f, size, size), NavigationIcon("Folder"));
            row.xMin += size + 10f * UI.Scale;
            var style = new GUIStyle(UI.Sty(Theme.Text, 11, true, TextAnchor.MiddleLeft)) { clipping = TextClipping.Clip, wordWrap = false };
            GUI.Label(row, name, style);
        }

        internal bool PlaylistLibraryRow(Rect rect, string text, bool selected, float? arrow = null)
        {
            if (selected || rect.Contains(Event.current.mousePosition))
                UI.DrawRounded(rect, selected ? Theme.BG3 : Theme.BG2, Mathf.RoundToInt(6f * UI.Scale));
            Rect label = rect;
            label.xMin += 8f * UI.Scale;
            if (arrow.HasValue)
            {
                float size = 13f * UI.Scale;
                DrawMenuIcon(new Rect(label.x, rect.center.y - size * .5f, size, size),
                    NavigationIcon(arrow.Value == 180f ? "Folder" : "Arrow"));
                label.xMin += size + 8f * UI.Scale;
            }
            var style = new GUIStyle(UI.Sty(Theme.Text, 9)) { clipping = TextClipping.Clip, wordWrap = false };
            GUI.Label(label, text, style);
            return ControlButton(rect, new GUIContent("", text), GUIStyle.none);
        }

        internal float PlaylistVolume(float value, ref bool muted)
        {
            GUILayout.BeginHorizontal();
            float size = 26f * UI.Scale;
            Rect icon = GUILayoutUtility.GetRect(size, size, GUILayout.ExpandWidth(false));
            DrawMenuIcon(icon, NavigationIcon("Sound"));
            float volume = DrawStyledSlider(value, 0f, 1f, "Playlist.Volume", rowHeight: size);
            GUI.Label(GUILayoutUtility.GetRect(49f * UI.Scale, size, GUILayout.Width(49f * UI.Scale)), volume.ToString("0%"), UI.Sty(Theme.Text, 10, false, TextAnchor.MiddleRight));
            GUILayout.Space(10f * UI.Scale);
            float switchWidth = 44f * UI.Scale;
            Rect cell = GUILayoutUtility.GetRect(switchWidth, size, GUILayout.Width(switchWidth));
            Rect toggle = new Rect(cell.x, cell.center.y - 11f * UI.Scale, switchWidth, 22f * UI.Scale);
            DrawSwitchAt(toggle, !muted);
            if (ControlButton(toggle, new GUIContent("", I18n.T("Playlist.Sound")), GUIStyle.none)) muted = !muted;
            GUILayout.EndHorizontal();
            return volume;
        }

        internal int PlaylistPager(int page, int count)
        {
            float size = 32f * UI.Scale;
            Rect row = GUILayoutUtility.GetRect(GUIContent.none, UI.RowStyle, GUILayout.ExpandWidth(true), GUILayout.Height(size));
            GUI.Label(row, (page + 1) + " / " + count, UI.Sty(Theme.Text, 10, false, TextAnchor.MiddleCenter));
            int id = GUIUtility.GetControlID(FocusType.Passive), next = page;
            if (IconButton(new Rect(row.x, row.y, size, size), NavigationIcon("Arrow"), I18n.T("Playlist.Previous"))) next = Mathf.Max(0, page - 1);
            if (IconButton(new Rect(row.xMax - size, row.y, size, size), NavigationIcon("Arrow"), I18n.T("Playlist.Next"), 180f)) next = Mathf.Min(count - 1, page + 1);
            // In the headset the press arrives while the page is being measured: the rows above must stay the same until they are drawn.
            if (next != page && Event.current.type == EventType.Layout) { _pagerId = id; _pagerNext = next; return page; }
            if (_pagerId == id && Event.current.type == EventType.Repaint) { _pagerId = null; return Mathf.Clamp(_pagerNext, 0, count - 1); }
            return next;
        }
        int? _pagerId; int _pagerNext;

        internal bool PlaylistIconButton(string icon, string tooltip, float angle = 0f)
        {
            float size = 36f * UI.Scale;
            Rect rect = GUILayoutUtility.GetRect(size, size, GUILayout.ExpandWidth(false));
            return IconButton(rect, NavigationIcon(icon), tooltip, angle);
        }
    }
}
#endregion

#region PlaylistAudioDecoder
namespace UltimateMenu
{
    using System;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Threading;

    // Decodes local audio files through Windows for playback in Unity.
    internal static class PlaylistAudioDecoder
    {
        const int AudioStream = -3;
        const int AllStreams = -2;
        static readonly Guid MajorType = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        static readonly Guid Subtype = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        static readonly Guid Audio = new Guid("73647561-0000-0010-8000-00aa00389b71");
        static readonly Guid Pcm = new Guid("00000001-0000-0010-8000-00aa00389b71");
        static readonly Guid BitsPerSample = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");

        internal sealed class Track
        {
            public readonly float[] Samples;
            public readonly int Channels, Rate;
            public readonly byte[] Artwork;
            public Track(float[] samples, int channels, int rate, byte[] artwork)
            {
                Samples = samples;
                Channels = channels;
                Rate = rate;
                Artwork = artwork;
            }
        }

        [DllImport("mfplat.dll")] static extern int MFStartup(int version, int flags);
        [DllImport("mfplat.dll")] static extern int MFShutdown();
        [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out IntPtr type);
        [DllImport("mfplat.dll")] static extern int MFCreateWaveFormatExFromMFMediaType(IntPtr type, out IntPtr format, out int size, int flags);
        [DllImport("mfplat.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int MFCreateFile(int access, int openMode, int flags, string path, out IntPtr stream);
        [DllImport("mfreadwrite.dll")]
        static extern int MFCreateSourceReaderFromByteStream(IntPtr stream, IntPtr attributes, out IntPtr reader);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int StreamSelection(IntPtr self, int stream, int selected);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetType(IntPtr self, int stream, IntPtr reserved, IntPtr type);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetMediaType(IntPtr self, int stream, out IntPtr type);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetGuid(IntPtr self, ref Guid key, ref Guid value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetUInt(IntPtr self, ref Guid key, int value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ReadSample(IntPtr self, int stream, int control, out int actual, out int flags, out long timestamp, out IntPtr sample);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetBuffer(IntPtr self, out IntPtr buffer);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int LockBuffer(IntPtr self, out IntPtr data, out int capacity, out int length);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int UnlockBuffer(IntPtr self);

        static T Method<T>(IntPtr instance, int slot) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size));

        static void Check(int result) { if (result < 0) Marshal.ThrowExceptionForHR(result); }
        static void Release(IntPtr value) { if (value != IntPtr.Zero) Marshal.Release(value); }

        internal static string ExtendedPath(string path)
        {
            path = Path.GetFullPath(path);
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
            return path.StartsWith(@"\\", StringComparison.Ordinal)
                ? @"\\?\UNC\" + path.Substring(2) : @"\\?\" + path;
        }

        internal static string DisplayPath(string path)
        {
            if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + path.Substring(8);
            return path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path.Substring(4) : path;
        }

        // Decodes the selected file into audio samples before Unity starts playback.
        internal static Track Decode(string path, CancellationToken cancellation)
        {
            Check(MFStartup(0x00020070, 0));
            IntPtr stream = IntPtr.Zero, reader = IntPtr.Zero, requested = IntPtr.Zero, actual = IntPtr.Zero, format = IntPtr.Zero;
            try
            {
                cancellation.ThrowIfCancellationRequested();
                path = Path.GetFullPath(path);
                string nativePath = ExtendedPath(path);
                if (!File.Exists(nativePath)) throw new FileNotFoundException("Playlist file unavailable", path);
                Check(MFCreateFile(1, 0, 0, nativePath, out stream));
                Check(MFCreateSourceReaderFromByteStream(stream, IntPtr.Zero, out reader));
                var select = Method<StreamSelection>(reader, 4);
                Check(select(reader, AllStreams, 0));
                Check(select(reader, AudioStream, 1));
                Check(MFCreateMediaType(out requested));
                var setGuid = Method<SetGuid>(requested, 24);
                Guid key = MajorType, value = Audio;
                Check(setGuid(requested, ref key, ref value));
                key = Subtype; value = Pcm;
                Check(setGuid(requested, ref key, ref value));
                key = BitsPerSample;
                Check(Method<SetUInt>(requested, 21)(requested, ref key, 16));
                Check(Method<SetType>(reader, 7)(reader, AudioStream, IntPtr.Zero, requested));
                Check(Method<GetMediaType>(reader, 6)(reader, AudioStream, out actual));
                Check(MFCreateWaveFormatExFromMFMediaType(actual, out format, out int size, 0));
                if (size < 16 || Marshal.ReadInt16(format, 14) != 16)
                    throw new InvalidDataException("Expected 16-bit PCM");
                int channels = Marshal.ReadInt16(format, 2), rate = Marshal.ReadInt32(format, 4);
                if (channels < 1 || channels > 8 || rate < 8000 || rate > 192000)
                    throw new InvalidDataException("Unsupported audio format");

                using var pcm = new MemoryStream();
                byte[] chunk = Array.Empty<byte>();
                var read = Method<ReadSample>(reader, 9);
                while (true)
                {
                    cancellation.ThrowIfCancellationRequested();
                    Check(read(reader, AudioStream, 0, out _, out int flags, out _, out IntPtr sample));
                    try
                    {
                        if ((flags & 0x30) != 0) throw new InvalidDataException("Audio format changed while decoding");
                        if (sample != IntPtr.Zero)
                        {
                            Check(Method<GetBuffer>(sample, 41)(sample, out IntPtr buffer));
                            try
                            {
                                Check(Method<LockBuffer>(buffer, 3)(buffer, out IntPtr data, out _, out int length));
                                try
                                {
                                    if (length < 0 || pcm.Length + length > 96 * 1024 * 1024)
                                        throw new InvalidDataException("Audio exceeds the decoded memory limit");
                                    if (chunk.Length < length) chunk = new byte[length];
                                    Marshal.Copy(data, chunk, 0, length);
                                    pcm.Write(chunk, 0, length);
                                }
                                finally { Method<UnlockBuffer>(buffer, 4)(buffer); }
                            }
                            finally { Release(buffer); }
                        }
                    }
                    finally { Release(sample); }
                    if ((flags & 2) != 0) break;
                }
                int sampleCount = (int)pcm.Length / 2;
                if (sampleCount == 0 || pcm.Length % (channels * 2) != 0)
                    throw new InvalidDataException("Empty or incomplete audio");
                var samples = new float[sampleCount];
                byte[] bytes = pcm.GetBuffer();
                for (int i = 0; i < samples.Length; i++)
                {
                    if ((i & 0xffff) == 0) cancellation.ThrowIfCancellationRequested();
                    samples[i] = unchecked((short)(bytes[i * 2] | bytes[i * 2 + 1] << 8)) / 32768f;
                }
                return new Track(samples, channels, rate, ReadArtwork(nativePath));
            }
            finally
            {
                if (format != IntPtr.Zero) Marshal.FreeCoTaskMem(format);
                Release(actual);
                Release(requested);
                Release(reader);
                Release(stream);
                MFShutdown();
            }
        }

        static byte[] ReadArtwork(string path)
        {
            const int limit = 4 * 1024 * 1024;
            try
            {
                using (var reader = new BinaryReader(File.OpenRead(path)))
                {
                    byte[] header = reader.ReadBytes(10);
                    if (header.Length == 10 && header[0] == 'I' && header[1] == 'D' && header[2] == '3'
                        && (header[3] == 3 || header[3] == 4) && (header[5] & 0xc0) == 0)
                    {
                        int size = ReadId3Size(header, 6, true);
                        if (size > 0 && size <= limit)
                        {
                            byte[] tag = reader.ReadBytes(size);
                            for (int offset = 0; offset + 10 <= tag.Length;)
                            {
                                int length = ReadId3Size(tag, offset + 4, header[3] == 4);
                                int data = offset + 10;
                                if (length <= 0 || length > tag.Length - data) break;
                                if (tag[offset] == 'A' && tag[offset + 1] == 'P'
                                    && tag[offset + 2] == 'I' && tag[offset + 3] == 'C' && tag[offset + 9] == 0)
                                {
                                    int end = data + length;
                                    int mimeEnd = Array.IndexOf(tag, (byte)0, data + 1, length - 1);
                                    if (mimeEnd > data && mimeEnd + 2 < end)
                                    {
                                        int image = mimeEnd + 2;
                                        int step = tag[data] == 1 || tag[data] == 2 ? 2 : 1;
                                        while (image + step <= end && (tag[image] != 0 || step == 2 && tag[image + 1] != 0)) image += step;
                                        image += step;
                                        if (image < end) return new ReadOnlySpan<byte>(tag, image, end - image).ToArray();
                                    }
                                }
                                offset = data + length;
                            }
                        }
                    }
                }
                string directory = Path.GetDirectoryName(path);
                foreach (string name in new[] { "cover.jpg", "cover.png", "folder.jpg", "folder.png" })
                {
                    var file = new FileInfo(Path.Combine(directory, name));
                    if (file.Exists && file.Length > 0 && file.Length <= limit) return File.ReadAllBytes(file.FullName);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        static int ReadId3Size(byte[] bytes, int offset, bool syncSafe)
        {
            int shift = syncSafe ? 7 : 8;
            int result = 0;
            for (int i = 0; i < 4; i++)
                result = (result << shift) | (bytes[offset + i] & (syncSafe ? 127 : 255));
            return result;
        }
    }
}
#endregion

#region FolderPicker
namespace UltimateMenu
{
    using System;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Threading;

    // Opens the Windows "choose a folder" window without stopping the game.
    internal static class FolderPicker
    {
        static readonly Guid DialogClass = new Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7");
        static readonly Guid DialogInterface = new Guid("D57C7288-D4AD-4768-BE02-9D969532D960");
        static readonly Guid ItemInterface = new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");
        const uint PickFolders = 0x20, FileSystemOnly = 0x40, KeepDirectory = 0x8, PathMustExist = 0x800, PathName = 0x80058000;
        const int Cancelled = unchecked((int)0x800704C7), ModeAlreadySet = unchecked((int)0x80010106);

        [DllImport("ole32.dll")] static extern int CoInitializeEx(IntPtr reserved, uint flags);
        [DllImport("ole32.dll")] static extern void CoUninitialize();
        [DllImport("ole32.dll")] static extern int CoCreateInstance(in Guid clsid, IntPtr outer, uint context, in Guid iid, out IntPtr instance);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr context, in Guid iid, out IntPtr item);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ShowWindow(IntPtr self, IntPtr owner);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetFlags(IntPtr self, uint flags);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetFlags(IntPtr self, out uint flags);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetItem(IntPtr self, IntPtr item);
        [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)] delegate int SetText(IntPtr self, string text);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetItem(IntPtr self, out IntPtr item);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetName(IntPtr self, uint kind, out IntPtr name);

        // Slots follow the Windows interface declarations, including the three IUnknown methods.
        static T Method<T>(IntPtr instance, int slot) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size));
        static void Check(int result) { if (result < 0) Marshal.ThrowExceptionForHR(result); }

        static int _open;
        static volatile string _chosen;
        static volatile Exception _error;
        internal static bool IsOpen => _open != 0;

        internal static void Open(string title, string startFolder)
        {
            if (Interlocked.Exchange(ref _open, 1) != 0) return;
            _chosen = null; _error = null;
            // Windows only keeps the window above the game when it knows which window asked for it.
            IntPtr owner = GetForegroundWindow();
            GetWindowThreadProcessId(owner, out uint process);
            if (process != GetCurrentProcessId()) owner = IntPtr.Zero;
            var thread = new Thread(() =>
            {
                try { _chosen = Ask(owner, title, startFolder); }
                catch (Exception error) { _error = error; }
                finally { Interlocked.Exchange(ref _open, 0); }
            }) { IsBackground = true, Name = "UltimateMenu folder" };
            thread.TrySetApartmentState(ApartmentState.STA); // the Windows dialog refuses any other kind of thread
            thread.Start();
        }

        // Gives the answer once. Null while the window is open, or when it was closed without a choice.
        internal static string TakeResult(out Exception error)
        {
            error = null;
            if (IsOpen) return null;
            error = _error; _error = null;
            string chosen = _chosen; _chosen = null;
            return chosen;
        }

        static string Ask(IntPtr owner, string title, string startFolder)
        {
            int apartment = CoInitializeEx(IntPtr.Zero, 2);
            if (apartment != ModeAlreadySet) Check(apartment);
            IntPtr dialog = IntPtr.Zero, start = IntPtr.Zero, item = IntPtr.Zero, name = IntPtr.Zero;
            try
            {
                Check(CoCreateInstance(DialogClass, IntPtr.Zero, 1, DialogInterface, out dialog));
                Check(Method<GetFlags>(dialog, 10)(dialog, out uint flags));
                Check(Method<SetFlags>(dialog, 9)(dialog, flags | PickFolders | FileSystemOnly | KeepDirectory | PathMustExist));
                Method<SetText>(dialog, 17)(dialog, title);
                if (!string.IsNullOrEmpty(startFolder) && Directory.Exists(startFolder)
                    && SHCreateItemFromParsingName(startFolder, IntPtr.Zero, ItemInterface, out start) >= 0)
                    Method<SetItem>(dialog, 12)(dialog, start);
                int result = Method<ShowWindow>(dialog, 3)(dialog, owner);
                if (result == Cancelled) return null;
                Check(result);
                Check(Method<GetItem>(dialog, 20)(dialog, out item));
                Check(Method<GetName>(item, 5)(item, PathName, out name));
                return Marshal.PtrToStringUni(name);
            }
            finally
            {
                if (name != IntPtr.Zero) Marshal.FreeCoTaskMem(name);
                if (item != IntPtr.Zero) Marshal.Release(item);
                if (start != IntPtr.Zero) Marshal.Release(start);
                if (dialog != IntPtr.Zero) Marshal.Release(dialog);
                if (apartment >= 0) CoUninitialize();
            }
        }
    }
}
#endregion
