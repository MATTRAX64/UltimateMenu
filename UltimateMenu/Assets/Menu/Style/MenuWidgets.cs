// Draws shared menu controls and keeps their layout consistent.

using System;
using System.Collections.Generic;
using UnityEngine;
namespace UltimateMenu
{
    public partial class MenuUI
    {
        public void Section(string title)
        {
            if (_drawingPageTitle != null && title == I18n.T(_drawingPageTitle)) return;
            GUILayout.Space(8f * UI.Scale);
            GUILayout.Label(title.ToUpperInvariant(), new GUIStyle(GUI.skin.label)
            {
                fontSize = UI.Px(9),
                fontStyle = FontStyle.Normal,
                font = UI.FontFor(true),
                normal = { textColor = UI.SecondaryText },
                wordWrap = true
            });
        }

        public void BeginCard(Color? bg = null) { MenuStyle.BeginCard(bg); }
        public void EndCard() { MenuStyle.EndCard(); }

        // A label facing its value does not need its trailing colon.
        static string Caption(string text) => (text ?? "").TrimEnd(' ', ':', '\u00a0');

        public bool ExpandableHeader(string label, string valueText, bool isOpen, bool centerTitle, bool card = true)
        {
            string id = I18n.IdOf(label);
            var labelStyle = UI.Sty(Theme.Text, 10, false, centerTitle ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft);
            float rowH = Mathf.Max(32f * UI.Scale, labelStyle.lineHeight + 8f * UI.Scale);
            Rect headerRect = GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none, GUILayout.ExpandWidth(true), GUILayout.Height(rowH));
            ScrollToAnchor(label, headerRect.y);

            float scale = UI.Scale;
            // Alone in its card, the whole card is clickable. Inside a bigger card, only the row is.
            float above = card ? 10f * scale : 0f, below = !card ? 0f : (isOpen ? 4f : 10f) * scale;
            var hit = new Rect(headerRect.x - 12f * scale, headerRect.y - above, headerRect.width + 24f * scale, headerRect.height + above + below);
            bool hover = Event.current != null && hit.Contains(Event.current.mousePosition);
            float motion = MenuStyle.Animate("header:" + id, hover ? 1f : 0f);
            if (motion > .01f)
            {
                Color glow = Theme.Text; glow.a = .06f * motion;
                UI.DrawRounded(hit, glow, Mathf.RoundToInt(13f * scale));
            }
            float arrowSize = 14f * scale;
            var arrow = new Rect(headerRect.xMax - arrowSize, headerRect.center.y - arrowSize * .5f, arrowSize, arrowSize);
            UI.DrawChevron(arrow, MenuStyle.Animate("chevron:" + id, isOpen ? 1f : 0f), Theme.Text);

            var valueStyle = UI.Sty(Theme.Dim, 10, true, TextAnchor.MiddleRight);
            float available = Mathf.Max(0f, arrow.x - 10f * scale - headerRect.x);
            float valueWidth = string.IsNullOrEmpty(valueText) ? 0f :
                Mathf.Min(available * .5f, valueStyle.CalcSize(new GUIContent(valueText)).x + 4f * scale);
            DrawSingleLineLabel(new Rect(headerRect.x, headerRect.y, Mathf.Max(0f, available - valueWidth - 8f * scale), headerRect.height), Caption(label), labelStyle);
            DrawSingleLineLabel(new Rect(headerRect.x + available - valueWidth, headerRect.y, valueWidth, headerRect.height), valueText, valueStyle);

            bool clicked = ControlButton(hit, "", GUIStyle.none);
            if (clicked) SoundFX.PlaySound("Moyen");
            return clicked ? !isOpen : isOpen;
        }

        // Brings the setting chosen on the home page to the top.
        void ScrollToAnchor(string label, float y)
        {
            if (_nav != -4 || _settingsAnchor == null || Event.current.type != EventType.Repaint || label != I18n.T(_settingsAnchor)) return;
            _scrollSettings.y = Mathf.Max(0f, y - 12f * UI.Scale);
            _pcScrollVelocity = 0f;
            _pcScrollExpectedValid = false;
            _settingsAnchor = null;
        }

        // A line keeps the title apart from what it opens.
        public void BeginExpandedContent()
        {
            GUILayout.Space(4f * UI.Scale);
            Separator(.28f);
            GUILayout.Space(5f * UI.Scale);
        }

        public void EndExpandedContent() => GUILayout.Space(3f * UI.Scale);

