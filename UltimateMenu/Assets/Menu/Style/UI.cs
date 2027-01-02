// Provides shared drawing and typography helpers for menu controls.

using System;
using System.Collections.Generic;
using UnityEngine;
namespace UltimateMenu
{
    public static class UI
    {
        private static Font _font;
        private static Font _boldFont;
        private static bool _fontLoadAttempted;
        private static AssetBundle _fontBundle;

        static void LoadEmbeddedFonts()
        {
            if (_fontLoadAttempted) return;
            _fontLoadAttempted = true;
            try
            {
                using (var stream = EmbeddedAssets.OpenPacked("UltimateMenu.Assets.Menu.Fonts.ultimatemenu-fonts.bundle"))
                {
                    if (stream == null) throw new System.IO.FileNotFoundException("Embedded Inter bundle missing");
                    using (var buffer = new System.IO.MemoryStream())
                    {
                        stream.CopyTo(buffer);
                        _fontBundle = AssetBundle.LoadFromMemory(buffer.ToArray());
                    }
                }
                if (_fontBundle == null) throw new InvalidOperationException("Cannot load embedded Inter bundle");
                _font = _fontBundle.LoadAsset<Font>("Inter-Regular");
                _boldFont = _fontBundle.LoadAsset<Font>("Inter-SemiBold");
                if (_font == null || _boldFont == null) throw new InvalidOperationException("Inter font assets missing");
                Log.Info("Menu font bundle loaded from DLL");
            }
            catch (Exception e) { _font = _boldFont = null; Log.Err("Inter fonts", e); }
        }
        public static readonly string[] FontFamilies = { "Inter", "Lora", "Caveat", "Permanent Marker", "Fredoka", "Bungee", "Bebas Neue", "Rubik", "Comfortaa" };
        static readonly string[] FontAssets = { "Inter", "Lora", "Caveat", "PermanentMarker", "Fredoka", "Bungee", "BebasNeue", "Rubik", "Comfortaa" };
        static readonly Dictionary<string, Font> FontCache = new Dictionary<string, Font>();
        public static int FontFamily
        {
            get { int index=Array.IndexOf(FontFamilies,MenuPrefs.GetString("MUM_FontFamily","Inter"));return index<0?0:index; }
            set { MenuPrefs.SetString("MUM_FontFamily",FontFamilies[Mathf.Clamp(value,0,FontFamilies.Length-1)]);MenuPrefs.Save(); }
        }
        public static Font FontForFamily(int family,bool bold)
        {
            LoadEmbeddedFonts();family=Mathf.Clamp(family,0,FontFamilies.Length-1);
            bool single=SingleWeight(family);
            string name=FontAssets[family]+(bold&&!single?"-SemiBold":"-Regular");
            if(!FontCache.TryGetValue(name,out var font))
            {
                font=_fontBundle!=null?_fontBundle.LoadAsset<Font>(name):null;
                FontCache[name]=font;
            }
            if(font!=null)return font;
            if(bold&&_boldFont!=null)return _boldFont;
            if(_font!=null)return _font;
            try { _font=Font.CreateDynamicFontFromOSFont("Arial",14); }
            catch(Exception e){Log.Err("UI font fallback",e);}
            return _font!=null?_font:GUI.skin.font;
        }
        // These fonts come in one weight only: bold text would change nothing.
        static bool SingleWeight(int family) => family == 3 || family == 5 || family == 6;
        internal static bool HasBold(int family) => !SingleWeight(family);
        public static Font FontFor(bool bold) => FontForFamily(FontFamily,bold);

        public static Texture2D MakeTex(Color c)
        {
            var t = new Texture2D(1, 1); t.SetPixel(0, 0, c); t.Apply();
            t.filterMode = FilterMode.Point; return t;
        }

        public const float RefHeight = 540f;
        public static float Scale = 1f;

