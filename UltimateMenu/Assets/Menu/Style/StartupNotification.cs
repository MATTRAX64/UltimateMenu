// Says how to open the menu: a short message, or a card that stays until the menu is opened for the first time.

using UnityEngine;

namespace UltimateMenu
{
    public class Notif : MonoBehaviour
    {
        const float Duration = 5f, FadeIn = .28f, FadeOut = .35f;
        float _elapsed;
        bool _hasRendered, _stays, _leaving;

        void Awake() => _stays = !MenuUI.OpenedOnce;

        void Update()
        {
            // Loading the game must not consume the notification's visible lifetime.
            if (!_hasRendered) return;
            _elapsed += Mathf.Min(Time.unscaledDeltaTime, .05f);
            if (_stays && !_leaving)
            {
                _leaving = MenuUI.OpenedOnce;
                _elapsed = _leaving ? Duration - FadeOut : Mathf.Min(_elapsed, Duration - FadeOut);
                return;
            }
            if (_elapsed >= Duration) Destroy(this);
        }

        // Renders the startup notification while it is visible.
        void OnGUI()
        {
            if (_elapsed >= Duration) return;
            if (Screen.width < 100 || Screen.height < 100) return;
            if (!_hasRendered && Event.current.type != EventType.Repaint) return;
            if (!_hasRendered)
            {
                _hasRendered = true; _elapsed = .05f;
                Log.Info("Startup notification first screen draw");
            }
            float enter = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_elapsed / FadeIn));
            float exit = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((_elapsed - Duration + FadeOut) / FadeOut));
            float opacity = enter * (1f - exit);
            float unit = Mathf.Clamp(Screen.height / 900f, .7f, 1.6f);
            float width = Mathf.Min((_stays ? 400f : 320f) * unit, Screen.width - 32f * unit);
            Rect panel = new Rect(20f * unit, (20f - 10f * (1f - enter) - 8f * exit) * unit,
                width, (_stays ? 112f : 76f) * unit);
            string key = KeyLayout.Display(Keys.GetKey("KeyMenu"));
            Color previousColor = GUI.color;
            Color previousContent = GUI.contentColor;
            Matrix4x4 previousMatrix = GUI.matrix;
            int previousDepth = GUI.depth;
            float previousScale = UI.Scale;
            try
            {
                UI.Scale = unit;
                GUI.depth = -100;
                GUI.matrix = Matrix4x4.identity;
                GUI.contentColor = Color.white;
                GUI.color = new Color(1f, 1f, 1f, opacity);
                UI.DrawGlass(panel, MenuStyle.Panel, Mathf.RoundToInt(20f * unit));
                if (_stays) DrawFirstOpening(panel, key, unit);
                else DrawReminder(panel, key, unit);
            }
            finally
            {
                GUI.color = previousColor; GUI.contentColor = previousContent;
                GUI.matrix = previousMatrix; GUI.depth = previousDepth; UI.Scale = previousScale;
            }
            if (opacity > .5f && Event.current.type == EventType.MouseDown && Event.current.button == 0
                && panel.Contains(Event.current.mousePosition))
            {
                MenuUI.Instance?.ToggleVisible();
                _elapsed = Mathf.Max(_elapsed, Duration - FadeOut);
                Event.current.Use();
            }
        }

        static void DrawReminder(Rect panel, string key, float unit)
        {
            UI.DrawRounded(new Rect(panel.x + 15f * unit, panel.y + 23f * unit, 4f * unit, 30f * unit),
                Theme.Accent, Mathf.RoundToInt(2f * unit));
            GUI.Label(new Rect(panel.x + 30f * unit, panel.y + 12f * unit, panel.width - 45f * unit, 27f * unit),
                (Log.PluginName ?? "UltimateMenu") + "  v" + (Log.PluginVersion ?? "?"), UI.Sty(Theme.Text, 15f, true));
            GUI.Label(new Rect(panel.x + 30f * unit, panel.y + 40f * unit, panel.width - 45f * unit, 23f * unit),
                I18n.T("Core.open_notif") + " [" + key + "]",
                UI.Sty(UI.SecondaryText, 11f));
        }

        // The key to press, drawn as a keyboard key that goes down now and then, next to the sentence that names it.
        static void DrawFirstOpening(Rect panel, string key, float unit)
        {
            float margin = 16f * unit;
            var keyStyle = UI.Sty(MenuStyle.OnAccent, 20f, true, TextAnchor.MiddleCenter);
            float keyHeight = 58f * unit;
            float keyWidth = Mathf.Clamp(keyStyle.CalcSize(new GUIContent(key)).x + 24f * unit, 66f * unit, 118f * unit);
            MenuUI.FitButtonText(keyStyle, key, keyWidth - 12f * unit);
            float beat = Time.unscaledTime % 1.8f, down = 5f * unit * (beat < .3f ? Mathf.Sin(beat / .3f * Mathf.PI) : 0f);
            var cap = new Rect(panel.x + margin, panel.center.y - keyHeight * .5f - 3f * unit, keyWidth, keyHeight);
            int radius = Mathf.RoundToInt(12f * unit);
            UI.DrawRounded(new Rect(cap.x, cap.y + 6f * unit, cap.width, cap.height), Color.Lerp(Theme.Accent, Color.black, .45f), radius);
            cap.y += down;
            UI.DrawRounded(cap, Theme.Accent, radius);
            GUI.Label(cap, key, keyStyle);

            float left = cap.xMax + margin, width = panel.xMax - margin - left;
            DrawLine(new Rect(left, panel.y + 15f * unit, width, 26f * unit), I18n.T("VR.TutorialWelcome"), UI.Sty(Theme.Text, 15f, true));
            DrawLine(new Rect(left, panel.y + 44f * unit, width, 24f * unit), I18n.T("Core.open_first").Replace("{0}", key), UI.Sty(Theme.Text, 13f));
            DrawLine(new Rect(left, panel.y + 70f * unit, width, 22f * unit), I18n.T("Core.open_click"), UI.Sty(UI.SecondaryText, 12f));
        }

        static void DrawLine(Rect rect, string text, GUIStyle style)
        {
            MenuUI.FitButtonText(style, text, rect.width);
            GUI.Label(rect, text, style);
        }
    }
}
