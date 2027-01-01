using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace Echoa
{
    // How the flyout looks. Where everything is comes from Panel.cs; nothing here decides a place that can be clicked.
    partial class EchoaPanel
    {
        // ------------------------------------------------------------ painting
        const TextFormatFlags L = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        const TextFormatFlags R = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        const TextFormatFlags C = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        bool Hov(string key) => hover == key;
        bool Pressed(string key) => mouseDownHeld && pressKey == key && hover == key;
        bool HovRow(Row r) => hover != null && hover.StartsWith(r.Key + "#");

        float BtnHover(string key) => Motion.Tween(this, "bh:" + key, Hov(key) ? 1f : 0f, 130f);
        float BtnPress(string key) => Motion.Tween(this, "bp:" + key, Pressed(key) ? 1f : 0f, 80f);

        void DrawIconHalo(Graphics g, Rectangle b, float rad, float hovT, float pressT)
        {
            if (hovT <= 0.02f && pressT <= 0.02f) return;
            var hr = new RectangleF(b.X, b.Y + pressT * 0.8f * s, b.Width, b.Height);
            Color baseCol = Theme.Mix(Theme.CardHi, Theme.CardHover, pressT);
            int a = (int)Math.Round(255 * Motion.Clamp01(Math.Max(hovT, pressT)));
            Theme.Fill(g, hr, Color.FromArgb(a, baseCol), rad);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (Staged) { g.Clear(Theme.Bg); return; }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            PaintAll(g);
        }

        public void PaintAll(Graphics g)
        {
            Theme.DrawCanvas(g, ClientSize, ClientRectangle, Point.Empty);   // the flyout's own gradient, under everything
            var clip = Rectangle.FromLTRB(0, npShown ? NpRect.Bottom : 0, W, Bar.Top);   // the list runs from bar to bar
            var state = g.Save();
            g.SetClip(clip);
            PaintList(g, clip);
            FadeEdges(g, clip);
            if (contentH > viewH)
            {
                bool scrollAwake = pointerInList || scrollAnim.Enabled || (scrollClock.IsRunning && scrollClock.ElapsedMilliseconds < scrollWakeUntilMs);
                float scAlpha = Motion.Tween(this, "flyScrollA", scrollAwake ? 0.92f : 0.16f, scrollAwake ? 120f : 320f);
                Surface.DrawScrollbar(g, W - S(6), ListTop + S(4), viewH - S(8), contentH, viewH, scroll, scAlpha, s);
            }
            g.Restore(state);
            if (npShown) DrawNowPlaying(g);
            DrawBar(g);
            if (carry != null && carry.Live) DrawCarried(g);
            using (Theme.Opaque())   // popups cover what's under them
            {
                if (picking) DrawPicker(g);
                string tt = TipNow(out var ta);
                if (tt != null) DrawNameTip(g, tt, ta);
            }
        }

        // the mute button, Test and the gear are one shape
        void RoundButton(Graphics g, Rectangle b, Rectangle at, float hot, Color c, int rest, string key)
        {
            if (Glaze.On && rest == 20) Glaze.Control(at, at.Height / 2f, hot);
            else Theme.Fill(g, at, Color.FromArgb((int)Math.Round(rest + 24 * hot), c), at.Height / 2f);
            if (Glaze.On && Hov(key)) Glaze.Hot(b, b.Height / 2f, Pressed(key));
        }

        void DrawMic(Graphics g)
        {
            var mic = host.Mic;
            var b = MicBtn;
            bool muted = mic != null && mic.Muted;
            float mh = mic != null ? BtnHover("mic#") : 0f, mp = mic != null ? BtnPress("mic#") : 0f;
            var mb = new Rectangle(b.X, b.Y + (int)Math.Round(mp * s), b.Width, b.Height);
            using (Swell("mic#", b))
            {
            RoundButton(g, b, mb, mh, muted ? Theme.Red : Theme.Wash, muted ? 44 : 20, "mic#");
            Color gc = mic == null ? Theme.Dim : muted ? Theme.Red : Theme.Mix(Theme.Sub, Theme.Text, mh);
            Drawn.Glyph(g, Theme.GMic, fIconSmall, mb, gc, C);
            if (muted && Glaze.On)
                Glaze.Art("slash", mb, Theme.Red, (g2, r2) => { using (var p = new Pen(Color.White, Math.Max(1.6f, s * 1.6f)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g2.DrawLine(p, r2.X + S(9), r2.Bottom - S(9), r2.Right - S(9), r2.Y + S(9)); });
            else if (muted)
                using (var p = new Pen(Theme.Red, Math.Max(1.6f, s * 1.6f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLine(p, mb.X + S(9), mb.Bottom - S(9), mb.Right - S(9), mb.Y + S(9));
            }

            var info = MicInfo;
            bool canPick = mic != null || host.Snap.Inputs.Count > 0;
            float ih = canPick ? Motion.Tween(this, "bh:micinfo", Hov("micinfo#") || picking ? 1f : 0f, 130f) : 0f;
            float ip = canPick ? BtnPress("micinfo#") : 0f;
            if (Glaze.On) { if (canPick && Hov("micinfo#")) Glaze.Hot(info, S(11), Pressed("micinfo#")); }
            else if (ih > 0.02f)
                Theme.Fill(g, new RectangleF(info.X, info.Y + ip * 0.7f * s, info.Width, info.Height),
                    Color.FromArgb((int)Math.Round(255 * ih), picking ? Theme.Card : Theme.CardHover), S(6));

            var inner = Rectangle.FromLTRB(info.X + S(8), info.Y, info.Right - S(24), info.Bottom);
            if (host.MicTesting && mic != null)
            {
                if (host.MicTestFailed)
                    Ux.Text(g, "Can't open this mic", fSmall, inner, Theme.Dim, L);
                else
                {
                    float th = Math.Max(3, S(5));
                    var t = new RectangleF(inner.X, inner.Y + inner.Height / 2f - th / 2, Math.Max(1, inner.Width), th);
                    Theme.Fill(g, t, Theme.Track, th / 2);
                    float w = t.Width * Math.Max(0, Math.Min(1, micShown));
                    if (w >= 1) Theme.Fill(g, new RectangleF(t.X, t.Y, Math.Max(th, w), th), muted ? Theme.Dim : Theme.Accent, th / 2);
                    if (muted) Ux.Text(g, "muted", fSmall, Rectangle.FromLTRB(inner.X, inner.Y, inner.Right, (int)t.Y - S(1)), Theme.Red, C);
                }
            }
            else
            {
                var line = muted ? new Rectangle(inner.X, inner.Y, inner.Width, inner.Height / 2 + S(1)) : inner;
                Ux.Text(g, mic == null ? "No microphone" : mic.Name, fSmall, line, Theme.Mix(Theme.Sub, Theme.Text, muted ? 1 : .4f + .6f * ih), L);
                if (muted) Ux.Text(g, "Muted", fSub, Rectangle.FromLTRB(inner.X, line.Bottom - S(1), inner.Right, inner.Bottom), Theme.Red, L);
            }
            if (canPick)
                Drawn.Glyph(g, picking ? GChevDown : GChevUp, fIconTiny, new Rectangle(MicChevronX(mic, inner), info.Y, S(16), muted && !host.MicTesting ? info.Height / 2 + S(1) : info.Height), ih > 0.4f ? Theme.Sub : Theme.Dim, C);

            var tb = MicTestBtn;
            bool on = host.MicTesting;
            float th2 = mic != null ? BtnHover("mictest#") : 0f, tp2 = mic != null ? BtnPress("mictest#") : 0f;
            var tbr = new RectangleF(tb.X, tb.Y + tp2 * 0.8f * s, tb.Width, tb.Height);
            if (Glaze.On) { Glaze.Button(this, "mictest", tb, on ? "Stop" : "Test", fSmall, Hov("mictest#") && mic != null, Pressed("mictest#"), false, mic == null, on); return; }
            Theme.Fill(g, tbr, on ? Theme.AccentSoft : Theme.Mix(Theme.Chip, Theme.CardHover, th2), tb.Height / 2f);
            Ux.Text(g, on ? "Stop" : "Test", fSmall, new Rectangle(tb.X, (int)Math.Round(tbr.Y), tb.Width, tb.Height),
                mic == null ? Theme.Dim : on ? Theme.AccentText : Theme.Mix(Theme.Sub, Theme.Text, th2), C);
        }

        const string GChevUp = "\uE70E", GChevDown = "\uE70D", GSettingsGlyph = "\uE713";

        void DrawPicker(Graphics g)
        {
            float enter = Motion.Tween(this, "pickerIn", 1f, 175f);
            float dy = (1f - enter) * S(6);
            var baseR = PickRect;
            var r = new RectangleF(baseR.X, baseR.Y + dy, baseR.Width, baseR.Height);
            Theme.Fill(g, RectangleF.Inflate(r, S(3), S(3)), Theme.Shadow, S(11));
            Surface.DrawCard(g, r, Theme.Card, S(9), s, 1.15f, shadow: true);
            if (Theme.Hairline.IsEmpty) Theme.Stroke(g, r, Theme.Border, S(9), Math.Max(1, s));

            int yOff = (int)Math.Round(dy);
            var list = host.Snap.Inputs;
            if (list.Count == 0)
            {
                var r0 = PickRow(0); r0.Offset(0, yOff);
                Ux.Text(g, "No microphones connected", fSmall, Rectangle.FromLTRB(r0.X + S(14), r0.Y, r0.Right, r0.Bottom), Theme.Dim, L);
            }
            for (int i = 0; i < list.Count; i++)
            {
                var d = list[i];
                var row = PickRow(i); row.Offset(0, yOff);
                bool def = d.Id == host.Snap.DefaultInputId;
                float rh = BtnHover("pick#" + i);
                if (rh > 0.02f) Theme.Fill(g, row, Color.FromArgb((int)Math.Round(255 * rh), Theme.CardHover), S(6));
                var dc = new PointF(row.X + S(14), row.Y + row.Height / 2f);
                if (def) Theme.Disc(g, dc, S(4), Theme.Accent);
                else g.DrawEllipse(Surface.PenOf(rh > 0.5f ? Theme.Sub : Theme.Dim, Math.Max(1, s)), dc.X - S(4), dc.Y - S(4), S(8), S(8));
                Drawn.Glyph(g, Theme.GMic, fIconSmall, new Rectangle(row.X + S(26), row.Y, S(24), row.Height), def ? Theme.AccentText : Theme.Sub, C);
                Ux.Text(g, d.Name, def ? fName : fBody, Rectangle.FromLTRB(row.X + S(56), row.Y, row.Right - (d.Muted ? S(62) : S(12)), row.Bottom), def || rh > 0.5f ? Theme.Text : Theme.Sub, L);
                if (d.Muted) Ux.Text(g, "muted", fSmall, Rectangle.FromLTRB(row.Right - S(56), row.Y, row.Right - S(10), row.Bottom), Theme.AccentText, R);
            }
            var sr = PickSettings; sr.Offset(0, yOff);
            int divY = sr.Y - S(5);
            g.DrawLine(Surface.PenOf(Theme.Border, Math.Max(1, s)), baseR.X + S(12), divY, baseR.Right - S(12), divY);
            float sh = BtnHover("pick#settings");
            if (sh > 0.02f) Theme.Fill(g, sr, Color.FromArgb((int)Math.Round(255 * sh), Theme.CardHover), S(6));
            Drawn.Glyph(g, GSettingsGlyph, fIconTiny, new Rectangle(sr.X + S(26), sr.Y, S(24), sr.Height), sh > 0.5f ? Theme.Text : Theme.Dim, C);
            Ux.Text(g, "Microphone settings", fSmall, Rectangle.FromLTRB(sr.X + S(56), sr.Y, sr.Right - S(10), sr.Bottom), sh > 0.5f ? Theme.Text : Theme.Sub, L);
        }

        // ------------------------------------------------------------ the list
        const TextFormatFlags Keep = TextFormatFlags.PreserveGraphicsClipping;   // text stays inside the list's edges too

        void PaintList(Graphics g, Rectangle clip)
        {
            if (rows.Count == 0) { Ux.Text(g, "No output devices", fBody, new Rectangle(Pad, ListTop, W - Pad * 2, contentH), Theme.Sub, C); return; }
            float glide = Gliding ? Motion.Tween(this, "glide", 1f, GlideMs) : 1f;
            Group picked = glide < 1f ? groups.FirstOrDefault(x => x.Default) : null;
            foreach (var gr in groups)
            {
                if (gr == picked) continue;
                int dy = SlideOf("d|" + gr.D.Id, gr.R.Y, glide);
                PaintGroup(g, gr, dy);
                foreach (var r in rows) if (r.D == gr.D) PaintRow(g, r, dy, clip);
            }
            var line = rows.FirstOrDefault(r => r.K == RK.Others);
            if (line != null) PaintRow(g, line, SlideOf(line.Key, line.R.Y, glide), clip);
            if (picked == null) return;

            // the picked output on its way up, on a solid pane over the rest, growing into its card
            int up = SlideOf("d|" + picked.D.Id, picked.R.Y, glide);
            var pane = new Rectangle(picked.R.X, picked.R.Y + up, picked.R.Width, (int)Math.Round(OtherH + (picked.R.Height - OtherH) * glide));
            var st = g.Save();
            using (Theme.Opaque()) Surface.DrawCard(g, pane, Theme.Card, S(16), s, 1f);
            using (var path = Theme.Round(pane, S(16))) g.SetClip(path, CombineMode.Intersect);
            foreach (var r in rows) if (r.D == picked.D) PaintRow(g, r, up, clip);
            g.Restore(st);
        }

        // how far a row still is from its place
        int SlideOf(string key, int y, float glide) =>
            glide < 1f && glideFrom.TryGetValue(key, out int from) ? (int)Math.Round((from - Top - y) * (1f - glide)) : 0;

        void PaintGroup(Graphics g, Group gr, int dy)
        {
            var b = gr.R; b.Offset(0, dy);
            GraphicsState st = null;
            if (!gr.Clip.IsEmpty) { st = g.Save(); g.IntersectClip(gr.Clip); }
            if (gr.Card) Surface.DrawCard(g, b, gr.Default ? Theme.Card : Theme.CardSoft, S(16), s, gr.Default ? 1f : 0.72f);
            if (carry != null && carry.Live)
            {
                bool over = carry.Over == gr.D.Id;
                var t = RectangleF.Inflate(b, -1, -1);
                Theme.Fill(g, t, Color.FromArgb(over ? 60 : 16, Theme.Accent), S(15));
                Theme.Stroke(g, t, Color.FromArgb(over ? 230 : 90, Theme.Accent), S(15), Math.Max(1f, s * (over ? 1.6f : 1f)));
            }
            if (st != null) g.Restore(st);
        }

        void PaintRow(Graphics g, Row r, int dy, Rectangle clip)
        {
            if (r.R.Bottom + dy < clip.Top || r.R.Top + dy > clip.Bottom) return;
            if (!r.Clip.IsEmpty && (r.Clip.Height <= 0 || r.R.Top >= r.Clip.Bottom)) return;
            GraphicsState st = null;
            if (!r.Clip.IsEmpty) { st = g.Save(); g.IntersectClip(r.Clip); }
            if (dy != 0) r.Move(dy);
            try
            {
                if (r.K == RK.Others) DrawOthers(g, r);
                else if (r.K == RK.Device && r.Default) DrawCurrent(g, r);
                else if (r.K == RK.Device) DrawOther(g, r);
                else if (r.K == RK.App) DrawApp(g, r);
                else Ux.Text(g, "No apps playing", fSmall, Rectangle.FromLTRB(S(54), r.R.Y, r.R.Right, r.R.Bottom), Theme.Dim, L | Keep);
                if (focusVisible && r.Key == focusKey) Surface.DrawFocusRing(g, Rectangle.Inflate(r.R, -S(2), -S(2)), S(13), s, 1f);
            }
            finally
            {
                if (dy != 0) r.Move(-dy);
                if (st != null) g.Restore(st);
            }
        }

        // where the list goes on under a bar it fades out into the page
        void FadeEdges(Graphics g, Rectangle clip)
        {
            int n = S(20);
            float top = Motion.Clamp01(scroll / (float)n), bottom = Motion.Clamp01((contentH - viewH - scroll) / (float)n);
            for (int i = 0; i < n; i++)
            {
                float a = 1f - (i + 0.5f) / n; a = a * a * (3f - 2f * a);
                if (top > 0) Theme.DrawCanvas(g, ClientSize, new Rectangle(0, clip.Top + i, W, 1), Point.Empty, a * top);
                if (bottom > 0) Theme.DrawCanvas(g, ClientSize, new Rectangle(0, clip.Bottom - 1 - i, W, 1), Point.Empty, a * bottom);
            }
        }

        // a hover without an edge: light that is strongest in the middle
        // a round button without a ground of its own: under the glass the same lens as everywhere, row: it lies on a row that is lit too
        void SoftGlow(Graphics g, RectangleF b, float t, string key, bool row = false)
        {
            if (Glaze.On) { if (Hov(key) && drag == null) Glaze.Hot(b, Math.Min(b.Width, b.Height) / 2, Pressed(key), null, key, row); return; }
            if (t <= 0.02f) return;
            float r = Math.Max(b.Width, b.Height) * 0.62f, cx = b.X + b.Width / 2f, cy = b.Y + b.Height / 2f;
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(cx - r, cy - r, 2 * r, 2 * r);
                using (var pb = new PathGradientBrush(path))
                {
                    pb.CenterColor = Color.FromArgb((int)Math.Round((Theme.IsLight ? 34 : 46) * t), Theme.Wash);
                    pb.SurroundColors = new[] { Color.FromArgb(0, Theme.Wash) };
                    pb.Blend = new Blend { Factors = new[] { 0f, 0.35f, 0.85f, 1f }, Positions = new[] { 0f, 0.35f, 0.75f, 1f } };
                    g.FillPath(pb, path);
                }
            }
        }

        // ------------------------------------------------------------ outputs
        void DrawChevron(Graphics g, float cx, float cy, float half, float turn, Color c, float weight)
        {
            if (Glaze.On) { GlassChevron(cx, cy, half, turn, c, weight); return; }
            var st = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform(180f * Motion.Clamp01(turn));
            using (var pen = new Pen(c, Math.Max(1.2f, s * weight)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(pen, new[] { new PointF(-half, -half * 0.52f), new PointF(0, half * 0.52f), new PointF(half, -half * 0.52f) });
            g.Restore(st);
        }

        void DrawOthers(Graphics g, Row r)
        {
            float h = BtnHover(OthersKey + "#fold");
            var c = Theme.Mix(Theme.Dim, Theme.Text, h);
            Ux.Text(g, OthersText(othersCount, expand > 0.5f), fNum, Rectangle.FromLTRB(S(22), r.R.Y, S(320), r.R.Bottom), c, L | Keep);
            DrawChevron(g, S(348), r.R.Y + r.R.Height / 2f, S(4.5f), expand, c, 1.5f);
        }

        void DrawBattery(Graphics g, Row r, Font f)
        {
            if (r.Batt.Width > 0 && r.Batt.Height > 0) BatteryArt.Draw(g, r.Batt, r.D.Battery, r.D.BatteryCharging, f, s);
        }

        // where a device's name is drawn (it ends in "..." when it doesn't fit)
        Rectangle DeviceNameRect(Row r) => r.Default ? Rectangle.FromLTRB(S(54), r.R.Y + S(9), S(292), r.R.Y + S(31)) : Rectangle.FromLTRB(S(54), r.R.Y + S(5), S(186), r.R.Y + S(25));
        // the letters themselves
        Rectangle NameText(Row r) { var n = DeviceNameRect(r); n.Width = Math.Min(n.Width, Ux.TextW(r.D.Name, r.Default ? fCur : fBody) + S(3)); return n; }

        Rectangle AppText(Row r) { var n = r.Text; n.Width = Math.Min(n.Width, Ux.TextW(r.A.Name, fBody) + S(4)); return n; }

        void DrawMute(Graphics g, Row r, float size)
        {
            float mh = BtnHover(r.Key + "#mute"), mp = BtnPress(r.Key + "#mute");
            using (Swell(r.Key + "#mute", r.Mute)) {
            SoftGlow(g, r.Mute, mh, r.Key + "#mute", true);
            Drawn.Draw(g, Theme.VolumeGlyph(r.D.Vol, r.D.Muted), new RectangleF(r.Mute.X, r.Mute.Y + mp * s, r.Mute.Width, r.Mute.Height), r.D.Muted ? Theme.Dim : Theme.Mix(Theme.Sub, Theme.Text, mh), S(size)); }
        }

        void DrawCurrent(Graphics g, Row r)
        {
            var d = r.D;
            Drawn.Draw(g, Theme.DeviceGlyph(d), r.Icon, Theme.AccentText, S(22));
            Ux.Text(g, d.Name, fCur, DeviceNameRect(r), Theme.Text, L | Keep);
            if (r.Sub.Length > 0) Ux.Text(g, r.Sub, fSmall, r.Text, Theme.Sub, L | Keep);
            if (!r.Batt.IsEmpty) DrawBattery(g, r, fSmall);
            Ux.Text(g, Pct(d.Vol), fBig, r.Num, d.Muted ? Theme.Dim : Theme.Text, R | Keep);
            DrawMute(g, r, 18);
            float cap = host.CapOf(d.Id);
            if (cap < 1f)
            {
                float cx = (float)Math.Round(Glaze.KnobX(r.Track, cap, Glaze.KnobW(s, Small(r))));
                CapMark(g, cx, r.Track, S(5), Theme.Sub, Math.Max(1.5f, s * 1.5f));
            }
            DrawSlider(g, r, d.Vol, d.Muted, Theme.Accent, Theme.ThumbOuter, 8f, 0f);
        }

        void CapMark(Graphics g, float cx, RectangleF t, int past, Color c, float w)
        {
            if (Glaze.On) Glaze.Fill(new RectangleF(cx - w / 2, t.Y - past, w, t.Height + 2 * past), c, w / 2);
            else g.DrawLine(Surface.PenOf(c, w), cx, t.Y - past, cx, t.Bottom + past);
        }

        void DrawOther(Graphics g, Row r)
        {
            var d = r.D;
            float hov = Motion.Tween(this, r.Key + ":rh", HovRow(r) && drag == null && !Gliding ? 1f : 0f, 130f);
            if (Glaze.On) RowLight(r, 0);
            else if (hov > 0.02f && !r.Open) Theme.Fill(g, r.R, Color.FromArgb((int)Math.Round(255 * hov), Theme.CardSoft), S(14));
            Drawn.Draw(g, Theme.DeviceGlyph(d), r.Icon, Theme.Mix(Theme.Sub, Theme.Text, hov), S(20));
            Ux.Text(g, d.Name, fBody, DeviceNameRect(r), d.Muted ? Theme.Sub : Theme.Text, L | Keep);
            if (!r.Batt.IsEmpty) DrawBattery(g, r, fSub);
            if (r.Sub.Length > 0) Ux.Text(g, r.Sub, fSub, r.Text, Theme.Dim, L | Keep);
            if (!r.Chip.IsEmpty)
            {
                float ch = BtnHover(r.Key + "#chip");
                var c = Theme.Mix(Theme.Sub, Theme.Text, ch);
                using (Swell(r.Key + "#chip", r.Chip)) {
                if (Glaze.On) Glaze.Fill(r.Chip, GlassKind.Wash(GlassKind.Chosen * ch), r.Chip.Height / 2f);
                else if (ch > .02f) Theme.Fill(g, r.Chip, Color.FromArgb((int)Math.Round((Theme.IsLight ? 24 : 36) * ch), Theme.Wash), r.Chip.Height / 2f);
                Ux.Text(g, ChipText(r.AppCount), fSub, new Rectangle(r.Chip.X + S(9), r.Chip.Y, r.Chip.Width - S(24), r.Chip.Height), c, L & ~TextFormatFlags.EndEllipsis | Keep); }
                DrawChevron(g, r.Chip.Right - S(12), r.Chip.Y + r.Chip.Height / 2f + 0.5f, S(3.2f), Motion.Tween(this, r.Key + ":open", r.Open ? 1f : 0f, 160f), c, 1.2f);
            }
            DrawMute(g, r, 16);
            float cap = host.CapOf(d.Id);
            if (cap < 1f)
            {
                float cx = (float)Math.Round(Glaze.KnobX(r.Track, cap, Glaze.KnobW(s, Small(r))));
                CapMark(g, cx, r.Track, S(4), Theme.Dim, Math.Max(1f, s));
            }
            DrawSlider(g, r, d.Vol, d.Muted, Quiet, Theme.Sub, 5f, 0f);
            Ux.Text(g, Pct(d.Vol), fNum, r.Num, d.Muted ? Theme.Dim : Theme.Sub, R | Keep);
        }

        // ------------------------------------------------------------ the bottom bar
        void DrawBar(Graphics g)
        {
            var b = Bar;
            if (!Glaze.On) Surface.DrawCard(g, b, Theme.CardSoft, S(16), s, 0.85f);
            if (!host.MicOn)
            {
                Theme.DrawLogo(g, new RectangleF(b.X + S(12), b.Y + (b.Height - S(18)) / 2, S(18), S(18)));
                Ux.Text(g, "Echoa", fFooter, new Rectangle(b.X + S(38), b.Y, S(80), b.Height), Theme.Sub, L);
            }
            else DrawMic(g);
            float gh = BtnHover("gear#"), gp = BtnPress("gear#");
            using (Swell("gear#", GearRect)) {
            RoundButton(g, GearRect, GearRect, gh, Theme.Wash, 20, "gear#");
            Drawn.Draw(g, Theme.GSettings, new RectangleF(GearRect.X, GearRect.Y + gp * s, GearRect.Width, GearRect.Height), Theme.Mix(Theme.Sub, Theme.Text, .5f + gh / 2), S(18)); }
        }

        int MicChevronX(DevSnap mic, Rectangle inner) => host.MicTesting || mic == null ? inner.Right + S(2) : Math.Min(inner.Right, inner.X + Ux.TextW(mic.Name, fSmall)) + S(2);

        // ------------------------------------------------------------ a faint light in the cover's own colour, behind it
        Bitmap glowOf;
        Color glowColor;
        void CoverGlow(Graphics g, Rectangle card, Rectangle art, Bitmap cover)
        {
            if (Glaze.On) return;               // the ground has it, and the bar's glass bends it
            if (cover == null || art.IsEmpty) { glowOf = null; return; }
            GlowOf(cover);
            var st = g.Save();
            using (var clip = Theme.Round(card, S(16))) g.SetClip(clip, CombineMode.Intersect);
            float cx = art.X + art.Width / 2f, cy = art.Y + art.Height / 2f, rx = S(120), ry = S(62);
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(cx - rx, cy - ry, 2 * rx, 2 * ry);
                using (var pb = new PathGradientBrush(path)) { pb.CenterColor = Color.FromArgb(Theme.IsLight ? 60 : 78, glowColor); pb.SurroundColors = new[] { Color.FromArgb(0, glowColor) }; g.FillPath(pb, path); }
            }
            g.Restore(st);
        }

        void GlowOf(Bitmap cover)
        {
            if (glowOf != cover)
            {
                glowOf = cover;
                try
                {
                    using (var one = new Bitmap(4, 4, PixelFormat.Format24bppRgb))
                    {
                        using (var og = Graphics.FromImage(one)) { og.InterpolationMode = InterpolationMode.HighQualityBilinear; og.PixelOffsetMode = PixelOffsetMode.Half; og.DrawImage(cover, new Rectangle(0, 0, 4, 4)); }
                        // the most colourful of its parts, not the grey they all make together
                        glowColor = Enumerable.Range(0, 16).Select(i => one.GetPixel(i % 4, i / 4)).OrderByDescending(c => c.GetSaturation() * c.GetBrightness()).First();
                    }
                }
                catch { glowColor = Theme.Accent; }
            }
        }

        void DrawArt(Graphics g, Rectangle gr, Bitmap art, bool listen, bool waiting = false)
        {
            if (Glaze.On && art != null) { Glaze.Image(art, gr, S(8)); return; }
            if (Glaze.On && waiting) { Glaze.Waiting(gr, S(8)); return; }
            if (art != null)
            {
                var st = g.Save();
                using (var path = Theme.Round(gr, S(8))) g.SetClip(path, CombineMode.Intersect);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(art, gr);
                g.Restore(st);
                Ux.Edge(g, gr, S(8), s);
                return;
            }
            Theme.Fill(g, gr, Theme.AccentSoft, S(8));
            if (listen) Icons.Shazam(g, RectangleF.Inflate(gr, -S(9), -S(9)), Theme.AccentText);
            else Drawn.Glyph(g, Theme.GMusic, fIconSmall, gr, Theme.AccentText, C);
        }

        void DrawShazamButton(Graphics g, Rectangle b, float hotT, float pressT)
        {
            var c = new PointF(b.X + b.Width / 2f, b.Y + b.Height / 2f + pressT * 0.8f * s);
            float baseIcon = S(18);
            if (host.ShazamPhase == ShazamPhase.Listening)
            {
                double elapsed = PulseSecondsForTest ?? pulseClock.Elapsed.TotalSeconds;
                var st = ShazamPulse.Evaluate(elapsed);
                // inside the bar and clear of the button before this one
                float most = S(24), least = S(11), reach = .3f + .7f * heard;
                foreach (var ring in new[] { st.Ring0, st.Ring1 })
                {
                    float rr = least + (most - least) * ring.Radius * reach;
                    var at = new RectangleF(c.X - rr, c.Y - rr, 2 * rr, 2 * rr);
                    var col = Color.FromArgb((int)((Theme.IsLight ? 190 : 170) * ring.Alpha), Theme.Accent);
                    if (Glaze.On) Glaze.Line(at, col, rr, Math.Max(1, s));
                    else g.DrawEllipse(Surface.PenOf(col, Math.Max(1, s)), at);
                }
                Icons.Shazam(g, new RectangleF(c.X - baseIcon / 2f, c.Y - baseIcon / 2f, baseIcon, baseIcon), Theme.Accent);
                return;
            }
            SoftGlow(g, b, hotT, "np#shz");
            Icons.Shazam(g, new RectangleF(c.X - baseIcon / 2f, c.Y - baseIcon / 2f, baseIcon, baseIcon), Theme.Mix(Theme.Sub, Theme.Text, hotT));
        }

        void DrawNowPlaying(Graphics g)
        {
            var np = host.ShowNowPlaying ? host.Media : null;
            var nr = NpRect;
            if (!Glaze.On) Surface.DrawCard(g, nr, Theme.CardSoft, S(16), s, 0.85f);
            if ((songCardOpen || cardT > 0) && host.ShazamPhase == ShazamPhase.Found && host.ShazamFound != null) { DrawSongCard(g); return; }
            var buttons = NpLayout(out var info, out var art);
            CoverGlow(g, nr, art, host.ShazamPhase == ShazamPhase.Found ? host.ShazamFound?.Art : np?.Art);
            var phase = host.ShazamPhase;
            var found = phase == ShazamPhase.Found ? host.ShazamFound : null;
            string message = phase == ShazamPhase.Listening ? (host.ShazamWaiting ? "Waiting for music" : "Listening") : phase == ShazamPhase.Message ? host.ShazamMessage ?? "" : null;
            string under = phase == ShazamPhase.Listening ? "Click to stop"
                : message == "Nothing is playing" ? "Start the music first"
                : message == "No answer from Shazam" ? "Check your internet" : "Try again in the chorus";
            if (found != null)
            {
                float fh = BtnHover("np#found");
                if (Glaze.On && Hov("np#found")) Glaze.Hot(buttons.First(kv => kv.Key == "np#found").Value, S(11), Pressed("np#found"));
                else if (fh > 0.02f && !Glaze.On)
                {
                    var fRect = buttons.FirstOrDefault(kv => kv.Key == "np#found").Value;
                    if (!fRect.IsEmpty) Theme.Fill(g, fRect, Color.FromArgb((int)Math.Round(200 * fh), Theme.CardHover), S(6));
                }
                DrawArt(g, art, found.Art, true);
                Ux.Text(g, found.Title, fName, new Rectangle(info.X, nr.Y + S(10), info.Width, S(22)), fh > 0.5f ? Theme.AccentText : Theme.Text, L);
                string line2 = found.Artist;
                if (line2.Length > 0)
                    Ux.Text(g, line2, fSmall, new Rectangle(info.X, nr.Y + S(31), info.Width, S(18)), Theme.Sub, L);
            }
            else if (message != null)
            {
                if (np != null) DrawArt(g, art, np.Art, false, np.ArtWaiting);
                else DrawArt(g, art, null, true);
                if (phase == ShazamPhase.Listening) Sweep(g, art);
                Ux.Text(g, message, fName, new Rectangle(info.X, nr.Y + S(10), info.Width, S(22)), Theme.Text, L);
                Ux.Text(g, under, fSmall, new Rectangle(info.X, nr.Y + S(31), info.Width, S(18)), Theme.Sub, L);
            }
            else if (np != null)
            {
                DrawArt(g, art, np.Art, false, np.ArtWaiting);
                NpLines(np, out string line1, out string line2);
                Ux.Text(g, line1, fName, line2.Length > 0 ? new Rectangle(info.X, nr.Y + S(10), info.Width, S(22)) : info, Theme.Text, L);
                if (line2.Length > 0)
                    Ux.Text(g, line2, fSmall, new Rectangle(info.X, nr.Y + S(31), info.Width, S(18)), Theme.Sub, L);
            }
            else Ux.Text(g, "What song is this?", fSmall, info, Theme.Dim, L);
            foreach (var kv in buttons)
            {
                var b = kv.Value;
                float h = BtnHover(kv.Key), p = BtnPress(kv.Key);
                using (Swell(kv.Key, b))
                switch (kv.Key)
                {
                    case "np#shz": DrawShazamButton(g, b, h, p); break;
                    case "np#yt":
                    case "np#sp":
                    case "np#again":
                        var cr = new RectangleF(b.X, b.Y + p * 0.8f * s, b.Width, b.Height);
                        Theme.Fill(g, cr, Theme.Mix(Theme.Chip, Theme.CardHover, h), S(6));
                        Ux.Text(g, kv.Key == "np#yt" ? "YouTube" : kv.Key == "np#sp" ? "Spotify" : "Try again", fSmall, new Rectangle(b.X, (int)Math.Round(cr.Y), b.Width, b.Height), Theme.Mix(Theme.Sub, Theme.Text, h), C);
                        break;
                    case "np#prev":
                    case "np#play":
                    case "np#next":
                        SoftGlow(g, b, h, kv.Key);
                        if (Glaze.On && kv.Key == "np#play") { GlassPlay(b, np != null && np.Playing, S(20)); break; }
                        string glyph = kv.Key == "np#prev" ? Theme.GPrev : kv.Key == "np#next" ? Theme.GNext : np != null && np.Playing ? Theme.GPause : Theme.GPlay;
                        Drawn.Draw(g, glyph, new RectangleF(b.X, b.Y + p * s, b.Width, b.Height), Theme.Text, S(kv.Key == "np#play" ? 20 : 16) * (1f - 0.06f * p));
                        break;
                }
            }
        }

        // the title without its bracket tags; below it who made it, else the app that plays it
        internal void NpLines(NowPlaying np, out string line1, out string line2)
        {
            line1 = AppNames.Title(np.Title);
            line2 = np.Artist;
            if (line1.Length == 0) { line1 = np.Artist; line2 = ""; }
            if (line2.Length > 0 || np.App.Length == 0) return;
            string app = np.App;
            var a = host.Snap.Devices.SelectMany(d => d.Apps).FirstOrDefault(x => string.Equals(x.Exe, app, StringComparison.OrdinalIgnoreCase) || string.Equals(System.IO.Path.GetFileNameWithoutExtension(x.Exe), app, StringComparison.OrdinalIgnoreCase));
            if (a != null) line2 = a.Name;
        }

        internal string ShazamHoverLabelForTest =>
            !npShown || picking || !Hov("np#shz") ? null
            : host.ShazamPhase == ShazamPhase.Listening ? "Click to stop" : "What song is this?";

        // the cover dims and a slow light goes over it
        void Sweep(Graphics g, Rectangle art)
        {
            if (art.IsEmpty) return;
            float t = (float)((PulseSecondsForTest ?? pulseClock.Elapsed.TotalSeconds) % 2.4 / 2.4);
            float wide = art.Width * .7f, x = art.X - wide + (art.Width + wide) * t;
            if (Glaze.On)
            {
                Glaze.Fill(art, Color.FromArgb(90, Color.Black), S(8));
                Glaze.Glow(new RectangleF(x, art.Y - art.Height * .5f, wide, art.Height * 2), Color.White, .34f, art, S(8));
                return;
            }
            Theme.Fill(g, art, Color.FromArgb(90, Color.Black), S(8));
            var st = g.Save();
            using (var path = Theme.Round(art, S(8))) g.SetClip(path, CombineMode.Intersect);
            using (var light = new LinearGradientBrush(new RectangleF(x, art.Y, wide, art.Height), Color.Transparent, Color.Transparent, 0f))
            {
                light.InterpolationColors = new ColorBlend { Colors = new[] { Color.FromArgb(0, Color.White), Color.FromArgb(80, Color.White), Color.FromArgb(0, Color.White) }, Positions = new[] { 0f, .5f, 1f } };
                g.FillRectangle(light, x, art.Y, wide, art.Height);
            }
            g.Restore(st);
        }

        const TextFormatFlags TitleFlags = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        // beside the card's cover: title, artist, album
        Rectangle SongHead
        {
            get
            {
                var r = SongCardRect;
                int x = r.X + S(14) + SongCardArtPx + S(14);
                return new Rectangle(x, r.Y + S(14), Math.Max(10, r.Right - S(40) - x), SongCardArtPx);
            }
        }

        int TitleLine => TextRenderer.MeasureText("Ag", fCardTitle, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Height;
        bool SongCut(ShazamFind f) => TextRenderer.MeasureText(f.Title, fCardTitle, new Size(SongHead.Width, 10000), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Height > TitleLine * 2 + S(2);

        void DrawSongCard(Graphics g)
        {
            var found = host.ShazamFound;
            if (found == null) return;
            try
            {
                var r = SongCardRect;
                float t = Motion.Clamp01(cardT);
                // tinted by the cover
                var cov = SongCardCover(found);
                if (cov != null) GlowOf(cov);
                if (Glaze.On) { if (cov != null) Glaze.Glow(new RectangleF(r.X - r.Width * .4f, r.Y - r.Height * .8f, r.Width * 1.2f, r.Height * 1.8f), glowColor, (Theme.IsLight ? .22f : .34f) * t, r, BarCorner * s); }
                else if (cov != null) using (var tint = new LinearGradientBrush(r, Color.FromArgb((int)(60 * t), glowColor), Color.FromArgb(0, glowColor), 25f))
                    using (var path = Theme.Round(r, S(16))) g.FillPath(tint, path);

                // the cover grows from the bar's 40 px
                int side = (int)Math.Round(S(40) + (SongCardArtPx - S(40)) * t), inset = (int)Math.Round(S(10) + S(4) * t);
                var artR = new Rectangle(r.X + inset, r.Y + inset, side, side);
                DrawArt(g, artR, cov, true);

                var head = SongHead;
                int tx = artR.Right + S(14), tw = Math.Max(10, head.Right - tx);
                int one = TitleLine, titleH = SongCut(found) || TextRenderer.MeasureText(found.Title, fCardTitle, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width > tw ? one * 2 : one;
                bool hasAlbum = !string.IsNullOrWhiteSpace(found.Album);
                int blockH = titleH + (found.Artist.Length > 0 ? S(22) : 0) + (hasAlbum ? S(19) : 0);
                int ty = artR.Y + Math.Max(0, (artR.Height - blockH) / 2);
                Ux.Text(g, found.Title, fCardTitle, new Rectangle(tx, ty, tw, titleH), Theme.Text, TitleFlags);
                ty += titleH + S(3);
                if (found.Artist.Length > 0) { Ux.Text(g, found.Artist, fBody, new Rectangle(tx, ty, tw, S(19)), Theme.Sub, L); ty += S(21); }
                if (hasAlbum && ty + S(17) <= r.Bottom) Ux.Text(g, found.Album, fSmall, new Rectangle(tx, ty, tw, S(17)), Theme.Dim, L);

                float shown = Motion.Clamp01((t - .55f) / .45f);
                if (shown <= 0) return;
                var closeR = SongCardCloseRect;
                float ch = BtnHover("song#close"), cp = BtnPress("song#close");
                DrawIconHalo(g, closeR, closeR.Width / 2f, ch, cp);
                float cx = closeR.X + closeR.Width / 2f, cy = closeR.Y + closeR.Height / 2f + cp * 0.7f * s, cr = S(4.2f);
                if (Glaze.On) Drawn.Draw(g, "\uE8BB", closeR, Theme.Mix(Theme.Sub, Theme.Text, ch), S(12));
                else using (var pen = new Pen(Theme.Mix(Theme.Sub, Theme.Text, ch), Math.Max(1.5f, s * 1.5f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawLine(pen, cx - cr, cy - cr, cx + cr, cy + cr);
                    g.DrawLine(pen, cx + cr, cy - cr, cx - cr, cy + cr);
                }

                bool yt = host.S.SongYouTube;
                var keys = new[] { yt ? "song#yt" : "song#sp", yt ? "song#sp" : "song#yt", "song#copy" };
                var labels = new[] { yt ? "Open in YouTube" : "Open in Spotify", yt ? "Spotify" : "YouTube", copied ? "Copied" : "Copy" };
                for (int i = 0; i < 3; i++)
                {
                    var br = SongCardBtn(i);
                    float bh = BtnHover(keys[i]), bp = BtnPress(keys[i]);
                    var bRect = new RectangleF(br.X, br.Y + bp * 0.9f * s, br.Width, br.Height);
                    Theme.Fill(g, bRect, i == 0 ? Theme.Mix(Theme.Text, Theme.Sub, bh * .4f) : Theme.Mix(Theme.Chip, Theme.CardHover, bh), br.Height / 2f);
                    Ux.Text(g, labels[i], fSmall, new Rectangle(br.X, (int)Math.Round(bRect.Y), br.Width, br.Height), i == 0 ? Theme.Bg : Theme.Text, C);
                }
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        static string Pct(float v) => ((int)Math.Round(v * 100)).ToString();

        static Color Quiet => Theme.Mix(Theme.Sub, Theme.Text, .5f);     // every slider but the main one

        void DrawApp(Graphics g, Row r)
        {
            var a = r.A;
            if (carry != null && carry.Live && carry.Key == r.Key)
            {
                Theme.Fill(g, Rectangle.Inflate(r.R, -S(6), -S(2)), Theme.CardSoft, S(10));   // its place, while it is in the hand
                return;
            }
            if (Glaze.On) RowLight(r, S(6));
            float ih = BtnHover(r.Key + "#icon"), ip = BtnPress(r.Key + "#icon");
            using (Swell(r.Key + "#icon", r.Icon)) {
            SoftGlow(g, Rectangle.Inflate(r.Icon, S(2), S(2)), ih, r.Key + "#icon", true);
            var iconR = new Rectangle(r.Icon.X, r.Icon.Y + (int)Math.Round(ip * s), r.Icon.Width, r.Icon.Height);
            DrawAppIcon(g, a, iconR, r.Default ? Theme.Card : r.Open ? Theme.CardSoft : Theme.Bg); }
            Ux.Text(g, a.Name, fBody, r.Text, a.Muted ? Theme.Dim : a.Active ? Theme.Text : Theme.Sub, L | Keep);
            if (a.Note != null) Ux.Text(g, a.Note, fSub, new Rectangle(S(54), r.R.Y + AppH - S(5), S(304), NoteH), Theme.AccentText, L | Keep);
            levels.TryGetValue(a.Key, out float live);
            DrawSlider(g, r, a.Vol, a.Muted, Quiet, r.Default ? Theme.Mix(Theme.Sub, Theme.Text, 0.7f) : Theme.Sub, 5f, r.Default ? live : 0f);
            Ux.Text(g, Pct(a.Vol), fNum, r.Num, a.Muted ? Theme.Dim : Theme.Sub, R | Keep);
        }

        void DrawAppIcon(Graphics g, AppSnap a, Rectangle iconR, Color under)
        {
            // muted: the crossed speaker instead of the icon, its name is beside it
            if (a.Muted) Drawn.Draw(g, Theme.GMute, iconR, Theme.Sub, S(18));
            else if (a.Icon != null && Glaze.On) Glaze.Image(a.Icon, iconR, 0, 1);
            else if (a.Icon != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(a.Icon, iconR);
            }
            else Drawn.Draw(g, a.System ? Theme.GSystem : Theme.GApp, iconR, Theme.Sub, S(18));
            if (a.OutputId != null)
            {
                // this app was moved to another output: a small arrow in the bottom right corner of its icon
                var oc = new PointF(iconR.Right, iconR.Bottom);
                using (Theme.Opaque()) Theme.Disc(g, oc, S(5), under);
                float u = Math.Max(.8f, .75f * s);
                void Arrow(Graphics g2, PointF o, Color c)
                {
                    var pen = Surface.PenOf(c, Math.Max(1f, s * 1.3f));
                    g2.DrawLine(pen, o.X - 3 * u, o.Y, o.X + 3 * u, o.Y);
                    g2.DrawLines(pen, new[] { new PointF(o.X + 0.5f * u, o.Y - 2.5f * u), new PointF(o.X + 3 * u, o.Y), new PointF(o.X + 0.5f * u, o.Y + 2.5f * u) });
                }
                if (Glaze.On) Glaze.Art("moved", new RectangleF(oc.X - S(5), oc.Y - S(5), S(10), S(10)), Theme.AccentText, (g2, r2) => Arrow(g2, new PointF(r2.X + r2.Width / 2, r2.Y + r2.Height / 2), Color.White));
                else Arrow(g, oc, Theme.AccentText);
            }
        }

        // the app in the hand: its icon and name on a small solid pane beside the pointer
        void DrawCarried(Graphics g)
        {
            var c = carry;
            var b = new Rectangle(c.At.X - c.Grip.X, c.At.Y - c.Grip.Y, S(48) + Math.Min(S(134), Ux.TextW(c.A.Name, fBody)) + S(14), AppH);
            using (Theme.Opaque())
            {
                Theme.Fill(g, RectangleF.Inflate(b, S(3), S(3)), Theme.Shadow, S(13));
                Surface.DrawCard(g, b, Theme.CardHover, S(10), s, 1.2f, shadow: true);
                Theme.Stroke(g, b, c.Over != null ? Theme.Accent : Theme.Border, S(10), Math.Max(1f, s));
            }
            DrawAppIcon(g, c.A, new Rectangle(b.X + S(14), b.Y + (b.Height - S(20)) / 2, S(20), S(20)), Theme.CardHover);
            Ux.Text(g, c.A.Name, fBody, Rectangle.FromLTRB(b.X + S(44), b.Y, b.Right - S(8), b.Bottom), Theme.Text, L);
        }

        // the main output has the full knob, the rows under it a smaller one
        static bool Small(Row r) => !(r.K == RK.Device && r.Default);

        // One slider: the line, its filled part, the live level inside that, and a plain round knob.
        void DrawSlider(Graphics g, Row r, float v, bool muted, Color fill, Color knob, float knobR, float live)
        {
            if (Glaze.On) { GlassSlider(r, v, muted, fill, live); return; }
            bool pressed = drag != null && drag.Key == r.Key, hot = Hov(r.Key + "#slider");
            float hovT = Motion.Clamp01(Motion.Spring(this, r.Key + ":sh", hot || pressed ? 1f : 0f, 34f));
            float pressT = Motion.Tween(this, r.Key + ":sp", pressed ? 1f : 0f, 80f);
            float muteT = Motion.Tween(this, r.Key + ":sm", muted ? 1f : 0f, 130f);
            v = Motion.Clamp01(v);
            var t = r.Track;
            if (hovT > 0.5f) t = new RectangleF(t.X, t.Y - 1, t.Width, t.Height + 2);   // a pixel thicker each side under the pointer
            float x = Glaze.KnobX(t, v, Glaze.KnobW(s, Small(r))), cy = t.Y + t.Height / 2f;
            var quiet = Theme.Mix(Theme.Track, Theme.Dim, 0.45f);
            Theme.Fill(g, t, Theme.Track, t.Height / 2f);
            Theme.Fill(g, new RectangleF(t.X, t.Y, Math.Max(t.Height, x - t.X), t.Height), Theme.Mix(fill, quiet, muteT), t.Height / 2f);
            float lit = (x - t.X) * Motion.Clamp01(live) * (1f - muteT);
            if (lit >= t.Height) Theme.Fill(g, new RectangleF(t.X, t.Y, lit, t.Height), Theme.Text, t.Height / 2f);
            float k = (knobR + 0.8f * hovT - 0.4f * pressT) * s;
            if (Theme.IsLight) Theme.Disc(g, new PointF(x, cy), k + Math.Max(1f, s * 0.8f), Theme.ThumbEdge);
            Theme.Disc(g, new PointF(x, cy), k, Theme.Mix(knob, Theme.Dim, muteT));
        }
    }

    // a small battery drawn as one, with the percentage beside it
    static class BatteryArt
    {
        public static void Draw(Graphics g, Rectangle b, int percent, bool charging, Font f, float s)
        {
            int S(float v) => (int)Math.Round(v * s);
            int pct = Math.Min(100, percent);
            Color tone = pct <= 15 ? Theme.Red : pct <= 25 ? Theme.Amber : Theme.Sub;
            int w = S(18), h = S(9), x = b.X, y = b.Y + (b.Height - h) / 2;
            float line = Math.Max(1f, (float)Math.Floor(s));
            var body = new RectangleF(x + line / 2, y + line / 2, w - line, h - line);
            if (Glaze.On) Glaze.Line(body, tone, S(2.5f), line);
            else using (var p = Surface.RoundPath(body, S(2.5f))) g.DrawPath(Surface.PenOf(tone, line), p);
            Theme.Fill(g, new RectangleF(x + w + 1, y + h / 3f, Math.Max(1f, S(1.5f)), h / 3f), tone, 1);
            float inX = x + 2 * line, inW = (w - 4 * line) * pct / 100f;
            if (Glaze.On) Glaze.Fill(new RectangleF(inX, y + 2 * line, Math.Max(1f, inW), h - 4 * line), tone, 1);
            else g.FillRectangle(Surface.Brush(tone), inX, y + 2 * line, Math.Max(1f, inW), h - 4 * line);
            int tx = x + S(24);
            if (charging)
            {
                float bw = S(6), bh = S(10), x0 = tx, y0 = b.Y + (b.Height - bh) / 2f;
                if (Glaze.On) Glaze.Art("bolt", new RectangleF(x0, y0, bw, bh), Theme.Text, (g2, r2) => g2.FillPolygon(Brushes.White, Bolt(r2.X, r2.Y, bw, bh)));
                else g.FillPolygon(Surface.Brush(Theme.Text), Bolt(x0, y0, bw, bh));
                tx += S(8);
            }
            Ux.Text(g, pct + "%", f, Rectangle.FromLTRB(tx, b.Y, b.Right + S(4), b.Bottom), tone, Ux.L | TextFormatFlags.PreserveGraphicsClipping);
        }

        static PointF[] Bolt(float x0, float y0, float bw, float bh) => new[]
        {
            new PointF(x0 + bw * 0.62f, y0), new PointF(x0, y0 + bh * 0.58f), new PointF(x0 + bw * 0.46f, y0 + bh * 0.58f),
            new PointF(x0 + bw * 0.36f, y0 + bh), new PointF(x0 + bw, y0 + bh * 0.38f), new PointF(x0 + bw * 0.54f, y0 + bh * 0.38f),
        };
    }
}
