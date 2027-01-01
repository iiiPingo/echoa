using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Echoa
{
    // The song shortcut: a key combination kept as words ("Ctrl+Shift+S") and registered with Windows (RegisterHotKey, no hook).
    static class SongKey
    {
        public const int WM_HOTKEY = 0x312, Id = 1;
        const int ModAlt = 1, ModControl = 2, ModShift = 4, ModWin = 8, NoRepeat = 0x4000;
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, int mods, int vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] static extern short GetKeyState(int vk);

        public static bool Register(IntPtr window, string text) => TryParse(text, out int mods, out Keys key) && RegisterHotKey(window, Id, mods | NoRepeat, (int)key);
        public static void Release(IntPtr window) => UnregisterHotKey(window, Id);

        static bool IsModifier(Keys k) => k == Keys.ControlKey || k == Keys.ShiftKey || k == Keys.Menu || k == Keys.LWin || k == Keys.RWin;

        // what was pressed, as words; null while it isn't a full combination (a modifier and a key)
        public static string Text(Keys data, bool win)
        {
            var key = data & Keys.KeyCode;
            if (key == Keys.None || IsModifier(key)) return null;
            string s = "";
            if ((data & Keys.Control) != 0) s += "Ctrl+";
            if ((data & Keys.Alt) != 0) s += "Alt+";
            if ((data & Keys.Shift) != 0) s += "Shift+";
            if (win) s += "Win+";
            if (s.Length == 0) return null;
            return s + (key >= Keys.D0 && key <= Keys.D9 ? ((int)(key - Keys.D0)).ToString() : key.ToString());
        }

        public static bool WinDown => GetKeyState((int)Keys.LWin) < 0 || GetKeyState((int)Keys.RWin) < 0;

        public static bool TryParse(string text, out int mods, out Keys key)
        {
            mods = 0;
            key = Keys.None;
            var parts = (text ?? "").Split('+');
            for (int i = 0; i < parts.Length - 1; i++)
            {
                string p = parts[i].Trim().ToLowerInvariant();
                int m = p == "ctrl" ? ModControl : p == "alt" ? ModAlt : p == "shift" ? ModShift : p == "win" ? ModWin : 0;
                if (m == 0) return false;
                mods |= m;
            }
            string last = parts[parts.Length - 1].Trim();
            if (last.Length == 1 && char.IsDigit(last[0])) key = Keys.D0 + (last[0] - '0');
            else if (last.Length == 0 || char.IsDigit(last[0]) || !Enum.TryParse(last, true, out key)) return false;
            return mods != 0 && key != Keys.None && !IsModifier(key) && (key & ~Keys.KeyCode) == 0;
        }
    }

    // What the shortcut shows while the flyout is closed: a small capsule above the taskbar. It never takes focus, so a
    // game keeps it; a click opens the flyout.
    sealed class SongCapsule : Form
    {
        readonly System.Windows.Forms.Timer hide = new System.Windows.Forms.Timer { Interval = 5000 };
        Font font;
        string words = "";
        float s = 1;
        public Action Clicked;

        public SongCapsule()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            hide.Tick += (o, e) => { hide.Stop(); Hide(); };
        }

        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= 0x08000000 /* NOACTIVATE */ | 0x80 /* TOOLWINDOW */ | 0x8 /* TOPMOST */; return p; }
        }
        internal string WordsForTest => words;

        public void Say(string text)
        {
            words = text;
            var at = Cursor.Position;
            s = Dpi.At(at) / 96f * Theme.Zoom;
            font?.Dispose();
            using (Theme.ForScreen(Dpi.At(at))) font = Theme.UiSemi(10f);
            var area = WorkAreas.At(at).Room;
            int w = Math.Min(area.Width - (int)(24 * s), Ux.TextW(text, font) + (int)(64 * s)), h = (int)(40 * s);
            var bounds = new Rectangle(area.X + (area.Width - w) / 2, area.Bottom - h - (int)(14 * s), w, h);
            Bounds = bounds;
            using (var path = Theme.Round(new Rectangle(0, 0, w, h), h / 2f)) { var old = Region; Region = new Region(path); old?.Dispose(); }
            if (!Visible) Show();
            Invalidate();
            hide.Stop();
            hide.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (font == null || ClientSize.Width == 0) return;
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Theme.MenuBack);
            int icon = (int)(18 * s), x = (int)(16 * s);
            Icons.Shazam(g, new RectangleF(x, (Height - icon) / 2f, icon, icon), Theme.Accent);
            x += icon + (int)(10 * s);
            Ux.Text(g, words, font, new Rectangle(x, 0, Math.Max(0, Width - x - (int)(14 * s)), Height), Theme.Text, Ux.L);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            hide.Stop();
            Hide();
            Clicked?.Invoke();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { hide.Dispose(); font?.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
