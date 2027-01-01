using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace Echoa
{
    /// <summary>A list that can say how far down it is and go back there.</summary>
    interface IKeepsPlace { int Down { get; set; } }

    // Back and forward, like a browser: the arrows in the title bar, the mouse's side buttons, a keyboard's back and forward
    // keys, and Alt with an arrow. A place is a page by its key (not by its name, which may change) and how far down it was.
    partial class MainWindow
    {
        internal sealed class Place { public string Key; public List<float> Down = new List<float>(); }
        internal sealed class Way { public List<Place> Places = new List<Place>(); public int At = -1; }
        static readonly string[] pageKeys = { "devices", "inputs", "apps", "shazams", "settings" };
        Way way = new Way();
        bool going;

        internal string PageKey => page < 0 ? null : pageKeys[page];
        internal int WayLengthForTest => way.Places.Count;

        static IEnumerable<IKeepsPlace> ListsIn(Control c)
        {
            foreach (Control x in c.Controls)
            {
                if (x is IKeepsPlace k) yield return k;
                else foreach (var y in ListsIn(x)) yield return y;
            }
        }

        // how far down, without the screen's scale, so it still fits after a move to another screen
        void Remember() { if (page >= 0 && way.At >= 0) way.Places[way.At].Down = ListsIn(pagePanels[page]).Select(x => x.Down / s).ToList(); }

        void Went(int i)
        {
            if (going || way.At >= 0 && way.Places[way.At].Key == pageKeys[i]) return;
            way.Places.RemoveRange(way.At + 1, way.Places.Count - way.At - 1);
            way.Places.Add(new Place { Key = pageKeys[i] });
            if (way.Places.Count > 100) way.Places.RemoveAt(0);
            way.At = way.Places.Count - 1;
            CapDirty();
        }

        internal bool CanBrowse(int dir) => way.At + dir >= 0 && way.At + dir < way.Places.Count;

        /// <summary>-1 back, 1 forward. False when there is nowhere to go.</summary>
        internal bool Browse(int dir)
        {
            if (Menus.CloseAll()) return true;
            if (!CanBrowse(dir)) return false;
            Remember();
            going = true;
            try
            {
                way.At += dir;
                var to = way.Places[way.At];
                ShowPage(Array.IndexOf(pageKeys, to.Key));
                var lists = ListsIn(pagePanels[page]).ToList();
                for (int i = 0; i < lists.Count && i < to.Down.Count; i++) lists[i].Down = (int)Math.Round(to.Down[i] * s);
            }
            finally { going = false; }
            CapDirty();
            return true;
        }

        // the window is made anew for a screen with another scale: the way back comes along
        internal Way TakeWay() { Remember(); return way; }
        internal void GiveWay(Way w)
        {
            if (w == null || w.At < 0 || w.Places[w.At].Key != PageKey) return;
            way = w;
            var to = w.Places[w.At]; var lists = ListsIn(pagePanels[page]).ToList();
            for (int i = 0; i < lists.Count && i < to.Down.Count; i++) lists[i].Down = (int)Math.Round(to.Down[i] * s);
            CapDirty();
        }

        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            if (recording) { RecordKey(k, SongKey.WinDown); return true; }
            int size = Theme.ZoomKey(k, app.S.Zoom);
            if (size != 0) { if (size != app.S.Zoom) BeginInvoke((Action)(() => app.SetZoom(size))); else NoteSize(); return true; }
            if (k == Keys.BrowserBack || k == (Keys.Alt | Keys.Left)) { Browse(-1); return true; }
            if (k == Keys.BrowserForward || k == (Keys.Alt | Keys.Right)) { Browse(1); return true; }
            return base.ProcessCmdKey(ref m, k);
        }

        // the mouse's side buttons, wherever in the window it is
        sealed class SideButtons : IMessageFilter
        {
            readonly MainWindow w;
            public SideButtons(MainWindow window) { w = window; }
            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg < 0x20B || m.Msg > 0x20D || w.IsDisposed || !w.IsHandleCreated) return false;     // WM_XBUTTONDOWN, UP, DBLCLK
                if (Control.FromChildHandle(m.HWnd)?.FindForm() != w) return false;
                // on the press, as browsers do; a fast second press comes as a double click
                if (m.Msg != 0x20C) try { w.Browse((m.WParam.ToInt64() >> 16 & 0xFFFF) == 1 ? -1 : 1); } catch (Exception ex) { Log.Crash(ex); }
                return true;        // or Windows turns the release into a second "back"
            }
        }
        SideButtons sides;
        internal bool SideButtonForTest(IntPtr window, int which, int msg = 0x20B) { var m = Message.Create(window, msg, (IntPtr)(which << 16), IntPtr.Zero); return sides.PreFilterMessage(ref m); }
        void ListenToSides(bool on)
        {
            if (on && sides == null) Application.AddMessageFilter(sides = new SideButtons(this));
            else if (!on && sides != null) { Application.RemoveMessageFilter(sides); sides = null; }
        }
    }
}
