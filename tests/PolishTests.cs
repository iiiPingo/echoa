using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Echoa
{
    // Visual & motion upgrade tests: SpringFloat physics, 0% idle timer + timeEndPeriod pairing, SmoothUi, SPI_GETCLIENTAREAANIMATION, and warm Light contrast.
    static partial class Tests
    {
        static void RunPolish()
        {
            T("polish: SpringFloat converges without overshoot and preserves velocity on mid-flight retarget", PolishSpringPhysics);
            T("polish: SmoothUi defaults true and round-trips through settings.ini", PolishSmoothUiSetting);
            T("polish: warm Light palette hexes and contrast safety across Dark, OLED, and Light", PolishPaletteAndContrast);
            UI("polish: zero active timer at rest, paired timeEndPeriod(1), and hide/flush shutdown", PolishZeroIdleAndTimerPairing);
            UI("polish: turning off SmoothUi or SPI_GETCLIENTAREAANIMATION snaps immediately", PolishAnimationGates);
        }

        static void PolishSpringPhysics()
        {
            var sp = new SpringFloat(0f, 30f);
            sp.Retarget(100f);
            Check(!sp.IsSettled, "active after retarget");

            float prev = 0f;
            int steps = 0;
            while (sp.Step(0.008f) && steps < 500)
            {
                Check(sp.Value >= prev - 1e-4f && sp.Value <= 100.001f, "critically damped must not overshoot: " + sp.Value);
                prev = sp.Value;
                steps++;
            }
            Check(sp.IsSettled && Math.Abs(sp.Value - 100f) < 1e-4f && sp.Velocity == 0f, "settled cleanly at 100 in " + steps + " steps");

            // Mid-flight retarget preserves live position and positive velocity
            var mid = new SpringFloat(0f, 28f);
            mid.Retarget(100f);
            for (int i = 0; i < 6; i++) mid.Step(0.008f);
            float posBefore = mid.Value, velBefore = mid.Velocity;
            Check(posBefore > 5f && posBefore < 95f && velBefore > 10f, "moving mid-flight: pos=" + posBefore + " vel=" + velBefore);

            mid.Retarget(20f);
            Check(Math.Abs(mid.Value - posBefore) < 1e-6f && Math.Abs(mid.Velocity - velBefore) < 1e-6f, "retarget preserves live state");
            for (int i = 0; i < 250 && mid.Step(0.008f); i++) { }
            Check(mid.IsSettled && Math.Abs(mid.Value - 20f) < 1e-4f && mid.Velocity == 0f, "converged to retargeted 20");

            // Large hitch dt clamps safely without blowing up
            var hitch = new SpringFloat(0f, 30f);
            hitch.Retarget(50f);
            hitch.Step(3.5f);
            Check(!float.IsNaN(hitch.Value) && hitch.Value >= 0f && hitch.Value <= 50f, "dt clamped safely: " + hitch.Value);

            // Quintic ease-out endpoints and monotonicity
            Check(Motion.QuintOut(0f) == 0f && Motion.QuintOut(1f) == 1f, "quintic bounds");
            Check(Motion.QuintOut(0.5f) > 0.96f && Motion.QuintOut(0.5f) < 0.98f, "quintic 1-(1-0.5)^5 = 0.96875");
        }

        static void PolishSmoothUiSetting()
        {
            Check(new Settings().SmoothUi, "SmoothUi defaults to true");
            Check(!Settings.Parse(new[] { "smoothui=0" }).SmoothUi, "parse smoothui=0");
            Check(Settings.Parse(new[] { "smoothui=1" }).SmoothUi, "parse smoothui=1");
            Check(Settings.Parse(new[] { "volumememory=1" }).SmoothUi, "missing smoothui defaults to true");

            string f = TempFile();
            try
            {
                var s = new Settings { SmoothUi = false };
                Check(s.Serialize().Contains("smoothui=0"), "serialized smoothui=0");
                s.SaveTo(f);
                var loaded = Settings.LoadFile(f, out var err);
                Check(err == null && !loaded.SmoothUi, "round-trip smoothui=0");

                loaded.SmoothUi = true;
                loaded.SaveTo(f);
                Check(Settings.LoadFile(f, out _).SmoothUi, "round-trip smoothui=1");
            }
            finally { Clean(f); }
        }

        static void PolishPaletteAndContrast()
        {
            try
            {
                // Verify exact warm sand Light palette hexes
                var l = Palette.Light;
                Check(Theme.Hex(l.Bg) == "#D8D0C3", "Light Bg " + Theme.Hex(l.Bg));
                Check(Theme.Hex(l.Nav) == "#CEC5B6", "Light Nav " + Theme.Hex(l.Nav));
                Check(Theme.Hex(l.Card) == "#E5DED2", "Light Card " + Theme.Hex(l.Card));
                Check(Theme.Hex(l.CardHi) == "#DED6C8", "Light CardHi " + Theme.Hex(l.CardHi));
                Check(Theme.Hex(l.Chip) == "#CFC6B7", "Light Chip " + Theme.Hex(l.Chip));
                Check(Theme.Hex(l.CardHover) == "#C6BCA9", "Light CardHover " + Theme.Hex(l.CardHover));
                Check(Theme.Hex(l.Track) == "#BFB6A7", "Light Track " + Theme.Hex(l.Track));
                Check(Theme.Hex(l.Border) == "#BEB4A4", "Light Border " + Theme.Hex(l.Border));
                Check(Theme.Hex(l.Hairline) == "#BEB4A4", "Light Hairline " + Theme.Hex(l.Hairline));
                Check(Theme.Hex(l.Text) == "#1A1714", "Light Text " + Theme.Hex(l.Text));
                Check(Theme.Hex(l.Sub) == "#574F46", "Light Sub " + Theme.Hex(l.Sub));
                Check(Theme.Hex(l.MenuBack) == "#E5DED2", "Light MenuBack " + Theme.Hex(l.MenuBack));
                Check(Theme.Hex(l.MenuHi) == "#CFC6B7", "Light MenuHi " + Theme.Hex(l.MenuHi));
                Check(Theme.Hex(l.MenuSep) == "#BEB4A4", "Light MenuSep " + Theme.Hex(l.MenuSep));

                var testAccents = Theme.Presets.Concat(new[]
                {
                    Color.FromArgb(255, 246, 200), // custom pale cream
                    Color.FromArgb(24, 30, 56),    // custom deep navy
                }).ToArray();

                foreach (var mode in new[] { ThemeMode.Dark, ThemeMode.Oled, ThemeMode.Light })
                {
                    Theme.SetMode(mode);
                    Check(Surface.ContrastRatio(Theme.Text, Theme.Bg) >= 10.0, mode + " primary text contrast on Bg");
                    Check(Surface.ContrastRatio(Theme.Text, Theme.Card) >= 10.0, mode + " primary text contrast on Card");
                    Check(Surface.ContrastRatio(Theme.Sub, Theme.Bg) >= 4.5, mode + " muted Sub contrast on Bg: " + Surface.ContrastRatio(Theme.Sub, Theme.Bg));
                    Check(Surface.ContrastRatio(Theme.Sub, Theme.Card) >= 4.5, mode + " muted Sub contrast on Card: " + Surface.ContrastRatio(Theme.Sub, Theme.Card));

                    foreach (var acc in testAccents)
                    {
                        Theme.SetAccent(acc);
                        double inkRatio = Surface.ContrastRatio(acc, Theme.Ink);
                        Check(inkRatio >= 4.2, mode + " InkOnAccent contrast for " + Theme.Hex(acc) + " was " + inkRatio);
                        double textRatioCard = Surface.ContrastRatio(Theme.AccentText, Theme.Card);
                        Check(textRatioCard >= 3.2, mode + " AccentText contrast on Card for " + Theme.Hex(acc) + " was " + textRatioCard);
                        double textRatioBg = Surface.ContrastRatio(Theme.AccentText, Theme.Bg);
                        Check(textRatioBg >= 3.2, mode + " AccentText contrast on Bg for " + Theme.Hex(acc) + " was " + textRatioBg);
                    }
                }
            }
            finally
            {
                Theme.SetMode(ThemeMode.Dark);
                Theme.SetAccent(Theme.DefaultAccent);
            }
        }

        static void PolishZeroIdleAndTimerPairing()
        {
            Motion.SetSmoothUi(true);
            Motion.SystemAnimationsOverrideForTest = true;
            Motion.FlushAll();
            var h = Host();
            var p = Flyout(h);
            try
            {
                Check(!Motion.TimerRunningForTest && !Motion.HighResActiveForTest && Motion.ActiveCountForTest == 0, "starts completely idle");
                int beginsBefore = Motion.BeginPeriodCountForTest;
                int endsBefore = Motion.EndPeriodCountForTest;
                Check(beginsBefore == endsBefore, "balanced before start");

                // Seed slot then retarget to wake 120fps coordinator
                Check(Motion.Spring(p, "testSpring", 0f, 32f) == 0f, "first read seeds without animating");
                Check(!Motion.TimerRunningForTest, "still idle after seed");

                Motion.Spring(p, "testSpring", 1f, 32f);
                Check(Motion.TimerRunningForTest && Motion.HighResActiveForTest, "timer + timeBeginPeriod(1) active while animating");
                Check(Motion.BeginPeriodCountForTest == beginsBefore + 1 && Motion.EndPeriodCountForTest == endsBefore, "timeBeginPeriod(1) called once");

                // Same target from OnPaint must not reset progress
                Motion.StepForTest(0.032f);
                float midVal = Motion.Spring(p, "testSpring", 1f, 32f);
                Check(midVal > 0.2f && midVal < 1f, "progressed to " + midVal);

                // Step to convergence -> timer stops and timeEndPeriod(1) pairs cleanly
                for (int i = 0; i < 120 && Motion.ActiveCountForTest > 0; i++) Motion.StepForTest(0.016f);
                Check(Motion.ActiveCountForTest == 0 && !Motion.TimerRunningForTest && !Motion.HighResActiveForTest, "zero active timer at rest");
                Check(Motion.BeginPeriodCountForTest == Motion.EndPeriodCountForTest, "timeEndPeriod(1) paired on settle");

                // Hiding flyout mid-animation immediately stops window slots and pairs timeEndPeriod(1)
                Motion.Tween(p, "testTween", 0f, 180f);
                Motion.Tween(p, "testTween", 1f, 180f);
                Check(Motion.TimerRunningForTest && Motion.HighResActiveForTest, "tween active before hide");
                p.HidePanel();
                Check(!Motion.TimerRunningForTest && !Motion.HighResActiveForTest && Motion.ActiveCountForTest == 0, "HidePanel stops animations immediately");
                Check(Motion.BeginPeriodCountForTest == Motion.EndPeriodCountForTest, "timeEndPeriod(1) paired on HidePanel");
            }
            finally
            {
                p.Dispose();
                Motion.SystemAnimationsOverrideForTest = null;
                Motion.SetSmoothUi(true);
                Motion.FlushAll();
            }
        }

        static void PolishAnimationGates()
        {
            Motion.SetSmoothUi(true);
            Motion.SystemAnimationsOverrideForTest = true;
            Motion.FlushAll();
            var h = Host();
            var w = Window(h, "Settings", null);
            try
            {
                // Seed + start spring, then flip SmoothUi off -> instant flush + timer stop + timeEndPeriod(1)
                Motion.Spring(w, "gateSpring", 0f, 30f);
                Motion.Spring(w, "gateSpring", 10f, 30f);
                Check(Motion.TimerRunningForTest && Motion.HighResActiveForTest, "running before SmoothUi=false");

                Motion.SetSmoothUi(false);
                Check(!Motion.Enabled && !Motion.TimerRunningForTest && !Motion.HighResActiveForTest, "SmoothUi=false flushes and stops timer immediately");
                Check(Motion.BeginPeriodCountForTest == Motion.EndPeriodCountForTest, "timeEndPeriod(1) paired on SmoothUi=false");
                Check(Motion.Spring(w, "gateSpring", 25f, 30f) == 25f && !Motion.TimerRunningForTest, "snaps while SmoothUi=false");

                // Re-enable SmoothUi, disable SPI_GETCLIENTAREAANIMATION -> snaps immediately without waking timer
                Motion.SetSmoothUi(true);
                Motion.SystemAnimationsOverrideForTest = false;
                Check(!Motion.Enabled, "disabled when SPI_GETCLIENTAREAANIMATION is false");
                Motion.Tween(w, "spiTween", 0f, 180f);
                float snapped = Motion.Tween(w, "spiTween", 1f, 180f);
                Check(snapped == 1f && !Motion.TimerRunningForTest && !Motion.HighResActiveForTest, "SPI_GETCLIENTAREAANIMATION=false snaps immediately");
            }
            finally
            {
                w.Dispose();
                Motion.SystemAnimationsOverrideForTest = null;
                Motion.SetSmoothUi(true);
                Motion.FlushAll();
            }
        }
    }
}
