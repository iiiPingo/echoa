using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Echoa
{
    // The room the flyout and the menus may use on a screen. Windows' own working area leaves out a taskbar that is always
    // there, but not one that hides itself: with auto-hide on it is the whole screen, and the bar slides over whatever is at
    // its edge. This takes the shown thickness of such a bar off as well.
    static class WorkAreas
    {
        public const int None = -1, Left = 0, Top = 1, Right = 2, Bottom = 3;   // the same numbers as Windows' ABE_*

        public struct Area
        {
            public Rectangle Room;   // the working area without any bar
            public int Side;         // the edge the taskbar is on (Bottom when there is none on this screen)
        }

        // ------------------------------------------------------------ the maths (pure, tested)
        // work without a bar of this thickness on this edge. What the working area already leaves free there counts, so a bar
        // is never taken off twice; a thickness that can't be right is held to a quarter of the screen.
        public static Rectangle Without(Rectangle screen, Rectangle work, int edge, int thickness)
        {
            if (edge < Left || edge > Bottom || thickness <= 0 || screen.Width <= 0 || screen.Height <= 0) return work;
            int most = (edge == Left || edge == Right ? screen.Width : screen.Height) / 4;
            int free = edge == Left ? work.Left - screen.Left : edge == Top ? work.Top - screen.Top : edge == Right ? screen.Right - work.Right : screen.Bottom - work.Bottom;
            int take = Math.Min(thickness, most) - Math.Max(0, free);
            if (take <= 0) return work;
            switch (edge)
            {
                case Left: return Rectangle.FromLTRB(work.Left + take, work.Top, work.Right, work.Bottom);
                case Top: return Rectangle.FromLTRB(work.Left, work.Top + take, work.Right, work.Bottom);
                case Right: return Rectangle.FromLTRB(work.Left, work.Top, work.Right - take, work.Bottom);
                default: return Rectangle.FromLTRB(work.Left, work.Top, work.Right, work.Bottom - take);
            }
        }

        // the bar window's own size, however much of it shows right now
        public static int Thickness(Rectangle bar, int edge) => edge == Left || edge == Right ? bar.Width : bar.Height;

        // which edge of the screen a bar lies on; a hidden one lies almost entirely past that edge
        public static int EdgeOf(Rectangle screen, Rectangle bar)
        {
            if (bar.Width <= 0 || bar.Height <= 0) return None;
            if (bar.Width >= bar.Height) return bar.Top + bar.Height / 2 < screen.Top + screen.Height / 2 ? Top : Bottom;
            return bar.Left + bar.Width / 2 < screen.Left + screen.Width / 2 ? Left : Right;
        }

        // the edge something is kept free on (a bar that is always there)
        public static int SideOf(Rectangle screen, Rectangle work)
        {
            if (work.Bottom < screen.Bottom) return Bottom;
            if (work.Top > screen.Top) return Top;
            if (work.Left > screen.Left) return Left;
            if (work.Right < screen.Right) return Right;
            return Bottom;
        }

        // a popup's box moved into the room
        public static Rectangle Inside(Rectangle box, Rectangle room)
        {
            int x = Math.Max(room.Left, Math.Min(box.X, room.Right - box.Width)), y = Math.Max(room.Top, Math.Min(box.Y, room.Bottom - box.Height));
            return new Rectangle(x, y, box.Width, box.Height);
        }

        // ------------------------------------------------------------ asking Windows
        [StructLayout(LayoutKind.Sequential)] struct APPBARDATA { public int cbSize; public IntPtr hWnd; public int uCallbackMessage; public int uEdge; public Native.RECT rc; public IntPtr lParam; }
        [DllImport("shell32.dll")] static extern IntPtr SHAppBarMessage(int msg, ref APPBARDATA d);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Native.RECT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        const int ABM_GETSTATE = 4, ABM_GETTASKBARPOS = 5, ABM_GETAUTOHIDEBAREX = 11, ABS_AUTOHIDE = 1;

        static APPBARDATA Ask() => new APPBARDATA { cbSize = Marshal.SizeOf(typeof(APPBARDATA)) };

        public static Area At(Point p) => On(Screen.FromPoint(p));

        public static Area On(Screen s)
        {
            Rectangle screen = s.Bounds, work = s.WorkingArea;
            try
            {
                if (HidingBar(s, out int edge, out int thick))
                    return new Area { Room = Without(screen, work, edge, thick), Side = edge };
            }
            catch (Exception ex) { Log.Crash(ex); }
            return new Area { Room = work, Side = SideOf(screen, work) };
        }

        static bool HidingBar(Screen s, out int edge, out int thick)
        {
            var screen = s.Bounds;
            foreach (int e in new[] { Bottom, Top, Left, Right })
            {
                var d = Ask();
                d.uEdge = e;
                d.rc = new Native.RECT { Left = screen.Left, Top = screen.Top, Right = screen.Right, Bottom = screen.Bottom };
                IntPtr h = SHAppBarMessage(ABM_GETAUTOHIDEBAREX, ref d);
                if (h == IntPtr.Zero || !GetWindowRect(h, out var r)) continue;
                edge = e; thick = Thickness(r.ToRect(), e);
                if (thick > 0) return true;
            }
            edge = None; thick = 0;
            var st = Ask();
            if (((int)SHAppBarMessage(ABM_GETSTATE, ref st) & ABS_AUTOHIDE) == 0) return false;
            var pos = Ask();
            if (s.Primary && SHAppBarMessage(ABM_GETTASKBARPOS, ref pos) != IntPtr.Zero)
            {
                edge = pos.uEdge; thick = Thickness(pos.rc.ToRect(), edge);
                if (thick > 0) return true;
            }
            for (IntPtr h = IntPtr.Zero; (h = FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero;)
            {
                if (!GetWindowRect(h, out var r) || Screen.FromHandle(h).DeviceName != s.DeviceName) continue;
                edge = EdgeOf(screen, r.ToRect()); thick = Thickness(r.ToRect(), edge);
                if (thick > 0) return true;
            }
            return false;
        }
    }

    // How many dots per inch each screen has. Echoa is told apart per screen (PerMonitorV2 in the manifest), so Windows never
    // stretches it: every window makes its fonts and measures for the screen it is on.
    static class Dpi
    {
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Native.POINT p, int flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out int x, out int y);
        [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int index, int dpi);
        public const int WM_DPICHANGED = 0x02E0;
#pragma warning disable CS0649   // set only by the tests
        internal static int ForTest;
#pragma warning restore CS0649

        public static readonly int OfSystem = ReadSystem();
        static int ReadSystem() { try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return Math.Max(96, (int)Math.Round(g.DpiX)); } catch { return 96; } }

        public static int At(Point p)
        {
            if (ForTest > 0) return ForTest;
            try { if (GetDpiForMonitor(MonitorFromPoint(new Native.POINT { X = p.X, Y = p.Y }, 2), 0, out int x, out _) == 0 && x >= 48) return x; }
            catch { }   // Windows 7 and Mono: one scale for everything
            return OfSystem;
        }

        public static int Highest()
        {
            int most = 0;
            foreach (var s in Screen.AllScreens) most = Math.Max(most, At(new Point(s.Bounds.X + s.Bounds.Width / 2, s.Bounds.Y + s.Bounds.Height / 2)));
            return most == 0 ? OfSystem : most;
        }

        // the size of a notification-area icon on the main screen, where the tray is
        public static int TrayIconPx
        {
            get
            {
                try { int px = GetSystemMetricsForDpi(49 /* SM_CXSMICON */, At(Point.Empty)); if (px > 0) return px; } catch { }
                return SystemInformation.SmallIconSize.Width;
            }
        }
    }
}
