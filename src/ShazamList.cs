using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Echoa
{
    // the Shazams page: songs Echoa found, newest first (cover, title, artist, when, YouTube / Spotify / Forget)
    class ShazamList : EchoaControl
    {
        public event Action<ShazamFind, string> Clicked;   // the find and "yt" / "sp" / "forget"
        List<ShazamFind> items = new List<ShazamFind>();
        readonly Dictionary<string, Bitmap> covers = new Dictionary<string, Bitmap>();
        readonly HashSet<string> missing = new HashSet<string>();
        readonly SmoothScroller sc;
        readonly Font fName, fSmall, fIcon;
        int hover = -1;
        string hoverPart;
        public string Empty = "No songs yet. Click the song button in the flyout while music plays and what Echoa finds shows up here.";
        int RowH => S(64);
        int CoverPx => S(44);

        public ShazamList(float scale) : base(scale)
        {
            fName = Theme.UiSemi(10f);
            fSmall = Theme.Ui(8.75f);
            fIcon = new Font(Theme.IconFont, 12f);
            sc = new SmoothScroller(this, () => MaxScroll);
        }

        public int Count => items.Count;

        public void SetItems(IEnumerable<ShazamFind> list)
        {
            items = list.ToList();
            sc.Fit();
            Invalidate();
        }

        int MaxScroll => Math.Max(0, items.Count * RowH - Height);
        Rectangle RowRect(int i) => new Rectangle(0, i * RowH - sc.Value, Width - S(8), RowH - S(6));

        // right to left: Forget, Spotify, YouTube
        Rectangle Part(int i, string part)
        {
            var r = RowRect(i);
            int h = S(28), y = r.Y + (r.Height - h) / 2, right = r.Right - S(10);
            foreach (var p in new[] { "forget", "sp", "yt" })
            {
                int w = TextRenderer.MeasureText(Label(p), fSmall, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width + S(22);
                var b = new Rectangle(right - w, y, w, h);
                if (p == part) return b;
                right -= w + S(6);
            }
            return Rectangle.Empty;
        }

        static string Label(string p) => p == "yt" ? "YouTube" : p == "sp" ? "Spotify" : "Forget";

        internal static string When(DateTime t, DateTime now)
        {
            string time = t.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (t.Date == now.Date) return "Today " + time;
            if (t.Date == now.Date.AddDays(-1)) return "Yesterday " + time;
            return t.ToString(t.Year == now.Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture) + ", " + time;
        }

        Bitmap Cover(ShazamFind f)
        {
            if (f.Key.Length == 0 || missing.Contains(f.Key)) return null;
            if (covers.TryGetValue(f.Key, out var b)) return b;
            b = ShazamHistory.LoadCover(f, CoverPx);
            if (b == null) { missing.Add(f.Key); return null; }
            covers[f.Key] = b;
            return b;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            if (items.Count == 0)
            {
                var er = new Rectangle(0, 0, Width - S(8), S(48));
                Theme.Fill(g, er, Theme.CardSoft, S(8));
                Ux.Edge(g, er, S(8), s);
                TextRenderer.DrawText(g, Empty, fSmall, new Rectangle(S(14), 0, er.Width - S(20), er.Height), Theme.Dim, Ux.L);
                return;
            }
            var now = DateTime.Now;
            for (int i = 0; i < items.Count; i++)
            {
                var r = RowRect(i);
                if (r.Bottom < 0 || r.Top > Height) continue;
                var f = items[i];
                Theme.Fill(g, r, i == hover ? Theme.Card : Theme.CardSoft, S(8));
                Ux.Edge(g, r, S(8), s);
                var cr = new Rectangle(r.X + S(10), r.Y + (r.Height - CoverPx) / 2, CoverPx, CoverPx);
                var cov = Cover(f);
                if (cov != null)
                {
                    var st = g.Save();
                    using (var path = Theme.Round(cr, S(6))) g.SetClip(path, CombineMode.Intersect);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(cov, cr);
                    g.Restore(st);
                }
                else
                {
                    Theme.Fill(g, cr, Theme.AccentSoft, S(6));
                    TextRenderer.DrawText(g, Theme.GMusic, fIcon, cr, Theme.AccentText, Ux.C);
                }
                int tx = cr.Right + S(12), right = Part(i, "yt").X - S(10);
                TextRenderer.DrawText(g, f.Title, fName, new Rectangle(tx, r.Y + S(9), Math.Max(0, right - tx), S(22)), Theme.Text, Ux.L);
                string sub = f.Artist.Length > 0 ? f.Artist + "  ·  " + When(f.Time, now) : When(f.Time, now);
                TextRenderer.DrawText(g, sub, fSmall, new Rectangle(tx, r.Y + S(31), Math.Max(0, right - tx), S(18)), Theme.Sub, Ux.L);
                foreach (var p in new[] { "yt", "sp", "forget" })
                {
                    var b = Part(i, p);
                    bool h = i == hover && hoverPart == p;
                    Theme.Fill(g, b, h ? Theme.CardHover : Theme.Chip, S(6));
                    TextRenderer.DrawText(g, Label(p), fSmall, b, h ? Theme.Text : Theme.Sub, Ux.C);
                }
            }
            if (MaxScroll > 0)
            {
                int total = items.Count * RowH, th = Math.Max(S(24), Height * Height / total);
                int ty = (Height - th) * sc.Value / MaxScroll;
                Theme.Fill(g, new Rectangle(Width - S(3), ty, S(3), th), Theme.Border, S(1.5f));
            }
        }

        int HitRow(Point p) { for (int i = 0; i < items.Count; i++) if (RowRect(i).Contains(p)) return i; return -1; }
        string HitPart(int i, Point p) { if (i < 0) return null; foreach (var k in new[] { "yt", "sp", "forget" }) if (Part(i, k).Contains(p)) return k; return null; }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = HitRow(e.Location);
            string part = HitPart(h, e.Location);
            if (h != hover || part != hoverPart) { hover = h; hoverPart = part; Cursor = part != null ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; hoverPart = null; Invalidate(); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            int h = HitRow(e.Location);
            string part = HitPart(h, e.Location);
            if (part == null) return;
            var f = items[h];
            Clicked?.Invoke(f, part);
            hover = -1; hoverPart = null;
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); sc.Wheel(e.Delta, RowH); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); sc?.Fit(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                sc.Dispose();
                foreach (var b in covers.Values) b.Dispose();
                covers.Clear();
            }
            base.Dispose(disposing);
        }

        // a cover arrived after the list was drawn (the song was just found)
        public void ForgetCachedCover(string key) { missing.Remove(key); if (covers.TryGetValue(key, out var b)) { covers.Remove(key); b.Dispose(); } }
    }
}
