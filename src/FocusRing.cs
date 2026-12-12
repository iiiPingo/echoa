using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Echoa
{
    // When to show focus rings (2.0, the shared fix from Refill; see the drink apps' shared-focus-outline notes).
    // The stray outlines were ours: every owner-drawn control drew an accent ring whenever it had the focus, and Windows and
    // WinForms hand the focus out without the keyboard (a window being activated by Alt+Tab or the taskbar restores its
    // active control, a click calls Focus(), hiding a page moves the focus on). So rings now show only in keyboard mode:
    // after Tab or an arrow key (with no Alt or Win held), until the next mouse button press anywhere in Echoa.
    static class FocusRing
    {
        public static bool Keyboard { get; private set; }
        public static bool Show(Control c) => Keyboard && c != null && c.Focused;
        public static void SetForTest(bool keyboard) => Keyboard = keyboard;
        static bool installed;
        public static void Install() { if (installed) return; installed = true; Application.AddMessageFilter(new Filter()); }

        public static void Saw(int msg, Keys key, bool altOrWin = false)
        {
            const int WM_KEYDOWN = 0x0100;
            if (msg == WM_KEYDOWN)
            {
                if (altOrWin) return;
                if (key == Keys.Tab || key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down) Set(true);
            }
            else if (msg == 0x0201 || msg == 0x0204 || msg == 0x0207 || msg == 0x020B       // left, right, middle, X button down
                  || msg == 0x00A1 || msg == 0x00A4 || msg == 0x00A7 || msg == 0x00AB) Set(false);   // the same on the title bar
        }

        static void Set(bool keyboard)
        {
            if (Keyboard == keyboard) return;
            Keyboard = keyboard;
            try { Control.FromHandle(GetFocus())?.Invalidate(); } catch { }
        }

        [DllImport("user32.dll")] static extern IntPtr GetFocus();
        [DllImport("user32.dll")] static extern short GetKeyState(int key);
        static bool AltOrWin() { try { return GetKeyState(0x12) < 0 || GetKeyState(0x5B) < 0 || GetKeyState(0x5C) < 0; } catch { return false; } }

        sealed class Filter : IMessageFilter
        {
            public bool PreFilterMessage(ref Message m)
            {
                try { if (m.Msg == 0x0100) Saw(m.Msg, (Keys)((long)m.WParam & 0xFFFF), AltOrWin()); else Saw(m.Msg, Keys.None); } catch { }
                return false;
            }
        }
    }
}
