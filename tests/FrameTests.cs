using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace Echoa
{
    // The one clock everything moves on, and the glass when its graphics card changes or goes away.
    static partial class Tests
    {
        static void RunFrames()
        {
            UI("frames: a step for each picture while something moves, and nothing at all at rest", FramesRest);
            UI("frames: a timer that stops itself or another inside a step is left alone after that", FramesStopInside);
            UI("frames: glass follows its window to a screen another card drives", FramesOtherCard);
            UI("frames: a lost graphics card starts the glass again", FramesLost);
        }

        static void FramesRest()
        {
            int n = 0; var t = new FrameTimer(); t.Tick += (o, e) => n++;
            t.Start(); t.Start(); Pump(300);
            Check(n >= 8, "only " + n + " steps in 300 ms");
            Check(FramePacer.Running, "should run");
            t.Dispose(); Pump(60);
            int was = n, steps = FramePacer.StepsForTest;
            Pump(400);
            Check(!FramePacer.Running && n == was && FramePacer.StepsForTest == steps, "still " + (FramePacer.StepsForTest - steps) + " steps at rest");
        }

        static void FramesStopInside()
        {
            int a = 0, b = 0; var x = new FrameTimer(); var y = new FrameTimer();
            x.Tick += (o, e) => { a++; x.Stop(); y.Stop(); };
            y.Tick += (o, e) => b++;
            x.Start(); y.Start(); Pump(150);
            Check(a == 1 && b == 0, a + " and " + b);
            y.Start(); Pump(100); y.Stop(); x.Dispose(); y.Dispose();
            Check(b > 0, "didn't start again");
        }

        static void OnGlass(Action<MainWindow, StageHub> what)
        {
            var was = StageHub.AllowedForTest; StageHub.AllowedForTest = null;
            MainWindow w = null;
            try
            {
                if (!StageHub.Probe()) { Console.WriteLine("  (no glass on this PC: not checked)"); return; }
                w = Quiet(GlassHostData(), "Settings"); Pump(300);
                var hub = StageHub.Now(w); Check(hub != null && hub.Frames > 0, "no glass");
                what(w, hub);
            }
            finally { Adapters.ForTest = null; w?.Close(); w?.Dispose(); Pump(50); StageHub.AllowedForTest = was; }
        }

        static void FramesOtherCard() => OnGlass((w, hub) =>
        {
            long here = Adapters.For(w.Handle), other = Adapters.AllForTest().FirstOrDefault(c => c != here);
            if (other == 0) { Console.WriteLine("  (one graphics card: not checked)"); return; }
            Adapters.ForTest = other;
            hub.Wake(); for (int i = 0; i < 60 && hub.CardForTest != other; i++) Pump(50);      // the other card is made meanwhile
            Check(hub.Alive && hub.CardForTest == other, "still drawn on the first card");
            int n = hub.Frames; w.ShowPageFor("Devices", null); Pump(300);
            Check(hub.Alive && hub.Frames > n, "stopped drawing");
        });

        static void FramesLost() => OnGlass((w, hub) =>
        {
            hub.LoseForTest();
            Pump(300);
            Check(!hub.Alive, "the broken stage is still there");
            Check(w.HostForTest.Up && StageHub.Now(w).Frames > 0, "no glass after the card came back");
        });
    }
}
