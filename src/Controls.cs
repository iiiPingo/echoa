using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Echoa
{
    // Tactile custom controls for the main window.
    static class Ux
    {
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string idList);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
        static readonly List<WeakReference> themed = new List<WeakReference>();
        // native scrollbars: dark on Dark/OLED, normal on Light (Ux.Retheme swaps them live)
        public static void Dark(Control c)
        {
            themed.Add(new WeakReference(c));
            c.HandleCreated += (o, e) => ApplyScrollTheme(c);
        }
        static void ApplyScrollTheme(Control c)
        {
            try { if (c.IsHandleCreated) SetWindowTheme(c.Handle, Theme.IsLight ? "Explorer" : "DarkMode_Explorer", null); } catch { }
        }
        public static void Retheme()
        {
            themed.RemoveAll(w => !(w.Target is Control));
            foreach (var w in themed) if (w.Target is Control c) { ApplyScrollTheme(c); c.Invalidate(true); }
        }
        // a 1px edge on OLED and Light (Dark has none)
        public static void Edge(Graphics g, RectangleF r, float rad, float s)
        {
            if (Theme.Hairline.IsEmpty || Glaze.On) return;
            Theme.Stroke(g, new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), Theme.Hairline, rad, Math.Max(1, s));
        }
        public static void Cue(TextBox b, string text) { try { if (b.IsHandleCreated) SendMessage(b.Handle, 0x1501, (IntPtr)1, text); } catch { } }
        public const TextFormatFlags L = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        public const TextFormatFlags R = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        public const TextFormatFlags C = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        // Vertically centred text, centred by its capitals (2.0). GDI centres the font's whole line box, and Lexend's line box
        // on Windows (usWinAscent 1200, usWinDescent 390) puts the capitals about 0.055 em below the middle, so text sat low in
        // buttons, rows and pills. Every centred single line goes through here and is lifted by that amount.
        public static int TextW(string text, Font f) => string.IsNullOrEmpty(text) ? 0 : Glaze.Measured(text, f);
        // true when the text is wider than the room it is drawn in (so it ends in "...") and the full text deserves a tooltip
        public static bool Cut(string text, Font f, int width) => width > 0 && TextW(text, f) > width;
        // for text Windows draws itself (tray tooltip): cut to a number of characters with an ellipsis
        public static string Ellipsize(string text, int max) => text == null || text.Length <= max ? text : text.Substring(0, Math.Max(0, max - 1)).TrimEnd() + "\u2026";

        public static void Text(IDeviceContext dc, string text, Font f, Rectangle r, Color c, TextFormatFlags flags)
        {
            if (Glaze.On) { Glaze.Text(text, f, r, c, flags); return; }
            if ((flags & TextFormatFlags.VerticalCenter) != 0 && (flags & TextFormatFlags.WordBreak) == 0 && f != null)
            {
                float dpi = dc is Graphics g ? g.DpiY : 96f;
                int lift = CapLift(f, dpi);
                if (lift != 0) r = new Rectangle(r.X, r.Y - lift, r.Width, r.Height);
            }
            TextRenderer.DrawText(dc, text, f, r, c, flags);
        }

        static readonly Dictionary<string, float> liftEm = new Dictionary<string, float>();

        // pixels to move a centred line up so its capitals' middle sits on the box's middle
        public static int CapLift(Font f, float dpi)
        {
            float em = LiftEm(f);
            float emPx = Theme.EmPx(f, dpi);
            return (int)Math.Round(em * emPx, MidpointRounding.AwayFromZero);
        }

        internal static float LiftEm(Font f)
        {
            string key = f.FontFamily.Name + "|" + (int)f.Style;
            lock (liftEm)
            {
                if (liftEm.TryGetValue(key, out var v)) return v;
                try
                {
                    var st = f.FontFamily.IsStyleAvailable(f.Style) ? f.Style : FontStyle.Regular;
                    float e = f.FontFamily.GetEmHeight(st), a = f.FontFamily.GetCellAscent(st), d = f.FontFamily.GetCellDescent(st);
                    // capitals are 0.70 em tall in Lexend and Segoe UI alike; clamp so an odd font can't jump around
                    v = e > 0 ? Math.Max(0f, Math.Min(0.12f, (a - 0.35f * e - (a + d) / 2f) / e)) : 0f;
                }
                catch { v = 0f; }
                liftEm[key] = v;
                return v;
            }
        }
    }

    abstract class EchoaControl : Control
    {
        protected readonly float s;
        protected EchoaControl(float scale)
        {
            s = scale;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        protected int S(float v) => (int)Math.Round(v * s);

        // On the stage the control itself paints only what lies behind it, and the same drawing code says what the stage shows.
        protected abstract void Draw(PaintEventArgs e);
        protected sealed override void OnPaint(PaintEventArgs e) { if (GlassHost.Shows(this)) Theme.Back(e.Graphics, this); else Draw(e); }
        internal void Compose() => Draw(new PaintEventArgs(Glaze.Nowhere, ClientRectangle));
        public new void Invalidate() { if (!GlassHost.Wake(this)) base.Invalidate(); }
        protected override void OnInvalidated(InvalidateEventArgs e) { base.OnInvalidated(e); GlassHost.Wake(this); }

        // the focus ring shows only when the keyboard moved the focus here (see FocusRing)
        protected bool Ring => FocusRing.Show(this);
        public bool TakesFocus { get => GetStyle(ControlStyles.Selectable); set { SetStyle(ControlStyles.Selectable, value); TabStop = value; } }
    }

    class DarkBox : Panel
    {
        public readonly TextBox Box;
        readonly float s;
        bool hover;
        public DarkBox(float scale)
        {
            s = scale;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            Box = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Field, ForeColor = Theme.Text, Font = Theme.Ui(10f), AutoSize = false };
            Box.GotFocus += (o, e) => Invalidate();
            Box.LostFocus += (o, e) => Invalidate();
            Box.MouseEnter += (o, e) => { hover = true; Invalidate(); };
            Box.MouseLeave += (o, e) => { hover = false; Invalidate(); };
            Controls.Add(Box);
        }
        int S(float v) => (int)Math.Round(v * s);
        protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); if (Box == null) return; int tall = StageField.Tall(Box.Font); Box.SetBounds(S(14), (Height - tall) / 2 - Ux.CapLift(Box.Font, 96), Math.Max(1, Width - S(28)), tall); }
        public new void Invalidate() { if (!GlassHost.Wake(this)) base.Invalidate(); }
        protected override void OnInvalidated(InvalidateEventArgs e) { base.OnInvalidated(e); GlassHost.Wake(this); }

        // On the stage: the real text box still takes the keys, but shows nothing itself (what it shows would be in the picture
        // behind the glass), and this passes the mouse on to it.
        StageField field;
        /// <summary>What an empty box stands for. Windows draws it when it paints the box itself, the stage draws it here.</summary>
        public string Hint { get => hint; set { value = value ?? ""; if (value == hint) return; hint = value; Ux.Cue(Box, hint); Invalidate(); } }
        string hint = "";
        internal void Hide(bool on)
        {
            Box.Region = on ? new Region(Rectangle.Empty) : null;
            Cursor = on ? Cursors.IBeam : Cursors.Default;
        }
        internal void Compose()
        {
            if (field == null) field = new StageField(Box, Invalidate);
            float u = s, focusT = Glaze.S(this, "f", Box.Focused ? 1 : 0, 18, 1);
            var r = new RectangleF(S(2), S(2), Width - S(4), Height - S(4));
            Glaze.Control(r, r.Height / 2, focusT);
            if (focusT > .01f) Glaze.Line(r, Color.FromArgb((int)(120 * focusT), Theme.Accent), r.Height / 2, Math.Max(1, 1.2f * u));
            if (hover && !Box.Focused) Glaze.Hot(r, r.Height / 2, false);
            var was = Glaze.Frame.Part;
            Glaze.Frame.Part = this;
            if (Hint.Length > 0 && Box.TextLength == 0) Glaze.Text(Hint, Box.Font, Box.Bounds, Theme.Dim, Ux.L);
            field.Compose(Glaze.Frame, Glaze.Layer, "b", Glaze.M(Box.Bounds), Glaze.Alpha, u);
            Glaze.Frame.Part = was;
        }
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !GlassHost.Shows(this)) return;
            int x = Math.Max(0, Math.Min(Box.Width - 1, e.X - Box.Left)), y = Math.Max(0, Math.Min(Box.Height - 1, e.Y - Box.Top));
            Box.Focus();
            SendMessage(Box.Handle, e.Clicks == 2 ? 0x203 : 0x201, (IntPtr)1, (IntPtr)((y << 16) | (x & 0xFFFF)));      // it takes the mouse itself until the button is let go
        }
        protected override void Dispose(bool disposing) { if (disposing) field?.Dispose(); base.Dispose(disposing); }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.Back(g, this);
            if (GlassHost.Shows(this)) return;
            float focusT = Motion.Tween(this, "focus", Box.Focused ? 1f : 0f, 140f);
            float hovT = Motion.Tween(this, "hov", hover ? 1f : 0f, 130f);
            float inset = Math.Max(2f, 2f * s);
            var r = new RectangleF(inset, inset, Width - inset * 2f - 0.5f, Height - inset * 2f - 0.5f);
            Color fill = Theme.Mix(Theme.Field, Theme.CardHover, 0.25f * hovT * (1f - focusT));
            Theme.Fill(g, r, fill, S(6));
            Theme.Stroke(g, r, Theme.Mix(Theme.Border, Theme.Sub, 0.35f * hovT), S(6), Math.Max(1f, s));
            Surface.DrawFocusRing(g, r, S(6), s, focusT);
        }
        protected override void OnClick(EventArgs e) { base.OnClick(e); if (!Box.Focused) Box.Focus(); }
    }

    // Apple/iOS-style spring-sliding toggle switch with mid-flight thumb stretch and luminous accent fill.
    class Toggle : EchoaControl
    {
        bool on, hover, down;
        readonly Font fHint;
        public event Action Changed;
        public string Hint;
        public Toggle(string text, float scale) : base(scale)
        {
            Text = text;
            Font = Theme.Ui(10f);
            fHint = Theme.Ui(8.75f);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.Selectable, true);
            Height = S(28);
        }
        public bool On { get => on; set { if (on != value) { on = value; Invalidate(); } } }
        const TextFormatFlags HintFlags = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        // the height that shows the whole hint at this width (it wraps onto as many lines as it needs)
        public int HeightFor(int width)
        {
            if (Hint == null) return S(32);
            var sz = TextRenderer.MeasureText(Hint, fHint, new Size(Math.Max(1, width - S(64)), 10000), HintFlags);
            return S(24) + Math.Max(fHint.Height, sz.Height) + S(4);
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; if (!Capture) { down = false; hand = null; } Invalidate(); }
        // the knob can be dragged across; let go, it takes the nearer side
        float? hand;
        int from;
        bool dragged;
        RectangleF Pill => new RectangleF(Width - S(46), (Height - S(24)) / 2, S(44), S(24));
        internal RectangleF PillForTest => Pill;
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); dragged = false; if (e.Button == MouseButtons.Left && Enabled) { down = true; from = e.X; Invalidate(); } }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!down || hand == null && Math.Abs(e.X - from) < S(5)) return;
            dragged = true;
            hand = Motion.Clamp01((e.X - Pill.X - Pill.Height / 2) / Math.Max(1, Pill.Width - Pill.Height));
            Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!down) return;
            bool want = hand > .5f, moved = hand != null;
            down = false; hand = null;
            Invalidate();
            if (moved && want != on) { Focus(); On = want; Changed?.Invoke(); }
        }
        protected override void OnClick(EventArgs e) { base.OnClick(e); if (dragged) { dragged = false; return; } Focus(); if (!Enabled) return; On = !On; Changed?.Invoke(); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { On = !On; Changed?.Invoke(); e.Handled = true; }
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void Draw(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.Back(g, this);
            if (Glaze.On)
            {
                var at = Pill;
                Glaze.Switch(this, at, on, down && Enabled, !Enabled, hand);
                if (Ring) Surface.DrawFocusRing(g, RectangleF.Inflate(at, S(2), S(2)), at.Height, s, 1);
                float lit = Glaze.S(this, "h", hover && Enabled ? 1 : 0, 18, 1);
                var words = new Rectangle(0, Hint != null ? 0 : (Height - S(24)) / 2, Math.Max(0, Width - S(64)), S(24));
                Ux.Text(g, Text, Font, words, Enabled ? Color.FromArgb((int)(255 * (.88f + .12f * lit)), Theme.Text) : Theme.Dim, Ux.L);
                if (Hint != null) Ux.Text(g, Hint, fHint, new Rectangle(0, words.Bottom, words.Width, Math.Max(0, Height - words.Bottom)), Theme.Sub, HintFlags);
                return;
            }

            float t = Motion.Spring(this, "on", on ? 1f : 0f, 34f, out float vel);
            float hovT = Motion.Tween(this, "hov", hover && Enabled ? 1f : 0f, 130f);
            float pressT = Motion.Tween(this, "press", down && Enabled ? 1f : 0f, 80f);
            float focusT = Motion.Tween(this, "focus", Ring ? 1f : 0f, 130f);

            var pill = Pill;
            float rad = pill.Height / 2f;

            // Off-track base
            if (t < 0.99f)
            {
                // a sunken well, a little lighter under the pointer
                Theme.Well(g, pill, rad, s);
                if (Enabled && hovT > 0.01f) Theme.Fill(g, pill, Color.FromArgb((int)Math.Round(255 * 0.55f * hovT), Theme.CardSoft), rad);
            }
            // Luminous accent on-track crossfade
            if (t > 0.01f)
            {
                Color acc = !Enabled ? Theme.Dim : Color.FromArgb((int)Math.Round(255 * Motion.Clamp01(t)), Theme.Accent);
                if (t >= 0.98f && Enabled)
                    Surface.DrawAccentFill(g, pill, Theme.Accent, rad, s, hovT, pressT);
                else
                    Theme.Fill(g, pill, acc, rad);
            }
            if (focusT > 0.01f)
                Surface.DrawFocusRing(g, pill, rad, s, focusT);

            // Thumb with subtle horizontal stretch mid-flight or while pressed
            float baseD = (15.5f + 0.5f * t) * s;
            float speedStretch = Math.Min(1f, Math.Abs(vel) / 9f);
            float extraW = (2.6f * speedStretch + 2.2f * pressT) * s;
            float kw = baseD + extraW;
            float kh = baseD - 0.35f * speedStretch * s;
            float pad = 3.2f * s;
            float minX = pill.X + pad;
            float maxX = pill.Right - pad - kw;
            float kx = minX + (maxX - minX) * Motion.Clamp01(t);
            float ky = pill.Y + (pill.Height - kh) / 2f;
            var knobR = new RectangleF(kx, ky, kw, kh);

            // Tactile thumb shadow + crisp ivory/ink fill
            if (Enabled)
            {
                var shR = new RectangleF(knobR.X, knobR.Y + 0.85f * s, knobR.Width, knobR.Height);
                Theme.Fill(g, shR, Color.FromArgb(Theme.IsLight ? 38 : 72, 0, 0, 0), kh / 2f);
            }
            Color offKnob = !Enabled ? Theme.Dim : Theme.IsLight ? Color.FromArgb(253, 251, 248) : Color.FromArgb(215, 215, 218);
            Color onKnob = !Enabled ? Theme.Sub : Surface.ContrastRatio(Theme.Accent, Theme.KnobOn) >= 2.2 ? Theme.KnobOn : Theme.Ink;
            Color knobCol = Theme.Mix(offKnob, onKnob, Motion.Clamp01(t));
            Theme.Fill(g, knobR, knobCol, kh / 2f);
            if (Theme.IsLight && t < 0.5f)
                Theme.Stroke(g, knobR, Color.FromArgb((int)(70 * (1f - t)), 30, 24, 16), kh / 2f, 1f);

            var tr = new Rectangle(0, Hint != null ? 0 : (Height - S(24)) / 2, Math.Max(0, Width - S(64)), S(24));
            Ux.Text(g, Text, Font, tr, Enabled ? ForeColor : Theme.Dim, Ux.L);
            if (Hint != null)
                Ux.Text(g, Hint, fHint, new Rectangle(0, tr.Bottom, tr.Width, Math.Max(0, Height - tr.Bottom)), Theme.Sub, HintFlags);
        }
        protected override void Dispose(bool disposing) { if (disposing) { Font.Dispose(); fHint.Dispose(); } base.Dispose(disposing); }
    }

    class FlatBtn : EchoaControl
    {
        public bool Primary;
        bool hover, down;
        public FlatBtn(string text, float scale, bool primary = false) : base(scale)
        {
            Text = text;
            Primary = primary;
            Font = primary ? Theme.UiSemi(10f) : Theme.Ui(10f);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.Selectable, true);
            Size = new Size(S(120), S(32));
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = down = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left && Enabled) { down = true; Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void Draw(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.Back(g, this);
            if (Glaze.On)
            {
                var at = new RectangleF(S(1), S(1), Width - S(2), Height - S(2));
                Glaze.Button(this, "", at, Text, Font, hover, down, Primary, !Enabled);
                if (Ring && Enabled) Surface.DrawFocusRing(g, at, at.Height / 2, s, 1);
                return;
            }

            float hovT = Motion.Tween(this, "hov", hover && Enabled ? 1f : 0f, 130f);
            float pressT = Motion.Tween(this, "press", down && Enabled ? 1f : 0f, 80f);
            float focusT = Motion.Tween(this, "focus", Ring && Enabled ? 1f : 0f, 130f);

            float dy = pressT * Math.Max(1f, 1f * s);
            float pad = Math.Max(1f, 1.5f * s);
            var r = new RectangleF(pad, pad + dy, Width - pad * 2f, Height - pad * 2f - Math.Max(1f, s));
            Color fg;
            if (!Enabled)
            {
                Theme.Fill(g, r, Theme.CardSoft, S(6));
                Ux.Edge(g, r, S(6), s);
                fg = Theme.Dim;
            }
            else if (Primary)
            {
                Surface.DrawAccentFill(g, r, Theme.Accent, S(6), s, hovT, pressT);
                fg = Theme.Ink;
            }
            else
            {
                Color baseFill = Theme.Mix(Theme.Mix(Theme.Card, Theme.CardHi, hovT), Theme.CardHover, 0.6f * pressT);
                Surface.DrawCard(g, r, baseFill, S(6), s, 1f - 0.5f * pressT, shadow: pressT < 0.5f);
                fg = Theme.Text;
            }
            if (focusT > 0.01f) Surface.DrawFocusRing(g, r, S(6), s, focusT);
            var textRect = new Rectangle((int)Math.Round(r.X), (int)Math.Round(r.Y), (int)Math.Round(r.Width), (int)Math.Round(r.Height));
            Ux.Text(g, Text, Font, textRect, fg, Ux.C);
        }
    }

    // Elevated custom drop-down field opening Echoa's spring-gliding menu.
    class DarkCombo : EchoaControl
    {
        public readonly List<object> Items = new List<object>();
        public event EventHandler SelectedIndexChanged;
        int index = -1;
        bool hover, down;
        ContextMenuStrip menu;

        public DarkCombo(float scale) : base(scale)
        {
            Font = Theme.Ui(10f);
            Height = S(34);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.Selectable, true);
        }

        public bool DroppedDown => menu != null && menu.Visible;

        public int SelectedIndex
        {
            get => index;
            set
            {
                int v = value < -1 || value >= Items.Count ? -1 : value;
                Invalidate();   // the list may have been refilled, so the same index can be a different device
                if (v == index) return;
                index = v;
                SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public object SelectedItem => index >= 0 && index < Items.Count ? Items[index] : null;

        void Open()
        {
            if (!Enabled || Items.Count == 0 || DroppedDown) return;
            Focus();
            menu?.Dispose();
            menu = Menus.Make(Font);
            for (int i = 0; i < Items.Count; i++)
            {
                int k = i;
                var it = new ToolStripMenuItem(Items[i].ToString()) { ForeColor = Theme.Text, Checked = i == index, AutoSize = false, Size = new Size(Width - menu.Padding.Horizontal, S(32)) };
                it.Click += (o, e) => SelectedIndex = k;
                menu.Items.Add(it);
            }
            menu.Closed += (o, e) => Invalidate();
            menu.Show(this, new Point(0, Height + S(4)));
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = down = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left && Enabled) { down = true; Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; if (e.Button == MouseButtons.Left) Open(); else Invalidate(); }
        protected override bool IsInputKey(Keys k) => k == Keys.Up || k == Keys.Down || base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!Enabled) return;
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter || (e.Alt && e.KeyCode == Keys.Down)) { Open(); e.Handled = true; }
            else if (e.KeyCode == Keys.Down && index < Items.Count - 1) { SelectedIndex = index + 1; e.Handled = true; }
            else if (e.KeyCode == Keys.Up && index > 0) { SelectedIndex = index - 1; e.Handled = true; }
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        protected override void Draw(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.Back(g, this);

            bool open = DroppedDown;
            if (Glaze.On)
            {
                var at = new RectangleF(S(1), S(1), Width - S(2), Height - S(2));
                Glaze.Button(this, "", at, null, Font, hover, down, false, !Enabled, open);
                Ux.Text(g, SelectedItem?.ToString() ?? "", Font, new Rectangle(S(16), 0, Width - S(52), Height), Enabled ? Theme.Text : Theme.Dim, Ux.L);
                int turn = (int)Math.Round(Glaze.S(this, "open", open ? 1 : 0, 19, .68f) * 18);
                Glaze.Art("chev" + turn, new RectangleF(Width - S(30), (Height - S(16)) / 2, S(16), S(16)), Enabled ? Theme.Sub : Theme.Dim, (g2, r2) =>
                {
                    g2.TranslateTransform(r2.X + r2.Width / 2, r2.Y + r2.Height / 2); g2.RotateTransform(turn * 10);
                    using (var p = new Pen(Color.White, Math.Max(1.4f, s * 1.5f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                        g2.DrawLines(p, new[] { new PointF(-4.2f * s, -2.2f * s), new PointF(0, 2.2f * s), new PointF(4.2f * s, -2.2f * s) });
                });
                if (Ring && Enabled) Surface.DrawFocusRing(g, at, at.Height / 2, s, 1);
                return;
            }
            float hovT = Motion.Tween(this, "hov", (hover || open) && Enabled ? 1f : 0f, 130f);
            float pressT = Motion.Tween(this, "press", down && Enabled ? 1f : 0f, 80f);
            float focusT = Motion.Tween(this, "focus", (open || Ring) && Enabled ? 1f : 0f, 140f);
            float openRot = Motion.Spring(this, "open", open ? 1f : 0f, 32f);

            float inset = Math.Max(1.5f, 1.5f * s);
            var r = new RectangleF(inset, inset + pressT * s * 0.6f, Width - inset * 2f, Height - inset * 2f - s * 0.6f);
            if (!Enabled)
            {
                Theme.Fill(g, r, Theme.CardSoft, S(6));
                Ux.Edge(g, r, S(6), s);
            }
            else
            {
                Color fill = Theme.Mix(Theme.Field, Theme.CardHover, 0.65f * hovT);
                Surface.DrawCard(g, r, fill, S(6), s, 0.9f);
                if (Theme.Hairline.IsEmpty) Theme.Stroke(g, r, Theme.Border, S(6), Math.Max(1f, s));
            }
            Surface.DrawFocusRing(g, r, S(6), s, focusT);

            string text = SelectedItem?.ToString() ?? "";
            int ry = (int)Math.Round(r.Y), rh = (int)Math.Round(r.Height);
            Ux.Text(g, text, Font, new Rectangle(S(12), ry, Width - S(48), rh), Enabled ? Theme.Text : Theme.Dim, Ux.L);

            // Crisp vector chevron rotating smoothly when open
            float cx = Width - S(20), cy = r.Y + r.Height / 2f, a = S(4.2f), hh = S(2.2f);
            var st = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform(180f * openRot);
            using (var p = new Pen(Enabled ? Theme.Sub : Theme.Dim, Math.Max(1.4f, s * 1.5f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(p, new[] { new PointF(-a, -hh), new PointF(0, hh), new PointF(a, -hh) });
            g.Restore(st);
        }

        protected override void Dispose(bool disposing) { if (disposing) menu?.Dispose(); base.Dispose(disposing); }
    }

    class ComboItem
    {
        public string Id, Text;
        public override string ToString() => Text;
    }

    // Horizontal volume limit slider with spring hover-inflation and crisp solid accent fill.
    class CapSlider : EchoaControl
    {
        float val = 1f;
        bool hover, drag;
        public float Min = 0.05f, Max = 1;
        public event Action<bool> Changed;   // true = finished (mouse up / key)
        public CapSlider(float scale) : base(scale)
        {
            Font = Theme.Ui(9.5f);
            Height = S(32);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.Selectable, true);
        }
        public float Value { get => val; set { val = Math.Max(Min, Math.Min(Max, value)); Invalidate(); } }
        public bool Bare;       // only the slider, from edge to edge
        RectangleF Track => Bare ? new RectangleF(0, Height / 2f - S(2), Width, S(4)) : new RectangleF(0, Height / 2f - S(2), Width - S(44), S(4));
        void SetFromX(int x, bool final)
        {
            var t = Track;
            Value = (float)Math.Round(Glaze.ValueAt(t, x, Glaze.KnobW(s)) * 100) / 100f;
            Changed?.Invoke(final);
        }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (!Enabled || e.Button != MouseButtons.Left) return; Focus(); drag = true; Capture = true; SetFromX(e.X, false); }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (drag) SetFromX(e.X, false); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (!drag) return; drag = false; Capture = false; SetFromX(e.X, true); }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!drag || Capture) return;
            drag = false;
            Changed?.Invoke(true);
            Invalidate();
        }
        readonly WheelSteps wheel = new WheelSteps();
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!Enabled) return;
            int notches = wheel.Take(this, e.Delta);
            if (notches == 0) return;
            Value = (float)Math.Round(val * 100 + notches * 2) / 100f;
            Changed?.Invoke(true);
        }
        protected override bool IsInputKey(Keys k) => k == Keys.Left || k == Keys.Right || base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int step = e.Shift ? 10 : 5;
            if (e.KeyCode == Keys.Left) { Value = (float)Math.Round(val * 100 - step) / 100f; Changed?.Invoke(true); }
            else if (e.KeyCode == Keys.Right) { Value = (float)Math.Round(val * 100 + step) / 100f; Changed?.Invoke(true); }
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void Draw(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.Back(g, this);
            if (Glaze.On)
            {
                Glaze.Slider(this, "", Track, val, drag, hover || Ring, false, !Enabled);
                if (Ring) Surface.DrawFocusRing(g, RectangleF.Inflate(Track, Bare ? 0 : S(8), S(8)), S(10), s, 1);
                if (Bare) return;
                Ux.Text(g, ((int)Math.Round(val * 100)).ToString(), Font, new Rectangle(Width - S(40), 0, S(40), Height), Enabled ? Theme.Text : Theme.Dim, Ux.R);
                return;
            }
            float hovT = Motion.Spring(this, "hov", (hover || drag) && Enabled ? 1f : 0f, 34f);
            float pressT = Motion.Tween(this, "press", drag && Enabled ? 1f : 0f, 80f);
            Surface.DrawVolumeSlider(g, Track, val, Enabled, hovT, pressT, 0f, s, Ring);
            if (Bare) return;
            Ux.Text(g, ((int)Math.Round(val * 100)).ToString(), Font, new Rectangle(Width - S(70), 0, S(70), Height), Enabled ? Theme.Text : Theme.Dim, Ux.R);
        }
    }

    // Elevated list of rows with one action each (remembered volumes, hidden apps) and auto-fading overlay scrollbar.
    // the headphones' battery on the Outputs page
    sealed class BatteryView : EchoaControl
    {
        int pct; bool charging;
        public BatteryView(float scale) : base(scale) { Font = Theme.Ui(9f); Height = S(20); TabStop = false; }
        public void Set(int percent, bool isCharging) { pct = Math.Max(0, Math.Min(100, percent)); charging = isCharging; Width = S(27) + (charging ? S(9) : 0) + Ux.TextW(pct + "%", Font); Invalidate(); }
        protected override void Draw(PaintEventArgs e) { Theme.Back(e.Graphics, this); BatteryArt.Draw(e.Graphics, ClientRectangle, pct, charging, Font, s); }
    }

    class ItemList : EchoaControl, IKeepsPlace
    {
        public class Item { public string Title, Sub, Value, Action, Exe; public Bitmap Icon; public Action Click; }
        List<Item> items = new List<Item>();
        int hover = -1, downRow = -1;
        bool hoverAction;
        readonly SmoothScroller sc;
        public int Down { get => sc.Value; set => sc.Go(value); }
        int scroll => sc.Value;
        public string Empty = "Nothing here";
        readonly Font fBody, fSmall, fLetter;
        int RowH => S(46);
        int focus = -1;
        public ToolTip Tip;        // the exe behind the name
        string tipText;
        void SetTip(string t) { if (t == tipText) return; tipText = t; Tip?.SetToolTip(this, t); }

        public ItemList(float scale) : base(scale)
        {
            fBody = Theme.Ui(10f);
            fSmall = Theme.Ui(9f);
            fLetter = Theme.UiSemi(9f);
            SetStyle(ControlStyles.Selectable, true);
            sc = new SmoothScroller(this, () => MaxScroll);
        }

        public void SetItems(List<Item> list) { items = list; if (focus >= list.Count) focus = list.Count - 1; sc.Fit(); Invalidate(); }

        // updates icon and/or title in place without changing row order or scroll position; fades newly arrived icons in softly
        public void UpdateApp(string exe, Bitmap icon, string title)
        {
            if (string.IsNullOrEmpty(exe)) return;
            bool changed = false;
            foreach (var it in items)
            {
                if (!string.Equals(it.Exe, exe, StringComparison.OrdinalIgnoreCase)) continue;
                if (icon != null && !ReferenceEquals(it.Icon, icon))
                {
                    if (it.Icon == null)
                    {
                        if (GlassHost.Shows(this)) Glaze.StartFrom(this, "ic:" + it.Exe, 0f);
                        else Motion.StartTween(this, "ic:" + it.Exe, 0f, 1f, 180f);
                    }
                    it.Icon = icon;
                    changed = true;
                }
                if (!string.IsNullOrEmpty(title) && !string.Equals(it.Title, title, StringComparison.Ordinal))
                {
                    it.Title = title;
                    changed = true;
                }
            }
            if (changed) Invalidate();
        }
        int MaxScroll => Math.Max(0, items.Count * RowH - Height);

        Rectangle RowRect(int i) => new Rectangle(0, i * RowH - scroll, Width - S(8), RowH - S(4));
        Rectangle ActionRect(int i)
        {
            var r = RowRect(i);
            int w = Ux.TextW(items[i].Action, fSmall) + S(32);
            return new Rectangle(r.Right - S(8) - w, r.Y + (r.Height - S(28)) / 2, w, S(28));
        }

        protected override void Draw(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.Back(g, this);
            if (items.Count == 0)
            {
                var er = new RectangleF(0, 0, Width - S(8), RowH - S(4));
                Surface.DrawCard(g, er, Theme.CardSoft, S(8), s, 0.7f);
                Ux.Text(g, Empty, fSmall, new Rectangle(S(14), 0, Width - S(22), RowH - S(4)), Theme.Dim, Ux.L);
                return;
            }
            using (sc.Glide())
            for (int i = 0; i < items.Count; i++)
            {
                var r = RowRect(i);
                if (sc.Hides(r)) continue;
                var it = items[i];
                float rowHov = Motion.Tween(this, "rh" + i, i == hover ? 1f : 0f, 130f);
                Color rowFill = Theme.Mix(Theme.CardSoft, Theme.Card, rowHov);
                if (Glaze.On) Glaze.Row(this, i.ToString(), r, i == hover && !hoverAction, false, false);
                else Surface.DrawCard(g, r, rowFill, S(8), s, 0.75f + 0.25f * rowHov);

                bool held = Ring && i == focus, shown = i == hover || held;
                if (held) Surface.DrawFocusRing(g, Rectangle.Inflate(r, -S(2), -S(2)), S(13), s, 1f);
                int x = r.X + S(14);
                var ir = new Rectangle(x, r.Y + (r.Height - S(22)) / 2, S(22), S(22));
                if (it.Icon == null) { LetterTile(g, it.Title, ir); x += S(34); }
                else if (Glaze.On)
                {
                    float ia = string.IsNullOrEmpty(it.Exe) ? 1f : Motion.Clamp01(Glaze.S(this, "ic:" + it.Exe, 1f, 16f, 1f));
                    if (ia < 0.99f) using (Glaze.At(0, 0, 1f - ia)) LetterTile(g, it.Title, ir);
                    Glaze.Image(it.Icon, ir, 0, ia);
                    x += S(34);
                }
                else
                {
                    float ia = string.IsNullOrEmpty(it.Exe) ? 1f : Motion.Tween(this, "ic:" + it.Exe, 1f, 180f);
                    if (ia < 0.99f)
                    {
                        LetterTile(g, it.Title, ir);
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        using (var attr = new System.Drawing.Imaging.ImageAttributes())
                        {
                            attr.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = ia });
                            g.DrawImage(it.Icon, ir, 0, 0, it.Icon.Width, it.Icon.Height, GraphicsUnit.Pixel, attr);
                        }
                    }
                    else
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(it.Icon, ir);
                    }
                    x += S(34);
                }
                var ar = ActionRect(i);
                int right = ar.X - S(10);
                if (it.Value != null)
                {
                    int vw = Ux.TextW(it.Value, fBody) + S(8);
                    Ux.Text(g, it.Value, fBody, new Rectangle(right - vw, r.Y, vw, r.Height), Theme.Sub, Ux.R);
                    right -= vw + S(14);
                }
                if (it.Sub != null)
                {
                    Ux.Text(g, it.Title, fBody, new Rectangle(x, r.Y + S(4), Math.Max(0, right - x), r.Height / 2), Theme.Text, Ux.L);
                    Ux.Text(g, it.Sub, fSmall, new Rectangle(x, r.Y + r.Height / 2 - S(1), Math.Max(0, right - x), r.Height / 2 - S(4)), Theme.Dim, Ux.L);
                }
                else Ux.Text(g, it.Title, fBody, new Rectangle(x, r.Y, Math.Max(0, right - x), r.Height), Theme.Text, Ux.L);
                float seen = it.Action == null ? 0 : Glaze.On ? Glaze.S(this, "as" + i, shown ? 1 : 0, 26, 1, 0) : shown ? 1 : 0;
                if (seen > .01f)
                {
                    bool h = i == hover && hoverAction;
                    if (Glaze.On) using (Glaze.At(0, 0, Motion.Clamp01(seen))) { Glaze.Button(this, "a" + i, ar, it.Action, fSmall, h, h && downRow == i); continue; }
                    float ah = Motion.Tween(this, "ah" + i, h ? 1f : 0f, 120f);
                    float ap = Motion.Tween(this, "ap" + i, h && downRow == i ? 1f : 0f, 80f);
                    var btnR = new RectangleF(ar.X, ar.Y + ap * s, ar.Width, ar.Height);
                    Theme.Fill(g, btnR, Theme.Mix(Theme.Chip, Theme.CardHover, ah), S(6));
                    Ux.Text(g, it.Action, fSmall, new Rectangle(ar.X, (int)Math.Round(btnR.Y), ar.Width, ar.Height), Theme.Mix(Theme.Sub, Theme.Text, ah), Ux.C);
                }
            }
            Surface.DrawScrollbar(g, Width - S(4), S(2), Height - S(4), items.Count * RowH, Height, sc.Seen, sc.Alpha, s);
        }

        int HitRow(Point p) { for (int i = 0; i < items.Count; i++) if (RowRect(i).Contains(p)) return i; return -1; }

        // an app without an icon gets its first letter, always in the same colour
        static readonly Color[] Tiles = { Color.FromArgb(84, 118, 214), Color.FromArgb(200, 108, 78), Color.FromArgb(62, 138, 196), Color.FromArgb(116, 76, 150), Color.FromArgb(118, 126, 142), Color.FromArgb(58, 140, 112), Color.FromArgb(176, 82, 118) };
        void LetterTile(Graphics g, string name, Rectangle r)
        {
            int sum = 0; foreach (char c in name ?? "") sum = (sum * 31 + c) & 0xFFFF;
            Theme.Fill(g, r, Tiles[sum % Tiles.Length], S(6));
            if (!string.IsNullOrEmpty(name)) Ux.Text(g, System.Globalization.StringInfo.GetNextTextElement(name).ToUpper(), fLetter, r, Color.White, Ux.C);
        }

        protected override bool IsInputKey(Keys k) => k == Keys.Up || k == Keys.Down || base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (items.Count == 0) return;
            if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)
            {
                focus = Math.Max(0, Math.Min(items.Count - 1, focus + (e.KeyCode == Keys.Down ? 1 : -1)));
                int y = focus * RowH;
                if (y < sc.Value) sc.Go(y); else if (y + RowH > sc.Value + Height) sc.Go(y + RowH - Height);
            }
            else if ((e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space || e.KeyCode == Keys.Delete) && focus >= 0) items[focus].Click?.Invoke();
            else return;
            e.Handled = true;
            Invalidate();
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); if (focus < 0 && items.Count > 0) focus = 0; Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); sc.NotifyPointer(true); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            sc.NotifyPointer(true);
            int h = HitRow(e.Location);
            bool ha = h >= 0 && items[h].Action != null && ActionRect(h).Contains(e.Location);
            if (h != hover || ha != hoverAction) { hover = h; hoverAction = ha; Cursor = ha ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); sc.NotifyPointer(false); hover = -1; downRow = -1; hoverAction = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int h = HitRow(e.Location);
            if (h >= 0 && items[h].Action != null && ActionRect(h).Contains(e.Location)) { downRow = h; Invalidate(); }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int pressed = downRow;
            downRow = -1;
            int h = HitRow(e.Location);
            if (h >= 0 && h == pressed && e.Button == MouseButtons.Left && items[h].Action != null && ActionRect(h).Contains(e.Location)) items[h].Click?.Invoke();
            else Invalidate();
        }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); sc.Wheel(e.Delta, RowH); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); sc?.Fit(); }
        protected override void Dispose(bool disposing) { if (disposing) { sc.Dispose(); fBody.Dispose(); fSmall.Dispose(); fLetter.Dispose(); } base.Dispose(disposing); }
    }

    // Spring-sliding Dark / OLED / Light segmented control.
    class Segmented : EchoaControl
    {
        public readonly string[] Items;
        readonly Font fSemi;
        int index, hover = -1, down = -1;
        public event Action<int> Picked;
        public Segmented(float scale, params string[] items) : base(scale)
        {
            Items = items;
            Font = Theme.Ui(10f);
            fSemi = Theme.UiSemi(10f);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.Selectable, true);
            Size = new Size(S(96) * items.Length + S(8), S(36));
        }
        public int Index { get => index; set { value = Math.Max(0, Math.Min(Items.Length - 1, value)); if (index != value) { index = value; Invalidate(); } } }
        Rectangle Cell(int i)
        {
            int w = (Width - S(8)) / Items.Length;
            return new Rectangle(S(4) + i * w, S(4), w, Height - S(8));
        }
        int Hit(Point p) { for (int i = 0; i < Items.Length; i++) if (Cell(i).Contains(p)) return i; return -1; }
        // the pill can be held and dragged: it goes along with the mouse and lands on the part under it
        int hand;
        int Along(int x) => Hit(new Point(Math.Max(Cell(0).X, Math.Min(Cell(Items.Length - 1).Right - 1, x)), Height / 2));
        public void Pick(int i) { if (i < 0 || i >= Items.Length) return; bool changed = i != index; Index = i; if (changed) Picked?.Invoke(i); }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int h = Hit(e.Location); if (down >= 0 && hand != e.X) { hand = e.X; Invalidate(); } if (h != hover) { hover = h; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; if (!Capture) down = -1; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { down = Hit(e.Location); hand = e.X; Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); bool held = down >= 0; down = -1; Focus(); if (e.Button == MouseButtons.Left && held) { Pick(Along(e.X)); Invalidate(); } else Invalidate(); }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!Capture && down >= 0 && MouseButtons == MouseButtons.None) { down = -1; Invalidate(); } }
        protected override bool IsInputKey(Keys k) => k == Keys.Left || k == Keys.Right || base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Left) { Pick(index - 1); e.Handled = true; }
            else if (e.KeyCode == Keys.Right) { Pick(index + 1); e.Handled = true; }
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void Draw(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.Back(g, this);
            if (Glaze.On)
            {
                var cells = new RectangleF[Items.Length];
                for (int i = 0; i < cells.Length; i++) cells[i] = Cell(i);
                Glaze.Segments(this, cells, Items, index, hover, down >= 0 ? (float?)hand : null, Font);
                if (Ring) Surface.DrawFocusRing(g, new RectangleF(S(1), S(1), Width - S(2), Height - S(2)), Height, s, 1);
                return;
            }

            float focusT = Motion.Tween(this, "focus", Ring ? 1f : 0f, 130f);
            float inset = Math.Max(1.5f, 1.5f * s);
            var track = new RectangleF(inset, inset, Width - inset * 2f, Height - inset * 2f);
            Theme.Well(g, track, S(8), s);
            Surface.DrawFocusRing(g, track, S(8), s, focusT);

            // Hover tint on non-selected cells
            for (int i = 0; i < Items.Length; i++)
            {
                if (i == index) continue;
                float hv = Motion.Tween(this, "hov" + i, i == hover ? 1f : 0f, 120f);
                if (hv > 0.02f)
                {
                    var hc = Cell(i);
                    Theme.Fill(g, hc, Color.FromArgb((int)Math.Round(160 * hv), Theme.CardHi), S(6));
                }
            }

            // Spring-sliding active pill + luminous accent bar
            var targetCell = Cell(index);
            float pillX = Motion.Spring(this, "selX", targetCell.X, 34f);
            float pressT = Motion.Tween(this, "press", down == index ? 1f : 0f, 80f);
            var pill = new RectangleF(pillX, targetCell.Y + pressT * 0.6f * s, targetCell.Width, targetCell.Height - pressT * 0.6f * s);
            Surface.DrawCard(g, pill, Theme.CardHi, S(6), s, 1.05f, shadow: true);

            var bar = new RectangleF(pill.X + pill.Width / 2f - S(9), pill.Bottom - S(4), S(18), S(2.5f));
            Surface.DrawAccentFill(g, bar, Theme.Accent, S(1.25f), s);

            for (int i = 0; i < Items.Length; i++)
            {
                var c = Cell(i);
                bool sel = i == index;
                Color fg = sel ? Theme.Text : i == hover ? Theme.Text : Theme.Sub;
                Ux.Text(g, Items[i], sel ? fSemi : Font, c, fg, Ux.C);
            }
        }
        protected override void Dispose(bool disposing) { if (disposing) { Font.Dispose(); fSemi.Dispose(); } base.Dispose(disposing); }
    }

    // Accent colour picker: hover-scaling swatches with animated selection rings.
    // the theme picker (from Fizz): a small preview of each theme, OLED, Dark and Light, side by side. Each shows that theme's own
    // gradient window, shaded side menu and glass card with two lines of text and an accent switch, with its name and a dot
    // under the chosen one. Click a preview or use Left and Right.
    class ThemePicker : EchoaControl
    {
        public static readonly ThemeMode[] Modes = { ThemeMode.Oled, ThemeMode.Dark };
        static readonly string[] Names = { "OLED", "Dark" };
        ThemeMode mode = Theme.Mode;
        int hover = -1, down = -1;
        public event Action<ThemeMode> Picked;
        public ThemePicker(float scale) : base(scale)
        {
            Font = Theme.Ui(10f);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.Selectable, true);
            Size = new Size(S(420), S(116));
        }
        public ThemeMode Mode { get => mode; set { if (mode != value) { mode = value; Invalidate(); } } }
        int Index => Array.IndexOf(Modes, mode);
        public Rectangle CardRect(int i)
        {
            int n = Modes.Length, gap = S(12), each = (Width - gap * (n - 1)) / n;
            int x = i * (each + gap), w = i == n - 1 ? Width - x : each;
            return new Rectangle(x, 0, w, Height);
        }
        int Hit(Point p) { for (int i = 0; i < Modes.Length; i++) if (CardRect(i).Contains(p)) return i; return -1; }
        public void Pick(int i)
        {
            if (i < 0 || i >= Modes.Length || Modes[i] == mode) { Invalidate(); return; }
            mode = Modes[i];
            Invalidate();
            Picked?.Invoke(mode);
        }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int h = Hit(e.Location); if (h != hover) { hover = h; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = down = -1; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { down = Hit(e.Location); Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); int was = down; down = -1; Focus(); if (e.Button == MouseButtons.Left && was >= 0 && Hit(e.Location) == was) Pick(was); else Invalidate(); }
        protected override bool IsInputKey(Keys k) => k == Keys.Left || k == Keys.Right || base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Left) { Pick(Index - 1); e.Handled = true; }
            else if (e.KeyCode == Keys.Right) { Pick(Index + 1); e.Handled = true; }
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void Draw(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.Back(g, this);
            float focusT = Motion.Tween(this, "focus", Ring ? 1f : 0f, 130f);
            if (Glaze.On)
            {
                for (int i = 0; i < Modes.Length; i++)
                {
                    int n = i; bool sel = Modes[i] == mode;
                    var at = RectangleF.Inflate(CardRect(i), -S(2), -S(2));
                    float on = Glaze.S(this, "s" + i, sel ? 1 : 0, 18, 1), hv = Glaze.S(this, "h" + i, i == hover ? 1 : 0, 19, .6f, 0), pr = Glaze.S(this, "p" + i, i == down ? 1 : 0, 30, .4f, 0), low = S(24);
                    at.Height -= low;
                    using (Glaze.Zoomed(at, (1 + .015f * hv) * (1 - .05f * pr)))
                    {
                        Glaze.Control(at, S(14));
                        if (on > .01f) Glaze.Line(at, Color.FromArgb((int)(255 * Math.Min(1, on)), Theme.Accent), S(14), Math.Max(1.5f, 1.8f * s));
                        if (sel && focusT > .01f) Surface.DrawFocusRing(g, RectangleF.Inflate(at, S(2), S(2)), S(16), s, focusT);
                        var mini = new RectangleF(at.X + S(7), at.Y + S(7), at.Width - S(14), at.Height - S(14));
                        if (mini.Width > 8 && mini.Height > 8) Glaze.Painted("mini" + i + Theme.Hex(Theme.Accent), mini, (g2, r2) => MiniWindow(g2, r2, Palette.For(Modes[n])));
                        Ux.Text(g, Names[i], Font, new Rectangle((int)at.X, (int)at.Bottom + S(2), (int)at.Width, (int)low), sel || i == hover ? Theme.Text : Theme.Sub, Ux.C);
                    }
                    if (i == hover) Glaze.Hot(at, S(14), i == down);
                }
                return;
            }
            for (int i = 0; i < Modes.Length; i++)
            {
                var cr = CardRect(i);
                bool sel = Modes[i] == mode;
                float hovT = Motion.Tween(this, "hov" + i, i == hover ? 1f : 0f, 130f);
                float selT = Motion.Spring(this, "sel" + i, sel ? 1f : 0f, 32f);
                float pressT = Motion.Tween(this, "press" + i, i == down ? 1f : 0f, 80f);
                float inset = Math.Max(1.5f, 1.5f * s);
                var outer = new RectangleF(cr.X + inset, cr.Y + inset + pressT * 0.6f * s, cr.Width - inset * 2f, cr.Height - inset * 2f - pressT * 0.6f * s);
                float rad = S(10);
                if (selT > 0.02f) Theme.Halo(g, outer, rad, Theme.Accent, S(5), (int)(60 * selT));
                Surface.DrawCard(g, outer, Theme.Mix(Theme.CardSoft, Theme.CardHover, sel ? 0f : hovT * 0.7f), rad, s, 0.9f);
                if (selT > 0.02f) Theme.Stroke(g, outer, Color.FromArgb((int)(255 * Motion.Clamp01(selT)), Theme.Accent), rad, Math.Max(1.5f, 2f * s));
                if (sel && focusT > 0.01f) Surface.DrawFocusRing(g, outer, rad, s, focusT);

                float labelH = Font.Height + S(10);
                var win = new RectangleF(outer.X + S(9), outer.Y + S(9), outer.Width - S(18), outer.Height - labelH - S(12));
                if (win.Width > 8 && win.Height > 8) MiniWindow(g, win, Palette.For(Modes[i]));

                var lr = new Rectangle((int)outer.X + S(12), (int)(outer.Bottom - labelH), (int)outer.Width - S(24), (int)labelH - S(3));
                Ux.Text(g, Names[i], Font, lr, sel || i == hover ? Theme.Text : Theme.Sub, Ux.L);
                if (sel)
                {
                    float d = S(8);
                    Theme.Disc(g, new PointF(lr.Right - d / 2f, lr.Y + lr.Height / 2f), d / 2f, Theme.Accent);
                }
            }
        }
        // that theme's own colours, so they stay solid (they are not this theme's glass)
        void MiniWindow(Graphics g, RectangleF win, Palette pal)
        {
            using (Theme.Opaque())
            {
                using (var path = Theme.Round(win, S(6)))
                using (var b = new LinearGradientBrush(new RectangleF(win.X, win.Y - 1, win.Width, win.Height + 2), pal.CanvasTop, pal.CanvasBottom, 90f))
                    g.FillPath(b, path);
                var nav = new RectangleF(win.X + 1, win.Y + 1, win.Width * 0.24f, win.Height - 2);
                using (var path = Theme.Round(nav, Math.Max(1, S(5))))
                using (var b = new SolidBrush(pal.NavShade)) g.FillPath(b, path);
                Theme.Stroke(g, win, Palette.Over(pal.CanvasTop, pal.GHairline), S(6));
                var card = new RectangleF(nav.Right + S(8), win.Y + S(8), win.Right - nav.Right - S(16), win.Height - S(16));
                if (card.Width < 10 || card.Height < 10) return;
                Theme.Fill(g, card, pal.Card, S(4));
                Theme.Stroke(g, card, pal.Hairline, S(4));
                float lh = Math.Max(2f, S(4));
                Theme.Fill(g, new RectangleF(card.X + S(8), card.Y + S(8), card.Width * 0.55f, lh), pal.Text, lh / 2);
                Theme.Fill(g, new RectangleF(card.X + S(8), card.Y + S(8) + lh * 2.2f, card.Width * 0.38f, lh), pal.Sub, lh / 2);
                float th = S(10), tw = S(18);
                if (card.Height > th + S(16) + lh * 3.4f)
                    Surface.DrawAccentFill(g, new RectangleF(card.Right - tw - S(8), card.Bottom - th - S(8), tw, th), Theme.Accent, th / 2, s);
            }
        }
        protected override void Dispose(bool disposing) { if (disposing) Font.Dispose(); base.Dispose(disposing); }
    }

    class SwatchRow : EchoaControl
    {
        public Color Value = Theme.DefaultAccent;
        public event Action<Color> Picked;
        int hover = -1, down = -1;
        readonly Font fIcon;
        int Count => Theme.Presets.Length + 1;
        public SwatchRow(float scale) : base(scale)
        {
            Size = new Size(S(34) * Count, S(36));
            Cursor = Cursors.Hand;
            fIcon = Theme.IconOf(10f);
        }
        // the swatches spread over the row (up to S(44) apart) and the group ends at the row's right edge, like every other
        // control in a Settings card
        int CellW => Math.Max(1, Math.Min(S(44), Width / Count));
        // (the last ring, not the last cell, lands on that edge)
        Rectangle Cell(int i) => new Rectangle(Width - CellW * Count + Math.Max(0, CellW / 2 - S(16)) + i * CellW, 0, CellW, S(36));
        int CustomIndex => Theme.Presets.Length;
        bool IsPreset => Array.Exists(Theme.Presets, p => p.ToArgb() == Value.ToArgb());
        protected override void Draw(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.Back(g, this);
            float k = Math.Min(CellW, S(36)) / (float)S(36);
            for (int i = 0; i < Count; i++)
            {
                var c = Cell(i);
                bool custom = i == CustomIndex;
                Color col = custom ? (IsPreset ? Theme.Card : Value) : Theme.Presets[i];
                bool sel = custom ? !IsPreset : Theme.Presets[i].ToArgb() == Value.ToArgb();

                float hovT = Motion.Spring(this, "sh" + i, i == hover ? 1f : 0f, 34f);
                float selT = Motion.Spring(this, "ss" + i, sel ? 1f : 0f, 32f);
                float pressT = Motion.Tween(this, "sp" + i, i == down ? 1f : 0f, 80f);

                var center = new PointF(c.X + c.Width / 2f, c.Y + c.Height / 2f + pressT * 0.7f * s);
                float ringAppear = Math.Max(selT, hovT * 0.75f);
                if (ringAppear > 0.02f)
                {
                    float outerR = (13.6f + 1.8f * ringAppear - 0.5f * pressT) * s * k;
                    Color ringCol = Theme.Mix(Theme.Border, Theme.Text, selT);
                    int ringA = (int)Math.Round(255 * Motion.Clamp01(ringAppear));
                    if (Glaze.On) Glaze.Line(new RectangleF(center.X - outerR, center.Y - outerR, outerR * 2, outerR * 2), Color.FromArgb(ringA, ringCol), outerR, 1.6f * s * k);
                    else
                    Theme.Disc(g, center, outerR, Color.FromArgb(ringA, ringCol));
                    if (!Glaze.On) Theme.Disc(g, center, Math.Max(1f, outerR - 1.8f * s * k), BackColor);
                }

                float swatchR = (10.8f + 1.2f * hovT - 0.8f * pressT) * s * k;
                if (custom && IsPreset)
                {
                    var cr = new RectangleF(center.X - swatchR, center.Y - swatchR, swatchR * 2f, swatchR * 2f);
                    Surface.DrawCard(g, cr, Theme.Mix(Theme.Card, Theme.CardHover, hovT), swatchR, s, 0.9f);
                    Drawn.PlusMinus(g, center, 5.5f * s * k, Math.Max(1f, 1.6f * s * k), i == hover ? Theme.Text : Theme.Sub, true);
                }
                else
                {
                    var sr = new RectangleF(center.X - swatchR, center.Y - swatchR, swatchR * 2f, swatchR * 2f);
                    Surface.DrawAccentFill(g, sr, col, swatchR, s, hovT, pressT);
                }
            }
        }
        int Hit(Point p) { for (int i = 0; i < Count; i++) if (Cell(i).Contains(p)) return i; return -1; }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int h = Hit(e.Location); if (h != hover) { hover = h; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = down = -1; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { down = Hit(e.Location); Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            down = -1;
            int h = Hit(e.Location);
            if (h < 0 || e.Button != MouseButtons.Left) { Invalidate(); return; }
            if (h < CustomIndex) { Value = Theme.Presets[h]; Invalidate(); Picked?.Invoke(Value); return; }
            using (var dlg = new ColorDialog { Color = Value, FullOpen = true, AnyColor = true })
            {
                if (dlg.ShowDialog(FindForm()) != DialogResult.OK) { Invalidate(); return; }
                Value = Color.FromArgb(255, dlg.Color);
                Invalidate();
                Picked?.Invoke(Value);
            }
        }
        protected override void Dispose(bool disposing) { if (disposing) fIcon.Dispose(); base.Dispose(disposing); }
    }
}

