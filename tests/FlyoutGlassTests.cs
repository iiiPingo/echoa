using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Echoa
{
    // The flyout, its menus and tooltips on the glass.
    static partial class Tests
    {
        // the flyout on the stage, off the screens; false when this PC has no glass
        static bool GlassFlyout(int dpi, Action<EchoaPanel, TestHost> a, Action<TestHost> before = null)
        {
            var was = StageHub.AllowedForTest; StageHub.AllowedForTest = null;
            int d = Dpi.ForTest; Dpi.ForTest = dpi;
            EchoaPanel p = null;
            try
            {
                if (!StageHub.Probe() || !StageHub.Ready) { Console.WriteLine("  (no glass on this PC: not checked)"); return false; }
                var h = RealHost(); before?.Invoke(h);
                p = new EchoaPanel(h) { SuppressHide = true, Location = new Point(-20000, -20000) }; h.Panel = p;
                p.Relayout();
                Check((bool)C(p, "TakeStage"), "the flyout didn't get its glass");
                p.Show(); Pump(700);
                a(p, h);
                return true;
            }
            finally { p?.Dispose(); Pump(30); Dpi.ForTest = d; StageHub.AllowedForTest = was; }
        }

        static Bitmap Cover()
        {
            var art = new Bitmap(80, 80);
            using (var g = Graphics.FromImage(art)) using (var b = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 80, 80), Color.FromArgb(30, 80, 170), Color.FromArgb(120, 200, 240), 60f)) g.FillRectangle(b, 0, 0, 80, 80);
            return art;
        }

        // a menu over the flyout that never opens on his desktop
        static ContextMenuStrip QuietMenu(EchoaPanel p, Point at)
        {
            var m = Menus.Make(Theme.Ui(9.5f));
            foreach (var t in new[] { "Mute", "Set volume limit", "-", "Play on", "Hide from flyout" })
                if (t == "-") m.Items.Add(new ToolStripSeparator()); else { var it = new ToolStripMenuItem(t) { AutoSize = false, Size = new Size(190, 32) }; if (t == "Play on") it.DropDownItems.Add("x"); m.Items.Add(it); }
            m.CreateControl(); m.PerformLayout();
            GlassMenu.Take(m, new Rectangle(p.PointToScreen(at), m.Size));
            return m;
        }

        static void RunFlyoutGlass()
        {
            UI("glass flyout: opens on the stage, closes with its picture on the way out, then rests", GfComeAndGo);
            UI("glass flyout: a click while it closes brings it back", GfAgain);
            UI("glass flyout: a held value is where the hand is", GfHeld);
            UI("glass flyout: a lost graphics card gives the flat flyout or new glass, never nothing", GfLost);
            UI("glass flyout: Reduce transparency frosts it, glass off draws the same in solid colours", GfSolid);
            UI("glass flyout: with Smooth UI off everything lands at once", GfStill);
            UI("glass flyout: the back button closes what lies on it, never the flyout", GfBack);
            UI("glass flyout: tooltips wait 420 ms and go with a click", GfTip);
            UI("glass menu: grows, drains back and leaves nothing behind", GfMenu);
            T("glass controls: a knob stays inside its track and the mouse counts the same way", GcKnob);
            UI("glass controls: a switch can be dragged, a click still flips it once", GcSwitch);
            UI("glass text: the room for words is their real width", GwWidth);
            T("glass settings: written, read back and kept in range", GsRound);
            UI("glass settings: every choice shows at once and is saved", GsLive);
            UI("glass controls: a picker lands on the part the pill is let go on", GcPick);
            UI("glass 50: opened and closed 50 times, handles stay flat", GfHandles);
        }

        // the last bit of a spring takes its time; after that nothing may run
        static void AtRest() { var t = System.Diagnostics.Stopwatch.StartNew(); while (FramePacer.Running && t.ElapsedMilliseconds < 3000) Pump(20); Check(!FramePacer.Running, "still drawing after 3 s"); }

        static void GfComeAndGo() => GlassFlyout(96, (p, h) =>
        {
            Check(p.Staged && p.Opacity < .01, "on the stage, the window unseen: " + p.Opacity);
            AtRest();
            var hub = p.StageForTest; int n = hub.Frames; Pump(400); Check(hub.Frames == n, "frames at rest: " + (hub.Frames - n));
            p.HidePanel();
            Check(!p.Visible && p.LeavingForTest, "the window goes at once, the picture follows");
            Pump(900);
            Check(!p.LeavingForTest && !p.Staged && !FramePacer.Running, "it never finished leaving");
        });

        static void GfAgain() => GlassFlyout(96, (p, h) =>
        {
            p.HidePanel(); Pump(20);
            Check((bool)C(p, "TakeStage") && !p.LeavingForTest, "not taken back"); p.Show(); Pump(700);
            AtRest(); Check(p.Visible && p.Staged, "not open");
        });

        static void GfHeld() => GlassFlyout(96, (p, h) =>
        {
            var t = (RectangleF)G(RowOf(p, "d|bt"), "Track");
            var d = h.Snap.Devices.First(x => x.Id == "bt");
            var at = M(new Point((int)Glaze.KnobX(t, .25f, Glaze.KnobW(1)), (int)t.Y + 2));
            C(p, "OnMouseDown", at); Pump(60);
            Check(Math.Abs(d.Vol - .25f) < .02f, "value " + d.Vol);
            C(p, "OnMouseUp", at);
        });

        static void GcKnob()
        {
            foreach (bool small in new[] { false, true })
                foreach (float s in new[] { 1f, 1.5f })
                {
                    var t = new RectangleF(40, 0, 130 * s, 5); float w = Glaze.KnobW(s, small);
                    Check(Math.Abs(Glaze.KnobX(t, 0, w) - w / 2 - t.X) < .01f && Math.Abs(Glaze.KnobX(t, 1, w) + w / 2 - t.Right) < .01f, "past the end of its track");
                    for (int i = 0; i <= 100; i++) Check(Math.Abs(Glaze.ValueAt(t, Glaze.KnobX(t, i / 100f, w), w) - i / 100f) < .001f, i + " is not where it is grabbed");
                }
        }

        static void GcSwitch()
        {
            using (var t = new Toggle("Test", 1f) { Width = 300 })
            {
                int told = 0; t.Changed += () => told++;
                void Click(int x) { C(t, "OnMouseDown", M(new Point(x, 14))); C(t, "OnClick", EventArgs.Empty); C(t, "OnMouseUp", M(new Point(x, 14))); }
                Click(20); Check(t.On && told == 1, "a click: " + t.On + " " + told);
                C(t, "OnMouseDown", M(new Point(290, 14))); C(t, "OnMouseMove", M(new Point(262, 14))); C(t, "OnClick", EventArgs.Empty); C(t, "OnMouseUp", M(new Point(262, 14)));
                Check(!t.On && told == 2, "dragged across: " + t.On + " " + told);
                C(t, "OnMouseDown", M(new Point(262, 14))); C(t, "OnMouseMove", M(new Point(270, 14))); C(t, "OnClick", EventArgs.Empty); C(t, "OnMouseUp", M(new Point(270, 14)));
                Check(!t.On && told == 2, "dragged a little and back");
            }
        }

        // room is measured as the words are really drawn, at every size
        static void GwWidth()
        {
            float was = Theme.Zoom; int dpi = Theme.ScreenDpi; var allowed = StageHub.AllowedForTest;
            try
            {
                StageHub.AllowedForTest = null; if (!StageHub.Probe()) return;
                foreach (int d in new[] { 96, 120, 144 }) foreach (int z in Theme.ZoomSteps)
                {
                    Theme.ScreenDpi = d; Theme.Zoom = z / 100f;
                    foreach (float pt in new[] { 8f, 9f, 10f }) using (var f = Theme.Ui(pt))
                        foreach (var t in new[] { "Google Chrome", "Bluetooth", "8 apps", "Sonar Microphone" })
                        {
                            float drawn = Glaze.Wide(t, f); int room = Ux.TextW(t, f);
                            if (room < drawn - .5f || room > drawn + 1.5f) throw new Exception($"{t} {pt}pt at {z} % on {d} dpi: {room} for {drawn:0.0}");
                        }
                }
            }
            finally { Theme.Zoom = was; Theme.ScreenDpi = dpi; StageHub.AllowedForTest = allowed; }
        }

        static void GsRound()
        {
            var s = new Settings { LiquidGlass = false, GlassClarity = 80, GlassReduce = true, GlassAccent = false, GlassLight = "accent", GlassCalm = true };
            var r = Settings.Parse(s.Serialize().ToArray());
            Check(!r.LiquidGlass && r.GlassClarity == 80 && r.GlassReduce && !r.GlassAccent && r.GlassLight == "accent" && r.GlassCalm, "not the same");
            Check(Settings.Parse(new[] { "glasslight=soft" }).GlassLight == "lens", "soft light is the clear lens now");
            r = Settings.Parse(new[] { "glassclarity=900", "glasslight=blue" });
            Check(r.LiquidGlass && r.GlassClarity == 100 && r.GlassLight == "lens" && r.GlassAccent && !r.GlassReduce && !r.GlassCalm, "defaults and limits");
        }

        static void GsLive()
        {
            var h = Host(); var w = Window(h, "Settings", null); var was = Theme.Picked;
            try
            {
                Theme.SetAccent(Color.FromArgb(76, 168, 255));
                var all = w.SettingsCardsForTest.SelectMany(c => c.Controls.Cast<Control>()).ToList();
                Toggle Named(string n) => all.OfType<Toggle>().Single(t => t.Text == n);
                void Flip(string n) => C(Named(n), "OnClick", EventArgs.Empty);
                Flip("Accent colour on the glass"); Check(!h.S.GlassAccent && Theme.Accent.ToArgb() == Color.FromArgb(236, 236, 236).ToArgb() && Theme.Picked.B == 255, "off-white, with the colour kept");
                Flip("Liquid glass"); Check(!Glass.Active && Theme.Accent.B == 255, "without glass the colour is back");
                Flip("Liquid glass"); Flip("Accent colour on the glass"); Check(Glass.Active && Theme.Accent.B == 255, "and on again");
                Flip("Reduce transparency"); Check(Glass.Clarity <= .12f, "frosted"); Flip("Reduce transparency");
                var light = all.OfType<Segmented>().Single(p => p.Items.Contains("Clear lens")); light.Pick(1); Check(Glass.Light == GlassLight.Accent && h.S.GlassLight == "accent", "accent"); Glass.LightColor(out float k); Check(k > 1 && Glass.LightColor(out _).B == 1, "a blue light");
                all.OfType<Segmented>().Single(p => p.Items.Contains("Calm")).Pick(1); Check(Glass.Calm && h.S.GlassCalm, "calm");
                foreach (var c in all) Check(c.Right <= c.Parent.Width && c.Left >= 0, c.GetType().Name + " past its card " + c.Bounds);
            }
            finally { w.Dispose(); Glass.Set(true, .62f, false, true, GlassLight.Lens, false); Theme.SetAccent(was); }
        }

        static void GcPick()
        {
            using (var p = new Segmented(1f, "One", "Two", "Three"))
            {
                int got = -1; p.Picked += i => got = i;
                C(p, "OnMouseDown", M(new Point(20, 18))); C(p, "OnMouseMove", M(new Point(p.Width + 60, 18)));
                Check(p.Index == 0 && got == -1, "it told before it was let go");
                C(p, "OnMouseUp", M(new Point(p.Width + 60, 18)));
                Check(p.Index == 2 && got == 2, "landed on " + p.Index);
                C(p, "OnMouseUp", M(new Point(20, 18))); Check(p.Index == 2, "let go without being pressed");
            }
        }

        static void GfLost() => GlassFlyout(96, (p, h) =>
        {
            p.StageForTest.LoseForTest(); Pump(500);
            Check(p.Visible && (p.Staged ? p.StageForTest.Frames > 0 : p.Opacity == 1), "nothing to see: " + p.Opacity);
        });

        static void GfSolid() => GlassFlyout(96, (p, h) =>
        {
            Check(Glass.IsOff(0) && !Glass.IsOff(1) && !Glass.IsOff(null), "Windows' switch");
            try
            {
                float clear = Glass.Clarity;
                Glass.SetSolid(true); Pump(60); Check(p.Staged && Glass.Clarity <= .12f, "frosted: " + Glass.Clarity);
                Glass.SetSolid(false); Check(Glass.Clarity == clear, "not clear again");
                Glass.Set(false, .62f, false, true, GlassLight.Lens, false); Pump(60);
                Check(p.Staged && p.Visible && p.StageForTest.Frames > 0 && GlassKind.Clears == 0, "off: the same shapes, solid");
                p.HidePanel(); Pump(500); Check((bool)C(p, "TakeStage"), "off: it can't open");
            }
            finally { Glass.SetSolid(false); Glass.Set(true, .62f, false, true, GlassLight.Lens, false); }
        });

        static void GfStill()
        {
            var f = typeof(Motion).GetField("smoothUi", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic); object was = f.GetValue(null);
            try
            {
                f.SetValue(null, false);
                GlassFlyout(96, (p, h) =>
                {
                    Pump(100); Check(!FramePacer.Running, "still moving");
                    p.HidePanel(); Check(!p.LeavingForTest && !p.Staged, "didn't go at once");
                });
            }
            finally { f.SetValue(null, was); }
        }

        static void GfBack() => GlassFlyout(96, (p, h) =>
        {
            void Press() { var e = M(new Point(200, 200), MouseButtons.XButton1); C(p, "OnMouseDown", e); C(p, "OnMouseUp", e); }
            C(p, "OpenPicker", true); Pump(200);
            Press(); Check(!(bool)G(p, "picking") && p.Visible, "the picker is still open");
            Press(); Check(p.Visible, "it closed the flyout");
        });

        static void GfTip() => GlassFlyout(96, (p, h) =>
        {
            object[] a = { null, null }; var parts = (List<KeyValuePair<string, Rectangle>>)C(p, "NpLayout", a);
            var at = Mid(parts.First(x => x.Key == "np#shz").Value);
            string Now() { object[] o = { null }; return (string)C(p, "TipNow", o); }
            C(p, "OnMouseMove", M(at)); Pump(200); Check(Now() == null, "too early");
            Pump(400); Check(Now() != null, "no tooltip");
            C(p, "OnMouseDown", M(at, MouseButtons.Middle)); Check(Now() == null, "stays after a click");
            C(p, "OnMouseLeave", EventArgs.Empty);
        });

        static void GfMenu() => GlassFlyout(96, (p, h) =>
        {
            var m = QuietMenu(p, new Point(120, 200)); Pump(600);
            AtRest(); Check(GlassMenu.OpenForTest == 1, "not open");
            GlassMenu.Close(m); Pump(100); AtRest();
            Check(GlassMenu.OpenForTest == 0, "still there");
            m.Dispose();
        });

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetGuiResources")] static extern int GuiCount(IntPtr p, int which);
        static void GfHandles() => GlassFlyout(96, (p, h) =>
        {
            var me = System.Diagnostics.Process.GetCurrentProcess();
            void Go(int n) { for (int i = 0; i < n; i++) { p.HidePanel(); Pump(i % 2 == 0 ? 8 : 60); C(p, "TakeStage"); p.Show(); Pump(40); } GC.Collect(); GC.WaitForPendingFinalizers(); Pump(100); me.Refresh(); }
            Go(8); int g0 = GuiCount(me.Handle, 0), u0 = GuiCount(me.Handle, 1), k0 = me.HandleCount;
            Go(50); int g1 = GuiCount(me.Handle, 0), u1 = GuiCount(me.Handle, 1), k1 = me.HandleCount;
            Console.WriteLine($"    GDI {g0} -> {g1}, USER {u0} -> {u1}, kernel {k0} -> {k1}");
            Check(g1 - g0 < 6 && u1 - u0 < 6 && k1 - k0 < 60, "handles grow");
        });

        // EchoaTests.exe glass-flyout <dir>
        static int GlassFlyoutShots(string dir)
        {
            Directory.CreateDirectory(dir);
            void Save(EchoaPanel p, string name) { using (var b = p.StageForTest.Grab()) b.Save(Path.Combine(dir, name + ".png"), ImageFormat.Png); }
            void Tall(TestHost h) { h.Media.Art = Cover(); for (int i = 0; i < 14; i++) h.Snap.Devices.First(d => d.Id == "bt").Apps.Add(App1("m" + i, "Application " + i, .5f)); }
            Theme.SetMode(ThemeMode.Oled);
            GlassFlyout(96, (p, h) => { Save(p, "1-rest"); }, h => { Real(h); h.MicOn = true; h.Media.Art = null; h.Media.Title = "Haikyuu!! Tokushuu! [1080p].mkv"; h.Media.Artist = ""; h.Media.App = "blend"; });
            GlassFlyout(144, (p, h) =>
            {
                p.GetType().GetField("scroll", Any).SetValue(p, 70); p.Relayout(); Pump(500); Save(p, "2-under-bars");
                var t = (RectangleF)G(RowOf(p, "a|bt|kairos"), "Track");
                C(p, "OnMouseMove", M(new Point((int)(t.X + t.Width * .5f), (int)(t.Y + 1)), MouseButtons.None)); Pump(600); Save(p, "3-under");
                C(p, "OnMouseDown", M(new Point((int)(t.X + t.Width * .5f), (int)(t.Y + 1)))); Pump(600); Save(p, "3-held");
                C(p, "OnMouseUp", M(new Point((int)(t.X + t.Width * .5f), (int)(t.Y + 1))));
                C(p, "OpenPicker", true); Pump(700); Save(p, "4-picker"); C(p, "OpenPicker", false); Pump(400);
                var m = QuietMenu(p, new Point(200, 250)); Pump(700); Save(p, "5-menu"); GlassMenu.Close(m); Pump(400); m.Dispose();
            }, Tall);
            GlassFlyout(96, (p, h) =>
            {
                h.ZoomLive = true; float zoom = Theme.Zoom;
                C(p, "OnMouseMove", M(new Point(4, 5))); C(p, "OnMouseDown", M(new Point(4, 5)));
                C(p, "OnMouseMove", M(new Point(4 - p.Width * 22 / 100, 5 - p.Height * 22 / 100))); Pump(300); Save(p, "8-dragged");
                C(p, "OnMouseUp", M(new Point(4 - p.Width * 22 / 100, 5 - p.Height * 22 / 100))); Pump(20); Save(p, "9-let-go"); Pump(900); Save(p, "a-settled");
                h.SetZoom(90); Pump(40); Save(p, "b-smaller"); Pump(1500); Save(p, "c-90");
                Theme.Zoom = zoom;
            }, h => { Real(h); h.MicOn = true; h.Media.Art = Cover(); });
            GlassFlyout(144, (p, h) =>
            {
                void Over(Rectangle r, string name) { C(p, "OnMouseMove", M(Mid(r), MouseButtons.None)); Pump(900); Save(p, name); }
                Over((Rectangle)G(RowOf(p, "d|xm"), "Mute"), "d-mute"); Over((Rectangle)G(RowOf(p, "a|xm|spotify.exe"), "Icon"), "e-app-icon"); Over((Rectangle)G(RowOf(p, "d|cab"), "Mute"), "f-other-mute");
                object[] a = { null, null }; Over(((List<KeyValuePair<string, Rectangle>>)C(p, "NpLayout", a)).First(x => x.Key == "np#prev").Value, "g-song");
            }, h => { Real(h); h.MicOn = true; h.Media.Art = null; });
            GlassFlyout(144, (p, h) => { Save(p, "7-big"); }, h => { Real(h); h.MicOn = true; h.Media.Art = Cover(); });
            return 0;
        }
    }
}
