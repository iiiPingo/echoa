using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Echoa
{
    // Changing the whole look (theme, accent, glass, size) happens behind a picture of the window as it was; once the new look
    // is on screen the picture fades out. It is a window of its own that the mouse goes through, and it never stays longer
    // than a second.
    sealed class LookCover : NativeWindow, IDisposable
    {
        const int FadeMs = 180, GiveUpMs = 800, LastMs = 1000;
        static LookCover current;
        public static bool Showing => current != null;

        readonly Form form;
        readonly SZ size;
        readonly Timer look = new Timer { Interval = 8 };
        readonly Stopwatch since = new Stopwatch();
        IntPtr shot;          // the picture, once: a fade only changes how much of it shows
        Func<bool> ready;
        long fadeFrom = -1;
        bool gone;

        // does the change, with the window as it was on top until the new look is there
        public static void Behind(Form f, Action change)
        {
            var c = Over(f);
            try { change(); }
            finally { c?.Lift(); }
        }

        static LookCover Over(Form f)
        {
            if (f == null || f.IsDisposed || !Motion.Enabled || Environment.OSVersion.Platform != PlatformID.Win32NT || !f.IsHandleCreated || !f.Visible || f.WindowState == FormWindowState.Minimized) return null;
            LookCover c = null;
            try { c = new LookCover(f); }
            catch (Exception ex) { Log.Crash(ex); c?.Dispose(); return null; }
            current?.Dispose();   // the new picture is up already
            current = c;
            return c;
        }

        LookCover(Form f)
        {
            form = f;
            var hub = StageHub.Now(f);
            bool staged = GlassHost.Of(f)?.Up == true && hub != null && hub.Alive;
            var at = f.RectangleToScreen(f.ClientRectangle);
            if (at.Width <= 0 || at.Height <= 0) throw new InvalidOperationException("no window to cover");
            using (var b = Picture(f, staged ? hub : null, at.Size)) shot = b.GetHbitmap(Color.FromArgb(0));
            size = new SZ { W = at.Width, H = at.Height };
            look.Tick += (o, e) => { try { Look(); } catch (Exception ex) { Log.Crash(ex); Dispose(); } };
            try
            {
                CreateHandle(new CreateParams
                {
                    Caption = "", Parent = staged ? hub.Handle : f.Handle, X = at.X, Y = at.Y, Width = at.Width, Height = at.Height,      // the stage's own, so it stays over it
                    Style = unchecked((int)0x80000000),                              // WS_POPUP
                    ExStyle = 0x80000 | 0x20 | 0x80 | 0x08000000                      // layered, clicks go through, no taskbar button, never active
                });
                if (!Put(255)) throw new InvalidOperationException("the cover has no picture");
                ShowWindow(Handle, 8);   // SW_SHOWNA
            }
            catch { DeleteObject(shot); shot = IntPtr.Zero; look.Dispose(); if (Handle != IntPtr.Zero) DestroyHandle(); throw; }
            f.Move += Off; f.VisibleChanged += Off; f.FormClosed += Off;
        }

        // the client area as it is on screen, glass too; its corners cut as Windows rounds them
        static Bitmap Picture(Form f, StageHub hub, Size z)
        {
            using (var raw = hub != null ? hub.Grab() : new Bitmap(z.Width, z.Height, PixelFormat.Format32bppRgb))
            {
                if (hub == null)
                    using (var g = Graphics.FromImage(raw))
                    {
                        var dc = g.GetHdc();
                        bool ok;
                        try { ok = PrintWindow(f.Handle, dc, 3); }   // PW_CLIENTONLY | PW_RENDERFULLCONTENT
                        finally { g.ReleaseHdc(dc); }
                        if (!ok) throw new InvalidOperationException("no picture of the window");
                    }
                var b = new Bitmap(z.Width, z.Height, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(b))
                using (var br = new TextureBrush(raw, WrapMode.Clamp))
                {
                    bool round = f.WindowState != FormWindowState.Maximized && Environment.OSVersion.Version.Build >= 22000;
                    if (!round) { g.FillRectangle(br, 0, 0, z.Width, z.Height); return b; }
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var p = Surface.RoundPath(new RectangleF(0, 0, z.Width, z.Height), 8 * f.DeviceDpi / 96f)) g.FillPath(br, p);
                }
                return b;
            }
        }

        // the change is made: gone once the window has painted (and its glass has a picture made after the change)
        void Lift()
        {
            if (gone) return;
            var hub = StageHub.Now(form);
            long was = hub?.Frames ?? 0;
            ready = () => hub == null || !hub.Alive || hub.Frames > was + 1;
            hub?.Wake();
            since.Restart();
            look.Start();
        }

        void Look()
        {
            long ms = since.ElapsedMilliseconds;
            if (ms >= LastMs || form.IsDisposed) { Dispose(); return; }
            if (fadeFrom < 0)
            {
                if (ms < GiveUpMs && !ready()) { StageHub.Now(form)?.Wake(); return; }
                fadeFrom = ms;
            }
            float t = (ms - fadeFrom) / (float)FadeMs;
            if (t >= 1) { Dispose(); return; }
            Put((byte)(255 * (1 - t) * (1 - t) * (1 + 2 * t)));
        }

        void Off(object o, EventArgs e) { if (since.IsRunning) Dispose(); }   // the window moved off from under it

        public void Dispose()
        {
            if (gone) return;
            gone = true;
            if (current == this) current = null;
            look.Stop(); look.Dispose();
            form.Move -= Off; form.VisibleChanged -= Off; form.FormClosed -= Off;
            if (Handle != IntPtr.Zero) DestroyHandle();
            DeleteObject(shot); shot = IntPtr.Zero;
        }

        bool Put(byte alpha)
        {
            if (gone || Handle == IntPtr.Zero) return false;
            IntPtr mem = CreateCompatibleDC(IntPtr.Zero), old = SelectObject(mem, shot);
            try
            {
                var full = size; var from = new PT();
                var bl = new BLEND { Alpha = alpha, Format = 1 };
                return UpdateLayeredWindow(Handle, IntPtr.Zero, IntPtr.Zero, ref full, mem, ref from, 0, ref bl, 2);   // ULW_ALPHA
            }
            finally { SelectObject(mem, old); DeleteDC(mem); }
        }

        [StructLayout(LayoutKind.Sequential)] struct SZ { public int W, H; }
        [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLEND { public byte Op, Flags, Alpha, Format; }
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int how);
        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, IntPtr dst, ref SZ size, IntPtr hdcSrc, ref PT src, int key, ref BLEND blend, int flags);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    }
}
