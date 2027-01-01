using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Full = Echoa.StageShaders.Full;

namespace Echoa
{
    // Where the glass of one window is drawn: a see-through, click-through window that Windows keeps right above it, and the
    // pictures on the graphics card that lead up to it. From Refill (the Overlay and Paint of Glass\GlassHost.cs). The real
    // window stays below and keeps the layout, the mouse and the keys.
    //
    // Every layer goes the same way: its glass bends what is there so far, its drawings lie on that, its lenses bend both, and
    // the whole is laid on two pictures: page (with the ground, for the next layer's glass) and front (see-through, for the screen).
    sealed unsafe class Stage : NativeWindow, IDisposable
    {
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, int flags);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int how);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, int which);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int StyleOf(IntPtr h, int which);

        readonly IntPtr owner;
        readonly long card;
        readonly GlassGpu gpu;
        readonly float[] c = new float[GlassGpu.Vecs * 4];
        IntPtr dcomp, target, visual, surface;
        GlassTex page, front, ink, bent, half1, half2;
        bool first = true, shown;
        Rectangle sent;                                 // what of the desktop's copy isn't empty
        public Rectangle At { get; private set; }       // on the screen
        /// <summary>All of it together: a window that fades takes its glass along.</summary>
        public float Alpha = 1;

        public Stage(IntPtr owner)
        {
            this.owner = owner;
            card = Adapters.For(owner);
            gpu = GlassCards.Get(card) ?? throw new InvalidOperationException("the graphics card isn't ready");
            // no picture of its own in memory, never takes a click or the focus
            CreateHandle(new CreateParams { Caption = "", Style = unchecked((int)0x80000000), ExStyle = 0x200000 | 0x20 | 0x80 | 0x08000000 | 0x80000, Parent = owner, Width = 1, Height = 1 });
            try
            {
                var id = new Guid("C37EA93A-E7AA-450D-B16F-9746CB0407F3"); IntPtr p;
                Ptr.Ok(Ptr.DCompositionCreateDevice(gpu.Dxgi, ref id, out dcomp), "composition");
                Ptr.Ok(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, IntPtr*, int>)Ptr.At(dcomp, 6))(dcomp, Handle, 1, &p), "composition target"); target = p;
                Ptr.Ok(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Ptr.At(dcomp, 7))(dcomp, &p), "composition visual"); visual = p;
                Ptr.Ok(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Ptr.At(target, 3))(target, visual), "composition root");
            }
            catch { Dispose(); throw; }
        }
        protected override void WndProc(ref Message m) { if (m.Msg == 0x84) { m.Result = (IntPtr)(-1); return; } base.WndProc(ref m); }

        internal long CardForTest => card;
        /// <summary>Its card no longer answers.</summary>
        public bool Gone => gpu.Lost;
        /// <summary>The window has gone to a screen that another card drives, and that one is ready. A picture made on the wrong
        /// card has to be carried across and reaches the screen at a fraction of its rate.</summary>
        public bool Astray { get { long now = Adapters.For(owner); return now != card && GlassCards.Get(now) != null; } }
        /// <summary>What the desktop has of it may be gone although nothing changed (sleep, a screen switched off): all of it is sent again.</summary>
        public void Afresh() => first = true;

        // ------------------------------------------------------------ the window
        public void Place(Rectangle r)
        {
            if (r.Width < 1 || r.Height < 1) return;
            if (r != At) SetWindowPos(Handle, IntPtr.Zero, r.X, r.Y, r.Width, r.Height, 0x10 | 0x4 | 0x200);
            At = r;
            if (front != null && front.W == r.Width && front.H == r.Height) return;
            FreePictures();
            GlassTex New(int part) => gpu.Make((r.Width + part - 1) / part, (r.Height + part - 1) / part, true);
            page = New(1); ink = New(1); bent = New(1); half1 = New(2); half2 = New(2);
            front = New(1);         // last: it says that all of them are there
            first = true;
        }

        public void Show(bool on) { if (on != shown) { shown = on; ShowWindow(Handle, on ? 4 : 0); } }

        /// <summary>Right above its window, under whatever else lies over that one.</summary>
        public void Raise()
        {
            var over = GetWindow(owner, 3);
            if (over == Handle) return;
            bool OnTop(IntPtr h) => (StyleOf(h, -20) & 8) != 0;
            if (over != IntPtr.Zero && OnTop(over) && !OnTop(owner)) over = IntPtr.Zero;      // behind one that is always on top means: the first of the others
            SetWindowPos(Handle, over, 0, 0, 0, 0, 0x10 | 0x1 | 0x2 | 0x200);
        }

        // ------------------------------------------------------------ one picture
        static Rectangle Both(Rectangle a, Rectangle b) => a.IsEmpty ? b : b.IsEmpty ? a : Rectangle.Union(a, b);
        static Rectangle Round(RectangleF r, float room) => Rectangle.Ceiling(RectangleF.Inflate(r, room, room));
        // on whole pixels of the half size pictures too
        static Rectangle Even(Rectangle r, Rectangle all) { r = Rectangle.Intersect(r, all); return Rectangle.FromLTRB(r.Left & ~1, r.Top & ~1, Math.Min(all.Right, r.Right + 1 & ~1), Math.Min(all.Bottom, r.Bottom + 1 & ~1)); }

        /// <summary>ground: the window's own page, which its glass bends; none for a window that is nothing but what is drawn here.</summary>
        public void Draw(List<StageLayer> layers, StagePicture ground, Point groundAt, bool whole = false)
        {
            if (front == null) return;
            var all = new Rectangle(0, 0, front.W, front.H); var area = Rectangle.Empty;
            foreach (var l in layers)
            {
                float S = l.Scale; var mine = Rectangle.Empty; var under = Rectangle.Empty;
                foreach (var p in l.Panes) mine = Both(mine, Round(p.At, 48 * S));       // with its shadow
                foreach (var d in l.Drops) mine = Both(mine, Round(d.At, 14 * S));
                foreach (var q in l.Sprites) if (q.Under) under = Both(under, Round(q.At, 2)); else mine = Both(mine, Round(q.At, 2));
                l.Area = Even(mine, all);
                if (l.Area.Width < 1 || l.Area.Height < 1) l.Area = Rectangle.Empty;
                area = Both(area, Both(l.Area, under));
            }
            area.Intersect(all);
            if (whole) area = all;
            gpu.Clear(front);
            if (area.Width > 0 && area.Height > 0)
            {
                var see = Even(Rectangle.Inflate(area, 96, 96), all);      // glass looks a little past itself
                Array.Clear(c, 0, StageShaders.Head * 4);
                Size(page);
                var tex = ground?.For(gpu); var bg = Theme.Bg;
                Four(8, tex == null ? 1e9f : groundAt.X, tex == null ? 1e9f : groundAt.Y, tex?.W ?? 1, tex?.H ?? 1); Four(9, bg.R / 255f, bg.G / 255f, bg.B / 255f, 1);
                gpu.Run(Full.Ground, page, see, false, c, 10, tex);
                foreach (var l in layers) Layer(l, see, all);
            }
            Send(area);
        }

        void Four(int at, float x, float y, float z, float w) { c[at *= 4] = x; c[at + 1] = y; c[at + 2] = z; c[at + 3] = w; }
        void Size(GlassTex of) { c[0] = of.W; c[1] = of.H; }

        // On the black page glass would have nothing to show: it has a grey of its own there. On a dark grey one it keeps as much
        // of the page as it takes away, so it is never a dark hole.
        static float[] Grey(float clarity)
        {
            float bg = Theme.Bg.R / 255f;
            if (Theme.IsLight) return new float[3];
            if (bg < .02f) return new[] { .086f, .086f, .094f };
            float lift = bg * (.58f - .32f * clarity) * 1.6f;
            return new[] { lift, lift, lift * 1.12f };
        }

        void Head(StageLayer l)
        {
            Array.Clear(c, 0, StageShaders.Head * 4);
            Size(front); c[2] = l.Scale;
            var flat = l.Black ? Color.Black : l.Plain ? Theme.Bg.R < 5 ? Color.FromArgb(24, 24, 26) : Theme.Card : Theme.IsLight ? Color.FromArgb(246, 246, 248) : Color.FromArgb(22, 22, 24);
            Four(1, flat.R / 255f, flat.G / 255f, flat.B / 255f, l.Plain ? 1 : 0);
            Four(2, 0, l.Clarity, l.Solid, Theme.IsLight ? 1 : 0);
            var own = l.Black ? new float[3] : Grey(l.Clarity); Four(4, own[0], own[1], own[2], l.Black ? 1 : 0);
            Four(6, l.FadeFrom, l.FadeTo, l.FootFrom, l.FootTo);
        }

        void Layer(StageLayer l, Rectangle see, Rectangle all)
        {
            Head(l);
            if (l.Sprites.Any(q => q.Under)) { Sprites(l, true, page, 1); Sprites(l, true, front, Alpha); }
            if (l.Area.IsEmpty) return;
            if (l.Panes.Count > 0) Panes(l, see, all); else gpu.Clear(ink);
            Sprites(l, false, ink, 1);
            var done = l.Drops.Count > 0 ? Drops(l) : ink;
            c[28] = 1; gpu.Run(Full.Join, page, l.Area, true, c, StageShaders.Head, done);
            c[28] = Alpha; gpu.Run(Full.Join, front, l.Area, true, c, StageShaders.Head, done);
        }

        void Panes(StageLayer l, Rectangle see, Rectangle all)
        {
            float S = l.Scale;
            // the page at half size, blurred, only round the panes
            var r = Even(Rectangle.Intersect(see, Rectangle.Inflate(l.Area, (int)(64 * S), (int)(64 * S))), all);
            var half = new Rectangle(r.X / 2, r.Y / 2, (r.Width + 1) / 2, (r.Height + 1) / 2);
            float step = ((1 - l.Clarity) * 2.6f + .12f + l.Solid * 9) * S;
            c[14] = half1.W; c[15] = half1.H;
            void Blur(GlassTex from, float by)
            {
                c[12] = by / page.W; c[13] = 0; gpu.Run(Full.Blur, half1, half, false, c, 4, from);
                c[12] = 0; c[13] = by / page.H; gpu.Run(Full.Blur, half2, half, false, c, 4, half1);
            }
            bool wide = step > 2.6f;
            if (wide) Blur(page, step * .36f);      // a wide one looks at points far apart, which leaves a fine grid: smoothed first
            Blur(wide ? half2 : page, step);

            int n = Math.Min(l.Panes.Count, 16);
            c[3] = n;
            for (int i = 0; i < n; i++)
            {
                var p = l.Panes[i]; int at = StageShaders.Head + i * StageShaders.PaneStep;
                Box(at, p.At, S); Four(at + 1, Corner(p.At, p.Radius) / S, Math.Min(1, p.Alpha), p.Calm, 0);
            }
            gpu.Run(Full.Glass, ink, l.Area, false, c, StageShaders.Head + n * StageShaders.PaneStep, null, half2);
        }
        void Box(int at, RectangleF r, float S) => Four(at, (r.X + r.Width / 2) / S, (r.Y + r.Height / 2) / S, r.Width / 2 / S, r.Height / 2 / S);
        static float Corner(RectangleF r, float radius) => Math.Min(radius, Math.Min(r.Width, r.Height) / 2);

        // as many as follow each other with the same picture go in one call (a plain shape goes with any)
        void Sprites(StageLayer l, bool under, GlassTex to, float alpha)
        {
            const int most = (GlassGpu.Vecs - StageShaders.Head) / StageShaders.SpriteStep;
            int n = 0; GlassTex with = null;
            void Flush() { if (n > 0) gpu.Many(false, to, n, c, StageShaders.Head + n * StageShaders.SpriteStep, with, null); n = 0; with = null; }
            foreach (var q in l.Sprites)
            {
                float a = Math.Min(1, q.Alpha) * alpha;
                if (q.Under != under || a < .004f || q.At.Width < .1f || q.At.Height < .1f) continue;
                var tex = q.Of?.For(gpu);
                if (q.Of != null && tex == null) continue;
                if (n == most || tex != null && with != null && tex != with) Flush();
                if (tex != null) with = tex;
                int at = StageShaders.Head + n++ * StageShaders.SpriteStep;
                var tint = q.Tint.IsEmpty ? Color.White : q.Tint; float k = tint.A / 255f;
                Four(at, q.At.X, q.At.Y, q.At.Width, q.At.Height); Four(at + 1, 0, 0, 1, 1);
                Four(at + 2, tint.R / 255f * k, tint.G / 255f * k, tint.B / 255f * k, k);
                Four(at + 3, q.Clip.X, q.Clip.Y, q.Clip.Width, q.Clip.Height); Four(at + 4, q.ClipRadius, a, q.Line, tex != null ? 1 : 0);
            }
            Flush();
        }

        GlassTex Drops(StageLayer l)
        {
            float S = l.Scale; var light = Glass.LightColor(out float strong);
            gpu.Copy(ink.Res, l.Area, bent.Res, l.Area.X, l.Area.Y);
            Four(5, light.R, light.G, light.B, 0);
            int n = Math.Min(l.Drops.Count, (GlassGpu.Vecs - StageShaders.Head) / StageShaders.DropStep);
            for (int i = 0; i < n; i++)
            {
                var d = l.Drops[i]; int at = StageShaders.Head + i * StageShaders.DropStep; float round = Corner(d.At, d.Radius) / S;
                Box(at, d.At, S);
                if (d.Light) { Four(at + 1, round, d.Alpha * strong, d.Fill / S, d.Shade / S); Four(at + 2, 1, 0, 1, 0); continue; }
                float show = Math.Min(1, d.Alpha), white = Motion.Clamp01(d.Fill), kind = d.Words ? .25f : 0;
                // without glass nothing is bent or enlarged, and a lens is a faint shape
                if (l.Plain) { Four(at + 1, round, show, Math.Max(.1f, white), d.Shade); Four(at + 2, 1, 0, kind, d.Calm); }
                else { Four(at + 1, round, show, white, d.Shade); Four(at + 2, Math.Max(.5f, d.Zoom), 1.5f * Motion.Clamp01(d.Bend / 1.5f), kind, d.Calm); }
            }
            gpu.Many(true, bent, n, c, StageShaders.Head + n * StageShaders.DropStep, ink, page);
            return bent;
        }

        // ------------------------------------------------------------ onto the desktop
        [StructLayout(LayoutKind.Sequential)] struct R4 { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct P2 { public int X, Y; }

        // a composition surface, not a swap chain: screen recorders that hook swap chains can crash on a see-through one
        void Send(Rectangle area)
        {
            var r = Rectangle.Intersect(first ? new Rectangle(0, 0, front.W, front.H) : Both(sent, area), new Rectangle(0, 0, front.W, front.H));
            if (r.Width < 1 || r.Height < 1) return;
            var onto = surface; IntPtr made = IntPtr.Zero, to; P2 o;
            try
            {
                if (first)
                {
                    Ptr.Ok(((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, int, int, IntPtr*, int>)Ptr.At(dcomp, 8))(dcomp, (uint)front.W, (uint)front.H, 87, 1, &to), "composition surface");
                    onto = made = to;
                }
                var u = new R4 { L = r.X, T = r.Y, R = r.Right, B = r.Bottom }; var id = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
                Ptr.Ok(((delegate* unmanaged[Stdcall]<IntPtr, R4*, Guid*, IntPtr*, P2*, int>)Ptr.At(onto, 3))(onto, &u, &id, &to, &o), "composition draw");
                gpu.Copy(front.Res, r, to, o.X, o.Y);
                Marshal.Release(to);
                Ptr.Ok(((delegate* unmanaged[Stdcall]<IntPtr, int>)Ptr.At(onto, 4))(onto), "composition end");
                // the new one takes over with its picture on it, so nothing is empty in between
                if (first) Ptr.Ok(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Ptr.At(visual, 15))(visual, onto), "composition content");
                Ptr.Ok(((delegate* unmanaged[Stdcall]<IntPtr, int>)Ptr.At(dcomp, 3))(dcomp), "composition commit");
            }
            catch { Ptr.Free(ref made); throw; }
            if (first) { Ptr.Free(ref surface); surface = made; first = false; }
            sent = area;
        }

        /// <summary>The window with everything on it, as last drawn. Slow.</summary>
        public Bitmap Shot() => gpu.Read(page, new Rectangle(0, 0, page.W, page.H));

        void FreePictures() { foreach (var t in new[] { page, front, ink, bent, half1, half2 }) t?.Dispose(); page = front = ink = bent = half1 = half2 = null; }
        public void Dispose()
        {
            FreePictures();
            Ptr.Free(ref surface); Ptr.Free(ref visual); Ptr.Free(ref target); Ptr.Free(ref dcomp);
            if (Handle != IntPtr.Zero) DestroyHandle();
        }
    }
}
