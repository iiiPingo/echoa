using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Echoa
{
    // One step for each picture of the screen, and only while something moves: a thread waits for Windows' next picture and asks
    // the windows' thread for a step; it waits again when that one is done, so a slow step never piles up work. At rest it
    // sleeps on an event and nothing runs. From Refill (Pacer in Glass\GlassHost.cs), and one thing more: a screen with a
    // changing rate shows 60 a second until a program asks for all of it.
    static class FramePacer
    {
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        [DllImport("dcomp.dll")] static extern int DCompositionWaitForCompositorClock(uint count, IntPtr handles, uint ms);
        [DllImport("dcomp.dll")] static extern int DCompositionBoostCompositorClock(bool on);
        const int Step = 0x8000 + 77;
        const int ScreenOff = unchecked((int)0xC01E0006);

        static readonly List<FrameTimer> moving = new List<FrameTimer>();
        static readonly AutoResetEvent go = new AutoResetEvent(false);
        static readonly bool hasClock = HasClock();      // Windows 11
        static Door door;
        static bool waiting, full;
        public static int StepsForTest;
        public static bool Running => moving.Count > 0;

        sealed class Door : NativeWindow
        {
            public Door() { CreateHandle(new CreateParams { Parent = (IntPtr)(-3) }); }
            protected override void WndProc(ref Message m) { if (m.Msg == Step) Go(); else base.WndProc(ref m); }
        }

        static bool HasClock()
        {
            try { DCompositionWaitForCompositorClock(0, IntPtr.Zero, 0); return true; }
            catch (Exception ex) when (ex is EntryPointNotFoundException || ex is DllNotFoundException) { return false; }
        }

        internal static void Start(FrameTimer t) { moving.Add(t); Next(); }
        internal static void Stop(FrameTimer t) { moving.Remove(t); if (!Running) FullRate(false); }

        static void Next()
        {
            FullRate(true);
            if (waiting) return;
            waiting = true;
            if (door == null)
            {
                door = new Door(); var to = door.Handle;
                new Thread(() => { while (go.WaitOne()) { WaitFrame(); PostMessage(to, Step, IntPtr.Zero, IntPtr.Zero); } }) { IsBackground = true, Name = "Glass pace", Priority = ThreadPriority.AboveNormal }.Start();
            }
            go.Set();
        }

        static void Go()
        {
            waiting = false;
            StepsForTest++;
            foreach (var t in moving.ToArray()) if (t.Enabled) Log.Safe(t.Step);
            if (Running) Next();
        }

        // DwmFlush also waits for the picture just sent to be shown, which skips every second one on a fast screen: only for Windows 10.
        // With the screen off both answer at once: then a plain pace, or it would never pause
        static void WaitFrame()
        {
            if (hasClock) { if (DCompositionWaitForCompositorClock(0, IntPtr.Zero, 100) != 0) Thread.Sleep(16); return; }
            long from = Stopwatch.GetTimestamp();
            if (DwmFlush() < 0 || (Stopwatch.GetTimestamp() - from) * 1000 / Stopwatch.Frequency < 1) Thread.Sleep(8);
        }

        static void FullRate(bool on) { if (on != full && hasClock) { full = on; DCompositionBoostCompositorClock(on); } }

        // Windows shows nothing then, so a speed measured then means nothing
        internal static bool ScreenOnForTest() => !hasClock || DCompositionWaitForCompositorClock(0, IntPtr.Zero, 200) != ScreenOff;
    }

    // Used like a Timer, but it ticks once for each picture of the screen.
    sealed class FrameTimer : IDisposable
    {
        public event EventHandler Tick;
        public bool Enabled { get; private set; }
        public void Start() { if (!Enabled) { Enabled = true; FramePacer.Start(this); } }
        public void Stop() { if (Enabled) { Enabled = false; FramePacer.Stop(this); } }
        internal void Step() => Tick?.Invoke(this, EventArgs.Empty);
        public void Dispose() { Stop(); Tick = null; }
    }
}
