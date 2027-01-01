using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Echoa
{
    // The flyout on the glass. The places are Panel.cs's and the rows are drawn by PanelPaint.cs, on the stage instead of on a
    // Graphics; here is what only the glass has: the ground with its glows, the two bars the rows pass under, the mic picker,
    // and coming and going. The window itself stays, unseen, for the mouse and the keys. Without glass none of this runs.
    partial class EchoaPanel
    {
        GlassHost glass;
        readonly GlassTip tipSheet = new GlassTip();
        bool leaving;                           // the window has closed already, its picture is still on the way out
        const double Unseen = 1.2 / 255;        // a window that isn't there at all doesn't get the mouse

        /// <summary>The stage draws the flyout now.</summary>
        internal bool Staged => glass?.Up == true;
        internal bool LeavingForTest => leaving;
        internal StageHub StageForTest => glass?.Hub;

        // onto the stage, before the window shows. False: it paints itself, as part 1 did.
        bool TakeStage()
        {
            if (!followsLook) { followsLook = true; Glass.Changed += LookChanged; StageHub.Came += LookChanged; Disposed += (o, e) => { Glass.Changed -= LookChanged; StageHub.Came -= LookChanged; }; }
            if (!StageHub.Ready) { if (Staged) DropStage(); Dress(); return false; }
            if (glass == null) glass = new GlassHost(this, () => s, ComposeGlass, StageArea) { Switched = Dress };
            bool fresh = !Staged, open = Visible && Opacity > .5;      // open: it was there already, painted plainly until the card was ready
            if (!glass.Take()) { leaving = false; Dress(); return false; }
            if (fresh && !open) { glass.Hub.Forget(this); Glaze.StartFrom(this, "open", 0); }
            leaving = false;
            Dress();
            return true;
        }

        // transparency was switched while it is open: it changes over where it stands
        bool followsLook;
        void LookChanged()
        {
            if (IsDisposed) return;
            if (!Visible) { if (!StageHub.Ready) DropStage(); return; }
            if (StageHub.Ready != Staged) TakeStage();
        }

        void DropStage()
        {
            leaving = false;
            if (!Staged) return;
            var hub = glass.Hub;
            glass.Leave();
            hub.Forget(this);
            hub.Alpha = 1;
        }

        // the window's own look: unseen under the stage, or part 1's
        void Dress()
        {
            if (IsDisposed || Disposing) return;
            double want = Staged ? Unseen : 1;
            if (Staged || Opacity < .01) if (Math.Abs(Opacity - want) > .001) Opacity = want;
            ApplyFrame();
            base.Invalidate();
        }

        public new void Invalidate() { if (Staged) glass.Wake(); else base.Invalidate(); }
        public new void Invalidate(Rectangle r) { if (Staged) glass.Wake(); else base.Invalidate(r); }

        // Round the flyout there is room for its shadow and for the way it swells and rises. The height goes in steps, and the
        // edge by the taskbar stays put, so folding doesn't make the stage anew with every picture.
        Rectangle StageArea()
        {
            int m = S(44), tall = (Height + 2 * m + 255) / 256 * 256;
            if (sizing || stretch != 1 || stretched != 1)
            {
                // room for the largest it can get, so the stage isn't made anew while the hand moves
                int w = (int)(W * 1.5f), h = (int)(Height * 1.5f);
                return GlassMenu.Room(this, new Rectangle((anchorLeft ? 0 : W - w) - m, (anchorBottom ? Height - h : 0) - m, w + 2 * m, h + 2 * m));
            }
            return GlassMenu.Room(this, new Rectangle(-m, anchorBottom ? Height + m - tall : -m, W + 2 * m, tall));
        }

        // ------------------------------------------------------------ its size, by the corner away from the taskbar
        bool sizing;
        Point sizeFrom;
        float stretch = 1, stretched = 1;       // how much larger than its real size the hand has it; what is on the screen
        internal bool SizingForTest => sizing;
        internal float StretchForTest => stretch;
        readonly GlassTip sizeTip = new GlassTip();
        readonly object sizeOwner = new object();
        Timer sizeGone;
        string sizeWords;

        PointF FixedCorner => new PointF(anchorLeft ? 0 : W, anchorBottom ? Height : 0);
        bool OnCorner(Point p)
        {
            if (!Staged || picking) return false;
            int d = S(20), x = anchorLeft ? W - 1 - p.X : p.X, y = anchorBottom ? p.Y : Height - 1 - p.Y;
            return x >= 0 && y >= 0 && x + y < d;
        }

        void DragSize(Point at)
        {
            // along the line from the corner that stays to the one in the hand
            float dx = (anchorLeft ? 1 : -1) * W, dy = (anchorBottom ? -1 : 1) * Height;
            float by = 1 + ((at.X - sizeFrom.X) * dx + (at.Y - sizeFrom.Y) * dy) / (dx * dx + dy * dy);
            float now = host.S.Zoom / 100f, lo = Theme.ZoomSteps[0] / 100f, hi = Theme.ZoomSteps[Theme.ZoomSteps.Length - 1] / 100f;
            stretch = Math.Max(lo, Math.Min(hi, now * by)) / now;
            NoteSize();
            Invalidate();
        }

        void EndSize(bool keep)
        {
            sizing = false;
            Capture = false;
            int now = host.S.Zoom, to = keep ? Theme.SnapZoom((int)Math.Round(now * stretch)) : now;
            if (to != now) host.SetZoom(to);        // Rescale goes on from the size in the hand
            else { Glaze.StartFrom(this, "stretch", stretch); stretch = 1; NoteSize(); }
            Invalidate();
        }

        void NoteSize()
        {
            sizeWords = Theme.SnapZoom((int)Math.Round(host.S.Zoom * stretch)) + "%";
            if (sizeGone == null)
            {
                sizeGone = new Timer { Interval = 1000 };
                sizeGone.Tick += (o, e) => { sizeGone.Stop(); sizeWords = null; Invalidate(); };
                Disposed += (o, e) => sizeGone.Dispose();
            }
            sizeGone.Stop();
            if (!sizing) sizeGone.Start();
            Invalidate();
        }

        float coverLit;
        const float Corner = 26, BarCorner = 16;

        void ComposeGlass(StageFrame f)
        {
            float v = Glaze.S(this, "open", leaving ? 0 : 1, leaving ? 26 : 17, leaving ? 1 : .72f, 0);
            if (leaving && v < .015f) { DropStage(); return; }
            glass.Hub.Alpha = Motion.Clamp01(v * 1.35f);
            var all = new RectangleF(0, 0, W, Height);
            stretched = sizing ? stretch : Glaze.S(this, "stretch", 1, 20, .8f);
            using (Glaze.At(0, (1 - v) * 26 * s * (anchorBottom ? 1 : -1)))
            using (Glaze.Zoomed(new RectangleF(FixedCorner, SizeF.Empty), stretched))
            using (Glaze.Zoomed(all, .92f + .08f * v))
            {
                Ground(all);
                Glaze.To(2); Glaze.Fade(Height, 1e4f, 1e4f);
                Glaze.To(3); Glaze.Fade(Height, 1e4f, 1e4f);
                Glaze.To(2);
                GlassList();

                Glaze.To(6);
                if (npShown) { Glaze.Panel(NpRect, BarCorner * s); DrawNowPlaying(Glaze.Nowhere); }
                Glaze.Panel(Bar, BarCorner * s);
                DrawBar(Glaze.Nowhere);

                Glaze.To(10);
                if (carry != null && carry.Live) DrawCarried(Glaze.Nowhere);
                GlassPicker(f);
                string words = TipNow(out var by);
                tipSheet.Compose(this, 30, words, by, new RectangleF(Pad, S(4), W - 2 * Pad, Height - S(8)), fSmall, s);
                sizeTip.Compose(sizeOwner, 32, sizeWords, new RectangleF(W / 2f, Height / 2f, 0, 0), all, fName, s);
            }
            if (host.ShazamPhase == ShazamPhase.Listening && Motion.Enabled) f.Active = true;
        }

        void Ground(RectangleF all)
        {
            float r = Corner * s;
            Glaze.To(0);
            for (int i = 6; i >= 1; i--)
                using (Glaze.At(0, 5 * s)) Glaze.Fill(RectangleF.Inflate(all, i * 4 * s, i * 4 * s), Color.FromArgb(Theme.IsLight ? 3 : 16, Color.Black), r + i * 4 * s);
            Glaze.Fill(all, Theme.Bg, r);

            // the cover's own colour from the top left; without one a faint light of the accent there
            var cover = !npShown ? null : host.ShazamPhase == ShazamPhase.Found ? host.ShazamFound?.Art : host.ShowNowPlaying ? host.Media?.Art : null;
            if (cover != null) GlowOf(cover);
            float lit = coverLit = Glaze.S(this, "cover", cover != null ? 1 : 0, 6, 1, 0);
            var c = Color.FromArgb(Byte(Glaze.S(this, "cr", glowColor.R, 6, 1)), Byte(Glaze.S(this, "cg", glowColor.G, 6, 1)), Byte(Glaze.S(this, "cb", glowColor.B, 6, 1)));
            // (on OLED the page stays black: only the song's own bar takes the cover's light)
            var within = Theme.Black ? (RectangleF)NpRect : all;
            if (!Theme.Black || npShown) Glaze.Glow(new RectangleF(-150 * s, -150 * s, 420 * s, 360 * s), c, (Theme.IsLight ? .30f : .46f) * lit, within, Theme.Black ? BarCorner * s : r);
            if (!Theme.Black) Glaze.Glow(new RectangleF(-150 * s, -150 * s, 420 * s, 330 * s), Theme.Accent, .13f * (1 - lit), all, r);
            Glaze.Rim(all, r);
        }
        static int Byte(float v) => Math.Max(0, Math.Min(255, (int)v));

        // ------------------------------------------------------------ the list, from edge to edge under both bars
        void GlassList()
        {
            if (rows.Count == 0) { Ux.Text(Glaze.Nowhere, "No output devices", fBody, new Rectangle(Pad, ListTop, W - Pad * 2, contentH), Theme.Sub, C); return; }
            float glide = Glaze.S(this, "slide", 1, 13, .82f);
            bool moving = glideFrom.Count > 0 && Math.Abs(1 - glide) > .0005f;
            if (!moving) glideFrom.Clear();
            int Off(string key, int y) => moving && glideFrom.TryGetValue(key, out int from) ? (int)Math.Round((from - Top - y) * (1 - glide)) : 0;

            foreach (var gr in groups)
            {
                Glaze.To(gr.Default ? 3 : 2);       // the current one lies over the others while it comes up
                int dy = Off("d|" + gr.D.Id, gr.R.Y);
                var b = (RectangleF)gr.R; b.Offset(0, dy);
                float seen = Fold(gr.Clip, gr.R.Y, OtherH);
                if (seen <= 0) continue;
                using (Glaze.At(0, 0, seen))
                {
                    if (gr.Default)
                    {
                        if (moving)
                        {
                            float full = Motion.Clamp01(glide);
                            b.Height = OtherH + (b.Height - OtherH) * full;
                            Glaze.Fill(b, Color.FromArgb((int)(255 * Motion.Clamp01((1 - glide) * 9)), Theme.Bg), S(16));
                        }
                        Glaze.Card(b, S(16));
                    }
                    else if (gr.Card && !Theme.Black) Glaze.Card(b, S(16));
                    if (carry != null && carry.Live)
                    {
                        bool over = carry.Over == gr.D.Id;
                        Glaze.Fill(b, Color.FromArgb(over ? 60 : 16, Theme.Accent), S(16));
                        Glaze.Line(RectangleF.Inflate(b, -1, -1), Color.FromArgb(over ? 230 : 90, Theme.Accent), S(15), Math.Max(1f, s * (over ? 1.6f : 1f)));
                    }
                }
                foreach (var r in rows) if (r.D == gr.D) GlassRow(r, dy, moving && gr.Default ? b.Bottom : float.MaxValue);
            }
            Glaze.To(2);
            var line = rows.FirstOrDefault(r => r.K == RK.Others);
            if (line != null) GlassRow(line, Off(line.Key, line.R.Y), float.MaxValue);

            if (contentH > viewH)
            {
                Glaze.To(3);
                bool awakeNow = pointerInList || scrollAnim.Enabled || (scrollClock.IsRunning && scrollClock.ElapsedMilliseconds < scrollWakeUntilMs);
                Surface.DrawScrollbar(Glaze.Nowhere, W - S(6), ListTop + S(4), viewH - S(8), contentH, viewH, scroll, Glaze.S(this, "bar", awakeNow ? .92f : .16f, 14, 1), s);
            }
        }

        // rows past the fold's edge fade out instead of being cut
        static float Fold(Rectangle clip, int top, int tall) => clip.IsEmpty ? 1 : Motion.Clamp01((clip.Bottom - top) / (float)Math.Max(1, tall));

        void GlassRow(Row r, int dy, float edge)
        {
            if (r.R.Bottom + dy < 0 || r.R.Top + dy > Height) return;
            float seen = Fold(r.Clip, r.R.Y, r.R.Height) * (edge == float.MaxValue ? 1 : Motion.Clamp01((edge - r.R.Y - dy) / Math.Max(1, r.R.Height)));
            if (seen <= .004f) return;
            using (Glaze.At(0, dy, seen))
            {
                if (r.K == RK.Others) DrawOthers(Glaze.Nowhere, r);
                else if (r.K == RK.Device && r.Default) DrawCurrent(Glaze.Nowhere, r);
                else if (r.K == RK.Device) DrawOther(Glaze.Nowhere, r);
                else if (r.K == RK.App) DrawApp(Glaze.Nowhere, r);
                else Ux.Text(Glaze.Nowhere, "No apps playing", fSmall, Rectangle.FromLTRB(S(54), r.R.Y, r.R.Right, r.R.Bottom), Theme.Dim, L);
                if (focusVisible && r.Key == focusKey) Surface.DrawFocusRing(Glaze.Nowhere, Rectangle.Inflate(r.R, -S(2), -S(2)), S(13), s, 1f);
            }
        }

        // the light that goes from row to row; not while something is held or on its way
        void RowLight(Row r, float inset)
        {
            // the slider has a pill of its own
            if (HovRow(r) && !Hov(r.Key + "#slider") && drag == null && glideFrom.Count == 0 && !picking) Glaze.Hot(RectangleF.Inflate(r.R, -inset, -S(1)), S(14), Pressed(r.Key + "#row"), "rows", r.Key);
        }

        // a little larger under the mouse, a little smaller when pressed
        Glaze.Place Swell(string key, RectangleF b)
        {
            if (!Glaze.On) return default;
            float h = Glaze.S(this, "sw" + key, Hov(key) ? 1 : 0, 19, .6f, 0), p = Glaze.S(this, "sd" + key, Pressed(key) ? 1 : 0, 30, .4f, 0);
            return Glaze.Zoomed(b, (1 + .09f * h) * (1 - .12f * p));
        }

        // ------------------------------------------------------------ the mic picker: a sheet that grows out of the bar
        void GlassPicker(StageFrame f)
        {
            float v = Glaze.S(this, "pick", picking ? 1 : 0, picking ? 19 : 26, picking ? .68f : 1, 0);
            if (!picking && v < .02f) { pickSince = -1; return; }
            if (pickSince < 0) pickSince = f.Now;
            var full = (RectangleF)PickRect;
            var info = MicInfo;
            var from = new PointF(Math.Max(full.X, Math.Min(full.Right, pickFrom.X > 0 ? pickFrom.X : info.X + S(20))), full.Bottom);
            var sheet = GlassMenu.Grown(full, from, v, s);
            float words = Motion.Clamp01((v - .3f) / .55f);
            Glaze.To(14);
            Glaze.Panel(sheet, Math.Min(16 * s, Math.Min(sheet.Width, sheet.Height) / 2), Motion.Clamp01(v * 2.4f), true);

            var list = host.Snap.Inputs;
            int at = 0;
            Glaze.Place Rise()
            {
                bool due = !picking || !Motion.Enabled || f.Now - pickSince >= at * .018;
                if (!due) f.Active = true;
                float up = Glaze.S(this, "pr" + at++, due ? 1 : 0, 19, .8f, 0);
                return Glaze.At(0, (1 - up) * 12 * s, Motion.Clamp01(up) * words);
            }
            if (list.Count == 0) using (Rise()) { var r0 = PickRow(0); Ux.Text(null, "No microphones connected", fSmall, Rectangle.FromLTRB(r0.X + S(14), r0.Y, r0.Right, r0.Bottom), Theme.Dim, L); }
            for (int i = 0; i < list.Count; i++)
            {
                var d = list[i]; var row = PickRow(i);
                bool def = d.Id == host.Snap.DefaultInputId, hot = Hov("pick#" + i);
                using (Rise())
                {
                    if (hot && picking) Glaze.Hot(RectangleF.Inflate(row, -S(2), 0), S(11), Pressed("pick#" + i), "pick");
                    if (def) Glaze.Fill(RectangleF.Inflate(row, -S(2), -S(1)), GlassKind.Wash(GlassKind.Chosen), S(11));
                    Drawn.Glyph(Glaze.Nowhere, Theme.GMic, fIconSmall, new Rectangle(row.X + S(8), row.Y, S(24), row.Height), def ? Theme.AccentText : Theme.Sub, C);
                    Ux.Text(null, d.Name, fBody, Rectangle.FromLTRB(row.X + S(38), row.Y, row.Right - (d.Muted ? S(62) : S(12)), row.Bottom), def || hot ? Theme.Text : Theme.Sub, L);
                    if (d.Muted) Ux.Text(null, "Muted", fSmall, Rectangle.FromLTRB(row.Right - S(56), row.Y, row.Right - S(10), row.Bottom), Theme.AccentText, R);
                }
            }
            var sr = PickSettings;
            using (Rise())
            {
                bool hot = Hov("pick#settings");
                Glaze.Fill(new RectangleF(full.X + S(16), sr.Y - S(5), full.Width - S(32), Math.Max(1, (float)Math.Round(s))), GlassKind.Hairline, 0);
                if (hot && picking) Glaze.Hot(RectangleF.Inflate(sr, -S(2), 0), S(11), Pressed("pick#settings"), "pick");
                Drawn.Glyph(Glaze.Nowhere, GSettingsGlyph, fIconSmall, new Rectangle(sr.X + S(8), sr.Y, S(24), sr.Height), hot ? Theme.Text : Theme.Dim, C);
                Ux.Text(null, "Microphone settings", fSmall, Rectangle.FromLTRB(sr.X + S(38), sr.Y, sr.Right - S(10), sr.Bottom), hot ? Theme.Text : Theme.Sub, L);
            }
        }
        double pickSince = -1;
        Point pickFrom;

        // ------------------------------------------------------------ parts PanelPaint.cs draws differently on the stage
        void GlassSlider(Row r, float v, bool muted, Color fill, float live) =>
            Glaze.Slider(this, "s" + r.Key, r.Track, v, drag != null && drag.Key == r.Key, drag == null && Hov(r.Key + "#slider") || focusVisible && r.Key == focusKey, muted, false, Small(r), fill, live);

        void GlassChevron(float cx, float cy, float half, float turn, Color c, float weight)
        {
            int step = (int)Math.Round(18 * Motion.Clamp01(turn));
            float n = half * 2 + 6 * s;
            Glaze.Art("fc" + step + "|" + weight + "|" + half, new RectangleF(cx - n / 2, cy - n / 2, n, n), c, (g, r) =>
            {
                g.TranslateTransform(r.X + r.Width / 2, r.Y + r.Height / 2); g.RotateTransform(step * 10);
                float tall = half * .52f;
                var arrow = new[] { new PointF(-half, -tall), new PointF(0, tall), new PointF(half, -tall) };
                using (var pen = new Pen(Color.White, Math.Max(1.2f, s * weight)))
                {
                    pen.LineJoin = System.Drawing.Drawing2D.LineJoin.Round;
                    pen.SetLineCap(System.Drawing.Drawing2D.LineCap.Round, System.Drawing.Drawing2D.LineCap.Round, System.Drawing.Drawing2D.DashCap.Flat);
                    g.DrawLines(pen, arrow);
                }
            });
        }

        // play turns into pause: one shrinks away while the other grows in
        void GlassPlay(Rectangle b, bool playing, float size)
        {
            float t = Glaze.S(this, "play", playing ? 1 : 0, 18, .6f);
            void One(string glyph, float k)
            {
                if (k <= .02f) return;
                using (Glaze.At(0, 0, Motion.Clamp01(k))) using (Glaze.Zoomed(b, .55f + .45f * k)) Drawn.Draw(Glaze.Nowhere, glyph, b, Theme.Text, size);
            }
            One(Theme.GPause, t); One(Theme.GPlay, 1 - t);
        }
    }
}
