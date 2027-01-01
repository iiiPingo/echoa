using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace Echoa
{
    // Echoa's own line icons (2.0, from Refill), drawn as shapes so they stay sharp at every size and zoom and look the same
    // on every PC (no icon font needed). Each sits on a 24 x 24 grid and is written as a short path: M/L/H/V/Q/C/A/Z as in SVG
    // (capitals only), plus "O cx cy r" (a circle outline), "D cx cy r" (a filled dot) and "G cx cy inner outer teeth" (a cog).
    // A path that starts with "F:" is filled instead of outlined. The keys are the Segoe glyphs the code already uses, so a glyph
    // without a drawing here still shows from the font.
    static class Drawn
    {
        static readonly Dictionary<char, string> Paths = new Dictionary<char, string>
        {
            ['\uE7F5'] = "M7.5 3.5 H16.5 Q18.5 3.5 18.5 5.5 V18.5 Q18.5 20.5 16.5 20.5 H7.5 Q5.5 20.5 5.5 18.5 V5.5 Q5.5 3.5 7.5 3.5 Z O12 14.2 3.2 D12 7.6 1.2", // Speakers
            ['\uE7F6'] = "M4.5 15.5 V12.5 A7.5 7.5 0 0 1 19.5 12.5 V15.5 M4.5 14 H6.5 Q8 14 8 15.5 V18.5 Q8 20 6.5 20 H6 Q4.5 20 4.5 18.5 Z M19.5 14 H17.5 Q16 14 16 15.5 V18.5 Q16 20 17.5 20 H18 Q19.5 20 19.5 18.5 Z", // Headphones
            ['\uE95B'] = "M4.5 15 V12 A7.5 7.5 0 0 1 19.5 12 V15 M4.5 13.5 H6.5 Q8 13.5 8 15 V17 Q8 18.5 6.5 18.5 H6 Q4.5 18.5 4.5 17 Z M19.5 13.5 H17.5 Q16 13.5 16 15 V17 Q16 18.5 17.5 18.5 H18 Q19.5 18.5 19.5 17 Z M18.5 18.5 Q17.5 21 14.5 21 H12.5", // Headset
            ['\uE702'] = "M7 7.8 L16.5 16.2 L12 20.5 V3.5 L16.5 7.8 L7 16.2",                                               // Bluetooth
            ['\uE7F4'] = "M3.5 6 Q3.5 4.5 5 4.5 H19 Q20.5 4.5 20.5 6 V15 Q20.5 16.5 19 16.5 H5 Q3.5 16.5 3.5 15 Z M12 16.5 V20 M8 20 H16", // Monitor
            ['\uE992'] = "M4 9.5 H7.5 L12 5.5 V18.5 L7.5 14.5 H4 Z",                                                        // Volume 0
            ['\uE993'] = "M4 9.5 H7.5 L12 5.5 V18.5 L7.5 14.5 H4 Z M15.2 10 Q16.4 12 15.2 14",                              // Volume 1
            ['\uE994'] = "M4 9.5 H7.5 L12 5.5 V18.5 L7.5 14.5 H4 Z M15.2 10 Q16.4 12 15.2 14 M17.6 7.8 Q20 12 17.6 16.2",   // Volume 2
            ['\uE995'] = "M3.5 9.5 H7 L11.5 5.5 V18.5 L7 14.5 H3.5 Z M14.5 10 Q15.7 12 14.5 14 M16.9 7.8 Q19.3 12 16.9 16.2 M19.3 5.6 Q22.8 12 19.3 18.4", // Volume 3
            ['\uE74F'] = "M4 9.5 H7.5 L12 5.5 V18.5 L7.5 14.5 H4 Z M15.5 9.5 L20 14 M20 9.5 L15.5 14",                      // Muted
            ['\uE713'] = "G12 12 6.6 8.8 8 O12 12 2.8",                                                                     // Settings cog
            ['\uECAA'] = "M4.5 6 Q4.5 4.5 6 4.5 H18 Q19.5 4.5 19.5 6 V18 Q19.5 19.5 18 19.5 H6 Q4.5 19.5 4.5 18 Z M4.5 8.5 H19.5 D7 6.5 0.85 D9.5 6.5 0.85", // App
            ['\uEA8F'] = "M6.2 16.5 V11 Q6.2 5.5 12 5.5 Q17.8 5.5 17.8 11 V16.5 L19.5 18 H4.5 Z M10 20.5 H14 M12 5.5 V3.8", // System sounds
            ['\uE73E'] = "M5 12.5 L9.8 17.2 L19 7",                                                                         // Check
            ['\uE720'] = "M9 6 Q9 3 12 3 Q15 3 15 6 V11.5 Q15 14.5 12 14.5 Q9 14.5 9 11.5 Z M5.5 11 Q5.5 17.8 12 17.8 Q18.5 17.8 18.5 11 M12 17.8 V21 M8.8 21 H15.2", // Microphone
            ['\uE892'] = "F:M6.5 5 H9 V19 H6.5 Z M18.8 5.4 Q19.5 5 19.5 6 V18 Q19.5 19 18.8 18.6 L10.5 12.8 Q9.6 12 10.5 11.2 Z", // Previous
            ['\uE893'] = "F:M17.5 5 H15 V19 H17.5 Z M5.2 5.4 Q4.5 5 4.5 6 V18 Q4.5 19 5.2 18.6 L13.5 12.8 Q14.4 12 13.5 11.2 Z", // Next
            ['\uE768'] = "F:M8 5.2 Q7 4.6 7 5.8 V18.2 Q7 19.4 8 18.8 L18.6 12.8 Q19.6 12 18.6 11.2 Z",                      // Play
            ['\uE769'] = "F:M6.5 5.5 Q6.5 4.5 7.5 4.5 H9.5 Q10.5 4.5 10.5 5.5 V18.5 Q10.5 19.5 9.5 19.5 H7.5 Q6.5 19.5 6.5 18.5 Z M13.5 5.5 Q13.5 4.5 14.5 4.5 H16.5 Q17.5 4.5 17.5 5.5 V18.5 Q17.5 19.5 16.5 19.5 H14.5 Q13.5 19.5 13.5 18.5 Z", // Pause
            ['\uE8D6'] = "M9 18 V5.5 L19.5 3.5 V16 O6.75 18 2.25 O17.25 16 2.25",                                           // Music
            ['\uE70E'] = "M6 15 L12 9 L18 15",                                                                              // Chevron up
            ['\uE70D'] = "M6 9 L12 15 L18 9",                                                                               // Chevron down
            ['\uE76C'] = "M9.5 6 L15.5 12 L9.5 18",                                                                         // Chevron right
            ['\uE72B'] = "M19.5 12 H4.8 M11 5.6 L4.6 12 L11 18.4",                                                          // Back
            ['\uE72A'] = "M4.5 12 H19.2 M13 5.6 L19.4 12 L13 18.4",                                                         // Forward
            ['\uE921'] = "M5 12 H19",                                                                                      // Minimize
            ['\uE922'] = "M8 5.2 H16 Q18.8 5.2 18.8 8 V16 Q18.8 18.8 16 18.8 H8 Q5.2 18.8 5.2 16 V8 Q5.2 5.2 8 5.2 Z",       // Maximize
            ['\uE923'] = "M7 8.6 H13.4 Q15.4 8.6 15.4 10.6 V17 Q15.4 19 13.4 19 H7 Q5 19 5 17 V10.6 Q5 8.6 7 8.6 Z M9 5 H16 Q19 5 19 8 V15", // Restore
            ['\uE8BB'] = "M5.8 5.8 L18.2 18.2 M18.2 5.8 L5.8 18.2",                                                         // Close
            ['\uE710'] = "M12 5 V19 M5 12 H19",                                                                             // Add
        };

        static readonly Dictionary<char, (GraphicsPath stroke, GraphicsPath fill)> cache = new Dictionary<char, (GraphicsPath, GraphicsPath)>();

        public static bool Has(string glyph) => !string.IsNullOrEmpty(glyph) && glyph.Length == 1 && Paths.ContainsKey(glyph[0]);

        // draws the icon "size" pixels square, centred in box
        public static void Draw(Graphics g, string glyph, RectangleF box, Color color, float size) => Draw(g, glyph, box, color, size, 0.075f, 1.2f);
        // weight: the line width as a share of the size; least: the thinnest line in pixels (thin lines look broken on a low DPI screen)
        public static void Draw(Graphics g, string glyph, RectangleF box, Color color, float size, float weight, float least)
        {
            if (!Has(glyph) || size < 4) return;
            if (Glaze.On)
            {
                float n = (float)Math.Ceiling(size) + 4;      // room for the ends of the lines
                Glaze.Art("i" + glyph + size + "|" + weight, new RectangleF((float)Math.Round(box.X + (box.Width - n) / 2), (float)Math.Round(box.Y + (box.Height - n) / 2), n, n), color, (g2, r2) => Draw(g2, glyph, r2, Color.White, size, weight, least));
                return;
            }
            var (stroke, fill) = Get(glyph[0]);
            var keepS = g.SmoothingMode; var keepP = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var st = g.Save();
            try
            {
                float k = size / 24f;
                // whole pixels for the top left, so straight lines land crisply
                float x = (float)Math.Round(box.X + (box.Width - size) / 2f), y = (float)Math.Round(box.Y + (box.Height - size) / 2f);
                g.TranslateTransform(x, y);
                g.ScaleTransform(k, k);
                if (fill != null) using (var b = new SolidBrush(color)) g.FillPath(b, fill);
                if (stroke != null)
                    using (var p = new Pen(color, Math.Max(least, size * weight) / k) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                        g.DrawPath(p, stroke);
            }
            finally { g.Restore(st); g.SmoothingMode = keepS; g.PixelOffsetMode = keepP; }
        }

        // a + or a − drawn as solid bars snapped to whole pixels, centred exactly on the point it is given, so it never sits
        // a pixel off inside a round button the way a font's + or a stroked path can
        public static void PlusMinus(Graphics g, PointF centre, float arm, float weight, Color color, bool plus)
        {
            if (Glaze.On)
            {
                float wide = Math.Max(1, (float)Math.Round(weight)), half = (float)Math.Round(arm);
                Glaze.Fill(new RectangleF(centre.X - half, centre.Y - wide / 2, half * 2, wide), color, wide / 2);
                if (plus) Glaze.Fill(new RectangleF(centre.X - wide / 2, centre.Y - half, wide, half * 2), color, wide / 2);
                return;
            }
            var keepS = g.SmoothingMode; var keepP = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.None; g.PixelOffsetMode = PixelOffsetMode.Half;
            try
            {
                int w = Math.Max(1, (int)Math.Round(weight)), len = Math.Max(w + 2, (int)Math.Round(arm * 2f));
                if ((len - w) % 2 != 0) len++;                     // equal arms each side of the cross bar
                int x = (int)Math.Round(centre.X - len / 2f), y = (int)Math.Round(centre.Y - w / 2f);
                using (var b = new SolidBrush(color))
                {
                    g.FillRectangle(b, x, y, len, w);
                    if (plus) g.FillRectangle(b, x + (len - w) / 2, y - (len - w) / 2, w, len);
                }
            }
            finally { g.SmoothingMode = keepS; g.PixelOffsetMode = keepP; }
        }

        // a drop-in for TextRenderer.DrawText(g, glyph, iconFont, r, color, flags): the drawing when there is one, else the font
        public static void Glyph(Graphics g, string glyph, Font f, Rectangle r, Color color, TextFormatFlags flags = Ux.C)
        {
            if (Has(glyph)) { Draw(g, glyph, r, color, EmPixels(g, f)); return; }
            if (Glaze.On)
            {
                Glaze.Art("f" + glyph + f.SizeInPoints, r, color, (g2, r2) =>
                {
                    g2.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                    using (var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) g2.DrawString(glyph, f, Brushes.White, r2, sf);
                });
                return;
            }
            TextRenderer.DrawText(g, glyph, f, r, color, flags);
        }

        // the drawing's size for an icon font: about the size the font's own glyph had
        public static float EmPixels(Graphics g, Font f) => f.Unit == GraphicsUnit.Pixel ? f.Size : f.SizeInPoints * g.DpiY / 72f * 1.08f;

        static (GraphicsPath, GraphicsPath) Get(char c)
        {
            lock (cache)
            {
                if (cache.TryGetValue(c, out var hit)) return hit;
                string d = Paths[c];
                bool filled = d.StartsWith("F:");
                var (main, dots) = Parse(filled ? d.Substring(2) : d);
                GraphicsPath stroke = filled ? null : main, fill = filled ? main : null;
                if (dots.PointCount > 0) { if (fill == null) fill = dots; else fill.AddPath(dots, false); }
                else dots.Dispose();
                var v = (stroke, fill);
                cache[c] = v;
                return v;
            }
        }

        // the small path language above; returns the outline (or fill) and any filled dots
        public static (GraphicsPath main, GraphicsPath dots) Parse(string d)
        {
            var p = new GraphicsPath(FillMode.Winding);
            var dots = new GraphicsPath(FillMode.Winding);
            var t = d.Replace(",", " ").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int i = 0;
            PointF cur = PointF.Empty, start = PointF.Empty;
            bool open = false;
            float N() => float.Parse(t[i++], CultureInfo.InvariantCulture);
            while (i < t.Length)
            {
                string tok = t[i++];
                char cmd = tok[0];
                if (tok.Length > 1) { i--; t[i] = tok.Substring(1); }   // "M3" written without a space
                switch (cmd)
                {
                    case 'M': p.StartFigure(); cur = start = new PointF(N(), N()); open = true; break;
                    case 'L': { var n = new PointF(N(), N()); p.AddLine(cur, n); cur = n; break; }
                    case 'H': { var n = new PointF(N(), cur.Y); p.AddLine(cur, n); cur = n; break; }
                    case 'V': { var n = new PointF(cur.X, N()); p.AddLine(cur, n); cur = n; break; }
                    case 'Q':
                        {
                            var q = new PointF(N(), N()); var n = new PointF(N(), N());
                            p.AddBezier(cur, new PointF(cur.X + 2f / 3 * (q.X - cur.X), cur.Y + 2f / 3 * (q.Y - cur.Y)), new PointF(n.X + 2f / 3 * (q.X - n.X), n.Y + 2f / 3 * (q.Y - n.Y)), n);
                            cur = n; break;
                        }
                    case 'C': { var a = new PointF(N(), N()); var b = new PointF(N(), N()); var n = new PointF(N(), N()); p.AddBezier(cur, a, b, n); cur = n; break; }
                    case 'A':
                        {
                            float rx = N(), ry = N(), rot = N(); bool large = N() != 0, sweep = N() != 0; var n = new PointF(N(), N());
                            Arc(p, cur, n, rx, ry, rot, large, sweep); cur = n; break;
                        }
                    case 'Z': if (open) { p.CloseFigure(); cur = start; open = false; } break;
                    case 'O': { float cx = N(), cy = N(), r = N(); p.StartFigure(); p.AddEllipse(cx - r, cy - r, 2 * r, 2 * r); open = false; break; }
                    case 'D': { float cx = N(), cy = N(), r = N(); dots.AddEllipse(cx - r, cy - r, 2 * r, 2 * r); break; }
                    case 'G':
                        {
                            float cx = N(), cy = N(), ri = N(), ro = N(); int teeth = (int)N();
                            var pts = new List<PointF>();
                            for (int k = 0; k < teeth; k++)
                            {
                                double a0 = (k - 0.5) * 2 * Math.PI / teeth;
                                double step = 2 * Math.PI / teeth;
                                foreach (var (frac, rad) in new[] { (0.0, ri), (0.18, ro), (0.5, ro), (0.68, ri) })
                                {
                                    double a = a0 + step * (0.16 + frac * 0.95);
                                    pts.Add(new PointF(cx + (float)(Math.Cos(a) * rad), cy + (float)(Math.Sin(a) * rad)));
                                }
                            }
                            p.StartFigure(); p.AddPolygon(pts.ToArray()); open = false; break;
                        }
                    default: throw new FormatException("icon path: " + tok);
                }
            }
            return (p, dots);
        }

        // SVG's arc (end point form) as Béziers
        static void Arc(GraphicsPath p, PointF a, PointF b, float rx, float ry, float rotDeg, bool large, bool sweep)
        {
            if (rx == 0 || ry == 0) { p.AddLine(a, b); return; }
            double phi = rotDeg * Math.PI / 180, cos = Math.Cos(phi), sin = Math.Sin(phi);
            double dx = (a.X - b.X) / 2.0, dy = (a.Y - b.Y) / 2.0;
            double x1 = cos * dx + sin * dy, y1 = -sin * dx + cos * dy;
            double rxs = rx * rx, rys = ry * ry, l = x1 * x1 / rxs + y1 * y1 / rys;
            if (l > 1) { double sq = Math.Sqrt(l); rx = (float)(rx * sq); ry = (float)(ry * sq); rxs = rx * rx; rys = ry * ry; }
            double num = rxs * rys - rxs * y1 * y1 - rys * x1 * x1, den = rxs * y1 * y1 + rys * x1 * x1;
            double co = Math.Sqrt(Math.Max(0, num / den)) * (large == sweep ? -1 : 1);
            double cxp = co * rx * y1 / ry, cyp = -co * ry * x1 / rx;
            double cx = cos * cxp - sin * cyp + (a.X + b.X) / 2.0, cy = sin * cxp + cos * cyp + (a.Y + b.Y) / 2.0;
            double Ang(double ux, double uy, double vx, double vy) { double d = Math.Atan2(ux * vy - uy * vx, ux * vx + uy * vy); return d; }
            double t1 = Ang(1, 0, (x1 - cxp) / rx, (y1 - cyp) / ry);
            double dt = Ang((x1 - cxp) / rx, (y1 - cyp) / ry, (-x1 - cxp) / rx, (-y1 - cyp) / ry);
            if (!sweep && dt > 0) dt -= 2 * Math.PI; else if (sweep && dt < 0) dt += 2 * Math.PI;
            int segs = (int)Math.Ceiling(Math.Abs(dt) / (Math.PI / 2));
            double seg = dt / segs, kk = 4.0 / 3 * Math.Tan(seg / 4);
            double tt = t1;
            var from = a;
            for (int s = 0; s < segs; s++)
            {
                double t2 = tt + seg;
                // control points written out in the circle's own frame
                var q1 = Frame(cx, cy, cos, sin, rx * (Math.Cos(tt) - kk * Math.Sin(tt)), ry * (Math.Sin(tt) + kk * Math.Cos(tt)));
                var q2 = Frame(cx, cy, cos, sin, rx * (Math.Cos(t2) + kk * Math.Sin(t2)), ry * (Math.Sin(t2) - kk * Math.Cos(t2)));
                var to = s == segs - 1 ? b : Frame(cx, cy, cos, sin, rx * Math.Cos(t2), ry * Math.Sin(t2));
                p.AddBezier(from, q1, q2, to);
                from = to; tt = t2;
            }
        }
        static PointF Frame(double cx, double cy, double cos, double sin, double x, double y) => new PointF((float)(cx + cos * x - sin * y), (float)(cy + sin * x + cos * y));
    
    }
}