        public static float TextScale
        {
            get => Mathf.Clamp(MenuPrefs.GetFloat("MUM_TextScaleV2", 1f), .5f, 1.5f);
            set => MenuPrefs.SetFloat("MUM_TextScaleV2", Mathf.Clamp(value, .5f, 1.5f));
        }
        // Converts a reference font size using the menu and text scales.
        public static int Px(float refSize) => Mathf.Max(9, Mathf.RoundToInt(refSize * Scale * TextScale * 1.3f));

        public static Color SecondaryText => Color.Lerp(Theme.Dim, Theme.Text, 0.55f);

        public static GUIStyle Sty(Color c, float s = 10, bool bold = false,
                                   TextAnchor align = TextAnchor.MiddleLeft) =>
            new GUIStyle(GUI.skin.label)
            {
                fontSize = Px(s),
                fontStyle = FontStyle.Normal,
                alignment = align,
                wordWrap = true,
                font = FontFor(bold || Theme.BoldText),
                normal = { textColor = Readable(c) }
            };

        // The same style for every plain label that looks the same. Never change what it returns: use Sty for that.
        static readonly Dictionary<(int, Color, int, int, TextAnchor, int), GUIStyle> SharedStyles = new Dictionary<(int, Color, int, int, TextAnchor, int), GUIStyle>();
        internal const int OneLine = 1, PlainText = 2, Cut = 4, NoPadding = 8;
        // px: a size already in pixels, 0 to use s.
        internal static GUIStyle SharedSty(Color c, float s = 10, bool bold = false, TextAnchor align = TextAnchor.MiddleLeft, int look = 0, int px = 0)
        {
            Font font = FontFor(bold || Theme.BoldText);
            if (px == 0) px = Px(s);
            var key = (GUI.skin.GetInstanceID(), Readable(c), px, font != null ? font.GetInstanceID() : 0, align, look);
            if (SharedStyles.TryGetValue(key, out var style)) return style;
            style = Sty(c, s, bold, align);
            style.fontSize = px;
            if ((look & OneLine) != 0) style.wordWrap = false;
            if ((look & PlainText) != 0) style.richText = false;
            if ((look & Cut) != 0) style.clipping = TextClipping.Clip;
            if ((look & NoPadding) != 0) style.padding = new RectOffset(0, 0, 0, 0);
            return SharedStyles[key] = Keep(style);
        }

        // Making a style costs time and memory, and the menu needs hundreds per frame: the same ones are used again. Never change them.
        static readonly HashSet<GUIStyle> Kept = new HashSet<GUIStyle>();
        static readonly Dictionary<(GUIStyle, int, Color), GUIStyle> Variants = new Dictionary<(GUIStyle, int, Color), GUIStyle>();
        static readonly Dictionary<(int, Color, Color, int, int, int, int, int), GUIStyle> SharedBoxes = new Dictionary<(int, Color, Color, int, int, int, int, int), GUIStyle>();
        static readonly Dictionary<(int, int, int, int), GUIStyle> SharedSpaces = new Dictionary<(int, int, int, int), GUIStyle>();
        static GUIStyle Keep(GUIStyle style)
        {
            if (Kept.Count >= 768) ClearStyles(); // a color being chosen gives many shades
            Kept.Add(style);
            return style;
        }
        internal static void ClearStyles() { Kept.Clear(); Variants.Clear(); SharedStyles.Clear(); SharedBoxes.Clear(); SharedSpaces.Clear(); }

