using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Echoa
{
    // A menu as a sheet of glass. The Windows menu stays and does all the work (mouse, keys, submenus, closing) but can't be
    // seen. Its picture is a part of the flyout's or the window's stage, whose rows it bends; the tray's menu has a small stage
    // of its own.
    sealed class GlassMenu : IStagePart
    {
        const double Seen = 1.2 / 255;          // a window that isn't there at all doesn't get the mouse
        public const int Floor = 40;            // menus lie over everything else of a window

        static readonly List<GlassMenu> open = new List<GlassMenu>();
        internal static int OpenForTest => open.Count;

        // the card is gone while a menu is open: Windows' own is there, it only has to be seen
        static GlassMenu()
        {
            StageHub.Lost += () =>
            {
                foreach (var g in open.Where(x => !x.hub.Alive).ToList())
                {
                    open.Remove(g);
                    if (!g.closing && !g.strip.IsDisposed) g.strip.Opacity = 1;
                }
            };
        }

        sealed class Row { public Rectangle R; public string Text; public Font Font; public bool Line, Check, Arrow, On; public ToolStripItem It; }

        readonly ToolStripDropDown strip;
        readonly Control host;
        readonly StageHub hub;
        readonly int depth;
        readonly Point from;                    // where it was asked for, on the screen
        readonly float u;
        readonly List<Row> rows = new List<Row>();
        readonly Dictionary<int, StageLens> lenses = new Dictionary<int, StageLens>();
        readonly Dictionary<int, string> groups = new Dictionary<int, string>();
        Rectangle at;                           // on the screen
        bool closing, checks;
        double since = -1;

        /// <summary>Before it shows: out of sight if the glass will draw it.</summary>
        public static void Prepare(ToolStripDropDown m)
        {
            bool glass = StageHub.Ready;
            double want = glass ? Seen : 1;
            if (Math.Abs(m.Opacity - want) > .001) m.Opacity = want;
        }

        /// <summary>It is on the screen now. False: Windows' menu has to be seen itself.</summary>
        public static bool Take(ToolStripDropDown m, Rectangle placeForTest = default)
        {
            if (!StageHub.Ready) return false;
            try
            {
                Drop(m);
                var g = new GlassMenu(m, placeForTest);
                if (g.hub == null) return false;
                open.Add(g);
                g.hub.Add(g);
                return true;
            }
            catch (Exception ex) { Log.Crash(ex); return false; }
        }

        public static void Close(ToolStripDropDown m)
        {
            // with a stage of its own, a menu that is disposed takes its picture along
            foreach (var g in open.Where(x => x.strip == m).ToList()) { g.closing = true; g.hub.Wake(); if (!g.hub.Alive || g.host == m && (m.IsDisposed || m.Disposing)) open.Remove(g); }
        }
        static void Drop(ToolStripDropDown m) { foreach (var g in open.Where(x => x.strip == m).ToList()) g.End(); }
        public static void Wake(ToolStripDropDown m) { foreach (var g in open) if (g.strip == m) g.hub.Wake(); }

        /// <summary>A window's own place on its stage, made larger while a menu of it reaches past that.</summary>
        public static Rectangle Room(Control host, Rectangle own)
        {
            foreach (var g in open)
            {
                if (g.host != host || !g.hub.Alive || !host.IsHandleCreated) continue;
                var r = Rectangle.Inflate(host.RectangleToClient(g.at), (int)(44 * g.u), (int)(44 * g.u));
                if (own.IsEmpty) own = r; else if (!own.Contains(r)) own = Rectangle.Union(own, r);
            }
            return own.IsEmpty ? host.ClientRectangle : own;
        }

        GlassMenu(ToolStripDropDown m, Rectangle placeForTest)
        {
            strip = m;
            at = placeForTest.IsEmpty ? m.Bounds : placeForTest;
            var parent = open.LastOrDefault(x => !x.closing && x.strip == m.OwnerItem?.Owner);
            var c = parent != null ? new Point(parent.at.Right, at.Y + m.OwnerItem.Height / 2) : Cursor.Position;
            from = new Point(Math.Max(at.Left, Math.Min(at.Right, c.X)), Math.Max(at.Top, Math.Min(at.Bottom, c.Y)));
            depth = parent == null ? 0 : parent.depth + 1;
            u = Dpi.At(from) / 96f * Theme.Zoom;
            host = parent?.host ?? GlassHost.Under(at.Location) ?? GlassHost.Under(c) ?? m;
            foreach (ToolStripItem it in m.Items)
            {
                if (!it.Available) continue;
                var mi = it as ToolStripMenuItem;
                rows.Add(new Row { R = it.Bounds, Text = it.Text, Font = it.Font, Line = it is ToolStripSeparator, Check = mi?.Checked == true, Arrow = mi?.HasDropDownItems == true, On = it.Enabled, It = it });
            }
            checks = rows.Any(r => r.Check);
            hub = host == m ? StageHub.Of(m, () => Room(m, Rectangle.Empty)) : StageHub.Now(host);
        }

        void End()
        {
            open.Remove(this);
            if (hub == null || !hub.Alive) return;
            hub.Remove(this);
            hub.Forget(this);
        }

        /// <summary>The sheet on its way from a drop at this point to its full size.</summary>
        public static RectangleF Grown(RectangleF full, PointF from, float v, float u)
        {
            float d = 13 * u;
            var a = new RectangleF(from.X - d, from.Y - d, 2 * d, 2 * d);
            float L(float x, float y) => x + (y - x) * v;
            return RectangleF.FromLTRB(L(a.Left, full.Left), L(a.Top, full.Top), L(a.Right, full.Right), L(a.Bottom, full.Bottom));
        }

        public void Compose(StageFrame f)
        {
            if (since < 0) since = f.Now;
            float v = f.S("open", closing ? 0 : 1, closing ? 26 : 19, closing ? 1 : .68f, 0);
            if (closing && v < .02f) { End(); return; }
            if (!closing && !strip.IsDisposed && strip.Visible) at = strip.Bounds;
            var full = f.Local((RectangleF)at);
            var sheet = Grown(full, f.Local(from), v, u);
            float seen = Motion.Clamp01(v * 2.4f), words = Motion.Clamp01((v - .3f) / .55f);
            Glaze.Begin(f, u, full.Location);
            try
            {
                int z = Floor + depth * 3;
                var l = Glaze.To(z);
                GlassKind.Panel(l, true);
                l.Pane(sheet, Math.Min(17.6f * u, Math.Min(sheet.Width, sheet.Height) / 2), seen, GlassKind.PanelCalm);
                Row sel = closing ? null : rows.FirstOrDefault(r => !r.Line && r.On && r.It.Selected);
                float lit = Glaze.S(this, "lit", sel != null ? 1 : 0, 20, 1, 0);
                if (sel != null && lit < .05f) Glaze.StartFrom(this, "y", sel.R.Y);
                if (sel != null) y = sel.R.Y;
                float inset = 6 * u, wide = full.Width - 2 * inset;
                if (sel != null) tall = sel.R.Height;
                // one pill for the whole menu: it travels as glass and is quiet where it stays
                if (lit > .01f) using (Glaze.At(0, 0, Motion.Clamp01(lit) * words)) Glaze.Chosen(this, "y", new RectangleF(inset, y, wide, tall), 10 * u, sel != null && Control.MouseButtons == MouseButtons.Left);
                for (int i = 0; i < rows.Count; i++)
                {
                    var r = rows[i];
                    bool due = closing || !Motion.Enabled || f.Now - since >= i * .018;
                    if (!due) f.Active = true;
                    float up = Glaze.S(this, "r" + i, due ? 1 : 0, 19, .8f, 0);
                    using (Glaze.At(0, (1 - up) * 12 * u, Motion.Clamp01(up) * words)) Draw(r, full.Width);
                }
                Glaze.End(this, lenses, groups);
            }
            catch { Glaze.Abort(); throw; }
        }
        float y, tall;

        void Draw(Row r, float width)
        {
            if (r.Line)
            {
                float h = Math.Max(1, (float)Math.Round(u));
                Glaze.Fill(new RectangleF(16 * u, (float)Math.Round(r.R.Y + r.R.Height / 2f), width - 32 * u, h), GlassKind.Hairline, 0);
                return;
            }
            float x = (checks ? 38 : 18) * u, end = width - (r.Arrow ? 36 : 16) * u;
            var c = r.On ? Theme.Text : Theme.Dim;
            if (r.Check) Drawn.Draw(Glaze.Nowhere, Theme.GCheck, new RectangleF(14 * u, r.R.Y, 18 * u, r.R.Height), r.On ? Theme.AccentText : Theme.Dim, 16 * u);
            Glaze.Text(r.Text, r.Font, Rectangle.FromLTRB((int)x, r.R.Y, (int)end, r.R.Bottom), c, Ux.L | TextFormatFlags.EndEllipsis);
            if (r.Arrow) Drawn.Draw(Glaze.Nowhere, "\uE76C", new RectangleF(width - 34 * u, r.R.Y, 18 * u, r.R.Height), Theme.Sub, 14 * u);
        }
    }

    // The same small capsule everywhere: what is under the mouse, in full. Whoever owns it says what to show and where.
    sealed class GlassTip
    {
        public const int Delay = 420;
        string text;
        RectangleF at;
        float pad;

        /// <summary>now: the words, or null when there is nothing to say. by: what they belong to. room: where it has to stay.</summary>
        public void Compose(object owner, int z, string now, RectangleF by, RectangleF room, Font font, float s)
        {
            float v = Glaze.S(owner, "tip", now != null ? 1 : 0, now != null ? 22 : 26, 1, 0);
            if (now != null)
            {
                pad = (now.Length < 8 ? 8 : 14) * s;       // one short word beside a button covers as little as it can
                float most = Math.Min(room.Width - 2 * pad, 320 * s);
                var lines = Glaze.Lines(now, font, (int)most);
                float w = Math.Min(most, lines.Max(x => Glaze.Wide(x, font))) + 2 * pad, h = lines.Count * Glaze.Height(font) + 14 * s;
                float x0 = Math.Max(room.X, Math.Min(room.Right - w, by.X + (by.Width - w) / 2)), y0 = by.Bottom + 7 * s;
                if (y0 + h > room.Bottom) y0 = Math.Max(room.Y, by.Y - h - 7 * s);
                text = now; at = new RectangleF((float)Math.Round(x0), (float)Math.Round(y0), (float)Math.Ceiling(w), (float)Math.Ceiling(h));
            }
            if (v < .02f || text == null) return;
            Glaze.To(z);
            using (Glaze.At(0, (1 - v) * -4 * s, v))
            using (Glaze.Zoomed(at, .94f + .06f * v))
            {
                Glaze.Panel(at, Math.Min(at.Height / 2, 17.6f * s), 1, true);
                Glaze.Text(text, font, Rectangle.Round(RectangleF.Inflate(at, -pad, -7 * s)), Theme.Text, TextFormatFlags.WordBreak | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }
    }
}
