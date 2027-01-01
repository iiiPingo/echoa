using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Echoa
{
    // the Songs page: what Echoa found, newest first under Today, Yesterday and dates. A row shows the time; under the pointer or
    // the keyboard's focus the buttons take its place (the service used last, the other, Copy, Forget).
    class ShazamList : EchoaControl, IKeepsPlace
    {
        public event Action<ShazamFind, string> Clicked;   // the find and "yt" / "sp" / "copy" / "forget"
        public Func<bool> YouTubeFirst = () => false;
        class Entry { public string Day; public ShazamFind F; public int Y, H; }
        List<ShazamFind> all = new List<ShazamFind>();
        readonly List<Entry> items = new List<Entry>();
        int total;
        string filter = "";
        readonly Dictionary<string, Bitmap> covers = new Dictionary<string, Bitmap>();
        readonly HashSet<string> missing = new HashSet<string>();
        readonly SmoothScroller sc;
        public int Down { get => sc.Value; set => sc.Go(value); }
        readonly Font fName, fSmall, fIcon;
        int hover = -1, downRow = -1, focus = -1, focusPart;
        string hoverPart, downPart;
        ShazamFind copied;
        public string Empty = "No songs yet. Click the song button in the flyout while music plays and what Echoa finds shows up here.";
        int RowH => S(68);
        int HeadH => S(34);
        int CoverPx => S(52);

        public ShazamList(float scale) : base(scale)
        {
            fName = Theme.UiSemi(10f);
            fSmall = Theme.Ui(8.75f);
            fIcon = Theme.IconOf(12f);
            sc = new SmoothScroller(this, () => MaxScroll);
            TakesFocus = true;
        }

        public int Count => all.Count;

        public void SetItems(IEnumerable<ShazamFind> list)
        {
            all = list.ToList();
            Lay();
        }

        public string Filter { get => filter; set { filter = (value ?? "").Trim(); sc.Go(0); Lay(); } }

        void Lay()
        {
            items.Clear();
            var now = DateTime.Now;
            string day = null;
            int y = 0;
            foreach (var f in all)
            {
                if (filter.Length > 0 && (f.Title + "\n" + f.Artist).IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                string d = Day(f.Time, now);
                if (d != day) { day = d; items.Add(new Entry { Day = d, Y = y, H = HeadH }); y += HeadH; }
                items.Add(new Entry { F = f, Y = y, H = RowH });
                y += RowH;
            }
            total = y;
            hover = downRow = -1;
            if (focus >= items.Count || (focus >= 0 && items[focus].F == null)) focus = -1;
            sc.Fit();
            Invalidate();
        }

        int MaxScroll => Math.Max(0, total - Height);
        Rectangle RowRect(int i) => new Rectangle(0, items[i].Y - sc.Value, Width - S(8), items[i].H - S(2));

        string[] Parts => YouTubeFirst() ? new[] { "yt", "sp", "copy", "forget" } : new[] { "sp", "yt", "copy", "forget" };
        string Label(string p, ShazamFind f) => p == "yt" ? "YouTube" : p == "sp" ? "Spotify" : p == "copy" ? (f == copied ? "Copied" : "Copy") : "Forget";
        int PartW(string p) => Ux.TextW(p == "yt" ? "YouTube" : p == "sp" ? "Spotify" : p == "copy" ? "Copied" : "Forget", fSmall) + S(24);

        Rectangle Part(int i, string part)
        {
            var r = RowRect(i);
            int h = S(32), y = r.Y + (r.Height - h) / 2, right = r.Right - S(10);
            var parts = Parts;
            for (int k = parts.Length - 1; k >= 0; k--)
            {
                int w = PartW(parts[k]);
                var b = new Rectangle(right - w, y, w, h);
                if (parts[k] == part) return b;
                right -= w + S(8);
            }
            return Rectangle.Empty;
        }

        internal Rectangle PartForTest(ShazamFind f, string part)
        {
            for (int i = 0; i < items.Count; i++) if (items[i].F == f) return Part(i, part);
            return Rectangle.Empty;
        }
        internal IEnumerable<string> DaysForTest => items.Where(x => x.F == null).Select(x => x.Day);

        internal static string Day(DateTime t, DateTime now) =>
            t.Date == now.Date ? "Today" : t.Date == now.Date.AddDays(-1) ? "Yesterday"
            : t.ToString(t.Year == now.Year ? "d MMMM" : "d MMMM yyyy", CultureInfo.InvariantCulture);

        Bitmap Cover(ShazamFind f)
        {
            if (f.Key.Length == 0 || missing.Contains(f.Key)) return null;
            if (covers.TryGetValue(f.Key, out var b)) return b;
            if (Glaze.On) { Load(f); return null; }
            b = ShazamHistory.LoadCover(f, CoverPx);
            if (b == null) { missing.Add(f.Key); return null; }
            covers[f.Key] = b;
            return b;
        }

        // on the glass the list is there at once and the covers come as they are read
        readonly HashSet<string> loading = new HashSet<string>();
        void Load(ShazamFind f)
        {
            if (!IsHandleCreated || !loading.Add(f.Key)) return;
            int px = CoverPx;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                var b = ShazamHistory.LoadCover(f, px);
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (IsDisposed || !loading.Remove(f.Key)) { b?.Dispose(); return; }      // forgotten meanwhile: it is asked for again
                        if (b == null) missing.Add(f.Key); else covers[f.Key] = b;
                        Invalidate();
                    }));
                }
                catch { b?.Dispose(); }      // the window has closed
            });
        }

        protected override void Draw(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.Back(g, this);
            if (items.Count == 0)
            {
                var er = new RectangleF(0, 0, Width - S(8), S(48));
                Surface.DrawCard(g, er, Theme.CardSoft, S(8), s, 0.7f);
                Ux.Text(g, all.Count > 0 ? "No song matches." : Empty, fSmall, new Rectangle(S(14), 0, (int)er.Width - S(20), (int)er.Height), Theme.Dim, Ux.L);
                return;
            }
            bool keys = Ring;
            using (sc.Glide())
            for (int i = 0; i < items.Count; i++)
            {
                var r = RowRect(i);
                if (sc.Hides(r)) continue;
                var f = items[i].F;
                if (f == null) { Ux.Text(g, items[i].Day, fSmall, new Rectangle(r.X + S(10), r.Bottom - S(20), r.Width - S(20), S(20)), Theme.Sub, Ux.L); continue; }
                bool focused = keys && i == focus, lit = i == hover || focused;
                if (Glaze.On) Glaze.Row(this, i.ToString(), r, lit && hoverPart == null, false, false);
                else if (lit) Theme.Fill(g, r, Theme.Card, S(12));
                if (focused) Surface.DrawFocusRing(g, Rectangle.Inflate(r, -S(2), -S(2)), S(11), s, 1f);

                var cr = new Rectangle(r.X + S(10), r.Y + (r.Height - CoverPx) / 2, CoverPx, CoverPx);
                var cov = Cover(f);
                if (cov != null && Glaze.On) Glaze.Image(cov, cr, S(8));
                else if (cov != null)
                {
                    var st = g.Save();
                    using (var path = Theme.Round(cr, S(8))) g.SetClip(path, CombineMode.Intersect);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(cov, cr);
                    g.Restore(st);
                    Ux.Edge(g, cr, S(8), s);
                }
                else if (Glaze.On && loading.Contains(f.Key)) Glaze.Waiting(cr, S(8));
                else
                {
                    Theme.Fill(g, cr, Theme.AccentSoft, S(8));
                    Drawn.Glyph(g, Theme.GMusic, fIcon, cr, Theme.AccentText, Ux.C);
                }
                // the text always stops where the buttons would start, so nothing moves when they come
                int tx = cr.Right + S(14), w = Math.Max(0, Part(i, Parts[0]).X - S(10) - tx);
                Ux.Text(g, f.Title, fName, new Rectangle(tx, r.Y + S(12), w, S(22)), Theme.Text, Ux.L);
                Ux.Text(g, f.Artist, fSmall, new Rectangle(tx, r.Y + S(35), w, S(18)), Theme.Sub, Ux.L);
                if (!lit)
                {
                    string time = f.Time.ToString("HH:mm", CultureInfo.InvariantCulture);
                    int tw = S(60);
                    Ux.Text(g, time, fSmall, new Rectangle(r.Right - S(14) - tw, r.Y, tw, r.Height), Theme.Sub, Ux.R);
                    continue;
                }
                var parts = Parts;
                for (int k = 0; k < parts.Length; k++)
                {
                    var b = Part(i, parts[k]);
                    bool h = (i == hover && hoverPart == parts[k]) || (focused && focusPart == k);
                    bool pr = h && downRow == i && downPart == parts[k];
                    float press = pr ? s : 0;
                    var br = new RectangleF(b.X, b.Y + press, b.Width, b.Height);
                    Theme.Fill(g, br, k == 0 ? (h ? Theme.Mix(Theme.Text, Theme.Sub, .4f) : Theme.Text) : h ? Theme.CardHover : Theme.Chip, b.Height / 2f);
                    Ux.Text(g, Label(parts[k], f), fSmall, new Rectangle(b.X, (int)Math.Round(br.Y), b.Width, b.Height), k == 0 ? Theme.Bg : Theme.Text, Ux.C);
                }
            }
            Surface.DrawScrollbar(g, Width - S(4), S(2), Height - S(4), total, Height, sc.Seen, sc.Alpha, s);
        }

        int HitRow(Point p) { for (int i = 0; i < items.Count; i++) if (items[i].F != null && RowRect(i).Contains(p)) return i; return -1; }
        string HitPart(int i, Point p) { if (i < 0) return null; foreach (var k in Parts) if (Part(i, k).Contains(p)) return k; return null; }

        void Do(int i, string part)
        {
            var f = items[i].F;
            if (part == "copy") copied = f;
            Clicked?.Invoke(f, part);
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); sc.NotifyPointer(true); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            sc.NotifyPointer(true);
            int h = HitRow(e.Location);
            string part = HitPart(h, e.Location);
            if (h != hover) copied = null;
            if (h != hover || part != hoverPart) { hover = h; hoverPart = part; Cursor = part != null ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); sc.NotifyPointer(false); hover = downRow = -1; hoverPart = downPart = null; copied = null; Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int h = HitRow(e.Location);
            string part = HitPart(h, e.Location);
            if (part != null) { downRow = h; downPart = part; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int prRow = downRow;
            string prPart = downPart;
            downRow = -1; downPart = null;
            if (e.Button != MouseButtons.Left) { Invalidate(); return; }
            int h = HitRow(e.Location);
            string part = HitPart(h, e.Location);
            if (part == null || h != prRow || part != prPart) { Invalidate(); return; }
            Do(h, part);
        }

        protected override bool IsInputKey(Keys key) { var k = key & Keys.KeyCode; return k == Keys.Up || k == Keys.Down || k == Keys.Left || k == Keys.Right || base.IsInputKey(key); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)
            {
                int step = e.KeyCode == Keys.Down ? 1 : -1, i = focus;
                do i += step; while (i >= 0 && i < items.Count && items[i].F == null);
                if (i < 0 || i >= items.Count) return;
                focus = i; copied = null;
                if (items[i].Y < sc.Value) sc.Go(Math.Max(0, items[i].Y - HeadH));
                else if (items[i].Y + items[i].H > sc.Value + Height) sc.Go(items[i].Y + items[i].H - Height);
            }
            else if (e.KeyCode == Keys.Left) focusPart = Math.Max(0, focusPart - 1);
            else if (e.KeyCode == Keys.Right) focusPart = Math.Min(3, focusPart + 1);
            else if ((e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) && focus >= 0) Do(focus, Parts[focusPart]);
            else return;
            e.Handled = true;
            Invalidate();
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); if (focus < 0) focus = items.FindIndex(x => x.F != null); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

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
        public void ForgetCachedCover(string key) { loading.Remove(key); missing.Remove(key); if (covers.TryGetValue(key, out var b)) { covers.Remove(key); b.Dispose(); } }
    }
}