namespace Echoa
{
    // Momentum smooth scroller with auto-fading overlay scrollbar alpha. Strictly 0% CPU when settled; instant when SmoothUi is off.
    sealed class SmoothScroller : IDisposable
    {
        readonly Control owner;
        readonly FrameTimer timer = new FrameTimer();
        readonly Stopwatch clock = new Stopwatch();
        readonly Func<int> max;
        long lastTicks;
        float pos, target;
        bool pointerInside;
        long activeUntilMs;
        bool highResLease;

        public SmoothScroller(Control c, Func<int> maxScroll)
        {
            owner = c;
            max = maxScroll;
            timer.Tick += (o, e) => Step();
        }

        public int Value => (int)Math.Round(pos);

        // On the stage it is where it's going at once, for the mouse; what is seen flows there.
        float seen, off;
        public int Seen => Glaze.On ? (int)Math.Round(seen) : Value;
        public Glaze.Place Glide()
        {
            if (!Glaze.On) return default;
            seen = Glaze.S(this, "y", pos, 15, 1);
            off = pos - seen;
            Glaze.Fade(owner.Height, seen, max() - seen);
            return Glaze.At(0, off);
        }
        public bool Hides(Rectangle r) { float o = Glaze.On ? off : 0; return r.Bottom + o < 0 || r.Top + o > owner.Height; }

