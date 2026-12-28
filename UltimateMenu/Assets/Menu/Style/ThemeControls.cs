// Draws controls for changing menu colors and appearance.

using System.Collections.Generic;
using UnityEngine;

namespace UltimateMenu
{
    public partial class MenuUI
    {
        void DrawThemeChoices()
        {
            int mode = Theme.Current == ThemePreset.Clair ? 0 : 1;
            int chosen = ModePicker(new[] { I18n.T("Core.theme_light"), I18n.T("Core.theme_dark") }, mode, 2);
            if (chosen != mode) Theme.SetSimpleMode(chosen == 0);
            Color color = Theme.Accent;
            if (ColorPickerHSV(ref color)) Theme.SetSimpleColor(color);
        }

        static void DrawDisc(Vector2 center, float size, Color color) =>
            UI.DrawRounded(new Rect(center.x - size * .5f, center.y - size * .5f, size, size), color, Mathf.RoundToInt(size * .5f));

        // The menu shapes darken their color a little. Color previews must show the exact one.
        static void DrawTrueColor(Rect rect, Color color, float radius)
        {
            color.a = 1f;
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, color * GUI.color, 0f, radius);
        }

        // Remembers the position in the square: black, white and gray alone do not tell which color they came from.
        sealed class PickerState
        {
            public float H, S, V;
            Color _last = new Color(-1f, -1f, -1f);
            public Color Color => Color.HSVToRGB(H, S, V);
            public void Follow(Color color)
            {
                if (Mathf.Abs(color.r - _last.r) + Mathf.Abs(color.g - _last.g) + Mathf.Abs(color.b - _last.b) < .004f) return;
                _last = color;
                Color.RGBToHSV(color, out float hue, out float saturation, out V);
                if (V > 0f) S = saturation;
                if (V > 0f && saturation > 0f) H = hue;
            }
            public void Remember(Color color) => _last = color;
        }
        readonly Dictionary<int, PickerState> _pickers = new Dictionary<int, PickerState>();

        const int HueSteps = 180;
        static readonly Texture2D[] ColorSquares = new Texture2D[HueSteps];
        static Texture2D _hueTexture;
        static Texture2D PickerTexture(int width, int height, System.Func<float, float, Color> paint)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color[width * height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    pixels[y * width + x] = paint(x / (width - 1f), height > 1 ? y / (height - 1f) : 1f);
            texture.SetPixels(pixels);
            texture.Apply(false, true);
            return texture;
        }
        static Texture2D ColorSquare(float hue)
        {
            int step = Mathf.RoundToInt(hue * HueSteps) % HueSteps;
            if (ColorSquares[step] == null)
                ColorSquares[step] = PickerTexture(48, 48, (x, y) => Color.HSVToRGB(step / (float)HueSteps, x, y));
            return ColorSquares[step];
        }

