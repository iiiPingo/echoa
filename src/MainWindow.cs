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
        void UnhideApp(string exe);
        void SettingsChanged();
        void SetAccent(Color c);
        void SetTheme(ThemeMode m);
        void SetZoom(int percent);           // the Size picker in Settings (2.0): rebuilds the windows at the new size
        void SaveSoon();                     // settings changed outside the toggles (sidebar state)
        List<ShazamFind> Shazams { get; }    // songs found, oldest first
        void ForgetShazam(ShazamFind f);
        void ClearShazams();
        void OpenLink(string url);
        Rectangle MainBounds { get; set; }   // remembered window position/size (empty = centred default)
    }

    // Microphones as rows: click a row to make it the default, mute button, volume slider.
    class MixList : EchoaControl
    {
        readonly IMainHost app;
        readonly Font fName, fSmall, fNum, fIcon, fIconSmall;
        readonly WheelSteps wheel = new WheelSteps();
        readonly SmoothScroller sc;
        string hover, pressKey, dragId;
        bool mouseDownHeld;
        RectangleF dragTrack;
        int dragX;
        int RowH => S(64);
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
                int room = r.Width - S(160);
                if (!Ux.Cut(rows[i].Name, fName, room)) return null;
                return new Rectangle(r.X + S(56), r.Y + S(7), room, S(24)).Contains(p) ? rows[i].Name : null;
            }
            return null;
        }

        public MixList(IMainHost a, float scale) : base(scale)
        {
            app = a;
            fName = Theme.UiSemi(10f);
            fSmall = Theme.Ui(8.5f);
            fNum = Theme.Ui(9f);
            fIcon = Theme.IconOf(13f);
            fIconSmall = Theme.IconOf(11f);
            sc = new SmoothScroller(this, () => ContentH - Height);
        }

        List<DevSnap> Rows => app.Snap.Inputs;
        int ContentH => Math.Max(0, Rows.Count * (RowH + S(4)) - S(4));
        bool Overflow => ContentH > Height;
        Rectangle Row(int i) => new Rectangle(0, i * (RowH + S(4)) - sc.Value, Width - (Overflow ? S(8) : S(2)), RowH);
        public void Refit() { sc.Fit(); Invalidate(); }
        Rectangle Mute(Rectangle r) => new Rectangle(r.X + S(26), r.Y + S(33), S(24), S(24));
        Rectangle Zone(Rectangle r) => Rectangle.FromLTRB(r.X + S(56), r.Y + S(33), r.Right - S(42), r.Y + S(57));
        RectangleF Track(Rectangle z) => new RectangleF(z.X + S(10), z.Y + z.Height / 2f - S(2), Math.Max(1, z.Width - S(20)), S(4));

        protected override void OnPaint(PaintEventArgs e)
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
            for (int i = 0; i < rows.Count; i++)
            {
                var d = rows[i];
                var r = Row(i);
                if (r.Bottom < 0 || r.Top > Height) continue;
                bool def = d.Id == app.Snap.DefaultInputId;
                bool hov = hover != null && hover.StartsWith(d.Id + "#");
                float rowHov = Motion.Tween(this, "rh:" + d.Id, hov ? 1f : 0f, 130f);
                Color rowFill = def ? Theme.Card : Theme.Mix(Theme.RowIdle, Theme.CardSoft, rowHov);
                Surface.DrawCard(g, r, rowFill, S(8), s, def ? 1.0f : 0.65f + 0.25f * rowHov);

                var dc = new PointF(r.X + S(14), r.Y + S(19));
                if (def) Theme.Disc(g, dc, S(4), Theme.Accent);
                else g.DrawEllipse(Surface.PenOf(hov ? Theme.Sub : Theme.Dim, Math.Max(1, s)), dc.X - S(4), dc.Y - S(4), S(8), S(8));
                Drawn.Glyph(g, Theme.GMic, fIcon, new Rectangle(r.X + S(26), r.Y + S(7), S(24), S(24)), def ? Theme.Text : Theme.Sub, Ux.C);
                int nx = r.X + S(56);
                int nw = Math.Min(r.Width - S(160), TextRenderer.MeasureText(g, d.Name, fName, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width + S(2));
                Ux.Text(g, d.Name, fName, new Rectangle(nx, r.Y + S(7), nw, S(24)), Theme.Text, Ux.L);
                string sub = (d.Sub ?? "") + (def ? (string.IsNullOrEmpty(d.Sub) ? "" : " · ") + "default" : "");
                if (sub.Length > 0) Ux.Text(g, sub, fSmall, Rectangle.FromLTRB(nx + nw + S(6), r.Y + S(8), r.Right - S(12), r.Y + S(31)), Theme.Dim, Ux.L);

                var mr = Mute(r);
                bool mh = hover == d.Id + "#mute";
                bool mp = mouseDownHeld && mh && pressKey == d.Id + "#mute";
                float mHov = Motion.Tween(this, "mh:" + d.Id, mh ? 1f : 0f, 130f);
                float mPr = Motion.Tween(this, "mp:" + d.Id, mp ? 1f : 0f, 80f);
                if (mHov > 0.02f) Theme.Fill(g, new RectangleF(mr.X, mr.Y + mPr * 0.8f * s, mr.Width, mr.Height), Color.FromArgb((int)Math.Round(255 * mHov), Theme.CardHover), S(6));
                var muteTxtR = new Rectangle(mr.X, mr.Y + (int)Math.Round(mPr * 0.8f * s), mr.Width, mr.Height);
                Drawn.Glyph(g, d.Muted ? Theme.GMute : Theme.GMic, fIconSmall, muteTxtR, d.Muted ? Theme.AccentText : Theme.Mix(Theme.Sub, Theme.Text, mHov), Ux.C);

                var z = Zone(r);
                bool slHot = hover == d.Id + "#slider" || dragId == d.Id;
                bool slPress = dragId == d.Id;
                float sHov = Motion.Spring(this, "sh:" + d.Id, slHot ? 1f : 0f, 34f);
                float sPr = Motion.Tween(this, "sp:" + d.Id, slPress ? 1f : 0f, 80f);
                float sMute = Motion.Tween(this, "sm:" + d.Id, d.Muted ? 1f : 0f, 130f);
                Surface.DrawVolumeSlider(g, Track(z), d.Vol, true, sHov, sPr, sMute, s);

                Ux.Text(g, ((int)Math.Round(d.Vol * 100)).ToString(), fNum, Rectangle.FromLTRB(r.Right - S(42), z.Y, r.Right - S(10), z.Bottom), d.Muted ? Theme.Dim : Theme.Sub, Ux.R);
            }
            if (Overflow)
                Surface.DrawScrollbar(g, Width - S(4), S(2), Height - S(4), ContentH, Height, sc.Value, sc.Alpha, s);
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
            float v = (float)Math.Round(Math.Max(0, Math.Min(1, (mx - dragTrack.X) / dragTrack.Width)) * 100) / 100f;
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
    class PickList : EchoaControl
    {
        public class Item { public string Id, Title, Sub, Glyph; public bool Connected; }
        List<Item> items = new List<Item>();
        public string Selected;
        public event Action SelectedChanged;
        int hover = -1;
        readonly SmoothScroller sc;
        int scroll => sc.Value;
        readonly Font fName, fNameSemi, fSmall, fIcon;
        int RowH => S(52);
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
            sc = new SmoothScroller(this, () => Math.Max(0, items.Count * RowH - Height));
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.Selectable, true);
        }

        public void SetItems(List<Item> list)
        {
            items = list;
            if (Selected == null || !items.Any(i => i.Id == Selected)) { Selected = items.FirstOrDefault()?.Id; SelectedChanged?.Invoke(); }
            sc.Fit();
            Invalidate();
        }

        Rectangle RowRect(int i) => new Rectangle(0, i * RowH - scroll, Width - S(8), RowH - S(4));

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.Back(g, this);

            int selIndex = items.FindIndex(x => x.Id == Selected);
            for (int i = 0; i < items.Count; i++)
            {
                if (i == selIndex) continue;
                var r = RowRect(i);
                if (r.Bottom < 0 || r.Top > Height) continue;
                float hv = Motion.Tween(this, "ph" + i, i == hover ? 1f : 0f, 120f);
                if (hv > 0.02f)
                    Theme.Fill(g, r, Color.FromArgb((int)Math.Round(255 * hv), Theme.CardSoft), S(8));
            }

            if (selIndex >= 0)
            {
                var sr = RowRect(selIndex);
                float glideY = Motion.Spring(this, "selY", sr.Y, 34f);
                var pill = new RectangleF(sr.X, glideY, sr.Width, sr.Height);
                Surface.DrawCard(g, pill, Theme.Card, S(8), s, 1.0f);
                var bar = new RectangleF(pill.X + S(1), pill.Y + S(13), S(3), pill.Height - S(26));
                Theme.Halo(g, bar, S(1.5f), Theme.Accent, S(4), 70);
                Surface.DrawAccentFill(g, bar, Theme.Accent, S(1.5f), s);
            }

            for (int i = 0; i < items.Count; i++)
            {
                var r = RowRect(i);
                if (r.Bottom < 0 || r.Top > Height) continue;
                var it = items[i];
                bool sel = i == selIndex;
                Color c = it.Connected ? (sel ? Theme.AccentText : Theme.Sub) : Theme.Dim;
                Drawn.Glyph(g, it.Glyph, fIcon, new Rectangle(r.X + S(10), r.Y, S(26), r.Height), c, Ux.C);
                Ux.Text(g, it.Title, sel ? fNameSemi : fName, new Rectangle(r.X + S(44), r.Y + S(6), Math.Max(0, r.Width - S(50)), r.Height / 2 - S(2)), it.Connected ? Theme.Text : Theme.Sub, Ux.L);
                Ux.Text(g, it.Sub, fSmall, new Rectangle(r.X + S(44), r.Y + r.Height / 2, Math.Max(0, r.Width - S(50)), r.Height / 2 - S(6)), Theme.Dim, Ux.L);
            }

            Surface.DrawScrollbar(g, Width - S(4), S(2), Height - S(4), items.Count * RowH, Height, scroll, sc.Alpha, s);
        }

        int Hit(Point p) { for (int i = 0; i < items.Count; i++) if (RowRect(i).Contains(p)) return i; return -1; }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); sc.NotifyPointer(true); }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); sc.NotifyPointer(true); int h = Hit(e.Location); if (h != hover) { hover = h; Invalidate(); } SetTip(NameTipAt(e.Location)); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); sc.NotifyPointer(false); SetTip(null); hover = -1; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); int h = Hit(e.Location); if (h >= 0) Select(items[h].Id); }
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
    sealed class SmoothScrollHost : Control
    {
        public readonly Control Body;
        readonly SmoothScroller sc;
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
            if (m.Msg == 0x000F /* WM_PAINT */ && contentHeight > Height && IsHandleCreated)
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
    class MainWindow : Form
    {
        readonly IMainHost app;
        readonly float s;
        readonly string[] pages = { "Inputs", "Devices", "Apps", "Shazams", "Settings" };
        readonly string[] navGlyphs = { Theme.GMic, Theme.GSpeakers, Theme.GApp, null /* drawn: Icons.Listen */, Theme.GSettings };
        static readonly string[] hotkeyPages = { "Inputs", "Devices", "Apps", "Settings", "Shazams" };
        readonly List<Panel> pagePanels = new List<Panel>();
        readonly PageTransitionSurface pageTrans;
        readonly Font fBody, fSmall, fTitle, fNav, fNavSemi, fH2, fLogo, fNavIcon;
        int page = -1, hoverNav = -1, downNav = -1;

        // sidebar: Tonic's exact 168 px open -> 52 px folded geometry
        public const double SidebarAnimMs = 180;
        bool sidebarCollapsed, hoverLogo, downLogo, navLease;
        int curNavW, animFromW, animTargetW;
        readonly Timer navTimer;
        readonly Stopwatch navClock = new Stopwatch();
        readonly ToolTip tip;
        string lastTipKey = "";
        const TextFormatFlags TipFlags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        static readonly string VersionText = FormatVersion(typeof(MainWindow).Assembly.GetName().Version);
        internal static string FormatVersion(Version v) => v == null ? "" : "v" + v.Major + "." + v.Minor + "." + Math.Max(0, v.Build);

        // inputs
        MixList mix;
        // devices
        PickList pick;
        Label dTitle, dWin, capHint;
        DarkBox dName;
        Toggle dShow, dAuto, dSteal;
        DarkCombo dFallback;
        CapSlider dCap;
        FlatBtn dTest, dDefault;
        bool binding;
        string boundDev;
        // apps
        ItemList remembered, hiddenApps;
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
        int H => S(640);
        Rectangle ContentFor(int navW) => new Rectangle(navW + S(28), S(22), Math.Max(S(200), ClientSize.Width - navW - S(52)), Math.Max(S(200), ClientSize.Height - S(44)));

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
            using (var g = CreateGraphics()) s = g.DpiX / 96f * Theme.Zoom;

            sidebarCollapsed = app.S.SidebarCollapsed;
            curNavW = animFromW = animTargetW = sidebarCollapsed ? CollapsedNavW : ExpandedNavW;
            navTimer = new Timer { Interval = 8 };
            navTimer.Tick += (o, e) => { try { StepSidebarAnim(); } catch (Exception ex) { navTimer.Stop(); SetNavLease(false); Log.Crash(ex); } };
            ClientSize = new Size(W, H);
            fBody = Theme.Ui(10f);
            fSmall = Theme.Ui(9f);
            fTitle = Theme.UiTitle(15f);
            fH2 = Theme.UiSemi(10.5f);
            fNav = Theme.Ui(10f);
            fNavSemi = Theme.UiSemi(10f);
            fLogo = Theme.UiTitle(13f);
            fNavIcon = Theme.IconOf(10.5f);

            tip = new ToolTip { InitialDelay = 350, ReshowDelay = 100, AutoPopDelay = 4000, OwnerDraw = true };
            tip.Popup += (o, e) =>
            {
                try
                {
                    string t = tip.GetToolTip(e.AssociatedControl) ?? "";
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

            pageTrans = new PageTransitionSurface(s);
            pageTrans.Completed += FinishPageTransition;
            pageTrans.Interrupted += pt => FinishPageTransition();
            Controls.Add(pageTrans);

            BuildInputs();
            BuildDevices();
            BuildApps();
            BuildShazams();
            BuildSettings();
            ModelChanged();
            if (devId != null) pick.Select(devId);
            int start = Array.IndexOf(pages, startPage ?? "");
            ShowPage(start < 0 ? 0 : start, animate: false);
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
            if (e.Control && e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D5) { ShowPage(Array.IndexOf(pages, hotkeyPages[e.KeyCode - Keys.D1])); e.Handled = true; }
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
            var p = NewPage("Inputs", "Click a microphone to make it the default for every app.");
            mix = new MixList(app, s) { Tip = tip, Location = new Point(0, S(68)), Size = new Size(p.Width, p.Height - S(68)), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            p.Controls.Add(mix);
        }

        void BuildDevices()
        {
            var p = NewPage("Devices", null);
            int lw = S(214), top = S(52);
            pick = new PickList(s) { Tip = tip, Location = new Point(0, top), Size = new Size(lw, p.Height - top), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left };
            pick.SelectedChanged += BindDevice;
            p.Controls.Add(pick);

            // the chosen device's options sit on one glass card beside the list (2.0). Spacing is sized so the whole card,
            // buttons included, fits the page at the smallest window (the Devices page doesn't scroll).
            var card = new CardPanel(s) { Location = new Point(lw + S(18), top), Size = new Size(p.Width - lw - S(18), S(470)), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            p.Controls.Add(card);
            int x = S(18), w = card.Width - S(36), y = S(14);
            dTitle = Lbl(card, "", x, y, w, S(28), Theme.Text, Theme.UiTitle(13f));
            dWin = Lbl(card, "", x, y + S(26), w, S(20), Theme.Dim, fSmall);
            dTitle.AutoEllipsis = true; dWin.AutoEllipsis = true;
            card.Resize += (o, e) => LabelTips();
            y += S(52);
            Lbl(card, "Name in Echoa", x, y, w, S(20), Theme.Sub, fSmall);
            dName = new DarkBox(s) { Location = new Point(x, y + S(21)), Size = new Size(w, S(34)), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            dName.Box.KeyDown += (o, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SaveName(); } };
            dName.Box.LostFocus += (o, e) => SaveName();
            card.Controls.Add(dName);
            y += S(65);
            dShow = Tg(card, "Show in the flyout", x, y, w);
            dShow.Changed += () => EditPrefs(pr => pr.Hidden = !dShow.On);
            y += S(32);
            dAuto = Tg(card, "Make it the output when it connects", x, y, w);
            dAuto.Changed += () => EditPrefs(pr => pr.AutoDefault = dAuto.On);
            y += S(36);
            Lbl(card, "When it disconnects, switch to", x, y, w, S(20), Theme.Sub, fSmall);
            dFallback = new DarkCombo(s) { Location = new Point(x, y + S(21)), Width = w, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            dFallback.SelectedIndexChanged += (o, e) => { if (dFallback.SelectedItem is ComboItem ci) EditPrefs(pr => pr.Fallback = ci.Id ?? ""); };
            card.Controls.Add(dFallback);
            y += S(63);
            dSteal = Tg(card, "Don't let it take over when it connects", x, y, w);
            dSteal.Changed += () => EditPrefs(pr => pr.NoSteal = dSteal.On);
            y += S(36);
            Lbl(card, "Volume limit", x, y, w, S(20), Theme.Sub, fSmall);
            dCap = new CapSlider(s) { Location = new Point(x - S(10), y + S(18)), Width = w + S(10), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            dCap.Changed += final => { if (final) EditPrefs(pr => pr.Cap = dCap.Value >= 0.995f ? 1f : dCap.Value); };
            card.Controls.Add(dCap);
            capHint = Lbl(card, "Volume limits are off. Turn them on in Settings.", x, y + S(48), w, S(20), Theme.Dim, fSmall);
            y += S(76);
            dTest = new FlatBtn("Play test sound", s) { Location = new Point(x, y), Width = S(140) };
            dTest.Click += (o, e) => { if (pick.Selected != null) app.PlayTest(pick.Selected); };
            dDefault = new FlatBtn("Make default", s, primary: true) { Location = new Point(x + S(148), y), Width = S(130) };
            dDefault.Click += (o, e) => { if (pick.Selected != null) { app.SetDefault(pick.Selected); BindDevice(); } };
            card.Controls.Add(dTest);
            card.Controls.Add(dDefault);
            card.Height = y + dTest.Height + S(16);
            devCard = card;
            card.Resize += (o, e) => PlaceDeviceButtons();
            // in a narrow window the list gives up width first, so the card keeps room for its longest line
            void Lay()
            {
                int lw2 = Math.Max(S(150), Math.Min(S(214), p.Width - S(18) - S(370)));
                if (pick.Width != lw2) pick.Width = lw2;
                var want = new Rectangle(lw2 + S(18), top, Math.Max(S(200), p.Width - lw2 - S(18)), card.Height);
                if (card.Bounds != want) card.Bounds = want;
            }
            p.Resize += (o, e) => Lay();
            Lay();
            PlaceDeviceButtons();
            foreach (Control c in card.Controls) c.BackColor = Theme.Card;
        }

        CardPanel devCard;

        // the two buttons share the card's width: full size when there's room, both narrower (never past the edge) when not
        void PlaceDeviceButtons()
        {
            if (devCard == null || dTest == null) return;
            int x = S(18), gap = S(8), room = devCard.ClientSize.Width - x * 2 - gap;
            int tw = S(140), dw = S(130);
            if (tw + dw > room) { tw = Math.Max(S(60), room * 140 / 270); dw = Math.Max(S(60), room - tw); }
            dTest.SetBounds(x, dTest.Top, tw, dTest.Height);
            dDefault.SetBounds(x + tw + gap, dDefault.Top, dw, dDefault.Height);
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
            foreach (var d in app.Snap.Devices)
            {
                var pr = app.S.Devices.TryGetValue(d.Id, out var x) ? x : null;
                string sub = d.Id == app.Snap.DefaultId ? "Default output" : pr != null && pr.Hidden ? "Hidden" : "Connected";
                list.Add(new PickList.Item { Id = d.Id, Title = d.Name, Sub = sub, Glyph = Theme.DeviceGlyph(d.FormFactor), Connected = true });
            }
            foreach (var kv in app.S.Devices.Where(kv => !kv.Value.IsEmpty && kv.Value.Label.Length > 0 && !app.Snap.Devices.Any(d => d.Id == kv.Key))
                                            .OrderBy(kv => kv.Value.Label, StringComparer.CurrentCultureIgnoreCase))
                list.Add(new PickList.Item { Id = kv.Key, Title = Names.Shown(kv.Value.Rename, kv.Value.Label), Sub = "Not connected" + (kv.Value.Hidden ? " · hidden" : ""), Glyph = Theme.GSpeakers, Connected = false });
            return list;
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
                foreach (Control c in new Control[] { dName, dShow, dAuto, dFallback, dSteal, dCap, dTest, dDefault }) c.Visible = has;
                capHint.Visible = has && !app.S.CapsOn;
                if (!has) { dName.Box.Text = ""; dTitle.Text = "No output devices"; dWin.Text = ""; return; }
                var d = app.Snap.Devices.FirstOrDefault(x => x.Id == id);
                var pr = app.S.Devices.TryGetValue(id, out var x0) ? x0 : new DevPrefs();
                dTitle.Text = LabelFor(id);
                string win = d != null ? (string.IsNullOrEmpty(d.WinSub ?? d.Sub) ? d.WinName : d.WinName + " (" + (d.WinSub ?? d.Sub) + ")") : pr.Label;
                dWin.Text = (d == null ? "Not connected · " : "") + "Windows calls it " + win;
                LabelTips();
                if (switched || !dName.Box.Focused) dName.Box.Text = pr.Rename;
                Ux.Cue(dName.Box, d?.WinName ?? pr.Label);
                dShow.On = !pr.Hidden;
                dAuto.On = pr.AutoDefault;
                dAuto.Enabled = app.S.RulesOn;
                dSteal.On = pr.NoSteal;
                dSteal.Enabled = app.S.BlockSteal;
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
                dCap.Value = pr.Cap;
                dCap.Enabled = app.S.CapsOn;
                dTest.Enabled = d != null;
                bool canMakeDef = d != null && id != app.Snap.DefaultId;
                dDefault.Enabled = canMakeDef;
                dDefault.Primary = canMakeDef;
                dDefault.Text = d != null && id == app.Snap.DefaultId ? "It's the default" : "Make default";
                dDefault.Invalidate();
            }
            finally { binding = false; }
        }

        void BuildApps()
        {
            var p = NewPage("Apps", null);
            int y = S(52);
            Lbl(p, "Remembered volumes", 0, y, p.Width, S(24), Theme.Text, fH2);
            Lbl(p, "Set an app's volume in Echoa and it starts at that level every time it opens, on any device.", 0, y + S(24), p.Width, S(20), Theme.Dim, fSmall);
            remembered = new ItemList(s) { Location = new Point(0, y + S(50)), Size = new Size(p.Width, S(178)), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right, Empty = "Nothing yet. Move an app's slider in the flyout and Echoa remembers it." };
            p.Controls.Add(remembered);
            y += S(246);
            Lbl(p, "Hidden apps", 0, y, p.Width, S(24), Theme.Text, fH2);
            Lbl(p, "Hidden apps don't show in the flyout. Right-click an app in the flyout to hide it.", 0, y + S(24), p.Width, S(20), Theme.Dim, fSmall);
            hiddenApps = new ItemList(s) { Location = new Point(0, y + S(50)), Size = new Size(p.Width, p.Height - y - S(50)), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right, Empty = "No hidden apps" };
            p.Controls.Add(hiddenApps);
        }

        void FillApps()
        {
            var seen = new Dictionary<string, AppSnap>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in app.Snap.Devices) foreach (var a in d.Apps) if (!seen.ContainsKey(a.Exe)) seen[a.Exe] = a;
            remembered.SetItems(app.S.AppVolumes.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv =>
            {
                string exe = kv.Key;
                seen.TryGetValue(exe, out var a);
                return new ItemList.Item { Title = a?.Name ?? System.IO.Path.GetFileNameWithoutExtension(exe), Sub = exe, Icon = a?.Icon, Value = ((int)Math.Round(kv.Value * 100)).ToString(), Action = "Forget", Click = () => { app.ForgetAppVolume(exe); FillApps(); } };
            }).ToList());
            hiddenApps.SetItems(app.S.HiddenApps.OrderBy(kv => kv.Value, StringComparer.CurrentCultureIgnoreCase).Select(kv =>
            {
                string exe = kv.Key;
                seen.TryGetValue(exe, out var a);
                return new ItemList.Item { Title = kv.Value.Length > 0 ? kv.Value : exe, Sub = exe == "system" ? null : exe, Icon = a?.Icon, Action = "Show", Click = () => { app.UnhideApp(exe); FillApps(); } };
            }).ToList());
        }

        void BuildShazams()
        {
            var p = NewPage("Shazams", "Songs Echoa found. The song button in the flyout finds more.");
            shazamList = new ShazamList(s) { Location = new Point(0, S(68)), Size = new Size(p.Width, p.Height - S(68)), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            shazamList.Clicked += (f, part) =>
            {
                if (part == "yt") app.OpenLink(f.YouTubeUrl);
                else if (part == "sp") app.OpenLink(f.SpotifyUrl);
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
            shazamList.SetItems(Enumerable.Range(0, list.Count).Select(i => list[list.Count - 1 - i]));
            clearShazams.Enabled = list.Count > 0;
        }

        // the Settings page (2.0): cards of glass in one centred column, like Refill's, each a small group of related switches
        sealed class SettingsCard
        {
            public CardPanel Panel;
            public SLabel Title;
            public readonly List<Control> Rows = new List<Control>();
            public readonly Dictionary<Control, SLabel> Captions = new Dictionary<Control, SLabel>();
        }
        readonly List<SettingsCard> settingsCards = new List<SettingsCard>();
        internal IReadOnlyList<Control> SettingsCardsForTest => settingsCards.Select(c => (Control)c.Panel).ToList();
        Segmented zoomPick;

        void BuildSettings()
        {
            var p = NewPage("Settings", "Everything here takes effect right away.");
            settingsScroll = new SmoothScrollHost(s, S(640))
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
            void Toggle(SettingsCard c, string text, string hint, Func<bool> get, Action<bool> set)
            {
                var t = new Toggle(text, s) { Hint = hint, BackColor = Theme.Card };
                t.On = get();
                t.Changed += () => { set(t.On); app.SettingsChanged(); BindDevice(); };
                settingToggles.Add(Tuple.Create(t, get));
                c.Panel.Controls.Add(t);
                c.Rows.Add(t);
            }
            void Captioned(SettingsCard c, string caption, Control ctl)
            {
                var l = new SLabel { Text = caption, Font = fBody, ForeColor = Theme.Text, BackColor = Theme.Card, AutoSize = false, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };
                ctl.BackColor = Theme.Card;
                c.Panel.Controls.Add(l);
                c.Panel.Controls.Add(ctl);
                c.Captions[ctl] = l;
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
            Captioned(look, "Size", zoomPick);
            Toggle(look, "Smooth UI", "Smooth animations and scrolling. Turn off for lower CPU use.", () => st.SmoothUi, v => { st.SmoothUi = v; Motion.SetSmoothUi(v); });

            var vol = Card("Volume");
            Toggle(vol, "Remember each device's volume", "When a device reconnects, it gets its last volume back.", () => st.VolumeMemory, v => st.VolumeMemory = v);
            Toggle(vol, "Remember app volumes", "Apps start at the volume you last set for them in Echoa.", () => st.AppMemory, v => st.AppMemory = v);
            Toggle(vol, "Volume limits", "Per device on the Devices page. Echoa keeps a device at or below its limit.", () => st.CapsOn, v => st.CapsOn = v);
            Toggle(vol, "Gentle ramp-up when switching to headphones", "Starts low and eases up to the volume over about a second.", () => st.RampOn, v => st.RampOn = v);

            var dev = Card("Devices");
            Toggle(dev, "Auto-switch rules", "Set per device on the Devices page: switch on connect, fall back on disconnect.", () => st.RulesOn, v => st.RulesOn = v);
            Toggle(dev, "Stop marked devices taking over", "Per device on the Devices page.", () => st.BlockSteal, v => st.BlockSteal = v);

            var fly = Card("Flyout");
            Toggle(fly, "Simple flyout: only the main output", "Hides the other devices so there's nothing to switch: just the main output and its apps. The arrow on the main output in the flyout flips this too.", () => st.SimpleFlyout, v => st.SimpleFlyout = v);
            Toggle(fly, "Show \"Now playing\" in the flyout", null, () => st.NowPlaying, v => st.NowPlaying = v);
            Toggle(fly, "Shazam button in the flyout", "Finds the song your PC is playing: games, videos and streams too. It listens only when you click it, and asks Shazam over the internet.", () => st.ShazamButton, v => st.ShazamButton = v);
            Toggle(fly, "Show headphone battery from Juice", "A small percentage next to your headphones in the flyout. Only reads the file Juice writes; needs Juice running.", () => st.JuiceBattery, v => st.JuiceBattery = v);
            Toggle(fly, "Mic controls in the flyout", "Replaces the logo at the bottom of the flyout: mute button, mic picker (click the name) and a mic test.", () => st.MicFooter, v => st.MicFooter = v);
            Toggle(fly, "Scroll on the tray icon changes volume", null, () => st.ScrollTray, v => st.ScrollTray = v);

            var gen = Card("General");
            Toggle(gen, "Start Echoa with Windows", null, () => Settings.StartWithWindows, v => Settings.StartWithWindows = v);
            var folder = new FlatBtn("Open data folder", s) { BackColor = Theme.Card };
            folder.Click += (o, e) => { try { Process.Start("explorer.exe", "\"" + Settings.Dir + "\""); } catch { } };
            gen.Panel.Controls.Add(folder);
            gen.Rows.Add(folder);

            body.Resize += (o, e) => LayoutSettings();
            LayoutSettings();
            settingsScroll.HookWheelTree(p);
        }

        // places the cards in one column, at most S(660) wide and centred, and fits each card to its rows
        void LayoutSettings()
        {
            if (settingsScroll == null || settingsCards.Count == 0) return;
            var body = settingsScroll.Body;
            int colW = Math.Max(S(320), Math.Min(S(660), body.Width - S(16)));
            int x0 = Math.Max(0, (body.Width - colW) / 2), y = S(2);
            int pad = S(18), capW = S(130), gap = S(12);
            foreach (var c in settingsCards)
            {
                int inner = colW - pad * 2, cy = S(14);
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
                        cy += h + S(10);
                    }
                    else if (c.Captions.TryGetValue(r, out var cap))
                    {
                        int h = r.Height;
                        cap.SetBounds(pad, cy, capW, h);
                        // every picker ends at the card's right inset, the same as the theme previews above it
                        r.SetBounds(pad + capW, cy, inner - capW, h);
                        cy += h + S(10);
                    }
                    else
                    {
                        r.SetBounds(pad, cy + S(2), Math.Max(r.Width, S(150)), r.Height);
                        cy += r.Height + S(12);
                    }
                }
                cy += S(6);
                c.Panel.SetBounds(x0, y, colW, cy);
                y += cy + gap;
            }
            settingsScroll.SetContentHeight(y + S(16));
        }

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
            try
            {
                FinishPageTransition();
                SetNavLease(false);
                Motion.StopForWindow(this);
                navTimer.Stop(); navTimer.Dispose();
                tip.Dispose();
                clearArm?.Dispose();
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

        public void RestoreIfMinimized()
        {
            if (WindowState == FormWindowState.Minimized) Native.ShowWindow(Handle, Native.SW_RESTORE);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            MinimumSize = SizeFromClientSize(new Size(S(750), S(520)));
            var r = app.MainBounds;
            if (r.IsEmpty) return;
            bool max = r.Width < 0;
            r = new Rectangle(r.X, r.Y, Math.Abs(r.Width), Math.Abs(r.Height));
            if (Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(new Rectangle(r.X, r.Y, Math.Min(r.Width, 200), 60))))
            {
                StartPosition = FormStartPosition.Manual;
                Bounds = r;
            }
            if (max) WindowState = FormWindowState.Maximized;
        }

        // ------------------------------------------------------------ live updates
        public void ModelChanged()
        {
            mix.Refit();
            pick.SetItems(DeviceItems());
            if (!dName.Box.Focused && !(dFallback.DroppedDown)) BindDevice();
            FillApps();
        }

        public void ValuesChanged() => mix.Invalidate();

        // ------------------------------------------------------------ nav (Tonic's 168 -> 52 sidebar + spring-gliding active pill)
        float ExpandFrac => ExpandedNavW == CollapsedNavW
            ? 1f
            : Math.Max(0f, Math.Min(1f, (NavW - CollapsedNavW) / (float)(ExpandedNavW - CollapsedNavW)));

        int PillPad => (int)Math.Round(S(8) + S(4) * ExpandFrac);

        Rectangle LogoRect() => new Rectangle(PillPad, S(16), NavW - PillPad * 2, S(36));

        Rectangle NavRect(int i) => new Rectangle(PillPad, S(74) + i * S(40), NavW - PillPad * 2, S(34));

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
            if (pages[i] == "Apps") FillApps();
            if (pages[i] == "Shazams") FillShazams();
            if (pages[i] == "Settings") foreach (var t in settingToggles) t.Item1.On = t.Item2();

            bool canSlide = animate && prev >= 0 && prev != i && Visible && IsHandleCreated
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
            if (!Motion.Enabled)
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
            string key = hoverLogo ? (sidebarCollapsed ? "logo:1" : "logo:0")
                : (hoverNav >= 0 && sidebarCollapsed) ? "nav:" + hoverNav
                : "";
            if (key == lastTipKey) return;
            lastTipKey = key;
            if (hoverLogo)
                tip.SetToolTip(this, sidebarCollapsed ? "Expand sidebar" : "Collapse sidebar");
            else if (hoverNav >= 0 && hoverNav < pages.Length && sidebarCollapsed)
                tip.SetToolTip(this, pages[hoverNav]);
            else
                tip.SetToolTip(this, null);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            // the page's gradient, then the side menu as a darker pane of glass over it, with a hairline between them
            Theme.DrawCanvas(g, ClientSize, e.ClipRectangle, Point.Empty);
            g.FillRectangle(Surface.Brush(Theme.Glass(Theme.Nav)), 0, 0, NavW, ClientSize.Height);
            if (!Theme.Hairline.IsEmpty)
            {
                g.SmoothingMode = SmoothingMode.None;
                g.FillRectangle(Surface.Brush(Theme.Glass(Theme.Hairline)), NavW - 1, 0, 1, ClientSize.Height);
                // OLED and Light keep their exact 1px line under the title bar, drawn solid so the accent glow can't tint it
                if (Theme.Mode == ThemeMode.Oled || Theme.IsLight)
                    using (Theme.Opaque()) g.FillRectangle(Surface.Brush(Theme.Hairline), 0, 0, ClientSize.Width, Math.Max(1, S(1)));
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
                    Ux.Text(g, pages[i], sel ? fNavSemi : fNav, new Rectangle(r.X + S(36), r.Y + (int)Math.Round(pr), ExpandedNavW - S(60), r.Height), sel || i == hoverNav ? Theme.Text : Theme.Sub, clipFlags);
                    g.Restore(st);
                }
            }

            Ux.Text(g, VersionText, fSmall, new Rectangle(0, ClientSize.Height - S(34), NavW, S(22)), Theme.Dim, Ux.C);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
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
            if (downNav >= 0) { downNav = -1; Invalidate(NavStrip(S(4))); }
            if (!downLogo) return;
            downLogo = false;
            if (e.Button == MouseButtons.Left && LogoRect().Contains(e.Location))
                ToggleSidebar();
            else
                Invalidate(LogoRect());
        }

        public void SyncSettings() { foreach (var t in settingToggles) t.Item1.On = t.Item2(); }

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