        public float Alpha
        {
            get
            {
                if (max() <= 0) return 0f;
                bool awake = pointerInside || timer.Enabled || (clock.IsRunning && clock.ElapsedMilliseconds < activeUntilMs);
                if (Glaze.On) return Glaze.S(this, "a", Math.Abs(off) > 1 ? .92f : 0, 14, 1);
                if (!Motion.Enabled) return pointerInside ? 0.85f : 0.35f;
                return Motion.Tween(owner, "scAlpha", awake ? 0.92f : 0.18f, awake ? 120f : 320f);
            }
        }

        public void NotifyPointer(bool inside)
        {
            if (pointerInside == inside) return;
            pointerInside = inside;
            if (max() > 0 && owner != null && !owner.IsDisposed) owner.Invalidate();
        }

        float Clamp(float v) => Math.Max(0, Math.Min(Math.Max(0, max()), v));

        public void Wheel(int delta, float pixelsPerNotch)
        {
            target = Clamp(target - delta * pixelsPerNotch / 120f);
            if (!Motion.Enabled || owner == null || !owner.Visible || GlassHost.Shows(owner))
            {
                StopTimer();
                if (Math.Abs(pos - target) > 0.01f)
                {
                    pos = target;
                    owner?.Invalidate();
                    GlassHost.Wake(owner);
                    PointAgain();
                }
                return;
            }
            if (!clock.IsRunning) clock.Start();
            activeUntilMs = clock.ElapsedMilliseconds + 900;
            if (!timer.Enabled)
            {
                if (!highResLease) { Motion.BeginExternalAnimation(); highResLease = true; }
                lastTicks = clock.ElapsedTicks;
                timer.Start();
            }
            owner.Invalidate();
        }

