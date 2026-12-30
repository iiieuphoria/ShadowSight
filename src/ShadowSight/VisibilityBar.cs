using EFT;
using UnityEngine;

namespace ShadowSight
{
    /// <summary>
    /// Upper-right HUD visibility bar with active factor icons to its left.
    /// Recomputed 4x per second from the same math the vision patch uses; drawn only on Repaint with zero per-frame allocations.
    /// </summary>
    internal static class VisibilityBar
    {
        const float Width = 140f, Height = 6f, Y = 20f;
        const float IconSize = 14f, IconPad = 2f, IconGap = 4f, BarIconGap = 8f;
        static float X => Screen.width - Width - 20f;

        static readonly Color ConcealColor = new Color(0.42f, 0.90f, 0.54f, 0.95f);
        static readonly Color ExposeColor = new Color(0.95f, 0.36f, 0.30f, 0.95f);
        static readonly Color WarnColor = new Color(0.98f, 0.72f, 0.25f, 0.95f);
        static readonly Color IrColor = new Color(0.76f, 0.52f, 0.98f, 0.95f);
        static readonly Color BackdropColor = new Color(0f, 0f, 0f, 0.52f);
        static readonly Color ShadowColor = new Color(0f, 0f, 0f, 0.80f);

        static Texture2D _pixel;
        static Texture2D _icoShadow, _icoFoliage, _icoCover, _icoCamo, _icoSun, _icoLight, _icoFlash, _icoMove, _icoWarn;
        static GUIStyle _label, _labelShadow;
        static float _target = 0.5f, _shown = 0.5f, _nextCompute;
        static VisibilityFactors _factors;

        internal static void Draw(Player me)
        {
            if (Event.current.type != EventType.Repaint) return;

            float now = Time.time;
            if (now >= _nextCompute)
            {
                _nextCompute = now + 0.25f;
                Compute(me, now, out _target, out _factors);
            }
            _shown = Mathf.Lerp(_shown, _target, Mathf.Clamp01(Time.unscaledDeltaTime * 6f)); // smooth, no flicker

            EnsureAssets();

            var old = GUI.color;
            Color barColor = _shown < 0.5f
                ? Color.Lerp(new Color(0.28f, 0.84f, 0.44f, 1f), new Color(0.92f, 0.84f, 0.32f, 1f), _shown * 2f)
                : Color.Lerp(new Color(0.92f, 0.84f, 0.32f, 1f), new Color(0.92f, 0.28f, 0.24f, 1f), (_shown - 0.5f) * 2f);

            float bx = X;
            // Bar backdrop + fill + center neutral tick
            GUI.color = BackdropColor;
            GUI.DrawTexture(new Rect(bx - 2f, Y - 2f, Width + 4f, Height + 4f), _pixel);
            GUI.color = barColor;
            GUI.DrawTexture(new Rect(bx, Y, Width * _shown, Height), _pixel);
            GUI.color = new Color(1f, 1f, 1f, 0.65f);
            GUI.DrawTexture(new Rect(bx + Width * 0.5f, Y - 2f, 1f, Height + 4f), _pixel);

            // Uniform ALL CAPS state label with subtle drop shadow & state-matched tint
            string state = _shown < 0.30f ? "CONCEALED"
                : _shown < 0.45f ? "OBSCURED"
                : _shown <= 0.55f ? "NORMAL"
                : _shown < 0.75f ? "VISIBLE"
                : "EXPOSED";

            var labelRect = new Rect(bx, Y + Height + 3f, Width, 16f);
            GUI.color = ShadowColor;
            GUI.Label(new Rect(labelRect.x + 1f, labelRect.y + 1f, labelRect.width, labelRect.height), state, _labelShadow);
            GUI.color = Color.Lerp(new Color(0.92f, 0.92f, 0.92f, 0.92f), barColor, 0.35f);
            GUI.Label(labelRect, state, _label);

            // Active factor icons to the LEFT of the bar (right-to-left: exposing closest to bar, then concealing)
            if (Plugin.ShowIcons.Value && _factors != VisibilityFactors.None)
            {
                float boxSize = IconSize + IconPad * 2f;
                float iy = Y + (Height - boxSize) * 0.5f + 2f;
                float cursorX = bx - BarIconGap - boxSize;

                // Exposing factors first (closest to bar)
                if ((_factors & VisibilityFactors.MuzzleFlash) != 0) DrawIcon(ref cursorX, iy, boxSize, _icoFlash, ExposeColor);
                if ((_factors & VisibilityFactors.TacticalLight) != 0)
                    DrawIcon(ref cursorX, iy, boxSize, _icoLight, (_factors & VisibilityFactors.IrOnly) != 0 ? IrColor : ExposeColor);
                if ((_factors & VisibilityFactors.LitUp) != 0) DrawIcon(ref cursorX, iy, boxSize, _icoSun, WarnColor);
                if ((_factors & VisibilityFactors.Moving) != 0) DrawIcon(ref cursorX, iy, boxSize, _icoMove, WarnColor);
                if ((_factors & VisibilityFactors.CamoMismatch) != 0) DrawIcon(ref cursorX, iy, boxSize, _icoWarn, WarnColor);

                // Concealing factors next
                if ((_factors & VisibilityFactors.Shadow) != 0) DrawIcon(ref cursorX, iy, boxSize, _icoShadow, ConcealColor);
                if ((_factors & VisibilityFactors.Foliage) != 0) DrawIcon(ref cursorX, iy, boxSize, _icoFoliage, ConcealColor);
                if ((_factors & VisibilityFactors.Cover) != 0) DrawIcon(ref cursorX, iy, boxSize, _icoCover, ConcealColor);
                if ((_factors & VisibilityFactors.CamoMatch) != 0) DrawIcon(ref cursorX, iy, boxSize, _icoCamo, ConcealColor);
            }

            GUI.color = old;
        }

