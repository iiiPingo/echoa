using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace Echoa
{
    // The graphics card: made off the windows' thread, plain windows until then, and everything back after sleep.
    static partial class Tests
    {
        static void RunStart()
        {
            UI("start: the card is made on another thread and nothing waits for it", StOff);
            UI("start: the flyout opened before the card is ready is painted plainly, then goes over to the glass", StFlyout);
            UI("start: so does the window", StWindow);
            UI("start: the built shaders are kept; a damaged file is as if there were none", StStore);
            UI("wake: after sleep or another screen every window is drawn again", StWake);
            UI("wake: a card that went away while nothing moved comes back by itself", StGone);
            T("start: three losses in ten minutes are too many, two aren't", StMany);
        }

        // no card yet, and making one takes until go is set
        static void Slowly(Action<ManualResetEventSlim> what)
        {
            var was = StageHub.AllowedForTest; StageHub.AllowedForTest = null;
            if (!StageHub.Probe()) { Console.WriteLine("  (no glass on this PC: not checked)"); StageHub.AllowedForTest = was; return; }
            var go = new ManualResetEventSlim();
            GlassCards.ResetForTest(); GlassCards.SlowForTest = () => go.Wait(20000);
            try { what(go); }
            finally { go.Set(); GlassCards.SlowForTest = null; StageHub.Probe(); StageHub.AllowedForTest = was; }
        }
        static bool Until(Func<bool> ok, int ms = 8000) { for (int i = 0; i < ms / 20 && !ok(); i++) Pump(20); return ok(); }

        static void StOff() => Slowly(go =>
        {
            var t = System.Diagnostics.Stopwatch.StartNew(); bool came = false; Action c = () => came = true; StageHub.Came += c;
            try
            {
                StageHub.Begin(); Check(!StageHub.Ready && !StageHub.Ready && StageHub.Coming, "ready before it is made");
                Check(t.ElapsedMilliseconds < 150, "it was waited for: " + t.ElapsedMilliseconds + " ms");
                Pump(100); Check(!came, "told too early");
                go.Set(); Check(Until(() => came) && StageHub.Ready, "never told");
                Check(GlassCards.MadeOnForTest != 0 && GlassCards.MadeOnForTest != Thread.CurrentThread.ManagedThreadId, "made on the windows' thread");
            }
            finally { StageHub.Came -= c; }
        });

        static void StFlyout() => Slowly(go =>
        {
            var h = RealHost(); EchoaPanel p = null; double least = 1;
            try
            {
                p = new EchoaPanel(h) { SuppressHide = true, Location = new Point(-20000, -20000) }; h.Panel = p; p.Relayout();
                Check(!(bool)C(p, "TakeStage") && p.Opacity == 1, "not plain: " + p.Opacity); p.Show(); Pump(200);
                Check(!p.Staged && p.Opacity == 1, "see-through while it waits: " + p.Opacity);
                // from here on: either the window or a picture on the stage
                p.Paint += (o, e) => { if (!p.Staged) least = Math.Min(least, p.Opacity); };
                go.Set(); Check(Until(() => p.Staged), "never on the glass");
                Check(least == 1 && p.StageForTest.Frames > 0 && p.Opacity < .01, "a hole between the two: " + least + ", " + p.StageForTest.Frames);
            }
            finally { p?.Dispose(); }
        });

        static void StWindow() => Slowly(go =>
        {
            MainWindow w = null;
            try
            {
                w = Quiet(GlassHostData(), "Settings"); Pump(200); Check(!w.HostForTest.Up && !w.HostForTest.Taken && w.Visible, "on the glass without a card");
                go.Set(); Check(Until(() => w.HostForTest.Up), "never on the glass"); Check(StageHub.Now(w).Frames > 0, "a hole: no picture yet");
            }
            finally { w?.Close(); w?.Dispose(); }
        });

        static void StStore()
        {
            var was = StageHub.AllowedForTest; StageHub.AllowedForTest = null;
            try
            {
                int Built() { int n = GlassGpu.BuiltForTest; GlassCards.ResetForTest(); return StageHub.Probe() ? GlassGpu.BuiltForTest - n : -1; }
                if (Built() < 0) { Console.WriteLine("  (no glass on this PC: not checked)"); return; }
                Check(ShaderStore.FilePath.StartsWith(Log.DirOverride), "a test wrote into the real folder");
                Check(File.Exists(ShaderStore.FilePath) && Built() == 0, "built again although they are kept");
                var b = File.ReadAllBytes(ShaderStore.FilePath); b[b.Length / 2] ^= 255; File.WriteAllBytes(ShaderStore.FilePath, b);
                Check(Built() == StageShaders.All.Length, "a damaged file was used"); Check(Built() == 0, "not kept again");
                File.WriteAllBytes(ShaderStore.FilePath, new byte[5]); Check(Built() == StageShaders.All.Length, "a cut file was used");
            }
            finally { StageHub.AllowedForTest = was; }
        }

        static void StWake() => OnGlass((w, hub) =>
        {
            Check(StageHub.MeansAfresh(Message.Create(IntPtr.Zero, 0x218, (IntPtr)0x12, IntPtr.Zero)) && StageHub.MeansAfresh(Message.Create(IntPtr.Zero, 0x218, (IntPtr)7, IntPtr.Zero))
                && StageHub.MeansAfresh(Message.Create(IntPtr.Zero, 0x7E, IntPtr.Zero, IntPtr.Zero)) && !StageHub.MeansAfresh(Message.Create(IntPtr.Zero, 0x218, (IntPtr)4, IntPtr.Zero)), "the messages");
            AtRest(); int n = hub.Frames; var before = hub.Grab(); AtRest();
            StageHub.AfreshAll(); Pump(300); Check(hub.Alive && hub.Frames > n && w.HostForTest.Up, "not drawn again");
            AtRest(); n = hub.Frames; Pump(300); Check(hub.Frames == n, "it never rests again");
            w.ShowPageFor("Devices", null); Pump(300); Check(hub.Frames > n, "stopped drawing");
            before.Dispose();
        });

        static void StGone() => OnGlass((w, hub) =>
        {
            AtRest();
            // the device goes away without a word, as it does in sleep
            foreach (var g in ((Dictionary<long, GlassGpu>)typeof(GlassCards).GetField("here", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetValue(null)).Values) g.LostForTest = true;
            StageHub.AfreshAll(); Check(!hub.Alive && !w.HostForTest.Taken, "still on the dead card");
            Check(Until(() => w.HostForTest.Up), "no glass after the card came back"); Pump(200);
            Check(StageHub.Now(w).Frames > 0 && !GlassCards.Broken, "not drawn");
            GlassCards.ResetLossesForTest();
        });

        static void StMany()
        {
            var l = new List<DateTime>(); var t = new DateTime(2027, 1, 1);
            Check(!GlassCards.TooMany(l, t) && !GlassCards.TooMany(l, t.AddMinutes(1)) && GlassCards.TooMany(l, t.AddMinutes(2)), "three in a row");
            l.Clear(); Check(!GlassCards.TooMany(l, t) && !GlassCards.TooMany(l, t.AddMinutes(6)) && !GlassCards.TooMany(l, t.AddMinutes(11)), "spread out");
        }
    }
}
