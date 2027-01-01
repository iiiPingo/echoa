using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Echoa
{
    // The settings window's own title bar and its way back.
    static partial class Tests
    {
        static void RunTopBar()
        {
            UI("top bar: Windows is told which part is which", BarParts);
            UI("top bar: maximize and restore three times keeps the size and cuts nothing off", BarRestore);
            UI("top bar: minimize and restore keeps the size", BarMinimize);
            UI("top bar: nothing lies under it, at 100 and 150%", BarRoom);
            UI("top bar: back and forward over three pages, with the scroll place", BarTrail);
            UI("top bar: the side buttons work, their release does nothing twice", BarSides);
            UI("top bar: back first closes an open menu", BarMenu);
            UI("top bar: arrows with nowhere to go are dead", BarDead);
            UI("top bar: flat, in every theme", BarFlat);
            UI("glass menu: the tray's has its own stage and gives it back", TrayGlass);
            UI("glass menu: one that reaches past the window is whole, with a tooltip in the window", BarGlassExtras);
        }

        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        static IntPtr Spot(Point p) => (IntPtr)((p.Y & 0xffff) << 16 | p.X & 0xffff);
        static int Hit(MainWindow w, Point p) => (int)SendMessage(w.Handle, 0x84, IntPtr.Zero, Spot(w.PointToScreen(p)));

        static void WithWindow(string page, Action<MainWindow> a) { var w = Quiet(GlassHostData(), page); try { Pump(80); a(w); } finally { w.Close(); w.Dispose(); Pump(20); } }

        static void BarParts() => WithWindow("Inputs", w =>
        {
            Check(w.Text == "Echoa" && w.FormBorderStyle == FormBorderStyle.Sizable, "the window's name or frame changed");
            foreach (int id in new[] { 8, 9, 20 }) Check(Hit(w, Mid(w.CapButtonForTest(id))) == id, "button " + id + " is " + Hit(w, Mid(w.CapButtonForTest(id))));
            Check(Hit(w, Mid(w.CapButtonForTest(1))) == 1 && Hit(w, Mid(w.CapButtonForTest(2))) == 1, "arrows");
            Check(Hit(w, new Point(w.ClientSize.Width / 2, 20)) == 2, "the bar doesn't drag");
            Check(Hit(w, new Point(w.ClientSize.Width / 2, 1)) == 12 && Hit(w, new Point(2, 1)) == 13 && Hit(w, new Point(w.ClientSize.Width - 2, 1)) == 14, "top edge");
            Check(w.PointToScreen(Point.Empty).Y == w.Top, "Windows' title bar is still there");
        });

        static void BarRestore() => WithWindow("Inputs", w =>
        {
            var was = w.Bounds; var inside = w.ClientSize;
            for (int i = 0; i < 3; i++)
            {
                w.WindowState = FormWindowState.Maximized; Pump(60);
                var at = w.RectangleToScreen(w.ClientRectangle); var scr = Screen.FromHandle(w.Handle).WorkingArea;
                Check(at.Top >= scr.Top && at.Left >= scr.Left && at.Right <= scr.Right && at.Bottom <= scr.Bottom && at.Width > scr.Width - 8 && at.Height > scr.Height - 8, "maximized " + at + " on " + scr);
                w.WindowState = FormWindowState.Normal; Pump(60);
                Check(w.Size == was.Size && w.ClientSize == inside, "restored " + w.Size + ", was " + was.Size);
            }
        });

        static void BarMinimize() => WithWindow("Inputs", w =>
        {
            var was = w.Size;
            for (int i = 0; i < 2; i++) { w.WindowState = FormWindowState.Minimized; Pump(60); w.WindowState = FormWindowState.Normal; Pump(60); Check(w.Size == was, "came back as " + w.Size + ", was " + was); }
        });

        static void BarRoom()
        {
            foreach (int dpi in new[] { 96, 144 })
            {
                int was = Dpi.ForTest; Dpi.ForTest = dpi;
                try
                {
                    using (Theme.ForScreen(dpi))
                    WithWindow("Devices", w =>
                    {
                        int cap = (int)G2(w, "CapH");
                        Check(cap == (int)Math.Round(38 * dpi / 96f), "height " + cap);
                        for (int i = 0; i < 5; i++) Check(w.PageBoundsForTest(i).Top >= cap && w.PageBoundsForTest(i).Bottom <= w.ClientSize.Height, "page " + i + " " + w.PageBoundsForTest(i));
                        Check(((Rectangle)C(w, "LogoRect")).Top >= cap, "the logo");
                        var c = w.CapButtonForTest(20); var m = w.CapButtonForTest(9);
                        Check(c.Right == w.ClientSize.Width - (int)Math.Round(6 * dpi / 96f) && c.X - m.X == (int)Math.Round(32 * dpi / 96f), "places");
                    });
                }
                finally { Dpi.ForTest = was; }
            }
        }

        static void BarTrail() => WithWindow("Settings", w =>
        {
            var list = (IKeepsPlace)G(w, "settingsScroll");
            list.Down = 90; int down = list.Down; Check(down > 0, "Settings doesn't scroll");
            w.ShowPageFor("Devices", null); w.ShowPageFor("Apps", null);
            list.Down = 0;
            Check(w.Browse(-1) && w.PageKey == "devices" && w.Browse(-1) && w.PageKey == "settings", "back: " + w.PageKey);
            Check(list.Down == down, "place " + list.Down + ", was " + down);
            Check(!w.Browse(-1) && w.Browse(1) && w.Browse(1) && w.PageKey == "apps" && !w.Browse(1), "forward: " + w.PageKey);
            w.Browse(-1); w.ShowPageFor("Inputs", null);
            Check(!w.CanBrowse(1) && w.WayLengthForTest == 3, "a new page ends the way forward");
            object[] k = { new Message(), Keys.Alt | Keys.Left };
            Check((bool)C(w, "ProcessCmdKey", k) && w.PageKey == "devices", "Alt+Left");
        });

        static void BarSides() => WithWindow("Inputs", w =>
        {
            w.ShowPageFor("Devices", null); w.ShowPageFor("Apps", null);
            var child = w.Controls.Cast<Control>().First(c => c.Visible).Handle;
            Check(w.SideButtonForTest(child, 1) && w.PageKey == "devices", "button 4 over a list: " + w.PageKey);
            Check(w.SideButtonForTest(child, 1, 0x20C) && w.PageKey == "devices", "the release went back too");
            Check(w.SideButtonForTest(w.Handle, 1, 0x20D) && w.PageKey == "inputs", "a quick second press");
            Check(w.SideButtonForTest(w.Handle, 2) && w.PageKey == "devices", "button 5");
        });

        static void BarMenu() => WithWindow("Inputs", w =>
        {
            w.ShowPageFor("Devices", null);
            var m = Menus.Make(Theme.Ui(9.5f));
            var showing = (System.Collections.IList)typeof(Menus).GetField("showing", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).GetValue(null);
            showing.Add(m);
            Check(w.Browse(-1) && w.PageKey == "devices", "went back over an open menu");
            m.Dispose(); Check(showing.Count == 0, "the menu is still listed");
            Check(w.Browse(-1) && w.PageKey == "inputs", "then back");
        });

        static void BarDead() => WithWindow("Inputs", w =>
        {
            Check(!w.CanBrowse(-1) && !w.CanBrowse(1), "a fresh window has nowhere to go");
            foreach (int id in new[] { 1, 2 }) { var e = M(Mid(w.CapButtonForTest(id))); C(w, "OnMouseMove", e); C(w, "OnMouseDown", e); C(w, "OnMouseUp", e); }
            Check(w.PageKey == "inputs", "moved");
            w.ShowPageFor("Apps", null); var b = M(Mid(w.CapButtonForTest(1)));
            C(w, "OnMouseMove", b); C(w, "OnMouseDown", b); C(w, "OnMouseUp", b);
            Check(w.PageKey == "inputs", "the arrow doesn't go back");
        });

        static void BarFlat()
        {
            var was = Theme.Mode;
            try
            {
                foreach (ThemeMode t in Enum.GetValues(typeof(ThemeMode)))
                {
                    Theme.SetMode(t);
                    WithWindow("Inputs", w =>
                    {
                        w.CapHoverForTest = 20; Pump(200);
                        using (var b = new Bitmap(w.ClientSize.Width, w.ClientSize.Height)) using (var g = Graphics.FromImage(b))
                        {
                            C(w, "OnPaint", new PaintEventArgs(g, new Rectangle(Point.Empty, b.Size)));
                            var r = w.CapButtonForTest(20); var c = b.GetPixel(r.X + r.Width / 2, r.Y + 4);
                            Check(c.R > c.G + 60, t + ": close isn't red, " + c);
                        }
                    });
                }
            }
            finally { Theme.SetMode(was); }
        }

        static void BarGlassExtras() => OnGlass((w, hub) =>
        {
            var m = Menus.Make(Theme.Ui(9.5f));
            foreach (var t in new[] { "First", "Second", "Third", "Fourth" }) m.Items.Add(new ToolStripMenuItem(t) { AutoSize = false, Size = new Size(200, 32), Checked = t == "Second" });
            m.CreateControl(); m.PerformLayout();
            Native.SetWindowPos(w.Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x13); w.TopMost = true; Pump(50);
            var place = new Rectangle(w.PointToScreen(new Point(400, w.ClientSize.Height - 60)), m.Size);
            Check(GlassMenu.Take(m, place), "no glass menu"); Pump(700);
            Check(StageHub.Now(w).Screen.Contains(place), "the menu is cut off: " + StageHub.Now(w).Screen + " " + place);
            ((ToolTip)G(w, "tip")).SetToolTip(w, "Collapse sidebar"); C(w, "ShowGlassTip", w, "Collapse sidebar"); Pump(500);
            Check(G(w, "tipOver") != null, "the tooltip is gone");
            if (Environment.GetEnvironmentVariable("ECHOA_SEE") is string see) using (var b = StageHub.Now(w).Grab()) b.Save(see + "extras.png", ImageFormat.Png);
            GlassMenu.Close(m); C(w, "EndGlassTip"); Pump(100); AtRest();
            Check(StageHub.Now(w).Screen.Size == w.ClientSize, "it didn't settle back");
            m.Dispose();
        });

        // over nothing of Echoa's (the tray icon): the menu has a small stage of its own, and gives it back
        static void TrayGlass()
        {
            var was = StageHub.AllowedForTest; StageHub.AllowedForTest = null;
            try
            {
                if (!StageHub.Probe() || !StageHub.Ready) { Console.WriteLine("  (no glass on this PC: not checked)"); return; }
                for (int i = 0; i < 3; i++)
                {
                    var m = Menus.Make(Theme.Ui(9.5f));
                    foreach (var t in new[] { "Open Echoa", "Exit" }) m.Items.Add(new ToolStripMenuItem(t) { AutoSize = false, Size = new Size(200, 32) });
                    _ = m.Handle; m.PerformLayout();
                    Check(GlassMenu.Take(m, new Rectangle(-19000, -19000, m.Width, m.Height)), "no glass"); Pump(300);
                    var hub = StageHub.Now(m); Check(hub != null && hub.Frames > 0, "nothing drawn");
                    if (i == 0 && Environment.GetEnvironmentVariable("ECHOA_SEE") is string see) using (var b = hub.Grab()) b.Save(see + "tray.png", ImageFormat.Png);
                    if (i == 1) m.Dispose();        // gone in the middle of it
                    else { GlassMenu.Close(m); Pump(100); AtRest(); m.Dispose(); }
                    Pump(100); AtRest();
                    Check(GlassMenu.OpenForTest == 0, "left behind");
                }
            }
            finally { StageHub.AllowedForTest = was; }
        }

        // EchoaTests.exe top-bar <dir>
        static int TopBarShots(string dir)
        {
            Directory.CreateDirectory(dir); StageHub.Probe();
            foreach (var (t, name) in new[] { (ThemeMode.Oled, "oled"), (ThemeMode.Light, "light") })
            {
                Theme.SetMode(t);
                var w = Quiet(GlassHostData(), "Inputs"); w.ShowPageFor("Settings", null); Pump(500);
                w.CapHoverForTest = 20; Pump(500);
                using (var b = StageHub.Now(w).Grab()) b.Save(Path.Combine(dir, "bar-" + name + ".png"), ImageFormat.Png);
                w.Close(); w.Dispose();
            }
            return 0;
        }
    }
}
