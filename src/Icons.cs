using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Echoa
{
    static class Icons
    {
        // crisp vector Shazam "S" mark: two 180-degree symmetric interlocking curved links
        public static void Shazam(Graphics g, RectangleF r, Color c, float weight = .125f, float least = 1.45f)
        {
            float n = Math.Min(r.Width, r.Height);
            if (n < 2f) return;
            if (Glaze.On) { Glaze.Art("shazam" + weight, r, c, (g2, r2) => Shazam(g2, r2, Color.White, weight, least)); return; }
            var st = g.Save();
            var oldSmooth = g.SmoothingMode;
            var oldPixel = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            try
            {
                float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
                float rad = n * 0.205f;
                float oy = n * 0.102f;
                float dx = n * 0.125f;
                float sw = Math.Max(least, n * weight);
                g.TranslateTransform(cx, cy);
                g.RotateTransform(-45f);
                using (var path = new GraphicsPath())
                using (var pen = new Pen(c, sw) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    // top-right link: outer arm -> 180-deg semicircle -> inner arm hooking through center
                    path.AddLine(-n * 0.03f, -oy - rad, dx, -oy - rad);
                    path.AddArc(dx - rad, -oy - rad, rad * 2f, rad * 2f, -90f, 180f);
                    path.AddLine(dx, -oy + rad, -n * 0.09f, -oy + rad);
                    g.DrawPath(pen, path);
                    g.RotateTransform(180f);
                    g.DrawPath(pen, path);
                }
            }
            finally
            {
                g.SmoothingMode = oldSmooth;
                g.PixelOffsetMode = oldPixel;
                g.Restore(st);
            }
        }

        // in the side menu: as fine as the icons beside it
        public static void Listen(Graphics g, RectangleF r, Color c) => Shazam(g, r, c, .082f, 1.2f);

        // the app's own icon at the exact size the flyout draws it (crisper than scaling a 32 px icon)
        public static Bitmap FromExe(string path, int px, int index = 0)
        {
            try
            {
                var h = new IntPtr[1];
                var ids = new int[1];
                if (Native.PrivateExtractIcons(path, index, px, px, h, ids, 1, 0) > 0 && h[0] != IntPtr.Zero)
                {
                    try { using (var ico = Icon.FromHandle(h[0])) return ico.ToBitmap(); }
                    finally { Native.DestroyIcon(h[0]); }
                }
            }
            catch { }
            try
            {
                using (var ico = Icon.ExtractAssociatedIcon(path))
                {
                    if (ico == null) return null;
                    var bmp = new Bitmap(px, px);
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawIcon(ico, new Rectangle(0, 0, px, px));
                    }
                    return bmp;
                }
            }
            catch { return null; }
        }
    }

    struct ShazamPulseRing
    {
        public float Progress;
        public float Radius;
        public float Alpha;
    }

    struct ShazamPulseState
    {
        public float Cycle;
        public float DiscScale;
        public float GlyphScale;
        public ShazamPulseRing Ring0;
        public ShazamPulseRing Ring1;
    }

    // Pure animation math for the Shazam listening pulse: two staggered expanding rings + rhythmic breathe
    static class ShazamPulse
    {
        public const double PeriodSeconds = 1.4;

        public static ShazamPulseState Evaluate(double elapsedSeconds)
        {
            double sec = elapsedSeconds < 0 ? 0 : elapsedSeconds;
            float c = (float)((sec % PeriodSeconds) / PeriodSeconds);
            float breathe = (float)(0.5 - 0.5 * Math.Cos(c * Math.PI * 2.0));
            return new ShazamPulseState
            {
                Cycle = c,
                DiscScale = 1f + 0.06f * breathe,
                GlyphScale = 1f + 0.08f * breathe,
                Ring0 = Ring(c),
                Ring1 = Ring((c + 0.5f) % 1f),
            };
        }

        static ShazamPulseRing Ring(float p)
        {
            float inv = 1f - p;
            float radius = 1f - inv * inv * inv;
            float fadeIn = p < 0.08f ? p / 0.08f : 1f;
            float fadeOut = inv * inv;
            return new ShazamPulseRing { Progress = p, Radius = radius, Alpha = fadeIn * fadeOut };
        }
    }
}