        // the rows went on under a mouse that stands still: what it is on now is lit, not what it was on
        void PointAgain()
        {
            if (owner == null || !owner.IsHandleCreated) return;
            var p = owner.PointToClient(Cursor.Position);
            if (owner.ClientRectangle.Contains(p)) Native.PostMessage(owner.Handle, 0x200, IntPtr.Zero, (IntPtr)(p.Y << 16 | p.X));
        }

        /// <summary>Straight to a place, without a glide.</summary>
        public void Go(int to)
        {
            StopTimer();
            pos = target = Clamp(to);
            Glaze.StartFrom(this, "y", pos);
            owner.Invalidate();
        }

        public void Fit()
        {
            float t = Clamp(target), p = Clamp(pos);
            if (t != target || p != pos) { target = t; pos = p; owner.Invalidate(); }
        }

        void Step()
        {
            if (!Motion.Enabled || owner == null || owner.IsDisposed || !owner.Visible)
            {
                pos = target;
                StopTimer();
                if (owner != null && !owner.IsDisposed) owner.Invalidate();
                return;
            }
            long now = clock.ElapsedTicks;
            float dt = (float)((now - lastTicks) / (double)Stopwatch.Frequency);
            lastTicks = now;
            if (dt <= 0f) dt = 0.010f;
            if (dt > 0.05f) dt = 0.05f;

            float d = target - pos;
            if (Math.Abs(d) < 0.45f)
            {
                pos = target;
                if (clock.ElapsedMilliseconds >= activeUntilMs) StopTimer();
            }
            else
            {
                float k = 1f - (float)Math.Exp(-18f * dt);
                pos += d * k;
            }
            owner.Invalidate();
            owner.Update();
        }

        void StopTimer()
        {
            if (timer.Enabled) timer.Stop();
            if (highResLease) { Motion.EndExternalAnimation(); highResLease = false; }
        }

        public void Dispose()
        {
            StopTimer();
            timer.Dispose();
        }
    }

    // Turns wheel input into whole notches. A mouse sends 120 per notch; a touchpad sends many small
    // amounts that add up to the same 120, so one finger movement can't jump the volume.
    sealed class WheelSteps
    {
        const int Notch = 120, IdleMs = 500;
        int acc, lastTick;
        object target;

        public int Take(object key, int delta)
        {
            int now = Environment.TickCount;
            if (!Equals(key, target) || unchecked(now - lastTick) > IdleMs || (acc > 0 && delta < 0) || (acc < 0 && delta > 0)) acc = 0;
            target = key;
            lastTick = now;
            acc += delta;
            int notches = acc / Notch;
            acc -= notches * Notch;
            return notches;
        }
    }
}