        static void DrawIcon(ref float x, float y, float boxSize, Texture2D icon, Color tint)
        {
            GUI.color = BackdropColor;
            GUI.DrawTexture(new Rect(x, y, boxSize, boxSize), _pixel);
            GUI.color = tint;
            GUI.DrawTexture(new Rect(x + IconPad, y + IconPad, IconSize, IconSize), icon);
            x -= boxSize + IconGap;
        }

        static void Compute(Player me, float now, out float visibility, out VisibilityFactors factors)
        {
            var ai = me.AIData;
            if (!Plugin.Enabled.Value || ai == null)
            {
                visibility = 0.5f;
                factors = VisibilityFactors.None;
                return;
            }

            // Read-only: Exposures are kept fresh by SceneLightSampler; never touch ai.FlarePower here (its getter expires flares).
            var t = Plugin.Tuning;
            var sight = new Sight { Distance = 100f, TypeScale = 1f }; // past the close-range fade, typical bot without NVG
            Exposures.FillTarget(ref sight, Exposures.Get(me.ProfileId), ai, now, t);
            visibility = VisionMath.Visibility(VisionMath.TotalTimeMultiplier(sight, t), t);
            factors = VisionMath.ActiveFactors(sight, t);
        }

        static void EnsureAssets()
        {
            if (_pixel != null) return;

            _pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            _pixel.SetPixel(0, 0, Color.white);
            _pixel.Apply();

            Font font = FindBenderFont() ?? GUI.skin.label.font;
            _label = new GUIStyle(GUI.skin.label)
            {
                font = font,
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                padding = new RectOffset(),
                alignment = TextAnchor.UpperRight,
            };
            _label.normal.textColor = Color.white;
            _labelShadow = new GUIStyle(_label);

            // Crisp 12x12 pixel-art icons (row 0 = top), tinted via GUI.color at draw time.
            _icoShadow = MakeIcon(
                ".....XXXX...",
                "...XXXXXX...",
                "..XXXX......",
                ".XXXX.......",
                ".XXX........",
                ".XXX........",
                ".XXX........",
                ".XXXX.......",
                "..XXXX......",
                "...XXXXXX...",
                ".....XXXX...",
                "............");

            _icoFoliage = MakeIcon(
                ".......XXXX.",
                ".....XXXXXX.",
                "....XXXXXXX.",
                "...XXXX.XXX.",
                "..XXXX.XXXX.",
                "..XXX.XXXX..",
                ".XXX.XXXX...",
                ".XX.XXXX....",
                "..X.XX......",
                ".X..........",
                "X...........",
                "............");

            _icoCover = MakeIcon(
                "....XXXX....",
                "..XXXXXXXX..",
                ".XXXXXXXXXX.",
                ".XX......XX.",
                ".XX..XX..XX.",
                ".XX..XX..XX.",
                ".XX......XX.",
                "..XX....XX..",
                "...XX..XX...",
                "....XXXX....",
                ".....XX.....",
                "............");

            _icoCamo = MakeIcon(
                ".....XX.....",
                "....XXXX....",
                "...XX..XX...",
                "..XX....XX..",
                ".XX..XX..XX.",
                "XX..XXXX..XX",
                "XX..XXXX..XX",
                ".XX..XX..XX.",
                "..XX....XX..",
                "...XX..XX...",
                "....XXXX....",
                ".....XX.....");

            _icoSun = MakeIcon(
                ".....XX.....",
                ".X...XX...X.",
                "..X......X..",
                "....XXXX....",
                "...XXXXXX...",
                "XX.XXXXXX.XX",
                "XX.XXXXXX.XX",
                "...XXXXXX...",
                "....XXXX....",
                "..X......X..",
                ".X...XX...X.",
                ".....XX.....");

            _icoLight = MakeIcon(
                ".......X....",
                "........X...",
                "......X..X..",
                "XXXXXXX...X.",
                "XXXXXXX....X",
                "XXXXXXX....X",
                "XXXXXXX....X",
                "XXXXXXX...X.",
                "......X..X..",
                "........X...",
                ".......X....",
                "............");

            _icoFlash = MakeIcon(
                ".....XX.....",
                ".X...XX...X.",
                "..XX.XX.XX..",
                "...XXXXXX...",
                "..XXXXXXXX..",
                "XXXXXXXXXXXX",
                "XXXXXXXXXXXX",
                "..XXXXXXXX..",
                "...XXXXXX...",
                "..XX.XX.XX..",
                ".X...XX...X.",
                ".....XX.....");

            _icoMove = MakeIcon(
                "............",
                ".XX....XX...",
                "..XX....XX..",
                "...XX....XX.",
                "....XX....XX",
                ".....XX...XX",
                ".....XX...XX",
                "....XX....XX",
                "...XX....XX.",
                "..XX....XX..",
                ".XX....XX...",
                "............");

            _icoWarn = MakeIcon(
                ".....XX.....",
                "....XXXX....",
                "....XXXX....",
                "...XX..XX...",
                "...XX..XX...",
                "..XX.XX.XX..",
                "..XX.XX.XX..",
                ".XX..XX..XX.",
                ".XX......XX.",
                "XX...XX...XX",
                "XXXXXXXXXXXX",
                "............");
        }

        static Font FindBenderFont()
        {
            var fonts = Resources.FindObjectsOfTypeAll<Font>();
            if (fonts == null) return null;
            for (int i = 0; i < fonts.Length; i++)
            {
                var f = fonts[i];
                if (f != null && f.name != null && f.name.IndexOf("Bender", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    return f;
            }
            return null;
        }

        static Texture2D MakeIcon(params string[] rows)
        {
            int h = rows.Length, w = rows[0].Length;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            for (int y = 0; y < h; y++)
            {
                string row = rows[h - 1 - y]; // Unity Texture2D y=0 is bottom
                for (int x = 0; x < w; x++)
                    tex.SetPixel(x, y, row[x] == 'X' ? Color.white : Color.clear);
            }
            tex.Apply();
            return tex;
        }
    }
}