        // Square: white on the left, the full color on the right, black at the bottom. The bar below chooses which color.
        public bool ColorPickerHSV(ref Color color, string label = "")
        {
            if (!string.IsNullOrEmpty(label)) Label(label, Theme.Text, 10);
            float scale = UI.Scale;
            int squareId = GUIUtility.GetControlID(FocusType.Passive), hueId = GUIUtility.GetControlID(FocusType.Passive);
            if (!_pickers.TryGetValue(squareId, out var picker)) _pickers[squareId] = picker = new PickerState();
            picker.Follow(color);

            Rect square = GUILayoutUtility.GetRect(GUIContent.none, UI.RowStyle, GUILayout.Height(130f * scale), GUILayout.ExpandWidth(true));
            Rect row = GUILayoutUtility.GetRect(GUIContent.none, UI.RowStyle, GUILayout.Height(24f * scale), GUILayout.ExpandWidth(true));
            var preview = new Rect(row.xMax - 44f * scale, row.y, 44f * scale, row.height);
            var hueBar = new Rect(row.x, row.center.y - 8f * scale, row.width - 56f * scale, 16f * scale);

            bool changed = false;
            float hue = picker.H;
            if (DragInside(square, squareId, out Vector2 at)) { picker.S = at.x; picker.V = 1f - at.y; changed = true; }
            if (DragInside(new Rect(hueBar.x, row.y, hueBar.width, row.height), hueId, out at)) hue = at.x;
            if (_vrInDraw)
            {
                const int columns = 6, rows = 4;
                for (int i = 0; i < columns * rows; i++)
                {
                    int x = i % columns, y = i / columns;
                    var target = new Rect(square.x + square.width * x / columns, square.y + square.height * y / rows, square.width / columns, square.height / rows);
                    if (!ControlButton(target, new GUIContent("", label + " " + i), GUIStyle.none)) continue;
                    picker.S = x / (columns - 1f); picker.V = 1f - y / (rows - 1f); changed = true;
                }
                hue = AdjustVrSlider(hueBar, "hue " + label, hue, 0f, 1f, false);
            }
            if (!Mathf.Approximately(hue, picker.H))
            {
                picker.H = hue; changed = true;
                // From black, white or gray the bar alone would change nothing: jump to the full color.
                if (picker.S < .1f || picker.V < .1f) picker.S = picker.V = 1f;
            }
            if (changed)
            {
                float alpha = color.a;
                color = picker.Color;
                color.a = alpha;
                picker.Remember(color);
            }

            if (Event.current.type == EventType.Repaint)
            {
                if (_hueTexture == null) _hueTexture = PickerTexture(256, 1, (x, y) => Color.HSVToRGB(x, 1f, 1f));
                GUI.DrawTexture(square, ColorSquare(picker.H), ScaleMode.StretchToFill, true, 0f, GUI.color, 0f, 10f * scale);
                GUI.DrawTexture(hueBar, _hueTexture, ScaleMode.StretchToFill, true, 0f, GUI.color, 0f, hueBar.height * .5f);
                DrawTrueColor(preview, color, 8f * scale);

                var shadow = new Color(0f, 0f, 0f, .45f);
                float inset = 8f * scale, size = 11f * scale;
                var mark = new Vector2(Mathf.Clamp(Mathf.Lerp(square.xMin, square.xMax, picker.S), square.xMin + inset, square.xMax - inset),
                    Mathf.Clamp(Mathf.Lerp(square.yMax, square.yMin, picker.V), square.yMin + inset, square.yMax - inset));
                DrawDisc(mark, size + 7f * scale, shadow);
                DrawDisc(mark, size + 5f * scale, Color.white);
                DrawTrueColor(new Rect(mark.x - size * .5f, mark.y - size * .5f, size, size), color, size * .5f);

                float hueX = Mathf.Clamp(Mathf.Lerp(hueBar.xMin, hueBar.xMax, picker.H), hueBar.xMin + 5f * scale, hueBar.xMax - 5f * scale);
                DrawDisc(new Vector2(hueX, hueBar.center.y), 24f * scale, shadow);
                DrawDisc(new Vector2(hueX, hueBar.center.y), 22f * scale, Color.white);
                DrawTrueColor(new Rect(hueX - 8f * scale, hueBar.center.y - 8f * scale, 16f * scale, 16f * scale), Color.HSVToRGB(picker.H, 1f, 1f), 8f * scale);
            }
            return changed;
        }

        // Follows the mouse from the click to the release, even outside the shape. "at" goes from 0 to 1.
        bool DragInside(Rect rect, int id, out Vector2 at)
        {
            at = Vector2.zero;
            IgnorePcGesture(rect);
            if (_vrInDraw || !GUI.enabled) return false;
            var ev = Event.current;
            EventType type = ev.GetTypeForControl(id);
            if (type == EventType.MouseDown && ev.button == 0 && rect.Contains(ev.mousePosition)) GUIUtility.hotControl = id;
            if (GUIUtility.hotControl != id) return false;
            if (type == EventType.MouseUp) { GUIUtility.hotControl = 0; ev.Use(); return false; }
            if (type != EventType.MouseDown && type != EventType.MouseDrag) return false;
            at = new Vector2(Mathf.InverseLerp(rect.xMin, rect.xMax, ev.mousePosition.x), Mathf.InverseLerp(rect.yMin, rect.yMax, ev.mousePosition.y));
            ev.Use();
            return true;
        }
    }
}
