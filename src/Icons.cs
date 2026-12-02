using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Echoa
{
    static class Icons
    {
        // "what song is this?": a dot with sound waves on both sides (Echoa's own mark, not anyone's logo)
        public static void Listen(Graphics g, RectangleF r, Color c)
        {
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                float n = Math.Min(r.Width, r.Height), cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
                float d = n * 0.24f;
                using (var b = new SolidBrush(c)) g.FillEllipse(b, cx - d / 2, cy - d / 2, d, d);
                using (var pen = new Pen(c, Math.Max(1.2f, n * 0.085f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    foreach (float rr in new[] { 0.27f, 0.44f })
                    {
                        float R = rr * n;
                        g.DrawArc(pen, cx - R, cy - R, 2 * R, 2 * R, -38, 76);
                        g.DrawArc(pen, cx - R, cy - R, 2 * R, 2 * R, 142, 76);
                    }
            }
            finally { g.SmoothingMode = old; }
        }

        // the app's own icon at the exact size the flyout draws it (crisper than scaling a 32 px icon)
        public static Bitmap FromExe(string path, int px)
        {
            try
            {
                var h = new IntPtr[1];
                var ids = new int[1];
                if (Native.PrivateExtractIcons(path, 0, px, px, h, ids, 1, 0) > 0 && h[0] != IntPtr.Zero)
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
}
