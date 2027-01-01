using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Echoa
{
    // The liquid glass on the graphics card, in a window with sample devices. Pictures: EchoaTests.exe glass <dir>.
    // Frame times and the CPU at rest: EchoaTests.exe glass-speed.
    static partial class Tests
    {
        static TestHost GlassHostData()
        {
            var h = Host();
            string[] names = { "Speakers (Realtek)", "Studio headphones", "Living room TV" };
            for (int i = 0; i < 3; i++) h.Snap.Devices[i].Name = names[i];
            h.Snap.Inputs[0].Name = "Microphone Array"; h.Snap.Inputs[0].Vol = .72f;
            h.Snap.Inputs.Add(Dev("M1", true)); h.Snap.Inputs[1].Name = "Headset microphone"; h.Snap.Inputs[1].Vol = .4f;
            for (int i = 0; i < 9; i++) h.Shazams.Add(new ShazamFind { Title = i == 3 ? "أغنية طويلة Mixed" : "Song number " + i, Artist = "Artist " + i, Time = DateTime.Now.AddHours(-i * 7) });
            return h;
        }

        // sample outputs, microphones and apps
        static void Real(TestHost h)
        {
            var o = h.Snap.Devices; o.Clear();
            DevSnap Out(string id, string name, string sub, int form, string win, float vol) { var d = new DevSnap { Id = id, Name = name, Sub = sub, FormFactor = form, WinName = win, Vol = vol }; o.Add(d); h.S.Dev(id).Label = win; return d; }
            var xm = Out("xm", "SonyXM5", "Bluetooth", 3, "WH-1000XM5", .61f); xm.Bluetooth = true; xm.Battery = 50; h.S.Dev("xm").Rename = "SonyXM5"; h.S.Dev("xm").Cap = .85f; h.S.Dev("xm").AutoDefault = true; h.S.Dev("xm").Fallback = "sp"; h.S.CapsOn = h.S.RulesOn = true;
            void A(DevSnap d, string exe, string name, float v, bool on) => d.Apps.Add(new AppSnap { Key = exe, Exe = exe, Name = name, Vol = v, Active = on, Pids = { 1 } });
            A(xm, "discord.exe", "Discord", 1, false); A(xm, "chrome.exe", "Google Chrome", .88f, false); A(xm, "blend.exe", "Blend", 1, true); A(xm, "spotify.exe", "Spotify", .96f, true); A(xm, "kairos.exe", "Kairos", 1, false); A(xm, "osu!.exe", "osu!(lazer)", .37f, false);
            xm.Apps[5].OutputId = "xm"; xm.Apps[4].Muted = true;
            var cab = Out("cab", "Sony XM5", "Cable", 3, "Headphones", .46f); for (int i = 0; i < 8; i++) A(cab, "a" + i + ".exe", "App " + i, .5f, false);
            var sp = Out("sp", "Speakers", "Realtek", 1, "Speakers (Realtek)", 1); for (int i = 0; i < 3; i++) A(sp, "b" + i + ".exe", "App " + i, .5f, false);
            Out("g5", "Odyssey G50SF", "Monitor", 9, "Odyssey", .5f); Out("sm", "Sonar Microphone", "SteelSeries", 1, "SteelSeries Sonar - Microphone", 1); Out("sc", "Sonar Chat", "SteelSeries", 1, "SteelSeries Sonar - Chat", 1);
            foreach (var id in new[] { "g5", "sm", "sc" }) h.S.Dev(id).Hidden = true;
            foreach (var id in new[] { "o1", "o2", "o3" }) { h.S.Dev(id).Label = id == "o3" ? "Living room TV" : "Headphones (WH-1000XM4)"; h.S.Dev(id).Vol = .4f; }
            h.Snap.DefaultId = "xm";
            var m = h.Snap.Inputs; m.Clear();
            m.Add(new DevSnap { Id = "m1", Input = true, Name = "Sonar Microphone", Sub = "SteelSeries", Vol = 1, Muted = true }); m.Add(new DevSnap { Id = "m2", Input = true, Name = "Microphone Array", Sub = "Realtek", Vol = 1 }); m.Add(new DevSnap { Id = "m3", Input = true, Name = "Steam Streaming Microphone", Sub = "Steam", Vol = .98f });
            h.Snap.DefaultInputId = "m1";
            foreach (var a in new[] { ("antigravity.exe", .33f), ("blend.exe", 1f), ("chrome.exe", .88f), ("claude.exe", .91f), ("mpv.net.exe", 1f), ("osu!.exe", .37f), ("silverpalaceclient-win64-shipping.exe", .08f), ("spotify.exe", .96f) }) h.S.AppVolumes[a.Item1] = a.Item2;
            h.S.AppNames["silverpalaceclient-win64-shipping.exe"] = "Silver Palace";
        }

        // on the screen, because Windows gives no picture of a window that isn't, and without taking the keys from what he's doing
        sealed class QuietWindow : MainWindow { public QuietWindow(TestHost h, string page) : base(h, page, null) { } protected override bool ShowWithoutActivation => true; }
        static MainWindow Quiet(TestHost h, string page)
        {
            var w = new QuietWindow(h, page) { StartPosition = FormStartPosition.Manual, Location = Screen.AllScreens.Last().WorkingArea.Location, ShowInTaskbar = false };
            w.Show(); Pump(300);
            return w;
        }

        static void Shot(Form w, string file) { using (var b = StageHub.Now(w)?.Grab()) { if (b == null) Console.WriteLine("no stage for " + file); else b.Save(file, ImageFormat.Png); } }

        static int GlassShots(string dir)
        {
            Directory.CreateDirectory(dir);
            var t = Stopwatch.StartNew();
            Console.WriteLine("probe " + StageHub.Probe() + " in " + t.ElapsedMilliseconds + " ms");
            var at = new Point(-5000, -5000);
            StageHub.CursorForTest = () => at;
            foreach (var m in Environment.GetCommandLineArgs().Contains("dark") ? new[] { ThemeMode.Oled, ThemeMode.Dark } : new[] { ThemeMode.Oled })
            {
                Theme.SetMode(m);
                var h = GlassHostData(); Real(h);
                var w = Quiet(h, "Inputs");
                h.Main = w;
                w.Size = new Size(1010, 760);
                Pump(500);
                foreach (var p in new[] { "Inputs", "Devices", "Apps", "Shazams", "Settings" })
                {
                    w.ShowPageFor(p, null);
                    if (p == "Devices" && m == ThemeMode.Oled) { Pump(70); Shot(w, Path.Combine(dir, "moving.png")); }
                    Pump(1200);
                    Shot(w, Path.Combine(dir, Theme.ModeName(m) + "-" + p + ".png"));
                    if (p == "Devices")     // the light under the mouse, near the row's right end
                    {
                        var list = (PickList)G(w, "pick"); var row = (Rectangle)C(list, "RowRect", 1);
                        at = list.PointToScreen(new Point(row.Right - 20, row.Bottom - 6)); FI(list.GetType(), "hover").SetValue(list, 1); list.Invalidate();
                        Pump(500); Shot(w, Path.Combine(dir, Theme.ModeName(m) + "-hover.png"));
                        at = new Point(-5000, -5000); FI(list.GetType(), "hover").SetValue(list, -1); list.Invalidate();
                    }
                }
                void Hot(string file)
                {
                    w.ShowPageFor("Inputs", null); Pump(900);
                    var list = (Control)G(w, "mix"); var p = new Point(90, 30);
                    at = list.PointToScreen(p); C(list, "OnMouseMove", M(p, MouseButtons.None));
                    Pump(500); Shot(w, Path.Combine(dir, Theme.ModeName(m) + "-" + file + ".png")); at = new Point(-5000, -5000); C(list, "OnMouseLeave", EventArgs.Empty);
                }
                if (m == ThemeMode.Oled) try
                {
                    var host0 = (SmoothScrollHost)G(w, "settingsScroll"); for (int i = 0; i < 6; i++) C(host0, "ScrollWheel", -120); Pump(1200); Shot(w, Path.Combine(dir, "oled-Settings2.png"));
                    Glass.Set(true, .62f, false, true, GlassLight.Accent, false); Hot("accentlight");
                    Glass.Set(true, .62f, false, true, GlassLight.Lens, false); Hot("lens");
                    Glass.Set(false, .62f, false, true, GlassLight.Lens, false); Hot("off");
                    Glass.Set(true, .62f, true, false, GlassLight.Lens, false); Hot("reduced-white");
                }
                finally { Glass.Set(true, .62f, false, true, GlassLight.Lens, false); }
                Console.WriteLine(StageHub.Now(w)?.StateForTest);
                if (m == ThemeMode.Oled)
                {
                    // larger, in the same window: at once, and when all is still
                    w.ShowPageFor("Devices", null); Pump(900); h.ZoomLive = true; h.SetZoom(130); Pump(400); Shot(w, Path.Combine(dir, "oled-zoom130.png"));
                    foreach (var pg in new[] { "Settings", "Apps", "Inputs" }) { w.ShowPageFor(pg, null); Pump(1500); Shot(w, Path.Combine(dir, "oled-130-" + pg + ".png")); }
                    w.Size = new Size(1040, 840); w.ShowPageFor("Devices", null); ((PickList)G(w, "pick")).Select("sp"); Pump(1200); Shot(w, Path.Combine(dir, "oled-hint.png"));
                    h.SetZoom(100);
                }
                w.Close(); w.Dispose();
            }
            if (Directory.Exists(Log.DirOverride)) foreach (var f in Directory.GetFiles(Log.DirOverride, "*.log")) Console.WriteLine(File.ReadAllText(f));
            return 0;
        }

        static double P(List<double> l, double q) => l.Count == 0 ? 0 : l[(int)((l.Count - 1) * q)];

        static int GlassSpeed()
        {
            StageHub.Probe();
            Theme.SetMode(ThemeMode.Oled);
            foreach (var screen in Screen.AllScreens)
            {
                var w = Quiet(GlassHostData(), "Settings");
                w.Location = screen.WorkingArea.Location; Pump(900);
                Console.WriteLine(screen.DeviceName + " " + screen.Bounds + (screen.Primary ? " primary" : ""));
                string[] pg = { "Devices", "Settings", "Inputs", "Shazams", "Apps" };
                var took = new List<double>(); var gaps = new List<double>(); var made = new List<double>(); long last = 0;
                StageHub.FrameForTest = ms => { took.Add(ms); made.Add(StageHub.ComposeForTest); long n = Stopwatch.GetTimestamp(); if (last != 0) gaps.Add((n - last) * 1000.0 / Stopwatch.Frequency); last = n; };
                void Run(string what, Action<int> each, int n)
                {
                    took.Clear(); gaps.Clear(); made.Clear(); last = 0; int painted = Glaze.PaintedForTest;
                    for (int i = 0; i < n; i++) { each(i); var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < 350) { Application.DoEvents(); System.Threading.Thread.Sleep(0); } }
                    took.Sort(); gaps.Sort(); made.Sort();
                    Console.WriteLine($"  {what}: {took.Count} frames; work {P(took, .5):0.00} ms, 95% {P(took, .95):0.00}, worst {P(took, 1):0.00} (putting together {P(made, .5):0.00}, 95% {P(made, .95):0.00}); from frame to frame {P(gaps, .5):0.00}, 95% {P(gaps, .95):0.00}, 99% {P(gaps, .99):0.00}; {Glaze.PaintedForTest - painted} pictures painted");
                }
                Run("pages, first time", i => w.ShowPageFor(pg[i % 5], null), 5);
                Run("pages, again", i => w.ShowPageFor(pg[i % 5], null), 10);
                if (screen.Primary) foreach (var q in pg)
                {
                    w.ShowPageFor(q, null); Pump(900);
                    var fr = (StageFrame)G(StageHub.Now(w), "frame"); var host0 = w.HostForTest;
                    var t = Stopwatch.StartNew(); int made0 = GC.CollectionCount(0);
                    for (int i = 0; i < 400; i++) { fr.Dt = .004f; fr.Begin(); host0.Compose(fr); fr.End(); }
                    Console.WriteLine($"  putting {q} together at rest: {t.Elapsed.TotalMilliseconds / 400:0.000} ms, {GC.CollectionCount(0) - made0} collections in 400");
                }
                w.ShowPageFor("Settings", null); Pump(600);
                var host = (SmoothScrollHost)G(w, "settingsScroll");
                Run("settings, scrolling", i => C(host, "ScrollWheel", i % 8 < 4 ? -120 : 120), 12);
                StageHub.FrameForTest = null;
                if (screen.Primary)
                {
                    Pump(1500);
                    int frames = StageHub.Now(w).Frames;
                    var me = Process.GetCurrentProcess(); var c0 = me.TotalProcessorTime; var idle = Stopwatch.StartNew();
                    var end = new Timer { Interval = 8000 }; bool over = false; end.Tick += (o, e) => over = true; end.Start();
                    while (!over) { Application.DoEvents(); if (!over) WaitMessage(); }
                    end.Dispose(); me.Refresh();
                    Console.WriteLine($"  at rest: {(me.TotalProcessorTime - c0).TotalMilliseconds:0} ms of CPU in {idle.Elapsed.TotalSeconds:0.0} s, {StageHub.Now(w).Frames - frames} frames");
                }
                w.Close(); w.Dispose();
            }
            return 0;
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool WaitMessage();
    }
}
