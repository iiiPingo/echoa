using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Echoa
{
    // EchoaTests.exe live-zoom: the real flyout on the screen for a few seconds, its size changed with real keys. A key is only
    // sent while the flyout is the window in front, so nothing is ever typed into another program.
    static partial class Tests
    {
        [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, IntPtr extra);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

        static int LiveZoom()
        {
            StageHub.AllowedForTest = null; StageHub.Probe(); Theme.SetMode(ThemeMode.Oled);
            int bad = 0; float zoom = Theme.Zoom;
            foreach (bool withWindow in new[] { false, true })
            {
                var h = RealHost(); h.ZoomLive = true; MainWindow w = null;
                if (withWindow) { w = Window(h, "Devices", null); h.Main = w; ((DarkBox)G(w, "dName")).Box.Focus(); Pump(200); }
                var p = new EchoaPanel(h); h.Panel = p; string gone = null;
                p.VisibleChanged += (o, e) => { if (!p.Visible && gone == null) gone = Environment.StackTrace; };
                try
                {
                    p.ShowAt(new Point(Screen.PrimaryScreen.Bounds.Right - 60, Screen.PrimaryScreen.Bounds.Bottom - 10), false); Pump(700);
                    if (GetForegroundWindow() != p.Handle) { Console.WriteLine("  (Windows did not let the flyout come to the front: not checked)"); continue; }
                    bool Press(Keys k)
                    {
                        if (GetForegroundWindow() != p.Handle) return false;
                        keybd_event((byte)Keys.ControlKey, 0, 0, IntPtr.Zero); keybd_event((byte)k, 0, 0, IntPtr.Zero);
                        keybd_event((byte)k, 0, 2, IntPtr.Zero); keybd_event((byte)Keys.ControlKey, 0, 2, IntPtr.Zero);
                        return true;
                    }
                    int right = p.Right, bottom = p.Bottom, sent = 0;
                    foreach (var k in new[] { Keys.Oemplus, Keys.Oemplus, Keys.D0, Keys.OemMinus, Keys.Add, Keys.Add, Keys.Subtract, Keys.NumPad0, Keys.Add }) { if (!Press(k)) break; sent++; Pump(70); }
                    Pump(1500);
                    bool ok = gone == null && p.Visible && GetForegroundWindow() == p.Handle && sent == 9 && h.S.Zoom == 115 && p.Right == right && p.Bottom == bottom;
                    Console.WriteLine((ok ? "PASS" : "FAIL") + $" live zoom, main window open {withWindow}: {sent} of 9 keys, visible {p.Visible}, in front {GetForegroundWindow() == p.Handle}, size {h.S.Zoom}, corner {p.Right - right},{p.Bottom - bottom}");
                    if (!ok) bad++;
                    if (gone != null) Console.WriteLine(gone);
                }
                finally { p.Dispose(); w?.Dispose(); Theme.Zoom = zoom; Pump(60); }
            }
            return bad;
        }
    }
}
