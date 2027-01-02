// Maps VR pointer and keyboard input to the menu's IMGUI controls.

using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace UltimateMenu
{
    public partial class MenuUI
    {
        sealed class VrScroll
        {
            public string Key;
            public Vector2 Position;
            public Rect Viewport;
            public VrScroll Parent;
        }
        sealed class VrControl
        {
            public string Key;
            public Rect Rect;
            public bool Slider;
            public VrScroll Scroll;
        }
        readonly List<VrControl> _vrControls = new List<VrControl>();
        readonly List<VrScroll> _vrScrollViews = new List<VrScroll>();
        readonly Dictionary<string, int> _vrOccurrences = new Dictionary<string, int>();
        readonly Dictionary<string, Vector2> _vrScrollRequests = new Dictionary<string, Vector2>();
        readonly Stack<VrScroll> _vrScrollStack = new Stack<VrScroll>();
        bool _vrInDraw, _vrKeyboardDrawing, _vrEnsureVisible;
        // The VR panel keeps its picture: while nothing is touched, 30 new ones per second are enough.
        const float VrIdleStep = .03f, VrBusyTime = .6f;
        float _vrNextDraw, _vrBusyUntil;
        int _vrDrawFrame = -1;
        bool _vrSkipDraw;
        string _vrDrawnFocus;
        bool KeepVrPicture(GorillaInterface vr)
        {
            if (_vrDrawFrame == Time.frameCount) return _vrSkipDraw; // one answer for all the events of a frame
            _vrDrawFrame = Time.frameCount;
            float now = Time.unscaledTime;
            if (_vrPress != null || _vrAdjustKey != null || _vrPointerSlider != null || _vrTextTarget != null || _vrScrollRequests.Count > 0
                || _vrInertiaScroll != null || _vrSlideScroll != null || _vrSlidePress != null || _vrEnsureVisible || _pendingNav.HasValue || vr.TutorialActive)
                _vrBusyUntil = now + VrBusyTime;
            _vrSkipDraw = _menuLayoutReady && _menuLayoutCast && _vrMenuTexture != null && _vrMenuTexture.IsCreated()
                && _vrMenuTexture.width == Mathf.Max(1, Screen.width) && _vrMenuTexture.height == Mathf.Max(1, Screen.height)
                && _vrFocus == _vrDrawnFocus && now >= _vrBusyUntil && now < _vrNextDraw;
            if (!_vrSkipDraw) { _vrNextDraw = now + VrIdleStep; _vrDrawnFocus = _vrFocus; }
            return _vrSkipDraw;
        }
        string _vrFocus, _vrPress, _vrAdjustKey, _vrKeyboardTarget, _vrTextTarget, _vrTextResult;
        string _vrKeyboardValue = "";
        bool _vrUpper = true;
        int _vrAdjustment;
        string _vrPointerSlider;
        float _vrPointerRatio, _vrTouchStartX, _vrTouchStartRatio;
        bool _vrRelativeSlider, _vrTouchSliderInitialized;
        internal bool VrSliderCaptured => _vrPointerSlider != null;
        string _vrSnapKey;
        bool VrActive => _vrInDraw && GorillaInterface.Instance != null && GorillaInterface.Instance.CastRequested;
        bool VrCanSelect => VrActive && (_vrKeyboardTarget == null || _vrKeyboardDrawing);

        internal void CancelVrInput()
        {
            if (_vrKeyboardTarget == "@rebind") { WaitingKey = false; RebindTarget = null; }
            _vrPress = _vrAdjustKey = _vrKeyboardTarget = _vrTextTarget = null;
            _vrAdjustment = 0; _vrScrollRequests.Clear();
            CancelVrSlide();
            _vrPointerSlider = null;
            _vrSnapKey = null;
        }
        // reach: how far next to a control still counts as on it.
        internal Vector2 AssistVrPointer(Vector2 raw, float reach = 0f)
        {
            VrControl direct = null, previous = null, closest = null; float best = reach * UI.Scale;
            Rect previousVisible = default;
            for (int i = _vrControls.Count - 1; i >= 0; i--)
            {
                var candidate = _vrControls[i];
                Rect visible = candidate.Rect;
                for (var scope = candidate.Scroll; scope != null; scope = scope.Parent)
                    visible = Rect.MinMaxRect(Mathf.Max(visible.xMin, scope.Viewport.xMin), Mathf.Max(visible.yMin, scope.Viewport.yMin),
                        Mathf.Min(visible.xMax, scope.Viewport.xMax), Mathf.Min(visible.yMax, scope.Viewport.yMax));
                if (visible.width <= 0f || visible.height <= 0f) continue;
                if (direct == null && visible.Contains(raw)) direct = candidate;
                if (reach > 0f)
                {
                    float away = Vector2.Distance(raw, new Vector2(Mathf.Clamp(raw.x, visible.xMin, visible.xMax), Mathf.Clamp(raw.y, visible.yMin, visible.yMax)));
                    if (away < best) { best = away; closest = candidate; }
                }
                if (candidate.Key == _vrSnapKey) { previous = candidate; previousVisible = visible; }
            }
            if (previous != null && !previous.Slider && (direct == null || direct == previous))
            {
                float margin = Mathf.Min(12f * UI.Scale, previousVisible.height * 0.2f);
                Rect release = Rect.MinMaxRect(previousVisible.xMin - margin, previousVisible.yMin - margin,
                    previousVisible.xMax + margin, previousVisible.yMax + margin);
                if (release.Contains(raw)) return previousVisible.center;
            }
            _vrSnapKey = null;
            if (direct == null) direct = closest;
            if (direct == null) return raw;
            if (direct.Slider) return new Vector2(Mathf.Clamp(raw.x, direct.Rect.xMin, direct.Rect.xMax - 1f), Mathf.Clamp(raw.y, direct.Rect.yMin, direct.Rect.yMax - 1f));
            Rect target = direct.Rect;
            for (var scope = direct.Scroll; scope != null; scope = scope.Parent)
                target = Rect.MinMaxRect(Mathf.Max(target.xMin, scope.Viewport.xMin), Mathf.Max(target.yMin, scope.Viewport.yMin),
                    Mathf.Min(target.xMax, scope.Viewport.xMax), Mathf.Min(target.yMax, scope.Viewport.yMax));
            _vrSnapKey = direct.Key;
            return target.center;
        }
        internal bool PointVr(Vector2 position, bool pressed, bool held, float scroll, bool touch = false)
        {
            if (!held || pressed) _vrPointerSlider = null;
            else if (_vrPointerSlider != null)
            {
                var captured = _vrControls.Find(control => control.Key == _vrPointerSlider && control.Slider);
                if (captured == null) { _vrPointerSlider = null; return false; }
                float x = (position.x - captured.Rect.x) / Mathf.Max(1f, captured.Rect.width);
                _vrPointerRatio = _vrRelativeSlider && _vrTouchSliderInitialized
                    ? Mathf.Clamp01(_vrTouchStartRatio + x - _vrTouchStartX) : Mathf.Clamp01(x);
                return true;
            }
            VrControl hit = null;
            for (int i = _vrControls.Count - 1; i >= 0; i--)
            {
                var control = _vrControls[i];
                if (!control.Rect.Contains(position)) continue;
                bool visible = true;
                for (var scope = control.Scroll; scope != null; scope = scope.Parent)
                    if (scope.Viewport.width <= 0f || !scope.Viewport.Contains(position)) { visible = false; break; }
                if (visible) { hit = control; break; }
            }
            if (Mathf.Abs(scroll) > 0.2f && !(pressed && held && hit != null && hit.Slider))
            {
                var viewport = ScrollAt(position);
                if (viewport != null)
                {
                    Vector2 target = _vrScrollRequests.TryGetValue(viewport.Key, out var pending) ? pending : viewport.Position;
                    target.y = Mathf.Max(0f, target.y - scroll * Time.unscaledDeltaTime * 450f);
                    _vrScrollRequests[viewport.Key] = target;
                }
            }
            if (hit == null) { _vrPointerSlider = null; _vrSnapKey = null; return false; }
            _vrFocus = hit.Key; _vrEnsureVisible = false;
            if (hit.Slider && held && pressed)
            {
                _vrPointerSlider = hit.Key;
                _vrTouchStartX = (position.x - hit.Rect.x) / Mathf.Max(1f, hit.Rect.width);
                _vrPointerRatio = Mathf.Clamp01(_vrTouchStartX);
                _vrRelativeSlider = touch;
                _vrTouchSliderInitialized = false;
            }
            else
            {
                _vrPointerSlider = null;
                if (pressed) _vrPress = hit.Key;
            }
            return true;
        }
        string _vrSlideScroll, _vrSlidePress;
        Vector2 _vrSlideStart, _vrSlideLast;
        bool _vrSliding, _vrSlideTouch; // a finger shakes more than a laser
        string _vrInertiaScroll;
        float _vrSlideVelocity, _vrInertiaVelocity, _vrSlideSampleTime, _vrInertiaExpected;
        int _vrInertiaFrame = -1;
        bool _vrInertiaHasExpected;
        internal bool UpdateVrSlide(Vector2 raw, bool pressed, bool held, bool touch = false)
        {
            if (pressed)
            {
                _vrSlideTouch = touch;
                _vrInertiaScroll = null; _vrSlideVelocity = 0f; _vrInertiaHasExpected = false;
                _vrSlideSampleTime = Time.unscaledTime;
                _vrSlideScroll = _vrSlidePress = null; _vrSliding = false;
                for (int i = _vrControls.Count - 1; i >= 0; i--)
                {
                    var control = _vrControls[i];
                    if (!control.Rect.Contains(raw)) continue;
                    bool visible = true;
                    for (var scope = control.Scroll; scope != null; scope = scope.Parent)
                        if (!scope.Viewport.Contains(raw)) visible = false;
                    if (!visible) continue;
                    if (control.Slider || touch && control.Scroll == null) return false; // nothing to scroll there: the finger presses at once
                    _vrSlideScroll = control.Scroll?.Key; _vrSlidePress = control.Key;
                    _vrSlideStart = _vrSlideLast = raw;
                    break;
                }
                if(_vrSlideScroll==null&&_vrSlidePress==null)
                {
                    var scope=ScrollAt(raw);
                    if(scope!=null)
                    {
                        _vrSlideScroll=scope.Key;
                        _vrSlideStart=_vrSlideLast=raw;
                    }
                }
            }
            if (_vrSlideScroll == null && _vrSlidePress == null) return false;
            if (!held)
            {
                bool shortPress = !_vrSliding;
                if (shortPress) _vrPress = _vrSlidePress;
                else if (!MenuStyle.FastInterface && _vrSliding && _vrSlideScroll != null && Time.unscaledTime - _vrSlideSampleTime < 0.1f && Mathf.Abs(_vrSlideVelocity) > 15f)
                {
                    _vrInertiaScroll = _vrSlideScroll; _vrInertiaVelocity = _vrSlideVelocity;
                    _vrInertiaFrame = -1; _vrInertiaHasExpected = false;
                }
                _vrSlideScroll = _vrSlidePress = null; _vrSliding = false;
                return true;
            }
            if (!_vrSliding && _vrSlideScroll != null && Mathf.Abs(raw.y - _vrSlideStart.y) >= (_vrSlideTouch ? 16f : 7f) * UI.Scale)
            {
                _vrSliding = true; _vrSnapKey = null; _vrPointerSlider = null;
                _vrSlideLast = _vrSlideStart;
            }
            if (_vrSliding && _vrSlideScroll != null)
            {
                VrScroll current = null;
                current=_vrScrollViews.Find(scope=>scope.Key==_vrSlideScroll);
                if (current == null) { _vrSlideScroll = _vrSlidePress = null; return true; }
                Vector2 value = _vrScrollRequests.TryGetValue(current.Key, out var pending) ? pending : current.Position;
                float dt = Mathf.Max(0.001f, Time.unscaledTime - _vrSlideSampleTime);
                float delta = -(raw.y - _vrSlideLast.y);
                _vrSlideVelocity = Mathf.Lerp(_vrSlideVelocity, Mathf.Clamp(delta / dt, -2200f, 2200f),
                    1f - Mathf.Exp(-dt / 0.04f));
                value.y = Mathf.Max(0f, value.y + delta);
                _vrScrollRequests[current.Key] = value;
            }
            _vrSlideLast = raw; _vrSlideSampleTime = Time.unscaledTime;
            return true;
        }
        internal void CancelVrSlide()
        {
            _vrInertiaScroll = null; _vrInertiaVelocity = _vrSlideVelocity = 0f; _vrInertiaHasExpected = false;
            _vrSlideScroll = _vrSlidePress = null; _vrSliding = false;
        }

        internal bool IsVrDragArea(Vector2 position)
            => new Rect(_rect.x, _rect.y, _rect.width - 64f * UI.Scale, 58f * UI.Scale).Contains(position);
        internal void ResetVrFocus()
        {
            CancelVrInput();
            string tab = _nav == -1 ? "Core.tab_home" : _nav == -2 ? "Core.tab_modes" : "Core.vr_settings";
            _vrFocus = _nav + ":button::" + I18n.T(tab) + ":0";
            _vrControls.Clear();
            _vrScrollViews.Clear();
        }
        // False on the home page: there is nothing left to go back to, so the menu closes.
        internal bool BackVr()
        {
            if (_vrKeyboardTarget != null) { CancelVrInput(); _vrFocus = null; return true; }
            if (_nav == -1) return false;
            _pendingNav = _nav >= 0 ? -2 : -1;
            return true;
        }
        string VrKey(string label)
        {
            label = label ?? "";
            _vrOccurrences.TryGetValue(label, out int occurrence);
            _vrOccurrences[label] = occurrence + 1;
            return _nav + ":" + label + ":" + occurrence;
        }
        string RegisterVrControl(Rect rect, string label, bool slider = false)
        {
            string key = VrKey(label);
            if (!VrCanSelect || !GUI.enabled) return key;
            if (Event.current.type == EventType.Repaint)
            {
                var screen = new Rect(GUIUtility.GUIToScreenPoint(rect.position), rect.size);
                _vrControls.Add(new VrControl { Key = key, Rect = screen, Slider = slider,
                    Scroll = _vrScrollStack.Count > 0 ? _vrScrollStack.Peek() : null });
                if (_vrFocus == null) _vrFocus = key;

            }
            return key;
        }
        bool ConsumeVrPress(string key)
        {
            if (!VrCanSelect || !GUI.enabled || Event.current.type != EventType.Layout || _vrPress != key) return false;
            _vrPress = null; GUI.changed = true; return true;
        }
        public static bool IsVrActivation { get; private set; }
        // The wrapper below paints a Surface background, so its text follows that palette.
        static readonly Action<GUIStyle> OnSurface = style =>
        {
            MenuStyle.ClearBackground(style);
            style.normal.textColor = style.hover.textColor = style.active.textColor = style.focused.textColor = Theme.Text;
            style.onNormal.textColor = style.onHover.textColor = style.onActive.textColor = style.onFocused.textColor = Theme.Text;
        };
        public static bool ControlButton(Rect rect, string text, GUIStyle style)
            => ControlButton(rect, new GUIContent(text), style);
        public static bool ControlButton(Rect rect, GUIContent text, GUIStyle style)
        {
            IsVrActivation = false;
            Instance?.MarkPcButton(rect);
            if (style.normal.background != null)
            {
                int motionId = GUIUtility.GetControlID(FocusType.Passive);
                float hover = MenuStyle.Animate("common-button:" + motionId, rect.Contains(Event.current.mousePosition) ? 1f : 0f);
                UI.DrawGlass(rect, Color.Lerp(MenuStyle.Surface, MenuStyle.Raised, hover), Mathf.RoundToInt(12f * UI.Scale));
                style = UI.Variant(style, 2, Theme.Text, OnSurface);
            }
            bool clicked = GUI.Button(rect, text, style);
            var ui = Instance;
            if (ui == null || !ui._vrInDraw) return clicked;
            string key = ui.RegisterVrControl(rect, "button:" + text.text + ":" + text.tooltip);
            IsVrActivation = ui.ConsumeVrPress(key);
            return IsVrActivation || clicked;
        }
        float AdjustVrSlider(Rect rect, string label, float value, float min, float max, bool integer)
        {
            string key = RegisterVrControl(rect, "slider:" + label, true);
            if (VrCanSelect && GUI.enabled && Event.current.type == EventType.Layout && key == _vrPointerSlider)
            {
                if (_vrRelativeSlider && !_vrTouchSliderInitialized)
                {
                    _vrTouchSliderInitialized = true;
                    _vrPointerRatio = _vrTouchStartRatio = Mathf.InverseLerp(min, max, value);
                }
                value = Mathf.Lerp(min, max, _vrPointerRatio);
                if (integer) value = Mathf.Round(value);
                GUI.changed = true;
            }
            if (VrCanSelect && GUI.enabled && Event.current.type == EventType.Layout && key == _vrAdjustKey)
            {
                value = Mathf.Clamp(value + _vrAdjustment * (integer ? 1f : (max - min) / 50f), min, max);
                _vrAdjustKey = null; _vrAdjustment = 0; GUI.changed = true;
            }
            return value;
        }
        bool _typing;
        /// <summary>True while the player writes in a text box of the menu: keyboard shortcuts must wait.</summary>
        internal static bool Typing => Instance != null && Instance._visible && Instance._typing;
        static bool IsTextFocused()
        {
            string name = GUI.GetNameOfFocusedControl();
            return name == "mum_search" || name.StartsWith("menu-text-", System.StringComparison.Ordinal);
        }
        public static string ControlTextField(Rect rect, string value, GUIStyle style, bool drawBackground = true, bool multiline = false)
        {
            Instance?.IgnorePcGesture(rect);
            if (drawBackground) UI.DrawGlass(rect, MenuStyle.Input, Mathf.RoundToInt(10f * UI.Scale));
            style = new GUIStyle(style);
            MenuStyle.ClearBackground(style);
            style.wordWrap = multiline;
            style.clipping = TextClipping.Clip;
            string controlName = "menu-text-" + GUIUtility.GetControlID(FocusType.Passive);
            GUI.SetNextControlName(controlName);
            // A click elsewhere ends the typing.
            if (Event.current.type == EventType.MouseDown && !rect.Contains(Event.current.mousePosition) && GUI.GetNameOfFocusedControl() == controlName)
                GUIUtility.keyboardControl = 0;
            string display = !multiline && Event.current.type == EventType.Repaint && GUI.GetNameOfFocusedControl() != controlName
                ? FitTextEnd(value, style, rect.width) : value;
            string result;
            if (multiline) result = GUI.TextArea(rect, value, style);
            else if (display == value) result = GUI.TextField(rect, value, style);
            else
            {
                Color previous = GUI.contentColor;
                GUI.contentColor = Color.clear;
                try { result = GUI.TextField(rect, value, style); }
                finally { GUI.contentColor = previous; }
                GUI.Label(rect, display, style);
            }
            var ui = Instance;
            if (ui == null || !ui._vrInDraw) return result;
            string key = ui.RegisterVrControl(rect, "text");
            if (ui._vrTextTarget == key && Event.current.type == EventType.Layout)
            {
                result = ui._vrTextResult;
                ui._vrTextTarget = null; GUI.changed = true;
            }
            if (ui.ConsumeVrPress(key))
            {
                ui._vrKeyboardTarget = key; ui._vrKeyboardValue = result; ui._vrFocus = null;
            }
            return result;
        }

        static string FitTextEnd(string value, GUIStyle style, float width)
        {
            if (style.CalcSize(new GUIContent(value)).x <= width) return value;
            int[] starts = StringInfo.ParseCombiningCharacters(value);
            int low = 0, high = starts.Length;
            while (low < high)
            {
                int mid = low + (high - low) / 2;
                string candidate = "…" + value.Substring(starts[mid]);
                if (style.CalcSize(new GUIContent(candidate)).x <= width) high = mid;
                else low = mid + 1;
            }
            return low == starts.Length ? "…" : "…" + value.Substring(starts[low]);
        }
        void DrawVrKeyboard()
        {
            if (_vrKeyboardTarget == null) return;
            _vrKeyboardDrawing = true;
            bool enabled = GUI.enabled; GUI.enabled = true;
            try
            {
                Rect box = new Rect(_rect.x + 12 * UI.Scale, _rect.y + 80 * UI.Scale, _rect.width - 24 * UI.Scale, _rect.height - 100 * UI.Scale);
                UI.DrawRounded(box, Theme.BG2, Mathf.RoundToInt(18 * UI.Scale));
                if (_vrKeyboardTarget == "@rebind") { DrawVrKeyBinding(box); return; }
                GUI.Label(new Rect(box.x + 12, box.y + 8, box.width - 24, 45 * UI.Scale), _vrKeyboardValue, UI.SharedSty(Theme.Text, 14));
                string[] rows = { "1234567890", "QWERTYUIOP", "ASDFGHJKL", "ZXCVBNM", "-_.,@/:" };
                float cell = (box.width - 24) / 10f, h = Mathf.Min(44 * UI.Scale, (box.height - 100 * UI.Scale) / 7f);
                for (int row = 0; row < rows.Length; row++)
                    for (int col = 0; col < rows[row].Length; col++)
                    {
                        string key = rows[row][col].ToString();
                        if (!_vrUpper) key = key.ToLowerInvariant();
                        if (ControlButton(new Rect(box.x + 12 + col * cell, box.y + 60 * UI.Scale + row * h, cell - 3, h - 3), key, UI.BtnS(TB3, Theme.Text)))
                            _vrKeyboardValue += key;
                    }
                string[] actions = { "Aa", I18n.T("Core.vr_space"), I18n.T("Core.vr_erase"), I18n.T("Core.vr_confirm"), I18n.T("Core.cancel") };
                for (int i = 0; i < actions.Length; i++)
                    if (ControlButton(new Rect(box.x + 12 + i * (box.width - 24) / 5, box.y + 60 * UI.Scale + 5 * h,
                        (box.width - 24) / 5 - 3, h), actions[i], UI.BtnS(TB3, Theme.Text)))
                    {
                        if (i == 0) _vrUpper = !_vrUpper;
                        else if (i == 1) _vrKeyboardValue += " ";
                        else if (i == 2 && _vrKeyboardValue.Length > 0) _vrKeyboardValue = _vrKeyboardValue.Substring(0, _vrKeyboardValue.Length - 1);
                        else if (i >= 3)
                        {
                            if (i == 3) { _vrTextTarget = _vrKeyboardTarget; _vrTextResult = _vrKeyboardValue; }
                            _vrKeyboardTarget = null; _vrFocus = null;
                        }
                    }
            }
            finally { GUI.enabled = enabled; _vrKeyboardDrawing = false; }
        }
        void DrawVrKeyBinding(Rect box)
        {
            GUI.Label(new Rect(box.x + 12, box.y + 8, box.width - 24, 35 * UI.Scale), I18n.T("Core.waiting_key"), UI.SharedSty(Theme.Text, 12));
            var keys = new List<KeyCode>();
            for (int i = 0; i < 26; i++) keys.Add((KeyCode)((int)KeyCode.A + i));
            for (int i = 0; i < 10; i++) keys.Add((KeyCode)((int)KeyCode.Alpha0 + i));
            for (int i = 0; i < 12; i++) keys.Add((KeyCode)((int)KeyCode.F1 + i));
            keys.AddRange(new[] { KeyCode.Space, KeyCode.Tab, KeyCode.Return, KeyCode.Backspace, KeyCode.Delete,
                KeyCode.LeftShift, KeyCode.RightShift, KeyCode.LeftControl, KeyCode.RightControl, KeyCode.LeftAlt, KeyCode.RightAlt,
                KeyCode.UpArrow, KeyCode.DownArrow, KeyCode.LeftArrow, KeyCode.RightArrow, KeyCode.Home, KeyCode.End, KeyCode.PageUp, KeyCode.PageDown });
            float width = (box.width - 24) / 6f;
            float height = (box.height - 85 * UI.Scale) / Mathf.Ceil(keys.Count / 6f);
            for (int i = 0; i < keys.Count; i++)
                if (ControlButton(new Rect(box.x + 12 + (i % 6) * width, box.y + 45 * UI.Scale + (i / 6) * height,
                    width - 3, height - 3), KeyLayout.Display(keys[i]), UI.BtnS(TB3, Theme.Text, 9)))
                {
                    Keys.ModifyKey(RebindTarget, keys[i]);
                    _keyHistory.Insert(0, keys[i].ToString());
                    if (_keyHistory.Count > 5) _keyHistory.RemoveAt(5);
                    CancelVrInput(); _vrFocus = null;
                }
            if (ControlButton(new Rect(box.x + 12, box.yMax - 34 * UI.Scale, box.width - 24, 28 * UI.Scale), I18n.T("Core.cancel"), UI.BtnS(TB3, Theme.Text)))
            { CancelVrInput(); _vrFocus = null; }
        }

        Vector2 BeginVrScrollState(Vector2 value)
        {
            if (!_vrInDraw) return value;
            string key = VrKey("scroll");
            if (_vrScrollRequests.TryGetValue(key, out Vector2 pending)) { value = pending; _vrScrollRequests.Remove(key); }
            if (key == _vrInertiaScroll && _vrInertiaFrame != Time.frameCount)
            {
                _vrInertiaFrame = Time.frameCount;
                // Unity clamps scroll positions at both ends; stop rather than pushing against a boundary.
                if (_vrInertiaHasExpected && Mathf.Abs(value.y - _vrInertiaExpected) > 1f)
                    _vrInertiaScroll = null;
                else
                {
                    float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                    float decay = Mathf.Exp(-7f * dt);
                    value.y = Mathf.Max(0f, value.y + _vrInertiaVelocity * (1f - decay) / 7f);
                    _vrInertiaVelocity *= decay;
                    _vrInertiaExpected = value.y; _vrInertiaHasExpected = true;
                    if (Mathf.Abs(_vrInertiaVelocity) < 5f || value.y <= 0f) _vrInertiaScroll = null;
                }
            }
            _vrScrollStack.Push(new VrScroll { Key = key, Position = value, Parent = _vrScrollStack.Count > 0 ? _vrScrollStack.Peek() : null });
            return value;
        }
        void EndVrScrollState()
        {
            if (!_vrInDraw || _vrScrollStack.Count == 0) return;
            var scope = _vrScrollStack.Pop();
            if (Event.current.type == EventType.Repaint)
            {
                Rect rect = GUILayoutUtility.GetLastRect();
                scope.Viewport = new Rect(GUIUtility.GUIToScreenPoint(rect.position), rect.size);
                _vrScrollViews.Add(scope);
            }
        }
        VrScroll ScrollAt(Vector2 point)
        {
            VrScroll best=null;int bestDepth=-1;
            foreach(var view in _vrScrollViews)
            {
                bool inside=true;int depth=0;
                for(var scope=view;scope!=null;scope=scope.Parent)
                {depth++;if(scope.Viewport.width<=0||scope.Viewport.height<=0||!scope.Viewport.Contains(point)){inside=false;break;}}
                if(inside&&depth>bestDepth){best=view;bestDepth=depth;}
            }
            return best;
        }
        void FinishVrFrame()
        {
            if (Event.current.type == EventType.Layout)
            {
                // Commands live for one Layout only; disappearing controls cannot receive stale input.
                _vrPress = _vrAdjustKey = null;
            }
            if (Event.current.type != EventType.Repaint) return;
            var selected = _vrControls.Find(c => c.Key == _vrFocus);
            if (selected == null) { _vrFocus = _vrControls.Count > 0 ? _vrControls[0].Key : null; return; }
            if (!_vrEnsureVisible) return;
            _vrEnsureVisible = false;
            Rect target = selected.Rect;
            for (VrScroll scope = selected.Scroll; scope != null; scope = scope.Parent)
            {
                float delta = target.yMin < scope.Viewport.yMin ? target.yMin - scope.Viewport.yMin - 5 :
                    target.yMax > scope.Viewport.yMax ? target.yMax - scope.Viewport.yMax + 5 : 0;
                if (Mathf.Abs(delta) < 1) continue;
                Vector2 position = scope.Position;
                position.y = Mathf.Max(0, position.y + delta);
                _vrScrollRequests[scope.Key] = position;
                target.y -= position.y - scope.Position.y;
            }
        }
    }

    public partial class GorillaInterface
    {
        const float PointerRange = 3f;
        Rect _pointerCrop;
        bool _pointerLeft, _pointerHasHit, _pointerTouch, _pointerTrigger, _pointerSmoothed, _pointerDragging, _pointerPinned;
        Vector3 _pointerDragOffset;
        Vector2 _pointerPosition;
        Vector3 _pointerDirection;
        bool _pointerDirectionReady;
        bool _pointerNear; float _fingerLast = float.NaN; Vector2 _touchShift;
        LineRenderer _fingerRay, _fingerRing, _fingerDot;
        Material _fingerMaterial;

        void EnsureFingerPointer()
        {
            if (_fingerRay != null) return;
            var shader = Shader.Find("UI/Default") ?? Shader.Find("Sprites/Default");
            if (shader == null) return;
            _fingerMaterial = new Material(shader);
            _fingerMaterial.renderQueue = 4001;
            _fingerMaterial.SetTexture("_MainTex", Texture2D.whiteTexture);
            _fingerMaterial.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.LessEqual);
            _fingerRay = CreateFingerLine("UltimateMenu_FingerRay", 2, false);
            _fingerRing = CreateFingerLine("UltimateMenu_FingerCursor", 24, true);
            _fingerDot = CreateFingerLine("UltimateMenu_AimPoint", 12, true);
            _fingerDot.sortingOrder = short.MaxValue - 7;
        }

        LineRenderer CreateFingerLine(string name, int count, bool loop)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root.transform, false);
            var line = go.AddComponent<LineRenderer>();
            line.sharedMaterial = _fingerMaterial; line.useWorldSpace = true;
            line.positionCount = count; line.loop = loop;
            line.sortingOrder = loop ? short.MaxValue - 8 : short.MaxValue - 9;
            { var sortingLayers = SortingLayer.layers; if (sortingLayers.Length > 0) line.sortingLayerID = sortingLayers[sortingLayers.Length - 1].id; } // same layer as the menu canvas
            line.startColor = line.endColor = Color.white;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }

        void UpdateFingerPointer(bool visible, ControllerInputPoller input)
        {
            bool trigger = input != null && (_pointerLeft ? input.leftControllerTriggerButton : input.rightControllerTriggerButton);
            bool pressed = trigger && !_pointerTrigger;
            _pointerTrigger = trigger;
            if (!visible || _viewingBack || MenuInputBlocked(input) || FrozenCast || _castImage == null || _pointerCrop.width <= 0f || VRRig.LocalRig == null)
            {
                HideFingerPointer(); return;
            }
            EnsureFingerPointer();
            if (_fingerRay == null || _fingerRing == null) return;
            var rig = VRRig.LocalRig;
            var index = _pointerLeft ? rig.leftIndex : rig.rightIndex;
            var hand = _pointerLeft ? rig.leftHandTransform : rig.rightHandTransform;
            if (hand == null) { HideFingerPointer(); return; }
            // A rigid wrist pose: squeezing the trigger must not steer the laser.
            Vector3 direction = hand.up;
            Vector3 origin = hand.position;
            StraightAhead(index, _pointerLeft ? rig.leftMiddle : rig.rightMiddle, ref origin, ref direction);
            origin += HeldBack(rig, _pointerLeft); // the drawn hand may be stopped by the menu
            bool finger = FingerTip(rig, _pointerLeft, out Vector3 touchOrigin);
            float smoothing = 1f - Mathf.Exp(-18f * Time.unscaledDeltaTime);
            if (_pointerDragging)
            {
                if (!trigger) _pointerDragging = false;
                else
                {
                    SetMenuPose(origin + _pointerDragOffset, _root.transform.rotation);
                    _targetPos = _root.transform.position; _targetRot = _root.transform.rotation;
                    _fingerRay.enabled = true; _fingerRing.enabled = false; _fingerDot.enabled = false;
                    _fingerRay.SetPosition(0, origin); _fingerRay.SetPosition(1, _root.transform.position);
                    return;
                }
            }
            // Smooth the aim direction, keeping the beam attached to the wrist.
            float aimBlend = 1f - Mathf.Exp(-Time.unscaledDeltaTime / 0.025f);
            _pointerDirection = _pointerDirectionReady
                ? Vector3.Slerp(_pointerDirection, direction, aimBlend).normalized : direction;
            _pointerDirectionReady = true;
            var panel = _castImage.rectTransform;
            var plane = new Plane(panel.forward, panel.position);
            var ray = new Ray(origin, _pointerDirection);
            bool intersects = plane.Raycast(ray, out float distance) && distance <= PointerRange * _size;
            Vector3 rayEnd = origin + _pointerDirection * (PointerRange * _size);
            Vector3 point = intersects ? ray.GetPoint(distance) : rayEnd;
            Vector3 local = panel.InverseTransformPoint(point);
            bool hit = intersects && panel.rect.Contains(new Vector2(local.x, local.y));

            // Direct fingertip contact uses the panel's viewer-facing side and the same controls.
            Vector3 normal = PanelNormal(panel);
            float frontDistance = Vector3.Dot(touchOrigin - panel.position, normal);
            Vector3 touchPoint = touchOrigin - normal * frontDistance;
            Vector3 touchLocal = panel.InverseTransformPoint(touchPoint);
            var ui = MenuUI.Instance;
            bool captured = ui != null && ui.VrSliderCaptured;
            // Like a real screen: the finger is felt before it arrives, it is stopped by the panel, and it may push in without losing the button.
            // It has to come from the front, so a menu that opens on the hand is not pressed.
            float front = frontDistance / _size;
            bool inside = finger && InPanel(panel, touchLocal, _pointerTouch ? 30f : 0f);
            bool arrives = !float.IsNaN(_fingerLast) && _fingerLast > TouchStart && front <= TouchStart && front >= -TouchDeep;
            bool touch = _pointerTouch ? finger && front >= -TouchDeep && front <= TouchEnd && (inside || captured) : !trigger && inside && arrives;
            bool near = !touch && inside && front > TouchStart && front <= TouchNear;
            _fingerLast = finger ? front : float.NaN;
            if (touch || near) { hit = true; point = touchPoint; local = touchLocal; }
            bool touchPressed = touch && !_pointerTouch;
            if (touchPressed) Feel(.3f, .03f); else if (_pointerTouch && !touch) Feel(.12f, .02f);
            if (touch) pressed = false; // closing the hand while touching is not a second press
            _pointerTouch = touch; _pointerNear = near;
            _pointerHasHit = hit;
            bool held = trigger || touch;
            if (!held) ui?.UpdateVrSlide(Vector2.zero, false, false);

            bool close = touch || near;
            _fingerRay.enabled = !close; _fingerRing.enabled = hit; _fingerDot.enabled = hit && !close;
            _fingerRay.startWidth = Thickness(origin, .0015f); _fingerRay.endWidth = Thickness(point, .0015f);
            _fingerRing.startWidth = _fingerRing.endWidth = Thickness(point, close ? .003f : .0015f);
            _fingerDot.startWidth = _fingerDot.endWidth = Thickness(point, .0025f);
            Vector3 rawPoint = point;
            if (hit || (intersects && trigger && captured))
            {
                Vector2 screen = MapPanelPoint(panel.rect, _pointerCrop, new Vector2(local.x, local.y));
                // A finger that lands next to a button presses that button.
                Vector2 spot = screen;
                if (touchPressed) _touchShift = ui != null ? ui.AssistVrPointer(screen, 18f) - screen : Vector2.zero;
                if (touch) screen += _touchShift;
                bool slideGesture = !captured && !_pointerDragging && ui != null &&
                    ui.UpdateVrSlide(screen, pressed || touchPressed, held, touch);
                Vector2 target = !slideGesture && !touch && ui != null ? ui.AssistVrPointer(screen, near ? 18f : 6f) : screen;
                _pointerPosition = !touch && _pointerSmoothed ? Vector2.Lerp(_pointerPosition, target, smoothing) : screen;
                _pointerSmoothed = true;
                // The aim dot is raw; only the selection ring eases towards the magnetic target.
                Vector2 selectionPosition = _pointerPosition, ring = close ? spot : selectionPosition; // the circle stays under the finger
                // Draw the cursor at the exact smoothed point used for selection.
                float cursorU = (ring.x - _pointerCrop.x) / _pointerCrop.width;
                float cursorV = 1f - (ring.y - _pointerCrop.y) / _pointerCrop.height;
                point = panel.TransformPoint(new Vector3(panel.rect.xMin + cursorU * panel.rect.width,
                    panel.rect.yMin + cursorV * panel.rect.height, 0f));
                float scroll = input != null ? (_pointerLeft ? input.leftControllerPrimary2DAxis.y : input.rightControllerPrimary2DAxis.y) : 0f;
                if (pressed && MenuUI.Instance != null && MenuUI.Instance.IsVrDragArea(selectionPosition))
                {
                    _openingActive = false;
                    _pointerDragging = _pointerPinned = true;
                    _pointerDragOffset = _root.transform.position - origin;
                }
                bool onControl = ui != null && ui.PointVr(near && !captured ? target : touch || captured || pressed ? screen : selectionPosition,
                    !_pointerDragging && !slideGesture && (pressed || touchPressed),
                    !_pointerDragging && !slideGesture && held, slideGesture ? 0f : scroll, touch);
                _fingerRing.startColor = _fingerRing.endColor = onControl ? Theme.Accent : Color.white;
                Vector3 center = point + normal * (0.008f * _userScale * _size);
                float radius = close ? Mathf.Lerp(.016f, .045f, Mathf.InverseLerp(TouchStart, TouchNear, front)) : .008f; // tightens as the finger arrives
                for (int i = 0; i < 24; i++)
                {
                    float angle = i * Mathf.PI * 2f / 24f;
                    _fingerRing.SetPosition(i, center + (panel.right * Mathf.Cos(angle) + panel.up * Mathf.Sin(angle)) * radius * _userScale * _size);
                }
                Vector3 dotCenter = rawPoint + normal * (0.009f * _userScale * _size);
                for (int i = 0; i < 12; i++)
                {
                    float angle = i * Mathf.PI * 2f / 12f;
                    _fingerDot.SetPosition(i, dotCenter + (panel.right * Mathf.Cos(angle) + panel.up * Mathf.Sin(angle)) * 0.001f * _userScale * _size);
                }
            }
            else
            {
                _pointerSmoothed = false;
                if (!held || !captured) ui?.PointVr(new Vector2(-100000f, -100000f), false, false, 0f);
            }
            _fingerRay.SetPosition(0, origin);
            _fingerRay.SetPosition(1, hit ? rawPoint + normal * (0.009f * _userScale * _size) : rayEnd);
        }

        // ---------- touching the menu with a finger ----------
        // Distances in front of the panel, in metres for a player of normal size: felt, pressed, let go, and how deep a hand may sink in.
        const float TouchNear = .10f, TouchStart = .010f, TouchEnd = .028f, TouchDeep = .18f, TouchRest = .008f;
        Vector3 _handPush; bool _handPushLeft;

        static bool InPanel(RectTransform panel, Vector3 local, float margin)
            => local.x >= panel.rect.xMin - margin && local.x <= panel.rect.xMax + margin && local.y >= panel.rect.yMin - margin && local.y <= panel.rect.yMax + margin;

        // Never thinner than about two dots of the headset: a thinner line shows up in pieces.
        float Thickness(Vector3 at, float width) => Mathf.Max(width * _userScale * _size, _playerHead != null ? Vector3.Distance(_playerHead.position, at) * .0016f : 0f);

        void Feel(float strength, float duration)
        {
            if (GorillaTagger.Instance != null) GorillaTagger.Instance.StartVibration(_pointerLeft, strength, duration);
        }

        // From the drawn hand to where the controller really is.
        Vector3 HeldBack(VRRig rig, bool left)
        {
            var arms = GorillaIK.playerIK; Transform wrist = arms == null ? null : left ? arms.leftHand : arms.rightHand, real = left ? rig.leftHand?.rigTarget : rig.rightHand?.rigTarget;
            if (wrist == null || real == null) return Vector3.zero;
            Vector3 gap = real.position - wrist.position;
            return gap.sqrMagnitude < .16f * _size * _size ? gap : Vector3.zero;
        }

        bool FingerTip(VRRig rig, bool left, out Vector3 tip)
        {
            Transform middle = left ? rig.leftIndex?.fingerBone2 : rig.rightIndex?.fingerBone2, last = left ? rig.leftIndex?.fingerBone3 : rig.rightIndex?.fingerBone3;
            tip = Vector3.zero;
            if (middle == null || last == null) return false;
            Vector3 way = last.position - middle.position;
            if (way.sqrMagnitude <= 0.000001f * _size * _size) return false;
            tip = last.position + way * 0.6f + HeldBack(rig, left);
            return true;
        }

        Vector3 PanelNormal(RectTransform panel) => Vector3.Dot(panel.forward, _playerHead.position - panel.position) >= 0f ? panel.forward : -panel.forward;

        bool FingerComing(bool left)
        {
            var rig = VRRig.LocalRig;
            if (rig == null || _castImage == null || _playerHead == null || !_castImage.isActiveAndEnabled || !FingerTip(rig, left, out Vector3 tip)) return false;
            var panel = _castImage.rectTransform; Vector3 normal = PanelNormal(panel);
            float front = Vector3.Dot(tip - panel.position, normal);
            return front > TouchStart * _size && front <= TouchNear * _size && InPanel(panel, panel.InverseTransformPoint(tip - normal * front), 0f);
        }

        // The hand of the gorilla rests on the menu instead of going through it. Only drawn that way: the hands that walk and what others receive are untouched.
        internal void HoldHand(VRRig rig)
        {
            var arms = GorillaIK.playerIK; Vector3 push = Vector3.zero; bool touching = false;
            if (_pointerTouch && _root != null && _root.activeInHierarchy && _castImage != null && _playerHead != null && FingerTip(rig, _pointerLeft, out Vector3 tip))
            {
                var panel = _castImage.rectTransform; Vector3 normal = PanelNormal(panel);
                push = normal * Mathf.Max(0f, TouchRest * _size - Vector3.Dot(tip - panel.position, normal)); touching = true; _handPushLeft = _pointerLeft;
            }
            _handPush = touching ? push : Vector3.MoveTowards(_handPush, Vector3.zero, Time.unscaledDeltaTime * 1.5f * _size); // let go gently
            Transform real = _handPushLeft ? rig.leftHand?.rigTarget : rig.rightHand?.rigTarget;
            if (arms != null && real != null && _handPush.sqrMagnitude > 1e-8f) arms.OverrideTargetPos(_handPushLeft, real.position + _handPush);
        }

        [HarmonyLib.HarmonyPatch(typeof(VRRig), "PostTick")]
        static class HoldHandPatch
        {
            static bool Prepare() => HarmonyLib.AccessTools.Method(typeof(VRRig), "PostTick") != null;
            [HarmonyLib.HarmonyPriority(HarmonyLib.Priority.Last)]
            static void Postfix(VRRig __instance) { if (__instance.isOfflineVRRig && Instance != null) Instance.HoldHand(__instance); }
        }

        // The laser leaves between the two fingers, in line with the hand: from the wrist through the knuckles.
        // The first bones only turn when the fingers close, they do not move, so the trigger still does not steer it.
        static void StraightAhead(VRMapIndex index, VRMapMiddle middle, ref Vector3 origin, ref Vector3 direction)
        {
            Transform first = index?.fingerBone1, second = middle?.fingerBone1;
            if (first == null || second == null) return;
            Transform wrist = first.parent;
            while (wrist != null && !second.IsChildOf(wrist)) wrist = wrist.parent;
            if (wrist == null) return;
            Vector3 knuckles = (first.position + second.position) * .5f, way = knuckles - wrist.position;
            if (way.sqrMagnitude < 1e-10f) return;
            origin = knuckles; direction = way.normalized;
        }

        void HideFingerPointer()
        {
            if (_fingerRay != null) _fingerRay.enabled = false;
            if (_fingerRing != null) _fingerRing.enabled = false;
            if (_fingerDot != null) _fingerDot.enabled = false;
            _pointerHasHit = _pointerTouch = _pointerNear = _pointerSmoothed = _pointerDirectionReady = false;
            _pointerDragging = false; _fingerLast = float.NaN;
            MenuUI.Instance?.CancelVrSlide();
            MenuUI.Instance?.PointVr(new Vector2(-100000f, -100000f), false, false, 0f);
        }

        void DestroyFingerPointer()
        {
            if (_fingerMaterial != null) Destroy(_fingerMaterial);
        }

        internal static Vector2 MapPanelPoint(Rect panel, Rect crop, Vector2 local)
        {
            return new Vector2(crop.x + (local.x - panel.xMin) / panel.width * crop.width,
                crop.y + (1f - (local.y - panel.yMin) / panel.height) * crop.height);
        }

        float _menuInputBlockedUntil;
        void SelectPointerHand(ControllerInputPoller input)
        {
            bool next = _pointerLeft;
            if (_menuHeldHand != null) next = !_menuHeldLeft;
            else if (input != null)
            {
                if (input.leftControllerTriggerButton && !input.rightControllerTriggerButton) next = true;
                else if (input.rightControllerTriggerButton && !input.leftControllerTriggerButton) next = false;
                else if (!_pointerTouch && !_pointerNear && !input.leftControllerTriggerButton && FingerComing(!_pointerLeft)) next = !_pointerLeft; // the finger that comes close takes over
            }
            if (next == _pointerLeft) return;
            _pointerLeft = next;
            _pointerTrigger = _pointerTouch = _pointerNear = false; _fingerLast = float.NaN;
            _pointerSmoothed = _pointerDirectionReady = false;
            _pointerDragging = false;
            _menuInputBlockedUntil = 0f;
            MenuUI.Instance?.CancelVrInput();
        }

        bool MenuInputBlocked(ControllerInputPoller input)
        {
            // The side grip must not cancel a selection: it only grabs the menu when the hand is next to it (UpdateMenuGrab).
            // Only block while the pointing hand is actually holding the menu.
            bool holdingWithPointer = _menuHeldHand != null && _menuHeldLeft == _pointerLeft;
            if (holdingWithPointer) _menuInputBlockedUntil = Time.unscaledTime + 0.15f;
            return holdingWithPointer || Time.unscaledTime < _menuInputBlockedUntil;
        }

        Rigidbody _menuBody;
        BoxCollider _menuCollider;
        Transform _menuHeldHand;
        bool _menuHeldLeft, _menuLeftGrip, _menuRightGrip;
        Vector3 _menuHandOffset, _menuPreviousPosition, _menuThrowVelocity, _menuThrowSpin;
        Quaternion _menuRotationOffset, _menuPreviousRotation;
        float _menuDropDeadline;
        float _menuFadeAlpha = 1f;
        RenderTexture _frozenMenuTexture;
        Texture _liveMenuTexture;
        internal bool FrozenCast => _menuDropDeadline > 0f && _frozenMenuTexture != null;

        void FreezeMenuImage()
        {
            if (_castImage == null || !(_castImage.texture is RenderTexture source)) return;
            try
            {
                _liveMenuTexture = source;
                _frozenMenuTexture = new RenderTexture(source.width, source.height, 0, RenderTextureFormat.ARGB32)
                {
                    name = "UltimateMenu drop snapshot", filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp, useMipMap = false, autoGenerateMips = false
                };
                if (!_frozenMenuTexture.Create()) { RestoreFrozenMenu(); return; }
                Graphics.Blit(source, _frozenMenuTexture);
                _castImage.texture = _frozenMenuTexture;
                _vrBackdrop.enabled = false;
            }
            catch (Exception e) { RestoreFrozenMenu(); Log.Err("VR menu snapshot", e); }
        }

        void RestoreFrozenMenu()
        {
            _menuFadeAlpha = 1f;
            if (_castImage != null)
            {
                if (_frozenMenuTexture != null && _castImage.texture == _frozenMenuTexture) _castImage.texture = _liveMenuTexture;
                _castImage.color = Color.white;
            }
            if (_vrBackdrop != null) _vrBackdrop.enabled = MenuStyle.LegacyGlass || MenuStyle.FastInterface || _vrFrostMaterial != null;
            if (_frozenMenuTexture != null) { _frozenMenuTexture.Release(); Destroy(_frozenMenuTexture); }
            _frozenMenuTexture = null; _liveMenuTexture = null;
        }

        void SetupMenuBody()
        {
            // Same collision layer as movable objects in GorillaSpawners.
            _root.layer = 8;
            _menuCollider = _root.AddComponent<BoxCollider>();
            _menuCollider.size = new Vector3(PanelW, PanelW, 20f);
            _menuCollider.enabled = false;
            _menuBody = _root.AddComponent<Rigidbody>();
            _menuBody.mass = 0.2f; _menuBody.isKinematic = true; _menuBody.useGravity = false;
            _menuBody.interpolation = RigidbodyInterpolation.None;
            _menuBody.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        }

        // Keep the physics pose in sync: interpolation can otherwise restore an old pose.
        void SetMenuPose(Vector3 position, Quaternion rotation)
        {
            _root.transform.SetPositionAndRotation(position, rotation);
            if (_menuBody != null && _menuBody.isKinematic)
            {
                _menuBody.position = position;
                _menuBody.rotation = rotation;
            }
        }

        void ResetMenuBody()
        {
            RestoreFrozenMenu();
            _menuHeldHand = null; _menuDropDeadline = 0f;
            if (_menuBody != null)
            {
                if (!_menuBody.isKinematic) { _menuBody.linearVelocity = Vector3.zero; _menuBody.angularVelocity = Vector3.zero; }
                _menuBody.interpolation = RigidbodyInterpolation.None;
                _menuBody.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                _menuBody.isKinematic = true; _menuBody.useGravity = false;
                SetMenuPose(_root.transform.position, _root.transform.rotation);
            }
            if (_menuCollider != null) _menuCollider.enabled = false;
        }

        void UpdateMenuGrab(bool visible, ControllerInputPoller input)
        {
            var rig = VRRig.LocalRig;
            bool left = input != null ? input.leftControllerGripFloat >= 0.5f : rig != null && rig.leftMiddle.gripValue >= 0.5f;
            bool right = input != null ? input.rightControllerGripFloat >= 0.5f : rig != null && rig.rightMiddle.gripValue >= 0.5f;
            bool leftPressed = left && !_menuLeftGrip, rightPressed = right && !_menuRightGrip;
            _menuLeftGrip = left; _menuRightGrip = right;
            if (!visible || _menuBody == null) return;
            if (_menuDropDeadline > 0f && Time.unscaledTime >= _menuDropDeadline) { CloseMenu(); return; }
            _menuFadeAlpha = _menuDropDeadline > 0f ? Mathf.Clamp01(_menuDropDeadline - Time.unscaledTime) : 1f;
            if (_castImage != null) _castImage.color = new Color(1f, 1f, 1f, _menuFadeAlpha);
            if (_menuHeldHand != null)
            {
                if (!(_menuHeldLeft ? left : right)) { DropMenu(); return; }
                _pointerDragging = false;
                Vector3 position = _menuHeldHand.TransformPoint(_menuHandOffset);
                Quaternion rotation = _menuHeldHand.rotation * _menuRotationOffset;
                float dt = Mathf.Max(Time.unscaledDeltaTime, 0.001f);
                _menuThrowVelocity = Vector3.ClampMagnitude((position - _menuPreviousPosition) / dt, 10f);
                Quaternion delta = rotation * Quaternion.Inverse(_menuPreviousRotation);
                if (delta.w < 0f) delta = new Quaternion(-delta.x, -delta.y, -delta.z, -delta.w);
                delta.ToAngleAxis(out float angle, out Vector3 axis);
                _menuThrowSpin = angle > 0.01f && axis.sqrMagnitude > 0.01f ? Vector3.ClampMagnitude(axis.normalized * angle * Mathf.Deg2Rad / dt, 15f) : Vector3.zero;
                SetMenuPose(position, rotation);
                _menuPreviousPosition = position; _menuPreviousRotation = rotation;
                return;
            }
            if (rig == null || _tutorial) return; // the first tutorial follows the player by itself
            if (leftPressed && MenuNearHand(rig.leftHandTransform)) GrabMenu(rig.leftHandTransform, true);
            else if (rightPressed && MenuNearHand(rig.rightHandTransform)) GrabMenu(rig.rightHandTransform, false);
        }

        bool MenuNearHand(Transform hand)
        {
            if (hand == null || _castImage == null) return false;
            var panel = _castImage.rectTransform;
            Vector3 local = panel.InverseTransformPoint(hand.position);
            Vector3 closest = panel.TransformPoint(new Vector3(Mathf.Clamp(local.x, panel.rect.xMin, panel.rect.xMax),
                Mathf.Clamp(local.y, panel.rect.yMin, panel.rect.yMax), 0f));
            return Vector3.Distance(hand.position, closest) <= 0.12f * _size;
        }

        void GrabMenu(Transform hand, bool left)
        {
            _openingActive = false;
            ResetMenuBody(); _menuHeldHand = hand; _menuHeldLeft = left;
            _pointerPinned = true; _pointerDragging = false;
            _menuHandOffset = hand.InverseTransformPoint(_root.transform.position);
            _menuRotationOffset = Quaternion.Inverse(hand.rotation) * _root.transform.rotation;
            _menuPreviousPosition = _root.transform.position; _menuPreviousRotation = _root.transform.rotation;
            _menuThrowVelocity = _menuThrowSpin = Vector3.zero;
        }

        void DropMenu()
        {
            _menuHeldHand = null; _pointerPinned = true; _pointerDragging = false;
            _menuCollider.enabled = true;
            SetMenuPose(_root.transform.position, _root.transform.rotation);
            _menuBody.isKinematic = false; _menuBody.useGravity = true;
            _menuBody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            _menuBody.linearVelocity = _menuThrowVelocity; _menuBody.angularVelocity = _menuThrowSpin;
            _menuDropDeadline = Time.unscaledTime + 3f;
            FreezeMenuImage();
        }
    }
}
