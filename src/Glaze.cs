using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace Echoa
{
    // Echoa's drawing code onto the stage. While a frame is put together the shared helpers (Theme.Fill, Surface.DrawCard,
    // Ux.Text, Drawn.Glyph, Motion.Tween ...) come here instead of to a Graphics: shapes become shapes of the graphics card,
    // words and icons become pictures that are painted once, in white, and only tinted and moved after that. So nothing is
    // painted while something moves, and a value that changes costs its own few letters.
    static class Glaze
    {
        [ThreadStatic] static bool on;
        public static bool On => on;

        static StageFrame f;
        static StageLayer l;
        static PointF o;                // where (0,0) of what is drawn lies on the stage
        static float k = 1, a = 1;      // how large and how visible
        static float u = 1;             // one pixel at 100 %
        public static StageFrame Frame => f;
        public static StageLayer Layer => l;
        public static float U => u;
        public static float Alpha => a;
        public static float Slide;      // how far a list that scrolls still is from where it's going

        // for code that only measures; what it draws goes nowhere
        public static readonly Graphics Nowhere = Graphics.FromImage(new Bitmap(1, 1));

        struct Spot { public StageLayer L; public RectangleF At; public float R, A; public bool Down; public string Group; public object Id; }
        const int Inner = 1000;
        static readonly Dictionary<int, Spot> spots = new Dictionary<int, Spot>();
        static readonly Dictionary<int, StageLayer> seen = new Dictionary<int, StageLayer>();

        public static void Begin(StageFrame frame, float scale, PointF origin = default)
        {
            f = frame; u = scale; o = origin; k = a = 1; l = null; Slide = 0; turn++;
            spots.Clear(); seen.Clear();
            on = true;
        }

        // the light under the mouse, on each layer that has something to light
        public static void End(object part, Dictionary<int, StageLens> lenses, Dictionary<int, string> groups)
        {
            on = false;
            f.Part = part;
            // a button on a row that is lit too: its own lens lies on the row's
            foreach (var s in seen) foreach (int key in new[] { s.Key + Inner, s.Key })
            {
                bool hit = spots.TryGetValue(key, out var p);
                if (!lenses.TryGetValue(key, out var lens)) { if (!hit) continue; lenses[key] = lens = new StageLens(); }
                groups.TryGetValue(key, out var was);
                lens.Compose(f, s.Value, hit ? p.At : RectangleF.Empty, hit ? p.R : 0, hit && p.Down, u, hit ? p.A : 1, hit && p.Group != null && p.Group == was, hit ? p.Id : null);
                if (hit) groups[key] = p.Group;
            }
            f = null; l = null;
        }
        public static void Abort() { on = false; f = null; l = null; }

        public static StageLayer To(int z)
        {
            l = f.Layer(z, u);
            seen[z] = l;
            return l;
        }

        // ------------------------------------------------------------ where: moved, scaled, faded
        public struct Place : IDisposable
        {
            internal PointF O; internal float K, A; internal StageLayer L; internal float Sl;
            internal bool Kept; public void Dispose() { if (!Kept) return; o = O; k = K; a = A; l = L; Slide = Sl; }
        }
        static Place Keep() => new Place { Kept = true, O = o, K = k, A = a, L = l, Sl = Slide };
        public static Place At(float x, float y, float alpha = 1) { var p = Keep(); o = new PointF(o.X + x * k, o.Y + y * k); a *= Math.Max(0, Math.Min(1, alpha)); return p; }
        public static Place Zoomed(RectangleF about, float by)
        {
            var p = Keep();
            float cx = about.X + about.Width / 2, cy = about.Y + about.Height / 2;
            o = new PointF(o.X + cx * k * (1 - by), o.Y + cy * k * (1 - by));
            k *= by;
            return p;
        }
        public static Place Held() => Keep();
        public static RectangleF M(RectangleF r) => new RectangleF(o.X + r.X * k, o.Y + r.Y * k, r.Width * k, r.Height * k);

        // ------------------------------------------------------------ motion
        static readonly Dictionary<(object, string), float> starts = new Dictionary<(object, string), float>();
        public static void StartFrom(object owner, string key, float from) => starts[(owner, key)] = from;
        public static float S(object owner, string key, float to, float freq, float damp, float? from = null)
        {
            var was = f.Part;
            f.Part = owner;
            if (starts.Count > 0 && starts.TryGetValue((owner, key), out var st)) { starts.Remove((owner, key)); f.Snap(key, st); }
            float v = f.S(key, to, freq, damp, from);
            f.Part = was;
            return v;
        }
        public static float Vel(object owner, string key) { var was = f.Part; f.Part = owner; float v = f.Vel(key); f.Part = was; return v; }
        public static float Tween(object owner, string key, float to, float ms) => ms <= 90 ? S(owner, key, to, 30, .45f) : S(owner, key, to, ms <= 150 ? 19 : ms <= 200 ? 17 : 11, 1);
        public static float Spring(object owner, string key, float to, float omega) => S(owner, key, to, omega * .6f, .68f);
        static float One(float v) => v < 0 ? 0 : v > 1 ? 1 : v;

        // ------------------------------------------------------------ shapes
        public static void Fill(RectangleF r, Color c, float rad)
        {
            if (c.A == 0) return;
            var m = M(r);
            float al = a * c.A / 255f;
            if (al < .004f || m.Width < .1f || m.Height < .1f) return;
            l.Sprites.Add(new StageSprite { Tint = Color.FromArgb(255, c), At = RectangleF.Inflate(m, 1, 1), Clip = m, ClipRadius = rad * k, Alpha = al });
        }
        /// <summary>The part of a pill that is filled.</summary>
        public static void FillIn(RectangleF part, RectangleF whole, float rad, Color c)
        {
            float al = a * c.A / 255f;
            if (al < .004f || part.Width < .1f) return;
            l.Sprites.Add(new StageSprite { Tint = Color.FromArgb(255, c), At = M(part), Clip = M(whole), ClipRadius = rad * k, Alpha = al });
        }
        public static void Line(RectangleF r, Color c, float rad, float w)
        {
            float al = a * c.A / 255f;
            if (al < .004f) return;
            var m = M(RectangleF.Inflate(r, w / 2, w / 2));
            l.Sprites.Add(new StageSprite { Tint = Color.FromArgb(255, c), At = RectangleF.Inflate(m, 1, 1), Clip = m, ClipRadius = (rad + w / 2) * k, Alpha = al, Line = w * k });
        }
        /// <summary>Everything under this layer goes dark, within this shape.</summary>
        public static void Shade(RectangleF r, float rad, float alpha)
        {
            var m = M(r);
            l.Sprites.Add(new StageSprite { Tint = Color.Black, At = m, Clip = m, ClipRadius = rad * k, Alpha = alpha * a, Under = true });
        }
        /// <summary>A soft light without an edge, strongest in the middle, kept inside a shape when there is one.</summary>
        public static void Glow(RectangleF r, Color c, float alpha, RectangleF within = default, float rad = 0)
        {
            float al = a * alpha;
            if (al < .004f || r.Width < 1 || r.Height < 1) return;
            const int n = 128;
            var p = Get(("\u0001glow", "", n, n), () =>
            {
                var pic = new StagePicture();
                pic.Paint(new Size(n, n), g =>
                {
                    using (var path = new GraphicsPath())
                    {
                        path.AddEllipse(0, 0, n, n);
                        using (var b = new PathGradientBrush(path))
                        {
                            // from the edge (0) to the middle (1), flat at both ends
                            var at = Enumerable.Range(0, 17).Select(i => i / 16f).ToArray();
                            b.CenterColor = Color.White; b.SurroundColors = new[] { Color.FromArgb(0, 255, 255, 255) };
                            b.Blend = new Blend { Positions = at, Factors = at.Select(x => x * x * (3 - 2 * x)).ToArray() };
                            g.FillPath(b, path);
                        }
                    }
                });
                return pic;
            });
            l.Sprites.Add(new StageSprite { Of = p, At = M(r), Tint = Color.FromArgb(255, c), Alpha = al, Clip = within.IsEmpty ? RectangleF.Empty : M(within), ClipRadius = rad * k });
        }

        /// <summary>Something is still on its way: a quiet shape with a slow sweep of light, instead of a word.</summary>
        public static void Waiting(RectangleF r, float rad)
        {
            Fill(r, Color.FromArgb(IsLightWash, Theme.Wash), rad);
            if (!Motion.Enabled) return;
            f.Active = true;
            // one sweep runs over everything that waits, by its place on the stage
            float wide = Math.Max(r.Height * 1.6f, 90 * u), t = (float)(f.Now / 1.7 % 1), x = r.X - wide + (r.Width + wide) * t;
            Glow(new RectangleF(x, r.Y - r.Height * .6f, wide, r.Height * 2.2f), Theme.Wash, Theme.IsLight ? .10f : .16f, r, rad);
        }
        static int IsLightWash => Theme.IsLight ? 16 : 20;

        /// <summary>What floats, on a layer of its own. over: it opens over anything, a menu or a hint.</summary>
        public static void Panel(RectangleF r, float rad, float alpha = 1, bool over = false) { GlassKind.Panel(l, over); l.Pane(M(r), rad * k, a * alpha, GlassKind.PanelCalm); }
        /// <summary>The ground of something that is pressed. lit: 0 at rest, 1 under the mouse.</summary>
        public static void Control(RectangleF r, float rad, float lit = 0) => Fill(r, GlassKind.Wash(GlassKind.Rest + GlassKind.Hover * One(lit)), rad);
        /// <summary>A card: a flat wash without an edge, on OLED black inside a thin line. Glass is for what floats and what is held.</summary>
        public static void Card(RectangleF r, float rad)
        {
            if (!Theme.Black) { Fill(r, GlassKind.Card, rad); return; }
            Fill(r, Color.Black, rad);
            Edge(r, rad);
        }
        static void Edge(RectangleF r, float rad) { float w = Math.Max(1, (float)Math.Round(u)); Line(RectangleF.Inflate(r, -w / 2, -w / 2), GlassKind.Edge, rad - w / 2, w); }
        /// <summary>A panel's rim alone, round a ground that isn't glass itself.</summary>
        public static void Rim(RectangleF r, float rad)
        {
            if (Theme.Black) Edge(r, rad);
            else if (l.Plain) { float w = Math.Max(1, u); Line(RectangleF.Inflate(r, -w / 2, -w / 2), GlassKind.Hairline, rad, w); }
            else l.Lens(M(r), rad * k, a, 0, 1, 1, 0, GlassKind.PanelCalm);
        }
        public static void Lens(RectangleF r, float fill, float shade, float zoom, float bend, float alpha = 1, float calm = 0) => l.Lens(M(r), 1e4f, a * alpha, fill, shade, zoom, bend, calm);

        /// <summary>Lit, because the mouse is on it. Things with the same group pass the light on to each other.</summary>
        public static void Hot(RectangleF r, float rad, bool down, string group = null, object id = null, bool inner = false) => spots[l.Z + (inner ? Inner : 0)] = new Spot { L = l, At = M(r), R = rad * k, A = 1, Down = down, Group = group, Id = id };

        /// <summary>The chosen one of a list: a glass pill that clears while it travels or is held, and keeps its rim where it lands.
        /// off: how far the list is scrolled, so the pill goes along with it at once.</summary>
        public static void Chosen(object owner, string key, RectangleF r, float rad, bool held, float off = 0)
        {
            float y = S(owner, key, r.Y + off, 18, .66f) - off, v = Math.Abs(Vel(owner, key)), h = S(owner, key + "h", held ? 1 : 0, 26, .7f, 0);
            Drop(new RectangleF(r.X, y, r.Width, r.Height), rad, One(Math.Max(h, v / (260 * u))), 0, Math.Min(16 * u, v * .022f));
        }
        // free: 0 at rest, 1 on its way or in the hand
        static void Drop(RectangleF r, float rad, float free, float wider, float taller)
        {
            float g = 2 * GlassKind.Room * u * free;
            r = new RectangleF(r.X - (wider + g) / 2, r.Y - (taller + g) / 2, r.Width + wider + g, r.Height + taller + g);
            l.Lens(M(r), (rad + g / 2) * k, a, GlassKind.Settled * (1 - free) + GlassKind.LensFill * free, Theme.IsLight ? 0 : 1, 1 + (GlassKind.Zoom(r.Width, u) - 1) * free, GlassKind.Bend * free, GlassKind.PanelCalm * (1 - free), true);
        }

        /// <summary>A row of a list: lit under the mouse, on a quiet pill when it is the chosen one.</summary>
        public static void Row(object owner, string id, RectangleF r, bool hot, bool down, bool chosen)
        {
            float c = One(S(owner, "rc" + id, chosen ? 1 : 0, 18, 1)), rad = Math.Min(15 * u, r.Height / 2);
            if (c > .01f) Fill(r, GlassKind.Wash(GlassKind.Chosen * c), rad);
            if (hot) Hot(r, rad, down, "list", id);
        }

        /// <summary>What is on this layer scrolls within a height from here: it is gone past the edges, softly where there is more.</summary>
        // Where nothing more is hidden there is room past the edge, so the glass on the first and the last row keeps its whole rim.
        public const float Room = 6;
        public static void Fade(float height, float above, float below)
        {
            float soft = Math.Min(28 * u, height * k / 3), room = Room * u;
            float top = o.Y - room * One(1 - above / soft), foot = o.Y + height * k + room * One(1 - below / soft);
            l.FadeFrom = top - .5f; l.FadeTo = top + .5f + Math.Max(0, Math.Min(soft, above));
            l.FootTo = foot + .5f; l.FootFrom = foot - .5f - Math.Max(0, Math.Min(soft, below));
        }

        // ------------------------------------------------------------ pictures
        sealed class Entry { public StagePicture P; public long Used; }
        static readonly Dictionary<(string, string, int, int), Entry> kept = new Dictionary<(string, string, int, int), Entry>();
        static readonly Dictionary<(Bitmap, int, int, int), Entry> shown = new Dictionary<(Bitmap, int, int, int), Entry>();
        static long turn, trimmed;
        public static int PaintedForTest;
        public static int KeptForTest => kept.Count + shown.Count;

        static StagePicture Get((string, string, int, int) key, Func<StagePicture> make)
        {
            if (!kept.TryGetValue(key, out var e))
            {
                PaintedForTest++;
                on = false;
                try { e = new Entry { P = make() }; } finally { on = true; }
                kept[key] = e;
                Trim();
            }
            e.Used = turn;
            return e.P;
        }
        static void Trim()
        {
            if (kept.Count < 700 || turn - trimmed < 60) return;
            trimmed = turn;
            foreach (var p in kept.Where(x => turn - x.Value.Used > 240).ToList()) { p.Value.P.Dispose(); kept.Remove(p.Key); }
        }
        public static void Forget()
        {
            foreach (var e in kept.Values) e.P.Dispose(); kept.Clear();
            foreach (var e in shown.Values) e.P.Dispose(); shown.Clear();
            wide.Clear(); broken.Clear();
        }

        static void Put(StagePicture p, float x, float y, Color tint) =>
            l.Sprites.Add(new StageSprite { Of = p, At = M(new RectangleF(x, y, p.Size.Width, p.Size.Height)), Alpha = a * tint.A / 255f, Tint = Color.FromArgb(255, tint) });

        /// <summary>A drawing, painted once in white for its size and then tinted. paint gets the place to draw at.</summary>
        public static void Art(string key, RectangleF r, Color c, Action<Graphics, RectangleF> paint)
        {
            if (c.A == 0 || a < .004f) return;
            int w = (int)Math.Ceiling(r.Width), h = (int)Math.Ceiling(r.Height);
            if (w < 1 || h < 1) return;
            var p = Get(("\u0001" + key, "", w, h), () => { var n = new StagePicture(); n.Paint(new Size(w + 4, h + 4), g => paint(g, new RectangleF(2, 2, r.Width, r.Height))); return n; });
            Put(p, (float)Math.Round(r.X) - 2, (float)Math.Round(r.Y) - 2, c);      // on whole pixels, or it is blurred
        }
        /// <summary>The same in its own colours.</summary>
        public static void Painted(string key, RectangleF r, Action<Graphics, RectangleF> paint) => Art("\u0002" + key, r, Color.White, paint);

        public static void Image(Bitmap b, Rectangle r, float rad, float alpha = 1)
        {
            if (b == null || r.Width < 1 || r.Height < 1) return;
            var key = (b, r.Width, r.Height, 0);
            if (!shown.TryGetValue(key, out var e))
            {
                PaintedForTest++;
                e = new Entry { P = new StagePicture() };
                e.P.Paint(r.Size, g => { try { using (var ia = new System.Drawing.Imaging.ImageAttributes()) { ia.SetWrapMode(WrapMode.TileFlipXY); g.DrawImage(b, new Rectangle(Point.Empty, r.Size), 0, 0, b.Width, b.Height, GraphicsUnit.Pixel, ia); } } catch { } });
                shown[key] = e;
                if (shown.Count > 160) foreach (var x in shown.Where(x => turn - x.Value.Used > 240 && x.Value != e).ToList()) { x.Value.P.Dispose(); shown.Remove(x.Key); }
            }
            e.Used = turn;
            var m = M(r);
            l.Sprites.Add(new StageSprite { Of = e.P, At = m, Alpha = a * alpha, Clip = rad > 0 ? m : RectangleF.Empty, ClipRadius = rad * k });
        }

        // ------------------------------------------------------------ words
        sealed class Kind { public string Key; public float Em, Up, Tall; public int Height; }
        static readonly ConditionalWeakTable<Font, Kind> kinds = new ConditionalWeakTable<Font, Kind>();
        static readonly Dictionary<(string, string), float> wide = new Dictionary<(string, string), float>();
        static readonly Dictionary<(string, string, int), List<string>> broken = new Dictionary<(string, string, int), List<string>>();
        static Kind Of(Font font) => kinds.GetValue(font, x =>
        {
            float em = x.Unit == GraphicsUnit.Pixel ? x.Size : x.SizeInPoints * Nowhere.DpiY / 72f;
            var fam = x.FontFamily;
            float eh = fam.GetEmHeight(x.Style), up = fam.GetCellAscent(x.Style) * em / eh, down = fam.GetCellDescent(x.Style) * em / eh;
            return new Kind { Key = fam.Name + "|" + x.SizeInPoints + (x.Bold ? "b" : ""), Em = em, Up = up, Tall = up + down, Height = x.Height };
        });

        // asking Windows for a font's height or a text's width takes longer than all the rest of a frame, so each is asked once
        public static int Height(Font font) => Of(font).Height;
        static readonly Dictionary<(string, string), int> measured = new Dictionary<(string, string), int>();
        public static int Measured(string t, Font font)
        {
            // Windows' own letters are up to 15 % wider than the ones the stage draws, which left gaps and cut names too early
            if (StageHub.Coming) return (int)Math.Ceiling(Wide(t, font));
            var key = (t, Of(font).Key);
            if (measured.TryGetValue(key, out var w)) return w;
            if (measured.Count > 4000) measured.Clear();
            return measured[key] = TextRenderer.MeasureText(t, font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
        }

        public static float Wide(string t, Font font)
        {
            if (string.IsNullOrEmpty(t)) return 0;
            var n = Of(font);
            if (wide.TryGetValue((t, n.Key), out var w)) return w;
            if (wide.Count > 4000) wide.Clear();
            if (ArabicLine.In(t)) w = ArabicLine.Width(t, font);
            else using (var sf = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces }) w = Nowhere.MeasureString(t, font, PointF.Empty, sf).Width;
            return wide[(t, n.Key)] = w;
        }

        /// <summary>The lines a text takes in this width.</summary>
        public static List<string> Lines(string t, Font font, int width)
        {
            var n = Of(font);
            if (broken.TryGetValue((t, n.Key, width), out var got)) return got;
            if (broken.Count > 800) broken.Clear();
            var all = new List<string>();
            foreach (var par in t.Replace("\r", "").Split('\n'))
            {
                if (Wide(par, font) <= width + 1) { all.Add(par); continue; }
                string line = "";
                foreach (var word in par.Split(' '))
                {
                    string next = line.Length == 0 ? word : line + " " + word;
                    if (line.Length > 0 && Wide(next, font) > width) { all.Add(line); line = word; } else line = next;
                }
                all.Add(line);
            }
            return broken[(t, n.Key, width)] = all;
        }

        public static void Text(string t, Font font, Rectangle r, Color c, TextFormatFlags flags)
        {
            if (string.IsNullOrEmpty(t) || r.Width < 1 || c.A == 0 || a < .004f) return;
            if ((flags & TextFormatFlags.WordBreak) != 0)
            {
                var all = Lines(t, font, r.Width);
                int tall = Of(font).Height, room = Math.Max(1, (r.Height + 2) / tall), y = r.Y;
                if ((flags & TextFormatFlags.VerticalCenter) != 0) y += Math.Max(0, (r.Height - Math.Min(all.Count, room) * tall) / 2);
                for (int i = 0; i < all.Count && i < room; i++, y += tall)
                    Say(i == room - 1 && all.Count > room ? string.Join(" ", all.Skip(i)) : all[i], font, new Rectangle(r.X, y, r.Width, tall), c, flags | TextFormatFlags.VerticalCenter);
                return;
            }
            Say(t, font, r, c, flags);
        }

        static void Say(string t, Font font, Rectangle r, Color c, TextFormatFlags flags)
        {
            var n = Of(font);
            float w = Wide(t, font);
            bool cut = w > r.Width + 1.5f && (flags & TextFormatFlags.EndEllipsis) != 0, rtl = ArabicLine.In(t);
            int room = cut ? r.Width : 0, tall = (int)Math.Ceiling(n.Tall) + 4;
            var p = Get((t, n.Key, room, 0), () =>
            {
                var pic = new StagePicture();
                float full = cut ? r.Width : w;
                var size = new Size((int)Math.Ceiling(full) + 5, tall);
                if (rtl) { pic.Show(ArabicLine.Draw(t, font, size)); return pic; }
                pic.Paint(size, g =>
                {
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                    using (var sf = new StringFormat(StringFormat.GenericTypographic) { Trimming = cut ? StringTrimming.EllipsisCharacter : StringTrimming.None, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces })
                        g.DrawString(t, font, Brushes.White, new RectangleF(2, 2, full + (cut ? 0 : 3), n.Tall + 2), sf);
                });
                return pic;
            });
            float drawn = cut ? r.Width : w;
            float x = (flags & TextFormatFlags.HorizontalCenter) != 0 ? r.X + (r.Width - drawn) / 2f : (flags & TextFormatFlags.Right) != 0 ? r.Right - drawn : r.X;
            // the middle of the capitals on the middle of the box
            float y = (flags & TextFormatFlags.VerticalCenter) == 0 ? r.Y : rtl ? r.Y + (r.Height - tall) / 2f : r.Y + r.Height / 2f + n.Em * .335f - n.Up - 2;
            Put(p, (float)Math.Round(x) - 2, (float)Math.Round(y), c);
        }

        // ------------------------------------------------------------ the parts that are glass
        /// <summary>The knob is a solid pill at rest and a drop of clear glass while it is held. hand: where the mouse has it, 0 to 1.</summary>
        public static void Switch(object owner, RectangleF r, bool isOn, bool held, bool off, float? hand = null)
        {
            float full = One(S(owner, "tf", (hand ?? (isOn ? 1 : 0)) > .5f ? 1 : 0, 20, 1)), alive = S(owner, "ta", off ? 0 : 1, 26, 1), was = a, inset = 3 * u, d = r.Height - 2 * inset;
            a *= .45f + .55f * alive;
            Fill(r, Color.FromArgb((int)(43 + 212 * full), Theme.Mix(Theme.Wash, Theme.Accent, full)), r.Height / 2);
            float hold = S(owner, "tl", held ? 1 : 0, 26, .6f, 0), t = S(owner, "t", hand ?? (isOn ? 1 : 0), hand != null ? 50 : 22, hand != null ? 1 : .62f);
            float shade = S(owner, "tc", full > .5f && Theme.Accent.GetBrightness() > .8f ? .086f : .98f, 26, 1), clear = One(hold), v = Math.Abs(Vel(owner, "t")) * (r.Width - r.Height);
            float w = d + 14 * u * hold + Math.Min(12 * u, v * .02f), h = d + 9 * u * hold, cx = r.X + inset + d / 2 + t * (r.Width - 2 * inset - d);
            Lens(new RectangleF(cx - w / 2, r.Y + r.Height / 2 - h / 2, w, h), 1 - GlassKind.Clears * clear, shade, 1 + .1f * clear, .3f + .7f * clear);
            a = was;
        }

        // A slider's knob stays inside its track: at 0 and at 100 its edge is the track's edge. The mouse counts the same way,
        // always with the circle it is at rest, so nothing jumps when the knob is taken and grows.
        public static float KnobW(float s, bool small = false) => (small ? GlassKind.SmallKnob : GlassKind.Knob)[0].Width * s;
        public static float KnobX(RectangleF t, float v, float knob) => t.X + knob / 2 + (t.Width - knob) * v;
        public static float ValueAt(RectangleF t, float x, float knob) => One((x - t.X - knob / 2) / Math.Max(1, t.Width - knob));

        /// <summary>A thin track with a white circle on it. The mouse on the slider itself (or the keys) makes it a milky pill, the
        /// hand a larger one of clear glass that bends the track. small: for a row without room for the full one.
        /// live: how loud it is right now, as a part of the value. The sizes are in GlassKind.</summary>
        public static void Slider(object owner, string id, RectangleF r, float value, bool held, bool hot, bool muted, bool off = false, bool small = false, Color? fill = null, float live = 0)
        {
            var size = small ? GlassKind.SmallKnob : GlassKind.Knob; var line = small ? GlassKind.SmallTrack : GlassKind.Track;
            // one spring: 0 at rest, 1 under the mouse, 2 in the hand
            float g = S(owner, "kl" + id, off ? 0 : held ? 2 : hot ? 1 : 0, 20, .6f, 0), v = S(owner, "kv" + id, One(value), held ? 50 : 20, held ? 1 : .7f), m = One(S(owner, "km" + id, muted || off ? 1 : 0, 18, 1));
            float near = One(g), full = One(g - 1);
            float Step(float a0, float a1, float a2) => g < 1 ? a0 + (a1 - a0) * g : a1 + (a2 - a1) * (g - 1);
            float tall = Step(line[0], line[1], line[2]) * u, w = Math.Min(r.Width, Step(size[0].Width, size[1].Width, size[2].Width) * u), h = Step(size[0].Height, size[1].Height, size[2].Height) * u;
            float y = r.Y + r.Height / 2, x = Math.Max(r.X + w / 2, Math.Min(r.Right - w / 2, KnobX(r, v, KnobW(u, small))));
            var track = new RectangleF(r.X, y - tall / 2, r.Width, tall);
            Fill(track, Color.FromArgb(Theme.IsLight ? 40 : 51, Theme.Wash), tall / 2);
            // to the value itself: seen through the glass, it ends at 0 and at 100 where the track does
            void Part(float wide, Color c)
            {
                var part = new RectangleF(track.X, track.Y, Math.Min(track.Width, wide), tall);
                if (wide >= tall) Fill(part, c, tall / 2); else if (wide > .3f) FillIn(part, track, tall / 2, c);
            }
            Part(r.Width * v, Theme.Mix(fill ?? Theme.Accent, Theme.Mix(Theme.Track, Theme.Dim, .45f), m));
            Part(r.Width * v * S(owner, "kg" + id, One(live) * (1 - m), 30, 1), Theme.Text);
            float clear = GlassKind.Clears * (GlassKind.Milky * near + (1 - GlassKind.Milky) * full);
            Lens(new RectangleF(x - w / 2, y - h / 2, w, h), 1 - clear, .98f - .42f * m, 1 + .1f * full, .25f * near + .75f * full, 1, 1 - near);
        }

        /// <summary>A picker: one pill on the chosen part, clear while it travels. hand: how far along the mouse has dragged it.</summary>
        public static void Segments(object owner, RectangleF[] at, string[] names, int chosen, int hot, float? hand, Font font)
        {
            var all = at.Aggregate(RectangleF.Union);
            Control(RectangleF.Inflate(all, 3 * u, 3 * u), all.Height);
            var to = at[chosen];
            if (hand is float mx)
            {
                foreach (var c in at) if (mx >= c.X) to = c;
                to.X = Math.Max(all.X, Math.Min(all.Right - to.Width, mx - to.Width / 2));
            }
            float lift = S(owner, "sl", hand != null ? 1 : 0, 26, .7f, 0), px = S(owner, "sx", to.X + to.Width / 2 - all.X, 19, .66f), pw = S(owner, "sw", to.Width, 19, .66f);
            float v = Math.Abs(Vel(owner, "sx"));
            Drop(new RectangleF(all.X + px - pw / 2, all.Y, pw, all.Height), all.Height, One(Math.Max(lift, v / (260 * u))), Math.Min(30 * u, v * .022f), 0);
            for (int i = 0; i < at.Length; i++)
            {
                float near = One(1 - Math.Abs(px - (at[i].X - all.X + at[i].Width / 2)) / (at[i].Width * .8f)), h = S(owner, "sh" + i, hot == i ? 1 : 0, 26, 1, 0);
                Text(names[i], font, Rectangle.Round(at[i]), Color.FromArgb((int)(255 * Math.Min(1, .68f + .32f * Math.Max(h, near))), Theme.Text), Ux.C | TextFormatFlags.EndEllipsis);
            }
        }

        /// <summary>A capsule button: swells a little under the mouse, gives way when it is pressed.</summary>
        public static void Button(object owner, string id, RectangleF r, string text, Font font, bool hot, bool down, bool main = false, bool off = false, bool lit = false)
        {
            float hv = S(owner, "bh" + id, hot && !off ? 1 : 0, 19, .6f, 0), pr = S(owner, "bp" + id, down && !off ? 1 : 0, 30, .4f, 0), o1 = One(S(owner, "bo" + id, lit ? 1 : 0, 18, 1));
            using (Zoomed(r, 1 + .02f * hv - .08f * pr))
            {
                bool full = main && !off;
                Fill(r, full ? Color.FromArgb((int)(255 * (.9f + .1f * One(hv))), Theme.Accent) : GlassKind.Wash((GlassKind.Rest + (GlassKind.Chosen - GlassKind.Rest) * o1 + GlassKind.Hover * One(hv)) * (off ? .5f : 1)), r.Height / 2);
                if (text != null) Text(text, font, Rectangle.Round(r), full ? Theme.Ink : off ? Theme.Dim : Color.FromArgb((int)(255 * Math.Max(.84f + .16f * One(hv), o1)), Theme.Text), Ux.C | TextFormatFlags.EndEllipsis);
            }
            if (hot && !off && !main) Hot(r, r.Height / 2, down);
        }
    }

    // One window on the stage: puts its frame together, and says whether the stage shows it (then the window itself paints
    // only its plain ground, and a change asks for a frame instead of for painting).
    sealed class GlassHost : IStagePart
    {
        static readonly Dictionary<Control, GlassHost> all = new Dictionary<Control, GlassHost>();
        readonly Control window;
        readonly Action<StageFrame> compose;
        readonly Func<float> scale;
        readonly Func<Rectangle> area;
        readonly Func<StagePicture> ground;
        readonly Dictionary<int, StageLens> lenses = new Dictionary<int, StageLens>();
        readonly Dictionary<int, string> groups = new Dictionary<int, string>();
        public StageHub Hub { get; private set; }
        /// <summary>It went onto the stage or off it.</summary>
        public Action Switched;
        bool wanted;

        public GlassHost(Control w, Func<float> scale, Action<StageFrame> compose, Func<Rectangle> area = null, Func<StagePicture> ground = null)
        {
            window = w; this.compose = compose; this.scale = scale; this.area = area; this.ground = ground;
            all[w] = this;
            w.Disposed += (o, e) => { all.Remove(w); Leave(); StageHub.Lost -= Again; StageHub.Came -= Again; Glass.Changed -= Wake; };
            StageHub.Lost += Again;
            StageHub.Came += Again;
            Glass.Changed += Wake;
        }

        // about to be shown and to go on the stage: until then it paints its plain ground, not the old look for a moment
        bool soon;
        public void Expect() { if (!Up && StageHub.Ready && window.IsHandleCreated) { soon = true; Switched?.Invoke(); } }
        public bool Taken => Up || soon;
        public bool Up => Hub != null && Hub.Alive && Hub.Has(this);
        static Control Top(Control c) { while (c != null && !all.ContainsKey(c)) c = c.Parent; return c; }
        public static GlassHost Of(Control c) { var t = Top(c); return t == null ? null : all[t]; }
        public static bool Shows(Control c) => all.Count > 0 && Of(c)?.Taken == true;
        /// <summary>true: the stage shows it and draws it again at the next frame.</summary>
        public static bool Wake(Control c)
        {
            if (all.Count == 0) return false;
            var h = Of(c);
            if (h == null || !h.Up) return false;
            h.Hub.Wake();
            return true;
        }
        public void Wake() { if (Up) Hub.Wake(); }
        /// <summary>The window in front whose glass lies at this place: a menu that opens there is drawn with it, and bends it.</summary>
        public static Control Under(Point screen)
        {
            foreach (var h in all.Values)
                if (h.Up && h.window.Visible && h.window is Form w && (w.TopMost || Form.ActiveForm == w) && w.Bounds.Contains(screen)) return w;
            return null;
        }

        public bool Take()
        {
            wanted = true;
            if (Up) return true;
            Hub = StageHub.Of(window, area, ground);
            bool was = soon; soon = false;
            if (Hub == null) { if (was) Switched?.Invoke(); return false; }
            foreach (var x in lenses.Values) x.Forget();
            Hub.Add(this);
            if (window.Visible && !was) Hub.First();
            if (!Hub.Alive) return false;
            Switched?.Invoke();
            return true;
        }

        public void Leave()
        {
            wanted = false;
            if (Up) Hub.Remove(this);
        }

        // the graphics card was reset: once more from the start, or the window paints itself again
        void Again()
        {
            if (!wanted || Up || window.IsDisposed || !window.IsHandleCreated) return;
            window.BeginInvoke((Action)(() => { if (window.IsDisposed || Up || !wanted) return; if (!Take()) { Switched?.Invoke(); window.Invalidate(true); } }));
        }

        public void Compose(StageFrame f)
        {
            if (window.IsDisposed || !window.IsHandleCreated) return;
            Glaze.Begin(f, scale(), f.Local(window.PointToScreen(Point.Empty)));
            try { compose(f); Glaze.End(this, lenses, groups); }
            catch { Glaze.Abort(); throw; }
        }
    }
}