        // A copy of a style with a change. Kept only when the style itself is: another one can still change.
        internal static GUIStyle Variant(GUIStyle source, int kind, Color color, Action<GUIStyle> change)
        {
            bool keep = Kept.Contains(source);
            if (keep && Variants.TryGetValue((source, kind, color), out var style)) return style;
            style = new GUIStyle(source);
            change(style);
            if (!keep) return style;
            Keep(style);
            if (Kept.Contains(source)) Variants[(source, kind, color)] = style;
            return style;
        }
        static readonly Action<GUIStyle> CutLine = style => { style.wordWrap = false; style.clipping = TextClipping.Clip; };
        static readonly Action<GUIStyle> CutLeftLine = style => { style.wordWrap = false; style.clipping = TextClipping.Clip; style.alignment = TextAnchor.MiddleLeft; };
        internal static GUIStyle SingleLine(GUIStyle source, bool left = false) => Variant(source, left ? 1 : 0, default, left ? CutLeftLine : CutLine);

        // textOnly: the button is drawn apart, this is only its text.
        internal static GUIStyle SharedBtn(Color bg, Color tc, int radius, Font font, bool wrap, bool textOnly, int px = 0)
        {
            if (font == null) font = FontFor(true);
            if (px == 0) px = Px(10);
            var key = (GUI.skin.GetInstanceID(), bg, tc, px, font != null ? font.GetInstanceID() : 0, radius, RowMargin, (wrap ? 1 : 0) | (textOnly ? 2 : 0));
            if (SharedBoxes.TryGetValue(key, out var style)) return style;
            style = BtnRoundedS(bg, tc, 10, radius);
            style.fontSize = px; style.font = font; style.wordWrap = wrap;
            if (textOnly) MenuStyle.ClearBackground(style);
            return SharedBoxes[key] = Keep(style);
        }
        // The same button text, a little smaller when it is too long. Only measured when it is drawn.
        internal static GUIStyle FittedBtn(Color bg, Color tc, int radius, Font font, bool textOnly, string text, float width)
        {
            var style = SharedBtn(bg, tc, radius, font, false, textOnly);
            if (Event.current.type != EventType.Repaint) return style;
            var content = new GUIContent(text);
            while (style.fontSize > 9 && style.CalcSize(content).x > width) style = SharedBtn(bg, tc, radius, font, false, textOnly, style.fontSize - 1);
            return style;
        }
        internal static GUIStyle SharedCard(Color bg, int radius, bool empty)
        {
            var key = (GUI.skin.GetInstanceID(), bg, default(Color), -1, 0, radius, CardMargin, empty ? 1 : 0);
            if (SharedBoxes.TryGetValue(key, out var style)) return style;
            style = CardRoundedS(bg, radius);
            if (empty) style.normal.background = null;
            return SharedBoxes[key] = Keep(style);
        }
        // Empty boxes that only keep a distance.
        internal static GUIStyle Spaced(int margin, int side, int top)
        {
            var key = (margin, side, top, 0);
            if (SharedSpaces.TryGetValue(key, out var style)) return style;
            style = new GUIStyle(GUIStyle.none) { margin = new RectOffset(0, 0, margin, margin), padding = new RectOffset(side, side, top, 0) };
            return SharedSpaces[key] = Keep(style);
        }

        // Status colors are too dark as text: pull them toward the text color.
        static Color Readable(Color c) => c == Theme.Dim ? SecondaryText
            : c == Theme.Green || c == Theme.Red || c == Theme.Yellow ? Color.Lerp(c, Theme.Text, .35f) : c;

        // One vertical rhythm for the whole menu. Neighboring margins collapse, so gaps never add up.
        internal static int CardMargin => Mathf.RoundToInt(11f * Scale);
        internal static int RowMargin => Mathf.RoundToInt(7f * Scale);
        internal static GUIStyle RowStyle => Spaced(RowMargin, 0, 0);
        internal static GUIStyle PanelStyle => Spaced(CardMargin, 0, 0);

