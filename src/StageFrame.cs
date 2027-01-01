using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Echoa
{
    // a value on a spring: how fast (rad/s) and how well damped (1 = no overshoot). From Refill (Glass\GlassPen.cs)
    sealed class Sway
    {
        public float X, V;
        public Sway(float x = 0) { X = x; }
        public void Land(float at) { X = at; V = 0; }

        /// <summary>One step of dt seconds. True: it is still on its way.</summary>
        public bool Step(float dt, float to, float freq, float damp)
        {
            if (!Motion.Enabled) { Land(to); return false; }
            if (Glass.Calm && damp < 1) damp = 1;
            for (float left = dt; left > 0; left -= .004f)
            {
                float h = Math.Min(left, .004f);
                V += (freq * freq * (to - X) - 2 * damp * freq * V) * h;
                X += V * h;
            }
            float close = Math.Max(.002f, Math.Abs(to) * .0001f);
            if (Math.Abs(to - X) >= close || Math.Abs(V) >= close * 12) return true;
            Land(to);
            return false;
        }
    }

    // What a frame is made with: its time, its layers, and the springs of everything that moves. Active: one of them isn't at
    // rest yet, so there has to be a next frame.
    sealed class StageFrame
    {
        readonly ConditionalWeakTable<object, Dictionary<string, Sway>> springs = new ConditionalWeakTable<object, Dictionary<string, Sway>>();
        readonly SortedDictionary<int, StageLayer> layers = new SortedDictionary<int, StageLayer>();      // the highest lies over, and bends, the others
        static readonly object nobody = new object();
        long turn;
        internal Point Origin;              // where the stage starts on the screen
        public float Dt = 1 / 120f;
        public double Now;
        public bool Active;
        public bool Lit;                    // the accent light is on: a move of the mouse needs a frame
        public object Part;                 // whose values these are

        Dictionary<string, Sway> Mine => springs.GetValue(Part ?? nobody, _ => new Dictionary<string, Sway>());

        public float S(string key, float to, float freq = 20, float damp = .72f, float? from = null)
        {
            var mine = Mine;
            if (!mine.TryGetValue(key, out var s)) mine[key] = s = new Sway(from ?? to);
            return Go(s, to, freq, damp);
        }
        public float Go(Sway s, float to, float freq, float damp) { if (s.Step(Dt, to, freq, damp)) Active = true; return s.X; }
        public float Vel(string key) => Mine.TryGetValue(key, out var s) ? s.V : 0;
        public void Snap(string key, float x) => Mine[key] = new Sway(x);
        /// <summary>The next time this one moves it starts from where it should be.</summary>
        internal void Forget(object part) => springs.Remove(part);

        public StageLayer Layer(int z, float scale)
        {
            if (!layers.TryGetValue(z, out var l)) layers[z] = l = new StageLayer(z);
            if (l.Turn != turn) l.Begin(turn, scale);
            return l;
        }

        internal void Begin() { turn++; Active = Lit = false; }
        internal List<StageLayer> End() => layers.Values.Where(l => l.Turn == turn).ToList();

        public PointF Mouse => Local(StageHub.Cursor);
        public PointF Local(Point screen) => new PointF(screen.X - Origin.X, screen.Y - Origin.Y);
        public RectangleF Local(RectangleF r) { r.Offset(-Origin.X, -Origin.Y); return r; }
    }

    // What lies on the thing under the mouse: a clear lens, or a light. It glides only between things that belong together (the
    // rows of a list); anything else gets one of its own that springs up in place, while the last one goes out where it was.
    // From Refill's DrawLight (Glass\GlassHost.cs), which has one and lets the last go at once.
    sealed class StageLens
    {
        const int Most = 3;

        sealed class Spot
        {
            public readonly Sway Show = new Sway(), X, Y, W, H, Press = new Sway();
            public RectangleF At; public float R; public object Id; public bool Linked; public PointF Mouse;
            // it starts a little smaller, where it is needed
            public Spot(RectangleF at, float s)
            {
                X = new Sway(at.X + at.Width / 2); Y = new Sway(at.Y + at.Height / 2);
                W = new Sway(at.Width - Math.Min(14 * s, at.Width / 5)); H = new Sway(at.Height - Math.Min(8 * s, at.Height / 4));
            }
        }
        readonly List<Spot> spots = new List<Spot>();       // the last one is under the mouse, the others are going out
        bool lit;

        // the same thing drawn anew, in another size or a little further on: each has the other's middle in it
        static bool Holds(RectangleF r, RectangleF other) => r.Contains(other.X + other.Width / 2, other.Y + other.Height / 2);
        static bool Anew(RectangleF was, RectangleF now) => Holds(was, now) && Holds(now, was);
        // how much of the accent light a thing takes: all of it in a list, from three quarters up for a button, more the longer it is
        static float Share(Spot o) => o.Linked ? 1 : Math.Min(1, .7f + .05f * o.At.Width / Math.Max(1, o.At.Height));

        /// <summary>to: what is lit, if anything. id: what it lies on; when that moves (a page that scrolls) the
        /// light goes with it and never chases it.</summary>
        public void Compose(StageFrame f, StageLayer l, RectangleF to, float radius, bool pressed, float s, float alpha, bool linked, object id)
        {
            bool on = !to.IsEmpty;
            if (on)
            {
                var o = lit || spots.Count > 0 ? spots[spots.Count - 1] : null;
                bool same = o != null && id != null && id.Equals(o.Id);
                if (o == null || !(same || linked && o.Linked || Anew(o.At, to)))
                {
                    if (spots.Count == Most) spots.RemoveAt(0);
                    spots.Add(o = new Spot(to, s));
                }
                else if (same) { o.X.X += to.X + to.Width / 2 - o.At.X - o.At.Width / 2; o.Y.X += to.Y + to.Height / 2 - o.At.Y - o.At.Height / 2; }
                o.At = to; o.R = radius; o.Id = id; o.Linked = linked; o.Mouse = f.Mouse;
            }
            lit = on;
            for (int i = spots.Count - 1; i >= 0; i--)
            {
                bool here = on && i == spots.Count - 1;
                if (!Draw(f, l, spots[i], here, here && pressed, s, alpha)) spots.RemoveAt(i);
            }
        }

        static bool Draw(StageFrame f, StageLayer l, Spot o, bool on, bool pressed, float s, float alpha)
        {
            float show = f.Go(o.Show, on ? 1 : 0, on ? 26 : 18, 1), press = f.Go(o.Press, pressed ? 1 : 0, 30, .45f);
            if (!on && show < .02f) return false;
            float x = f.Go(o.X, o.At.X + o.At.Width / 2, 24, .74f), y = f.Go(o.Y, o.At.Y + o.At.Height / 2, 24, .74f);
            float w = f.Go(o.W, o.At.Width, 22, .55f), h = f.Go(o.H, o.At.Height, 22, .55f);
            // longer the way it moves, and a little thinner across; a press squashes it
            float sx = Math.Min(26 * s, Math.Abs(o.X.V) * .022f), sy = Math.Min(16 * s, Math.Abs(o.Y.V) * .022f);
            w = (w + sx - sy / 2) * (1 - .045f * press); h = (h + sy - sx / 4) * (1 - .11f * press);
            var box = new RectangleF(x - w / 2, y - h / 2, w, h);
            if (Glass.Light == GlassLight.Accent)
            {
                f.Lit = true;
                l.Light(box, o.R > 0 ? Math.Min(o.R, h / 2) : h / 2, o.Mouse, show * alpha * Share(o));
            }
            else
            {
                float room = GlassKind.Room * s;
                l.Lens(RectangleF.Inflate(box, room, room), o.R > 0 ? o.R + room : h, show * alpha, GlassKind.LensFill, 1, GlassKind.Zoom(o.At.Width, s), GlassKind.Bend, 0, true, true);
            }
            return true;
        }

        public void Forget() { spots.Clear(); lit = false; }
    }
}
