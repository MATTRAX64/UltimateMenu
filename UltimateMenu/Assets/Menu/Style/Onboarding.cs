// First-start screens (opening gesture, language, error reports), built with the bar, cards, buttons and footer of the other pages.

using UnityEngine;

namespace UltimateMenu
{
    public partial class MenuUI
    {
        const float OnboardingButton = 38f, OnboardingInset = 12f;
        const float ConsentDelay = 5f; // seconds to read before answering

        // Same place and look as the menu tabs, but it shows the current step. Returns the area left for the page.
        Rect DrawOnboardingFrame(string step, float margin, float unit)
        {
            string[] steps = _layoutTutorial || _menuLayoutCast
                ? new[] { "VR.Tutorial", "Core.language", "Crash.Title" }
                : new[] { "Core.language", "Crash.Title" };
            int current = Mathf.Max(0, System.Array.IndexOf(steps, step));
            var bar = new Rect(_rect.x + margin, _rect.y + 58f * unit, _rect.width - margin * 2f, 44f * unit);
            UI.DrawGlass(bar, MenuStyle.Surface, Mathf.RoundToInt(22f * unit));
            float width = (bar.width - 6f * unit) / steps.Length;
            float position = MenuStyle.Animate("onboarding-step", current, 20f);
            var selected = new Rect(bar.x + 3f * unit + width * position, bar.y + 3f * unit, width, bar.height - 6f * unit);
            UI.DrawGlass(selected, Theme.Accent, Mathf.RoundToInt(selected.height * .5f));
            for (int i = 0; i < steps.Length; i++)
            {
                var tab = new Rect(bar.x + 3f * unit + width * i, selected.y, width, selected.height);
                var style = UI.Sty(i == current ? MenuStyle.OnAccent : Theme.Text, 11, i == current, TextAnchor.MiddleCenter);
                string text = I18n.T(steps[i]);
                FitButtonText(style, text, tab.width - 20f * unit);
                GUI.Label(tab, text, style);
            }
            DrawFooter(margin, unit);
            float inset = margin + OnboardingInset * unit, top = 118f * unit;
            return new Rect(_rect.x + inset, _rect.y + top, _rect.width - inset * 2f, _rect.height - top - FooterHeight(unit) - 10f * unit);
        }

        // Same look as Btn, for the places that do not use the automatic layout.
        bool ButtonAt(Rect rect, string text, bool primary, Font font = null)
        {
            int id = GUIUtility.GetControlID(FocusType.Passive);
            Color fill = primary ? Theme.Accent : MenuStyle.Raised;
            float hover = MenuStyle.Animate("button:" + id, rect.Contains(Event.current.mousePosition) ? 1f : 0f);
            float press = MenuStyle.PressScale(id);
            var visual = new Rect(rect.center.x - rect.width * press * .5f, rect.center.y - rect.height * press * .5f, rect.width * press, rect.height * press);
            UI.DrawGlass(visual, Color.Lerp(fill, Color.Lerp(fill, Theme.Text, .10f), hover), Mathf.RoundToInt(12f * UI.Scale));
            var style = UI.BtnRoundedS(fill, primary ? MenuStyle.OnAccent : Theme.Text, 11, Mathf.RoundToInt(10f * UI.Scale));
            if (font != null) style.font = font;
            MenuStyle.ClearBackground(style);
            FitButtonText(style, text, rect.width);
            bool clicked = ControlButton(rect, text, style);
            if (clicked) MenuStyle.Pulse(id);
            return clicked;
        }

        void DrawFirstRunLanguage(float margin, float unit)
        {
            Rect content = DrawOnboardingFrame("Core.language", margin, unit);
            float button = OnboardingButton * unit, gap = UI.CardMargin, pad = 10f * unit;
            var card = new Rect(content.x, content.y, content.width, content.height - button - gap);
            UI.DrawGlass(card, MenuStyle.Surface, Mathf.RoundToInt(MenuStyle.Radius * unit));
            // Each line of the grid ends with a gap of 4: keep the same border on every side of the card.
            _pendingLanguage = DrawLanguageGrid(new Rect(card.x + pad, card.y + pad, card.width - 2f * pad, card.height - 2f * pad + 4f * unit),
                _pendingLanguage, "onboarding-language");

            string label = ConfirmLanguage[(int)_pendingLanguage];
            var probe = UI.BtnRoundedS(Theme.Accent, MenuStyle.OnAccent, 11);
            probe.font?.RequestCharactersInTexture(label, probe.fontSize, probe.fontStyle);
            bool missing = false;
            foreach (char letter in label) missing |= probe.font != null && !probe.font.HasCharacter(letter);
            if (!ButtonAt(new Rect(content.x, content.yMax - button, content.width, button), label, true, missing ? GUI.skin.font : null)) return;
            I18n.Current = _pendingLanguage;
            MenuPrefs.SetInt("MUM_LanguageOnboardingDone", 1);
            MenuPrefs.Save();
            SoundFX.PlaySound("Moyen");
            ResetVrFocus();
        }

        float _crashConsentShownAt = -1f;
        bool? _crashConsentChoice;
        int _consentWait;
        string _consentStatus = "";

