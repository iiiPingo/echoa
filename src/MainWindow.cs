using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace Echoa
{
    interface IMainHost
    {
        Snapshot Snap { get; }
        Settings S { get; }
        Icon AppIcon { get; }
        void SetDefault(string id);
        void SetDefaultInput(string id);
        void DeviceVolume(string id, float v, bool final);
        void DeviceMute(string id, bool m);
        void PlayTest(string id);
        void DevicePrefsChanged(string id);
        void ForgetAppVolume(string exe);
        void ForgetDevice(string id);        // an output that isn't connected
        void UnhideApp(string exe);
        void SetPinned(string exe, bool on);
        bool SetSongKey(string text);        // false = another program has it; the old one stays
        void SettingsChanged();
        void GlassChanged();                 // one of the glass settings
        void SetAccent(Color c);
        void SetTheme(ThemeMode m);
        void SetZoom(int percent);           // the Size picker in Settings (2.0): rebuilds the windows at the new size
        void SaveSoon();                     // settings changed outside the toggles (sidebar state)
        List<ShazamFind> Shazams { get; }    // songs found, oldest first
        void ForgetShazam(ShazamFind f);
        void ClearShazams();
        void OpenLink(string url);
        void CopyText(string text);
        Bitmap AppIconOf(string exe);
        void LookupAppIcons(IEnumerable<string> exes, System.Threading.CancellationToken ct, Action<string, Bitmap, string> onFound);
        Rectangle MainBounds { get; set; }   // remembered window position/size (empty = centred default)
        void MainMovedTo(int dpi, Rectangle bounds);   // the main window is on a screen with another scale: build it again for that one
    }

    // Microphones as rows: click a row to make it the default, mute button, volume slider.
    class MixList : EchoaControl, IKeepsPlace
    {
        readonly IMainHost app;
        readonly Font fName, fSmall, fNum, fIcon, fIconSmall;
        readonly WheelSteps wheel = new WheelSteps();
        readonly SmoothScroller sc;
        public int Down { get => sc.Value; set => sc.Go(value); }
        string hover, pressKey, dragId;
        bool mouseDownHeld;
        RectangleF dragTrack;
        int dragX;
        int RowH => S(60);
        public ToolTip Tip;        // shows the full name of a name that ends in "..."
        string tipText;
        void SetTip(string t) { if (t == tipText) return; tipText = t; Tip?.SetToolTip(this, t); }

        string NameTipAt(Point p)
        {
            var rows = Rows;
            for (int i = 0; i < rows.Count; i++)
            {
                var r = Row(i);
                if (!r.Contains(p)) continue;
                var name = NameRect(r);
                if (!Ux.Cut(rows[i].Name, fName, name.Width)) return null;
                return name.Contains(p) ? rows[i].Name : null;
            }
            return null;
        }

        public MixList(IMainHost a, float scale) : base(scale)
        {
            app = a;
            fName = Theme.Ui(10f);
            fSmall = Theme.Ui(8.5f);
            fNum = Theme.Ui(9.5f);
            fIcon = Theme.IconOf(13f);
            fIconSmall = Theme.IconOf(11f);
            sc = new SmoothScroller(this, () => ContentH - Height);
        }

        List<DevSnap> Rows => app.Snap.Inputs.OrderByDescending(d => d.Id == app.Snap.DefaultInputId).ToList();   // the default first
        int ContentH => Rows.Count * RowH - S(4);
        bool Overflow => ContentH > Height;
        // every row is laid out alike, so all the sliders start and end on one line
        Rectangle Row(int i) => new Rectangle(0, i * RowH - sc.Value, Width - S(MainWindow.PageGap), RowH - S(4));
        public void Refit() { sc.Fit(); Invalidate(); }
        int Middle(Rectangle r) => r.X + Math.Max(S(150), (int)(r.Width * .36f));
        Rectangle Mute(Rectangle r) => new Rectangle(Middle(r), r.Y + (r.Height - S(32)) / 2, S(32), S(32));
        Rectangle Zone(Rectangle r) => Rectangle.FromLTRB(Middle(r) + S(32), r.Y + (r.Height - S(32)) / 2, r.Right - S(62), r.Y + (r.Height + S(32)) / 2);
        Rectangle NameRect(Rectangle r) => new Rectangle(r.X + S(50), r.Y + S(8), Math.Max(0, Middle(r) - S(56) - r.X), S(22));
        RectangleF Track(Rectangle z) => new RectangleF(z.X + S(10), z.Y + z.Height / 2f - S(2), Math.Max(1, z.Width - S(20)), S(4));

        protected override void Draw(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            Theme.Back(g, this);
            var rows = Rows;
            if (rows.Count == 0)
            {
                var er = new RectangleF(0, 0, Width - S(2), S(48));
                Surface.DrawCard(g, er, Theme.CardSoft, S(8), s, 0.7f);
                Ux.Text(g, "No microphones connected", fBodyFallback(), new Rectangle(S(16), 0, Width, S(48)), Theme.Dim, Ux.L);
                return;
            }
            using (sc.Glide())
            for (int i = 0; i < rows.Count; i++)
            {
                var d = rows[i];
                var r = Row(i);
                if (sc.Hides(r)) continue;
                bool def = d.Id == app.Snap.DefaultInputId;
                bool hov = hover != null && hover.StartsWith(d.Id + "#");
                float rowHov = Motion.Tween(this, "rh:" + d.Id, hov ? 1f : 0f, 130f);
                Color rowFill = def ? Theme.Card : Theme.Mix(Theme.RowIdle, Theme.CardSoft, rowHov);
                if (Glaze.On) Glaze.Row(this, d.Id, r, hover == d.Id + "#row", mouseDownHeld && pressKey == d.Id + "#row", def);
                else Surface.DrawCard(g, r, rowFill, S(8), s, def ? 1.0f : 0.65f + 0.25f * rowHov);

                var nr = NameRect(r);
                string sub = d.Sub ?? "";
                if (def) sub = sub.Length > 0 ? sub + ", default" : "Default";
                if (sub.Length == 0) nr.Y = r.Y + (r.Height - nr.Height) / 2;
                Drawn.Glyph(g, Theme.GMic, fIcon, new Rectangle(r.X + S(14), r.Y, S(24), r.Height), def ? Theme.AccentText : Theme.Mix(Theme.Sub, Theme.Text, rowHov), Ux.C);
                Ux.Text(g, d.Name, fName, nr, Theme.Text, Ux.L);
                Ux.Text(g, sub, fSmall, new Rectangle(nr.X, nr.Bottom, nr.Width, S(18)), Theme.Sub, Ux.L);

                var mr = Mute(r);
                bool mh = hover == d.Id + "#mute";
                bool mp = mouseDownHeld && mh && pressKey == d.Id + "#mute";
                float mHov = Motion.Tween(this, "mh:" + d.Id, mh ? 1f : 0f, 130f);
                float mPr = Motion.Tween(this, "mp:" + d.Id, mp ? 1f : 0f, 80f);
                if (Glaze.On) { if (mh) Glaze.Hot(mr, mr.Height / 2f, mp); }
                else if (mHov > 0.02f) Theme.Fill(g, new RectangleF(mr.X, mr.Y + mPr * 0.8f * s, mr.Width, mr.Height), Color.FromArgb((int)Math.Round(255 * mHov), Theme.CardHover), S(6));
                var muteTxtR = new Rectangle(mr.X, mr.Y + (int)Math.Round(mPr * 0.8f * s), mr.Width, mr.Height);
                Drawn.Glyph(g, Theme.VolumeGlyph(d.Vol, d.Muted), fIcon, muteTxtR, d.Muted ? Theme.AccentText : Theme.Mix(Theme.Sub, Theme.Text, mHov), Ux.C);

                var z = Zone(r);
                bool slHot = hover == d.Id + "#slider" || dragId == d.Id;
                bool slPress = dragId == d.Id;
                float sHov = Motion.Spring(this, "sh:" + d.Id, slHot ? 1f : 0f, 34f);
                float sPr = Motion.Tween(this, "sp:" + d.Id, slPress ? 1f : 0f, 80f);
                float sMute = Motion.Tween(this, "sm:" + d.Id, d.Muted ? 1f : 0f, 130f);
                if (Glaze.On) Glaze.Slider(this, d.Id, Track(z), d.Vol, slPress, slHot, d.Muted);
                else Surface.DrawVolumeSlider(g, Track(z), d.Vol, true, sHov, sPr, sMute, s);

                Ux.Text(g, d.Muted ? "Muted" : ((int)Math.Round(d.Vol * 100)).ToString(), fNum, Rectangle.FromLTRB(r.Right - S(62), r.Y, r.Right - S(14), r.Bottom), d.Muted ? Theme.AccentText : Theme.Text, Ux.R);
            }
            if (Overflow)
                Surface.DrawScrollbar(g, Width - S(4), S(2), Height - S(4), ContentH, Height, sc.Seen, sc.Alpha, s);
        }

        Font fEmptyCached;
        Font fBodyFallback() => fEmptyCached ?? (fEmptyCached = Theme.Ui(9.5f));

        string Hit(Point p, out DevSnap dev)
        {
            dev = null;
            var rows = Rows;
            for (int i = 0; i < rows.Count; i++)
            {
                var r = Row(i);
                if (!r.Contains(p)) continue;
                dev = rows[i];
                if (Rectangle.Inflate(Zone(r), S(4), S(4)).Contains(p)) return dev.Id + "#slider";
                if (Mute(r).Contains(p)) return dev.Id + "#mute";
                return dev.Id + "#row";
            }
            return null;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); sc.NotifyPointer(true); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            sc.NotifyPointer(true);
            if (dragId != null) { Apply(e.X, false); return; }
            string h = Hit(e.Location, out var d);
            if (h != hover) { hover = h; Invalidate(); }
            Cursor = h != null && !(h.EndsWith("#row") && d.Id == app.Snap.DefaultInputId) ? Cursors.Hand : Cursors.Default;
            SetTip(NameTipAt(e.Location));
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            sc.NotifyPointer(false);
            SetTip(null);
            if (dragId == null && (hover != null || mouseDownHeld)) { hover = null; mouseDownHeld = false; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            string h = Hit(e.Location, out var d);
            pressKey = h;
            if (e.Button == MouseButtons.Left) mouseDownHeld = true;
            if (e.Button != MouseButtons.Left || h == null || !h.EndsWith("#slider")) { Invalidate(); return; }
            int i = Rows.IndexOf(d);
            dragId = d.Id;
            dragTrack = Track(Zone(Row(i)));
            Capture = true;
            Apply(e.X, false);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            mouseDownHeld = false;
            if (dragId != null) { Apply(e.X, true); dragId = null; Capture = false; Invalidate(); return; }
            string h = Hit(e.Location, out var d);
            if (h == null || e.Button != MouseButtons.Left) { Invalidate(); return; }
            if (h.EndsWith("#mute")) app.DeviceMute(d.Id, !d.Muted);
            else if (h.EndsWith("#row") && d.Id != app.Snap.DefaultInputId) app.SetDefaultInput(d.Id);
            Invalidate();
        }

        void Apply(int mx, bool final)
        {
            dragX = mx;
            float v = (float)Math.Round(Glaze.ValueAt(dragTrack, mx, Glaze.KnobW(s)) * 100) / 100f;
            app.DeviceVolume(dragId, v, final);
            Invalidate();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (dragId == null || Capture) return;
            Apply(dragX, true);
            dragId = null;
            hover = null;
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (dragId != null) return;
            string h = Hit(e.Location, out var d);
            if (Overflow && (h == null || !h.EndsWith("#slider"))) { sc.Wheel(e.Delta, RowH); return; }
            if (d == null) return;
            int notches = wheel.Take(d.Id, e.Delta);
            if (notches == 0) return;
            float v = Math.Max(0, Math.Min(1, (float)Math.Round(d.Vol * 100 + notches * app.S.ScrollStep) / 100f));
            app.DeviceVolume(d.Id, v, true);
            Invalidate();
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); sc?.Fit(); }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                sc.Dispose();
                fName.Dispose(); fSmall.Dispose(); fNum.Dispose(); fIcon.Dispose(); fIconSmall.Dispose();
                fEmptyCached?.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    // Output devices pickable list (left side of the Devices page) with spring-gliding active card + left bar.
    class PickList : EchoaControl, IKeepsPlace
    {
        public class Item { public string Id, Title, Sub, Glyph; public bool Connected, Now; }
        List<Item> items = new List<Item>();
        public string Selected;
        public event Action SelectedChanged;
        int hover = -1;
        readonly SmoothScroller sc;
        public int Down { get => sc.Value; set => sc.Go(value); }
        int scroll => sc.Value;
        readonly Font fName, fNameSemi, fSmall, fIcon;
        int RowH => S(52);
        // small headings between the rows; the last one can fold its rows away
        public class Head { public string Text; public int Before; public bool Folds; }
        List<Head> heads = new List<Head>();
        public bool Folded;
        public event Action FoldClicked;
        bool hoverFold;
        int HeadH => S(32);
        int RowsH => items.Count * RowH + heads.Count * HeadH;
        int Above(int i) { int n = 0; foreach (var h in heads) if (h.Before <= i) n++; return n * HeadH; }
        Rectangle HeadRect(int k) { return new Rectangle(0, heads[k].Before * RowH + k * HeadH - scroll, Width - S(8), HeadH - S(4)); }
        internal Rectangle FoldForTest { get { int k = heads.FindIndex(h => h.Folds); return k < 0 ? Rectangle.Empty : HeadRect(k); } }
        internal List<Item> ItemsForTest => items;
        public ToolTip Tip;        // shows the full name of a name that ends in "..."
        string tipText;
        void SetTip(string t) { if (t == tipText) return; tipText = t; Tip?.SetToolTip(this, t); }

        string NameTipAt(Point p)
        {
            int i = Hit(p);
            if (i < 0) return null;
            var r = RowRect(i);
            var name = new Rectangle(r.X + S(44), r.Y + S(6), Math.Max(0, r.Width - S(50)), r.Height / 2 - S(2));
            return name.Contains(p) && Ux.Cut(items[i].Title, items[i].Id == Selected ? fNameSemi : fName, name.Width) ? items[i].Title : null;
        }

        public PickList(float scale) : base(scale)
        {
            fName = Theme.Ui(10f);
            fNameSemi = Theme.UiSemi(10f);
            fSmall = Theme.Ui(8.5f);
            fIcon = Theme.IconOf(12f);
            sc = new SmoothScroller(this, () => Math.Max(0, RowsH - Height));
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.Selectable, true);
        }

        public void SetItems(List<Item> list, List<Head> headings = null)
        {
            items = list;
            heads = headings ?? new List<Head>();
            if (Selected == null || !items.Any(i => i.Id == Selected)) { Selected = items.FirstOrDefault()?.Id; SelectedChanged?.Invoke(); }
            sc.Fit();
            Invalidate();
        }

        Rectangle RowRect(int i) => new Rectangle(0, i * RowH + Above(i) - scroll, Width - S(8), RowH - S(4));

        protected override void Draw(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.Back(g, this);

            int selIndex = items.FindIndex(x => x.Id == Selected);
            using (sc.Glide())
            {
            for (int k = 0; k < heads.Count; k++)
            {
                var hr = HeadRect(k);
                if (sc.Hides(hr)) continue;
                bool lit = heads[k].Folds && hoverFold;
                Ux.Text(g, heads[k].Text, fSmall, new Rectangle(hr.X + S(12), hr.Y, hr.Width - S(heads[k].Folds ? 44 : 12), hr.Height), lit ? Theme.Text : Theme.Sub, Ux.L);
                if (heads[k].Folds) Drawn.Draw(g, Folded ? "\uE70D" : "\uE70E", new RectangleF(hr.Right - S(30), hr.Y, S(16), hr.Height), lit ? Theme.Text : Theme.Sub, S(14));
            }
            for (int i = 0; i < items.Count; i++)
            {
                if (i == selIndex) continue;
                var r = RowRect(i);
                if (sc.Hides(r)) continue;
                if (Glaze.On) continue;     // the list has a pill of its own: under the mouse only the word brightens
                float hv = Motion.Tween(this, "ph" + i, i == hover ? 1f : 0f, 120f);
                if (hv > 0.02f)
                    Theme.Fill(g, r, Color.FromArgb((int)Math.Round(255 * hv), Theme.CardSoft), S(8));
            }

            if (selIndex >= 0)
            {
                var sr = RowRect(selIndex);
                var pill = Glaze.On ? (RectangleF)sr : new RectangleF(sr.X, Motion.Spring(this, "selY", sr.Y, 34f), sr.Width, sr.Height);
                if (Glaze.On) Glaze.Chosen(this, "selY", pill, S(15), hover == selIndex && MouseButtons == MouseButtons.Left, scroll);
                else
                {
                Surface.DrawCard(g, pill, Theme.Card, S(8), s, 1.0f);
                var bar = new RectangleF(pill.X + S(1), pill.Y + S(13), S(3), pill.Height - S(26));
                Theme.Halo(g, bar, S(1.5f), Theme.Accent, S(4), 70);
                Surface.DrawAccentFill(g, bar, Theme.Accent, S(1.5f), s);
                }
            }

            for (int i = 0; i < items.Count; i++)
            {
                var r = RowRect(i);
                if (sc.Hides(r)) continue;
                var it = items[i];
                bool sel = i == selIndex;
                Color c = it.Connected ? (sel ? Theme.AccentText : Theme.Sub) : Theme.Dim;
                float bright = Glaze.On ? Motion.Clamp01(Glaze.S(this, "hv" + it.Id, sel || i == hover ? 1 : 0, 26, 1)) : 1;
                if (Glaze.On && !sel) c = Theme.Mix(c, Theme.Text, bright);
                Drawn.Glyph(g, it.Glyph, fIcon, new Rectangle(r.X + S(10), r.Y, S(26), r.Height), c, Ux.C);
                using (Glaze.On ? Glaze.At(0, 0, .78f + .22f * bright) : default)
                Ux.Text(g, it.Title, sel && !Glaze.On ? fNameSemi : fName, string.IsNullOrEmpty(it.Sub) ? new Rectangle(r.X + S(44), r.Y, Math.Max(0, r.Width - S(50)), r.Height) : new Rectangle(r.X + S(44), r.Y + S(6), Math.Max(0, r.Width - S(50)), r.Height / 2 - S(2)), it.Connected ? Theme.Text : Theme.Sub, Ux.L);
                if (!string.IsNullOrEmpty(it.Sub)) Ux.Text(g, it.Sub, fSmall, new Rectangle(r.X + S(44), r.Y + r.Height / 2, Math.Max(0, r.Width - S(50)), r.Height / 2 - S(6)), it.Now ? Theme.AccentText : Theme.Sub, Ux.L);
            }
            }

            Surface.DrawScrollbar(g, Width - S(4), S(2), Height - S(4), RowsH, Height, sc.Seen, sc.Alpha, s);
        }

        bool OnFold(Point p) { int k = heads.FindIndex(h => h.Folds); return k >= 0 && HeadRect(k).Contains(p); }
        int Hit(Point p) { for (int i = 0; i < items.Count; i++) if (RowRect(i).Contains(p)) return i; return -1; }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); sc.NotifyPointer(true); }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); sc.NotifyPointer(true); int h = Hit(e.Location); bool f = OnFold(e.Location); if (h != hover || f != hoverFold) { hover = h; hoverFold = f; Invalidate(); } Cursor = h >= 0 || f ? Cursors.Hand : Cursors.Default; SetTip(NameTipAt(e.Location)); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); sc.NotifyPointer(false); SetTip(null); hover = -1; hoverFold = false; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (e.Button == MouseButtons.Left && OnFold(e.Location)) { FoldClicked?.Invoke(); return; } int h = Hit(e.Location); if (h >= 0) Select(items[h].Id); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); sc.Wheel(e.Delta, RowH); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); sc?.Fit(); }
        protected override bool IsInputKey(Keys k) => k == Keys.Up || k == Keys.Down || base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int i = items.FindIndex(x => x.Id == Selected);
            if (e.KeyCode == Keys.Down && i < items.Count - 1) Select(items[i + 1].Id);
            else if (e.KeyCode == Keys.Up && i > 0) Select(items[i - 1].Id);
        }
        public void Select(string id) { if (Selected == id) return; Selected = id; Invalidate(); SelectedChanged?.Invoke(); }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { sc.Dispose(); fName.Dispose(); fNameSemi.Dispose(); fSmall.Dispose(); fIcon.Dispose(); }
            base.Dispose(disposing);
        }
    }

    // Smooth-scrolling container with slim auto-fading overlay scrollbar for the Settings page.
    sealed class SmoothScrollHost : Control, IKeepsPlace
    {
        public readonly Control Body;
        readonly SmoothScroller sc;
        public int Down { get => sc.Value; set => sc.Go(value); }
        readonly float s;
        int contentHeight;

        sealed class BodySurface : Control
        {
            public BodySurface()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            }
            // the page's gradient stays put while the settings scroll over it
            protected override void OnPaintBackground(PaintEventArgs e) { if (!Theme.Backdrop(e.Graphics, this, e.ClipRectangle)) base.OnPaintBackground(e); }
        }

        public SmoothScrollHost(float scale, int totalHeight)
        {
            s = scale;
            contentHeight = totalHeight;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Body = new BodySurface { BackColor = Theme.Bg, ForeColor = Theme.Text, Location = Point.Empty, Size = new Size(400, totalHeight) };
            Controls.Add(Body);
            sc = new SmoothScroller(this, () => Math.Max(0, contentHeight - Height));
        }

        public void SetContentHeight(int h)
        {
            contentHeight = h;
            Body.Height = Math.Max(h, Height);
            sc.Fit();
            SyncBodyTop();
        }

        public void HookWheelTree(Control root)
        {
            root.MouseWheel += (o, e) => ScrollWheel(e.Delta);
            root.MouseEnter += (o, e) => sc.NotifyPointer(true);
            root.MouseMove += (o, e) => sc.NotifyPointer(true);
            root.MouseLeave += (o, e) =>
            {
                if (!ClientRectangle.Contains(PointToClient(Cursor.Position))) sc.NotifyPointer(false);
            };
            foreach (Control ch in root.Controls) HookWheelTree(ch);
        }

        internal void Compose(Action body)
        {
            using (sc.Glide()) using (Glaze.At(Body.Left, Body.Top)) body();
            Surface.DrawScrollbar(Glaze.Nowhere, Width - 4f * s, 2f * s, Height - 4f * s, contentHeight, Height, sc.Seen, sc.Alpha, s);
        }
        internal bool Hides(Rectangle inBody) { inBody.Y += Body.Top; return sc.Hides(inBody); }

        void ScrollWheel(int delta)
        {
            sc.Wheel(delta, 48f * s);
            SyncBodyTop();
        }

        void SyncBodyTop()
        {
            int top = -sc.Value;
            int w = Math.Max(100, Width - (contentHeight > Height ? (int)Math.Round(10 * s) : 0));
            if (Body.Top != top || Body.Width != w)
            {
                Body.SetBounds(0, top, w, Math.Max(contentHeight, Height));
                Body.Invalidate(true);   // the gradient behind stays where it is, so the moved content is drawn over it again
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            sc?.Fit();
            SyncBodyTop();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            SyncBodyTop();
            Theme.Back(e.Graphics, this);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            // Draw slim overlay scrollbar on top after child controls paint, when overflowing
            if (m.Msg == 0x000F /* WM_PAINT */ && !GlassHost.Shows(this) && contentHeight > Height && IsHandleCreated)
            {
                float alpha = sc.Alpha;
                if (alpha > 0.02f)
                {
                    try
                    {
                        using (var g = CreateGraphics())
                        {
                            g.SmoothingMode = SmoothingMode.AntiAlias;
                            Surface.DrawScrollbar(g, Width - 4f * s, 2f * s, Height - 4f * s, contentHeight, Height, sc.Value, alpha, s);
                        }
                    }
                    catch { }
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) sc.Dispose();
            base.Dispose(disposing);
        }
    }

    // Crisp 6-8px directional slide + cross-fade surface used during 160ms page transitions.
    sealed class PageTransitionSurface : Control
    {
        Bitmap bmpOut, bmpIn;
        int dir = 1;
        readonly float s;
        public event Action Completed;
        public event Action<Point> Interrupted;

        public PageTransitionSurface(float scale)
        {
            s = scale;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Visible = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        public void Begin(Bitmap outgoing, Bitmap incoming, int direction)
        {
            ReleaseBitmaps();
            bmpOut = outgoing;
            bmpIn = incoming;
            dir = direction >= 0 ? 1 : -1;
            BackColor = Theme.Bg;
            Visible = true;
            BringToFront();
            Motion.StartTween(this, "pageFade", 0f, 1f, 160f);
            Invalidate();
        }

        public void StopClean()
        {
            Visible = false;
            ReleaseBitmaps();
        }

        void ReleaseBitmaps()
        {
            if (bmpOut != null) { bmpOut.Dispose(); bmpOut = null; }
            if (bmpIn != null) { bmpIn.Dispose(); bmpIn = null; }
        }

        static void DrawAlpha(Graphics g, Bitmap bmp, int x, int y, float alpha)
        {
            if (bmp == null || alpha <= 0.01f) return;
            if (alpha >= 0.99f) { g.DrawImageUnscaled(bmp, x, y); return; }
            using (var ia = new ImageAttributes())
            {
                ia.SetColorMatrix(new ColorMatrix { Matrix33 = alpha });
                g.DrawImage(bmp, new Rectangle(x, y, bmp.Width, bmp.Height), 0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel, ia);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Back(g, this);
            float t = Motion.Tween(this, "pageFade", 1f, 160f);
            int slidePx = (int)Math.Round(7f * s);
            DrawAlpha(g, bmpOut, 0, (int)Math.Round(-dir * slidePx * 0.65f * t), (1f - t) * 0.7f);
            DrawAlpha(g, bmpIn, 0, (int)Math.Round(dir * slidePx * (1f - t)), t);
            if (t >= 0.998f && !Motion.IsSlotActive(this, "pageFade"))
            {
                BeginInvoke((Action)(() => { if (Visible) Completed?.Invoke(); }));
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Interrupted?.Invoke(e.Location);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) ReleaseBitmaps();
            base.Dispose(disposing);
        }
    }

    // ---------------------------------------------------------------- the main window
    partial class MainWindow : Form
    {
        readonly IMainHost app;
        float s;
        // the names code and old links use; what the sidebar says is in labels
        readonly string[] pages = { "Devices", "Inputs", "Apps", "Shazams", "Settings" };
        readonly string[] labels = { "Outputs", "Microphones", "Apps", "Songs", "Settings" };
        readonly string[] navGlyphs = { Theme.GSpeakers, Theme.GMic, Theme.GApp, null /* drawn: Icons.Listen */, Theme.GSettings };
        readonly List<Panel> pagePanels = new List<Panel>();
        PageTransitionSurface pageTrans;
        Font fBody, fSmall, fTitle, fNav, fNavSemi, fH2, fLogo, fNavIcon;
        int page = -1, hoverNav = -1, downNav = -1;

        // sidebar: Tonic's exact 168 px open -> 52 px folded geometry
        public const double SidebarAnimMs = 180;
        bool sidebarCollapsed, hoverLogo, downLogo, navLease;
        int curNavW, animFromW, animTargetW;
        readonly FrameTimer navTimer;
        readonly Stopwatch navClock = new Stopwatch();
        ToolTip tip;
        string lastTipKey = "";
        const TextFormatFlags TipFlags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        static readonly string VersionText = FormatVersion(typeof(MainWindow).Assembly.GetName().Version);
        internal static string FormatVersion(Version v) => v == null ? "" : v.Major + "." + v.Minor + "." + Math.Max(0, v.Build);

        // inputs
        MixList mix;
        // devices
        PickList pick;
        Label dTitle, dWin;
        DarkBox dName;
        Toggle dShow;
        Segmented dConnect;                  // "When it connects": writes AutoDefault and NoSteal
        FlatBtn onConnect, onRules;  // "Turn on" for a master switch that is off
        DarkCombo dFallback;
        CapSlider dCap;
        FlatBtn dTest, dDefault;
        bool binding;
        string boundDev;
        // apps
        ItemList remembered, hiddenApps, pinnedApps;
        Segmented appsPick;
        SLabel appsHelp;
        System.Threading.CancellationTokenSource appsLookupCts;
        // shazams
        ShazamList shazamList;
        FlatBtn clearShazams;
        Timer clearArm;
        // settings
        SmoothScrollHost settingsScroll;
        readonly List<Tuple<Toggle, Func<bool>>> settingToggles = new List<Tuple<Toggle, Func<bool>>>();

        int S(float v) => (int)Math.Round(v * s);
        int ExpandedNavW => S(168);
        int CollapsedNavW => S(52);
        int NavW => curNavW > 0 ? curNavW : ExpandedNavW;
        int W => S(800);
        int H => S(640 + 24);      // the page is as high as it was under Windows' own title bar
        Rectangle ContentFor(int navW) => new Rectangle(navW + S(28), CapH + S(8), Math.Max(S(200), ClientSize.Width - navW - S(52)), Math.Max(S(200), ClientSize.Height - CapH - S(30)));

        public static int ComputeSidebarWidth(int fromW, int toW, double elapsedMs, double durationMs = SidebarAnimMs)
        {
            if (durationMs <= 0) return toW;
            double t = Math.Max(0.0, Math.Min(1.0, elapsedMs / durationMs));
            double ease = 1.0 - Math.Pow(1.0 - t, 3);
            int w = (int)Math.Round(fromW + (toW - fromW) * ease);
            int lo = Math.Min(fromW, toW), hi = Math.Max(fromW, toW);
            return Math.Max(lo, Math.Min(hi, w));
        }

        void SetNavLease(bool want)
        {
            if (want && !navLease) { navLease = true; Motion.BeginExternalAnimation(); }
            else if (!want && navLease) { navLease = false; Motion.EndExternalAnimation(); }
        }

        public MainWindow(IMainHost a, string startPage, string devId)
        {
            app = a;
            Text = "Echoa";
            Icon = app.AppIcon;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            KeyPreview = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            s = Theme.Scale;
            madeFor = Theme.ScreenDpi;

            sidebarCollapsed = app.S.SidebarCollapsed;
            curNavW = animFromW = animTargetW = sidebarCollapsed ? CollapsedNavW : ExpandedNavW;
            navTimer = new FrameTimer();
            navTimer.Tick += (o, e) => { try { StepSidebarAnim(); } catch (Exception ex) { navTimer.Stop(); SetNavLease(false); Log.Crash(ex); } };
            ClientSize = new Size(W, H);
            MakeTip();
            Make();
            if (devId != null) pick.Select(devId);
            host = new GlassHost(this, () => s, Compose, () => GlassMenu.Room(this, ClientRectangle), PagePicture) { Switched = Staged };
            Disposed += (o, e) => paper.Dispose();
            int start = Array.IndexOf(pages, startPage ?? "");
            ShowPage(start < 0 ? 0 : start, animate: false);
        }

        // everything in the window, at the scale it has now
        void Make()
        {
            fBody = Theme.Ui(10f);
            fSmall = Theme.Ui(9f);
            fTitle = Theme.UiTitle(15f);
            fH2 = Theme.UiSemi(10.5f);
            fNav = Theme.Ui(10f);
            fNavSemi = Theme.UiSemi(10f);
            fLogo = Theme.UiTitle(13f);
            fNavIcon = Theme.IconOf(10.5f);

            pageTrans = new PageTransitionSurface(s);
            pageTrans.Completed += FinishPageTransition;
            pageTrans.Interrupted += pt => FinishPageTransition();
            Controls.Add(pageTrans);

            BuildDevices();
            BuildInputs();
            BuildApps();
            BuildShazams();
            BuildSettings();
            ModelChanged();
        }

        void MakeTip()
        {
            tip = new ToolTip { InitialDelay = GlassTip.Delay, ReshowDelay = 100, AutoPopDelay = 4000, OwnerDraw = true };
            tip.Popup += (o, e) =>
            {
                try
                {
                    string t = tip.GetToolTip(e.AssociatedControl) ?? "";
                    if (host?.Up == true) { e.Cancel = true; ShowGlassTip(e.AssociatedControl, t); return; }      // Windows only says when
                    var sz = TextRenderer.MeasureText(t, fSmall, new Size(int.MaxValue, int.MaxValue), TipFlags);
                    e.ToolTipSize = new Size(sz.Width + S(18), sz.Height + S(10));
                }
                catch (Exception ex) { Log.Crash(ex); }
            };
            tip.Draw += (o, e) =>
            {
                try
                {
                    var g = e.Graphics;
                    g.FillRectangle(Surface.Brush(Theme.MenuBack), e.Bounds);
                    g.DrawRectangle(Surface.PenOf(Theme.Hairline.IsEmpty ? Theme.Border : Theme.Hairline, 1), 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
                    Ux.Text(g, e.ToolTipText, fSmall, e.Bounds, Theme.Text, TipFlags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
                catch (Exception ex) { Log.Crash(ex); }
            };
        }

        /// <summary>Another size: made again in the window that is there, at the same page and place, with what was being typed.</summary>
        public void Rescale()
        {
            still = ActiveForm != this;
            try { RescaleNow(); } finally { still = false; }
        }

        bool still;                 // another window of Echoa is in use (the flyout): this one never takes the keys from it
        List<int> focusLater;       // what had the focus here gets it back when the window is used again
        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (focusLater == null) return;
            var c = Find(focusLater); focusLater = null;
            c?.Focus();
        }

        void RescaleNow() => LookCover.Behind(this, () =>
        {
            Menus.CloseAll();
            FinishPageTransition();
            EndGlassTip();
            if (recording) Record(false);
            DisarmForget();
            clearArm?.Stop();
            navTimer.Stop(); SetNavLease(false);
            Motion.StopForWindow(this);
            var place = TakeWay();
            string dev = pick.Selected, typed = dName.Box.Focused || dName.Contains(ActiveControl) ? dName.Box.Text : null;
            int from = dName.Box.SelectionStart, many = dName.Box.SelectionLength, tab = appsPick.Index, at = page;
            bool folded = pick.Folded;
            var focus = PathOf(ActiveControl);
            boundDev = null;            // the name box goes: what is in it isn't a new name yet
            bool bare = !host.Taken && IsHandleCreated;
            if (bare) Native.SendMessage(Handle, 0xB, IntPtr.Zero, IntPtr.Zero);     // WM_SETREDRAW
            SuspendLayout();
            try
            {
                Clear();
                using (Theme.ForScreen(madeFor))
                {
                    s = Theme.Scale;
                    curNavW = animFromW = animTargetW = sidebarCollapsed ? CollapsedNavW : ExpandedNavW;
                    Make();
                }
                pick.Folded = folded;
                FillDevices();
                if (dev != null) pick.Select(dev);
                if (tab != appsPick.Index) { appsPick.Index = tab; ShowApps(); }
                page = -1; going = true;
                try { ShowPage(at, animate: false); } finally { going = false; }
            }
            finally { ResumeLayout(); if (bare) { Native.SendMessage(Handle, 0xB, (IntPtr)1, IntPtr.Zero); } }
            dName.Hide(host.Taken);
            FitScreen();
            LayoutAllPages();
            GiveWay(place);
            if (still) focusLater = focus; else Find(focus)?.Focus();
            if (typed != null) { dName.Box.Text = typed; if (!still) dName.Box.Focus(); dName.Box.Select(from, many); }
            NoteSize();
            Invalidate(true);
            host.Wake();
        });

        // the old pages with their fonts
        void Clear()
        {
            tip.RemoveAll();
            var hub = host.Up ? host.Hub : null;
            var fonts = new HashSet<Font>(ReferenceEquals_.On) { fBody, fSmall, fTitle, fNav, fNavSemi, fH2, fLogo, fNavIcon };
            var old = new List<Control>();
            void Walk(Control c) { old.Add(c); foreach (Control k in c.Controls) Walk(k); }
            foreach (Control c in Controls) Walk(c);
            foreach (var c in old) { if (c.Parent != null && !ReferenceEquals(c.Font, c.Parent.Font)) fonts.Add(c.Font); hub?.Forget(c); }
            hub?.Forget(this);
            foreach (var c in Controls.Cast<Control>().ToList()) { Controls.Remove(c); c.Dispose(); }
            forgetArm.Dispose(); clearArm?.Dispose(); clearArm = null;
            pagePanels.Clear(); settingToggles.Clear(); settingsCards.Clear();
            fonts.Remove(Font); fonts.Remove(DefaultFont);
            foreach (var f in fonts) f.Dispose();
        }
        sealed class ReferenceEquals_ : IEqualityComparer<Font>
        {
            public static readonly ReferenceEquals_ On = new ReferenceEquals_();
            public bool Equals(Font a, Font b) => ReferenceEquals(a, b);
            public int GetHashCode(Font f) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(f);
        }

        // where a control is among the others: the same one is there again after the window is made anew
        List<int> PathOf(Control c)
        {
            var way = new List<int>();
            while (c is ContainerControl k && k != this && k.ActiveControl != null) c = k.ActiveControl;
            for (; c != null && c != this; c = c.Parent) { if (c.Parent == null) return null; way.Insert(0, c.Parent.Controls.GetChildIndex(c)); }
            return c == this && way.Count > 0 ? way : null;
        }
        Control Find(List<int> way)
        {
            if (way == null) return null;
            Control c = this;
            foreach (int i in way) { if (i >= c.Controls.Count) return null; c = c.Controls[i]; }
            return c.CanFocus ? c : null;
        }

        // no smaller than its pages need, and still on the screen
        Size least;
        internal Size LeastForTest => least;
        void FitScreen()
        {
            var room = Screen.FromControl(this).WorkingArea;
            var want = SizeFromClientSize(new Size(S(750), S(520 + 24)));
            least = new Size(Math.Min(want.Width, room.Width), Math.Min(want.Height, room.Height));
            if (WindowState != FormWindowState.Normal || !Screen.AllScreens.Any(x => x.WorkingArea.IntersectsWith(Bounds))) return;
            var b = Bounds;
            b.Width = Math.Max(b.Width, least.Width); b.Height = Math.Max(b.Height, least.Height);
            b.X = Math.Max(room.X - S(8), Math.Min(b.X, room.Right + S(8) - b.Width)); b.Y = Math.Max(room.Y, Math.Min(b.Y, room.Bottom + S(8) - b.Height));
            if (b != Bounds) Bounds = b;
        }

        // the size, said for a second
        readonly GlassTip sizeTip = new GlassTip();
        readonly object sizeOwner = new object();
        Timer sizeGone;
        string sizeWords;
        internal string SizeWordsForTest => sizeWords;
        void NoteSize()
        {
            sizeWords = app.S.Zoom + "%";
            if (sizeGone == null) { sizeGone = new Timer { Interval = 1000 }; sizeGone.Tick += (o, e) => { sizeGone.Stop(); sizeWords = null; host.Wake(); }; }
            sizeGone.Stop(); sizeGone.Start();
            host.Wake();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.ApplyTitleBar(Handle);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            FinishPageTransition();
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape && !(dName != null && dName.Box.Focused)) { Close(); e.Handled = true; }
            if (e.Control && e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D5) { ShowPage(e.KeyCode - Keys.D1); e.Handled = true; }
        }

        public void ShowPageFor(string pageName, string devId)
        {
            int i = Array.IndexOf(pages, pageName ?? "");
            if (devId != null) pick.Select(devId);
            if (i >= 0) ShowPage(i);
        }

        // ------------------------------------------------------------ helpers
        Panel NewPage(string title, string subtitle)
        {
            var c = ContentFor(NavW);
            var p = new SPanel { Location = c.Location, Size = c.Size, BackColor = Theme.Bg, Visible = false, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            p.Controls.Add(new SLabel { Text = title, Font = fTitle, ForeColor = Theme.Text, AutoSize = true, Location = new Point(0, 0), BackColor = Theme.Bg });
            if (subtitle != null)
                p.Controls.Add(new SLabel { Text = subtitle, Font = fSmall, ForeColor = Theme.Sub, AutoSize = false, Size = new Size(c.Width, S(20)), Location = new Point(0, S(36)), BackColor = Theme.Bg, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right });
            Controls.Add(p);
            pagePanels.Add(p);
            return p;
        }

        Label Lbl(Control p, string text, int x, int y, int w, int h, Color? color = null, Font f = null)
        {
            var l = new SLabel { Text = text, Font = f ?? fBody, ForeColor = color ?? Theme.Text, BackColor = Theme.Bg, AutoSize = false, Location = new Point(x, y), Size = new Size(w, h), UseMnemonic = false, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            p.Controls.Add(l);
            return l;
        }

        Toggle Tg(Control p, string text, int x, int y, int w, string hint = null)
        {
            var t = new Toggle(text, s) { Location = new Point(x, y), Width = w, Hint = hint, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            if (hint != null) t.Height = S(46);
            p.Controls.Add(t);
            return t;
        }

        // ------------------------------------------------------------ pages
        void BuildInputs()
        {
            var p = NewPage("Microphones", "Click a microphone to make it the default for every app.");
            mix = new MixList(app, s) { Tip = tip, Location = new Point(0, S(68)), Size = new Size(p.Width, p.Height - S(68)), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            p.Controls.Add(mix);
        }

        void BuildDevices()
        {
            var p = NewPage("Outputs", null);
            int lw = S(214), top = S(52);
            pick = new PickList(s) { Folded = true, Tip = tip, Location = new Point(0, top), Size = new Size(lw, p.Height - top), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left };
            pick.SelectedChanged += BindDevice;
            p.Controls.Add(pick);

            // the chosen output's options on one flat card beside the list; LayCard fits them to the page's height, which doesn't scroll
            pick.FoldClicked += () => { pick.Folded = !pick.Folded; FillDevices(); };
            var card = new CardPanel(s) { Location = new Point(lw + S(18), top), Size = new Size(p.Width - lw - S(18), S(400)) };
            p.Controls.Add(card);
            devCard = card;
            dTitle = Lbl(card, "", 0, 0, 10, S(28), Theme.Text, Theme.UiTitle(13f));
            dNow = Lbl(card, "", 0, 0, 10, S(20), Theme.AccentText, fSmall);
            dWin = Lbl(card, "", 0, 0, 10, S(20), Theme.Sub, fSmall);
            dTitle.AutoEllipsis = true; dWin.AutoEllipsis = true;
            foreach (var l in new[] { dTitle, dNow, dWin }) l.TextAlign = ContentAlignment.MiddleLeft;
            dBattery = new BatteryView(s) { Visible = false };
            card.Controls.Add(dBattery);
            FlatBtn TurnOn(Action flip)
            {
                var b = new FlatBtn("Turn on", s) { Size = new Size(S(74), S(22)), Visible = false };
                b.Click += (o, e) => { flip(); app.SettingsChanged(); BindDevice(); };
                card.Controls.Add(b);
                return b;
            }
            Label Head(string text) { var l = Lbl(card, text, 0, 0, 10, S(20), Theme.Text, fSmall); l.TextAlign = ContentAlignment.MiddleLeft; return l; }
            hName = Head("Name in Echoa");
            dName = new DarkBox(s) { Height = S(36) };
            dName.Box.KeyDown += (o, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SaveName(); } };
            dName.Box.LostFocus += (o, e) => SaveName();
            card.Controls.Add(dName);
            onConnect = TurnOn(() => { if (dConnect.Index == 1) app.S.RulesOn = true; else app.S.BlockSteal = true; });
            hConnect = Head("When it connects");
            dConnect = new Segmented(s, "Windows picks", "Switch to it", "Don't switch");
            dConnect.Picked += i => { EditPrefs(pr => { pr.AutoDefault = i == 1; pr.NoSteal = i == 2; }); BindDevice(); };
            card.Controls.Add(dConnect);
            onRules = TurnOn(() => app.S.RulesOn = true);
            hFallback = Head("When it disconnects, switch to");
            dFallback = new DarkCombo(s);
            dFallback.SelectedIndexChanged += (o, e) => { if (dFallback.SelectedItem is ComboItem ci) EditPrefs(pr => pr.Fallback = ci.Id ?? ""); };
            card.Controls.Add(dFallback);
            dLimit = new Toggle("Volume limit", s) { Hint = "Never louder than this" };
            dLimit.Changed += () =>
            {
                if (binding || pick.Selected == null) return;
                string id = pick.Selected;
                if (dLimit.On && !app.S.CapsOn) { app.S.CapsOn = true; app.SettingsChanged(); }
                if (!dLimit.On) lastCap[id] = dCap.Value;
                EditPrefs(pr => pr.Cap = dLimit.On ? lastCap.TryGetValue(id, out var was) ? was : pr.Cap < .995f ? pr.Cap : .85f : 1f);
                BindDevice();
            };
            card.Controls.Add(dLimit);
            dCap = new CapSlider(s) { Max = .99f };
            dCap.Changed += final => { if (final) EditPrefs(pr => pr.Cap = dCap.Value); };
            card.Controls.Add(dCap);
            dShow = new Toggle("Show in the flyout", s) { Hint = "Hide an output you never pick by hand" };
            dShow.Changed += () => EditPrefs(pr => pr.Hidden = !dShow.On);
            card.Controls.Add(dShow);
            dTest = new FlatBtn("Play test sound", s);
            dTest.Click += (o, e) => { if (pick.Selected != null) app.PlayTest(pick.Selected); };
            dDefault = new FlatBtn("Make default", s, primary: true);
            dDefault.Click += (o, e) => { if (pick.Selected != null) { app.SetDefault(pick.Selected); BindDevice(); } };
            dForget = new FlatBtn("Forget this output", s);
            forgetArm = new Timer { Interval = 3000 };
            forgetArm.Tick += (o, e) => DisarmForget();
            dForget.Click += (o, e) =>
            {
                if (pick.Selected == null) return;
                if (!forgetArm.Enabled) { dForget.Text = "Sure? Click again"; forgetArm.Start(); dForget.Invalidate(); return; }
                DisarmForget();
                boundDev = null;        // its name isn't saved again on the way out
                foreach (var id in SameAs(pick.Selected)) app.ForgetDevice(id);
                FillDevices();
            };
            card.Controls.Add(dTest); card.Controls.Add(dDefault); card.Controls.Add(dForget);
            // in a narrow window the list gives up width first, so the card keeps room for its longest line
            void Lay()
            {
                int lw2 = Math.Max(S(150), Math.Min(S(248), p.Width - S(18) - S(380)));
                if (pick.Width != lw2) pick.Width = lw2;
                LayCard(lw2 + S(10), top, Math.Max(S(200), p.Width - lw2 - S(10) - S(PageGap)), p.Height - top);
            }
            layDevice = Lay;
            p.Resize += (o, e) => Lay();
            // LayCard sets every width itself: held to both sides they would shrink once more with the card, and cut their words
            foreach (Control c in card.Controls) { c.Anchor = AnchorStyles.Top | AnchorStyles.Left; c.BackColor = Theme.Card; }
            Lay();
        }

        CardPanel devCard;
        Action layDevice;
        Label dNow, hName, hConnect, hFallback;
        BatteryView dBattery;
        bool hasBattery;       // a control on a page that isn't open says it isn't visible
        Toggle dLimit;
        FlatBtn dForget;
        Timer forgetArm;
        readonly Dictionary<string, float> lastCap = new Dictionary<string, float>();
        void DisarmForget() { forgetArm.Stop(); if (dForget.Text != "Forget this output") { dForget.Text = "Forget this output"; dForget.Invalidate(); } }

        // labels start where the fields do and every gap is the same, smaller when the page is low
        void LayCard(int left, int top, int width, int room)
        {
            int x = S(20), w = Math.Max(S(120), width - 2 * x), field = S(36), label = S(22), row = S(46), foot = S(18);
            bool limit = pick.Selected != null && dLimit.On;
            if (room < S(460)) { field = S(34); label = S(21); foot = S(12); }
            int parts = S(14) + S(48) + 2 * label + field * 3 + label + row * 2 + (limit ? S(34) : 0) + S(34) + foot;
            int gap = Math.Max(S(3), Math.Min(S(16), (room - parts) / 6)), y = S(14);
            int bw = hasBattery ? dBattery.Width + S(8) : 0;
            dTitle.SetBounds(x, y, w - bw, S(28));
            dBattery.Location = new Point(x + w - dBattery.Width, y + (S(28) - dBattery.Height) / 2);
            int now = dNow.Text.Length > 0 ? Math.Min(w, Ux.TextW(dNow.Text, dNow.Font) + S(6)) : 0;
            dNow.SetBounds(x, y + S(27), now, S(20));
            dWin.SetBounds(x + now, y + S(27), Math.Max(0, w - now), S(20));
            y += S(48) + gap;
            void Field(Label l, FlatBtn on, Control c)
            {
                l.SetBounds(x, y, w - (on != null ? S(80) : 0), S(20));
                if (on != null) on.SetBounds(x + w - S(74), y - S(2), S(74), S(22));
                c.SetBounds(x - S(2), y + label, w + S(4), field);      // they are drawn 2 px inside their edges
                y += label + field + gap;
            }
            Field(hName, null, dName); Field(hConnect, onConnect, dConnect); Field(hFallback, onRules, dFallback);
            dLimit.SetBounds(x, y, w, row); y += row;
            dCap.Visible = limit;
            if (limit) { dCap.SetBounds(x, y, w, S(34)); y += S(34); }
            y += gap;
            dShow.SetBounds(x, y, w, row); y += row + gap;
            // two buttons share the width: full size when there's room, both narrower (never past the edge) when not
            int g8 = S(8), tw = S(140), dw = S(130), fits = w - g8;
            if (tw + dw > fits) { tw = Math.Max(S(60), fits * 140 / 270); dw = Math.Max(S(60), fits - tw); }
            x -= S(2);
            dTest.SetBounds(x, y, tw, S(34));
            dDefault.SetBounds(x + tw + g8, y, dw, S(34));
            dForget.SetBounds(x, y, Math.Min(w, S(160)), S(34));
            y += S(34) + foot;
            var want = new Rectangle(left, top, width, y);
            if (devCard.Bounds != want) devCard.Bounds = want;
            LabelTips();
        }

        // the title and the "Windows calls it" line end in "..." when long: the tooltip then shows all of it
        void LabelTips()
        {
            foreach (var l in new[] { dTitle, dWin })
                if (l != null) tip.SetToolTip(l, Ux.Cut(l.Text, l.Font, l.Width) ? l.Text : null);
        }

        void SaveName()
        {
            if (binding || boundDev == null) return;
            string n = dName.Box.Text.Trim();
            var pr = app.S.Dev(boundDev);
            if (pr.Rename == n) return;
            pr.Rename = n;
            app.DevicePrefsChanged(boundDev);
        }

        void EditPrefs(Action<DevPrefs> edit)
        {
            if (binding || pick.Selected == null) return;
            string id = pick.Selected;
            edit(app.S.Dev(id));
            app.DevicePrefsChanged(id);
        }

        string LabelFor(string id)
        {
            var d = app.Snap.Devices.FirstOrDefault(x => x.Id == id);
            if (d != null) return d.Name;
            return app.S.Devices.TryGetValue(id, out var p) && p.Label.Length > 0 ? Names.Shown(p.Rename, p.Label) : "Unknown device";
        }

        List<PickList.Item> DeviceItems()
        {
            var list = new List<PickList.Item>();
            foreach (var d in app.Snap.Devices.OrderByDescending(x => x.Id == app.Snap.DefaultId))
            {
                bool now = d.Id == app.Snap.DefaultId;
                string sub = d.Sub ?? "", state = !now ? "" : d.Apps.Any(a => a.Active) ? "playing" : "current";
                sub = state.Length == 0 ? sub : sub.Length == 0 ? char.ToUpper(state[0]) + state.Substring(1) : sub + ", " + state;
                list.Add(new PickList.Item { Id = d.Id, Title = d.Name, Sub = sub, Now = now, Glyph = Theme.DeviceGlyph(d), Connected = true });
            }
            foreach (var kv in app.S.Devices.Where(kv => !kv.Value.IsEmpty && kv.Value.Label.Length > 0 && !app.Snap.Devices.Any(d => d.Id == kv.Key))
                                            .OrderBy(kv => kv.Value.Label, StringComparer.CurrentCultureIgnoreCase))
                list.Add(new PickList.Item { Id = kv.Key, Title = Names.Shown(kv.Value.Rename, kv.Value.Label), Sub = kv.Value.Hidden ? "Hidden from the flyout" : null, Glyph = Theme.DeviceGlyph(0, kv.Value.Label), Connected = false });
            return list;
        }

        // The same output that Windows gave a new id (a new port, a new pairing) is there twice. It is only taken for one when
        // neither is connected, Windows calls both exactly the same and nothing about them is set differently.
        List<string> SameAs(string id)
        {
            string Mark(DevPrefs q) => string.Join("|", q.Label, q.Rename, q.Hidden, q.NoSteal, q.AutoDefault, q.Cap, q.Fallback);
            if (app.Snap.Devices.Any(d => d.Id == id) || !app.S.Devices.TryGetValue(id, out var p) || p.Label.Length == 0) return new List<string> { id };
            return app.S.Devices.Where(kv => kv.Key == id || !kv.Value.IsEmpty && Mark(kv.Value) == Mark(p) && !app.Snap.Devices.Any(d => d.Id == kv.Key)).Select(kv => kv.Key).ToList();
        }

        void FillDevices()
        {
            var all = DeviceItems();
            bool Hid(PickList.Item i) => app.S.Devices.TryGetValue(i.Id, out var p) && p.Hidden && i.Id != app.Snap.DefaultId;
            var on = all.Where(i => i.Connected && !Hid(i)).ToList();
            var hid = all.Where(i => i.Connected && Hid(i)).ToList();
            var off = new List<PickList.Item>(); var seen = new HashSet<string>();
            foreach (var i in all.Where(i => !i.Connected)) if (!seen.Contains(i.Id)) { off.Add(i); foreach (var id in SameAs(i.Id)) seen.Add(id); }
            var heads = new List<PickList.Head>();
            if (on.Count > 0) heads.Add(new PickList.Head { Text = "Connected", Before = 0 });
            if (hid.Count > 0) heads.Add(new PickList.Head { Text = "Hidden from the flyout", Before = on.Count });
            if (off.Count > 0) heads.Add(new PickList.Head { Text = "Not connected \u00B7 " + off.Count, Before = on.Count + hid.Count, Folds = true });
            if (on.Count + hid.Count == 0) pick.Folded = false;
            pick.SetItems(on.Concat(hid).Concat(pick.Folded ? new List<PickList.Item>() : off).ToList(), heads);
            BindDevice();
        }

        void BindDevice()
        {
            if (pick.Selected != boundDev) SaveName();
            string id = pick.Selected;
            binding = true;
            try
            {
                bool switched = id != boundDev;
                boundDev = id;
                bool has = id != null;
                foreach (Control c in new Control[] { hName, hConnect, hFallback, dName, dShow, dConnect, dFallback, dLimit }) c.Visible = has;
                if (!has) { dCap.Visible = dTest.Visible = dDefault.Visible = dForget.Visible = dBattery.Visible = false; dNow.Text = ""; onConnect.Visible = onRules.Visible = false; dName.Box.Text = ""; dTitle.Text = "No output devices"; dWin.Text = ""; return; }
                var d = app.Snap.Devices.FirstOrDefault(x => x.Id == id);
                var pr = app.S.Devices.TryGetValue(id, out var x0) ? x0 : new DevPrefs();
                dTitle.Text = LabelFor(id);
                string win = d != null ? (string.IsNullOrEmpty(d.WinSub ?? d.Sub) ? d.WinName : d.WinName + " (" + (d.WinSub ?? d.Sub) + ")") : pr.Label;
                bool now = d != null && id == app.Snap.DefaultId;
                dNow.Text = now ? "\u2713 Current output" : "";
                dWin.Text = (d == null ? "Not connected \u00B7 " : now ? "\u00B7 " : "") + "Windows calls it " + win;
                dBattery.Visible = hasBattery = d != null && d.Battery >= 0;
                if (d != null) dBattery.Set(d.Battery, d.BatteryCharging);
                if (switched || !dName.Box.Focused) dName.Box.Text = pr.Rename;
                dName.Hint = d?.WinName ?? pr.Label;
                Ux.Cue(dName.Box, dName.Hint);      // again: the box may have a new handle
                dShow.On = !pr.Hidden;
                // both on in old settings: the engine switches to it while the rules are on, so that is what it says. Nothing is written until he picks
                dConnect.Index = pr.AutoDefault && (app.S.RulesOn || !pr.NoSteal) ? 1 : pr.NoSteal ? 2 : 0;
                onConnect.Visible = dConnect.Index == 1 && !app.S.RulesOn || dConnect.Index == 2 && !app.S.BlockSteal;
                onRules.Visible = !app.S.RulesOn;
                dFallback.Enabled = app.S.RulesOn;
                dFallback.Items.Clear();
                dFallback.Items.Add(new ComboItem { Id = "", Text = "Let Windows choose" });
                int sel = 0;
                foreach (var it in DeviceItems())
                {
                    if (it.Id == id) continue;
                    dFallback.Items.Add(new ComboItem { Id = it.Id, Text = it.Title + (it.Connected ? "" : " (not connected)") });
                    if (it.Id == pr.Fallback) sel = dFallback.Items.Count - 1;
                }
                dFallback.SelectedIndex = sel;
                dLimit.On = app.S.CapsOn && pr.Cap < .995f;
                if (dLimit.On) dCap.Value = pr.Cap;
                dTest.Visible = d != null;
                dForget.Visible = d == null;
                if (switched) DisarmForget();
                bool canMakeDef = d != null && id != app.Snap.DefaultId;
                dDefault.Visible = canMakeDef;
                layDevice?.Invoke();
            }
            finally { binding = false; }
        }

        void BuildApps()
        {
            var p = NewPage("Apps", null);
            appsPick = new Segmented(s, "Remembered", "Hidden", "Pinned") { Location = new Point(-S(2), S(44)), Width = S(116) * 3 + S(8) };
            p.Controls.Add(appsPick);
            appsHelp = (SLabel)Lbl(p, "", 0, S(94), p.Width, S(20), Theme.Sub, fSmall);
            ItemList List(string empty)
            {
                var l = new ItemList(s) { Tip = tip, Location = new Point(0, S(124)), Size = new Size(p.Width, p.Height - S(124)), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right, Empty = empty };
                p.Controls.Add(l);
                return l;
            }
            remembered = List("Nothing yet. Move an app's slider in the flyout and Echoa remembers it.");
            hiddenApps = List("No hidden apps");
            pinnedApps = List("Nothing pinned. Right-click an app in the flyout to pin it.");
            appsPick.Picked += i => ShowApps();
            ShowApps();
        }

        void ShowApps()
        {
            bool hidden = appsPick.Index == 1, pins = appsPick.Index == 2;
            remembered.Visible = !hidden && !pins;
            hiddenApps.Visible = hidden;
            pinnedApps.Visible = pins;
            appsHelp.Text = pins ? "First in every output's list, in this order." : hidden ? "These don't show in the flyout. Right-click an app there to hide it."
                : "An app starts at the volume you last gave it in Echoa, on any output.";
        }

        void FillApps()
        {
            var seen = new Dictionary<string, AppSnap>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in app.Snap.Devices) foreach (var a in d.Apps) if (!seen.ContainsKey(a.Exe)) seen[a.Exe] = a;
            string Called(string exe, string kept = null) => seen.TryGetValue(exe, out var a) ? a.Name : app.S.AppNames.TryGetValue(exe, out var n) && n.Length > 0 ? n : string.IsNullOrEmpty(kept) ? AppNames.FromFile(exe) : kept;
            Bitmap IconFor(string exe, AppSnap a) => app.AppIconOf(exe) ?? a?.Icon;
            remembered.SetItems(app.S.AppVolumes.OrderBy(kv => Called(kv.Key), StringComparer.CurrentCultureIgnoreCase).Select(kv =>
            {
                string exe = kv.Key;
                seen.TryGetValue(exe, out var a);
                return new ItemList.Item { Title = Called(exe), Exe = exe, Icon = IconFor(exe, a), Value = ((int)Math.Round(kv.Value * 100)).ToString(), Action = "Forget", Click = () => { app.ForgetAppVolume(exe); FillApps(); } };
            }).ToList());
            pinnedApps.SetItems(app.S.Pinned.Select(exe =>
            {
                seen.TryGetValue(exe, out var a);
                return new ItemList.Item { Title = Called(exe), Exe = exe, Icon = IconFor(exe, a), Action = "Unpin", Click = () => { app.SetPinned(exe, false); FillApps(); } };
            }).ToList());
            hiddenApps.SetItems(app.S.HiddenApps.OrderBy(kv => kv.Value, StringComparer.CurrentCultureIgnoreCase).Select(kv =>
            {
                string exe = kv.Key;
                seen.TryGetValue(exe, out var a);
                return new ItemList.Item { Title = exe == "system" ? "System sounds" : Called(exe, kv.Value), Exe = exe == "system" ? null : exe, Icon = exe == "system" ? a?.Icon : IconFor(exe, a), Action = "Show", Click = () => { app.UnhideApp(exe); FillApps(); } };
            }).ToList());
            if (page >= 0 && pages[page] == "Apps") StartAppsLookup();
        }

        void StartAppsLookup()
        {
            if (IsDisposed) return;
            if (appsLookupCts == null) appsLookupCts = new System.Threading.CancellationTokenSource();
            var all = app.S.AppVolumes.Keys.Concat(app.S.HiddenApps.Keys).Concat(app.S.Pinned);
            app.LookupAppIcons(all, appsLookupCts.Token, (exe, bmp, name) =>
            {
                if (IsDisposed) return;
                ApplyAppUpdate(exe, bmp, name);
            });
        }

        public void AppIconUpdated(string exe, Bitmap bmp)
        {
            if (!IsDisposed) ApplyAppUpdate(exe, bmp, null);
        }

        void ApplyAppUpdate(string exe, Bitmap bmp, string name)
        {
            remembered?.UpdateApp(exe, bmp, name);
            pinnedApps?.UpdateApp(exe, bmp, name);
            hiddenApps?.UpdateApp(exe, bmp, name);
        }

        SLabel songCount;
        DarkBox songSearch;
        const int SearchAbove = 30;

        void BuildShazams()
        {
            var p = NewPage("Shazams", null);
            var title = p.Controls[0];
            title.Text = "Songs";
            songCount = new SLabel { Font = fSmall, ForeColor = Theme.Sub, BackColor = Theme.Bg, AutoSize = true, Location = new Point(Ux.TextW(title.Text, fTitle) + S(12), S(9)) };
            p.Controls.Add(songCount);
            shazamList = new ShazamList(s) { Location = new Point(0, S(48)), Size = new Size(p.Width, p.Height - S(48)), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            shazamList.YouTubeFirst = () => app.S.SongYouTube;
            shazamList.Clicked += (f, part) =>
            {
                if (part == "yt" || part == "sp")
                {
                    app.S.SongYouTube = part == "yt";
                    app.SaveSoon();
                    app.OpenLink(part == "yt" ? f.YouTubeUrl : f.SpotifyUrl);
                }
                else if (part == "copy") app.CopyText(f.CopyText);
                else if (part == "forget") { app.ForgetShazam(f); shazamList.ForgetCachedCover(f.Key); }
            };
            p.Controls.Add(shazamList);
            clearShazams = new FlatBtn("Clear all", s) { Width = S(110), Location = new Point(p.Width - S(110) - S(8), 0), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            clearArm = new Timer { Interval = 3000 };
            clearArm.Tick += (o, e) => { clearArm.Stop(); clearShazams.Text = "Clear all"; clearShazams.Invalidate(); };
            clearShazams.Click += (o, e) =>
            {
                if (clearArm.Enabled) { clearArm.Stop(); clearShazams.Text = "Clear all"; app.ClearShazams(); }
                else if (shazamList.Count > 0) { clearShazams.Text = "Sure? Click again"; clearArm.Start(); }
                clearShazams.Invalidate();
            };
            p.Controls.Add(clearShazams);
            clearShazams.BringToFront();
            songSearch = new DarkBox(s) { Size = new Size(S(180), S(34)), Location = new Point(clearShazams.Left - S(190), 0), Anchor = AnchorStyles.Top | AnchorStyles.Right, Visible = false };
            songSearch.Box.AccessibleName = "Search songs";
            songSearch.Box.TextChanged += (o, e) => shazamList.Filter = songSearch.Box.Text;
            p.Controls.Add(songSearch);
            songSearch.BringToFront();
        }

        public void ShazamsChanged()
        {
            if (shazamList == null) return;
            var list = app.Shazams;
            for (int i = list.Count - 1; i >= 0 && i >= list.Count - 3; i--) shazamList.ForgetCachedCover(list[i].Key);
            FillShazams();
        }

        void FillShazams()
        {
            var list = app.Shazams;
            bool search = list.Count > SearchAbove;
            if (!search && songSearch.Box.Text.Length > 0) songSearch.Box.Text = "";
            songSearch.Visible = search;
            shazamList.SetItems(Enumerable.Range(0, list.Count).Select(i => list[list.Count - 1 - i]));
            songCount.Text = list.Count == 0 ? "" : list.Count + " found";
            clearShazams.Enabled = list.Count > 0;
        }

        // the Settings page (2.0): cards of glass in one centred column, like Refill's, each a small group of related switches
        sealed class SettingsCard
        {
            public CardPanel Panel;
            public SLabel Title;
            public readonly List<Control> Rows = new List<Control>();
            public readonly Dictionary<Control, SLabel> Captions = new Dictionary<Control, SLabel>(), Briefs = new Dictionary<Control, SLabel>();
        }
        readonly List<SettingsCard> settingsCards = new List<SettingsCard>();
        internal IReadOnlyList<Control> SettingsCardsForTest => settingsCards.Select(c => (Control)c.Panel).ToList();
        Segmented zoomPick;

        void BuildSettings()
        {
            var p = NewPage("Settings", "Everything here takes effect right away.");
            settingsScroll = new SmoothScrollHost(s, S(560))
            {
                Location = new Point(0, S(62)),
                Size = new Size(p.Width, p.Height - S(62)),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };
            p.Controls.Add(settingsScroll);
            var body = settingsScroll.Body;
            var st = app.S;

            SettingsCard Card(string title)
            {
                var c = new SettingsCard { Panel = new CardPanel(s) };
                c.Title = new SLabel { Text = title, Font = fH2, ForeColor = Theme.Text, BackColor = Theme.Card, AutoSize = false, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };
                c.Panel.Controls.Add(c.Title);
                body.Controls.Add(c.Panel);
                settingsCards.Add(c);
                return c;
            }
            void Toggle(SettingsCard c, string text, string brief, Func<bool> get, Action<bool> set, string more = null)
            {
                var t = new Toggle(text, s) { Hint = brief, BackColor = Theme.Card };
                if (more != null) tip.SetToolTip(t, more);
                t.On = get();
                t.Changed += () => { set(t.On); app.SettingsChanged(); BindDevice(); };
                settingToggles.Add(Tuple.Create(t, get));
                c.Panel.Controls.Add(t);
                c.Rows.Add(t);
            }
            void Captioned(SettingsCard c, string caption, Control ctl, string brief = null)
            {
                var l = new SLabel { Text = caption, Font = fBody, ForeColor = Theme.Text, BackColor = Theme.Card, AutoSize = false, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };
                ctl.BackColor = Theme.Card;
                c.Panel.Controls.Add(l);
                c.Panel.Controls.Add(ctl);
                c.Captions[ctl] = l;
                if (brief != null) c.Panel.Controls.Add(c.Briefs[ctl] = new SLabel { Text = brief, Font = fSmall, ForeColor = Theme.Sub, BackColor = Theme.Card, AutoSize = false, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft });
                c.Rows.Add(ctl);
            }

            var look = Card("Look");
            themePick = new ThemePicker(s) { BackColor = Theme.Card };
            themePick.Picked += m => BeginInvoke((Action)(() => app.SetTheme(m)));
            look.Panel.Controls.Add(themePick);
            look.Rows.Add(themePick);
            var sw = new SwatchRow(s);
            Theme.TryHex(app.S.Accent, out var cur);
            sw.Value = app.S.Accent.Length == 0 ? Theme.DefaultAccent : cur;
            sw.Picked += c => { app.SetAccent(c); RefreshAll(this); };
            Captioned(look, "Accent colour", sw);
            zoomPick = new Segmented(s, "Small", "Normal", "Large", "Larger");
            zoomPick.Index = Math.Max(0, Array.IndexOf(Theme.ZoomSteps, st.Zoom));
            zoomPick.Picked += i => BeginInvoke((Action)(() => app.SetZoom(Theme.ZoomSteps[i])));
            Captioned(look, "Size", zoomPick, "Also Ctrl + / -");
            Toggle(look, "Smooth UI", "Animations and smooth scrolling", () => st.SmoothUi, v => { st.SmoothUi = v; Motion.SetSmoothUi(v); }, "Smooth animations and scrolling. Turn off for lower CPU use.");

            // the same choices as Refill's Appearance page, live in both windows
            var glass = Card("Glass");
            void GlassSwitch(string text, string brief, Func<bool> get, Action<bool> set)
            {
                var t = new Toggle(text, s) { Hint = brief, BackColor = Theme.Card, On = get() };
                t.Changed += () => { set(t.On); app.GlassChanged(); };
                settingToggles.Add(Tuple.Create(t, get));
                glass.Panel.Controls.Add(t);
                glass.Rows.Add(t);
            }
            GlassSwitch("Liquid glass", "Off: the same look in solid colours", () => st.LiquidGlass, v => st.LiquidGlass = v);
            clarity = new CapSlider(s) { Bare = true, Min = 0, Value = st.GlassClarity / 100f, Size = new Size(S(240), S(34)) };
            clarity.Changed += done => { st.GlassClarity = (int)Math.Round(clarity.Value * 100); app.GlassChanged(); };
            Captioned(glass, "Glass clarity", clarity, "Left: milky. Right: clear.");
            motionPick = new Segmented(s, "Lively", "Calm") { Index = st.GlassCalm ? 1 : 0 };
            motionPick.Picked += i => { st.GlassCalm = i == 1; app.GlassChanged(); };
            Captioned(glass, "Motion", motionPick, "Lively springs into place, Calm slides");
            lightPick = new Segmented(s, "Clear lens", "Accent light") { Index = Math.Max(0, Array.IndexOf(Lights, st.GlassLight)) };
            lightPick.Picked += i => { st.GlassLight = Lights[i]; app.GlassChanged(); };
            Captioned(glass, "Under the mouse", lightPick, "What follows the mouse over buttons and rows");
            GlassSwitch("Accent colour on the glass", "Off: buttons, switches and sliders are off-white", () => st.GlassAccent, v => st.GlassAccent = v);
            GlassSwitch("Reduce transparency", "Frosts the glass so words are easier to read", () => st.GlassReduce, v => st.GlassReduce = v);

            var vol = Card("Volume");
            Toggle(vol, "Remember each device's volume", "It comes back when the device does", () => st.VolumeMemory, v => st.VolumeMemory = v, "When a device reconnects, it gets its last volume back.");
            Toggle(vol, "Remember app volumes", "Apps start where you left them", () => st.AppMemory, v => st.AppMemory = v, "Apps start at the volume you last set for them in Echoa.");
            Toggle(vol, "Volume limits", "Set per output on the Outputs page", () => st.CapsOn, v => st.CapsOn = v, "Per output on the Outputs page. Echoa keeps an output at or below its limit.");
            Toggle(vol, "Gentle ramp-up when switching to headphones", "Starts low, then eases up", () => st.RampOn, v => st.RampOn = v, "Starts low and eases up to the volume over about a second.");

            var dev = Card("Devices");
            Toggle(dev, "Auto-switch rules", "Switch on connect and on disconnect", () => st.RulesOn, v => st.RulesOn = v, "Set per output on the Outputs page: switch on connect, fall back on disconnect.");
            Toggle(dev, "Stop marked devices taking over", "For outputs set to \"Don't switch\"", () => st.BlockSteal, v => st.BlockSteal = v, "Outputs set to \"Don't switch\" can't become the output just by connecting.");

            var fly = Card("Flyout");
            Toggle(fly, "Simple flyout: only the main output", "Just the main output and its apps", () => st.SimpleFlyout, v => st.SimpleFlyout = v, "Hides the other outputs so there's nothing to switch. The \"Other outputs\" line in the flyout flips this too.");
            Toggle(fly, "Show \"Now playing\" in the flyout", "The song and media buttons on top", () => st.NowPlaying, v => st.NowPlaying = v);
            Toggle(fly, "Shazam button in the flyout", "Names the song your PC is playing", () => st.ShazamButton, v => st.ShazamButton = v, "Games, videos and streams too. It listens only when you click it, and asks Shazam over the internet.");
            Toggle(fly, "Show headphone battery from Juice", "Needs Juice running", () => st.JuiceBattery, v => st.JuiceBattery = v, "A small percentage next to your headphones in the flyout. Only reads the file Juice writes.");
            Toggle(fly, "Mic controls in the flyout", "Mute, pick and test at the bottom", () => st.MicFooter, v => st.MicFooter = v, "Replaces the logo at the bottom of the flyout: mute button, mic picker (click the name) and a mic test.");
            Toggle(fly, "Scroll on the tray icon changes volume", "Point at the ring and scroll", () => st.ScrollTray, v => st.ScrollTray = v);
            Toggle(fly, "Middle-click the tray icon mutes", "Mutes or unmutes the current output", () => st.MiddleMute, v => st.MiddleMute = v);

            var keys = Card("Song shortcut");
            songKeySet = new FlatBtn(KeyLabel(), s) { BackColor = Theme.Card, Size = new Size(S(200), S(34)) };
            songKeyClear = new FlatBtn("Clear", s) { BackColor = Theme.Card, Size = new Size(S(80), S(34)) };
            songKeySet.Click += (o, e) => Record(true);
            songKeySet.LostFocus += (o, e) => Record(false);
            songKeyClear.Click += (o, e) => { app.SetSongKey(""); Record(false); };
            tip.SetToolTip(songKeySet, "Finds the song without opening anything. Off until you set it.");
            keys.Panel.Controls.Add(songKeySet);
            keys.Panel.Controls.Add(songKeyClear);
            keys.Rows.Add(songKeySet);

            var gen = Card("General");
            Toggle(gen, "Start Echoa with Windows", "It waits by the clock", () => Settings.StartWithWindows, v => Settings.StartWithWindows = v);
            var folder = new FlatBtn("Open data folder", s) { BackColor = Theme.Card };
            folder.Click += (o, e) => { try { Process.Start("explorer.exe", "\"" + Settings.Dir + "\""); } catch { } };
            gen.Panel.Controls.Add(folder);
            gen.Rows.Add(folder);

            body.Resize += (o, e) => LayoutSettings();
            LayoutSettings();
            settingsScroll.HookWheelTree(p);
        }

        static readonly string[] Lights = { "lens", "accent" };
        CapSlider clarity;
        Segmented motionPick, lightPick;
        FlatBtn songKeySet, songKeyClear;
        bool recording;
        string KeyLabel() => app.S.SongKey.Length > 0 ? app.S.SongKey.Replace("+", " + ") : "Set a shortcut";

        void Record(bool on)
        {
            if (on) songKeySet.Focus();      // a click alone doesn't, and only losing the focus ends it
            recording = on;
            songKeySet.Text = on ? "Press the keys…" : KeyLabel();
            songKeySet.Invalidate();
        }

        // the shortcut that is set already comes as itself, not as keys: pressed while a new one is asked for, it stays
        internal bool TakesSongKey() { if (!recording) return false; Record(false); return true; }

        internal void RecordKey(Keys data, bool win)
        {
            if ((data & Keys.KeyCode) == Keys.Escape) { Record(false); return; }
            string text = SongKey.Text(data, win);
            if (text == null) return;       // still waiting for a full combination
            bool ok = app.SetSongKey(text);
            Record(false);
            if (!ok) { songKeySet.Text = "Taken by another program"; songKeySet.Invalidate(); }
        }

        // the cards of the Settings page, one under the other and as wide as every page; each fits its rows
        void LayoutSettings()
        {
            if (settingsScroll == null || settingsCards.Count == 0) return;
            var body = settingsScroll.Body;
            int colW = Math.Max(S(320), body.Width - S(PageGap)), y = 0;
            int pad = S(20), gap = S(14), inner = colW - pad * 2;
            foreach (var c in settingsCards)
            {
                int cy = S(14);
                c.Title.SetBounds(pad, cy, inner, S(26));
                cy += S(26) + S(8);
                foreach (var r in c.Rows)
                {
                    if (r is ThemePicker tp)
                    {
                        tp.SetBounds(pad, cy, inner, S(116));
                        cy += S(116) + S(14);
                    }
                    else if (r is Toggle t)
                    {
                        int h = t.HeightFor(inner);
                        t.SetBounds(pad, cy, inner, h);
                        cy += h + S(12);
                    }
                    else if (c.Captions.TryGetValue(r, out var cap))
                    {
                        // the words on the left, what they are about at the card's right inset
                        bool two = c.Briefs.TryGetValue(r, out var brief);
                        int h = two ? S(44) : S(36), w = Math.Min(r.Width, inner - S(110)), left = inner - w - S(12);
                        cap.SetBounds(pad, two ? cy : cy + (h - S(24)) / 2, left, S(24));
                        brief?.SetBounds(pad, cy + S(24), left, S(18));
                        r.SetBounds(pad + inner - w, cy + (h - r.Height) / 2, w, r.Height);
                        cy += h + S(12);
                    }
                    else
                    {
                        r.SetBounds(pad, cy + S(2), Math.Max(r.Width, S(150)), r.Height);
                        cy += r.Height + S(12);
                    }
                }
                if (c.Rows.Contains(songKeySet)) songKeyClear.Location = new Point(songKeySet.Right + S(8), songKeySet.Top);
                cy += S(6);
                c.Panel.SetBounds(0, y, colW, cy);
                y += cy + gap;
            }
            settingsScroll.SetContentHeight(y + S(8));
        }
        internal const int PageGap = 8;     // what every page keeps free at its right edge, for a scroll bar

        protected override void OnResize(EventArgs e)
        {
            FinishPageTransition();
            base.OnResize(e);
            if (navTimer != null && !navTimer.Enabled) LayoutAllPages();
            Invalidate();
        }

        void LayoutAllPages(int navW = -1)
        {
            if (WindowState == FormWindowState.Minimized || ClientSize.Width < S(300) || ClientSize.Height < S(200)) return;
            var c = ContentFor(navW < 0 ? NavW : navW);
            foreach (var p in pagePanels) if (p.Bounds != c) p.Bounds = c;
            if (pageTrans != null && pageTrans.Visible) pageTrans.Bounds = c;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            try { appsLookupCts?.Cancel(); appsLookupCts?.Dispose(); appsLookupCts = null; } catch { }
            ListenToSides(false);
            host?.Leave();
            try
            {
                FinishPageTransition();
                SetNavLease(false);
                Motion.StopForWindow(this);
                navTimer.Stop(); navTimer.Dispose();
                tip.Dispose();
                clearArm?.Dispose(); sizeGone?.Dispose();
                pageTrans?.Dispose();
                fBody.Dispose(); fSmall.Dispose(); fTitle.Dispose(); fNav.Dispose();
                fNavSemi.Dispose(); fH2.Dispose(); fLogo.Dispose(); fNavIcon.Dispose();
            }
            catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            bool max = WindowState == FormWindowState.Maximized || (WindowState == FormWindowState.Minimized && Native.RestoresMaximized(Handle));
            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            app.MainBounds = max ? new Rectangle(b.Location, new Size(-b.Width, -b.Height)) : b;
        }

        // ------------------------------------------------------------ a screen with another scale
        int madeFor;
        int wantDpi;
        bool moving;
        Rectangle suggested;
        internal string PageName => page < 0 ? null : pages[page];
        internal string DeviceShown => boundDev;

        protected override void WndProc(ref Message m)
        {
            if (CapMessage(ref m)) return;
            const int WM_ENTERSIZEMOVE = 0x231, WM_EXITSIZEMOVE = 0x232;
            if (m.Msg == Dpi.WM_DPICHANGED)
            {
                wantDpi = (int)((long)m.WParam & 0xFFFF);
                suggested = ((Native.RECT)System.Runtime.InteropServices.Marshal.PtrToStructure(m.LParam, typeof(Native.RECT))).ToRect();
                m.Result = IntPtr.Zero;
                if (!moving) TakeScreen();
                return;
            }
            if (m.Msg == WM_ENTERSIZEMOVE) moving = true;
            base.WndProc(ref m);
            if (m.Msg == WM_EXITSIZEMOVE)
            {
                moving = false;
                if (wantDpi != 0) { suggested.Location = Location; TakeScreen(); }   // dropped there: only now, not in the middle of the drag
            }
        }

        void TakeScreen()
        {
            int dpi = wantDpi; wantDpi = 0;
            if (dpi == madeFor || dpi < 48 || !IsHandleCreated) return;
            var to = suggested;
            BeginInvoke((Action)(() => { if (!IsDisposed && Visible) app.MainMovedTo(dpi, to); }));
        }

        public void RestoreIfMinimized()
        {
            if (WindowState == FormWindowState.Minimized) Native.ShowWindow(Handle, Native.SW_RESTORE);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            FitScreen();
            var r = app.MainBounds;
            if (r.IsEmpty) { host.Expect(); return; }
            bool max = r.Width < 0;
            r = new Rectangle(r.X, r.Y, Math.Abs(r.Width), Math.Abs(r.Height));
            if (Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(new Rectangle(r.X, r.Y, Math.Min(r.Width, 200), 60))))
            {
                StartPosition = FormStartPosition.Manual;
                Bounds = r;
            }
            if (max) WindowState = FormWindowState.Maximized;
            host.Expect();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ListenToSides(true);
            host.Take();
        }

        // ------------------------------------------------------------ live updates
        public void ModelChanged()
        {
            mix.Refit();
            FillDevices();
            if (!dName.Box.Focused && !(dFallback.DroppedDown)) BindDevice();
            FillApps();
        }

        public void ValuesChanged() => mix.Invalidate();

        // ------------------------------------------------------------ nav (Tonic's 168 -> 52 sidebar + spring-gliding active pill)
        float ExpandFrac => ExpandedNavW == CollapsedNavW
            ? 1f
            : Math.Max(0f, Math.Min(1f, (NavW - CollapsedNavW) / (float)(ExpandedNavW - CollapsedNavW)));

        int PillPad => (int)Math.Round(S(8) + S(4) * ExpandFrac);

        Rectangle LogoRect() => new Rectangle(PillPad, CapH + S(8), NavW - PillPad * 2, S(36));

        Rectangle NavRect(int i) => new Rectangle(PillPad, CapH + S(66) + i * S(40), NavW - PillPad * 2, S(34));

        Rectangle NavStrip(int extra) => new Rectangle(0, 0, NavW + extra, ClientSize.Height);

        Bitmap CapturePanel(Panel p)
        {
            if (p.Width <= 0 || p.Height <= 0) return null;
            var bmp = new Bitmap(p.Width, p.Height);
            try { p.DrawToBitmap(bmp, new Rectangle(0, 0, p.Width, p.Height)); return bmp; }
            catch { bmp.Dispose(); return null; }
        }

        void FinishPageTransition()
        {
            if (pageTrans == null || !pageTrans.Visible) return;
            pageTrans.StopClean();
            for (int k = 0; k < pagePanels.Count; k++) pagePanels[k].Visible = k == page;
        }

        void ShowPage(int i, bool animate = true)
        {
            if (i < 0 || i >= pagePanels.Count) return;
            int prev = page;
            if (!going) Remember();
            Went(i);
            if (pages[i] == "Apps") { FillApps(); StartAppsLookup(); }
            if (pages[i] == "Shazams") FillShazams();
            if (pages[i] == "Settings") foreach (var t in settingToggles) t.Item1.On = t.Item2();

            bool staged = host?.Up == true;
            if (staged && animate && prev >= 0 && prev != i) { Glaze.StartFrom(this, "rise", 34 * s); Glaze.StartFrom(this, "in", 0); }
            bool canSlide = !staged && animate && prev >= 0 && prev != i && Visible && IsHandleCreated
                && WindowState != FormWindowState.Minimized && Location.X > -5000 && Motion.Enabled && !navTimer.Enabled;

            FinishPageTransition();
            page = i;

            if (canSlide)
            {
                var contentRect = ContentFor(NavW);
                pagePanels[prev].Bounds = contentRect;
                pagePanels[i].Bounds = contentRect;
                Bitmap outBmp = CapturePanel(pagePanels[prev]);
                pagePanels[prev].Visible = false;
                pagePanels[i].Visible = true;
                Bitmap inBmp = CapturePanel(pagePanels[i]);
                if (outBmp != null && inBmp != null)
                {
                    pagePanels[i].Visible = false;
                    pageTrans.Bounds = contentRect;
                    pageTrans.Begin(outBmp, inBmp, i > prev ? 1 : -1);
                }
                else
                {
                    outBmp?.Dispose();
                    inBmp?.Dispose();
                    for (int k = 0; k < pagePanels.Count; k++) pagePanels[k].Visible = k == i;
                }
            }
            else
            {
                for (int k = 0; k < pagePanels.Count; k++) pagePanels[k].Visible = k == i;
            }
            Invalidate(NavStrip(S(4)));
        }

        public bool SidebarCollapsed => sidebarCollapsed;

        void ToggleSidebar()
        {
            FinishPageTransition();
            sidebarCollapsed = !sidebarCollapsed;
            app.S.SidebarCollapsed = sidebarCollapsed;
            app.SaveSoon();
            animFromW = NavW;
            animTargetW = sidebarCollapsed ? CollapsedNavW : ExpandedNavW;
            if (!Motion.Enabled || host?.Up == true)       // on the stage only what is seen glides
            {
                navTimer.Stop();
                SetNavLease(false);
                curNavW = animTargetW;
                LayoutAllPages();
                UpdateSidebarTooltip();
                Invalidate();
                return;
            }
            if (animTargetW > animFromW) LayoutAllPages(animTargetW);
            navClock.Restart();
            SetNavLease(true);
            if (!navTimer.Enabled) navTimer.Start();
            UpdateSidebarTooltip();
        }

        void StepSidebarAnim()
        {
            if (IsDisposed) { navTimer.Stop(); SetNavLease(false); return; }
            if (!Motion.Enabled)
            {
                curNavW = animTargetW;
                navTimer.Stop();
                SetNavLease(false);
                LayoutAllPages();
                Invalidate();
                return;
            }
            double elapsed = navClock.Elapsed.TotalMilliseconds;
            int prevW = NavW;
            curNavW = ComputeSidebarWidth(animFromW, animTargetW, elapsed, SidebarAnimMs);
            if (page >= 0 && page < pagePanels.Count && WindowState != FormWindowState.Minimized)
                pagePanels[page].Bounds = ContentFor(curNavW);
            Invalidate(new Rectangle(0, 0, Math.Max(prevW, curNavW) + S(4), ClientSize.Height));
            Update();
            if (elapsed >= SidebarAnimMs || curNavW == animTargetW)
            {
                curNavW = animTargetW;
                navTimer.Stop();
                SetNavLease(false);
                LayoutAllPages();
                Invalidate(new Rectangle(0, 0, Math.Max(prevW, curNavW) + S(4), ClientSize.Height));
            }
        }

        internal void SetSidebarForTest(bool collapsed)
        {
            navTimer.Stop();
            SetNavLease(false);
            sidebarCollapsed = collapsed;
            curNavW = animFromW = animTargetW = collapsed ? CollapsedNavW : ExpandedNavW;
            LayoutAllPages();
            Invalidate();
        }

        internal void ToggleSidebarForTest() => ToggleSidebar();
        internal void SetNavWidthForTest(int w) { navTimer.Stop(); SetNavLease(false); curNavW = w; }
        internal void StepSidebarForTest() => StepSidebarAnim();
        internal bool SidebarAnimating => navTimer.Enabled;
        internal int NavWidthForTest => NavW;
        internal int NavShadeWidth => NavW;
        internal Rectangle PageBoundsForTest(int i) => pagePanels[i].Bounds;

        void UpdateSidebarTooltip()
        {
            string key = capOver == BackArrow || capOver == ForwardArrow ? "cap:" + capOver : hoverLogo ? (sidebarCollapsed ? "logo:1" : "logo:0")
                : (hoverNav >= 0 && sidebarCollapsed) ? "nav:" + hoverNav
                : "";
            if (key == lastTipKey) return;
            lastTipKey = key;
            if (key.StartsWith("cap:"))
                tip.SetToolTip(this, capOver == BackArrow ? "Back (Alt+Left)" : "Forward (Alt+Right)");
            else if (hoverLogo)
                tip.SetToolTip(this, sidebarCollapsed ? "Expand sidebar" : "Collapse sidebar");
            else if (hoverNav >= 0 && hoverNav < pages.Length && sidebarCollapsed)
                tip.SetToolTip(this, labels[hoverNav]);
            else
                tip.SetToolTip(this, null);
            if (tipOver == this) EndGlassTip();
        }

        // ------------------------------------------------------------ tooltips on the glass
        readonly GlassTip tipSheet = new GlassTip();
        Control tipOver;
        string tipWords;
        Rectangle tipBy;            // what it belongs to, in the window

        void ShowGlassTip(Control c, string words)
        {
            if (string.IsNullOrEmpty(words)) return;
            EndGlassTip();
            tipOver = c; tipWords = words;
            var m = PointToClient(Cursor.Position);
            tipBy = c == this ? capOver > 0 ? CapBtn(capOver) : hoverLogo ? LogoRect() : hoverNav >= 0 ? NavRect(hoverNav) : new Rectangle(m, Size.Empty)
                : c is Label ? RectangleToClient(c.RectangleToScreen(c.ClientRectangle)) : new Rectangle(m.X - S(8), m.Y - S(8), S(16), S(24));
            c.MouseLeave += TipLeft; c.MouseDown += TipLeft; c.MouseWheel += TipLeft;
            host.Wake();
        }
        void TipLeft(object o, EventArgs e) => EndGlassTip();
        void EndGlassTip()
        {
            if (tipOver == null) return;
            tipOver.MouseLeave -= TipLeft; tipOver.MouseDown -= TipLeft; tipOver.MouseWheel -= TipLeft;
            tipOver = null;
            host?.Wake();
        }
        string TipWords()
        {
            // a list says something else for each row
            if (tipOver != null && (tipOver.IsDisposed || tip.GetToolTip(tipOver) != tipWords)) EndGlassTip();
            return tipOver == null ? null : tipWords;
        }

        // ------------------------------------------------------------ the glass
        GlassHost host;
        internal GlassHost HostForTest => host;
        public new void Invalidate() { if (host?.Up == true) host.Wake(); else base.Invalidate(); }
        public new void Invalidate(Rectangle r) { if (host?.Up == true) host.Wake(); else base.Invalidate(r); }
        protected override void OnInvalidated(InvalidateEventArgs e) { base.OnInvalidated(e); host?.Wake(); }
        // the page as OnPaint draws it: what the glass bends
        readonly StagePicture paper = new StagePicture();
        long paperIs;
        StagePicture PagePicture()
        {
            long now = Theme.CanvasKey(ClientSize);
            if (now != paperIs) { paper.Paint(ClientSize, g => Theme.DrawCanvas(g, ClientSize, ClientRectangle, Point.Empty)); paperIs = now; }
            return paper;
        }
        void Staged() { dName?.Hide(host.Taken); base.Invalidate(true); }

        void Compose(StageFrame f)
        {
            float nav = Glaze.S(this, "nav", NavW, 22, .8f), rise = Glaze.S(this, "rise", 0, 11, .82f), into = Motion.Clamp01(Glaze.S(this, "in", 1, 14, 1));
            int z = 5;
            if (page >= 0)
            {
                Glaze.To(4);
                var p = pagePanels[page];
                using (Glaze.At(p.Left + nav - NavW, p.Top + rise, into)) Walk(p, ref z, null);
            }
            Glaze.To(12);
            ComposeNav(nav);
            Glaze.To(16);
            ComposeCap();
            tipSheet.Compose(this, 30, TipWords(), tipBy, new RectangleF(S(6), S(6), ClientSize.Width - S(12), ClientSize.Height - S(12)), fSmall, s);
            sizeTip.Compose(sizeOwner, 32, sizeWords, new RectangleF(ClientSize.Width / 2f, CapH + S(14), 0, 0), ClientRectangle, fNavSemi, s);
        }

        void Walk(Control parent, ref int z, SmoothScrollHost within)
        {
            for (int i = parent.Controls.Count - 1; i >= 0; i--)
            {
                var c = parent.Controls[i];
                if (!c.Visible || c.Width < 2 || c.Height < 2) continue;
                if (within != null && parent == within.Body && within.Hides(c.Bounds)) continue;
                if (within != null && parent is CardPanel && within.Hides(new Rectangle(0, parent.Top + c.Top, 1, c.Height))) continue;
                using (Glaze.At(c.Left, c.Top))
                {
                    if (c is SmoothScrollHost sh) { using (Glaze.Held()) { Glaze.To(z++); int at = z; sh.Compose(() => Walk(sh.Body, ref at, sh)); } }
                    else if (c is CardPanel) { Glaze.Card(new RectangleF(0, 0, c.Width, c.Height), 18 * s); Walk(c, ref z, within); }
                    else if (c is DarkBox box) box.Compose();
                    else if (c is MixList || c is PickList || c is ItemList || c is ShazamList) { using (Glaze.Held()) { Glaze.To(z++); ((EchoaControl)c).Compose(); } }
                    else if (c is EchoaControl ec) ec.Compose();
                    else if (c is Label l) Say(l);
                }
            }
        }

        static void Say(Label l)
        {
            var a = l.TextAlign;
            bool mid = a == ContentAlignment.MiddleLeft || a == ContentAlignment.MiddleCenter || a == ContentAlignment.MiddleRight;
            var h = a == ContentAlignment.MiddleRight || a == ContentAlignment.TopRight ? TextFormatFlags.Right : a == ContentAlignment.MiddleCenter || a == ContentAlignment.TopCenter ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left;
            Glaze.Text(l.Text, l.Font, new Rectangle(0, 0, l.Width + (l.AutoSize ? 8 : 0), l.Height), l.Enabled ? l.ForeColor : Theme.Dim, h | TextFormatFlags.EndEllipsis | (mid ? TextFormatFlags.VerticalCenter : l.AutoSize || l.AutoEllipsis ? 0 : TextFormatFlags.WordBreak));
        }

        void ComposeNav(float nav)
        {
            float ef = (nav - CollapsedNavW) / Math.Max(1, ExpandedNavW - CollapsedNavW), words = Motion.Clamp01((ef - .25f) / .6f), pad = (8 + 4 * ef) * s;
            var sheet = new RectangleF(5 * s, CapH, nav - 7 * s, ClientSize.Height - CapH - 8 * s);
            Glaze.Panel(sheet, 20 * s);
            RectangleF At(Rectangle r) => new RectangleF(pad, r.Y, nav - pad * 2, r.Height);

            var lr = At(LogoRect());
            float press = Glaze.S(this, "lp", downLogo ? 1 : 0, 30, .4f, 0), hov = Glaze.S(this, "lh", hoverLogo ? 1 : 0, 19, .6f, 0), g28 = 28 * s;
            using (Glaze.Zoomed(lr, (1 + .02f * hov) * (1 - .08f * press)))
            {
                Theme.DrawGlyph(Glaze.Nowhere, new RectangleF(lr.X + (lr.Width - g28) / 2 * (1 - ef) + 4 * s * ef, lr.Y + (lr.Height - g28) / 2, g28, g28), Theme.GlyphColor, false);
                using (Glaze.At(-6 * s * (1 - words), 0, words)) Ux.Text(null, "Echoa", fLogo, new Rectangle((int)lr.X + S(38), (int)lr.Y, ExpandedNavW - S(54), (int)lr.Height), Theme.Text, Ux.L);
            }
            if (hoverLogo) Glaze.Hot(lr, 13 * s, downLogo);

            // the drop on the chosen page: it flows to the next one and is clear glass on the way
            int on = Math.Max(0, page);
            Glaze.Chosen(this, "ny", At(NavRect(on)), 13 * s, downNav == on);

            for (int i = 0; i < pages.Length; i++)
            {
                var r = At(NavRect(i));
                bool sel = i == on;
                float h = Glaze.S(this, "nh" + i, i == hoverNav ? 1 : 0, 18, 1, 0), sl = Glaze.S(this, "ns" + i, sel ? 1 : 0, 18, 1), i22 = 22 * s;
                var c = Theme.Mix(Theme.Mix(Theme.Sub, Theme.Text, Motion.Clamp01(h)), sel ? Theme.AccentText : Theme.Text, Motion.Clamp01(sl));
                float x = r.X + (r.Width - i22) / 2 * (1 - ef) + 10 * s * ef;
                if (navGlyphs[i] == null) Icons.Listen(Glaze.Nowhere, new RectangleF(x + 2 * s, r.Y + (r.Height - 18 * s) / 2, 18 * s, 18 * s), c);
                else Drawn.Glyph(Glaze.Nowhere, navGlyphs[i], fNavIcon, new Rectangle((int)Math.Round(x), (int)r.Y, S(22), (int)r.Height), c, Ux.C);
                using (Glaze.At(-6 * s * (1 - words) + 2 * s * h, 0, words)) Ux.Text(null, labels[i], fNav, new Rectangle((int)r.X + S(36), (int)r.Y, ExpandedNavW - S(60), (int)r.Height), sel ? Theme.Text : Theme.Mix(Theme.Sub, Theme.Text, Motion.Clamp01(h)), Ux.L);
            }
            Ux.Text(null, VersionText, fSmall, new Rectangle(0, ClientSize.Height - S(38), (int)nav, S(22)), Theme.Dim, Ux.C);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            // the page's gradient, then the side menu as a darker pane of glass over it, with a hairline between them
            Theme.DrawCanvas(g, ClientSize, e.ClipRectangle, Point.Empty);
            if (host?.Taken == true) return;
            DrawCap(g);
            g.FillRectangle(Surface.Brush(Theme.Glass(Theme.Nav)), 0, CapH, NavW, ClientSize.Height - CapH);
            if (!Theme.Hairline.IsEmpty)
            {
                g.SmoothingMode = SmoothingMode.None;
                g.FillRectangle(Surface.Brush(Theme.Glass(Theme.Hairline)), NavW - 1, CapH, 1, ClientSize.Height - CapH);
                g.SmoothingMode = SmoothingMode.AntiAlias;
            }

            float ef = ExpandFrac;
            var lr = LogoRect();
            float logoHov = Motion.Tween(this, "logoHov", hoverLogo ? 1f : 0f, 125f);
            float logoPr = Motion.Tween(this, "logoPr", downLogo ? 1f : 0f, 80f);
            if (logoHov > 0.02f || logoPr > 0.02f)
            {
                Color hc = Theme.Mix(Theme.NavHover, Theme.CardHover, logoPr);
                Theme.Fill(g, new RectangleF(lr.X, lr.Y + logoPr * 0.8f * s, lr.Width, lr.Height), Color.FromArgb((int)Math.Round(255 * Math.Max(logoHov, logoPr)), hc), S(7));
            }
            float glyphCollapsedX = lr.X + (lr.Width - S(28)) / 2f;
            float glyphExpandedX = lr.X + S(4);
            float glyphX = glyphCollapsedX + (glyphExpandedX - glyphCollapsedX) * ef;
            Theme.DrawGlyph(g, new RectangleF(glyphX, lr.Y + (lr.Height - S(28)) / 2f + logoPr * 0.7f * s, S(28), S(28)), Theme.GlyphColor, false);

            var labelClip = new Rectangle(0, 0, Math.Max(0, NavW - S(8)), ClientSize.Height);
            const TextFormatFlags clipFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping;

            if (ef > 0.08f)
            {
                var st = g.Save();
                g.SetClip(labelClip);
                Ux.Text(g, "Echoa", fLogo, new Rectangle(lr.X + S(38), lr.Y, ExpandedNavW - S(54), lr.Height), Theme.Text, clipFlags);
                g.Restore(st);
            }

            // Hover tint on inactive nav items
            for (int i = 0; i < pages.Length; i++)
            {
                if (i == page) continue;
                float nh = Motion.Tween(this, "nh" + i, i == hoverNav ? 1f : 0f, 120f);
                if (nh > 0.02f)
                    Theme.Fill(g, NavRect(i), Color.FromArgb((int)Math.Round(255 * nh), Theme.NavHover), S(7));
            }

            // Single spring-gliding active sidebar pill + left luminous accent bar
            int activeIdx = Math.Max(0, page);
            var activeTarget = NavRect(activeIdx);
            float pillY = Motion.Spring(this, "navPillY", activeTarget.Y, 34f);
            float activePress = Motion.Tween(this, "navPr", downNav == activeIdx ? 1f : 0f, 80f);
            var pillR = new RectangleF(activeTarget.X, pillY + activePress * 0.6f * s, activeTarget.Width, activeTarget.Height);
            Surface.DrawCard(g, pillR, Theme.Card, S(7), s, 1.0f, shadow: Theme.IsLight);
            var accentBar = new RectangleF(pillR.X + S(2), pillR.Y + S(8), S(3), pillR.Height - S(16));
            Theme.Halo(g, accentBar, S(1.5f), Theme.Accent, S(4), 80);   // a soft accent light round the bar
            Surface.DrawAccentFill(g, accentBar, Theme.Accent, S(1.5f), s);

            // Icons + labels on top of gliding pill
            for (int i = 0; i < pages.Length; i++)
            {
                var r = NavRect(i);
                bool sel = i == activeIdx;
                float pr = downNav == i ? 0.7f * s : 0f;
                float iconCollapsedX = r.X + (r.Width - S(22)) / 2f;
                float iconExpandedX = r.X + S(10);
                int iconX = (int)Math.Round(iconCollapsedX + (iconExpandedX - iconCollapsedX) * ef);
                var ir = new Rectangle(iconX, r.Y + (int)Math.Round(pr), S(22), r.Height);
                Color iconCol = sel ? Theme.AccentText : i == hoverNav ? Theme.Text : Theme.Sub;
                if (navGlyphs[i] == null) Icons.Listen(g, new RectangleF(ir.X + S(2), ir.Y + (ir.Height - S(18)) / 2f, S(18), S(18)), iconCol);
                else Drawn.Glyph(g, navGlyphs[i], fNavIcon, ir, iconCol, Ux.C);

                if (ef > 0.08f)
                {
                    var st = g.Save();
                    g.SetClip(labelClip);
                    Ux.Text(g, labels[i], sel ? fNavSemi : fNav, new Rectangle(r.X + S(36), r.Y + (int)Math.Round(pr), ExpandedNavW - S(60), r.Height), sel || i == hoverNav ? Theme.Text : Theme.Sub, clipFlags);
                    g.Restore(st);
                }
            }

            Ux.Text(g, VersionText, fSmall, new Rectangle(0, ClientSize.Height - S(34), NavW, S(22)), Theme.Dim, Ux.C);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int arrow = CapAt(e.Location);
            arrow = arrow == BackArrow || arrow == ForwardArrow ? arrow : 0;
            if (arrow != capOver) { CapHover(arrow); UpdateSidebarTooltip(); }
            bool hl = LogoRect().Contains(e.Location);
            int h = -1;
            if (!hl)
                for (int i = 0; i < pages.Length; i++) if (NavRect(i).Contains(e.Location)) { h = i; break; }
            if (hl != hoverLogo || h != hoverNav)
            {
                hoverLogo = hl;
                hoverNav = h;
                Cursor = (hoverLogo || hoverNav >= 0) ? Cursors.Hand : Cursors.Default;
                UpdateSidebarTooltip();
                Invalidate(NavStrip(S(4)));
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (capOver == BackArrow || capOver == ForwardArrow) { CapHover(0); UpdateSidebarTooltip(); }
            if (hoverLogo || downLogo || hoverNav >= 0 || downNav >= 0)
            {
                hoverLogo = downLogo = false;
                hoverNav = downNav = -1;
                Cursor = Cursors.Default;
                UpdateSidebarTooltip();
                Invalidate(NavStrip(S(4)));
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int arrow = CapAt(e.Location);
            if (arrow > 0) { if (!Menus.JustClosed) { capDown = arrow; CapDirty(); } return; }      // that click only closed a menu
            if (LogoRect().Contains(e.Location))
            {
                downLogo = true;
                Invalidate(LogoRect());
                return;
            }
            for (int i = 0; i < pages.Length; i++)
            {
                if (NavRect(i).Contains(e.Location))
                {
                    downNav = i;
                    ShowPage(i);
                    return;
                }
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (capDown > 0)
            {
                int arrow = capDown; capDown = 0; CapDirty();
                if (e.Button == MouseButtons.Left && CapAt(e.Location) == arrow) Browse(arrow == BackArrow ? -1 : 1);
                return;
            }
            if (downNav >= 0) { downNav = -1; Invalidate(NavStrip(S(4))); }
            if (!downLogo) return;
            downLogo = false;
            if (e.Button == MouseButtons.Left && LogoRect().Contains(e.Location))
                ToggleSidebar();
            else
                Invalidate(LogoRect());
        }

        public void SyncSettings()
        {
            foreach (var t in settingToggles) t.Item1.On = t.Item2();
            if (clarity == null) return;
            clarity.Value = app.S.GlassClarity / 100f; motionPick.Index = app.S.GlassCalm ? 1 : 0; lightPick.Index = Math.Max(0, Array.IndexOf(Lights, app.S.GlassLight));
        }

        static void RefreshAll(Control c) { c.Invalidate(); foreach (Control k in c.Controls) RefreshAll(k); }

        ThemePicker themePick;

        public void ApplyTheme(Palette from, Color accentBefore)
        {
            FinishPageTransition();
            if (themePick != null) themePick.Mode = Theme.Mode;
            if (from != Theme.P || accentBefore.ToArgb() != Theme.AccentText.ToArgb()) Recolour(this, from, accentBefore);
            if (IsHandleCreated) Theme.ApplyTitleBar(Handle);
            Ux.Retheme();
            RefreshAll(this);
        }

        static void Recolour(Control root, Palette from, Color accentBefore)
        {
            var all = new List<Tuple<Control, Color, Color>>();
            void Walk(Control c) { all.Add(Tuple.Create(c, c.BackColor, c.ForeColor)); foreach (Control k in c.Controls) Walk(k); }
            Walk(root);
            foreach (var t in all)
            {
                t.Item1.BackColor = Theme.Remap(t.Item2, from, accentBefore);
                t.Item1.ForeColor = Theme.Remap(t.Item3, from, accentBefore);
            }
        }

        public void ShowPageForTest(int i) => ShowPage(i, animate: false);
    }
}
