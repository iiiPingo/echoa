using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace Echoa
{
    // The premium look (2.0, from Refill): every window's page is one deep gradient, lit by the accent in the top right corner
    // and by a partner colour in the bottom left, with a fine grain so the dark tones don't band. Cards, rows, buttons and pills
    // are glass laid over it. The picture is made once per window size, theme and accent and then only copied, so nothing runs
    // while idle.
    static partial class Theme
    {
        // ------------------------------------------------------------ glass
        // a surface colour (any solid colour that is white or black glass laid over Bg, such as Card, a hover mix of Card and
        // CardHi, or Bg itself) turned into that see-through glass, keeping its own alpha. Any other colour comes back as it is.
        public static Color Glass(Color c)
        {
            if (opaque > 0 || c.A == 0 || c.IsEmpty) return c;
            var p = P;
            int rgb = c.ToArgb() | unchecked((int)0xFF000000);
            if (rgb == p.Field.ToArgb() || rgb == p.MenuBack.ToArgb() || rgb == p.MenuHi.ToArgb() || rgb == p.MenuSep.ToArgb()
                || rgb == p.Text.ToArgb() || rgb == p.Sub.ToArgb() || rgb == p.Dim.ToArgb() || rgb == p.ThumbOuter.ToArgb()) return c;
            var bg = p.Bg;
            int dr = c.R - bg.R, dg = c.G - bg.G, db = c.B - bg.B;
            if (dr == 0 && dg == 0 && db == 0) return Color.FromArgb(0, bg);   // the page itself: the gradient shows
            bool white = dr + dg + db > 0;
            float sum = 0; int n = 0;
            void Ch(int cv, int bv)
            {
                float room = white ? 255 - bv : bv;
                if (room < 8) return;
                sum += (white ? cv - bv : bv - cv) / room; n++;
            }
            Ch(c.R, bg.R); Ch(c.G, bg.G); Ch(c.B, bg.B);
            if (n == 0) return c;
            float a = sum / n;
            if (a <= 0 || a > 0.62f) return c;
            int t = white ? 255 : 0;
            int Back(int bv) => (int)Math.Round(bv + (t - bv) * a);
            if (Math.Abs(Back(bg.R) - c.R) > 3 || Math.Abs(Back(bg.G) - c.G) > 3 || Math.Abs(Back(bg.B) - c.B) > 3) return c;
            int alpha = (int)Math.Round(a * c.A);
            return Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), t, t, t);
        }

        // popups drawn over other content (the mic picker, the song card, tooltips) stay solid: inside this scope nothing turns to glass
        [ThreadStatic] static int opaque;
        public static IDisposable Opaque() { opaque++; return new Scope(); }
        sealed class Scope : IDisposable { bool done; public void Dispose() { if (!done) { done = true; opaque--; } } }

        // a background colour that paints as the page (and its glass) instead of a plain fill
        public static bool IsSurface(Color c) => c.A == 255 && !c.IsEmpty && (c.ToArgb() == P.Bg.ToArgb() || Glass(c) != c);

        // the accent's partner for the second glow: the accent turned 50 degrees round the colour wheel, a little softer
        public static Color Partner
        {
            get
            {
                float h = Accent.GetHue(), sat = Accent.GetSaturation(), l = Accent.GetBrightness();
                if (sat < 0.12f) return Color.FromArgb(150, 140, 200);   // silver: a cool lilac
                return FromHsl((h + 310f) % 360f, Math.Min(1f, sat * 0.9f), Math.Max(0.45f, Math.Min(0.62f, l)));
            }
        }

        public static Color FromHsl(float h, float s, float l)
        {
            float c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60f % 2 - 1)), m = l - c / 2;
            float r, g, b;
            if (h < 60) { r = c; g = x; b = 0; } else if (h < 120) { r = x; g = c; b = 0; } else if (h < 180) { r = 0; g = c; b = x; }
            else if (h < 240) { r = 0; g = x; b = c; } else if (h < 300) { r = x; g = 0; b = c; } else { r = c; g = 0; b = x; }
            return Color.FromArgb(255, (int)Math.Round((r + m) * 255), (int)Math.Round((g + m) * 255), (int)Math.Round((b + m) * 255));
        }

        // ------------------------------------------------------------ the page picture, per size (a few kept, the oldest dropped)
        static readonly List<KeyValuePair<long, Bitmap>> canvases = new List<KeyValuePair<long, Bitmap>>();
        static readonly object canvasLock = new object();
        public static int CanvasBuildsForTest;

        internal static long CanvasKey(Size z) => ((long)z.Width << 40) ^ ((long)z.Height << 20) ^ ((long)Mode << 60) ^ (uint)Accent.ToArgb();

        // draws the page picture for a window of this size into r, as if the window's (0,0) sat at origin
        public static void DrawCanvas(Graphics g, Size window, Rectangle r, Point origin, float alpha = 1f)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            window = new Size(Math.Max(1, window.Width), Math.Max(1, window.Height));
            lock (canvasLock)
            {
                long key = CanvasKey(window);
                Bitmap bmp = null;
                foreach (var kv in canvases) if (kv.Key == key) { bmp = kv.Value; break; }
                if (bmp == null)
                {
                    bmp = BuildCanvas(window);
                    canvases.Add(new KeyValuePair<long, Bitmap>(key, bmp));
                    while (canvases.Count > 6) { canvases[0].Value.Dispose(); canvases.RemoveAt(0); }
                }
                var src = new Rectangle(r.X + origin.X, r.Y + origin.Y, r.Width, r.Height);
                var inside = Rectangle.Intersect(src, new Rectangle(0, 0, bmp.Width, bmp.Height));
                if (inside != src)   // past the window's own size: the bottom of the gradient carries on
                    g.FillRectangle(Surface.Brush(P.CanvasBottom), r);
                if (inside.Width <= 0 || inside.Height <= 0) return;
                // the picture is opaque, so a plain copy is exact; the modes are put back by hand (Save/Restore can miss them)
                var im = g.InterpolationMode; var po = g.PixelOffsetMode; var cm = g.CompositingMode;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.CompositingMode = CompositingMode.SourceCopy;
                var to = new Rectangle(inside.X - origin.X, inside.Y - origin.Y, inside.Width, inside.Height);
                if (alpha >= 1f) g.DrawImage(bmp, to, inside, GraphicsUnit.Pixel);
                else   // laid over what is there: a list that fades out into the page
                {
                    g.CompositingMode = CompositingMode.SourceOver;
                    canvasFade.SetColorMatrix(new ColorMatrix { Matrix33 = Math.Max(0f, alpha) });
                    g.DrawImage(bmp, to, inside.X, inside.Y, inside.Width, inside.Height, GraphicsUnit.Pixel, canvasFade);
                }
                g.InterpolationMode = im; g.PixelOffsetMode = po; g.CompositingMode = cm;
            }
        }

        static readonly ImageAttributes canvasFade = new ImageAttributes();

        static Bitmap BuildCanvas(Size z)
        {
            CanvasBuildsForTest++;
            int w = z.Width, h = z.Height;
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                using (var b = new LinearGradientBrush(new Rectangle(0, -1, w, h + 2), P.CanvasTop, P.CanvasBottom, 90f))
                    g.FillRectangle(b, 0, 0, w, h);
                float big = Math.Max(w, h);
                if (P.GlowA > 0) Glow(g, new PointF(w * 0.86f, -h * 0.10f), big * 0.62f, big * 0.46f, Color.FromArgb(P.GlowA, Accent));
                if (P.GlowB > 0) Glow(g, new PointF(w * 0.04f, h * 1.06f), big * 0.52f, big * 0.38f, Color.FromArgb(P.GlowB, Partner));
                if (P.Grain > 0)
                    using (var tb = new TextureBrush(GrainTile()) { WrapMode = WrapMode.Tile })
                        g.FillRectangle(tb, 0, 0, w, h);
            }
            return bmp;
        }

        // a soft round light: strong in the middle, fading smoothly to nothing at its edge
        static void Glow(Graphics g, PointF c, float rx, float ry, Color col)
        {
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(c.X - rx, c.Y - ry, rx * 2, ry * 2);
                using (var pb = new PathGradientBrush(path))
                {
                    pb.CenterPoint = c;
                    pb.CenterColor = col;
                    pb.SurroundColors = new[] { Color.FromArgb(0, col) };
                    // positions run from the edge (0) to the middle (1): an ease, so there's no visible rim
                    pb.Blend = new Blend { Factors = new[] { 0f, 0.08f, 0.3f, 0.62f, 0.88f, 1f }, Positions = new[] { 0f, 0.2f, 0.45f, 0.7f, 0.9f, 1f } };
                    g.FillPath(pb, path);
                }
            }
        }

        static Bitmap grain;
        static int grainFor = -1;
        // a 96 px tile of faint light and dark specks (the same every time, so a page never shimmers)
        static Bitmap GrainTile()
        {
            if (grain != null && grainFor == P.Grain) return grain;
            grain?.Dispose();
            var rnd = new Random(1407);
            var t = new Bitmap(96, 96, PixelFormat.Format32bppArgb);
            for (int y = 0; y < 96; y++)
                for (int x = 0; x < 96; x++)
                {
                    int v = rnd.Next(-P.Grain, P.Grain + 1);
                    t.SetPixel(x, y, v >= 0 ? Color.FromArgb(v, 255, 255, 255) : Color.FromArgb(-v, 0, 0, 0));
                }
            grainFor = P.Grain;
            return grain = t;
        }

        // ------------------------------------------------------------ painting behind a control
        // where a control's (0,0) falls on its window's page picture, and the window itself
        public static Point Origin(Control c, out Control top)
        {
            int x = 0, y = 0;
            Control k = c;
            while (true)
            {
                if (k is ScrollableControl sc && sc.AutoScroll && !(k is Form)) { x -= sc.AutoScrollPosition.X; y -= sc.AutoScrollPosition.Y; }
                if (k is Form || k.Parent == null) break;
                x += k.Left; y += k.Top;
                k = k.Parent;
            }
            top = k;
            return new Point(x, y);
        }

        // paints what lies behind a control: the page's gradient, plus a card's glass when the control sits on a card.
        // false when the control's background is a plain colour (the caller paints that as before).
        public static bool Backdrop(Graphics g, Control c, Rectangle area) => Backdrop(g, c, c.BackColor, area);

        public static bool Backdrop(Graphics g, Control c, Color key, Rectangle area)
        {
            if (!IsSurface(key)) return false;
            try
            {
                var o = Origin(c, out var top);
                var size = top is Form f ? f.ClientSize : top.Size;
                DrawCanvas(g, size, area, o);
                if (GlassHost.Shows(top)) return true;
                if (top is MainWindow mw && o.X < mw.NavShadeWidth)   // a control in the side menu: the menu's shade too
                    using (var nb = new SolidBrush(Glass(P.Nav))) g.FillRectangle(nb, area);
                var glass = Glass(key);
                if (glass.A > 0) g.FillRectangle(Surface.Brush(glass), area);
            }
            catch (Exception ex)
            {
                Log.Crash(ex);
                g.FillRectangle(Surface.Brush(key), area);
            }
            return true;
        }

        // the whole background of an owner-drawn control: its surface, or its plain colour
        public static void Back(Graphics g, Control c)
        {
            if (Glaze.On) return;
            var r = new Rectangle(0, 0, c.Width, c.Height);
            if (GlassHost.Shows(c)) { Backdrop(g, c, Bg, r); return; }
            if (!Backdrop(g, c, r)) g.Clear(c.BackColor);
        }

        // ------------------------------------------------------------ edges and wells
        // the edge round a raised surface: brighter along the top, as if lit from above
        public static void Lit(Graphics g, RectangleF r, float rad, float scale, float strength = 1f)
        {
            if (Glaze.On || r.Width < 2 || r.Height < 2 || strength <= 0.01f) return;
            var e = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1);
            Color a = Color.FromArgb((int)(P.EdgeTop.A * Math.Min(1f, strength)), P.EdgeTop), b = Color.FromArgb((int)(P.EdgeBottom.A * Math.Min(1f, strength)), P.EdgeBottom);
            using (var p = Round(e, rad))
            using (var br = new LinearGradientBrush(new RectangleF(e.X, e.Y - 1, e.Width, e.Height + 2), a, b, 90f))
            using (var pen = new Pen(br, Math.Max(1, scale)))
                g.DrawPath(pen, p);
        }

        // a card: a pane of tinted glass over the page's gradient, with a lit top edge
        public static void Tile(Graphics g, RectangleF r, Color c, float rad, float scale)
        {
            Fill(g, r, c, rad);
            Lit(g, r, rad, scale);
        }

        // a sunken well: switch tracks, the segmented picker's groove, slider tracks
        public static void Well(Graphics g, RectangleF r, float rad, float scale)
        {
            if (r.Width < 1 || r.Height < 1) return;
            if (Glaze.On) { Glaze.Control(r, rad); return; }
            using (var p = Round(r, rad)) g.FillPath(Surface.Brush(P.Well), p);
            var e = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1);
            using (var p = Round(e, rad))
            using (var b = new LinearGradientBrush(new RectangleF(e.X, e.Y - 1, e.Width, e.Height + 2), IsLight ? Color.FromArgb(34, 0, 0, 0) : Color.FromArgb(70, 0, 0, 0), IsLight ? Color.FromArgb(150, 255, 255, 255) : Color.FromArgb(22, 255, 255, 255), 90f))
            using (var pen = new Pen(b, Math.Max(1, scale)))
                g.DrawPath(pen, p);
        }

        // a soft light round a shape, drawn behind it (the chosen page's bar, hovered primaries, the default device)
        public static void Halo(Graphics g, RectangleF r, float rad, Color c, float spread, int alpha)
        {
            if (Glaze.On) return;
            for (int i = 3; i >= 1; i--)
            {
                float d = spread * i / 3f;
                var e = RectangleF.Inflate(r, d, d);
                using (var p = Round(e, rad + d)) g.FillPath(Surface.Brush(Color.FromArgb(Math.Max(0, Math.Min(255, alpha / (i + 1))), c)), p);
            }
        }
    }

    // a label that sits on the page's gradient or a card's glass (any other background colour paints as a normal label)
    class SLabel : Label
    {
        public SLabel() { SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true); }
        protected override void OnPaintBackground(PaintEventArgs e) { if (!Theme.Backdrop(e.Graphics, this, GlassHost.Shows(this) ? Theme.Bg : BackColor, ClientRectangle)) base.OnPaintBackground(e); }
        // middle-aligned captions are centred by their capitals, like every other centred line (Ux.Text)
        protected override void OnInvalidated(InvalidateEventArgs e) { base.OnInvalidated(e); GlassHost.Wake(this); }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (GlassHost.Shows(this)) return;
            TextFormatFlags h;
            switch (TextAlign)
            {
                case ContentAlignment.MiddleLeft: h = TextFormatFlags.Left; break;
                case ContentAlignment.MiddleCenter: h = TextFormatFlags.HorizontalCenter; break;
                case ContentAlignment.MiddleRight: h = TextFormatFlags.Right; break;
                default: base.OnPaint(e); return;
            }
            Ux.Text(e.Graphics, Text, Font, ClientRectangle, Enabled ? ForeColor : Theme.Dim,
                h | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
    }

    // a panel on the page's gradient (pages, the settings column)
    class SPanel : Panel
    {
        public SPanel() { SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); }
        protected override void OnPaintBackground(PaintEventArgs e) { if (!Theme.Backdrop(e.Graphics, this, GlassHost.Shows(this) ? Theme.Bg : BackColor, ClientRectangle)) base.OnPaintBackground(e); }
    }

    // a settings card: a pane of glass in the page's column; its controls sit on it (BackColor = Theme.Card)
    class CardPanel : Panel
    {
        readonly float s;
        public CardPanel(float scale)
        {
            s = scale;
            BackColor = Theme.Card;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }
        public float Radius => 12f * s;
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            // the page behind the card's rounded corners, then the glass and its lit edge
            if (Parent == null || !Theme.Backdrop(g, this, Parent.BackColor, ClientRectangle)) g.Clear(Parent?.BackColor ?? Theme.Bg);
            if (GlassHost.Shows(this)) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0, 0, Width, Height);
            Theme.Fill(g, r, BackColor, Radius);
            Theme.Lit(g, r, Radius, s);
        }
    }
}
