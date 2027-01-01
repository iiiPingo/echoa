using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Echoa
{
    // The window's own title bar, as in Refill: back and forward at the left, the three window buttons at the right, and the
    // rest drags it. Windows keeps the frame (shadow, edges, snapping, the system menu) and is told which part is which, so
    // its snap menu opens on the maximize button and a double click, a right click and a drag do what they do everywhere.
    partial class MainWindow
    {
        const int HTCLIENT = 1, HTCAPTION = 2, HTMIN = 8, HTMAX = 9, HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14, HTCLOSE = 20;
        const int BackArrow = 1, ForwardArrow = 2;
        static readonly int[] capIds = { HTCLOSE, HTMAX, HTMIN, BackArrow, ForwardArrow };

        int CapH => S(38);          // the strip across the top: the sidebar and the pages both start under it

        Rectangle CapBtn(int id)
        {
            int d = S(28), y = S(5), step = S(32), left = S(6), right = ClientSize.Width - S(6) - d;
            switch (id)
            {
                case BackArrow: return new Rectangle(left, y, d, d);
                case ForwardArrow: return new Rectangle(left + step, y, d, d);
                case HTCLOSE: return new Rectangle(right, y, d, d);
                case HTMAX: return new Rectangle(right - step, y, d, d);
                default: return new Rectangle(right - 2 * step, y, d, d);
            }
        }

        // the button at a point. Close reaches the window's edge, so the corner of a maximized window still closes it
        int CapAt(Point p)
        {
            if (p.Y < 0 || p.Y >= CapH) return 0;
            int gap = S(2);
            foreach (int id in capIds)
            {
                var r = CapBtn(id);
                if (p.X >= r.X - gap && (p.X < r.Right + gap || id == HTCLOSE)) return id;
            }
            return 0;
        }

        int capOver, capDown;
        internal Rectangle CapButtonForTest(int id) => CapBtn(id);
        internal int CapHoverForTest { get => capOver; set => CapHover(value); }

        void CapDirty() { if (IsHandleCreated && !IsDisposed) Invalidate(new Rectangle(0, 0, ClientSize.Width, CapH)); }
        void CapHover(int id)
        {
            if (id == capOver) return;
            capOver = id;
            if (id == 0 || id != capDown) capDown = 0;
            CapDirty();
        }

        bool CapWorks(int id) => id == BackArrow ? CanBrowse(-1) : id != ForwardArrow || CanBrowse(1);
        string CapGlyph(int id) => id == BackArrow ? "\uE72B" : id == ForwardArrow ? "\uE72A" : id == HTMIN ? "\uE921" : id == HTCLOSE ? "\uE8BB" : WindowState == FormWindowState.Maximized ? "\uE923" : "\uE922";

        // thin icons at rest; clear glass under the mouse, red only for close
        void ComposeCap()
        {
            foreach (int id in capIds)
            {
                var r = (RectangleF)CapBtn(id);
                bool works = CapWorks(id), over = capOver == id && works;
                float h = Glaze.S(this, "ch" + id, over ? 1 : 0, 20, .5f, 0), p = Glaze.S(this, "cp" + id, capDown == id && works ? 1 : 0, 30, .4f, 0), seen = Motion.Clamp01(h);
                using (Glaze.Zoomed(r, (1 + .09f * h) * (1 - .12f * p)))
                {
                    if (seen > .01f)
                    {
                        if (id == HTCLOSE) Glaze.Fill(r, Color.FromArgb((int)(235 * seen), Theme.Red), r.Height / 2);
                        if (over) Glaze.Hot(r, r.Height / 2, capDown == id, null, "cap" + id);
                    }
                    Drawn.Draw(Glaze.Nowhere, CapGlyph(id), r, CapInk(id, works, seen), CapSize(id), .062f, 1.1f);
                }
            }
        }
        Color CapInk(int id, bool works, float h) => !works ? Color.FromArgb(110, Theme.Dim) : Theme.Mix(Theme.Mix(Theme.Sub, Theme.Text, .35f), id == HTCLOSE ? Color.White : Theme.Text, h);
        int CapSize(int id) => S(id <= ForwardArrow ? 17 : 15);

        void DrawCap(Graphics g)
        {
            foreach (int id in capIds)
            {
                var r = CapBtn(id);
                bool works = CapWorks(id);
                float h = Motion.Tween(this, "ch" + id, capOver == id && works ? 1f : 0f, 120f), p = Motion.Tween(this, "cp" + id, capDown == id && works ? 1f : 0f, 80f);
                if (h > .02f) Theme.Fill(g, r, id == HTCLOSE ? Color.FromArgb((int)(235 * h), Theme.Red) : Color.FromArgb((int)((24 + 14 * p) * h), Theme.Wash), r.Height / 2f);
                Drawn.Draw(g, CapGlyph(id), r, CapInk(id, works, h), CapSize(id), .062f, 1.1f);
            }
        }

        // ------------------------------------------------------------ the frame
        [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int index, uint dpi);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Native.RECT r);
        [DllImport("user32.dll")] static extern bool TrackMouseEvent(ref TrackMouse t);
        [DllImport("shell32.dll")] static extern IntPtr SHAppBarMessage(int msg, ref AppBar data);
        [DllImport("user32.dll")] static extern IntPtr GetSystemMenu(IntPtr h, bool revert);
        [DllImport("user32.dll")] static extern int EnableMenuItem(IntPtr menu, int item, int flags);
        [DllImport("user32.dll")] static extern bool SetMenuDefaultItem(IntPtr menu, int item, int byPosition);
        [DllImport("user32.dll")] static extern int TrackPopupMenu(IntPtr menu, int flags, int x, int y, int reserved, IntPtr h, IntPtr rect);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] struct TrackMouse { public int Size, Flags; public IntPtr Hwnd; public int Hover; }
        [StructLayout(LayoutKind.Sequential)] struct AppBar { public int Size; public IntPtr Hwnd; public int Callback, Edge; public Native.RECT Rc; public IntPtr Param; }

        // the invisible edge Windows keeps round a window to take hold of, on this window's screen
        Size Frame()
        {
            try
            {
                uint d = IsHandleCreated ? GetDpiForWindow(Handle) : (uint)Math.Max(96, madeFor);
                if (d == 0) d = 96;
                int pad = GetSystemMetricsForDpi(92, d);
                return new Size(GetSystemMetricsForDpi(32, d) + pad, GetSystemMetricsForDpi(33, d) + pad);
            }
            catch (EntryPointNotFoundException) { int pad = GetSystemMetrics(92); return new Size(GetSystemMetrics(32) + pad, GetSystemMetrics(33) + pad); }
        }

        protected override Size SizeFromClientSize(Size client)
        {
            var f = Frame();
            return new Size(client.Width + 2 * f.Width, client.Height + f.Height);      // no title bar of Windows' own on top
        }

        // Back from maximized or minimized WinForms sets the old size again with a title bar's height added, and the window
        // would grow each time. Windows has already put it back as it was.
        bool posChanged;
        protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
        {
            if (posChanged && WindowState == FormWindowState.Normal && (specified & BoundsSpecified.Size) != 0 && GetWindowRect(Handle, out var now))
            { width = now.Right - now.Left; height = now.Bottom - now.Top; }
            base.SetBoundsCore(x, y, width, height, specified);
        }

        // a taskbar that hides itself comes back only when a maximized window leaves it a sliver of its edge
        static void LeaveTaskbar(ref Native.RECT r, Rectangle screen)
        {
            for (int edge = 0; edge < 4; edge++)
            {
                var d = new AppBar { Edge = edge, Rc = new Native.RECT { Left = screen.Left, Top = screen.Top, Right = screen.Right, Bottom = screen.Bottom } };
                d.Size = Marshal.SizeOf(d);
                if (SHAppBarMessage(0xB, ref d) == IntPtr.Zero) continue;       // ABM_GETAUTOHIDEBAREX
                if (edge == 0) r.Left += 2; else if (edge == 1) r.Top += 2; else if (edge == 2) r.Right -= 2; else r.Bottom -= 2;
            }
        }

        // Windows' own window menu, where the title bar was right-clicked
        void SystemMenu(IntPtr at)
        {
            var menu = GetSystemMenu(Handle, false);
            if (menu == IntPtr.Zero) return;
            bool big = WindowState == FormWindowState.Maximized;
            void Can(int item, bool on) => EnableMenuItem(menu, item, on ? 0 : 1);
            Can(0xF120, big); Can(0xF010, !big); Can(0xF000, !big); Can(0xF020, true); Can(0xF030, !big);   // restore, move, size, minimize, maximize
            SetMenuDefaultItem(menu, 0xF060, 0);
            var p = PointOf(at);
            int did = TrackPopupMenu(menu, 0x100, p.X, p.Y, 0, Handle, IntPtr.Zero);                        // TPM_RETURNCMD
            if (did != 0) PostMessage(Handle, 0x112, (IntPtr)did, at);                                      // WM_SYSCOMMAND
        }

        static Point PointOf(IntPtr l) { long v = l.ToInt64(); return new Point(unchecked((short)(v & 0xffff)), unchecked((short)(v >> 16 & 0xffff))); }

        // true: the message is dealt with
        bool CapMessage(ref Message m)
        {
            switch (m.Msg)
            {
                case 0x83:      // WM_NCCALCSIZE
                {
                    if (m.LParam == IntPtr.Zero) return false;
                    var before = (Native.RECT)Marshal.PtrToStructure(m.LParam, typeof(Native.RECT));
                    base.WndProc(ref m);            // Windows' edges on every side, then the title bar's room goes to the window
                    var after = (Native.RECT)Marshal.PtrToStructure(m.LParam, typeof(Native.RECT));
                    bool big = IsZoomed(m.HWnd);
                    after.Top = before.Top + (big ? Frame().Height : 0);        // a maximized window hangs over the screen by its edge
                    if (big) LeaveTaskbar(ref after, Screen.FromRectangle(before.ToRect()).Bounds);
                    Marshal.StructureToPtr(after, m.LParam, false);
                    m.Result = IntPtr.Zero;
                    return true;
                }
                case 0x317: m.LParam = (IntPtr)(m.LParam.ToInt64() & ~2L); return false;        // WM_PRINT: without Windows' old title bar over this one
                case 0x24:      // WM_GETMINMAXINFO
                    // said here and not with MinimumSize: setting that activates the window, and the flyout in use would close
                    base.WndProc(ref m);
                    if (!least.IsEmpty) { Marshal.WriteInt32(m.LParam, 24, least.Width); Marshal.WriteInt32(m.LParam, 28, least.Height); }
                    return true;
                case 0x47:      // WM_WINDOWPOSCHANGED
                {
                    bool was = posChanged; posChanged = true;
                    try { base.WndProc(ref m); } finally { posChanged = was; }
                    return true;
                }
                case 0x84:      // WM_NCHITTEST
                {
                    base.WndProc(ref m);
                    if ((int)m.Result != HTCLIENT) return true;
                    var p = PointToClient(PointOf(m.LParam));
                    int edge = (int)Math.Round(6 * madeFor / 96f), corner = edge * 2;
                    if (!IsZoomed(Handle) && p.Y < edge) m.Result = (IntPtr)(p.X < corner ? HTTOPLEFT : p.X >= ClientSize.Width - corner ? HTTOPRIGHT : HTTOP);
                    else if (p.Y < CapH) { int at = CapAt(p); m.Result = (IntPtr)(at >= HTMIN ? at : at > 0 ? HTCLIENT : HTCAPTION); }
                    return true;
                }
                case 0xA0:      // WM_NCMOUSEMOVE
                {
                    int at = (int)m.WParam;
                    CapHover(at == HTMIN || at == HTMAX || at == HTCLOSE ? at : 0);
                    var t = new TrackMouse { Flags = 0x12, Hwnd = Handle };     // TME_LEAVE | TME_NONCLIENT
                    t.Size = Marshal.SizeOf(t);
                    TrackMouseEvent(ref t);
                    return false;
                }
                case 0x2A2: if (capOver >= HTMIN) CapHover(0); return false;    // WM_NCMOUSELEAVE
                case 0xA4: case 0xA5:                                           // right button on the bar
                    if (m.Msg == 0xA5 && (int)m.WParam != 0) SystemMenu(m.LParam);
                    return true;
                case 0xA1: case 0xA3:                                           // left button down, double click
                {
                    int at = (int)m.WParam;
                    if (at != HTMIN && at != HTMAX && at != HTCLOSE) return false;
                    capOver = capDown = at; CapDirty();
                    return true;    // or Windows draws its own old buttons over these
                }
                case 0xA2:                                                      // left button up
                {
                    int at = (int)m.WParam, down = capDown;
                    capDown = 0; CapDirty();
                    if (at != HTMIN && at != HTMAX && at != HTCLOSE) return false;
                    if (at != down) return true;
                    if (at == HTCLOSE) BeginInvoke((Action)Close);
                    else { capOver = 0; WindowState = at == HTMIN ? FormWindowState.Minimized : WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; }
                    return true;
                }
            }
            return false;
        }
    }
}
