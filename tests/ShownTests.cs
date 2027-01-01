using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Echoa
{
    // What a screen really shows, asked from Windows (desktop duplication), not how often we drew.
    // EchoaTests.exe shown [other]: the window and the flyout on every screen; other: drawn on the card that doesn't drive it.
    static unsafe class Shown
    {
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point p, uint how);
        static IntPtr Q(IntPtr o, string iid) => Ptr.Need(o, iid);

        /// <summary>Counts the new pictures of the screen at this place until it is told to stop.</summary>
        public static Func<(int pictures, double seconds, double p95)> Count(Point at)
        {
            var ready = new ManualResetEventSlim(); var stop = new ManualResetEventSlim(); var done = new ManualResetEventSlim();
            int n = 0; double secs = 0; var gaps = new List<double>(); Exception bad = null;
            new Thread(() =>
            {
                IntPtr f = IntPtr.Zero, dup = IntPtr.Zero; GlassGpu gpu = null;
                try
                {
                    var id = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); Ptr.Ok(Ptr.CreateDXGIFactory2(0, ref id, out f), "factory");
                    var mon = MonitorFromPoint(at, 2); byte* d = stackalloc byte[128];
                    for (uint i = 0; dup == IntPtr.Zero; i++)
                    {
                        IntPtr a; if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Ptr.At(f, 7))(f, i, &a) < 0) break;
                        for (uint k = 0; dup == IntPtr.Zero; k++)
                        {
                            IntPtr o; if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Ptr.At(a, 7))(a, k, &o) < 0) break;
                            ((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Ptr.At(o, 7))(o, d);
                            if (*(IntPtr*)(d + 88) == mon)
                            {
                                gpu = new GlassGpu(a, true); var o1 = Q(o, "00cddea8-939b-4b83-a340-a685226666cc"); IntPtr p;
                                Ptr.Ok(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Ptr.At(o1, 22))(o1, gpu.Device, &p), "duplicate"); dup = p; Ptr.Free(ref o1);
                            }
                            Ptr.Free(ref o);
                        }
                        Ptr.Free(ref a);
                    }
                    if (dup == IntPtr.Zero) throw new Exception("no such screen");
                    long* info = stackalloc long[8]; long first = 0, last = 0;
                    ready.Set();
                    while (!stop.IsSet)
                    {
                        IntPtr r; int hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, long*, IntPtr*, int>)Ptr.At(dup, 8))(dup, 50, info, &r);
                        if (hr == unchecked((int)0x887A0027)) continue;
                        Ptr.Ok(hr, "next");
                        if (info[0] != 0) { if (first == 0) first = info[0]; else { n += (int)*(uint*)(info + 2); gaps.Add((info[0] - last) * 1000.0 / Stopwatch.Frequency); } last = info[0]; }
                        Ptr.Free(ref r); ((delegate* unmanaged[Stdcall]<IntPtr, int>)Ptr.At(dup, 14))(dup);
                    }
                    secs = (last - first) / (double)Stopwatch.Frequency;
                }
                catch (Exception ex) { bad = ex; }
                finally { Ptr.Free(ref dup); Ptr.Free(ref f); gpu?.Dispose(); ready.Set(); done.Set(); }
            }) { IsBackground = true }.Start();
            ready.Wait();
            return () => { stop.Set(); done.Wait(); if (bad != null) Console.WriteLine("    (" + bad.Message + ")"); gaps.Sort(); return (n, secs, gaps.Count == 0 ? 0 : gaps[(int)(gaps.Count * .95)]); };
        }
    }

    static partial class Tests
    {
        static void Spin(int ms) { var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(0); } }

        static int ShownSpeed(bool other)
        {
            if (!FramePacer.ScreenOnForTest()) { Console.WriteLine("The screens are off: Windows shows nothing now, so there is nothing to measure."); return 2; }
            StageHub.Probe(); Theme.SetMode(ThemeMode.Oled);
            foreach (var screen in Screen.AllScreens)
            {
                Console.WriteLine(screen.DeviceName + " " + screen.Bounds.Size);
                if (screen.Primary) Console.WriteLine("cards " + string.Join(", ", Adapters.AllForTest().Select(x => x.ToString("X"))) + "; Windows' own choice is the first");
                var work = new List<double>(); StageHub.FrameForTest = ms => work.Add(ms);
                void Say(string what, (int n, double s, double p95) r) { work.Sort(); Console.WriteLine($"  {what}: screen {r.n / Math.Max(.001, r.s):0} pictures a second (95% within {r.p95:0.0} ms); drawn {work.Count / Math.Max(.001, r.s):0} a second, work {P(work, .5):0.00} ms, 95% {P(work, .95):0.00}"); }

                var w = Quiet(GlassHostData(), "Settings"); w.Location = screen.WorkingArea.Location; Pump(300);
                if (other) { long here = Adapters.For(w.Handle); Adapters.ForTest = Adapters.AllForTest().First(x => x != here); w.Close(); w.Dispose(); w = Quiet(GlassHostData(), "Settings"); w.Location = screen.WorkingArea.Location; Pump(300); }
                Native.SetWindowPos(w.Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x13);      // over the others, without taking the keys
                if (Environment.GetEnvironmentVariable("ECHOA_SEE") is string see) using (var b = new Bitmap(900, 700)) { Pump(200); using (var g = Graphics.FromImage(b)) g.CopyFromScreen(screen.Bounds.Location, Point.Empty, b.Size); b.Save(see + screen.Bounds.Width + ".png"); }
                Console.WriteLine("  its card " + Adapters.For(w.Handle).ToString("X"));
                string[] pg = { "Devices", "Settings", "Inputs", "Shazams", "Apps" };
                for (int i = 0; i < 5; i++) { w.ShowPageFor(pg[i], null); Spin(250); }
                work.Clear(); var c = Shown.Count(screen.Bounds.Location);
                for (int i = 0; i < 14; i++) { w.ShowPageFor(pg[i % 5], null); Spin(250); }
                Say("window", c());
                w.Close(); w.Dispose();
                Adapters.ForTest = null;

                // the rate itself: how often the one clock steps while something moves (a screen with a dynamic rate tells programs 60)
                using (var t = new FrameTimer()) { t.Start(); Spin(500); int a = FramePacer.StepsForTest; var run = Stopwatch.StartNew(); Spin(1000); Console.WriteLine($"  the clock: {(FramePacer.StepsForTest - a) / run.Elapsed.TotalSeconds:0} steps a second"); }

                var p = new EchoaPanel(RealHost()) { SuppressHide = true, Location = screen.WorkingArea.Location }; p.Relayout();
                void Open() { C(p, "TakeStage"); if (!p.Visible) p.Show(); }
                Open(); Spin(700); work.Clear(); c = Shown.Count(screen.Bounds.Location);
                for (int i = 0; i < 8; i++) { p.HidePanel(); Spin(180); Open(); Spin(350); }
                Say("flyout", c()); p.Dispose();
            }
            StageHub.FrameForTest = null;
            return 0;
        }
    }
}