        readonly Dictionary<string, bool> _expandedLayout = new Dictionary<string, bool>();
        readonly Dictionary<string, float> _expandedHeights = new Dictionary<string, float>();
        readonly Dictionary<string, float> _expandedWidths = new Dictionary<string, float>();
        readonly Dictionary<string, int> _sectionVisits = new Dictionary<string, int>();
        int _sectionGeneration;
        public void ExpandableSection(string label, string valueText, ref bool isOpen, System.Action drawContent, float labelWidth = 110f, bool centerTitle = false, bool card = true)
        {
            string id = I18n.IdOf(label); // the translated label changes with the language, this does not
            string visitKey = _nav + ":" + id;
            if (!_sectionVisits.TryGetValue(visitKey, out int generation) || generation != _sectionGeneration)
            {
                isOpen = _nav == -4 && _settingsAnchor != null && label == I18n.T(_settingsAnchor);
                _sectionVisits[visitKey] = _sectionGeneration;
            }
            if (card) BeginCard();
            isOpen = ExpandableHeader(label, valueText, isOpen, centerTitle, card);
            string animation = "expand:" + id;
            if (!_expandedHeights.ContainsKey(label))
            {
                _expandedHeights[label] = 300f * UI.Scale;
                _expandedWidths[label] = Mathf.Max(100f, _rect.width - 100f * UI.Scale);
                MenuStyle.Animate(animation, 0f);
            }
            float progress = MenuStyle.Animate(animation, isOpen ? 1f : 0f, 18f);
            if (Event.current.type == EventType.Layout)
                _expandedLayout[visitKey] = isOpen || progress > .001f;
            if (_expandedLayout.TryGetValue(visitKey, out bool drawExpanded) && drawExpanded)
            {
                float fullHeight = _expandedHeights[label];
                Rect viewport = GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none,
                    GUILayout.Height(fullHeight * progress), GUILayout.ExpandWidth(true));
                if (!_expandedWidths.ContainsKey(label)) _expandedWidths[label] = Mathf.Max(100f, _rect.width - 100f * UI.Scale);
                // GetRect returns a dummy width during Layout. Never feed that into a nested area:
                // Unity would lay out every child at one pixel, then clip it during Repaint.
                float contentWidth = _expandedWidths[label];
                if (Event.current.type == EventType.Repaint && viewport.width > 10f)
                    _expandedWidths[label] = viewport.width;
                Color saved = GUI.color;
                bool enabled = GUI.enabled;
                // Leave room on both sides for the rims and shadows of switches and buttons.
                int side = Mathf.CeilToInt(6f * UI.Scale);
                GUI.BeginGroup(new Rect(viewport.x - side, viewport.y, viewport.width + 2f * side, viewport.height));
                GUILayout.BeginArea(new Rect(0f, 0f, contentWidth + 2f * side, Mathf.Max(fullHeight, 2000f * UI.Scale)));
                try
                {
                    GUI.color = new Color(saved.r, saved.g, saved.b, saved.a * progress);
                    GUI.enabled = enabled && isOpen && progress > .8f;
                    GUILayout.BeginVertical(new GUIStyle(GUIStyle.none) { padding = new RectOffset(side, side, 0, 0) }, GUILayout.ExpandHeight(false));
                    BeginExpandedContent();
                    drawContent?.Invoke();
                    EndExpandedContent();
                    GUILayout.EndVertical();
                    if (Event.current.type == EventType.Repaint)
                        _expandedHeights[label] = GUILayoutUtility.GetLastRect().height;
                }
                finally
                {
                    GUILayout.EndArea(); GUI.EndGroup(); GUI.color = saved; GUI.enabled = enabled;
                }
            }
            if (card) EndCard();
        }

        public void Label(string text, Color? c = null, int size = 10, bool bold = false,
                          TextAnchor align = TextAnchor.MiddleLeft)
        {
            GUILayout.Label(text, UI.SharedSty(c ?? Theme.Text, size, bold, align));
        }

        public void CenterLabel(string text, Color? c = null, int size = 10, bool bold = false)
            => Label(text, c, size, bold, TextAnchor.MiddleCenter);

        public void Space(float h = 8f) => GUILayout.Space(h * UI.Scale);

        Color ResolveBg(Texture2D bg)
        {
            if (bg == null || bg == TA) return Theme.Accent;
            if (bg == TB3) return MenuStyle.Raised;
            if (bg == TB2) return MenuStyle.Surface;
            if (bg == TG) return Theme.Green;
            if (bg == TR) return Theme.Red;
            if (bg == TY) return Theme.Yellow;
            return Theme.Accent;
        }

        void EmojiLabel(string text, GUIStyle style)
        {
            Rect row = GUILayoutUtility.GetRect(0f, style.lineHeight + style.padding.vertical + 2f, GUILayout.ExpandWidth(true));
            DrawSingleLineLabel(row, text, style);
        }

        static void DrawEmojiRuns(Rect rect, GUIStyle style,
            List<(string Text, Texture2D? Texture, float Width)> runs, float width)
        {
            float x = rect.x + style.padding.left;
            float extra = rect.width - width;
            if (style.alignment == TextAnchor.MiddleCenter) x += extra * .5f;
            else if (style.alignment == TextAnchor.MiddleRight) x += extra;

            var runStyle = new GUIStyle(style)
            {
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset()
            };
            foreach (var run in runs)
            {
                if (run.Texture != null)
                {
                    float size = run.Width;
                    GUI.DrawTexture(new Rect(x, rect.center.y - size * .5f, size, size), run.Texture);
                }
                else
                {
                    GUI.Label(new Rect(x, rect.y, run.Width + 1f, rect.height), run.Text, runStyle);
                }
                x += run.Width;
            }
        }

        static void DrawSingleLineLabel(Rect rect, string text, GUIStyle source)
        {
            if (Event.current.type != EventType.Repaint || rect.width <= 0f || string.IsNullOrEmpty(text))
                return;

            var style = new GUIStyle(source) { wordWrap = false, clipping = TextClipping.Clip };
            var content = new GUIContent(text.Replace('\r', ' ').Replace('\n', ' '));
            List<(string Text, Texture2D? Texture, float Width)>? runs = null;
            float width = Mathf.Ceil(style.CalcSize(content).x);
            int offsetInText = 0;
            if (MenuEmoji.MayContain(content.text)) foreach (System.Text.RegularExpressions.Match match in MenuEmoji.Sequences.Matches(content.text))
            {
                var texture = MenuEmoji.Get(match.Value);
                if (texture == null) continue;
                runs ??= new List<(string, Texture2D?, float)>();
                AddTextRun(content.text.Substring(offsetInText, match.Index - offsetInText));
                runs.Add(("", texture, Mathf.Ceil(style.lineHeight * 1.08f)));
                offsetInText = match.Index + match.Length;
            }
            if (runs != null)
            {
                AddTextRun(content.text.Substring(offsetInText));
                width = style.padding.horizontal;
                foreach (var run in runs) width += run.Width;
            }

            void AddTextRun(string part)
            {
                if (part.Length == 0) return;
                // Subtract the sentinel's advance to retain trailing spaces in the measured run.
                float advance = style.CalcSize(new GUIContent(part + "|")).x - style.CalcSize(new GUIContent("|")).x;
                runs?.Add((part, null, Mathf.Max(0f, advance)));
            }

            void DrawText(Rect bounds)
            {
                if (runs == null) GUI.Label(bounds, content, style);
                else DrawEmojiRuns(bounds, style, runs, width);
            }
            if (width <= rect.width)
            {
                DrawText(rect);
                return;
            }

            float overflow = width - rect.width;
            float offset = style.alignment == TextAnchor.MiddleRight ? overflow :
                style.alignment == TextAnchor.MiddleCenter ? overflow * .5f : 0f;
            if (!MenuStyle.FastInterface)
            {
                const float pause = .8f;
                float travel = Mathf.Max(.35f, overflow / (32f * UI.Scale));
                float phase = Mathf.Repeat(Time.unscaledTime, 2f * (travel + pause));
                float progress = phase < travel + pause
                    ? Mathf.Clamp01((phase - pause) / travel)
                    : 1f - Mathf.Clamp01((phase - travel - 2f * pause) / travel);
                offset = Mathf.SmoothStep(0f, overflow,
                    style.alignment == TextAnchor.MiddleRight ? 1f - progress : progress);
            }

            style.alignment = TextAnchor.MiddleLeft;
            GUI.BeginGroup(rect);
            DrawText(new Rect(-offset, 0f, width, rect.height));
            GUI.EndGroup();
        }

        public bool Btn(string text, Texture2D bg = null, Color? tc = null, float w = 0, Font font = null)
        {
            Color baseCol = ResolveBg(bg);
            if (bg == null || bg == TA) tc = MenuStyle.OnAccent;
            var baseStyle = UI.BtnRoundedS(baseCol, tc ?? Theme.Text, 10, Mathf.RoundToInt(10 * UI.Scale));
            if(font!=null)baseStyle.font=font;
            Rect probe;
            if (w > 0)
            {
                float height = baseStyle.CalcHeight(new GUIContent(text), w);
                probe = GUILayoutUtility.GetRect(w, Mathf.Max(height, 32f * UI.Scale), baseStyle);
            }
            else
            {
                // Same minimum and maximum for every button: neighbors in a row always get equal widths.
                float share = 40f * UI.Scale;
                probe = GUILayoutUtility.GetRect(new GUIContent(text), baseStyle, GUILayout.MinHeight(32f * UI.Scale),
                    GUILayout.MinWidth(share), GUILayout.MaxWidth(share), GUILayout.ExpandWidth(true));
            }
            bool hover = Event.current != null && probe.Contains(Event.current.mousePosition);
            int motionId = GUIUtility.GetControlID(FocusType.Passive);
            float hoverT = MenuStyle.Animate("button:" + motionId, hover ? 1f : 0f);
            Color drawCol = Color.Lerp(baseCol, Color.Lerp(baseCol, Theme.Text, .10f), hoverT);
            // Its background is removed just below: asking for each color of the fade made a new texture every time.
            var s = UI.BtnRoundedS(baseCol, tc ?? Theme.Text, 10, Mathf.RoundToInt(10 * UI.Scale));
            if(font!=null)s.font=font;
            FitButtonText(s, text, probe.width);
            MenuStyle.ClearBackground(s);
            float pressScale = MenuStyle.PressScale(motionId);
            Rect visual = new Rect(probe.center.x - probe.width * pressScale / 2f, probe.center.y - probe.height * pressScale / 2f, probe.width * pressScale, probe.height * pressScale);
            UI.DrawGlass(visual, drawCol, Mathf.RoundToInt(12f * UI.Scale));
            bool r = ControlButton(probe, text, s);
            if (r) { MenuStyle.Pulse(motionId); SoundFX.PlaySound("Moyen"); }

            return r;
        }

        // Shrink a long button text a little instead of cutting it.
        internal static void FitButtonText(GUIStyle style, string text, float width)
        {
            style.wordWrap = false;
            if (Event.current.type != EventType.Repaint) return;
            var content = new GUIContent(text);
            while (style.fontSize > 9 && style.CalcSize(content).x > width) style.fontSize--;
        }

        // fit: only as wide as its text (next to a text field); otherwise neighbors share the row equally.
        public bool SmallBtn(string text, Texture2D bg = null, Color? tc = null, bool fit = false)
        {
            if (bg == null || bg == TA) tc = MenuStyle.OnAccent;
            var s = UI.BtnRoundedS(ResolveBg(bg), tc ?? Theme.Text, 10, Mathf.RoundToInt(8 * UI.Scale));
            s.wordWrap = false;
            float height = 32f * UI.Scale, share = 40f * UI.Scale;
            float width = Mathf.Max(height, s.CalcSize(new GUIContent(text)).x + 8f * UI.Scale);
            Rect rect = fit
                ? GUILayoutUtility.GetRect(new GUIContent(text), s, GUILayout.Width(width), GUILayout.Height(height))
                : GUILayoutUtility.GetRect(new GUIContent(text), s, GUILayout.MinWidth(share), GUILayout.MaxWidth(share), GUILayout.ExpandWidth(true), GUILayout.Height(height));
            FitButtonText(s, text, rect.width);
            bool r = ControlButton(rect, text, s);
            if (r) SoundFX.PlaySound("Moyen");
            return r;
        }

        public void DrawSwitchAt(Rect swRect, bool value, float alpha = 1f)
        {
            float swH = swRect.height;

            int motionId = GUIUtility.GetControlID(FocusType.Passive);
            float progress = MenuStyle.Animate("switch:" + motionId, value ? 1f : 0f, 16f);
            Color trackCol = Color.Lerp(MenuStyle.Raised, Theme.Accent, progress);
            trackCol.a *= alpha;
            bool hover = Event.current != null && swRect.Contains(Event.current.mousePosition);
            if (hover) trackCol = new Color(trackCol.r * 0.9f, trackCol.g * 0.9f, trackCol.b * 0.9f, trackCol.a);

            float trackBorder = Mathf.Max(1f, 1f * UI.Scale);
            Rect trackBorderRect = new Rect(
                swRect.x - trackBorder, swRect.y - trackBorder,
                swRect.width + trackBorder * 2f, swRect.height + trackBorder * 2f);
            Color trackBorderCol = new Color(1f, 1f, 1f, 0.14f * alpha);
            UI.DrawRounded(trackBorderRect, trackBorderCol, Mathf.RoundToInt(trackBorderRect.height * 0.5f));

            UI.DrawGlass(swRect, trackCol, Mathf.RoundToInt(swH * 0.5f));

            float knobD = swH - 4f * UI.Scale;
            float knobX = Mathf.Lerp(swRect.x + 2f * UI.Scale, swRect.xMax - knobD - 2f * UI.Scale, progress);
            Rect knobRect = new Rect(knobX, swRect.y + 2f * UI.Scale, knobD, knobD);

            float knobBorder = Mathf.Max(1f, 1.5f * UI.Scale);
            Rect knobBorderRect = new Rect(
                knobRect.x - knobBorder, knobRect.y - knobBorder,
                knobRect.width + knobBorder * 2f, knobRect.height + knobBorder * 2f);
            Color knobBorderCol = new Color(0f, 0f, 0f, 0.22f * alpha);
            UI.DrawRounded(knobBorderRect, knobBorderCol, Mathf.RoundToInt(knobBorderRect.height * 0.5f));

            Color knobCol = new Color(1f, 1f, 1f, alpha);
            UI.DrawRounded(knobRect, knobCol, Mathf.RoundToInt(knobD * 0.5f));
        }

        public bool Toggle(string label, bool value, float lw = 100f)
        {
            var labelStyle = UI.Sty(Theme.Text, 10, false, TextAnchor.MiddleLeft);
            float scale = UI.Scale;
            float rowHeight = Mathf.Max(30f * scale, labelStyle.lineHeight + 4f * scale);
            Rect row = GUILayoutUtility.GetRect(0f, rowHeight, GUILayout.ExpandWidth(true));
            float swW = 44f * scale, swH = 24f * scale;
            Rect swRect = new Rect(row.xMax - swW, row.center.y - swH * .5f, swW, swH);
            DrawSingleLineLabel(new Rect(row.x, row.y, row.width - swW - 8f * scale, row.height), label, labelStyle);
            DrawSwitchAt(swRect, value, 1f);
            bool clicked = ControlButton(swRect, "", GUIStyle.none);
            if (clicked) SoundFX.PlaySound(value ? "Grave" : "Aigue");
            bool result = clicked ? !value : value;

            return result;
        }

        public bool ChoiceRow(string label,bool selected,bool deletable,out bool remove)
        {
            Rect row=GUILayoutUtility.GetRect(GUIContent.none,UI.RowStyle,GUILayout.ExpandWidth(true),GUILayout.Height(Mathf.Max(44f*UI.Scale,UI.Px(10)+20f*UI.Scale)));
            UI.DrawGlass(row,selected?MenuStyle.ActiveSurface:MenuStyle.Surface,Mathf.RoundToInt(12*UI.Scale));
            var text=UI.Sty(Theme.Text,10,selected,TextAnchor.MiddleLeft);text.richText=false;
            GUI.Label(new Rect(row.x+12*UI.Scale,row.y,row.width-50*UI.Scale,row.height),label,text);
            remove=deletable&&IconButton(new Rect(row.xMax-40*UI.Scale,row.center.y-15*UI.Scale,30*UI.Scale,30*UI.Scale),7,I18n.T("Spawner.Delete"));
            if(!deletable&&selected)UI.DrawRounded(new Rect(row.xMax-27*UI.Scale,row.center.y-4*UI.Scale,8*UI.Scale,8*UI.Scale),Theme.Accent,4);
            return ControlButton(new Rect(row.x,row.y,row.width-(deletable?44*UI.Scale:0),row.height),new GUIContent("",label),GUIStyle.none);
        }

        public bool FavoriteRow(string label,out bool remove)
        {
            Rect row=GUILayoutUtility.GetRect(GUIContent.none,UI.RowStyle,GUILayout.ExpandWidth(true),GUILayout.Height(46*UI.Scale));
            UI.DrawGlass(row,MenuStyle.Surface,Mathf.RoundToInt(12*UI.Scale));
            GUI.Label(new Rect(row.x+14*UI.Scale,row.y,row.width-100*UI.Scale,row.height),label,UI.Sty(Theme.Text,11,true,TextAnchor.MiddleLeft));
            remove=IconButton(new Rect(row.xMax-42*UI.Scale,row.center.y-15*UI.Scale,30*UI.Scale,30*UI.Scale),7,I18n.T("Spawner.Delete"));
            bool join=IconButton(new Rect(row.xMax-80*UI.Scale,row.center.y-15*UI.Scale,30*UI.Scale,30*UI.Scale),3,I18n.T("Rooms.Join"),180f);
            return ControlButton(new Rect(row.x,row.y,row.width-84*UI.Scale,row.height),new GUIContent("",label),GUIStyle.none)||join;
        }

        // A line that adds something when clicked: name on the left, plus on the right.
        public bool AddRow(string label)
        {
            Rect row=GUILayoutUtility.GetRect(GUIContent.none,UI.RowStyle,GUILayout.ExpandWidth(true),GUILayout.Height(Mathf.Max(40f*UI.Scale,UI.Px(10)+18f*UI.Scale)));
            UI.DrawGlass(row,MenuStyle.Surface,Mathf.RoundToInt(12*UI.Scale));
            var text=UI.Sty(Theme.Text,10,true,TextAnchor.MiddleLeft);text.richText=false;text.wordWrap=false;text.clipping=TextClipping.Clip;
            GUI.Label(new Rect(row.x+12*UI.Scale,row.y,row.width-56*UI.Scale,row.height),label,text);
            bool plus=IconButton(new Rect(row.xMax-38*UI.Scale,row.center.y-14*UI.Scale,28*UI.Scale,28*UI.Scale),6,label);
            return ControlButton(new Rect(row.x,row.y,row.width-42*UI.Scale,row.height),new GUIContent("",label),GUIStyle.none)||plus;
        }

        public bool TrashBtn()
        {
            Rect rect=GUILayoutUtility.GetRect(32f*UI.Scale,32f*UI.Scale,GUILayout.ExpandWidth(false));
            return IconButton(rect,7,I18n.T("Spawner.Delete"));
        }

        public bool SelectionRow(string label,bool selected)
        {
            float height=Mathf.Max(44f*UI.Scale,UI.Px(10)+20f*UI.Scale);
            Rect row=GUILayoutUtility.GetRect(GUIContent.none,UI.RowStyle,GUILayout.ExpandWidth(true),GUILayout.Height(height));
            UI.DrawGlass(row,selected?MenuStyle.ActiveSurface:MenuStyle.Surface,Mathf.RoundToInt(12f*UI.Scale));
            var style=UI.Sty(Theme.Text,10,false,TextAnchor.MiddleLeft);style.richText=false;
            GUI.Label(new Rect(row.x+12f*UI.Scale,row.y,row.width-80f*UI.Scale,row.height),label,style);
            DrawSwitchAt(new Rect(row.xMax-56f*UI.Scale,row.center.y-12f*UI.Scale,44f*UI.Scale,24f*UI.Scale),selected);
            bool click=ControlButton(row,new GUIContent("",label),GUIStyle.none);
            if(click)SoundFX.PlaySound(selected?"Grave":"Aigue");
            return click?!selected:selected;
        }

        public static float StandardRoundBtnSize => 28f * UI.Scale;

        // Every slider of a page starts at the same place, right after the longest label of that page.
        // The width only changes during Layout, so Layout and Repaint always agree.
        float _labelColumn, _labelColumnNext;
        int _labelColumnNav = int.MinValue;
        void BeginLabelColumn()
        {
            if (Event.current.type != EventType.Layout) return;
            float smallest = 150f * UI.Scale;
            _labelColumn = _labelColumnNav == _nav ? Mathf.Max(smallest, _labelColumnNext) : smallest;
            _labelColumnNav = _nav;
            _labelColumnNext = smallest;
        }
        float LabelColumn(string label, GUIStyle style)
        {
            style.wordWrap = false;
            if (Event.current.type == EventType.Layout)
                _labelColumnNext = Mathf.Max(_labelColumnNext, Mathf.Min(Mathf.Ceil(style.CalcSize(new GUIContent(label)).x) + 10f * UI.Scale, _rect.width * .46f));
            return Mathf.Max(150f * UI.Scale, _labelColumn);
        }

        public float Slider(string label, float val, float min, float max, string fmt = "0.0", float lw = 90f)
        {
            GUILayout.BeginHorizontal();
            var labelStyle = UI.Sty(Theme.Text, 10, false, TextAnchor.MiddleLeft);
            var valueStyle = UI.Sty(Theme.Text, 10, false, TextAnchor.MiddleRight);
            float rowH = Mathf.Max(28f * UI.Scale, labelStyle.lineHeight + 4f * UI.Scale);
            float column = LabelColumn(label, labelStyle);
            Rect labelRect = GUILayoutUtility.GetRect(column, rowH, GUILayout.Width(column));
            DrawSingleLineLabel(labelRect, label, labelStyle);
            float value = DrawStyledSlider(val, min, max, label, false, rowH);
            float valueWidth = Mathf.Max(70f * UI.Scale, valueStyle.CalcSize(new GUIContent(value.ToString(fmt))).x);
            GUI.Label(GUILayoutUtility.GetRect(valueWidth, rowH, GUILayout.Width(valueWidth)), value.ToString(fmt), valueStyle);
            GUILayout.EndHorizontal();
            return value;
        }

        public int IntSlider(string label, int val, int min, int max, float lw = 90f)
        {
            GUILayout.BeginHorizontal();
            var labelStyle = UI.Sty(Theme.Text, 10, false, TextAnchor.MiddleLeft);
            float rowH = Mathf.Max(28f * UI.Scale, labelStyle.lineHeight + 4f * UI.Scale);
            float column = LabelColumn(label, labelStyle);
            Rect labelRect = GUILayoutUtility.GetRect(column, rowH, GUILayout.Width(column));
            DrawSingleLineLabel(labelRect, label, labelStyle);
            int value = Mathf.RoundToInt(DrawStyledSlider(val, min, max, label, true, rowH));
            GUI.Label(GUILayoutUtility.GetRect(70f * UI.Scale, rowH, GUILayout.Width(70f * UI.Scale)), value.ToString(), UI.Sty(Theme.Text, 10, false, TextAnchor.MiddleRight));
            GUILayout.EndHorizontal();
            return Mathf.RoundToInt(value);
        }

        float DrawStyledSlider(float val, float min, float max, string label, bool integer = false, float rowHeight = 0f)
        {
            float trackH = Mathf.Max(5f, 6f * UI.Scale);
            float knobD = Mathf.Max(16f, 18f * UI.Scale);

            int id = GUIUtility.GetControlID(FocusType.Passive);

            Rect full = GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none, GUILayout.ExpandWidth(true), GUILayout.Height(Mathf.Max(knobD, rowHeight)));
            Rect track = new Rect(full.x + knobD * 0.5f, full.y + (full.height - trackH) * 0.5f, full.width - knobD, trackH);

            float t = max > min ? Mathf.Clamp01((val - min) / (max - min)) : 0f;

            Event ev = Event.current;
            EventType et = ev.GetTypeForControl(id);

            switch (et)
            {
                case EventType.MouseDown:
                    if (full.Contains(ev.mousePosition))
                    {
                        GUIUtility.hotControl = id;
                        float nt0 = Mathf.Clamp01((ev.mousePosition.x - track.x) / Mathf.Max(1f, track.width));
                        t = nt0;
                        val = Mathf.Lerp(min, max, t);
                        ev.Use();
                        GUI.changed = true;
                    }
                    break;

                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == id)
                    {
                        float nt1 = Mathf.Clamp01((ev.mousePosition.x - track.x) / Mathf.Max(1f, track.width));
                        t = nt1;
                        val = Mathf.Lerp(min, max, t);
                        ev.Use();
                        GUI.changed = true;
                    }
                    break;

                case EventType.MouseUp:
                    if (GUIUtility.hotControl == id)
                    {
                        GUIUtility.hotControl = 0;
                        ev.Use();
                        SoundFX.PlaySound("Moyen");
                    }
                    break;
            }

            float visualT = MenuStyle.Animate("slider:" + id, t, 24f);
            int trackRadius = Mathf.RoundToInt(trackH * 0.5f);
            Color trackColor = Color.Lerp(MenuStyle.Raised, Theme.Accent, .18f);
            UI.DrawRounded(track, trackColor, trackRadius);
            if (visualT > 0.001f)
            {
                Rect fill = new Rect(track.x, track.y, track.width * visualT, track.height);
                if (fill.width >= trackH) UI.DrawGlass(fill, Theme.Accent, trackRadius);
                else UI.DrawRounded(fill, Theme.Accent, trackRadius);
            }
            float knobX = track.x + track.width * visualT - knobD * 0.5f;
            Rect knob = new Rect(knobX, full.y + (full.height - knobD) * 0.5f, knobD, knobD);
            UI.DrawShadow(knob, radius: Mathf.RoundToInt(knobD * 0.5f), offsetY: 1.5f, strength: 0.22f, blur: 1f);
            UI.DrawRounded(knob, Color.white, Mathf.RoundToInt(knobD * 0.5f));

            return AdjustVrSlider(full, label, val, min, max, integer);
        }

        public void StatusPill(string text, bool active)
        {
            Color color = active ? Theme.Green : UI.SecondaryText;
            var style = UI.Sty(color, 11, true);
            style.wordWrap = false;
            float dot = 8f * UI.Scale, left = dot + 10f * UI.Scale;
            float width = Mathf.Ceil(style.CalcSize(new GUIContent(text)).x) + left, height = Mathf.Max(26f * UI.Scale, style.lineHeight + 6f * UI.Scale);
            Rect row = GUILayoutUtility.GetRect(Mathf.Min(width, 160f * UI.Scale), width, height, height);
            UI.DrawRounded(new Rect(row.x + 2f * UI.Scale, row.center.y - dot * .5f, dot, dot), color, Mathf.RoundToInt(dot * .5f));
            DrawSingleLineLabel(new Rect(row.x + left, row.y, row.width - left, row.height), text, style);
        }

        public bool RebindBtn(string name, KeyCode current, float nw = 110f)
        {
            float scale = UI.Scale, width = 130f * scale;
            Rect row = GUILayoutUtility.GetRect(0f, 34f * scale, GUILayout.ExpandWidth(true));
            DrawSingleLineLabel(new Rect(row.x, row.y, row.width - width - 8f * scale, row.height), name, UI.Sty(Theme.Text, 10));
            var s = UI.BtnRoundedS(Theme.BG3, Theme.Accent, 10, Mathf.RoundToInt(8 * scale));
            bool r = ControlButton(new Rect(row.xMax - width, row.center.y - 14f * scale, width, 28f * scale), KeyLayout.Display(current), s);
            if (r) SoundFX.PlaySound("Moyen");
            return r;
        }

        static GUIStyle FieldStyle() =>
            new GUIStyle(GUI.skin.textField)
            {
                fontSize = UI.Px(10),
                font = UI.FontFor(Theme.BoldText),
                alignment = TextAnchor.MiddleLeft,
                normal = { textColor = Theme.Text, background = UI.MakeRoundedTex(Theme.BG3, 64, 32, Mathf.RoundToInt(8 * UI.Scale)) },
                focused = { textColor = Theme.Text, background = UI.MakeRoundedTex(Theme.BG3, 64, 32, Mathf.RoundToInt(8 * UI.Scale)) },
                hover = { textColor = Theme.Text, background = UI.MakeRoundedTex(Theme.BG3, 64, 32, Mathf.RoundToInt(8 * UI.Scale)) },
                border = new RectOffset(Mathf.RoundToInt(8 * UI.Scale), Mathf.RoundToInt(8 * UI.Scale), Mathf.RoundToInt(8 * UI.Scale), Mathf.RoundToInt(8 * UI.Scale)),
                padding = new RectOffset(10, 10, 4, 4),
                margin = new RectOffset(0, 0, UI.RowMargin, UI.RowMargin)
            };

        float _textAreaWidth;
        // Several lines: grows with the text.
        public string TextArea(string val, string hint = null, float minHeight = 90f)
        {
            var s = FieldStyle();
            s.wordWrap = true;
            s.alignment = TextAnchor.UpperLeft;
            int pad = Mathf.RoundToInt(9f * UI.Scale);
            s.padding = new RectOffset(10, 10, pad, pad);
            float width = _textAreaWidth > 10f ? _textAreaWidth : _rect.width - 120f * UI.Scale;
            float height = Mathf.Max(minHeight * UI.Scale, s.CalcHeight(new GUIContent((val ?? "") + "\n"), width));
            Rect rect = GUILayoutUtility.GetRect(GUIContent.none, s, GUILayout.Height(height), GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint) _textAreaWidth = rect.width;
            string result = ControlTextField(rect, val, s, multiline: true);
            if (string.IsNullOrEmpty(result) && !string.IsNullOrEmpty(hint))
                DrawSingleLineLabel(new Rect(rect.x + 10f, rect.y + pad, rect.width - 20f, s.lineHeight), Caption(hint), UI.Sty(Theme.Dim, 10));
            return result;
        }

        public string TextField(string val, float w = 0, string hint = null)
        {
            var s = FieldStyle();
            Rect rect = GUILayoutUtility.GetRect(GUIContent.none, s, w > 0 ? GUILayout.Width(w * UI.Scale) : GUILayout.ExpandWidth(true), GUILayout.Height(32f * UI.Scale));
            string result = ControlTextField(rect, val, s);
            if (string.IsNullOrEmpty(result) && !string.IsNullOrEmpty(hint))
                DrawSingleLineLabel(new Rect(rect.x + 10f, rect.y, rect.width - 20f, rect.height), Caption(hint), UI.Sty(Theme.Dim, 10));
            return result;
        }

        public int ModePicker(string[] labels,int cur,int columns=4)
        {
            if(labels==null || labels.Length==0)return cur;
            columns=Mathf.Clamp(columns,1,labels.Length);cur=Mathf.Clamp(cur,-1,labels.Length-1);
            int id=GUIUtility.GetControlID(FocusType.Passive);
            int rows=Mathf.CeilToInt((float)labels.Length/columns);
            float cellHeight=Mathf.Max(40f*UI.Scale,UI.Px(10)+20f*UI.Scale);
            float pad=4f*UI.Scale,gap=4f*UI.Scale;
            Rect frame=GUILayoutUtility.GetRect(GUIContent.none,GUIStyle.none,GUILayout.ExpandWidth(true),GUILayout.Height(rows*cellHeight+(rows-1)*gap+pad*2f));
            UI.DrawGlass(frame,MenuStyle.Input,Mathf.RoundToInt(20f*UI.Scale));
            float width=(frame.width-pad*2f)/columns;
            if(cur>=0)
            {
                float x=MenuStyle.Animate("picker-x:"+id,cur%columns,20f);
                float y=MenuStyle.Animate("picker-y:"+id,cur/columns,20f);
                UI.DrawGlass(new Rect(frame.x+pad+width*x,frame.y+pad+(cellHeight+gap)*y,width,cellHeight),Theme.Accent,Mathf.RoundToInt(cellHeight*.5f));
            }
            int result=cur;
            for(int i=0;i<labels.Length;i++)
            {
                Rect button=new Rect(frame.x+pad+width*(i%columns),frame.y+pad+(cellHeight+gap)*(i/columns),width,cellHeight);
                var style=UI.Sty(i==cur?MenuStyle.OnAccent:Theme.Text,10,i==cur,TextAnchor.MiddleCenter);
                style.wordWrap=false;style.padding=new RectOffset(0,0,0,0);
                while(style.fontSize>10 && style.CalcSize(new GUIContent(labels[i])).x>button.width-12f*UI.Scale)style.fontSize--;
                GUI.Label(button,labels[i],style);
                if(ControlButton(button,new GUIContent("",labels[i]),GUIStyle.none)){result=i;SoundFX.PlaySound("Moyen");}
            }
            return result;
        }

        public void Separator(float a = 0.2f)
        {
            Rect row = GUILayoutUtility.GetRect(0f, Mathf.Max(1f, UI.Scale), GUILayout.ExpandWidth(true));
            Color line = Theme.Text; line.a = a * .7f;
            UI.DrawRounded(row, line, 0);
        }

        // Name on the left, value on the right, like every other row.
        public void InfoRow(string k, string v, float kw = 110f, Color? valueColor = null)
        {
            var nameStyle = UI.Sty(Theme.Dim, 10); nameStyle.wordWrap = false;
            Rect row = GUILayoutUtility.GetRect(0f, Mathf.Max(26f * UI.Scale, nameStyle.lineHeight + 6f * UI.Scale), GUILayout.ExpandWidth(true));
            float name = Mathf.Min(Mathf.Ceil(nameStyle.CalcSize(new GUIContent(Caption(k))).x) + 2f, row.width * .6f);
            DrawSingleLineLabel(new Rect(row.x, row.y, name, row.height), Caption(k), nameStyle);
            DrawSingleLineLabel(new Rect(row.x + name + 10f * UI.Scale, row.y, row.width - name - 10f * UI.Scale, row.height), v, UI.Sty(valueColor ?? Theme.Text, 10, true, TextAnchor.MiddleRight));
        }

    }
}
