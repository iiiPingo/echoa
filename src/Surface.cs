using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Echoa
{
    // Tactile surface materiality, WCAG contrast helpers, and bounded GDI+ brush/pen/path cache (zero leaks, zero 1px gradient seams).
    static class Surface
    {
        static readonly Dictionary<int, SolidBrush> brushes = new Dictionary<int, SolidBrush>();
        static readonly Dictionary<long, Pen> pens = new Dictionary<long, Pen>();
        static readonly Dictionary<long, GraphicsPath> unitPaths = new Dictionary<long, GraphicsPath>();

        public static SolidBrush Brush(Color c)
        {
            int key = c.ToArgb();
            if (brushes.TryGetValue(key, out var b)) return b;
            if (brushes.Count >= 256) ClearBrushes();
            b = new SolidBrush(c);
            brushes[key] = b;
            return b;
        }

        public static Pen PenOf(Color c, float width = 1f)
        {
            int wMilli = Math.Max(100, (int)Math.Round(width * 100f));
            long key = ((long)(uint)c.ToArgb() << 20) | (uint)wMilli;
            if (pens.TryGetValue(key, out var p)) return p;
            if (pens.Count >= 256) ClearPens();
            p = new Pen(c, wMilli / 100f);
            pens[key] = p;
            return p;
        }

        // Cached rounded path translated to r, avoiding per-frame allocations when size/radius repeat.
        public static GraphicsPath RoundPath(RectangleF r, float rad)
        {
            int qw = (int)Math.Round(r.Width * 4f);
            int qh = (int)Math.Round(r.Height * 4f);
            int qr = (int)Math.Round(rad * 4f);
            if (qw < 4 || qh < 4)
            {
                var empty = new GraphicsPath();
                if (r.Width > 0 && r.Height > 0) empty.AddRectangle(r);
                return empty;
            }
            long key = ((long)qw << 36) | ((long)qh << 16) | (uint)Math.Max(0, Math.Min(65535, qr));
            if (!unitPaths.TryGetValue(key, out var proto))
            {
                if (unitPaths.Count >= 256) ClearPaths();
                proto = Theme.Round(new RectangleF(0f, 0f, r.Width, r.Height), rad);
                unitPaths[key] = proto;
            }
            var copy = (GraphicsPath)proto.Clone();
            if (r.X != 0f || r.Y != 0f)
            {
                using (var m = new Matrix())
                {
                    m.Translate(r.X, r.Y);
                    copy.Transform(m);
                }
            }
            return copy;
        }

        static void ClearBrushes() { foreach (var b in brushes.Values) b.Dispose(); brushes.Clear(); }
        static void ClearPens() { foreach (var p in pens.Values) p.Dispose(); pens.Clear(); }
        static void ClearPaths() { foreach (var p in unitPaths.Values) p.Dispose(); unitPaths.Clear(); }

        public static void ClearCache()
        {
            ClearBrushes();
            ClearPens();
            ClearPaths();
        }

        // ---------------------------------------------------------------- WCAG relative luminance & contrast safety
        public static double RelativeLuminance(Color c)
        {
            double Ch(int v)
            {
                double x = v / 255.0;
                return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
        }

        public static double ContrastRatio(Color a, Color b)
        {
            double l1 = RelativeLuminance(a), l2 = RelativeLuminance(b);
            if (l1 < l2) { double t = l1; l1 = l2; l2 = t; }
            return (l1 + 0.05) / (l2 + 0.05);
        }

        // Guaranteed readable ink on luminous accent fills across all presets and custom colours.
        public static Color InkOnAccent(Color accent)
        {
            var darkInk = Color.FromArgb(16, 14, 12);
            var lightInk = Color.FromArgb(253, 252, 249);
            return ContrastRatio(accent, darkInk) >= ContrastRatio(accent, lightInk) ? darkInk : lightInk;
        }

        // Guaranteed readable accent text/glyph colour against current theme surfaces.
        public static Color ReadableAccentText(Color accent, ThemeMode mode, Color bgSurface)
        {
            if (mode == ThemeMode.Light)
            {
                Color c = Theme.Mix(accent, Color.FromArgb(22, 18, 14), 0.45f);
                for (int step = 0; step < 8 && ContrastRatio(c, bgSurface) < 4.5; step++)
                    c = Theme.Mix(c, Color.FromArgb(18, 15, 12), 0.18f);
                return c;
            }
            if (ContrastRatio(accent, bgSurface) >= 3.2) return accent;
            Color lifted = accent;
            for (int step = 0; step < 8 && ContrastRatio(lifted, bgSurface) < 4.2; step++)
                lifted = Theme.Mix(lifted, Color.White, 0.2f);
            return lifted;
        }

        // Vertical gradient fill without 1px GDI+ wrap-around seam (inflates bounds by 1px with TileFlipXY).
        public static void FillVerticalGradient(Graphics g, GraphicsPath path, RectangleF bounds, Color top, Color bottom)
        {
            if (bounds.Width < 1f || bounds.Height < 1f) return;
            if (top.ToArgb() == bottom.ToArgb())
            {
                g.FillPath(Brush(top), path);
                return;
            }
            var gr = new RectangleF(bounds.X, bounds.Y - 1f, Math.Max(1f, bounds.Width), Math.Max(2f, bounds.Height + 2f));
            using (var lg = new LinearGradientBrush(gr, top, bottom, LinearGradientMode.Vertical))
            {
                lg.WrapMode = WrapMode.TileFlipXY;
                g.FillPath(lg, path);
            }
        }

        // Elevated card / row with subtle vertical sheen, directional 1px specular top rim, and crisp warm border on Light/OLED.
        public static void DrawCard(Graphics g, RectangleF r, Color baseFill, float rad, float scale, float elevation = 1f, bool shadow = false)
        {
            if (r.Width < 1f || r.Height < 1f) return;
            float s = Math.Max(1f, scale);
            elevation = Math.Max(0f, Math.Min(1.5f, elevation));

            if (shadow && elevation > 0.05f)
            {
                Color sh = Theme.IsLight
                    ? Color.FromArgb((int)Math.Round(18 * Math.Min(1f, elevation)), 30, 24, 16)
                    : Theme.Mode == ThemeMode.Dark
                        ? Color.FromArgb((int)Math.Round(44 * Math.Min(1f, elevation)), 0, 0, 0)
                        : Color.Empty;
                if (!sh.IsEmpty && sh.A > 0)
                {
                    var sr = new RectangleF(r.X, r.Y + s, r.Width, r.Height + s * 0.5f);
                    using (var sp = RoundPath(sr, rad + s * 0.5f))
                        g.FillPath(Brush(sh), sp);
                }
            }

            Color top, bottom;
            if (Theme.IsLight)
            {
                Color warmPeak = Color.FromArgb(242, 237, 228); // #F2EDE4
                top = Theme.Mix(baseFill, warmPeak, 0.30f * Math.Min(1f, elevation));
                bottom = Theme.Mix(baseFill, Color.FromArgb(206, 197, 182), 0.14f * Math.Min(1f, elevation)); // #CEC5B6
            }
            else if (Theme.Mode == ThemeMode.Oled)
            {
                top = Theme.Mix(baseFill, Color.FromArgb(44, 44, 52), 0.26f * Math.Min(1f, elevation));
                bottom = baseFill;
            }
            else
            {
                top = Theme.Mix(baseFill, Color.White, 0.038f * Math.Min(1f, elevation));
                bottom = Theme.Mix(baseFill, Color.Black, 0.028f * Math.Min(1f, elevation));
            }

            using (var path = RoundPath(r, rad))
                FillVerticalGradient(g, path, r, top, bottom);

            // Directional 1px top highlight / catch-light inside the card's upper rim
            if (elevation > 0.1f && r.Height >= 6f)
            {
                var inner = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f);
                Color rimColor = Theme.IsLight
                    ? Color.FromArgb((int)Math.Round(115 * Math.Min(1f, elevation)), 242, 237, 228) // #F2EDE4 at ~45% alpha
                    : Color.FromArgb((int)Math.Round((Theme.Mode == ThemeMode.Oled ? 24 : 20) * Math.Min(1f, elevation)), 255, 255, 255);
                float clipH = Math.Max(2f, Math.Min(rad + 2f * s, r.Height * 0.45f));
                var st = g.Save();
                g.SetClip(new RectangleF(r.X, r.Y, r.Width, clipH), CombineMode.Intersect);
                using (var ip = RoundPath(inner, Math.Max(1f, rad - 0.5f)))
                    g.DrawPath(PenOf(rimColor, 1f), ip);
                g.Restore(st);
            }

            // Crisp hairline border on OLED (#1F1F24) and Light (#BEB4A4), subtle low-alpha border on Dark when elevated > 1
            if (!Theme.Hairline.IsEmpty)
            {
                var edgeR = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f);
                using (var ep = RoundPath(edgeR, Math.Max(1f, rad - 0.5f)))
                    g.DrawPath(PenOf(Theme.Hairline, Math.Max(1f, s)), ep);
            }
        }

        // Luminous accent fill for primary buttons, active pills, and checked toggles ONLY (never volume sliders).
        public static void DrawAccentFill(Graphics g, RectangleF r, Color accent, float rad, float scale, float hoverT = 0f, float pressT = 0f)
        {
            if (r.Width < 1f || r.Height < 1f) return;
            float s = Math.Max(1f, scale);
            hoverT = Motion.Clamp01(hoverT);
            pressT = Motion.Clamp01(pressT);

            Color lifted = Theme.Mix(accent, Color.White, 0.14f + 0.08f * hoverT - 0.07f * pressT);
            Color deep = Theme.Mix(accent, Color.Black, 0.08f - 0.03f * hoverT + 0.06f * pressT);

            using (var path = RoundPath(r, rad))
                FillVerticalGradient(g, path, r, lifted, deep);

            if (r.Height >= 6f)
            {
                var inner = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f);
                float clipH = Math.Max(2f, Math.Min(rad + 2f * s, r.Height * 0.5f));
                var st = g.Save();
                g.SetClip(new RectangleF(r.X, r.Y, r.Width, clipH), CombineMode.Intersect);
                using (var ip = RoundPath(inner, Math.Max(1f, rad - 0.5f)))
                    g.DrawPath(PenOf(Color.FromArgb((int)Math.Round(92 * (1f - 0.4f * pressT)), 255, 255, 255), 1f), ip);
                g.Restore(st);
            }

            if (Theme.IsLight)
            {
                var edgeR = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f);
                using (var ep = RoundPath(edgeR, Math.Max(1f, rad - 0.5f)))
                    g.DrawPath(PenOf(Color.FromArgb(46, 20, 16, 12), 1f), ep);
            }
        }

        // Animated glowing focus ring around inputs and dropdowns.
        public static void DrawFocusRing(Graphics g, RectangleF r, float rad, float scale, float focusT)
        {
            focusT = Motion.Clamp01(focusT);
            if (focusT <= 0.01f) return;
            float s = Math.Max(1f, scale);
            var halo = RectangleF.Inflate(r, 1.5f * s, 1.5f * s);
            int glowA = (int)Math.Round((Theme.IsLight ? 52 : 44) * focusT);
            if (glowA > 1)
            {
                using (var hp = RoundPath(halo, rad + 1.5f * s))
                    g.DrawPath(PenOf(Color.FromArgb(glowA, Theme.Accent), 2.2f * s), hp);
            }
            Color stroke = Theme.Mix(Theme.Hairline.IsEmpty ? Theme.Border : Theme.Hairline, Theme.Accent, focusT);
            using (var ip = RoundPath(r, rad))
                g.DrawPath(PenOf(stroke, Math.Max(1.1f, s * 1.15f)), ip);
        }

        // Razor-sharp solid Theme.Accent volume slider with spring hover-inflation, subtle hover track tint, and blooming circular knob.
        public static void DrawVolumeSlider(Graphics g, RectangleF baseTrack, float val, bool enabled, float hoverT, float pressT, float muteT, float scale, bool focused = false)
        {
            float s = Math.Max(1f, scale);
            val = Motion.Clamp01(val);
            hoverT = Motion.Clamp01(hoverT);
            pressT = Motion.Clamp01(pressT);
            muteT = Motion.Clamp01(muteT);

            // Spring hover-inflation: ~4px idle -> ~6.5px hovered
            float idleH = Math.Max(2f, (float)Math.Round(4f * s));
            float hotH = Math.Max(idleH + 2f, (float)Math.Round(6.5f * s));
            float th = idleH + (hotH - idleH) * hoverT;
            float cy = baseTrack.Y + baseTrack.Height / 2f;
            var t = new RectangleF(baseTrack.X, cy - th / 2f, baseTrack.Width, th);

            Color trackCol = Theme.Mix(Theme.Track, Theme.Text, 0.08f * hoverT);
            using (var tp = RoundPath(t, th / 2f))
                g.FillPath(Brush(trackCol), tp);

            // Solid razor-sharp Theme.Accent fill (smoothly crossfaded with Dim when muted)
            Color activeFill = !enabled ? Theme.Dim : Theme.Mix(Theme.Accent, Theme.Dim, muteT);
            float x = t.X + t.Width * val;
            float fillW = x - t.X;
            if (fillW >= 1f)
            {
                var fr = new RectangleF(t.X, t.Y, Math.Max(Math.Min(th, fillW), fillW), th);
                using (var fp = RoundPath(fr, th / 2f))
                    g.FillPath(Brush(activeFill), fp);
            }

            // Crisp blooming circular knob
            var c = new PointF(x, cy);
            float bloom = hoverT * (1f - 0.35f * pressT);
            float outerR = (8.0f + 1.8f * bloom - 0.5f * pressT) * s;
            float midR = Math.Max(1f, outerR - 1.05f * s);
            float coreR = (4.4f + 1.8f * hoverT - 1.1f * pressT) * s;

            // Subtle crisp ambient shadow under knob
            int shA = Theme.IsLight ? 26 : Theme.Mode == ThemeMode.Dark ? 55 : 0;
            if (shA > 0)
                g.FillEllipse(Brush(Color.FromArgb(shA, 0, 0, 0)), c.X - outerR, c.Y - outerR + 0.8f * s, outerR * 2f, outerR * 2f);

            Color edgeCol = focused ? Theme.Sub : Theme.Mix(Theme.ThumbEdge, activeFill, 0.25f * hoverT);
            g.FillEllipse(Brush(edgeCol), c.X - outerR, c.Y - outerR, outerR * 2f, outerR * 2f);
            g.FillEllipse(Brush(Theme.ThumbOuter), c.X - midR, c.Y - midR, midR * 2f, midR * 2f);

            Color coreCol = !enabled ? Theme.Dim : Theme.Mix(hoverT > 0.5f && pressT < 0.2f ? Theme.AccentHover : Theme.Accent, Theme.Sub, muteT);
            g.FillEllipse(Brush(coreCol), c.X - coreR, c.Y - coreR, coreR * 2f, coreR * 2f);
        }

        // Slim auto-fading overlay scrollbar thumb.
        public static void DrawScrollbar(Graphics g, float x, float trackTop, float trackH, int contentH, int viewH, int scroll, float alpha, float scale)
        {
            if (contentH <= viewH || viewH <= 0 || alpha <= 0.01f) return;
            float s = Math.Max(1f, scale);
            float w = Math.Max(2.5f, 3f * s);
            float thumbH = Math.Max(22f * s, trackH * viewH / contentH);
            float maxScroll = Math.Max(1f, contentH - viewH);
            float thumbY = trackTop + (trackH - thumbH) * Math.Max(0f, Math.Min(1f, scroll / maxScroll));
            Color baseCol = Theme.Mix(Theme.Border, Theme.Sub, 0.45f);
            int a = (int)Math.Round(255 * Math.Max(0f, Math.Min(1f, alpha)) * (Theme.IsLight ? 0.72f : 0.65f));
            if (a <= 2) return;
            var r = new RectangleF(x, thumbY, w, thumbH);
            using (var p = RoundPath(r, w / 2f))
                g.FillPath(Brush(Color.FromArgb(a, baseCol)), p);
        }
    }
}