        static readonly Texture2D[] Chevrons = new Texture2D[2];
        static Texture2D Chevron(bool down)
        {
            int slot = down ? 1 : 0;
            if (Chevrons[slot] != null) return Chevrons[slot];
            const int size = 48;
            Vector2 a = down ? new Vector2(.12f, .68f) : new Vector2(.32f, .12f);
            Vector2 b = down ? new Vector2(.5f, .30f) : new Vector2(.70f, .5f);
            Vector2 c = down ? new Vector2(.88f, .68f) : new Vector2(.32f, .88f);
            float Distance(Vector2 p, Vector2 from, Vector2 to)
            {
                Vector2 line = to - from;
                return (p - from - line * Mathf.Clamp01(Vector2.Dot(p - from, line) / line.sqrMagnitude)).magnitude;
            }
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
            {
                var p = new Vector2((x + .5f) / size, (y + .5f) / size);
                float distance = Mathf.Min(Distance(p, a, b), Distance(p, b, c));
                texture.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01((.075f - distance) * size * .6f)));
            }
            texture.Apply(false, true);
            return Chevrons[slot] = texture;
        }

        // Closed sections point right, open sections point down.
        internal static void DrawChevron(Rect rect, float open, Color color)
        {
            if (Event.current.type != EventType.Repaint) return;
            Color previous = GUI.color;
            for (int i = 0; i < 2; i++)
            {
                float alpha = i == 0 ? 1f - open : open;
                if (alpha < .01f) continue;
                GUI.color = previous * new Color(color.r, color.g, color.b, color.a * alpha);
                GUI.DrawTexture(rect, Chevron(i == 1), ScaleMode.ScaleToFit);
            }
            GUI.color = previous;
        }

        public static GUIStyle BtnS(Texture2D bg, Color tc, float s = 10) =>
            new GUIStyle(GUI.skin.button)
            {
                fontSize = Px(s),
                fontStyle = FontStyle.Normal,
                font = FontFor(true),
                normal = { textColor = tc, background = bg },
                padding = new RectOffset(8, 8, 4, 4),
                wordWrap = true
            };

        private static readonly Dictionary<(int w, int h, int r, int colorHash), Texture2D> _roundedCache
            = new Dictionary<(int, int, int, int), Texture2D>();

        public static Texture2D MakeRoundedTex(Color c, int w, int h, int r)
        {
            w = Mathf.Max(4, w); h = Mathf.Max(4, h); r = Mathf.Clamp(r, 0, Mathf.Min(w, h) / 2);
            int colorHash = c.GetHashCode();
            var key = (w, h, r, colorHash);
            if (_roundedCache.TryGetValue(key, out var cached) && cached != null) return cached;

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            var pixels = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    pixels[y * w + x] = new Color(c.r, c.g, c.b, c.a * CornerAlpha(x, y, w, h, r));

            tex.SetPixels(pixels);
            tex.Apply(false);
            _roundedCache[key] = tex;
            return tex;
        }

        static float CornerAlpha(int x, int y, int w, int h, int r)
        {
            if (r <= 0) return 1f;
            float px = x + 0.5f, py = y + 0.5f;
            float cx = Mathf.Clamp(px, r, w - r);
            float cy = Mathf.Clamp(py, r, h - r);
            float dx = px - cx, dy = py - cy;
            float dist = Mathf.Sqrt(dx * dx + dy * dy);
            return 1f - Mathf.Clamp01((dist - r + 2f) / 2f);
        }

        private static readonly Dictionary<int, GUIStyle> _roundedShapes = new Dictionary<int, GUIStyle>();

        public static void DrawShadow(Rect r, int radius = 20, float offsetY = 8f, float strength = 0.28f, float blur = 1.35f)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (MenuStyle.FastInterface) return;
            r.y += offsetY;
            DrawRounded(r, new Color(0f, 0f, 0f, strength * 0.55f), radius);
        }

        public static void DrawRounded(Rect r, Color c, int radius = 14)
        {
            if (Event.current.type != EventType.Repaint || r.width <= 0f || r.height <= 0f) return;
            if (MenuStyle.FastInterface)
            {
                Color tint = GUI.color;
                GUI.color = tint * c;
                GUI.DrawTexture(r, Texture2D.whiteTexture);
                GUI.color = tint;
                return;
            }
            if (!MenuStyle.FastInterface && VectorGlassUI.Draw(r, c, radius, false)) return;
            radius = Mathf.Clamp(radius, 0, Mathf.Min(96, Mathf.FloorToInt(Mathf.Min(r.width, r.height) * 0.5f)));
            if (!_roundedShapes.TryGetValue(radius, out var shape))
            {
                int size = Mathf.Max(4, radius * 2 + 2);
                shape = new GUIStyle(GUIStyle.none)
                {
                    normal = { background = MakeRoundedTex(Color.white, size, size, radius) },
                    border = new RectOffset(radius, radius, radius, radius)
                };
                _roundedShapes[radius] = shape;
            }
            Color previous = GUI.color;
            GUI.color = previous * c;
            shape.Draw(r, GUIContent.none, false, false, false, false);
            GUI.color = previous;
        }

        public static void DrawGlass(Rect rect, Color fill, int radius, bool panel = false)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (MenuStyle.FastInterface) { DrawRounded(rect, fill, radius); return; }
            if (VectorGlassUI.Draw(rect, fill, radius, true, panel)) return;
            DrawOutline(rect, new Color(0.72f, 0.82f, 1f, 0.22f), radius, 1f);
            DrawRounded(rect, fill, radius);
            Rect inner = new Rect(rect.x + 2f, rect.y + 2f, rect.width - 4f, rect.height - 4f);
            DrawRounded(inner, new Color(0.72f, 0.82f, 1f, 0.035f), Mathf.Max(0, radius - 2));
            // A clipped highlight follows the rounded top edge without changing hit rectangles.
            GUI.BeginGroup(new Rect(rect.x, rect.y, rect.width, Mathf.Min(5f, rect.height)));
            DrawRounded(new Rect(1f, 1f, rect.width - 2f, rect.height - 2f), new Color(0.82f, 0.90f, 1f, 0.11f), radius);
            GUI.EndGroup();
        }

        public static void DrawOutline(Rect r, Color outlineColor, int radius, float thickness)
        {
            if (MenuStyle.FastInterface) return;
            Rect outer = new Rect(r.x - thickness, r.y - thickness, r.width + thickness * 2f, r.height + thickness * 2f);
            DrawRounded(outer, outlineColor, Mathf.RoundToInt(radius + thickness));
        }

        public static GUIStyle CardRoundedS(Color bg, int radius = 14) =>
            new GUIStyle(GUI.skin.box)
            {
                normal = { background = MakeRoundedTex(bg, 80, 80, radius) },
                border = new RectOffset(radius, radius, radius, radius),
                padding = new RectOffset(14, 14, 12, 12),
                margin = new RectOffset(0, 0, CardMargin, CardMargin)
            };

        public static GUIStyle BtnRoundedS(Color bg, Color tc, float s = 10, int radius = 10) =>
            new GUIStyle(GUI.skin.button)
            {
                fontSize = Px(s),
                fontStyle = FontStyle.Normal,
                font = FontFor(true),
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = tc, background = MakeRoundedTex(bg, 80, 40, radius) },
                hover = { textColor = tc, background = MakeRoundedTex(bg, 80, 40, radius) },
                active = { textColor = tc, background = MakeRoundedTex(bg, 80, 40, radius) },
                border = new RectOffset(radius, radius, radius, radius),
                padding = new RectOffset(10, 10, 4, 4),
                margin = new RectOffset(0, 0, RowMargin, RowMargin),
                wordWrap = true
            };

        private static GUIStyle _emptyScrollStyle;

        public static void ClearRoundedCache()
        {
            foreach (var kv in _roundedCache) if (kv.Value != null) UnityEngine.Object.Destroy(kv.Value);
            _roundedCache.Clear();
            _roundedShapes.Clear();
            ClearStyles();
        }
    }

}
