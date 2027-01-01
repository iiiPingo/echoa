using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Echoa
{
    interface IStagePart
    {
        /// <summary>Puts itself on the frame's layers.</summary>
        void Compose(StageFrame f);
    }

    // The glass of one window: its stage, the parts on it (the window itself, its menus) and when they are drawn: once for each
    // picture of the screen while something moves, and not at all otherwise. From Refill (GlassUi, GlassHost and Pacer.Go in
    // Glass\GlassHost.cs). A window without one paints itself.
    sealed class StageHub : IDisposable
    {
        // ------------------------------------------------------------ all of them
        static readonly List<StageHub> all = new List<StageHub>();
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static readonly FrameTimer pace = new FrameTimer();
        static double notBefore;                        // one that could not be made yet is tried again after this
        public static bool? AllowedForTest;
        public static Func<Point> CursorForTest;
        internal static Point Cursor => CursorForTest != null ? CursorForTest() : Control.MousePosition;
        public static Action<double> FrameForTest;      // how long a frame took (ms)
        public static double ComposeForTest;
        public static Action<StageHub, List<StageLayer>> FrameSeen;     // what it was made of

        /// <summary>This PC draws the glass, now or as soon as the card is ready.</summary>
        public static bool Coming => !GlassCards.Broken && (AllowedForTest ?? true);
        /// <summary>It can be drawn now. With glass off too: the same shapes and motion, in solid colours.</summary>
        public static bool Ready => Coming && (GlassCards.Any || GlassCards.Get(Adapters.For(IntPtr.Zero)) != null);
        /// <summary>A card is ready: a window that paints itself for now can go onto the glass.</summary>
        public static event Action Came;
        /// <summary>A card is gone, and every stage on it.</summary>
        public static event Action Lost;

        static StageHub()
        {
            pace.Tick += (o, e) => Tick();
            Glass.Changed += WakeAll;
            GlassCards.Came += () => { WakeAll(); Came?.Invoke(); };
        }

        /// <summary>Asked when Echoa starts: the card is made on another thread and is there before the first click.</summary>
        public static void Begin() { if (Coming) GlassCards.Begin(Adapters.For(IntPtr.Zero)); }
        /// <summary>The same, but waits. Only for tests and tools.</summary>
        public static bool Probe() => Coming && GlassCards.Wait(Adapters.For(IntPtr.Zero)) != null;

        public static StageHub Now(Control w) => all.Find(h => h.window == w);

        /// <summary>The glass of this window; null: it has to paint itself (not ready yet, or this PC can't).
        /// area: the part of the screen round the window it needs, in the window. ground: the window's own page.</summary>
        public static StageHub Of(Control w, Func<Rectangle> area = null, Func<StagePicture> ground = null)
        {
            if (w == null || w.IsDisposed || !w.IsHandleCreated || !Ready) return null;
            LetGo();
            var had = Now(w);
            if (had != null) return had;
            if (clock.Elapsed.TotalSeconds < notBefore || GlassCards.Get(Adapters.For(w.Handle)) == null) return null;
            try { var h = new StageHub(w, area, ground); all.Add(h); return h; }
            catch (Exception ex) { notBefore = clock.Elapsed.TotalSeconds + .3; GlassCards.Lost(ex); return null; }
        }

        static void WakeAll() { foreach (var h in all.ToArray()) h.Wake(); }

        static void Tick()
        {
            foreach (var h in all.ToArray()) if (h.awake) h.awake = h.Frame();
            if (!all.Exists(h => h.awake)) pace.Stop();
        }

        // ------------------------------------------------------------ sleep, other screens, a lost card
        /// <summary>Messages every window gets that mean the picture on the screen may be gone: another screen, back from sleep.</summary>
        internal static bool MeansAfresh(Message m) => m.Msg == 0x7E || m.Msg == 0x218 && ((long)m.WParam == 0x12 || (long)m.WParam == 7);

        /// <summary>After sleep, a locked session or a change of screens: every picture is sent again.</summary>
        public static void AfreshAll()
        {
            Adapters.Forget();
            LetGo();
            foreach (var h in all.ToArray()) { h.stage.Afresh(); h.Wake(); }
        }

        // a card can go away while nothing is drawn
        static void LetGo() { var h = all.Find(x => x.stage.Gone); if (h != null) h.Fail(new InvalidOperationException("the graphics card was reset")); }

        // every window on the card starts again, and together that is one loss
        void Fail(Exception ex)
        {
            foreach (var h in all.ToArray()) if (h == this || h.stage.Gone) h.Dispose();
            GlassCards.Lost(ex);
            Lost?.Invoke();
        }
        internal void LoseForTest() { GlassCards.ResetLossesForTest(); Fail(new InvalidOperationException("a test took the card away")); }

        // ------------------------------------------------------------ one of them
        // the light under the mouse moves with it, whatever it is over
        sealed class Mouse : IMessageFilter
        {
            public bool PreFilterMessage(ref Message m)
            {
                if (Glass.Light == GlassLight.Accent && (m.Msg == 0x200 || m.Msg == 0x2A3)) foreach (var h in all) if (h.frame.Lit) h.Wake();
                return false;
            }
        }
        static readonly Mouse mouse = new Mouse();

        readonly Control window;
        readonly Func<Rectangle> area;
        readonly Func<StagePicture> ground;
        readonly StageFrame frame = new StageFrame();
        readonly List<IStagePart> parts = new List<IStagePart>();
        Stage stage;
        bool awake, busy;
        double last;

        StageHub(Control w, Func<Rectangle> area, Func<StagePicture> ground)
        {
            window = w; this.area = area; this.ground = ground;
            stage = new Stage(w.Handle);
            try { Follow(); } catch { stage.Dispose(); throw; }
            w.HandleDestroyed += Gone; w.LocationChanged += Moved; w.SizeChanged += Sized;
            Application.RemoveMessageFilter(mouse); Application.AddMessageFilter(mouse);      // once
        }

        public bool Alive => stage != null;
        public int Frames { get; private set; }
        public IntPtr Handle => stage?.Handle ?? IntPtr.Zero;
        public float Alpha { set { if (stage != null) stage.Alpha = value; } }
        /// <summary>Where it is on the screen.</summary>
        public Rectangle Screen => stage?.At ?? Rectangle.Empty;
        internal long CardForTest => stage?.CardForTest ?? 0;
        public string StateForTest => Frames + " frames, " + parts.Count + " parts, awake " + awake + ", window " + window.Bounds + ", stage " + stage?.At;

        bool Small => window is Form f && f.WindowState == FormWindowState.Minimized;
        void Follow()
        {
            if (Small || !window.IsHandleCreated) return;
            stage.Place(window.RectangleToScreen(area?.Invoke() ?? window.ClientRectangle));
            frame.Origin = stage.At.Location;
        }

        void Gone(object o, EventArgs e) => Dispose();
        // at once, so it never trails behind; its picture needs no change for that
        void Moved(object o, EventArgs e) { if (!busy && parts.Count > 0) { Log.Safe(Follow); Wake(); } }
        // one picture now, or the old size would show; the next one has the window's new layout
        void Sized(object o, EventArgs e) { if (!busy && parts.Count > 0 && ground != null) Frame(); Wake(); }

        public bool Has(IStagePart p) => parts.Contains(p);
        public void Add(IStagePart p)
        {
            if (stage == null) return;
            if (!parts.Contains(p)) parts.Add(p);
            stage.Show(true);
            Raise();
            Wake();
        }
        public void Remove(IStagePart p) { if (parts.Remove(p)) { frame.Forget(p); Wake(); } }
        public void Forget(object part) => frame.Forget(part);
        public void Raise() => stage?.Raise();

        /// <summary>Something changed: drawn with the screen's next picture, and on while it moves.</summary>
        public void Wake()
        {
            if (stage == null || awake) return;
            awake = true; last = 0;
            pace.Start();
        }

        /// <summary>The first picture, now: a window that is on the screen already goes over to it without a hole.</summary>
        public void First() { if (stage != null && !busy) { Wake(); Frame(); } }

        // true: something still moves
        bool Frame(bool whole = false)
        {
            if (stage == null) return false;
            if (!Coming) { Dispose(); return false; }
            if (busy) return true;      // Windows can deliver a move or a size in the middle of one
            busy = true;
            var t = Stopwatch.StartNew();
            Stage left = null;
            try
            {
                double now = clock.Elapsed.TotalSeconds;
                frame.Dt = last == 0 ? 1 / 120f : (float)Math.Min(.034, Math.Max(.0005, now - last));
                frame.Now = last = now;
                if (stage.Astray && !Small) { var next = new Stage(window.Handle) { Alpha = stage.Alpha }; left = stage; stage = next; }      // another card's screen
                Follow();
                if (left != null) { stage.Show(true); Raise(); }
                frame.Begin();
                foreach (var p in parts.ToArray()) { frame.Part = p; p.Compose(frame); }
                var layers = frame.End();
                FrameSeen?.Invoke(this, layers);
                ComposeForTest = t.Elapsed.TotalMilliseconds;
                stage.Draw(layers, ground?.Invoke(), Point.Round(frame.Local(window.PointToScreen(Point.Empty))), whole);
                Frames++;
            }
            catch (Exception ex) { Fail(ex); return false; }
            finally { left?.Dispose(); busy = false; }
            FrameForTest?.Invoke(t.Elapsed.TotalMilliseconds);
            if (parts.Count == 0 && !frame.Active) stage.Show(false);
            return frame.Active;
        }

        /// <summary>The window with its glass, as it is now.</summary>
        public Bitmap Grab() { Frame(true); return stage?.Shot(); }

        public void Dispose()
        {
            if (stage == null) return;
            all.Remove(this);
            window.HandleDestroyed -= Gone; window.LocationChanged -= Moved; window.SizeChanged -= Sized;
            parts.Clear();
            awake = false;
            var s = stage; stage = null;
            s.Dispose();
        }
    }
}
