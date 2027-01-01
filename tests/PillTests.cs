using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Echoa
{
    // One pill per control, knobs that stay, lenses with a whole rim: read from the frames themselves.
    static partial class Tests
    {
        static void RunPills()
        {
            UI("pills: a picker has one pill in every frame of a switch, the mouse adds none", PlPicker);
            UI("pills: the list of outputs has one pill in every frame of a switch", PlList);
            UI("pills: a menu has one pill that travels", PlMenu);
            UI("pills: the glass on the first and last row of a list keeps its whole rim", PlRim);
            UI("pills: a slider keeps its knob while the lens is on its row", PlKnob);
        }

        static void RunSliders()
        {
            UI("sliders: a circle at rest, a pill under the mouse, clear glass in the hand, always inside the track", SlSizes);
            UI("sliders: the keys show the pill, the mouse elsewhere on the row doesn't", SlKeys);
        }

        static StageDrop KnobOf(EchoaPanel p, RectangleF t)
        {
            var d = default(StageDrop);
            Frames(p.StageForTest, f => { var o = f.Local(p.PointToScreen(Point.Empty)); return new RectangleF(o.X + t.X - 2, o.Y + t.Y - 4, t.Width + 4, t.Height + 8); }, () => p.StageForTest.Wake(), 60)
                .ForEach(x => d = x.Single(k => k.At.Width < 60));
            return d;
        }

        static void SlSizes() => GlassFlyout(96, (p, h) =>
        {
            foreach (var (key, size) in new[] { ("d|bt", GlassKind.Knob), ("a|bt|kairos", GlassKind.SmallKnob) })
            {
                var t = (RectangleF)G(RowOf(p, key), "Track"); var o = ((StageFrame)G(p.StageForTest, "frame")).Local(p.PointToScreen(Point.Empty));
                var held = Point.Empty;
                void Is(int state, string what)
                {
                    // another program coming to the front takes the mouse away: taken again
                    for (int i = 0; i < 4; i++) { Pump(700); if (state != 2 || G(p, "drag") != null) break; C(p, "OnMouseDown", M(held)); }
                    var d = KnobOf(p, t);
                    Check(Math.Abs(d.At.Width - size[state].Width) < .6f && Math.Abs(d.At.Height - size[state].Height) < .6f, key + " " + what + ": " + d.At.Size);
                    Check(d.At.X >= o.X + t.X - .1f && d.At.Right <= o.X + t.Right + .1f, key + " " + what + ": past its track");
                    Check(state == 0 ? d.Fill > .99f : state == 1 ? d.Fill > .7f && d.Fill < .95f : d.Fill < .1f && d.Bend > .95f, key + " " + what + ": clear " + d.Fill);
                }
                C(p, "OnMouseLeave", EventArgs.Empty); Is(0, "at rest");
                var mid = new Point((int)(t.X + t.Width * .6f), (int)(t.Y + t.Height / 2));
                C(p, "OnMouseMove", M(mid, MouseButtons.None)); Is(1, "under the mouse");
                held = mid; C(p, "OnMouseDown", M(mid)); Is(2, "held");
                foreach (int x in new[] { (int)t.X - 40, (int)t.Right + 40 }) { held = new Point(x, mid.Y); C(p, "OnMouseMove", M(held)); Is(2, "held at the end"); }
                C(p, "OnMouseUp", M(mid));
            }
        });

        static void SlKeys() => GlassFlyout(96, (p, h) =>
        {
            var row = RowOf(p, "a|bt|kairos"); var t = (RectangleF)G(row, "Track"); var r = (Rectangle)G(row, "R");
            C(p, "OnMouseMove", M(new Point(r.X + 60, r.Y + r.Height / 2), MouseButtons.None)); Pump(600);
            Check(Math.Abs(KnobOf(p, t).At.Width - 12) < .6f, "the row makes the pill");
            FI(typeof(EchoaPanel), "focusKey").SetValue(p, "a|bt|kairos"); FI(typeof(EchoaPanel), "focusVisible").SetValue(p, true); p.Invalidate(); Pump(600);
            Check(Math.Abs(KnobOf(p, t).At.Width - 22) < .6f, "the keys don't");
        });

        // what a control's place on the stage holds in each frame while something happens
        static List<List<StageDrop>> Frames(StageHub hub, Func<StageFrame, RectangleF> where, Action what, int ms)
        {
            var all = new List<List<StageDrop>>(); var fr = (StageFrame)G(hub, "frame");
            StageHub.FrameSeen = (h, layers) =>
            {
                if (h != hub) return;
                var r = where(fr);
                all.Add(layers.SelectMany(l => l.Drops).Where(d => !d.Light && d.Alpha > .05f && r.Contains(d.At.X + d.At.Width / 2, d.At.Y + d.At.Height / 2)).ToList());
            };
            try { what(); Pump(ms); } finally { StageHub.FrameSeen = null; }
            return all;
        }
        static RectangleF On(StageFrame f, Control c) => f.Local((RectangleF)c.RectangleToScreen(c.ClientRectangle));

        static void WithLens(Action a)
        {
            try { Glass.Set(true, .62f, false, true, GlassLight.Lens, false); a(); }
            finally { Glass.Set(true, .62f, false, true, GlassLight.Lens, false); }
        }

        static void One(List<List<StageDrop>> all, string what)
        {
            Check(all.Count > 8, what + ": only " + all.Count + " frames");
            int most = all.Max(x => x.Count), least = all.Min(x => x.Count);
            Check(most == 1 && least == 1, what + ": " + least + " to " + most + " pills");
            Check(all.Any(x => x[0].Bend > .2f) && all[all.Count - 1][0].Bend < .05f, what + ": it doesn't turn to glass on its way and back");
        }

        static void PlPicker() => WithLens(() => OnGlass((w, hub) =>
        {
            w.ShowPageFor("Devices", null); Pump(900);
            var p = (Segmented)G(w, "dConnect"); int to = p.Index == 0 ? p.Items.Length - 1 : 0, x = to == 0 ? 30 : p.Width - 30;
            One(Frames(hub, f => On(f, p), () => { C(p, "OnMouseMove", M(new Point(x, p.Height / 2), MouseButtons.None)); Pump(250); C(p, "OnMouseDown", M(new Point(x, p.Height / 2))); C(p, "OnMouseUp", M(new Point(x, p.Height / 2))); }, 900), "picker");
            Check(p.Index == to, "not chosen");
        }));

        static void PlList() => WithLens(() => OnGlass((w, hub) =>
        {
            w.ShowPageFor("Devices", null); Pump(900);
            var list = (PickList)G(w, "pick"); int n = 0;
            for (int i = 0; i < 20; i++) { try { var r = (Rectangle)C(list, "RowRect", i); if (r.Bottom <= list.Height) n = i; } catch { break; } }
            n = Math.Min(n, 2); var row = (Rectangle)C(list, "RowRect", n); var at = new Point(row.X + row.Width / 2, row.Y + row.Height / 2);
            One(Frames(hub, f => On(f, list), () => { C(list, "OnMouseMove", M(at, MouseButtons.None)); Pump(250); C(list, "OnMouseDown", M(at)); C(list, "OnMouseUp", M(at)); }, 900), "outputs");
        }));

        static void PlMenu() => WithLens(() => GlassFlyout(96, (p, h) =>
        {
            var m = QuietMenu(p, new Point(120, 200)); Pump(700);
            try
            {
                m.Items[0].Select(); Pump(500);
                var box = new RectangleF(p.PointToScreen(new Point(120, 200)), m.Size);
                One(Frames(p.StageForTest, f => f.Local(box), () => m.Items[4].Select(), 900).Select(x => x.Where(d => d.At.Width > m.Width * .7f).ToList()).ToList(), "menu");
            }
            finally { GlassMenu.Close(m); Pump(300); m.Dispose(); }
        }));

        static void PlRim() => WithLens(() => OnGlass((w, hub) =>
        {
            var at = Point.Empty; int seen = 0;
            void Look(Control list, string what, Action over = null)
            {
                StageHub.FrameSeen = (h, layers) =>
                {
                    if (h != hub) return;
                    var r = RectangleF.Inflate(On((StageFrame)G(hub, "frame"), list), 9, 9);
                    foreach (var l in layers) foreach (var d in l.Drops) if (!d.Light && d.Alpha > .9f && d.At.Width > list.Width * .6f && r.Contains(d.At) && (what[0] == 'f' ? d.At.Y < r.Y + 90 : d.At.Bottom > r.Bottom - 40)) { seen++; Check(l.FadeTo <= d.At.Y && (l.FootFrom == 0 || l.FootFrom >= d.At.Bottom), what + ": cut, " + d.At + " in " + l.FadeTo + " to " + l.FootFrom); }
                };
                Exception bad = null; var inner = StageHub.FrameSeen;
                StageHub.FrameSeen = (h, l) => { try { inner(h, l); } catch (Exception ex) { bad = bad ?? ex; } };
                // said again and again: the real mouse may be over the window too
                try { for (int i = 0; i < 14; i++) { over?.Invoke(); hub.Wake(); Pump(50); } } finally { StageHub.FrameSeen = null; }
                if (bad != null) throw bad;
            }
            w.ShowPageFor("Devices", null); Pump(900);
            var pick = (PickList)G(w, "pick"); Look(pick, "first output"); Check(seen > 0, "no pill on the first row");
            w.ShowPageFor("Shazams", null); Pump(900);
            var songs = (ShazamList)G(w, "shazamList"); seen = 0;
            for (int y = 2; y < 90 && seen == 0; y += 12) Look(songs, "first song", () => C(songs, "OnMouseMove", M(new Point(songs.Width / 2, y), MouseButtons.None)));
            Check(seen > 0, "no lens on the first song");
            songs.Down = 100000; Pump(900); seen = 0;
            Look(songs, "last song", () => C(songs, "OnMouseMove", M(new Point(songs.Width / 2, songs.Height - 14), MouseButtons.None)));
            Check(seen > 0, "no lens on the last song");
        }));

        static void PlKnob() => WithLens(() => GlassFlyout(96, (p, h) =>
        {
            foreach (var key in new[] { "d|bt", "a|bt|kairos" })
            {
                var row = RowOf(p, key); var t = (RectangleF)G(row, "Track"); var r = (Rectangle)G(row, "R");
                C(p, "OnMouseMove", M(new Point(r.X + r.Width / 3, r.Y + 8), MouseButtons.None)); Pump(600);
                using (var b = p.StageForTest.Grab())
                {
                    var o = ((StageFrame)G(p.StageForTest, "frame")).Local(p.PointToScreen(Point.Empty));
                    int white = 0, y = (int)(o.Y + t.Y + t.Height / 2);
                    for (int x = (int)(o.X + t.X); x < o.X + t.Right; x++) { var c = b.GetPixel(x, y - 4); if (c.R > 235 && c.G > 235 && c.B > 235) white++; }
                    Check(white >= 6, key + ": " + white + " pixels of the knob are left");
                }
            }
        }));
    }
}
