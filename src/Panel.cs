using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace Echoa
{
    interface IPanelHost
    {
        Snapshot Snap { get; }
        Settings S { get; }
        void SetDefault(string id);
        void DeviceVolume(string id, float v, bool final);
        void DeviceMute(string id, bool m);
        void AppVolume(string devId, string key, float v, bool final);
        void AppMute(string devId, string key, bool m);
        void OpenMain(string page, string devId);
        NowPlaying Media { get; }
        bool ShowNowPlaying { get; }
        void MediaCommand(int c);   // 0 play/pause, 1 next, 2 previous
        float CapOf(string id);
        void ShowDeviceMenu(DevSnap d, Point screen);
        void ShowAppMenu(DevSnap d, AppSnap a, Point screen);
        // mic area in the footer
        bool MicOn { get; }
        DevSnap Mic { get; }            // the default microphone (null = none)
        void MicMute();
        bool MicTesting { get; }
        bool MicTestFailed { get; }
        float MicLevel { get; }         // raw peak 0..1 while testing
        void MicTest(bool on);
        void SetDefaultInput(string id);
        void SetSimpleFlyout(bool on);  // the fold arrow on the main output
        // "what song is this?" in the strip
        bool ShazamOn { get; }
        ShazamPhase ShazamPhase { get; }
        ShazamFind ShazamFound { get; }
        string ShazamMessage { get; }
        void ShazamClick();             // start, or stop while listening
        void OpenLink(string url);
        void CopyText(string text);
    }

    class EchoaPanel : Form
    {
        enum RK { Device, App, Empty }

        class Row
        {
            public RK K;
            public DevSnap D;
            public AppSnap A;
            public bool Default, Open;
            public int AppCount;
            public Rectangle R, Icon, Mute, Zone, Num, Chip, Fold, Clip;   // Clip: visible part while folding (Empty = all)
            public string Key;
        }

        class Group { public Rectangle R, Clip; public bool Default; }

        class Drag { public string Dev, App; public RectangleF Track; public string Key; }

        readonly IPanelHost host;
        readonly float s;
        readonly Font fName, fCardTitle, fBody, fSmall, fNum, fIcon, fIconSmall, fIconTiny, fFooter;
        readonly List<Row> rows = new List<Row>();
        readonly List<Group> groups = new List<Group>();
        readonly HashSet<string> peeked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Timer anim;
        string hover, pressKey, focusKey;
        bool focusVisible, anchorBottom = true;
        Drag drag;
        int scroll, contentH, viewH;
        // smooth scrolling: the wheel moves scrollGoal, scrollAnim eases the list toward it (~60 fps)
        float scrollPos, scrollGoal;
        readonly Timer scrollAnim = new Timer { Interval = 15 };
        DateTime animStart;
        int animTarget, animFrom;
        // minimal mode fold: 'expand' is how much of the other outputs shows (0 = minimal, 1 = all).
        // It eases between the two so the list opens like an accordion and the flyout grows with it.
        float expand = 1, foldFrom, foldTo;
        readonly Timer foldAnim = new Timer { Interval = 10 };
        readonly System.Diagnostics.Stopwatch foldClock = new System.Diagnostics.Stopwatch();
        double foldMs;
        bool othersExist;                                // something to unfold besides the main output
        readonly List<Rectangle> folds = new List<Rectangle>();   // folding blocks (faded while partly shown)
        public bool SuppressHide;
        public DateTime LastHidden = DateTime.MinValue;

        int S(float v) => (int)Math.Round(v * s);
        int W => S(380);
        int Pad => S(8);
        int TopPad => S(8);
        int DevH => S(64);
        int AppH => S(38);
        int EmptyH => S(32);
        int GroupPadB => S(6);
        int Gap => S(4);
        int FooterH => S(44);
        public int IconPx => S(20);
        public int ArtPx => S(40);
        bool npShown;                                   // "Now playing" strip laid out this time
        bool npCompact;                                 // the strip with only the song button (nothing playing in Windows' media)
        int StripH => npCompact ? S(40) : S(54);
        int NpH => npShown ? StripH + S(6) : 0;
        int ListTop => TopPad + NpH;
        Rectangle NpRect => new Rectangle(Pad, TopPad, W - Pad * 2, StripH);
        // the song button pulses while listening; "Copied" shows for a moment after clicking Copy
        readonly Timer pulse = new Timer { Interval = 25 };
        readonly System.Diagnostics.Stopwatch pulseClock = new System.Diagnostics.Stopwatch();
        readonly Timer copiedTimer = new Timer { Interval = 1500 };
        bool copied;
        // compact in-flyout "Song Found" card (zero focus/Deactivate issues)
        bool songCardOpen;
        Bitmap songCardArt;
        string songCardArtKey;
        internal double? PulseSecondsForTest { get; set; }
        internal bool PulseRunningForTest => pulse.Enabled;
        internal bool SongCardOpenForTest => songCardOpen;
        internal bool SongCardCopiedForTest => copied;

        public EchoaPanel(IPanelHost h)
        {
            host = h;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Bg;
            Text = "Echoa";
            KeyPreview = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

            using (var g = CreateGraphics()) s = g.DpiX / 96f;

            fName = Theme.UiSemi(10f);
            fCardTitle = Theme.UiSemi(11f);
            fBody = Theme.Ui(9.5f);
            fSmall = Theme.Ui(8.5f);
            fNum = Theme.Ui(9f);
            fFooter = Theme.Ui(9f);
            fIcon = new Font(Theme.IconFont, 13f);
            fIconSmall = new Font(Theme.IconFont, 11f);
            fIconTiny = new Font(Theme.IconFont, 6.5f);

            scrollAnim.Tick += (o, e) =>
            {
                float d = scrollGoal - scrollPos;
                if (Math.Abs(d) < 0.6f) { scrollPos = scrollGoal; scrollAnim.Stop(); }
                else scrollPos += d * 0.3f;
                int y = (int)Math.Round(scrollPos);
                if (y != scroll) { scroll = y; Relayout(); Update(); }
            };
            anim = new Timer { Interval = 10 };
            anim.Tick += (o, e) => AnimTick();
            foldAnim.Tick += (o, e) => FoldTick();
            pulse.Tick += (o, e) =>
            {
                if (!Visible || host.ShazamPhase != ShazamPhase.Listening) { SyncPulseTimer(); if (Visible) Invalidate(NpRect); return; }
                Invalidate(NpRect);
            };
            copiedTimer.Tick += (o, e) =>
            {
                copiedTimer.Stop();
                copied = false;
                if (Visible) Invalidate(songCardOpen ? SongCardRect : NpRect);
            };

            Size = new Size(W, S(200));
            var _ = Handle;   // create the window now so the first open is instant
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ClassStyle |= 0x20000;   // CS_DROPSHADOW
                cp.ExStyle |= 0x80;         // WS_EX_TOOLWINDOW
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyFrame();
        }

        void ApplyFrame()
        {
            if (!IsHandleCreated) return;
            try
            {
                int round = 2; Native.DwmSetWindowAttribute(Handle, 33, ref round, 4);   // rounded corners (Win11)
                int dark = Theme.IsLight ? 0 : 1; Native.DwmSetWindowAttribute(Handle, 20, ref dark, 4);   // dark mode (light on Light)
                int border = Theme.ColorRef(Theme.Border);
                Native.DwmSetWindowAttribute(Handle, 34, ref border, 4);                 // border colour
            }
            catch { }
        }

        // the theme changed in Settings
        public void ApplyTheme()
        {
            BackColor = Theme.Bg;
            ApplyFrame();
            Invalidate();
        }

        // ------------------------------------------------------------ layout
        bool DeviceShown(DevSnap d, string def) =>
            d.Id == def || !(host.S.Devices.TryGetValue(d.Id, out var p) && p.Hidden);

        List<AppSnap> VisibleApps(DevSnap d) => d.Apps.Where(a => !host.S.HiddenApps.ContainsKey(a.Exe)).ToList();

        void BuildRows()
        {
            rows.Clear();
            groups.Clear();
            folds.Clear();
            var snap = host.Snap;
            if (!foldAnim.Enabled) expand = host.S.SimpleFlyout ? 0 : 1;
            othersExist = snap.Devices.Any(d => d.Id != snap.DefaultId && DeviceShown(d, snap.DefaultId));
            bool haveDefault = snap.Devices.Any(d => d.Id == snap.DefaultId);
            int x = Pad, w = W - Pad * 2, y = 0, lastGap = 0;
            foreach (var d in snap.Devices)
            {
                if (!DeviceShown(d, snap.DefaultId)) continue;
                bool def = d.Id == snap.DefaultId;
                // minimal mode: other outputs fold away (only if there is a main output to keep)
                float f = def || !haveDefault ? 1 : expand;
                if (f <= 0.001f) continue;
                var apps = VisibleApps(d);
                bool open = def || (peeked.Contains(d.Id) && apps.Count > 0);
                int gy = y, first = rows.Count;
                var dr = new Row { K = RK.Device, D = d, Default = def, Open = open, AppCount = apps.Count, Key = "d|" + d.Id, R = new Rectangle(x, y, w, DevH) };
                rows.Add(dr);
                y += DevH;
                Group grp = null;
                if (open)
                {
                    if (apps.Count == 0) { rows.Add(new Row { K = RK.Empty, D = d, Key = "e|" + d.Id, R = new Rectangle(x, y, w, EmptyH) }); y += EmptyH; }
                    foreach (var a in apps)
                    {
                        rows.Add(new Row { K = RK.App, D = d, A = a, Key = "a|" + d.Id + "|" + a.Key, R = new Rectangle(x, y, w, AppH) });
                        y += AppH;
                    }
                    y += GroupPadB;
                    grp = new Group { R = new Rectangle(x, gy, w, y - gy), Default = def };
                    groups.Add(grp);
                }
                if (f < 1)
                {
                    // partly shown: the block keeps its natural layout and is revealed top-down
                    int vis = (int)Math.Round((y - gy) * f);
                    var clip = new Rectangle(0, gy, W, vis);
                    for (int i = first; i < rows.Count; i++) rows[i].Clip = clip;
                    if (grp != null) grp.Clip = clip;
                    folds.Add(clip);
                    y = gy + vis;
                    lastGap = (int)Math.Round(Gap * f);
                }
                else lastGap = Gap;
                y += lastGap;
            }
            contentH = Math.Max(rows.Count == 0 ? S(72) : y - lastGap, 0);
        }

        void PlaceParts(int dy)
        {
            foreach (var r in rows)
            {
                r.R.Offset(0, dy);
                if (!r.Clip.IsEmpty) r.Clip.Offset(0, dy);
                var b = r.R;
                if (r.K == RK.Device)
                {
                    r.Fold = r.Default && othersExist ? new Rectangle(b.Right - S(8) - S(28), b.Y + S(5), S(28), S(28)) : Rectangle.Empty;
                    r.Icon = new Rectangle(b.X + S(26), b.Y + S(7), S(24), S(24));
                    r.Mute = new Rectangle(b.X + S(26), b.Y + S(33), S(24), S(24));
                    r.Zone = Rectangle.FromLTRB(b.X + S(56), b.Y + S(33), b.Right - S(42), b.Y + S(57));
                    r.Num = Rectangle.FromLTRB(b.Right - S(42), b.Y + S(33), b.Right - S(10), b.Y + S(57));
                    r.Chip = Rectangle.Empty;
                    if (!r.Default && r.AppCount > 0)
                    {
                        string t = ChipText(r.AppCount);
                        int tw = TextRenderer.MeasureText(t, fSmall, Size.Empty, TextFormatFlags.NoPadding).Width + S(18);
                        r.Chip = new Rectangle(b.Right - S(10) - tw, b.Y + S(8), tw, S(22));
                    }
                }
                else if (r.K == RK.App)
                {
                    r.Icon = new Rectangle(b.X + S(56), b.Y + (b.Height - S(20)) / 2, S(20), S(20));
                    r.Zone = Rectangle.FromLTRB(b.X + S(178), b.Y + (b.Height - S(24)) / 2, b.Right - S(42), b.Y + (b.Height + S(24)) / 2);
                    r.Num = Rectangle.FromLTRB(b.Right - S(42), r.Zone.Y, b.Right - S(10), r.Zone.Bottom);
                }
            }
            foreach (var g in groups) { g.R.Offset(0, dy); if (!g.Clip.IsEmpty) g.Clip.Offset(0, dy); }
            for (int i = 0; i < folds.Count; i++) { var f = folds[i]; f.Offset(0, dy); folds[i] = f; }
        }

        static string ChipText(int n) => n == 1 ? "1 app" : n + " apps";

        Rectangle WorkArea(Point anchor) => Screen.FromPoint(anchor).WorkingArea;
        Point lastAnchor;

        void SyncPulseTimer()
        {
            bool want = Visible && host.ShazamPhase == ShazamPhase.Listening;
            if (want && !pulse.Enabled) { pulseClock.Restart(); pulse.Start(); }
            else if (!want && pulse.Enabled) { pulse.Stop(); pulseClock.Reset(); }
        }

        // recompute rows and window size; keeps the edge next to the taskbar where it is
        public void Relayout()
        {
            var phase = host.ShazamPhase;
            npShown = host.ShowNowPlaying || host.ShazamOn || phase != ShazamPhase.Idle;
            npCompact = !host.ShowNowPlaying && !(phase == ShazamPhase.Found && host.ShazamFound != null);
            if (songCardOpen && (phase != ShazamPhase.Found || host.ShazamFound == null)) CloseSongCard(false);
            SyncPulseTimer();
            BuildRows();
            var wa = WorkArea(lastAnchor);
            int maxView = Math.Max(S(120), wa.Height - S(24) - ListTop - FooterH);
            viewH = Math.Min(contentH, maxView);
            scroll = Math.Max(0, Math.Min(scroll, contentH - viewH));
            if (!scrollAnim.Enabled) scrollGoal = scrollPos = scroll;   // jumps (keyboard, reopen) don't glide
            PlaceParts(ListTop - scroll);
            int h = ListTop + viewH + S(6) + FooterH;
            if (picking) h = Math.Max(h, FooterH + PickH + S(16));
            if (songCardOpen) h = Math.Max(h, TopPad + SongCardH + S(12) + FooterH);
            if (Height != h || Width != W)
            {
                if (Visible)
                {
                    // one native move+resize (no copied bits), so growing upward never shows a jumped frame.
                    // While it's still sliding open, move the slide too, so it can't end up behind the taskbar.
                    int dy = anchorBottom ? Height - h : 0, top = Top + dy;
                    if (anim.Enabled) { animFrom += dy; animTarget += dy; }
                    try { Native.SetWindowPos(Handle, IntPtr.Zero, Left, top, W, h, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOCOPYBITS | Native.SWP_NOOWNERZORDER); }
                    catch { SetBounds(Left, top, W, h); }
                    if (Height != h) SetBounds(Left, top, W, h);
                }
                else Size = new Size(W, h);
            }
            Invalidate();
        }

        // ------------------------------------------------------------ show / hide
        public void ShowAt(Point anchor, bool keyboard)
        {
            lastAnchor = anchor;
            scroll = 0;
            hover = null;
            drag = null;
            Relayout();
            var scr = Screen.FromPoint(anchor);
            Rectangle wa = scr.WorkingArea, b = scr.Bounds;
            int m = S(12), x = wa.Right - Width - m, y;
            anchorBottom = !(wa.Top > b.Top && wa.Bottom == b.Bottom);
            if (wa.Left > b.Left && wa.Right == b.Right && wa.Top == b.Top && wa.Bottom == b.Bottom) x = wa.Left + m;
            y = anchorBottom ? wa.Bottom - Height - m : wa.Top + m;
            Location = new Point(x, y);

            focusVisible = keyboard;
            focusKey = keyboard ? rows.FirstOrDefault(r => r.K == RK.Device && r.Default)?.Key ?? rows.FirstOrDefault(r => r.K != RK.Empty)?.Key : null;

            animTarget = y;
            animFrom = y + (anchorBottom ? S(14) : -S(14));
            Top = animFrom;
            Opacity = 0;
            Show();
            Activate();
            Native.SetForegroundWindow(Handle);
            animStart = DateTime.UtcNow;
            anim.Start();
            SyncPulseTimer();
        }

        void AnimTick()
        {
            double t = Math.Min(1, (DateTime.UtcNow - animStart).TotalMilliseconds / 140.0);
            double e = 1 - Math.Pow(1 - t, 3);
            Top = (int)Math.Round(animFrom + (animTarget - animFrom) * e);
            if (t >= 1) { anim.Stop(); Opacity = 1; Relayout(); }
            else Opacity = e;
        }

        public void HidePanel()
        {
            anim.Stop();
            foldAnim.Stop();
            Opacity = 1;
            if (Capture) Capture = false;
            drag = null;
            Hide();
            LastHidden = DateTime.UtcNow;
            peeked.Clear();
            hover = null;
            picking = false;
            CloseSongCard(false);
            copiedTimer.Stop();
            copied = false;
            SyncPulseTimer();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeSongCardArt();
                pulse.Stop(); pulse.Dispose();
                copiedTimer.Stop(); copiedTimer.Dispose();
                anim.Stop(); anim.Dispose();
                scrollAnim.Stop(); scrollAnim.Dispose();
                foldAnim.Stop(); foldAnim.Dispose();
                fName.Dispose(); fCardTitle.Dispose(); fBody.Dispose(); fSmall.Dispose();
                fNum.Dispose(); fFooter.Dispose(); fIcon.Dispose(); fIconSmall.Dispose(); fIconTiny.Dispose();
            }
            base.Dispose(disposing);
        }

        // ------------------------------------------------------------ minimal mode fold
        public void ToggleMinimal()
        {
            bool on = !host.S.SimpleFlyout;
            host.SetSimpleFlyout(on);
            hover = null;
            if (!Visible) { Relayout(); return; }
            foldFrom = expand;
            foldTo = on ? 0 : 1;
            foldMs = 260 * Math.Abs(foldTo - foldFrom);
            if (foldMs < 1) { foldAnim.Stop(); Relayout(); return; }
            foldClock.Restart();
            foldAnim.Start();
            FoldTick();
        }

        void FoldTick()
        {
            double t = Math.Min(1, foldClock.Elapsed.TotalMilliseconds / foldMs);
            double e = t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;   // ease in-out cubic
            expand = (float)(foldFrom + (foldTo - foldFrom) * e);
            if (t >= 1) { foldAnim.Stop(); expand = foldTo; }
            Relayout();
            Update();   // paint right after the resize, in the same frame
            if (!foldAnim.Enabled)
            {
                var p = PointToClient(Cursor.Position);
                hover = ClientRectangle.Contains(p) ? HitKey(p, out _) : null;
                Invalidate();
            }
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (!SuppressHide && Visible) HidePanel();
        }

        // Alt+F4 (or any close request) only hides the flyout: this window lives as long as Echoa does.
        // Echoa's own exit never closes it this way, so --exit and Minibar's Stop are not affected.
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.CloseReason == CloseReason.WindowsShutDown || e.CloseReason == CloseReason.ApplicationExitCall) return;
            e.Cancel = true;
            HidePanel();
        }

        // something took the mouse mid-drag: keep the value and stop dragging
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (drag == null || Capture) return;
            ApplyDrag(dragX, true);
            drag = null;
            hover = null;
            Invalidate();
        }

        public void ModelChanged()
        {
            if (!Visible) return;
            if (focusKey != null && !rows.Any(r => r.Key == focusKey)) focusKey = null;
            Relayout();
        }

        public void ValuesChanged() { if (Visible) Invalidate(); }

        // ------------------------------------------------------------ painting
        const TextFormatFlags L = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        const TextFormatFlags R = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        const TextFormatFlags C = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        bool Hov(string key) => hover == key;
        bool HovRow(Row r) => hover != null && hover.StartsWith(r.Key + "#");

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Theme.Bg);
            PaintAll(g);
        }

        public void PaintAll(Graphics g)
        {
            if (npShown) DrawNowPlaying(g);
            var listClip = new Rectangle(0, ListTop, W, viewH);
            var state = g.Save();
            g.SetClip(listClip);

            foreach (var gr in groups)
            {
                if (gr.Clip.IsEmpty) { Theme.Fill(g, gr.R, gr.Default ? Theme.Card : Theme.CardSoft, S(8)); Ux.Edge(g, gr.R, S(8), s); continue; }
                var st = g.Save(); g.IntersectClip(gr.Clip);
                Theme.Fill(g, gr.R, gr.Default ? Theme.Card : Theme.CardSoft, S(8));
                Ux.Edge(g, gr.R, S(8), s);
                g.Restore(st);
            }

            if (rows.Count == 0)
                TextRenderer.DrawText(g, "No output devices", fBody, new Rectangle(Pad, ListTop, W - Pad * 2, contentH), Theme.Sub, C);

            foreach (var r in rows)
            {
                if (r.R.Bottom < listClip.Top || r.R.Top > listClip.Bottom) continue;
                if (!r.Clip.IsEmpty && (r.Clip.Height <= 0 || r.R.Top >= r.Clip.Bottom)) continue;
                var rs = r.Clip.IsEmpty ? null : g.Save();
                if (rs != null) g.IntersectClip(r.Clip);
                if (r.K == RK.Device) DrawDevice(g, r);
                else if (r.K == RK.App) DrawApp(g, r);
                else TextRenderer.DrawText(g, "No apps playing", fSmall, new Rectangle(r.R.X + S(56), r.R.Y, r.R.Width - S(66), r.R.Height), Theme.Dim, L);
                if (focusVisible && r.Key == focusKey)
                    Theme.Stroke(g, Rectangle.Inflate(r.R, -S(1), -S(1)), Theme.Accent, S(7), Math.Max(1.5f, s * 1.5f));
                if (rs != null) g.Restore(rs);
            }
            // folding outputs fade in/out with the reveal
            if (folds.Count > 0)
            {
                int a = (int)Math.Round(255 * Math.Pow(1 - Math.Max(0, Math.Min(1, expand)), 1.6));
                if (a > 0) using (var b = new SolidBrush(Color.FromArgb(a, Theme.Bg))) foreach (var f in folds) g.FillRectangle(b, f);
            }

            if (contentH > viewH)
            {
                int trackH = viewH - S(8);
                int thumbH = Math.Max(S(24), trackH * viewH / contentH);
                int thumbY = ListTop + S(4) + (trackH - thumbH) * scroll / Math.Max(1, contentH - viewH);
                Theme.Fill(g, new Rectangle(W - S(5), thumbY, S(3), thumbH), Theme.Border, S(2));
            }
            g.Restore(state);

            // footer
            int fy = Height - FooterH;
            using (var p = new Pen(Theme.Border, Math.Max(1, s))) g.DrawLine(p, 0, fy, W, fy);
            if (!host.MicOn)
            {
                Theme.DrawLogo(g, new RectangleF(Pad + S(10), fy + (FooterH - S(18)) / 2f, S(18), S(18)));
                TextRenderer.DrawText(g, "Echoa", fFooter, new Rectangle(Pad + S(36), fy, S(80), FooterH), Theme.Sub, L);
            }
            var gear = new Rectangle(W - Pad - S(36), fy + (FooterH - S(32)) / 2, S(32), S(32));
            if (Hov("gear#")) Theme.Fill(g, gear, Theme.CardHover, S(6));
            TextRenderer.DrawText(g, Theme.GSettings, fIconSmall, gear, Hov("gear#") ? Theme.Text : Theme.Sub, C);
            if (host.MicOn) DrawMic(g);
            if (!picking && !songCardOpen && npShown && Hov("np#shz")) DrawShazamTooltip(g);
            if (picking) DrawPicker(g);
            if (songCardOpen) DrawSongCard(g);
        }

        // ------------------------------------------------------------ mic area (footer): mute button, mic name (opens the picker) or live level, test
        float micShown;   // smoothed level for the bar
        bool picking;     // the mic picker is open
        Rectangle MicBtn { get { int fy = Height - FooterH; return new Rectangle(Pad + S(2), fy + (FooterH - S(32)) / 2, S(32), S(32)); } }
        Rectangle MicTestBtn { get { var gr = GearRect; return new Rectangle(gr.X - S(8) - S(50), Height - FooterH + (FooterH - S(26)) / 2, S(50), S(26)); } }
        Rectangle MicInfo { get { var b = MicBtn; return Rectangle.FromLTRB(b.Right + S(4), b.Y, MicTestBtn.X - S(8), b.Bottom); } }

        void DrawMic(Graphics g)
        {
            var mic = host.Mic;
            var b = MicBtn;
            bool muted = mic != null && mic.Muted, h = Hov("mic#") && mic != null;
            // muted = lit up in the accent colour
            if (muted) Theme.Fill(g, b, h ? Color.FromArgb(70, Theme.Accent) : Theme.AccentSoft, S(6));
            else if (h) Theme.Fill(g, b, Theme.CardHover, S(6));
            Color gc = mic == null ? Theme.Dim : muted ? Theme.AccentText : h ? Theme.Text : Theme.Sub;
            TextRenderer.DrawText(g, Theme.GMic, fIconSmall, b, gc, C);
            if (muted)
                using (var p = new Pen(Theme.AccentText, Math.Max(1.6f, s * 1.6f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLine(p, b.X + S(9), b.Bottom - S(9), b.Right - S(9), b.Y + S(9));

            var info = MicInfo;
            bool ih = (Hov("micinfo#") || picking) && mic != null;
            if (ih) Theme.Fill(g, info, picking ? Theme.Card : Theme.CardHover, S(6));
            var inner = Rectangle.FromLTRB(info.X + S(8), info.Y, info.Right - S(24), info.Bottom);
            if (host.MicTesting && mic != null)
            {
                if (host.MicTestFailed)
                    TextRenderer.DrawText(g, "Can't open this mic", fSmall, inner, Theme.Dim, L);
                else
                {
                    float th = Math.Max(3, S(5));
                    var t = new RectangleF(inner.X, inner.Y + inner.Height / 2f - th / 2, Math.Max(1, inner.Width), th);
                    Theme.Fill(g, t, Theme.Track, th / 2);
                    float w = t.Width * Math.Max(0, Math.Min(1, micShown));
                    if (w >= 1) Theme.Fill(g, new RectangleF(t.X, t.Y, Math.Max(th, w), th), muted ? Theme.Dim : Theme.Accent, th / 2);
                    if (muted) TextRenderer.DrawText(g, "muted", fSmall, Rectangle.FromLTRB(inner.X, inner.Y, inner.Right, (int)t.Y - S(1)), Theme.AccentText, C);
                }
            }
            else
                TextRenderer.DrawText(g, mic == null ? "No microphone" : mic.Name, fSmall, inner, ih ? Theme.Text : Theme.Sub, L);
            if (mic != null || host.Snap.Inputs.Count > 0)   // chevron: the name opens the picker
                TextRenderer.DrawText(g, picking ? GChevDown : GChevUp, fIconTiny, Rectangle.FromLTRB(info.Right - S(22), info.Y, info.Right - S(6), info.Bottom), ih ? Theme.Sub : Theme.Dim, C);

            var tb = MicTestBtn;
            bool on = host.MicTesting, th2 = Hov("mictest#") && mic != null;
            Theme.Fill(g, tb, on ? Theme.AccentSoft : th2 ? Theme.CardHover : Theme.Chip, tb.Height / 2f);
            TextRenderer.DrawText(g, on ? "Stop" : "Test", fSmall, tb, mic == null ? Theme.Dim : on ? Theme.AccentText : th2 ? Theme.Text : Theme.Sub, C);
        }

        const string GChevUp = "\uE70E", GChevDown = "\uE70D", GSettingsGlyph = "\uE713";

        // ------------------------------------------------------------ mic picker: a small card above the footer, inside the flyout
        int PickRowH => S(36);
        int PickCount => Math.Max(1, host.Snap.Inputs.Count);
        int PickH => S(6) + PickCount * PickRowH + S(9) + S(34) + S(6);   // rows, divider, "Microphone settings"
        Rectangle PickRect { get { int bottom = Height - FooterH - S(4); return new Rectangle(Pad, bottom - PickH, W - Pad * 2, PickH); } }
        Rectangle PickRow(int i) { var r = PickRect; return new Rectangle(r.X + S(4), r.Y + S(6) + i * PickRowH, r.Width - S(8), PickRowH); }
        Rectangle PickSettings { get { var r = PickRect; return new Rectangle(r.X + S(4), r.Bottom - S(6) - S(34), r.Width - S(8), S(34)); } }

        void OpenPicker(bool open)
        {
            if (picking == open) return;
            if (open && songCardOpen) CloseSongCard(false);
            picking = open;
            hover = null;
            Relayout();   // grows the flyout if the list needs the room
        }

        void DrawPicker(Graphics g)
        {
            var r = PickRect;
            Theme.Fill(g, Rectangle.Inflate(r, S(3), S(3)), Theme.Shadow, S(11));   // soft shadow
            Theme.Fill(g, r, Theme.Card, S(9));
            Theme.Stroke(g, r, Theme.Border, S(9), Math.Max(1, s));
            var list = host.Snap.Inputs;
            if (list.Count == 0)
                TextRenderer.DrawText(g, "No microphones connected", fSmall, Rectangle.FromLTRB(PickRow(0).X + S(14), PickRow(0).Y, PickRow(0).Right, PickRow(0).Bottom), Theme.Dim, L);
            for (int i = 0; i < list.Count; i++)
            {
                var d = list[i];
                var row = PickRow(i);
                bool def = d.Id == host.Snap.DefaultInputId, h = Hov("pick#" + i);
                if (h) Theme.Fill(g, row, Theme.CardHover, S(6));
                var dc = new PointF(row.X + S(14), row.Y + row.Height / 2f);
                if (def) Theme.Disc(g, dc, S(4), Theme.Accent);
                else using (var p = new Pen(h ? Theme.Sub : Theme.Dim, Math.Max(1, s))) g.DrawEllipse(p, dc.X - S(4), dc.Y - S(4), S(8), S(8));
                TextRenderer.DrawText(g, Theme.GMic, fIconSmall, new Rectangle(row.X + S(26), row.Y, S(24), row.Height), def ? Theme.AccentText : Theme.Sub, C);
                TextRenderer.DrawText(g, d.Name, def ? fName : fBody, Rectangle.FromLTRB(row.X + S(56), row.Y, row.Right - (d.Muted ? S(62) : S(12)), row.Bottom), def || h ? Theme.Text : Theme.Sub, L);
                if (d.Muted) TextRenderer.DrawText(g, "muted", fSmall, Rectangle.FromLTRB(row.Right - S(56), row.Y, row.Right - S(10), row.Bottom), Theme.AccentText, R);
            }
            int dy = PickSettings.Y - S(5);
            using (var p = new Pen(Theme.Border, Math.Max(1, s))) g.DrawLine(p, r.X + S(12), dy, r.Right - S(12), dy);
            var sr = PickSettings;
            bool sh = Hov("pick#settings");
            if (sh) Theme.Fill(g, sr, Theme.CardHover, S(6));
            TextRenderer.DrawText(g, GSettingsGlyph, fIconTiny, new Rectangle(sr.X + S(26), sr.Y, S(24), sr.Height), sh ? Theme.Text : Theme.Dim, C);
            TextRenderer.DrawText(g, "Microphone settings", fSmall, Rectangle.FromLTRB(sr.X + S(56), sr.Y, sr.Right - S(10), sr.Bottom), sh ? Theme.Text : Theme.Sub, L);
        }

        // called ~30 times a second while a mic test runs
        public void MicTick()
        {
            if (!Visible) return;
            float p = host.MicTesting ? host.MicLevel : 0;
            double db = 20 * Math.Log10(Math.Max(p, 1e-5));
            float v = (float)Math.Max(0, Math.Min(1, (db + 54) / 54));   // -54 dB .. 0 dB
            micShown = v > micShown ? v : Math.Max(v, micShown - 0.035f);  // quick rise, gentle fall
            Invalidate(new Rectangle(0, Height - FooterH, W, FooterH));
        }

        Rectangle GearRect { get { int fy = Height - FooterH; return new Rectangle(W - Pad - S(36), fy + (FooterH - S(32)) / 2, S(32), S(32)); } }

        void DrawDevice(Graphics g, Row r)
        {
            var d = r.D;
            bool rowHov = HovRow(r);
            if (!r.Default && rowHov && drag == null)
                Theme.Fill(g, r.R, r.Open ? Theme.CardHover : Theme.CardSoft, S(8));

            // default dot
            var dc = new PointF(r.R.X + S(14), r.R.Y + S(19));
            if (r.Default) Theme.Disc(g, dc, S(4), Theme.Accent);
            else using (var p = new Pen(rowHov ? Theme.Sub : Theme.Dim, Math.Max(1, s))) g.DrawEllipse(p, dc.X - S(4), dc.Y - S(4), S(8), S(8));

            // device glyph (+ Bluetooth badge)
            TextRenderer.DrawText(g, Theme.DeviceGlyph(d.FormFactor), fIcon, r.Icon, r.Default ? Theme.Text : Theme.Sub, C);
            if (d.Bluetooth)
            {
                var bc = new PointF(r.Icon.Right - S(2), r.Icon.Bottom - S(3));
                Theme.Disc(g, bc, S(6), r.Default ? Theme.Card : rowHov ? Theme.CardSoft : Theme.Bg);
                TextRenderer.DrawText(g, Theme.GBluetooth, fIconTiny, new Rectangle((int)bc.X - S(6), (int)bc.Y - S(6), S(12), S(12)), Theme.AccentText, C);
            }

            // name + sub
            int nx = r.R.X + S(56), right = !r.Fold.IsEmpty ? r.Fold.X - S(6) : r.Chip.IsEmpty ? r.R.Right - S(10) : r.Chip.X - S(8);
            if (!r.Fold.IsEmpty) DrawFold(g, r);
            var nameR = new Rectangle(nx, r.R.Y + S(7), Math.Max(0, right - nx), S(24));
            int nw = Math.Min(nameR.Width, TextRenderer.MeasureText(g, d.Name, fName, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width + S(2));
            TextRenderer.DrawText(g, d.Name, fName, new Rectangle(nameR.X, nameR.Y, nw, nameR.Height), Theme.Text, L);
            string sub = d.Sub ?? "";
            if (host.S.Devices.TryGetValue(d.Id, out var pr) && pr.Hidden) sub = sub.Length > 0 ? sub + " · hidden" : "hidden";
            if (sub.Length > 0 && nameR.Right - (nameR.X + nw + S(6)) > S(30))
                TextRenderer.DrawText(g, sub, fSmall, Rectangle.FromLTRB(nameR.X + nw + S(6), nameR.Y + S(1), nameR.Right, nameR.Bottom), Theme.Dim, L);

            // apps chip (peek without switching)
            if (!r.Chip.IsEmpty)
            {
                bool ch = Hov(r.Key + "#chip");
                Theme.Fill(g, r.Chip, r.Open ? Theme.AccentSoft : ch ? Theme.CardHover : Theme.Chip, r.Chip.Height / 2f);
                TextRenderer.DrawText(g, ChipText(r.AppCount), fSmall, r.Chip, r.Open ? Theme.AccentText : ch ? Theme.Text : Theme.Sub, C);
            }

            // mute + slider + number
            bool mh = Hov(r.Key + "#mute");
            if (mh) Theme.Fill(g, r.Mute, Theme.CardHover, S(5));
            TextRenderer.DrawText(g, Theme.VolumeGlyph(d.Vol, d.Muted), fIconSmall, r.Mute, d.Muted ? Theme.Dim : mh ? Theme.Text : Theme.Sub, C);
            float cap = host.CapOf(d.Id);
            if (cap < 1f)
            {
                var t = TrackOf(r.Zone);
                float cx = t.X + t.Width * cap;
                using (var p = new Pen(Theme.Sub, Math.Max(1.5f, s * 1.5f))) g.DrawLine(p, cx, t.Y - S(5), cx, t.Bottom + S(5));
            }
            DrawSlider(g, r.Zone, d.Vol, d.Muted, Hov(r.Key + "#slider"), drag != null && drag.Key == r.Key);
            TextRenderer.DrawText(g, Pct(d.Vol), fNum, r.Num, d.Muted ? Theme.Dim : Theme.Sub, R);
        }

        // the minimal mode arrow: points down when the other outputs are folded away, turns to point up as they open
        void DrawFold(Graphics g, Row r)
        {
            var b = r.Fold;
            bool h = Hov(r.Key + "#fold");
            if (h) Theme.Fill(g, b, Theme.CardHover, S(6));
            float cx = b.X + b.Width / 2f, cy = b.Y + b.Height / 2f, a = S(4.5f), hh = S(2.4f);
            var st = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform(180f * Math.Max(0, Math.Min(1, expand)));
            using (var p = new Pen(h ? Theme.Text : Theme.Sub, Math.Max(1.5f, s * 1.6f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(p, new[] { new PointF(-a, -hh), new PointF(0, hh), new PointF(a, -hh) });
            g.Restore(st);
        }

        // what the strip shows and where its buttons sit, right to left (drawing and clicks use the same list)
        List<KeyValuePair<string, Rectangle>> NpLayout(out Rectangle info, out Rectangle art)
        {
            var nr = NpRect;
            var list = new List<KeyValuePair<string, Rectangle>>();
            int bw = S(32), right = nr.Right - S(8), by = nr.Y + (nr.Height - bw) / 2;
            void Btn(string k) { right -= bw; list.Add(new KeyValuePair<string, Rectangle>(k, new Rectangle(right, by, bw, bw))); }
            void Chip(string k, string text)
            {
                int w = TextRenderer.MeasureText(text, fSmall, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width + S(14);
                right -= w;
                list.Add(new KeyValuePair<string, Rectangle>(k, new Rectangle(right, nr.Y + (nr.Height - S(24)) / 2, w, S(24))));
                right -= S(4);
            }
            var found = host.ShazamPhase == ShazamPhase.Found ? host.ShazamFound : null;
            if (found != null)
            {
                if (host.ShazamOn) { Btn("np#shz"); right -= S(6); }
                Chip("np#sp", "Spotify");
                Chip("np#yt", "YouTube");
            }
            else
            {
                if (host.ShowNowPlaying) { Btn("np#next"); Btn("np#play"); Btn("np#prev"); }
                if (host.ShazamOn) Btn("np#shz");
            }
            art = npCompact ? Rectangle.Empty : new Rectangle(nr.X + S(8), nr.Y + (nr.Height - ArtPx) / 2, ArtPx, ArtPx);
            int tx = npCompact ? nr.X + S(14) : art.Right + S(10);
            info = Rectangle.FromLTRB(tx, nr.Y, Math.Max(tx, right - S(6)), nr.Bottom);
            if (found != null)
            {
                var foundR = Rectangle.FromLTRB(art.IsEmpty ? tx : art.Left - S(4), nr.Y + S(4), Math.Max(tx + S(20), info.Right), nr.Bottom - S(4));
                list.Add(new KeyValuePair<string, Rectangle>("np#found", foundR));
            }
            return list;
        }

        // for the tests: where a strip part is (Empty = not shown), and whether the strip is there at all
        internal Rectangle StripPartForTest(string key)
        {
            if (!npShown) return Rectangle.Empty;
            foreach (var kv in NpLayout(out _, out _)) if (kv.Key == key) return kv.Value;
            return Rectangle.Empty;
        }
        internal bool StripShownForTest => npShown;
        internal bool StripCompactForTest => npCompact;

        void DrawArt(Graphics g, Rectangle gr, Bitmap art, bool listen)
        {
            if (art != null)
            {
                var st = g.Save();
                using (var path = Theme.Round(gr, S(6))) g.SetClip(path, CombineMode.Intersect);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(art, gr);
                g.Restore(st);
                return;
            }
            Theme.Fill(g, gr, Theme.AccentSoft, S(6));
            if (listen) Icons.Shazam(g, RectangleF.Inflate(gr, -S(9), -S(9)), Theme.AccentText);
            else TextRenderer.DrawText(g, Theme.GMusic, fIconSmall, gr, Theme.AccentText, C);
        }

        void DrawShazamButton(Graphics g, Rectangle b, bool hot)
        {
            var c = new PointF(b.X + b.Width / 2f, b.Y + b.Height / 2f);
            float baseIcon = S(18);
            if (host.ShazamPhase == ShazamPhase.Listening)
            {
                double elapsed = PulseSecondsForTest ?? pulseClock.Elapsed.TotalSeconds;
                var st = ShazamPulse.Evaluate(elapsed);
                var gs = g.Save();
                try
                {
                    using (var clip = Theme.Round(NpRect, S(8))) g.SetClip(clip, CombineMode.Intersect);
                    float minR = S(11), maxR = S(22);
                    foreach (var ring in new[] { st.Ring0, st.Ring1 })
                    {
                        float rr = minR + (maxR - minR) * ring.Radius;
                        int fillA = (int)Math.Round((Theme.IsLight ? 52 : 42) * ring.Alpha);
                        int strokeA = (int)Math.Round((Theme.IsLight ? 165 : 150) * ring.Alpha);
                        if (fillA > 1)
                            using (var br = new SolidBrush(Color.FromArgb(fillA, Theme.Accent)))
                                g.FillEllipse(br, c.X - rr, c.Y - rr, rr * 2f, rr * 2f);
                        if (strokeA > 1)
                            using (var pen = new Pen(Color.FromArgb(strokeA, Theme.Accent), Math.Max(1.3f, s * 1.5f)))
                                g.DrawEllipse(pen, c.X - rr, c.Y - rr, rr * 2f, rr * 2f);
                    }
                    float discR = S(11.5f) * st.DiscScale;
                    Theme.Disc(g, c, discR, Theme.Accent);
                    float sz = baseIcon * st.GlyphScale;
                    Icons.Shazam(g, new RectangleF(c.X - sz / 2f, c.Y - sz / 2f, sz, sz), Theme.Ink);
                }
                finally { g.Restore(gs); }
                return;
            }
            if (hot) Theme.Fill(g, b, Theme.CardHover, S(6));
            Icons.Shazam(g, new RectangleF(c.X - baseIcon / 2f, c.Y - baseIcon / 2f, baseIcon, baseIcon), hot ? Theme.Text : Theme.Sub);
        }

        void DrawNowPlaying(Graphics g)
        {
            var np = host.ShowNowPlaying ? host.Media : null;
            var nr = NpRect;
            Theme.Fill(g, nr, Theme.CardSoft, S(8));
            Ux.Edge(g, nr, S(8), s);
            var buttons = NpLayout(out var info, out var art);
            var phase = host.ShazamPhase;
            var found = phase == ShazamPhase.Found ? host.ShazamFound : null;
            string message = phase == ShazamPhase.Listening ? "Listening..." : phase == ShazamPhase.Message ? host.ShazamMessage ?? "" : null;
            if (found != null)
            {
                bool fh = Hov("np#found");
                if (fh)
                {
                    var fRect = buttons.FirstOrDefault(kv => kv.Key == "np#found").Value;
                    if (!fRect.IsEmpty) Theme.Fill(g, fRect, Theme.CardHover, S(6));
                }
                DrawArt(g, art, found.Art, true);
                TextRenderer.DrawText(g, found.Title, fName, new Rectangle(info.X, nr.Y + S(7), info.Width, S(22)), fh ? Theme.AccentText : Theme.Text, L);
                string line2 = found.Artist;
                if (line2.Length > 0)
                    TextRenderer.DrawText(g, line2, fSmall, new Rectangle(info.X, nr.Y + S(28), info.Width, S(18)), Theme.Sub, L);
            }
            else if (np != null)
            {
                DrawArt(g, art, np.Art, false);
                string line1 = message ?? (np.Title.Length > 0 ? np.Title : np.Artist);
                string line2 = message != null ? (np.Title.Length > 0 ? np.Title : np.Artist) : np.Title.Length > 0 ? np.Artist : "";
                TextRenderer.DrawText(g, line1, fName, new Rectangle(info.X, nr.Y + S(7), info.Width, S(22)), Theme.Text, L);
                if (line2.Length > 0)
                    TextRenderer.DrawText(g, line2, fSmall, new Rectangle(info.X, nr.Y + S(28), info.Width, S(18)), Theme.Sub, L);
            }
            else
            {
                string text = message ?? "What song is this?";
                TextRenderer.DrawText(g, text, message != null ? fBody : fSmall, info, message != null ? Theme.Text : Theme.Dim, L);
            }
            foreach (var kv in buttons)
            {
                var b = kv.Value;
                bool h = Hov(kv.Key);
                switch (kv.Key)
                {
                    case "np#shz": DrawShazamButton(g, b, h); break;
                    case "np#yt":
                    case "np#sp":
                        Theme.Fill(g, b, h ? Theme.CardHover : Theme.Chip, S(6));
                        TextRenderer.DrawText(g, kv.Key == "np#yt" ? "YouTube" : "Spotify", fSmall, b, h ? Theme.Text : Theme.Sub, C);
                        break;
                    case "np#prev":
                    case "np#play":
                    case "np#next":
                        if (h) Theme.Fill(g, b, Theme.CardHover, S(6));
                        string glyph = kv.Key == "np#prev" ? Theme.GPrev : kv.Key == "np#next" ? Theme.GNext : np != null && np.Playing ? Theme.GPause : Theme.GPlay;
                        TextRenderer.DrawText(g, glyph, kv.Key == "np#play" ? fIcon : fIconSmall, b, h ? Theme.Text : Theme.Sub, C);
                        break;
                }
            }
        }

        internal string ShazamHoverLabelForTest =>
            !npShown || picking || songCardOpen || !Hov("np#shz") ? null
            : host.ShazamPhase == ShazamPhase.Listening ? "Cancel Shazam" : "Shazam";

        void DrawShazamTooltip(Graphics g)
        {
            string label = ShazamHoverLabelForTest;
            if (label == null) return;
            var btn = NpLayout(out _, out _).FirstOrDefault(kv => kv.Key == "np#shz").Value;
            if (btn.IsEmpty) return;
            int tw = TextRenderer.MeasureText(g, label, fSmall, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width + S(16);
            int th = S(24);
            int tx = Math.Max(Pad, Math.Min(W - Pad - tw, btn.X + (btn.Width - tw) / 2));
            int ty = Math.Min(Height - FooterH - th - S(4), btn.Bottom + S(4));
            var r = new Rectangle(tx, ty, tw, th);
            Theme.Fill(g, Rectangle.Inflate(r, S(2), S(2)), Theme.Shadow, S(8));
            Theme.Fill(g, r, Theme.MenuBack, S(6));
            Theme.Stroke(g, r, Theme.Border, S(6), Math.Max(1f, s));
            TextRenderer.DrawText(g, label, fSmall, r, Theme.Text, C);
        }

        // ------------------------------------------------------------ compact in-flyout "Song Found" card (Shazam style)
        int SongCardArtPx => S(76);
        int SongCardH => S(176);
        Rectangle SongCardRect => new Rectangle(Pad, TopPad, W - Pad * 2, SongCardH);
        Rectangle SongCardCloseRect { get { var r = SongCardRect; return new Rectangle(r.Right - S(10) - S(26), r.Y + S(8), S(26), S(26)); } }
        Rectangle SongCardBtn(int i)
        {
            var r = SongCardRect;
            int pad = S(14), gap = S(8), bw = (r.Width - pad * 2 - gap * 2) / 3, bh = S(32);
            return new Rectangle(r.X + pad + i * (bw + gap), r.Bottom - S(14) - bh, bw, bh);
        }

        void DisposeSongCardArt()
        {
            if (songCardArt != null) { var a = songCardArt; songCardArt = null; a.Dispose(); }
            songCardArtKey = null;
        }

        Bitmap SongCardCover(ShazamFind f)
        {
            if (f == null) return null;
            if (!string.IsNullOrEmpty(f.Key))
            {
                if (songCardArtKey != f.Key)
                {
                    DisposeSongCardArt();
                    songCardArtKey = f.Key;
                    try { songCardArt = ShazamHistory.LoadCover(f, SongCardArtPx); }
                    catch (Exception ex) { Log.Crash(ex); songCardArt = null; }
                }
                if (songCardArt != null) return songCardArt;
            }
            return f.Art;
        }

        void OpenSongCard()
        {
            if (host.ShazamPhase != ShazamPhase.Found || host.ShazamFound == null) return;
            if (picking) picking = false;
            songCardOpen = true;
            copied = false;
            copiedTimer.Stop();
            hover = null;
            Relayout();
        }

        void CloseSongCard(bool relayout)
        {
            if (!songCardOpen) { DisposeSongCardArt(); return; }
            songCardOpen = false;
            copied = false;
            copiedTimer.Stop();
            DisposeSongCardArt();
            hover = null;
            if (relayout) Relayout();
        }

        internal void OpenSongCardForTest(bool open) { if (open) OpenSongCard(); else CloseSongCard(true); }

        internal Rectangle SongCardPartForTest(string key)
        {
            if (!songCardOpen) return Rectangle.Empty;
            switch (key)
            {
                case "song#card": return SongCardRect;
                case "song#close": return SongCardCloseRect;
                case "song#yt": return SongCardBtn(0);
                case "song#sp": return SongCardBtn(1);
                case "song#copy": return SongCardBtn(2);
                default: return Rectangle.Empty;
            }
        }

        void DrawSongCard(Graphics g)
        {
            var found = host.ShazamFound;
            if (found == null) return;
            try
            {
                // dimmed scrim over flyout content behind the card
                using (var scrim = new SolidBrush(Color.FromArgb(Theme.IsLight ? 90 : 145, 0, 0, 0)))
                    g.FillRectangle(scrim, 0, 0, W, Height);

                var r = SongCardRect;
                Theme.Fill(g, Rectangle.Inflate(r, S(3), S(3)), Theme.Shadow, S(14));
                Theme.Fill(g, r, Theme.Card, S(12));
                Theme.Stroke(g, r, Theme.Border, S(12), Math.Max(1f, s));

                // header: mini Shazam mark + "Song found" + close button
                int pad = S(14);
                Icons.Shazam(g, new RectangleF(r.X + pad, r.Y + S(14), S(14), S(14)), Theme.AccentText);
                TextRenderer.DrawText(g, "Song found", fSmall, new Rectangle(r.X + pad + S(19), r.Y + S(11), r.Width - pad * 2 - S(50), S(20)), Theme.AccentText, L);

                var closeR = SongCardCloseRect;
                bool ch = Hov("song#close");
                if (ch) Theme.Fill(g, closeR, Theme.CardHover, S(6));
                float cx = closeR.X + closeR.Width / 2f, cy = closeR.Y + closeR.Height / 2f, cr = S(4.2f);
                using (var pen = new Pen(ch ? Theme.Text : Theme.Sub, Math.Max(1.5f, s * 1.5f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawLine(pen, cx - cr, cy - cr, cx + cr, cy + cr);
                    g.DrawLine(pen, cx + cr, cy - cr, cx - cr, cy + cr);
                }

                // cover art (or crisp vector Shazam badge fallback)
                var artR = new Rectangle(r.X + pad, r.Y + S(40), SongCardArtPx, SongCardArtPx);
                var cov = SongCardCover(found);
                if (cov != null)
                {
                    var st = g.Save();
                    try
                    {
                        using (var path = Theme.Round(artR, S(10))) g.SetClip(path, CombineMode.Intersect);
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(cov, artR);
                    }
                    finally { g.Restore(st); }
                    Ux.Edge(g, artR, S(10), s);
                }
                else
                {
                    Theme.Fill(g, artR, Theme.AccentSoft, S(10));
                    Ux.Edge(g, artR, S(10), s);
                    Icons.Shazam(g, RectangleF.Inflate(artR, -S(18), -S(18)), Theme.AccentText);
                }

                // bold title (up to 2 lines), muted artist, optional album
                int tx = artR.Right + S(12), tw = Math.Max(10, r.Right - pad - tx);
                const TextFormatFlags titleFlags = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
                int singleLineH = TextRenderer.MeasureText(g, "Ag", fCardTitle, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Height;
                int titleMeasureH = TextRenderer.MeasureText(g, found.Title, fCardTitle, new Size(tw, singleLineH * 2 + S(2)), titleFlags).Height;
                int titleH = Math.Min(singleLineH * 2 + S(2), Math.Max(singleLineH, titleMeasureH));
                bool hasAlbum = !string.IsNullOrWhiteSpace(found.Album);
                int artistH = S(19), albumH = hasAlbum ? S(17) : 0;
                int blockH = titleH + S(3) + (found.Artist.Length > 0 ? artistH : 0) + (hasAlbum ? S(2) + albumH : 0);
                int ty = artR.Y + Math.Max(0, (artR.Height - blockH) / 2);

                TextRenderer.DrawText(g, found.Title, fCardTitle, new Rectangle(tx, ty, tw, titleH), Theme.Text, titleFlags);
                ty += titleH + S(3);
                if (found.Artist.Length > 0)
                {
                    TextRenderer.DrawText(g, found.Artist, fBody, new Rectangle(tx, ty, tw, artistH), Theme.Sub, L);
                    ty += artistH + S(2);
                }
                if (hasAlbum)
                    TextRenderer.DrawText(g, found.Album, fSmall, new Rectangle(tx, ty, tw, albumH), Theme.Dim, L);

                // action buttons: YouTube, Spotify, Copy
                var acts = new[]
                {
                    new { Key = "song#yt", Label = "YouTube", Accent = false },
                    new { Key = "song#sp", Label = "Spotify", Accent = false },
                    new { Key = "song#copy", Label = copied ? "Copied" : "Copy", Accent = copied },
                };
                for (int i = 0; i < acts.Length; i++)
                {
                    var br = SongCardBtn(i);
                    bool h = Hov(acts[i].Key);
                    Color bg = acts[i].Accent ? Theme.AccentSoft : h ? Theme.CardHover : Theme.Chip;
                    Color fg = acts[i].Accent ? Theme.AccentText : h ? Theme.Text : Theme.Sub;
                    Theme.Fill(g, br, bg, S(8));
                    Ux.Edge(g, br, S(8), s);
                    TextRenderer.DrawText(g, acts[i].Label, fSmall, br, fg, C);
                }
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        static string Pct(float v) => ((int)Math.Round(v * 100)).ToString();

        static readonly ImageAttributes Faded = MakeFaded();
        static ImageAttributes MakeFaded()
        {
            var ia = new ImageAttributes();
            ia.SetColorMatrix(new ColorMatrix { Matrix33 = 0.35f });
            return ia;
        }

        void DrawApp(Graphics g, Row r)
        {
            var a = r.A;
            bool ih = Hov(r.Key + "#icon");
            if (ih) Theme.Fill(g, Rectangle.Inflate(r.Icon, S(5), S(5)), Theme.CardHover, S(5));
            if (a.Icon != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                if (a.Muted) g.DrawImage(a.Icon, r.Icon, 0, 0, a.Icon.Width, a.Icon.Height, GraphicsUnit.Pixel, Faded);
                else g.DrawImage(a.Icon, r.Icon);
            }
            else TextRenderer.DrawText(g, a.System ? Theme.GSystem : Theme.GApp, fIconSmall, Rectangle.Inflate(r.Icon, S(2), S(2)), a.Muted ? Theme.Dim : Theme.Sub, C);
            if (a.Muted)
            {
                var mc = new PointF(r.Icon.Right - S(1), r.Icon.Bottom - S(1));
                Theme.Disc(g, mc, S(6), Theme.Card);
                TextRenderer.DrawText(g, Theme.GMute, fIconTiny, new Rectangle((int)mc.X - S(6), (int)mc.Y - S(6), S(12), S(12)), Theme.Sub, C);
            }
            var nameR = Rectangle.FromLTRB(r.R.X + S(84), r.R.Y, r.Zone.X - S(4), r.R.Bottom);
            TextRenderer.DrawText(g, a.Name, fBody, nameR, a.Muted ? Theme.Dim : a.Active ? Theme.Text : Theme.Sub, L);
            DrawSlider(g, r.Zone, a.Vol, a.Muted, Hov(r.Key + "#slider"), drag != null && drag.Key == r.Key);
            TextRenderer.DrawText(g, Pct(a.Vol), fNum, r.Num, a.Muted ? Theme.Dim : Theme.Sub, R);
        }

        RectangleF TrackOf(Rectangle zone)
        {
            float th = Math.Max(2, S(4));
            return new RectangleF(zone.X + S(10), zone.Y + zone.Height / 2f - th / 2, Math.Max(1, zone.Width - S(20)), th);
        }

        void DrawSlider(Graphics g, Rectangle zone, float v, bool muted, bool hot, bool pressed)
        {
            var t = TrackOf(zone);
            v = Math.Max(0, Math.Min(1, v));
            Theme.Fill(g, t, Theme.Track, t.Height / 2);
            float x = t.X + t.Width * v;
            if (x - t.X >= 1) Theme.Fill(g, new RectangleF(t.X, t.Y, x - t.X, t.Height), muted ? Theme.Dim : Theme.Accent, t.Height / 2);
            var c = new PointF(x, t.Y + t.Height / 2);
            Theme.Disc(g, c, S(9.5f), Theme.ThumbEdge);
            Theme.Disc(g, c, S(8.5f), Theme.ThumbOuter);
            Theme.Disc(g, c, pressed ? S(4.5f) : hot ? S(6.5f) : S(5.5f), muted ? Theme.Sub : hot && !pressed ? Theme.AccentHover : Theme.Accent);
        }

        // ------------------------------------------------------------ hit testing
        string HitKey(Point p, out Row row)
        {
            row = null;
            if (songCardOpen)
            {
                if (!SongCardRect.Contains(p)) return "song#out";
                if (SongCardCloseRect.Contains(p)) return "song#close";
                if (SongCardBtn(0).Contains(p)) return "song#yt";
                if (SongCardBtn(1).Contains(p)) return "song#sp";
                if (SongCardBtn(2).Contains(p)) return "song#copy";
                return "song#card";
            }
            if (picking)
            {
                if (!PickRect.Contains(p)) return MicInfo.Contains(p) ? "micinfo#" : "pickout#";
                for (int i = 0; i < host.Snap.Inputs.Count; i++) if (PickRow(i).Contains(p)) return "pick#" + i;
                if (PickSettings.Contains(p)) return "pick#settings";
                return "pick#";
            }
            if (GearRect.Contains(p)) return "gear#";
            if (host.MicOn && p.Y >= Height - FooterH)
            {
                if (MicBtn.Contains(p)) return "mic#";
                if (Rectangle.Inflate(MicTestBtn, S(3), S(5)).Contains(p)) return "mictest#";
                if (MicInfo.Contains(p)) return "micinfo#";
                return null;
            }
            if (npShown)
            {
                var nr = NpRect;
                if (nr.Contains(p))
                {
                    foreach (var kv in NpLayout(out _, out _)) if (kv.Value.Contains(p)) return kv.Key;
                    return null;
                }
            }
            if (p.Y < ListTop || p.Y >= ListTop + viewH) return null;
            if (foldAnim.Enabled) return null;   // no clicks on rows while they slide
            foreach (var r in rows)
            {
                if (!r.R.Contains(p)) continue;
                row = r;
                if (r.K == RK.Empty) return null;
                if (Rectangle.Inflate(r.Zone, S(4), S(4)).Contains(p)) return r.Key + "#slider";
                if (r.K == RK.Device)
                {
                    if (r.Mute.Contains(p)) return r.Key + "#mute";
                    if (!r.Fold.IsEmpty && Rectangle.Inflate(r.Fold, S(3), S(3)).Contains(p)) return r.Key + "#fold";
                    if (!r.Chip.IsEmpty && Rectangle.Inflate(r.Chip, S(2), S(4)).Contains(p)) return r.Key + "#chip";
                    return r.Key + "#row";
                }
                if (Rectangle.Inflate(r.Icon, S(6), S(8)).Contains(p)) return r.Key + "#icon";
                return r.Key + "#row";
            }
            return null;
        }

        bool Clickable(string key, Row r)
        {
            if (key == null) return false;
            if (key == "song#card" || key == "song#out") return false;
            if (key.StartsWith("song#")) return true;
            if (key == "pick#" || key == "pickout#") return false;
            if (key.StartsWith("pick#")) return true;
            if (key == "micinfo#") return host.Snap.Inputs.Count > 0 || host.Mic != null;
            if (key.StartsWith("mic")) return host.Mic != null;
            if (key.EndsWith("#row")) return r != null && r.K == RK.Device && !r.Default;
            return true;
        }

        // ------------------------------------------------------------ mouse
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (drag != null) { ApplyDrag(e.X, false); return; }
            string k = HitKey(e.Location, out var row);
            if (k != hover) { hover = k; Invalidate(); }
            Cursor = Clickable(k, row) ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hover != null && drag == null) { hover = null; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            focusVisible = false;
            string k = HitKey(e.Location, out var row);
            pressKey = k;
            if (e.Button == MouseButtons.Left && k != null && k.EndsWith("#slider") && row != null)
            {
                drag = new Drag { Dev = row.D.Id, App = row.A?.Key, Track = TrackOf(row.Zone), Key = row.Key };
                focusKey = row.Key;
                Capture = true;
                ApplyDrag(e.X, false);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (drag != null)
            {
                ApplyDrag(e.X, true);
                drag = null;
                Capture = false;
                hover = HitKey(e.Location, out _);
                Invalidate();
                return;
            }
            string k = HitKey(e.Location, out var row);
            if (k == null || k != pressKey) return;
            if (e.Button == MouseButtons.Right)
            {
                if (k.StartsWith("mic") || k.StartsWith("pick") || k.StartsWith("song#")) return;
                if (row?.K == RK.Device) host.ShowDeviceMenu(row.D, PointToScreen(e.Location));
                else if (row?.K == RK.App) host.ShowAppMenu(row.D, row.A, PointToScreen(e.Location));
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            var hit = host.ShazamPhase == ShazamPhase.Found ? host.ShazamFound : null;
            if (k == "song#out" || k == "song#close") { CloseSongCard(true); return; }
            if (k == "song#yt") { if (hit != null) try { host.OpenLink(hit.YouTubeUrl); } catch (Exception ex) { Log.Crash(ex); } return; }
            if (k == "song#sp") { if (hit != null) try { host.OpenLink(hit.SpotifyUrl); } catch (Exception ex) { Log.Crash(ex); } return; }
            if (k == "song#copy")
            {
                if (hit != null)
                {
                    try { host.CopyText(hit.CopyText); copied = true; copiedTimer.Stop(); copiedTimer.Start(); Invalidate(SongCardRect); }
                    catch (Exception ex) { Log.Crash(ex); }
                }
                return;
            }
            if (k == "gear#") { host.OpenMain(null, null); return; }
            if (k == "pickout#") { OpenPicker(false); return; }
            if (k == "pick#settings") { OpenPicker(false); host.OpenMain("Inputs", null); return; }
            if (k.StartsWith("pick#"))
            {
                if (int.TryParse(k.Substring(5), out int pi) && pi < host.Snap.Inputs.Count) host.SetDefaultInput(host.Snap.Inputs[pi].Id);
                OpenPicker(false);
                return;
            }
            if (k == "micinfo#") { OpenPicker(!picking); return; }
            if (k == "mic#") { host.MicMute(); Invalidate(); return; }
            if (k == "mictest#") { if (host.Mic != null) { micShown = 0; host.MicTest(!host.MicTesting); } Invalidate(); return; }
            if (k == "np#prev") { host.MediaCommand(2); return; }
            if (k == "np#play") { host.MediaCommand(0); if (host.Media != null) host.Media.Playing = !host.Media.Playing; Invalidate(); return; }
            if (k == "np#next") { host.MediaCommand(1); return; }
            if (k == "np#shz") { host.ShazamClick(); Invalidate(); return; }
            if (k == "np#yt") { if (hit != null) try { host.OpenLink(hit.YouTubeUrl); } catch (Exception ex) { Log.Crash(ex); } return; }
            if (k == "np#sp") { if (hit != null) try { host.OpenLink(hit.SpotifyUrl); } catch (Exception ex) { Log.Crash(ex); } return; }
            if (k == "np#found") { OpenSongCard(); return; }
            if (row == null) return;
            if (k.EndsWith("#mute")) host.DeviceMute(row.D.Id, !row.D.Muted);
            else if (k.EndsWith("#chip")) TogglePeek(row.D.Id);
            else if (k.EndsWith("#fold")) { ToggleMinimal(); return; }
            else if (k.EndsWith("#icon") && row.A != null) host.AppMute(row.D.Id, row.A.Key, !row.A.Muted);
            else if (k.EndsWith("#row") && row.K == RK.Device && !row.Default) MakeDefault(row.D.Id);
            Invalidate();
        }

        public void TogglePeek(string devId)
        {
            if (!peeked.Remove(devId)) peeked.Add(devId);
            Relayout();
        }

        public bool IsPeeked(string devId) => peeked.Contains(devId);

        void MakeDefault(string id)
        {
            peeked.Remove(id);
            host.SetDefault(id);
            focusKey = "d|" + id;
            Relayout();
        }

        int dragX;
        readonly WheelSteps wheel = new WheelSteps();

        void ApplyDrag(int mx, bool final)
        {
            dragX = mx;
            var t = drag.Track;
            float v = (float)Math.Round(Math.Max(0, Math.Min(1, (mx - t.X) / t.Width)) * 100) / 100f;
            if (drag.App == null) host.DeviceVolume(drag.Dev, v, final);
            else host.AppVolume(drag.Dev, drag.App, v, final);
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (picking || songCardOpen) return;
            HitKey(e.Location, out var row);
            if (row != null && row.K != RK.Empty)
            {
                int notches = wheel.Take(row.Key, e.Delta);
                if (notches != 0) Nudge(row, notches * host.S.ScrollStep);
                return;
            }
            if (contentH > viewH)
            {
                // the real delta, so a touchpad scrolls by the pixel
                scrollGoal = Math.Max(0, Math.Min(contentH - viewH, scrollGoal - e.Delta * S(40) / 120f));
                if (!scrollAnim.Enabled) { scrollPos = scroll; scrollAnim.Start(); }
            }
        }

        void Nudge(Row r, int pct)
        {
            float cur = r.A != null ? r.A.Vol : r.D.Vol;
            float v = Math.Max(0, Math.Min(1, (float)Math.Round(cur * 100 + pct) / 100f));
            if (r.A != null) host.AppVolume(r.D.Id, r.A.Key, v, true);
            else host.DeviceVolume(r.D.Id, v, true);
            Invalidate();
        }

        // ------------------------------------------------------------ keyboard
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            Keys k = keyData & Keys.KeyCode;
            bool shift = (keyData & Keys.Shift) != 0;
            var focusables = rows.Where(r => r.K != RK.Empty).ToList();
            int idx = focusables.FindIndex(r => r.Key == focusKey);
            Row cur = idx >= 0 ? focusables[idx] : null;

            if (songCardOpen)
            {
                if (k == Keys.Escape) { CloseSongCard(true); return true; }
                if (k == Keys.Up || k == Keys.Down || k == Keys.Left || k == Keys.Right || k == Keys.Enter || k == Keys.Tab || k == Keys.Space) return true;
            }
            if (picking)
            {
                if (k == Keys.Escape) { OpenPicker(false); return true; }
                if (k == Keys.Up || k == Keys.Down || k == Keys.Enter || k == Keys.Tab) return true;
            }
            switch (k)
            {
                case Keys.Escape: HidePanel(); return true;
                case Keys.Up: case Keys.Down: case Keys.Tab:
                    if (focusables.Count == 0) return true;
                    int dir = k == Keys.Up || (k == Keys.Tab && shift) ? -1 : 1;
                    idx = idx < 0 ? (dir > 0 ? 0 : focusables.Count - 1) : (idx + dir + focusables.Count) % focusables.Count;
                    focusKey = focusables[idx].Key;
                    focusVisible = true;
                    EnsureVisible(focusables[idx]);
                    Invalidate();
                    return true;
                case Keys.Left: case Keys.Right: case Keys.PageUp: case Keys.PageDown:
                    if (cur == null) { cur = focusables.FirstOrDefault(r => r.Default) ?? focusables.FirstOrDefault(); if (cur == null) return true; focusKey = cur.Key; }
                    focusVisible = true;
                    int step = k == Keys.PageUp || k == Keys.PageDown || shift ? 10 : host.S.ScrollStep;
                    Nudge(cur, k == Keys.Left || k == Keys.PageDown ? -step : step);
                    return true;
                case Keys.Enter:
                    if (cur == null) return true;
                    if (cur.K == RK.Device && shift) { if (!cur.Default && cur.AppCount > 0) TogglePeek(cur.D.Id); }
                    else if (cur.K == RK.Device) { if (!cur.Default) MakeDefault(cur.D.Id); else if (othersExist) ToggleMinimal(); }
                    else host.AppMute(cur.D.Id, cur.A.Key, !cur.A.Muted);
                    Invalidate();
                    return true;
                case Keys.Space: case Keys.M:
                    if (cur == null) return true;
                    if (cur.K == RK.Device) host.DeviceMute(cur.D.Id, !cur.D.Muted);
                    else host.AppMute(cur.D.Id, cur.A.Key, !cur.A.Muted);
                    Invalidate();
                    return true;
                case Keys.Apps:
                    if (cur == null) return true;
                    var pt = PointToScreen(new Point(cur.R.X + S(40), cur.R.Bottom));
                    if (cur.K == RK.Device) host.ShowDeviceMenu(cur.D, pt); else host.ShowAppMenu(cur.D, cur.A, pt);
                    return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        void EnsureVisible(Row r)
        {
            int top = r.R.Top - ListTop, bottom = r.R.Bottom - ListTop;
            if (top < 0) { scroll += top; Relayout(); }
            else if (bottom > viewH) { scroll += bottom - viewH; Relayout(); }
        }
    }
}
