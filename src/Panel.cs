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
        void SetZoom(int percent);      // Ctrl + and Ctrl -, or its corner dragged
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
        bool ShazamWaiting { get; }     // listening, but no music yet
        float ShazamLevel { get; }      // how loud it is right now (RMS)
        void ShazamDismiss();           // the song or the message is closed
        void ShazamTouch();             // the card's 10 seconds start over
        void SaveSongService();
        // the live part in the app sliders, and dragging an app to an output
        float AppLevel(string key);     // of an app on the current output, 0..1
        bool CanMoveApps { get; }       // false where Windows doesn't allow it
        void MoveApp(string key, string deviceId);   // null = follow the current output
        void OpenLink(string url);
        void CopyText(string text);
    }

    // This file: where everything is, what a click hits, the mouse and the keyboard. How it looks is in PanelPaint.cs.
    partial class EchoaPanel : Form
    {
        enum RK { Device, App, Empty, Others }

        class Row
        {
            public RK K;
            public DevSnap D;         // null on the "Other outputs" line
            public AppSnap A;
            public bool Default, Open;
            public int AppCount;
            // Clip: visible part while folding (Empty = all). Chip: the "2 apps" part of the small line, opens them. Text: the small
            // line up to there. Track: the slider's line itself; Zone: where it can be grabbed
            public Rectangle R, Icon, Mute, Zone, Num, Chip, ChipHit, Clip, Batt, Text;
            public RectangleF Track;
            public string Sub = "";
            public string Key;

            public void Move(int dy)
            {
                R.Offset(0, dy); Icon.Offset(0, dy); Mute.Offset(0, dy); Zone.Offset(0, dy); Num.Offset(0, dy); Text.Offset(0, dy); Track.Offset(0, dy);
                if (!Chip.IsEmpty) { Chip.Offset(0, dy); ChipHit.Offset(0, dy); }
                if (!Batt.IsEmpty) Batt.Offset(0, dy);
            }
        }

        // an output with its apps: a card when it is the current one or opened, and what an app can be dropped on
        class Group { public DevSnap D; public Rectangle R, Clip; public bool Default, Card; }

        class Drag { public string Dev, App; public RectangleF Track; public string Key; public float Knob; }

        readonly IPanelHost host;
        float s;
        Font fName, fCardTitle, fBody, fSmall, fNum, fIcon, fIconSmall, fIconTiny, fFooter, fCur, fBig, fSub;
        readonly List<Row> rows = new List<Row>();
        readonly List<Group> groups = new List<Group>();
        readonly HashSet<string> peeked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly FrameTimer anim;
        readonly FrameTimer closeAnim = new FrameTimer();
        readonly Stopwatch animClock = new Stopwatch();
        readonly Stopwatch closeClock = new Stopwatch();
        bool animLease, closeLease, scrollLease, foldLease;
        float closeFromOpacity = 1f;
        int closeFromTop;
        string hover, pressKey, focusKey;
        bool mouseDownHeld;
        bool pointerInList;
        bool focusVisible, anchorBottom = true, anchorLeft;
        Drag drag;
        int scroll, contentH, viewH;
        // smooth momentum scrolling (~120 fps while active, 0% CPU when settled)
        float scrollPos, scrollGoal;
        readonly FrameTimer scrollAnim = new FrameTimer();
        readonly Stopwatch scrollClock = new Stopwatch();
        long scrollLastTicks, scrollWakeUntilMs;
        DateTime animStart;
        int animTarget, animFrom;
        // minimal mode fold
        float expand = 1, foldFrom, foldTo;
        readonly FrameTimer foldAnim = new FrameTimer();
        readonly Stopwatch foldClock = new Stopwatch();
        double foldMs;
        bool othersExist;
        int othersCount;
        public bool SuppressHide;
        public DateTime LastHidden = DateTime.MinValue;

        int S(float v) => (int)Math.Round(v * s);
        int W => S(380);
        int Pad => S(10);
        int TopPad => Pad;
        int HeadH => S(84);
        int OtherH => S(50);
        int AppH => S(34);
        int NoteH => S(17);             // the line under an app that has something to say
        int EmptyH => S(32);
        int OthersH => S(30);
        int CardPadB => S(8);
        int Gap => S(8);
        int BarH => S(44);
        int FooterH => BarH + Pad;      // the bottom bar and the edge below it
        Rectangle Bar => new Rectangle(Pad, Height - FooterH, W - Pad * 2, BarH);
        public int IconPx => (int)Math.Round(20 * Dpi.Highest() / 96f * Theme.Zoom);
        public int ArtPx => (int)Math.Round(40 * Dpi.Highest() / 96f * Theme.Zoom);
        bool npShown;
        bool npCompact;
        int StripH => cardT > 0 ? (int)Math.Round(S(60) + (S(170) - S(60)) * cardT) : npCompact ? S(40) : S(60);
        int NpH => npShown ? StripH + Gap : 0;
        int ListTop => TopPad + NpH;
        Rectangle NpRect => new Rectangle(Pad, TopPad, W - Pad * 2, StripH);
        readonly FrameTimer pulse = new FrameTimer();
        readonly Stopwatch pulseClock = new Stopwatch();
        readonly Timer copiedTimer = new Timer { Interval = 1500 };
        bool copied;
        bool songCardOpen;
        ShazamFind cardFor;             // the find the card opened for by itself
        float cardT, cardFrom;          // 0 = the bar, 1 = the card
        readonly FrameTimer cardAnim = new FrameTimer();
        readonly Stopwatch cardClock = new Stopwatch();
        bool cardLease;
        float heard;                    // the rings' size, from the real sound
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

            MakeFonts();

            scrollAnim.Tick += (o, e) => ScrollTick();
            anim = new FrameTimer();
            anim.Tick += (o, e) => AnimTick();
            closeAnim.Tick += (o, e) => CloseTick();
            foldAnim.Tick += (o, e) => FoldTick();
            carryTimer.Tick += (o, e) => { try { CarryTick(); } catch (Exception ex) { carryTimer.Stop(); Log.Crash(ex); } };
            cardAnim.Tick += (o, e) => CardTick();
            pulse.Tick += (o, e) =>
            {
                float l = host.ShazamLevel, v = l <= 0 ? 0 : Motion.Clamp01((float)(20 * Math.Log10(l) + 50) / 40);
                heard = v > heard ? v : Math.Max(v, heard - .04f);
                if (!Visible || host.ShazamPhase != ShazamPhase.Listening) { SyncPulseTimer(); if (Visible) Invalidate(NpRect); return; }
                Invalidate(NpRect);
            };
            tipTimer.Tick += (o, e) => { tipTimer.Stop(); tipDue = true; if (Visible) Invalidate(); };
            copiedTimer.Tick += (o, e) =>
            {
                copiedTimer.Stop();
                copied = false;
                if (Visible) Invalidate(NpRect);
            };

            Size = new Size(W, S(200));
            var _ = Handle;   // create the window now so the first open is instant
        }

        int dpi = Dpi.At(Point.Empty);   // of the screen it opens on
        // the scale (screen DPI times the Size picked in Settings) and the fonts made for it
        void MakeFonts()
        {
            s = dpi / 96f * Theme.Zoom;
            using (Theme.ForScreen(dpi)) MakeFontsNow();
        }

        void MakeFontsNow()
        {
            fName = Theme.UiSemi(10f);
            fCardTitle = Theme.UiSemi(11f);
            fBody = Theme.Ui(9.5f);
            fSmall = Theme.Ui(8.5f);
            fNum = Theme.Ui(9f);
            fFooter = Theme.Ui(9f);
            fIcon = Theme.IconOf(13f);
            fIconSmall = Theme.IconOf(11f);
            fIconTiny = Theme.IconOf(6.5f);
            fCur = Theme.UiSemi(12f);
            fBig = Theme.UiSemi(19.5f);     // 26 px
            fSub = Theme.Ui(8f);
        }

        // another size: new fonts and measures, laid out again where it stands. The corner by the taskbar keeps its place.
        public void Rescale()
        {
            float was = s, down = scroll / s, look = stretch;
            var old = new[] { fName, fCardTitle, fBody, fSmall, fNum, fFooter, fIcon, fIconSmall, fIconTiny, fCur, fBig, fSub };
            MakeFonts();
            foreach (var f in old) f?.Dispose();
            EndTip(); levels.Clear(); glideFrom.Clear();
            drag = null; carry = null; pressKey = null; mouseDownHeld = false;
            scrollAnim.Stop(); SetLease(ref scrollLease, false);
            bool open = Visible && !leaving;
            Point fixedAt = new Point(anchorLeft ? Left : Right, anchorBottom ? Bottom : Top);
            scroll = 0;
            Relayout();
            if (open)
            {
                scroll = (int)Math.Round(down * s); Relayout();
                var to = new Point(anchorLeft ? fixedAt.X : fixedAt.X - Width, anchorBottom ? fixedAt.Y - Height : fixedAt.Y);
                animFrom = animTarget = to.Y;
                Location = to;
                if (Staged)
                {
                    // it grows out of the size it had, or the one the hand gave it
                    glass.Hub.Forget(this);
                    Glaze.StartFrom(this, "open", 1);
                    Glaze.StartFrom(this, "cover", coverLit);
                    Glaze.StartFrom(this, "stretch", look * was / s);
                    glass.Hub.Raise();
                }
                hover = null;
                NoteSize();
            }
            stretch = 1;
            Invalidate();
        }

        static void SetLease(ref bool held, bool want)
        {
            if (want && !held) { held = true; Motion.BeginExternalAnimation(); }
            else if (!want && held) { held = false; Motion.EndExternalAnimation(); }
        }

        void StopPanelTimers()
        {
            anim.Stop(); animClock.Reset(); SetLease(ref animLease, false);
            closeAnim.Stop(); closeClock.Reset(); SetLease(ref closeLease, false);
            scrollAnim.Stop(); SetLease(ref scrollLease, false);
            foldAnim.Stop(); foldClock.Reset(); SetLease(ref foldLease, false);
            carryTimer.Stop();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                if (!Menus.Win11) cp.ClassStyle |= 0x20000;   // CS_DROPSHADOW; Windows 11 gives a rounded window its own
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
                int round = Staged ? 1 : 2; Native.DwmSetWindowAttribute(Handle, 33, ref round, 4);   // rounded corners (Win11)
                int dark = Theme.IsLight ? 0 : 1; Native.DwmSetWindowAttribute(Handle, 20, ref dark, 4);
                int border = Staged ? unchecked((int)0xFFFFFFFE) : Theme.ColorRef(Theme.Border);      // none at all under the glass
                Native.DwmSetWindowAttribute(Handle, 34, ref border, 4);
            }
            catch { }
        }

        public void ApplyTheme()
        {
            BackColor = Theme.Bg;
            ApplyFrame();
            Invalidate();
        }

        // ------------------------------------------------------------ layout
        bool DeviceShown(DevSnap d, string def) =>
            d.Id == def || !(host.S.Devices.TryGetValue(d.Id, out var p) && p.Hidden);

        // pinned apps first, in pin order; the others stay as they were
        List<AppSnap> VisibleApps(DevSnap d) => d.Apps.Where(a => !host.S.HiddenApps.ContainsKey(a.Exe) && !Idle(a)).OrderBy(a => PinPlace(a.Exe)).ThenBy(a => playing.Contains(a.Key) ? 0 : 1).ToList();
        // what was playing as it opened comes first, and stays there: nothing jumps under the mouse
        readonly HashSet<string> playing = new HashSet<string>();
        // Windows' own sound helper is no app he opened: it is there only while sound goes through it, and then it can be muted
        bool Idle(AppSnap a) => a.Exe == "audiodg.exe" && !a.Active && !playing.Contains(a.Key) && PinPlace(a.Exe) == int.MaxValue;
        int PinPlace(string exe)
        {
            int i = host.S.Pinned.FindIndex(p => string.Equals(p, exe, StringComparison.OrdinalIgnoreCase));
            return i < 0 ? int.MaxValue : i;
        }

        const string OthersKey = "o|";
        bool Folded => host.S.SimpleFlyout && !(carry != null && carry.Live);   // while an app is dragged every output is there to drop it on

        // The current output with its apps on a card, always first; then the "Other outputs" line and the others in Windows' order.
        void BuildRows()
        {
            rows.Clear();
            groups.Clear();
            var snap = host.Snap;
            if (!foldAnim.Enabled) expand = Folded ? 0 : 1;
            var cur = snap.Devices.FirstOrDefault(d => d.Id == snap.DefaultId);
            var others = snap.Devices.Where(d => d != cur && DeviceShown(d, snap.DefaultId)).ToList();
            othersCount = others.Count;
            othersExist = others.Count > 0;
            int x = Pad, w = W - Pad * 2, y = 0;
            void Add(DevSnap d, bool def)
            {
                var apps = VisibleApps(d);
                bool open = def || (peeked.Contains(d.Id) && apps.Count > 0);
                int gy = y, h = def ? HeadH : OtherH;
                rows.Add(new Row { K = RK.Device, D = d, Default = def, Open = open, AppCount = apps.Count, Key = "d|" + d.Id, R = new Rectangle(x, y, w, h) });
                y += h;
                if (open)
                {
                    if (apps.Count == 0) { rows.Add(new Row { K = RK.Empty, D = d, Key = "e|" + d.Id, R = new Rectangle(x, y, w, EmptyH) }); y += EmptyH; }
                    foreach (var a in apps)
                    {
                        int ah = AppH + (a.Note != null ? NoteH : 0);
                        rows.Add(new Row { K = RK.App, D = d, A = a, Default = def, Key = "a|" + d.Id + "|" + a.Key, R = new Rectangle(x, y, w, ah) });
                        y += ah;
                    }
                    y += CardPadB;
                }
                groups.Add(new Group { D = d, R = new Rectangle(x, gy, w, y - gy), Default = def, Card = open });
            }
            if (cur != null) Add(cur, true);
            if (cur != null && othersExist)
            {
                y += S(4);
                rows.Add(new Row { K = RK.Others, Key = OthersKey, R = new Rectangle(x, y, w, OthersH) });
                y += OthersH;
            }
            float f = cur == null ? 1 : expand;
            if (f > 0.001f)
            {
                int top = y, firstRow = rows.Count, firstGroup = groups.Count;
                foreach (var d in others) Add(d, false);
                if (f < 1)
                {
                    var clip = new Rectangle(0, top, W, (int)Math.Round((y - top) * f));
                    for (int i = firstRow; i < rows.Count; i++) rows[i].Clip = clip;
                    for (int i = firstGroup; i < groups.Count; i++) groups[i].Clip = clip;
                    y = clip.Bottom;
                }
            }
            contentH = rows.Count == 0 ? S(72) : y;
        }

        Rectangle Box(float cx, int cy, int size) => new Rectangle(S(cx) - size / 2, cy - size / 2, size, size);
        // a slider's line on whole pixels, so its edges stay sharp at 125 and 150 percent
        RectangleF TrackAt(float x0, float x1, int cy, float thick)
        {
            int th = Math.Max(2, S(thick));
            return new RectangleF(S(x0), cy - th / 2, S(x1) - S(x0), th);
        }
        Rectangle Grab(RectangleF t, int cy, int h) => new Rectangle((int)t.X - S(6), cy - h / 2, (int)t.Width + S(12), h);

        // x positions are measured from the flyout's left edge, at 100%
        void PlaceParts(int dy)
        {
            foreach (var r in rows)
            {
                r.R.Offset(0, dy);
                if (!r.Clip.IsEmpty) r.Clip.Offset(0, dy);
                var b = r.R;
                if (r.K == RK.Device && r.Default)
                {
                    int line = b.Y + S(64);
                    r.Icon = Box(34, b.Y + S(28), S(22));
                    r.Mute = Box(34, line, S(28));
                    r.Track = TrackAt(54, 358, line, 6);
                    r.Zone = Grab(r.Track, line, S(32));
                    r.Num = Rectangle.FromLTRB(S(296), b.Y + S(10), S(358), b.Y + S(46));
                    r.Text = Rectangle.FromLTRB(S(54), b.Y + S(31), S(292), b.Y + S(47));
                    r.Sub = SubOf(r.D);
                    PlaceBattery(r, r.Text.X + (r.Sub.Length > 0 ? Ux.TextW(r.Sub, fSmall) + S(8) : 0), fSmall);
                    if (!r.Batt.IsEmpty) r.Text.Width = Math.Max(0, r.Batt.X - S(6) - r.Text.X);
                }
                else if (r.K == RK.Device)
                {
                    int mid = b.Y + b.Height / 2;
                    if (r.Open) mid = b.Y + OtherH / 2;
                    r.Icon = Box(34, mid, S(20));
                    r.Mute = Box(202, mid, S(26));
                    r.Track = TrackAt(220, 320, mid, 3);
                    r.Zone = Grab(r.Track, mid, S(32));
                    r.Num = Rectangle.FromLTRB(S(326), mid - S(12), S(358), mid + S(12));
                    r.Text = Rectangle.FromLTRB(S(54), b.Y + S(26), S(188), b.Y + S(44));
                    r.Sub = SubOf(r.D);
                    // with a battery there is no room for "Bluetooth" too, and only headphones that say so have one
                    PlaceBattery(r, r.Text.X, fSub);
                    if (!r.Batt.IsEmpty) { r.Sub = ""; r.Text.X = r.Batt.Right; r.Text.Width = S(188) - r.Text.X; }
                    r.Chip = Rectangle.Empty;
                    if (r.AppCount > 0)
                    {
                        // a pill of its own beside the small line; what can be clicked is the whole height of the row around it,
                        // at least 90 wide, except the name, which switches to the output
                        int cw = Ux.TextW(ChipText(r.AppCount), fSub) + S(28), sw = r.Sub.Length > 0 ? Ux.TextW(r.Sub, fSub) + S(4) : 0;
                        int end = S(188), left = Math.Min(r.Text.X + (sw > 0 || !r.Batt.IsEmpty ? sw : -S(9)), end - cw);
                        r.Chip = new Rectangle(left, r.Text.Y + (r.Text.Height - S(20)) / 2, cw, S(20));
                        r.ChipHit = Rectangle.FromLTRB(Math.Min(left - S(4), end - S(90)), b.Y, end, b.Y + OtherH);
                        r.Text.Width = Math.Max(0, left - r.Text.X);
                    }
                }
                else if (r.K == RK.App)
                {
                    int mid = b.Y + AppH / 2;
                    r.Icon = Box(34, mid, S(20));
                    r.Text = Rectangle.FromLTRB(S(54), b.Y, S(188), b.Y + AppH);
                    r.Track = TrackAt(196, 320, mid, 3);
                    r.Zone = Grab(r.Track, mid, S(32));
                    r.Num = Rectangle.FromLTRB(S(326), mid - S(12), S(358), mid + S(12));
                }
            }
            foreach (var g in groups) { g.R.Offset(0, dy); if (!g.Clip.IsEmpty) g.Clip.Offset(0, dy); }
        }

        string SubOf(DevSnap d)
        {
            string sub = d.Sub ?? "";
            if (host.S.Devices.TryGetValue(d.Id, out var pr) && pr.Hidden) sub = sub.Length > 0 ? sub + " \u00B7 hidden" : "hidden";
            return sub;
        }

        void PlaceBattery(Row r, int x, Font f)
        {
            r.Batt = r.D.Battery < 0 ? Rectangle.Empty
                : new Rectangle(x, r.Text.Y, S(26) + (r.D.BatteryCharging ? S(8) : 0) + Ux.TextW(r.D.Battery + "%", f), r.Text.Height);
        }

        static string ChipText(int n) => n == 1 ? "1 app" : n + " apps";
        internal static string OthersText(int n, bool open) => open ? "Other outputs" : n == 1 ? "1 other output" : n + " other outputs";

        // the room on its screen, without the taskbar even when that hides itself. Asked once when it opens, so a bar that
        // hides meanwhile doesn't move it.
        WorkAreas.Area area = WorkAreas.At(Point.Empty);

        void SyncPulseTimer()
        {
            bool want = Visible && host.ShazamPhase == ShazamPhase.Listening;
            if (want && !pulse.Enabled) { pulseClock.Restart(); pulse.Start(); }
            else if (!want && pulse.Enabled) { pulse.Stop(); pulseClock.Reset(); }
        }

        public void Relayout()
        {
            var phase = host.ShazamPhase;
            npShown = host.ShowNowPlaying || host.ShazamOn || phase != ShazamPhase.Idle;
            npCompact = !host.ShowNowPlaying && phase == ShazamPhase.Idle;
            var song = phase == ShazamPhase.Found ? host.ShazamFound : null;
            if (song == null) { cardFor = null; if (songCardOpen || cardT > 0) CloseSongCard(false); }
            else if (song != cardFor) { cardFor = song; picking = false; songCardOpen = true; copied = false; StartCard(); }
            SyncPulseTimer();
            NoteSwitch();
            BuildRows();
            var wa = area.Room;
            int maxView = Math.Max(S(120), wa.Height - S(24) - ListTop - Gap - FooterH);
            viewH = Math.Min(contentH, maxView);
            scroll = Math.Max(0, Math.Min(scroll, contentH - viewH));
            if (!scrollAnim.Enabled) scrollGoal = scrollPos = scroll;
            PlaceParts(ListTop - scroll);
            int h = ListTop + viewH + Gap + FooterH;
            if (picking) h = Math.Max(h, FooterH + PickH + S(16));
            if (Height != h || Width != W)
            {
                if (Visible)
                {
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

        // ------------------------------------------------------------ switching: the picked row glides to the top
        string laidDefault;
        readonly Dictionary<string, int> glideFrom = new Dictionary<string, int>();   // row key -> where it was on the screen
        const float GlideMs = 350f;
        bool Gliding => glideFrom.Count > 0 && (Staged || Motion.IsSlotActive(this, "glide"));

        // the current output changed since the last layout (from here, or by Windows): remember where every row was
        void NoteSwitch()
        {
            string now = host.Snap.DefaultId, was = laidDefault;
            laidDefault = now;
            if (now == was || was == null || now == null) return;
            glideFrom.Clear();
            if (!Visible || !Motion.Enabled || anim.Enabled || !rows.Any(r => r.Key == "d|" + now)) return;
            foreach (var r in rows) glideFrom[r.Key] = Top + r.R.Y;
            scrollAnim.Stop(); SetLease(ref scrollLease, false);
            scroll = 0;
            if (Staged) Glaze.StartFrom(this, "slide", 0); else Motion.StartTween(this, "glide", 0f, 1f, GlideMs);
        }

        // ------------------------------------------------------------ show / hide (quintic 10px slide + fade)
        public void ShowAt(Point anchor, bool keyboard)
        {
            StopPanelTimers();
            Motion.StopForWindow(this);
            area = WorkAreas.At(anchor);
            int on = Dpi.At(anchor);
            if (on != dpi) { dpi = on; Rescale(); }
            scroll = 0;
            hover = null;
            pressKey = null;
            mouseDownHeld = false;
            drag = null;
            levels.Clear();
            glideFrom.Clear();
            playing.Clear();
            foreach (var a in host.Snap.Devices.SelectMany(d => d.Apps)) if (a.Active) playing.Add(a.Key);
            Relayout();
            if (songCardOpen) host.ShazamTouch();
            var at = PlaceFor(area, Size, S(12));
            int y = at.Y, x = at.X;
            anchorBottom = area.Side != WorkAreas.Top;
            anchorLeft = area.Side == WorkAreas.Left;
            Location = new Point(x, y);

            focusVisible = keyboard;
            focusKey = keyboard ? rows.FirstOrDefault(r => r.K == RK.Device && r.Default)?.Key ?? rows.FirstOrDefault(r => r.K != RK.Empty)?.Key : null;

            animTarget = y;
            if (TakeStage())
            {
                animFrom = y;
                Show();
                Activate();
                Native.SetForegroundWindow(Handle);
                glass.Hub.Raise();
                glass.Wake();
                SyncPulseTimer();
                return;
            }
            if (!Motion.Enabled)
            {
                animFrom = y;
                Top = y;
                Opacity = 1;
                Show();
                Activate();
                Native.SetForegroundWindow(Handle);
                SyncPulseTimer();
                return;
            }

            animFrom = y + (anchorBottom ? S(10) : -S(10));
            Top = animFrom;
            Opacity = 0;
            Show();
            Activate();
            Native.SetForegroundWindow(Handle);
            animStart = DateTime.UtcNow;
            animClock.Restart();
            SetLease(ref animLease, true);
            anim.Start();
            SyncPulseTimer();
        }

        // beside the taskbar: in the right corner next to it, or the left one when the bar is on the left
        internal static Point PlaceFor(WorkAreas.Area a, Size size, int margin) => new Point(
            a.Side == WorkAreas.Left ? a.Room.Left + margin : a.Room.Right - size.Width - margin,
            a.Side == WorkAreas.Top ? a.Room.Top + margin : a.Room.Bottom - size.Height - margin);

        // it chooses its own size for each screen, so Windows' suggestion on the way there is not taken
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Dpi.WM_DPICHANGED) { m.Result = IntPtr.Zero; return; }
            base.WndProc(ref m);
        }

        void AnimTick()
        {
            if (!Motion.Enabled || !Visible)
            {
                anim.Stop(); animClock.Reset(); SetLease(ref animLease, false);
                if (Visible) { Top = animTarget; Opacity = 1; Relayout(); }
                return;
            }
            double elapsedMs = animClock.IsRunning ? animClock.Elapsed.TotalMilliseconds : (DateTime.UtcNow - animStart).TotalMilliseconds;
            float t = Motion.Clamp01((float)(elapsedMs / 185.0));
            float e = Motion.QuintOut(t);
            Top = (int)Math.Round(animFrom + (animTarget - animFrom) * e);
            if (t >= 1f)
            {
                anim.Stop();
                animClock.Reset();
                SetLease(ref animLease, false);
                Opacity = 1;
                Relayout();
            }
            else Opacity = Math.Min(1.0, e * 1.06);
        }

        // Fast clean fade on interactive click-away / Esc when on screen; immediate hide off-screen or when SmoothUi is off.
        void DismissInteractive()
        {
            if (!Visible || !Motion.Enabled || Staged || Location.X < -5000 || Opacity <= 0.15)
            {
                HidePanel();
                return;
            }
            if (closeAnim.Enabled) return;
            anim.Stop(); animClock.Reset(); SetLease(ref animLease, false);
            if (Capture) Capture = false;
            drag = null;
            LastHidden = DateTime.UtcNow;
            closeFromOpacity = (float)Opacity;
            closeFromTop = Top;
            closeClock.Restart();
            SetLease(ref closeLease, true);
            closeAnim.Start();
        }

        void CloseTick()
        {
            if (!Visible || !Motion.Enabled)
            {
                HidePanel();
                return;
            }
            float t = Motion.Clamp01((float)(closeClock.Elapsed.TotalMilliseconds / 75.0));
            float e = Motion.QuintOut(t);
            if (t >= 1f)
            {
                HidePanel();
                return;
            }
            Opacity = Math.Max(0.0, closeFromOpacity * (1f - e));
            Top = closeFromTop + (int)Math.Round((anchorBottom ? S(4) : -S(4)) * e);
        }

        public void HidePanel()
        {
            StopPanelTimers();
            Motion.StopForWindow(this);
            EndCarry(false);
            glideFrom.Clear();
            bool was = Staged && Visible;
            if (!Staged) Opacity = 1;
            if (Capture) Capture = false;
            drag = null;
            mouseDownHeld = false;
            pressKey = null;
            pointerInList = false;
            Hide();
            if (was && Motion.Enabled) { leaving = true; glass.Wake(); }      // the window is gone at once, its picture follows
            else if (!leaving) DropStage();
            LastHidden = DateTime.UtcNow;
            peeked.Clear();
            EndTip();
            hover = null;
            picking = false;
            FirstHint = null;
            CloseSongCard(false);
            cardFor = null;
            copiedTimer.Stop();
            copied = false;
            SyncPulseTimer();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                StopPanelTimers();
                Motion.StopForWindow(this);
                DisposeSongCardArt();
                pulse.Stop(); pulse.Dispose();
                cardAnim.Stop(); SetLease(ref cardLease, false); cardAnim.Dispose();
                copiedTimer.Stop(); copiedTimer.Dispose();
                anim.Dispose();
                closeAnim.Dispose();
                scrollAnim.Dispose();
                foldAnim.Dispose();
                fName.Dispose(); fCardTitle.Dispose(); fBody.Dispose(); fSmall.Dispose();
                fNum.Dispose(); fFooter.Dispose(); fIcon.Dispose(); fIconSmall.Dispose(); fIconTiny.Dispose();
                fCur.Dispose(); fBig.Dispose(); fSub.Dispose();
                carryTimer.Dispose();
                tipTimer.Dispose();
                DropStage();
            }
            base.Dispose(disposing);
        }

        void ScrollTick()
        {
            if (!Motion.Enabled || !Visible)
            {
                scrollPos = scrollGoal;
                scroll = (int)Math.Round(scrollPos);
                scrollAnim.Stop();
                SetLease(ref scrollLease, false);
                if (Visible) { Relayout(); Update(); }
                return;
            }
            long now = scrollClock.ElapsedTicks;
            float dt = (float)((now - scrollLastTicks) / (double)Stopwatch.Frequency);
            scrollLastTicks = now;
            if (dt <= 0f) dt = 0.008f;
            if (dt > 0.05f) dt = 0.05f;

            float d = scrollGoal - scrollPos;
            if (Math.Abs(d) < 0.45f)
            {
                scrollPos = scrollGoal;
                if (scrollClock.ElapsedMilliseconds >= scrollWakeUntilMs)
                {
                    scrollAnim.Stop();
                    SetLease(ref scrollLease, false);
                }
            }
            else
            {
                float k = 1f - (float)Math.Exp(-18f * dt);
                scrollPos += d * k;
            }
            int y = (int)Math.Round(scrollPos);
            if (y != scroll) { scroll = y; Relayout(); Update(); }
            else Invalidate(new Rectangle(W - S(10), ListTop, S(10), viewH));
        }

        // ------------------------------------------------------------ minimal mode fold
        public void ToggleMinimal()
        {
            host.SetSimpleFlyout(!host.S.SimpleFlyout);
            hover = null;
            MoveFold();
        }

        void MoveFold()
        {
            float to = Folded ? 0 : 1;
            if (!Visible || !Motion.Enabled || Math.Abs(to - expand) < 0.001f)
            {
                foldAnim.Stop(); SetLease(ref foldLease, false);
                expand = to;
                Relayout();
                return;
            }
            foldFrom = expand;
            foldTo = to;
            foldMs = Math.Max(1, 240 * Math.Abs(foldTo - foldFrom));
            foldClock.Restart();
            SetLease(ref foldLease, true);
            foldAnim.Start();
            FoldTick();
        }

        void FoldTick()
        {
            if (!Motion.Enabled)
            {
                foldAnim.Stop(); SetLease(ref foldLease, false);
                expand = foldTo;
                Relayout();
                return;
            }
            double t = Math.Min(1, foldClock.Elapsed.TotalMilliseconds / foldMs);
            double e = 1 - Math.Pow(1 - t, 5);
            expand = (float)(foldFrom + (foldTo - foldFrom) * e);
            if (t >= 1) { foldAnim.Stop(); SetLease(ref foldLease, false); expand = foldTo; }
            Relayout();
            Update();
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
            if (carry != null && carry.Live) leftInCarry = true;      // it closes once the drag is over
            else if (!SuppressHide && Visible) DismissInteractive();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.CloseReason == CloseReason.WindowsShutDown || e.CloseReason == CloseReason.ApplicationExitCall) return;
            e.Cancel = true;
            HidePanel();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (Capture) return;
            if (carry != null) EndCarry(false);
            if (drag == null) return;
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

        List<KeyValuePair<string, Rectangle>> NpLayout(out Rectangle info, out Rectangle art)
        {
            var nr = NpRect;
            var list = new List<KeyValuePair<string, Rectangle>>();
            int mid = nr.Y + nr.Height / 2, right = nr.Right - S(8);
            void Btn(string k, float cx, int size) { var b = Box(cx, mid, S(size)); right = b.X; list.Add(new KeyValuePair<string, Rectangle>(k, b)); }
            void Chip(string k, string text)
            {
                int w = Ux.TextW(text, fSmall) + S(14);
                right -= w;
                list.Add(new KeyValuePair<string, Rectangle>(k, new Rectangle(right, mid - S(12), w, S(24))));
                right -= S(4);
            }
            var found = host.ShazamPhase == ShazamPhase.Found ? host.ShazamFound : null;
            if (songCardOpen || cardT > 0) { art = info = Rectangle.Empty; return list; }
            if (found != null)
            {
                if (host.ShazamOn) { Btn("np#shz", 344, 32); right -= S(4); }
                Chip("np#sp", "Spotify");
                Chip("np#yt", "YouTube");
            }
            else if (host.ShazamPhase == ShazamPhase.Message) Chip("np#again", "Try again");
            else
            {
                if (host.ShowNowPlaying) { Btn("np#next", 344, 36); Btn("np#play", 308, 36); Btn("np#prev", 272, 36); }
                if (host.ShazamOn) Btn("np#shz", host.ShowNowPlaying ? 236 : 340, 32);
            }
            art = npCompact ? Rectangle.Empty : new Rectangle(nr.X + S(10), nr.Y + (nr.Height - S(40)) / 2, S(40), S(40));
            int tx = npCompact ? nr.X + S(14) : art.Right + S(10);
            info = Rectangle.FromLTRB(tx, nr.Y, Math.Max(tx, right - S(6)), nr.Bottom);
            if (found != null)
            {
                var foundR = Rectangle.FromLTRB(art.IsEmpty ? tx : art.Left - S(4), nr.Y + S(4), Math.Max(tx + S(20), info.Right), nr.Bottom - S(4));
                list.Add(new KeyValuePair<string, Rectangle>("np#found", foundR));
            }
            else if (host.ShazamPhase == ShazamPhase.Listening) list.Add(new KeyValuePair<string, Rectangle>("np#stop", info));
            return list;
        }

        internal Rectangle StripPartForTest(string key)
        {
            if (!npShown) return Rectangle.Empty;
            foreach (var kv in NpLayout(out _, out _)) if (kv.Key == key) return kv.Value;
            return Rectangle.Empty;
        }
        internal bool StripShownForTest => npShown;
        internal bool StripCompactForTest => npCompact;

        // ------------------------------------------------------------ mic area (bottom bar)
        float micShown;
        bool picking;
        Rectangle MicBtn => new Rectangle(Bar.X + S(6), Bar.Y + (BarH - S(32)) / 2, S(32), S(32));
        Rectangle GearRect => new Rectangle(Bar.Right - S(6) - S(32), Bar.Y + (BarH - S(32)) / 2, S(32), S(32));
        Rectangle MicTestBtn => new Rectangle(GearRect.X - S(6) - S(56), Bar.Y + (BarH - S(32)) / 2, S(56), S(32));
        Rectangle MicInfo { get { var b = MicBtn; return Rectangle.FromLTRB(b.Right + S(2), b.Y, MicTestBtn.X - S(8), b.Bottom); } }

        // ------------------------------------------------------------ mic picker
        int PickRowH => S(36);
        int PickCount => Math.Max(1, host.Snap.Inputs.Count);
        int PickH => S(6) + PickCount * PickRowH + S(9) + S(34) + S(6);
        Rectangle PickRect { get { int bottom = Bar.Top - S(4); return new Rectangle(Pad, bottom - PickH, W - Pad * 2, PickH); } }
        Rectangle PickRow(int i) { var r = PickRect; return new Rectangle(r.X + S(4), r.Y + S(6) + i * PickRowH, r.Width - S(8), PickRowH); }
        Rectangle PickSettings { get { var r = PickRect; return new Rectangle(r.X + S(4), r.Bottom - S(6) - S(34), r.Width - S(8), S(34)); } }

        void OpenPicker(bool open)
        {
            if (picking == open) return;
            picking = open;
            if (open) { Motion.StartTween(this, "pickerIn", 0f, 1f, 175f); pickFrom = mouseIn ? mouse : Point.Empty; }
            hover = null;
            Relayout();
        }

        public void MicTick()
        {
            if (!Visible) return;
            float p = host.MicTesting ? host.MicLevel : 0;
            double db = 20 * Math.Log10(Math.Max(p, 1e-5));
            float v = (float)Math.Max(0, Math.Min(1, (db + 54) / 54));
            micShown = v > micShown ? v : Math.Max(v, micShown - 0.035f);
            Invalidate(Bar);
        }

        // ------------------------------------------------------------ the song card: the now playing bar, grown
        int SongCardArtPx => S(96);
        Rectangle SongCardRect => NpRect;
        Rectangle SongCardCloseRect { get { var r = SongCardRect; return new Rectangle(r.Right - S(8) - S(28), r.Y + S(8), S(28), S(28)); } }
        // 0 = the main one (the service used last), 1 = the other service, 2 = Copy
        Rectangle SongCardBtn(int i)
        {
            var r = SongCardRect;
            int pad = S(14), gap = S(8), inner = r.Width - pad * 2 - gap * 2, main = inner * 46 / 100, other = (inner - main) * 54 / 100;
            int x = i == 0 ? 0 : i == 1 ? main + gap : main + other + gap * 2;
            return new Rectangle(r.X + pad + x, r.Bottom - S(14) - S(34), i == 0 ? main : i == 1 ? other : inner - main - other, S(34));
        }

        // the menu's spring between the bar and the card; without Smooth UI it lands at once
        void StartCard()
        {
            float to = songCardOpen ? 1 : 0;
            if (!Visible || !Motion.Enabled) { StopCard(); cardT = to; return; }
            cardFrom = cardT;
            cardClock.Restart();
            SetLease(ref cardLease, true);
            cardAnim.Start();
        }

        void StopCard() { cardAnim.Stop(); SetLease(ref cardLease, false); }

        void CardTick()
        {
            float to = songCardOpen ? 1 : 0;
            double t = cardClock.Elapsed.TotalSeconds, w = 19, z = .8, wd = w * Math.Sqrt(1 - z * z);
            double e = 1 - Math.Exp(-z * w * t) * (Math.Cos(wd * t) + z * w / wd * Math.Sin(wd * t));
            cardT = (float)Math.Max(0, cardFrom + (to - cardFrom) * e);
            if (t >= .45 || !Motion.Enabled) { StopCard(); cardT = to; }
            Relayout();
            Update();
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
            cardFor = host.ShazamFound;
            songCardOpen = true;
            copied = false;
            copiedTimer.Stop();
            hover = null;
            EndTip();
            StartCard();
            host.ShazamTouch();
            Relayout();
        }

        // gone at once, without motion
        void CloseSongCard(bool relayout)
        {
            StopCard();
            cardT = 0;
            if (!songCardOpen) { DisposeSongCardArt(); return; }
            songCardOpen = false;
            copied = false;
            copiedTimer.Stop();
            DisposeSongCardArt();
            hover = null;
            if (relayout) Relayout();
        }

        // 10 seconds without the pointer: back to the bar, which keeps showing the song
        internal void FoldSongCard()
        {
            if (!songCardOpen || mouseIn) return;
            songCardOpen = false;
            copied = false;
            hover = null;
            StartCard();
            Relayout();
        }

        internal void OpenSongCardForTest(bool open) { if (open) OpenSongCard(); else CloseSongCard(true); }

        internal Rectangle SongCardPartForTest(string key)
        {
            if (!songCardOpen) return Rectangle.Empty;
            switch (key)
            {
                case "song#card": return SongCardRect;
                case "song#close": return SongCardCloseRect;
                case "song#yt": return SongCardBtn(host.S.SongYouTube ? 0 : 1);
                case "song#sp": return SongCardBtn(host.S.SongYouTube ? 1 : 0);
                case "song#copy": return SongCardBtn(2);
                default: return Rectangle.Empty;
            }
        }

        // ------------------------------------------------------------ live level, about 30 times a second while the flyout is open
        readonly Dictionary<string, float> levels = new Dictionary<string, float>();
        public void LevelTick()
        {
            if (!Visible) return;
            foreach (var r in rows)
            {
                if (r.K != RK.App || !r.Default) continue;
                levels.TryGetValue(r.A.Key, out float was);
                float v = Motion.Clamp01(host.AppLevel(r.A.Key)), now = v > was ? v : Math.Max(v, was - 0.06f);
                if (Math.Abs(now - was) < 0.002f) continue;
                levels[r.A.Key] = now;
                if (!Gliding) Invalidate(r.Zone);
            }
        }

        // ------------------------------------------------------------ dragging an app to an output
        // It starts only after the pointer moved more than 6 px on a row outside its slider, so clicks stay clicks.
        class Carry
        {
            public DevSnap D; public AppSnap A;
            public string Key, Over;       // the row, and the output under the pointer
            public Point From, At, Grip;   // Grip: where in the row it was taken
            public bool Live;
        }
        Carry carry;
        bool leftInCarry;      // another window took the focus during the drag
        readonly FrameTimer carryTimer = new FrameTimer();
        internal bool CarryingForTest => carry != null && carry.Live;

        internal static bool Lifts(Point from, Point to, int limit) { long dx = to.X - from.X, dy = to.Y - from.Y; return dx * dx + dy * dy > (long)limit * limit; }

        bool CanCarry(Row r) => r != null && r.K == RK.App && host.CanMoveApps && !r.A.System && r.A.Pids.Count > 0;

        void MoveCarry(Point p)
        {
            if (!carry.Live)
            {
                if (!Lifts(carry.From, p, S(6))) return;
                carry.Live = true;
                carry.At = p;
                Capture = true;
                hover = null; nameTipKey = null; mouseDownHeld = false;
                Cursor = Cursors.Default;
                carryTimer.Start();
                MoveFold();   // folded outputs open, to be dropped on
            }
            carry.At = p;
            carry.Over = OutputAt(p);
            Invalidate();
        }

        string OutputAt(Point p)
        {
            if (p.Y < ListTop || p.Y >= ListTop + viewH) return null;
            foreach (var g in groups) if (g.R.Contains(p) && (g.Clip.IsEmpty || g.Clip.Contains(p))) return g.D.Id;
            return null;
        }

        // near the top or bottom of a long list it scrolls, faster the closer
        void CarryTick()
        {
            if (carry == null || !carry.Live) { carryTimer.Stop(); return; }
            int zone = S(30), max = contentH - viewH, y = carry.At.Y, by = 0;
            if (max <= 0) return;
            if (y < ListTop + zone) by = -Math.Min(zone, ListTop + zone - y);
            else if (y > ListTop + viewH - zone) by = Math.Min(zone, y - (ListTop + viewH - zone));
            int to = Math.Max(0, Math.Min(max, scroll + by * S(10) / zone));
            if (to == scroll) return;
            scrollAnim.Stop(); SetLease(ref scrollLease, false);
            scroll = to;
            Relayout();
            carry.Over = OutputAt(carry.At);
        }

        // let go over an output: it plays there; over the current one it follows the current output again. Anywhere else: nothing.
        void EndCarry(bool drop)
        {
            var c = carry;
            if (c == null) return;
            carry = null;
            if (!c.Live) return;
            carryTimer.Stop();
            pressKey = null; hover = null;
            if (Capture) Capture = false;
            string to = drop ? OutputAt(c.At) : null;
            if (to != null)
            {
                if (to == host.Snap.DefaultId) { if (to != c.D.Id || c.A.OutputId != null) host.MoveApp(c.A.Key, null); }
                else if (to != c.D.Id) host.MoveApp(c.A.Key, to);
            }
            if (Visible) { MoveFold(); Invalidate(); }
            if (!leftInCarry) return;
            leftInCarry = false;
            if (Visible) BeginInvoke((Action)(() => { if (Visible && ActiveForm != this) DismissInteractive(); }));
        }

        // ------------------------------------------------------------ hit testing
        // nothing small is harder to hit than 32 x 32, however small it is drawn
        Rectangle Hit(Rectangle r) => Rectangle.Inflate(r, Math.Max(0, (S(32) - r.Width + 1) / 2), Math.Max(0, (S(32) - r.Height + 1) / 2));

        string HitKey(Point p, out Row row)
        {
            row = null;
            if (songCardOpen && SongCardRect.Contains(p))
            {
                if (Hit(SongCardCloseRect).Contains(p)) return "song#close";
                if (SongCardBtn(0).Contains(p)) return host.S.SongYouTube ? "song#yt" : "song#sp";
                if (SongCardBtn(1).Contains(p)) return host.S.SongYouTube ? "song#sp" : "song#yt";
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
            if (p.Y >= Bar.Top)
            {
                if (!host.MicOn) return null;
                if (MicBtn.Contains(p)) return "mic#";
                if (Hit(MicTestBtn).Contains(p)) return "mictest#";
                if (MicInfo.Contains(p)) return "micinfo#";
                return null;
            }
            if (npShown)
            {
                var nr = NpRect;
                if (nr.Contains(p))
                {
                    foreach (var kv in NpLayout(out _, out _)) if (Hit(kv.Value).Contains(p)) return kv.Key;
                    return null;
                }
            }
            if (p.Y < ListTop || p.Y >= ListTop + viewH) return null;
            if (foldAnim.Enabled) return null;
            foreach (var r in rows)
            {
                if (!r.R.Contains(p)) continue;
                row = r;
                if (r.K == RK.Empty) return null;
                if (r.K == RK.Others) return r.Key + "#fold";
                if (r.K == RK.Device && Hit(r.Mute).Contains(p)) return r.Key + "#mute";
                if (r.Zone.Contains(p)) return r.Key + "#slider";
                if (r.K == RK.Device)
                {
                    if (r.Default && NameText(r).Contains(p)) return r.Key + "#mute";      // a name does what its icon does
                    if (!r.Chip.IsEmpty && r.ChipHit.Contains(p) && !NameText(r).Contains(p)) return r.Key + "#chip";
                    return r.Key + "#row";
                }
                if (Hit(r.Icon).Contains(p) || AppText(r).Contains(p)) return r.Key + "#icon";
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
        // ------------------------------------------------------------ full name of a cut-off device name
        // Drawn inside the flyout, right away (no timer): only shown while the pointer is on a name that ends in "..."
        Point mouse;
        bool mouseIn;
        string nameTipKey;

        string NameTipAt(Point p, out Rectangle anchor)
        {
            anchor = Rectangle.Empty;
            if (!mouseIn || drag != null || (carry != null && carry.Live)) return null;
            if (!picking && npShown && host.ShazamPhase == ShazamPhase.Found && host.ShazamFound != null)
            {
                var f = host.ShazamFound;
                if (songCardOpen)
                {
                    var head = SongHead;
                    if (head.Contains(p) && SongCut(f)) { anchor = head; return f.Title; }
                }
                else
                {
                    NpLayout(out var words, out _);
                    if (words.Contains(p) && Ux.Cut(f.Title, fName, words.Width)) { anchor = words; return f.Title; }
                }
            }
            if (picking)
            {
                var list = host.Snap.Inputs;
                for (int i = 0; i < list.Count; i++)
                {
                    var row = PickRow(i);
                    if (!row.Contains(p)) continue;
                    var d = list[i];
                    int w = row.Right - (d.Muted ? S(62) : S(12)) - (row.X + S(38));
                    if (!Ux.Cut(d.Name, fBody, w)) return null;
                    anchor = row;
                    return d.Name;
                }
                return null;
            }
            if (host.MicOn && p.Y >= Bar.Top)
            {
                var mic = host.Mic;
                var info = MicInfo;
                if (mic == null || host.MicTesting || !info.Contains(p)) return null;
                if (MicBtn.Contains(p) || !Ux.Cut(mic.Name, fSmall, info.Right - S(24) - (info.X + S(8)))) return null;
                anchor = info;
                return mic.Name;
            }
            if (p.Y < ListTop || p.Y >= ListTop + viewH || foldAnim.Enabled) return null;
            foreach (var r in rows)
            {
                if (!r.R.Contains(p)) continue;
                if (r.K == RK.App && r.Text.Contains(p) && Ux.Cut(r.A.Name, fBody, r.Text.Width)) { anchor = r.Text; return r.A.Name; }
                if (r.K != RK.Device) return null;
                if (!r.Batt.IsEmpty && r.Batt.Contains(p)) { anchor = r.Batt; return "Battery from Juice" + (r.D.BatteryCharging ? ", charging" : ""); }
                var nr = DeviceNameRect(r);
                if (!nr.Contains(p) || !Ux.Cut(r.D.Name, r.Default ? fCur : fBody, nr.Width)) return null;
                anchor = nr;
                return r.D.Name;
            }
            return null;
        }

        // It shows after the mouse has rested on the same thing for a moment. tipTimer runs only for that moment.
        readonly Timer tipTimer = new Timer { Interval = GlassTip.Delay };
        bool tipDue;

        // the button that finds songs says what it is; a name that is cut off says all of it
        string TipAt(Point p, out Rectangle anchor)
        {
            string label = mouseIn ? ShazamHoverLabelForTest : null;
            if (label != null) { anchor = NpLayout(out _, out _).First(kv => kv.Key == "np#shz").Value; return label; }
            string name = NameTipAt(p, out anchor);
            if (name != null || !mouseIn || drag != null || (carry != null && carry.Live)) return name;
            string k = HitKey(p, out var row);
            if (k == "mic#" && host.Mic != null) { anchor = MicBtn; return host.Mic.Muted ? "Unmute" : "Mute"; }
            if (row == null || !(k.EndsWith("#icon") || k.EndsWith("#mute"))) return null;
            anchor = row.A != null ? row.Icon : row.Mute;
            return (row.A != null ? row.A.Muted : row.D.Muted) ? "Unmute" : "Mute";
        }

        internal string FirstHint;   // shown once, the first time Echoa ever opens

        string TipNow(out Rectangle anchor)
        {
            anchor = Rectangle.Empty;
            if (FirstHint != null && !(mouseIn && tipDue && nameTipKey != null)) { anchor = Bar; return FirstHint; }
            return mouseIn && tipDue && nameTipKey != null ? TipAt(mouse, out anchor) : null;
        }

        void UpdateNameTip()
        {
            string t = TipAt(mouse, out var a);
            string key = t == null ? null : t + "|" + a;
            if (key == nameTipKey) return;
            EndTip();
            nameTipKey = key;
            if (key != null) tipTimer.Start();
            Invalidate();
        }

        void EndTip() { tipTimer.Stop(); tipDue = false; nameTipKey = null; }

        void DrawNameTip(Graphics g, string text, Rectangle a)
        {
            const TextFormatFlags F = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            int maxW = Math.Max(S(80), W - Pad * 2 - S(16));
            var sz = TextRenderer.MeasureText(g, text, fSmall, new Size(maxW, int.MaxValue), F);
            int tw = Math.Min(maxW, sz.Width) + S(16), th = sz.Height + S(12);
            int tx = Math.Max(Pad, Math.Min(W - Pad - tw, a.X));
            int ty = a.Bottom + S(4);
            if (ty + th > Height - S(4)) ty = Math.Max(S(4), a.Y - th - S(4));
            var r = new Rectangle(tx, ty, tw, th);
            Theme.Fill(g, Rectangle.Inflate(r, S(2), S(2)), Theme.Shadow, S(8));
            Surface.DrawCard(g, r, Theme.MenuBack, S(6), s, 1.0f);
            if (Theme.Hairline.IsEmpty) Theme.Stroke(g, r, Theme.Border, S(6), Math.Max(1f, s));
            Ux.Text(g, text, fSmall, new Rectangle(r.X + S(8), r.Y, r.Width - S(16), r.Height), Theme.Text, F);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            mouse = e.Location; mouseIn = true;
            if (carry != null)
            {
                if (!carry.Live && e.Button != MouseButtons.Left) carry = null;
                else { MoveCarry(e.Location); if (carry.Live) return; }
            }
            bool inList = !picking && e.Y >= ListTop && e.Y < ListTop + viewH;
            if (sizing) { DragSize(PointToScreen(e.Location)); return; }
            if (inList != pointerInList) { pointerInList = inList; if (contentH > viewH) Invalidate(); }
            if (drag != null) { ApplyDrag(e.X, false); return; }
            if (drag == null && carry == null && OnCorner(e.Location)) { if (hover != null) { hover = null; Invalidate(); } Cursor = anchorLeft == anchorBottom ? Cursors.SizeNESW : Cursors.SizeNWSE; return; }
            string k = HitKey(e.Location, out var row);
            if (k != hover) { hover = k; Invalidate(); }
            UpdateNameTip();
            Cursor = Clickable(k, row) ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (songCardOpen) host.ShazamTouch();
            pointerInList = false;
            mouseIn = false;
            if (nameTipKey != null) { EndTip(); Invalidate(); }
            if ((hover != null || mouseDownHeld) && drag == null && carry == null) { hover = null; mouseDownHeld = false; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            focusVisible = false;
            if (sizing) { EndSize(false); return; }
            if (e.Button == MouseButtons.Left && carry == null && OnCorner(e.Location)) { sizing = true; sizeFrom = PointToScreen(e.Location); Capture = true; EndTip(); return; }
            if (carry != null) { EndCarry(false); return; }   // a right click while dragging calls it off
            string k = HitKey(e.Location, out var row);
            if (e.Button == MouseButtons.XButton1) { Back(); return; }
            if (nameTipKey != null) { string keep = nameTipKey; EndTip(); nameTipKey = keep; }      // a click sends it away until the mouse goes elsewhere
            pressKey = k;
            if (e.Button == MouseButtons.Left) mouseDownHeld = true;
            if (e.Button == MouseButtons.Left && k != null && k.EndsWith("#slider") && row != null)
            {
                drag = new Drag { Dev = row.D.Id, App = row.A?.Key, Track = row.Track, Key = row.Key, Knob = Glaze.KnobW(s, Small(row)) };
                focusKey = row.Key;
                Capture = true;
                ApplyDrag(e.X, false);
                return;
            }
            if (e.Button == MouseButtons.Left && k != null && CanCarry(row))
                carry = new Carry { D = row.D, A = row.A, Key = row.Key, From = e.Location, At = e.Location, Grip = new Point(e.X - row.R.X, e.Y - row.R.Y) };
            if (k != null) Invalidate();
        }

        void OpenSong(ShazamFind f, bool youTube)
        {
            if (f == null) return;
            host.S.SongYouTube = youTube;   // saved with the rest
            try { host.OpenLink(youTube ? f.YouTubeUrl : f.SpotifyUrl); } catch (Exception ex) { Log.Crash(ex); }
            host.SaveSongService();
            Invalidate();
        }

        /// <summary>The mouse's back button closes what lies on the flyout, never the flyout.</summary>
        internal void Back()
        {
            if (carry != null && carry.Live) EndCarry(false);
            else if (songCardOpen) host.ShazamDismiss();
            else if (picking) OpenPicker(false);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.XButton1 || e.Button == MouseButtons.XButton2) return;
            if (sizing) { EndSize(true); return; }
            mouseDownHeld = false;
            if (carry != null)
            {
                bool live = carry.Live;
                if (live) carry.At = e.Location;
                EndCarry(live && e.Button == MouseButtons.Left);
                if (live) { hover = HitKey(e.Location, out _); return; }
            }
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
            if (k == null || k != pressKey) { Invalidate(); return; }
            if (e.Button == MouseButtons.Right)
            {
                if (k.StartsWith("mic") || k.StartsWith("pick") || k.StartsWith("song#")) return;
                if (row?.K == RK.Device) host.ShowDeviceMenu(row.D, PointToScreen(e.Location));
                else if (row?.K == RK.App) host.ShowAppMenu(row.D, row.A, PointToScreen(e.Location));
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            var hit = host.ShazamPhase == ShazamPhase.Found ? host.ShazamFound : null;
            if (k == "song#close") { host.ShazamDismiss(); return; }
            if (k == "song#yt" || k == "np#yt") { OpenSong(hit, true); return; }
            if (k == "song#sp" || k == "np#sp") { OpenSong(hit, false); return; }
            if (k == "song#card") return;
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
            if (k == "np#prev") { host.MediaCommand(2); Invalidate(); return; }
            if (k == "np#play") { host.MediaCommand(0); if (host.Media != null) host.Media.Playing = !host.Media.Playing; Invalidate(); return; }
            if (k == "np#next") { host.MediaCommand(1); Invalidate(); return; }
            if (k == "np#shz" || k == "np#stop" || k == "np#again") { host.ShazamClick(); Invalidate(); return; }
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
            float v = (float)Math.Round(Glaze.ValueAt(t, mx, drag.Knob) * 100) / 100f;
            if (drag.App == null) host.DeviceVolume(drag.Dev, v, final);
            else host.AppVolume(drag.Dev, drag.App, v, final);
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (picking || songCardOpen) return;
            HitKey(e.Location, out var row);
            if (carry != null && carry.Live) row = null;
            if (row != null && row.K != RK.Empty && row.K != RK.Others)
            {
                int notches = wheel.Take(row.Key, e.Delta);
                if (notches != 0) Nudge(row, notches * host.S.ScrollStep);
                return;
            }
            if (contentH > viewH)
            {
                scrollGoal = Math.Max(0, Math.Min(contentH - viewH, scrollGoal - e.Delta * S(40) / 120f));
                if (!Motion.Enabled || !Visible)
                {
                    scrollPos = scrollGoal;
                    int ny = (int)Math.Round(scrollPos);
                    if (ny != scroll) { scroll = ny; Relayout(); Update(); }
                    return;
                }
                if (!scrollClock.IsRunning) scrollClock.Start();
                scrollWakeUntilMs = scrollClock.ElapsedMilliseconds + 900;
                if (!scrollAnim.Enabled)
                {
                    scrollPos = scroll;
                    scrollLastTicks = scrollClock.ElapsedTicks;
                    SetLease(ref scrollLease, true);
                    scrollAnim.Start();
                }
                Invalidate();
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
            if (sizing) { if (k == Keys.Escape) EndSize(false); return true; }
            int size = Theme.ZoomKey(keyData, host.S.Zoom);
            if (size != 0) { if (size != host.S.Zoom) BeginInvoke((Action)(() => host.SetZoom(size))); else NoteSize(); return true; }
            if (carry != null && carry.Live) { if (k == Keys.Escape) EndCarry(false); return true; }
            bool shift = (keyData & Keys.Shift) != 0;
            var focusables = rows.Where(r => r.K != RK.Empty).ToList();
            int idx = focusables.FindIndex(r => r.Key == focusKey);
            Row cur = idx >= 0 ? focusables[idx] : null;

            if (songCardOpen && k == Keys.Escape) { host.ShazamDismiss(); return true; }
            if (picking)
            {
                if (k == Keys.Escape) { OpenPicker(false); return true; }
                if (k == Keys.Up || k == Keys.Down || k == Keys.Enter || k == Keys.Tab) return true;
            }
            switch (k)
            {
                case Keys.Escape: DismissInteractive(); return true;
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
                    if (cur != null && cur.K == RK.Others) return true;
                    if (cur == null) { cur = focusables.FirstOrDefault(r => r.Default) ?? focusables.FirstOrDefault(); if (cur == null) return true; focusKey = cur.Key; }
                    focusVisible = true;
                    int step = k == Keys.PageUp || k == Keys.PageDown || shift ? 10 : 5;
                    Nudge(cur, k == Keys.Left || k == Keys.PageDown ? -step : step);
                    return true;
                case Keys.Enter:
                    if (cur == null) return true;
                    if (cur.K == RK.Others) { ToggleMinimal(); return true; }
                    if (cur.K == RK.Device && shift) { if (!cur.Default && cur.AppCount > 0) TogglePeek(cur.D.Id); }
                    else if (cur.K == RK.Device) { if (!cur.Default) MakeDefault(cur.D.Id); else if (othersExist) ToggleMinimal(); }
                    else host.AppMute(cur.D.Id, cur.A.Key, !cur.A.Muted);
                    Invalidate();
                    return true;
                case Keys.Space: case Keys.M:
                    if (cur == null) return true;
                    if (cur.K == RK.Others) { if (k == Keys.Space) ToggleMinimal(); return true; }
                    if (cur.K == RK.Device) host.DeviceMute(cur.D.Id, !cur.D.Muted);
                    else host.AppMute(cur.D.Id, cur.A.Key, !cur.A.Muted);
                    Invalidate();
                    return true;
                case Keys.Apps:
                    if (cur == null || cur.K == RK.Others) return true;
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