        // Presents the reporting choice and enables its buttons after the reading delay.
        void DrawCrashConsent(float margin, float unit)
        {
            Rect content = DrawOnboardingFrame("Crash.Title", margin, unit);
            var reporter = CrashReporter.Instance;
            if (reporter == null) return;
            if (_crashConsentShownAt < 0f && Event.current.type == EventType.Repaint) _crashConsentShownAt = Time.unscaledTime;
            // Decided once per layout: every event of a frame must draw the same controls.
            if (Event.current.type == EventType.Layout)
            {
                float elapsed = _crashConsentShownAt < 0f ? 0f : Time.unscaledTime - _crashConsentShownAt;
                _consentWait = Mathf.Max(0, Mathf.CeilToInt(ConsentDelay - elapsed));
                _consentStatus = reporter.LoginStatus ?? "";
            }
            bool ready = _consentWait == 0;
            string wait = ready ? "" : "  ·  " + _consentWait;
            string[] data = I18n.T("Crash.ConsentData").Split('\n'); // heading, list, empty line, note
            bool decline, accept;
            GUILayout.BeginArea(content);
            try
            {
                BeginCard();
                Label(I18n.T("Crash.ConsentTitle"), Theme.Text, 13, true);
                Space(4f);
                Label(I18n.T("Crash.ConsentText"), Theme.Text, 11);
                EndCard();
                BeginCard();
                Label(data[0], Theme.Text, 13, true);
                Space(4f);
                Label(data.Length > 1 ? data[1] : "", Theme.Text, 11);
                Space(5f);
                Separator();
                Space(2f);
                Label(data.Length > 3 ? data[3] : "", Theme.Dim, 10);
                EndCard();
                GUILayout.BeginHorizontal();
                decline = Btn(I18n.T("Crash.ConsentNo") + wait, TB3, ready ? Theme.Text : Theme.Dim) && ready;
                Space(8f);
                accept = Btn(I18n.T("Crash.Login") + wait, ready ? TA : TB3, ready ? Theme.Text : Theme.Dim) && ready;
                GUILayout.EndHorizontal();
                if (_consentStatus.Length > 0) Label(_consentStatus, Theme.Text, 12, true, TextAnchor.MiddleCenter);
            }
            finally { GUILayout.EndArea(); }

            if (decline)
            {
                reporter.CancelLogin();
                _crashConsentChoice = false;
                NavigateTo(-1);
            }
            else if (accept) reporter.BeginLogin();
            else if (Event.current.type == EventType.Layout && reporter.ConfirmLogin())
            {
                _crashConsentChoice = true;
                NavigateTo(-1);
            }
        }

        // Shown in the 3D menu window until the opening gesture succeeds.
        internal void DrawFirstRunTutorial(GorillaInterface vr, float margin, float unit)
        {
            EnsureTutorialImages();
            Rect content = DrawOnboardingFrame("VR.Tutorial", margin, unit);
            float steps = 56f * unit, gap = UI.CardMargin, pad = 14f * unit;
            var card = new Rect(content.x, content.y, content.width, content.height - steps - gap);
            UI.DrawGlass(card, MenuStyle.Surface, Mathf.RoundToInt(MenuStyle.Radius * unit));
            var titleStyle = UI.Sty(Theme.Text, 20, true, TextAnchor.MiddleCenter);
            string title = I18n.T("VR.TutorialWelcome"), hint = I18n.T("VR.TutorialHint");
            if (vr.TutorialCanWait) hint += "\n" + I18n.T("VR.TutorialSkip");
            float width = card.width - 2f * pad;
            FitButtonText(titleStyle, title, width);
            var titleRect = new Rect(card.x + pad, card.y + pad, width, 34f * unit);
            GUI.Label(titleRect, title, titleStyle);
            var hintStyle = new GUIStyle(UI.Sty(Theme.Text, 15, false, TextAnchor.MiddleCenter)) { wordWrap = true };
            float hintHeight = Mathf.Ceil(hintStyle.CalcHeight(new GUIContent(hint), width));
            var hintRect = new Rect(card.x + pad, card.yMax - pad - hintHeight, width, hintHeight);
            GUI.Label(hintRect, hint, hintStyle);
            DrawPadWithStick(Rect.MinMaxRect(titleRect.x, titleRect.yMax + 8f * unit, titleRect.xMax, hintRect.y - 10f * unit),
                !vr.TutorialLeft, DemoStick(), unit, .085f);

            int step = vr.TutorialStep;
            float half = (content.width - 8f * unit) * .5f;
            DrawStepPill(new Rect(content.x, content.yMax - steps, half, steps), I18n.T("VR.TutorialDown"), 0f, step == 0, step > 0, unit);
            DrawStepPill(new Rect(content.x + half + 8f * unit, content.yMax - steps, half, steps), I18n.T("VR.TutorialUp"), 180f, step == 1, false, unit);
        }

        void DrawStepPill(Rect rect, string text, float angle, bool active, bool done, float unit)
        {
            UI.DrawGlass(rect, active ? Theme.Accent : done ? MenuStyle.Raised : MenuStyle.Surface, Mathf.RoundToInt(12f * unit));
            var style = UI.Sty(active ? MenuStyle.OnAccent : Theme.Text, 16, true);
            float icon = 26f * unit, gap = 8f * unit;
            FitButtonText(style, text, rect.width - icon - gap - 24f * unit);
            float width = Mathf.Ceil(style.CalcSize(new GUIContent(text)).x) + 2f;
            float left = rect.center.x - (icon + gap + width) * .5f;
            Color previous = GUI.color;
            if (active) GUI.color = previous * MenuStyle.OnAccent; // same color as the text
            DrawMenuIcon(new Rect(left, rect.center.y - icon * .5f, icon, icon), NavigationIcon("Arrow"), angle + 270f);
            GUI.color = previous;
            GUI.Label(new Rect(left + icon + gap, rect.y, width, rect.height), text, style);
        }
    }
}
