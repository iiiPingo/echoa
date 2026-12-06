using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Echoa
{
    static class Theme
    {
        // ---------------------------------------------------------------- palettes: Dark (default), OLED, Light (theme= in settings.ini, like Minibar)
        public static Palette P { get; private set; } = Palette.Dark;
        public static ThemeMode Mode => P.Mode;
        public static bool IsLight => P.Mode == ThemeMode.Light;

        public static Color Bg => P.Bg;               // window and flyout canvas
        public static Color Nav => P.Nav;             // main window's left nav
        public static Color Card => P.Card;           // default device group, selected rows, buttons
        public static Color CardSoft => P.CardSoft;   // other groups, hover rows, disabled
        public static Color CardHi => P.CardHi;       // button hover
        public static Color CardHover => P.CardHover; // small icon-button hover, pressed button
        public static Color RowIdle => P.RowIdle;     // a mic row that isn't the default
        public static Color NavHover => P.NavHover;
        public static Color Field => P.Field;         // text box and drop-down
        public static Color Chip => P.Chip;           // small pills inside cards ("2 apps", Test, Forget)
        public static Color Border => P.Border;
        public static Color Hairline => P.Hairline;   // 1px edge round buttons and fields (OLED, Light); empty = none (Dark)
        public static Color Text => P.Text;
        public static Color Sub => P.Sub;
        public static Color Dim => P.Dim;
        public static Color Track => P.Track;         // slider track
        public static Color ThumbOuter => P.ThumbOuter;
        public static Color ThumbEdge => P.ThumbEdge;
        public static Color Red => P.Red;
        public static Color Shadow => P.Shadow;       // mic picker drop shadow
        public static Color MenuBack => P.MenuBack;
        public static Color MenuHi => P.MenuHi;
        public static Color MenuSep => P.MenuSep;
        // drawn on an accent fill: contrast-checked dark or light ink across all presets and custom colours
        public static Color Ink => Surface.InkOnAccent(Accent);
        public static readonly Color KnobOn = Color.FromArgb(252, 250, 247);   // tactile ivory-white knob on iOS-style toggle
        // accent used as text or a thin glyph: contrast-safe across Dark, OLED, and warm Light
        public static Color AccentText => Surface.ReadableAccentText(Accent, Mode, Card);
        // the logo glyph alone (no tile) at the top of the sidebar: white, or the text colour on Light
        public static Color GlyphColor => IsLight ? Text : Color.White;

        public static ThemeMode ParseMode(string s)
        {
            switch ((s ?? "").Trim().ToLowerInvariant())
            {
                case "oled": return ThemeMode.Oled;
                case "light": return ThemeMode.Light;
                default: return ThemeMode.Dark;
            }
        }

        public static string ModeName(ThemeMode m) => m == ThemeMode.Oled ? "oled" : m == ThemeMode.Light ? "light" : "dark";

        public static void SetMode(ThemeMode m) => P = Palette.For(m);

        // a control's colour under the old palette -> the same role under the current one (for live switching)
        public static Color Remap(Color c, Palette from, Color accentTextBefore)
        {
            if (c.IsEmpty || c.A < 255) return c;
            int v = c.ToArgb();
            if (v == from.Bg.ToArgb()) return Bg;
            if (v == from.Nav.ToArgb()) return Nav;
            if (v == from.Text.ToArgb()) return Text;
            if (v == from.Sub.ToArgb()) return Sub;
            if (v == from.Dim.ToArgb()) return Dim;
            if (v == from.Field.ToArgb()) return Field;
            if (v == from.Red.ToArgb()) return Red;
            if (v == accentTextBefore.ToArgb()) return AccentText;
            return c;
        }

        // Windows 11 title bar: dark or light caption buttons, caption and border colours (same as Minibar)
        public static void ApplyTitleBar(IntPtr h)
        {
            if (h == IntPtr.Zero) return;
            try
            {
                int dark = IsLight ? 0 : 1;
                Native.DwmSetWindowAttribute(h, 20, ref dark, 4);     // DWMWA_USE_IMMERSIVE_DARK_MODE
                int cap, border;
                switch (Mode)
                {
                    case ThemeMode.Oled: cap = 0x000000; border = ColorRef(Hairline); break;   // black caption, #1F1F24 outline
                    case ThemeMode.Light: cap = ColorRef(Bg); border = ColorRef(Border); break; // warm sand #D8D0C3 caption, #BEB4A4 border
                    default: cap = ColorRef(Nav); border = unchecked((int)0xFFFFFFFF); break;   // Dark: as before, system border
                }
                Native.DwmSetWindowAttribute(h, 35, ref cap, 4);      // DWMWA_CAPTION_COLOR
                Native.DwmSetWindowAttribute(h, 34, ref border, 4);   // DWMWA_BORDER_COLOR
                int text = IsLight ? ColorRef(Text) : unchecked((int)0xFFFFFFFF);   // DWMWA_TEXT_COLOR: warm ink on Light, default otherwise
                Native.DwmSetWindowAttribute(h, 36, ref text, 4);
            }
            catch { }
        }

        public static int ColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

        // accent colour: cocoa by default, changeable in Settings (the exe icon stays cocoa)
        public static readonly Color DefaultAccent = Color.FromArgb(217, 154, 98);   // #D99A62
        static readonly Color DefaultLogoA = Color.FromArgb(58, 30, 20), DefaultLogoB = Color.FromArgb(201, 138, 85);   // #3A1E14 -> #C98A55
        public static Color Accent { get; private set; } = DefaultAccent;
        public static Color AccentHover { get; private set; } = Mix(DefaultAccent, Color.White, 0.22f);
        public static Color AccentSoft { get; private set; } = Color.FromArgb(40, DefaultAccent);
        public static Color LogoA { get; private set; } = DefaultLogoA;
        public static Color LogoB { get; private set; } = DefaultLogoB;

        // Pour, Pulp, Fizz and Juice colours are in here too
        public static readonly Color[] Presets =
        {
            DefaultAccent,                      // Echoa cocoa
            Color.FromArgb(76, 168, 255),       // blue
            Color.FromArgb(61, 219, 176),       // mint
            Color.FromArgb(95, 208, 104),       // Juice green
            Color.FromArgb(242, 193, 78),       // honey
            Color.FromArgb(255, 138, 61),       // Pulp tangerine
            Color.FromArgb(208, 100, 74),       // Pour terracotta
            Color.FromArgb(242, 95, 92),        // cherry red
            Color.FromArgb(255, 92, 158),       // Fizz pink
            Color.FromArgb(176, 124, 255),      // ube
            Color.FromArgb(200, 200, 200),      // silver
        };

        public static void SetAccent(Color c)
        {
            c = Color.FromArgb(255, c.R, c.G, c.B);
            if (c.ToArgb() == DefaultAccent.ToArgb())
            {
                Accent = DefaultAccent;
                AccentHover = Mix(DefaultAccent, Color.White, 0.22f);
                AccentSoft = Color.FromArgb(40, DefaultAccent);
                LogoA = DefaultLogoA;
                LogoB = DefaultLogoB;
                return;
            }
            Accent = c;
            AccentHover = Mix(c, Color.White, 0.22f);
            AccentSoft = Color.FromArgb(40, c);
            LogoA = Mix(c, Color.Black, 0.55f);
            LogoB = Mix(c, Color.White, 0.08f);
        }

        public static Color Mix(Color a, Color b, float t) =>
            Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

        public static string Hex(Color c) => "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");

        public static bool TryHex(string s, out Color c)
        {
            c = DefaultAccent;
            s = (s ?? "").Trim().TrimStart('#');
            if (s.Length != 6 || !int.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out int v)) return false;
            c = Color.FromArgb(255, (v >> 16) & 255, (v >> 8) & 255, v & 255);
            return true;
        }

        public static readonly string IconFont = FontExists("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
        // fallback when Lexend can't be loaded
        static readonly string UiFamily = FontExists("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
        static readonly string UiSemiFamily = FontExists("Segoe UI Variable Text Semibold") ? "Segoe UI Variable Text Semibold"
            : FontExists("Segoe UI Semibold") ? "Segoe UI Semibold" : null;
        static readonly string UiDisplaySemi = FontExists("Segoe UI Variable Display Semibold") ? "Segoe UI Variable Display Semibold" : null;

        // Lexend (built into the exe, same as Minibar): Medium for normal text, Bold for names, headings and buttons
        public static Font Ui(float size) => AppFonts.Make(AppFonts.Medium, size, false) ?? new Font(UiFamily, size);
        public static Font UiSemi(float size) => AppFonts.Make(AppFonts.Bold, size, true)
            ?? (UiSemiFamily != null ? new Font(UiSemiFamily, size) : new Font(UiFamily, size, FontStyle.Bold));
        public static Font UiTitle(float size) => AppFonts.Make(AppFonts.Bold, size, true)
            ?? (UiDisplaySemi != null ? new Font(UiDisplaySemi, size) : UiSemi(size));

        // Segoe Fluent Icons / MDL2 glyphs
        public const string GSpeakers = "", GHeadphones = "", GHeadset = "", GBluetooth = "", GMonitor = "",
            GVol0 = "", GVol1 = "", GVol2 = "", GVol3 = "", GMute = "", GSettings = "",
            GApp = "", GSystem = "", GCheck = "",
            GMic = "", GPrev = "", GNext = "", GPlay = "", GPause = "", GMusic = "";

        public static string VolumeGlyph(float v, bool muted) => muted ? GMute : v <= 0.001f ? GVol0 : v < 0.34f ? GVol1 : v < 0.67f ? GVol2 : GVol3;

        public static string DeviceGlyph(int formFactor)
        {
            switch (formFactor)
            {
                case 3: return GHeadphones;       // Headphones
                case 5: case 6: return GHeadset;  // Headset, Handset
                case 9: return GMonitor;          // HDMI / DisplayPort display
                default: return GSpeakers;
            }
        }

        static bool FontExists(string name)
        {
            try { using (var f = new Font(name, 10)) return f.Name == name; } catch { return false; }
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d < 1) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, RectangleF r, Color c, float rad)
        {
            if (r.Width < 1 || r.Height < 1) return;
            using (var p = Surface.RoundPath(r, rad)) g.FillPath(Surface.Brush(c), p);
        }

        public static void Stroke(Graphics g, RectangleF r, Color c, float rad, float w = 1)
        {
            if (r.Width < 1 || r.Height < 1) return;
            using (var p = Surface.RoundPath(r, rad)) g.DrawPath(Surface.PenOf(c, w), p);
        }

        public static void Disc(Graphics g, PointF c, float r, Color col)
        {
            g.FillEllipse(Surface.Brush(col), c.X - r, c.Y - r, 2 * r, 2 * r);
        }

        // ---------------------------------------------------------------- logo: drop + two sound waves
        static PointF[] Drop(float cx, float top, float h)
        {
            float w = h * 0.72f;
            var pts = new PointF[96];
            for (int i = 0; i < 96; i++)
            {
                double t = 2 * Math.PI * i / 96;
                double x = Math.Sin(t) * Math.Sin(t / 2), y = -Math.Cos(t);
                pts[i] = new PointF(cx + (float)(x * w * 0.62), top + (float)((y + 1) / 2 * h));
            }
            return pts;
        }

        // ---------------------------------------------------------------- logo: cocoa bean + two sound waves (Ripple)
        public static void DrawGlyph(Graphics g, RectangleF r, Color c, bool small)
        {
            float n = r.Width, cx = r.X + 0.37f * n, cy = r.Y + 0.52f * n;
            float h = (small ? 0.50f : 0.46f) * n, w = h * 0.66f;
            using (var bean = new GraphicsPath())
            using (var groove = new GraphicsPath())
            using (var cut = new Pen(Color.Black, Math.Max(1f, h * 0.075f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                bean.AddEllipse(cx - w / 2, cy - h / 2, w, h);
                var pts = new PointF[41];
                for (int i = 0; i <= 40; i++)
                {
                    double t = i / 40.0;
                    pts[i] = new PointF(cx + (float)(Math.Sin((t - 0.5) * Math.PI * 1.6) * w * 0.10), cy - h * 0.40f + (float)t * h * 0.80f);
                }
                groove.AddLines(pts);
                groove.Widen(cut);
                using (var region = new Region(bean))
                using (var b = new SolidBrush(c))
                {
                    region.Exclude(groove);
                    g.FillRegion(b, region);
                }
            }
            float lw = (small ? 0.07f : 0.055f) * n;
            using (var pen = new Pen(c, lw) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                foreach (float rr in small ? new[] { 0.29f } : new[] { 0.25f, 0.37f })
                {
                    float R = rr * n;
                    g.DrawArc(pen, cx - R, cy - R, 2 * R, 2 * R, -42, 84);
                }
        }

        public static void DrawLogo(Graphics g, RectangleF r)
        {
            using (var path = Round(r, r.Width * 0.24f))
            using (var b = new LinearGradientBrush(new PointF(r.X, r.Y), new PointF(r.Right, r.Bottom), LogoA, LogoB))
                g.FillPath(b, path);
            DrawGlyph(g, r, Color.White, r.Width < 40);
        }
    }

    enum ThemeMode { Dark, Oled, Light }

    // every colour the UI draws with, per theme. Dark is the original look, value for value.
    sealed class Palette
    {
        public ThemeMode Mode;
        public Color Bg, Nav, Card, CardSoft, CardHi, CardHover, RowIdle, NavHover, Field, Chip, Border, Hairline,
            Text, Sub, Dim, Track, ThumbOuter, ThumbEdge, Red, Shadow, MenuBack, MenuHi, MenuSep;

        static Color G(int v) => Color.FromArgb(v, v, v);
        static Color H(int rgb) => Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);

        public static readonly Palette Dark = new Palette
        {
            Mode = ThemeMode.Dark,
            Bg = G(32), Nav = G(27), Card = G(45), CardSoft = G(39), CardHi = G(52), CardHover = G(58), RowIdle = G(36), NavHover = G(36),
            Field = G(52), Chip = G(52), Border = G(62), Hairline = Color.Empty,
            Text = G(242), Sub = G(170), Dim = G(120), Track = G(88), ThumbOuter = G(69), ThumbEdge = G(86), Red = Color.FromArgb(240, 96, 96),
            Shadow = Color.FromArgb(70, 0, 0, 0), MenuBack = G(40), MenuHi = G(60), MenuSep = G(64),
        };

        // Minibar's OLED (Discord Onyx style): pure black canvas, near-black raised surfaces, #1F1F24 hairlines
        public static readonly Palette Oled = new Palette
        {
            Mode = ThemeMode.Oled,
            Bg = H(0x000000), Nav = H(0x000000), Card = H(0x131316), CardSoft = H(0x0D0D10), CardHi = H(0x1A1A1E), CardHover = H(0x202026),
            RowIdle = H(0x08080A), NavHover = H(0x0D0D10),
            Field = H(0x131316), Chip = H(0x1A1A1E), Border = H(0x1F1F24), Hairline = H(0x1F1F24),
            Text = G(242), Sub = G(170), Dim = G(120), Track = H(0x2A2A30), ThumbOuter = H(0x202026), ThumbEdge = H(0x34343C), Red = Color.FromArgb(240, 96, 96),
            Shadow = Color.FromArgb(0, 0, 0, 0), MenuBack = H(0x0D0D10), MenuHi = H(0x1C1C21), MenuSep = H(0x1F1F24),
        };

        // Warm sand/stone beige editorial Light: #D8D0C3 canvas, #CEC5B6 nav, #E5DED2 elevated cards, #BEB4A4 warm hairlines
        public static readonly Palette Light = new Palette
        {
            Mode = ThemeMode.Light,
            Bg = H(0xD8D0C3), Nav = H(0xCEC5B6), Card = H(0xE5DED2), CardSoft = H(0xDED6C8), CardHi = H(0xDED6C8), CardHover = H(0xC6BCA9),
            RowIdle = H(0xDED6C8), NavHover = H(0xC6BCA9),
            Field = H(0xE5DED2), Chip = H(0xCFC6B7), Border = H(0xBEB4A4), Hairline = H(0xBEB4A4),
            Text = H(0x1A1714), Sub = H(0x574F46), Dim = H(0x665E54), Track = H(0xBFB6A7), ThumbOuter = H(0xF2EDE4), ThumbEdge = H(0xAFA594), Red = H(0xC42B1C),
            Shadow = Color.FromArgb(26, 26, 20, 14), MenuBack = H(0xE5DED2), MenuHi = H(0xCFC6B7), MenuSep = H(0xBEB4A4),
        };

        public static Palette For(ThemeMode m) => m == ThemeMode.Oled ? Oled : m == ThemeMode.Light ? Light : Dark;
    }

    // ---------------------------------------------------------------- Lexend, built into the exe (nothing installed on the PC)
    // Like Fizz's AppFonts: one PrivateFontCollection per file (GDI+ Font objects) plus AddFontMemResourceEx
    // (so TextRenderer / GDI finds the same faces). The memory stays allocated for the life of the process.
    // Lexend-Medium.ttf is family "Lexend Medium" (Regular style); Lexend-Bold.ttf is family "Lexend" with only
    // a Bold face, so it must be created with FontStyle.Bold. Anything failing: null, and Theme falls back to Segoe UI.
    static class AppFonts
    {
        public static FontFamily Medium, Bold;
        static readonly System.Drawing.Text.PrivateFontCollection[] pfc =
            { new System.Drawing.Text.PrivateFontCollection(), new System.Drawing.Text.PrivateFontCollection() };

        [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern IntPtr AddFontMemResourceEx(IntPtr pb, uint cb, IntPtr pdv, ref uint pcFonts);

        static AppFonts()
        {
            try
            {
                bool windows = Environment.OSVersion.Platform == PlatformID.Win32NT;
                var names = new[] { "fonts.Lexend-Medium.ttf", "fonts.Lexend-Bold.ttf" };
                for (int i = 0; i < names.Length; i++)
                {
                    byte[] data;
                    using (var st = typeof(AppFonts).Assembly.GetManifestResourceStream(names[i]))
                    {
                        if (st == null) return;
                        data = new byte[st.Length];
                        int read = 0;
                        while (read < data.Length) { int n = st.Read(data, read, data.Length - read); if (n <= 0) break; read += n; }
                    }
                    IntPtr mem = System.Runtime.InteropServices.Marshal.AllocCoTaskMem(data.Length);   // never freed: GDI and GDI+ read from it
                    System.Runtime.InteropServices.Marshal.Copy(data, 0, mem, data.Length);
                    pfc[i].AddMemoryFont(mem, data.Length);
                    if (windows)
                    {
                        uint count = 0;
                        if (AddFontMemResourceEx(mem, (uint)data.Length, IntPtr.Zero, ref count) == IntPtr.Zero) return;
                    }
                }
                if (pfc[0].Families.Length == 0 || pfc[1].Families.Length == 0) return;
                Medium = pfc[0].Families[0];
                Bold = pfc[1].Families[0];
            }
            catch { Medium = Bold = null; }
        }

        // render harness only (Mono doesn't draw memory fonts in controls): use the installed families instead
        public static void UseInstalled(string medium, string bold)
        {
            try { Medium = new FontFamily(medium); Bold = new FontFamily(bold); } catch { }
        }

        // the face each file has: Medium as Regular, Bold as Bold (new Font("Lexend", size) would throw: no Regular face)
        public static Font Make(FontFamily f, float size, bool bold)
        {
            if (f == null) return null;
            try
            {
                var want = bold ? FontStyle.Bold : FontStyle.Regular;
                var other = bold ? FontStyle.Regular : FontStyle.Bold;
                var style = f.IsStyleAvailable(want) ? want : f.IsStyleAvailable(other) ? other : (FontStyle?)null;
                return style == null ? null : new Font(f, size, style.Value);
            }
            catch { return null; }
        }
    }

    // Juice-style ring: dim track, accent arc for the level from 12 o'clock; muted = grey ring with a slash
    static class TrayArt
    {
        public static Icon Render(float level, bool muted, int size)
        {
            int sz = Math.Max(16, size), big = sz * 4;
            using (var hi = new Bitmap(big, big))
            using (var bmp = new Bitmap(sz, sz))
            {
                using (var g = Graphics.FromImage(hi))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);
                    float c = big / 2f, w = big * 0.19f, rm = big * 0.47f - w / 2;
                    var rr = new RectangleF(c - rm, c - rm, 2 * rm, 2 * rm);
                    using (var track = new Pen(Color.FromArgb(muted ? 60 : 72, 255, 255, 255), w)) g.DrawEllipse(track, rr);
                    if (muted)
                    {
                        using (var p = new Pen(Color.FromArgb(205, 205, 205), big * 0.15f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                            g.DrawLine(p, c - big * 0.26f, c + big * 0.26f, c + big * 0.26f, c - big * 0.26f);
                    }
                    else
                    {
                        float sweep = 360f * Math.Max(0, Math.Min(1, level));
                        if (sweep > 0.5f)
                            using (var p = new Pen(Theme.Accent, w) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                            {
                                if (sweep >= 359.5f) g.DrawEllipse(p, rr);
                                else g.DrawArc(p, rr, -90, sweep);
                            }
                        Theme.Disc(g, new PointF(c, c), big * 0.1f, Color.White);
                    }
                }
                using (var g = Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);
                    g.DrawImage(hi, new Rectangle(0, 0, sz, sz));
                }
                IntPtr h = bmp.GetHicon();
                using (var tmp = Icon.FromHandle(h))
                {
                    var ico = (Icon)tmp.Clone();
                    Native.DestroyIcon(h);
                    return ico;
                }
            }
        }
    }

    // ---------------------------------------------------------------- dark menu
    class DarkColors : ProfessionalColorTable
    {
        static Color Back => Theme.MenuBack;
        static Color Hi => Theme.MenuHi;
        public override Color ToolStripDropDownBackground => Back;
        public override Color ImageMarginGradientBegin => Back;
        public override Color ImageMarginGradientMiddle => Back;
        public override Color ImageMarginGradientEnd => Back;
        public override Color MenuBorder => Theme.Border;
        public override Color MenuItemBorder => Hi;
        public override Color MenuItemSelected => Hi;
        public override Color MenuItemSelectedGradientBegin => Hi;
        public override Color MenuItemSelectedGradientEnd => Hi;
        public override Color MenuItemPressedGradientBegin => Hi;
        public override Color MenuItemPressedGradientEnd => Hi;
        public override Color SeparatorDark => Theme.MenuSep;
        public override Color SeparatorLight => Back;
        public override Color CheckBackground => Back;
        public override Color CheckSelectedBackground => Hi;
        public override Color CheckPressedBackground => Hi;
    }

    sealed class BufferedMenuStrip : ContextMenuStrip
    {
        public BufferedMenuStrip()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            DoubleBuffered = true;
        }
    }

    static class Menus
    {
        // Windows 11 can round any popup itself; Windows 10 keeps the square menu
        public static readonly bool Win11 = Environment.OSVersion.Version.Major >= 10 && Environment.OSVersion.Version.Build >= 22000;

        public static ContextMenuStrip Make(Font font)
        {
            var renderer = new RoundRenderer();
            var m = new BufferedMenuStrip { Renderer = renderer, Font = font, ShowImageMargin = true, ShowCheckMargin = false };
            m.Padding = new Padding(4, 5, 4, 5);
            m.ItemAdded += (o, e) =>
            {
                e.Item.MouseEnter += (s2, e2) => m.Invalidate();
                e.Item.MouseLeave += (s2, e2) => m.Invalidate();
            };
            m.Opened += (o, e) => renderer.Reset();
            m.Closed += (o, e) => { renderer.Reset(); Motion.StopForWindow(m); };
            if (Win11)
            {
                m.DropShadowEnabled = false;          // the old square shadow; DWM draws a rounded one
                m.HandleCreated += (o, e) => Round(m.Handle);
                m.Opened += (o, e) => Round(m.Handle);
            }
            return m;
        }

        static void Round(IntPtr h)
        {
            try
            {
                int round = 2; Native.DwmSetWindowAttribute(h, 33, ref round, 4);        // rounded corners
                int dark = Theme.IsLight ? 0 : 1; Native.DwmSetWindowAttribute(h, 20, ref dark, 4);
                int border = Theme.ColorRef(Theme.Border);
                Native.DwmSetWindowAttribute(h, 34, ref border, 4);                      // thin border in our palette
            }
            catch { }
        }
    }

    // Spring-gliding rounded hover pill menu renderer across Dark, OLED, and warm Light.
    class RoundRenderer : ToolStripProfessionalRenderer
    {
        bool seeded;
        float lastY, lastH;

        public RoundRenderer() : base(new DarkColors()) { RoundedEdges = false; }

        public void Reset() => seeded = false;

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.MenuBack);
            if (!(e.ToolStrip is ToolStripDropDown strip)) return;

            ToolStripItem sel = null;
            foreach (ToolStripItem it in strip.Items)
            {
                if (it.Selected && it.Enabled && !(it is ToolStripSeparator)) { sel = it; break; }
            }

            if (sel != null)
            {
                float targetY = sel.Bounds.Y + 1f;
                float targetH = Math.Max(4f, sel.Bounds.Height - 2f);
                if (!seeded)
                {
                    seeded = true;
                    lastY = Motion.StartTween(strip, "menuY_seed", targetY, targetY, 1f);
                    lastY = targetY;
                    lastH = targetH;
                    Motion.Spring(strip, "menuY", targetY, 40f);
                    Motion.Spring(strip, "menuH", targetH, 40f);
                }
                lastY = Motion.Spring(strip, "menuY", targetY, 40f);
                lastH = Motion.Spring(strip, "menuH", targetH, 40f);
            }

            float alpha = Motion.Tween(strip, "menuA", sel != null ? 1f : 0f, 115f);
            if (!seeded || alpha <= 0.02f || strip.Width <= 8) return;

            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var pill = new RectangleF(3f, lastY, strip.Width - 6f, Math.Max(4f, lastH));
            Color hi = Color.FromArgb((int)Math.Round(255 * alpha), Theme.MenuHi);
            Color topHi = Theme.IsLight
                ? Color.FromArgb((int)Math.Round(115 * alpha), 242, 237, 228)
                : Color.FromArgb((int)Math.Round(24 * alpha), 255, 255, 255);

            using (var path = Surface.RoundPath(pill, 6f))
            {
                g.FillPath(Surface.Brush(hi), path);
                var st = g.Save();
                g.SetClip(new RectangleF(pill.X, pill.Y, pill.Width, Math.Min(8f, pill.Height * 0.5f)), CombineMode.Intersect);
                var rim = new RectangleF(pill.X + 0.5f, pill.Y + 0.5f, pill.Width - 1f, pill.Height - 1f);
                using (var rp = Surface.RoundPath(rim, 5.5f))
                    g.DrawPath(Surface.PenOf(topHi, 1f), rp);
                g.Restore(st);
            }
            g.SmoothingMode = old;
        }

        // on Windows 11 the window itself is rounded with a DWM border, so skip the square one
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (Menus.Win11 && e.ToolStrip is ToolStripDropDown) return;
            base.OnRenderToolStripBorder(e);
        }

        // single gliding pill is rendered in OnRenderToolStripBackground above
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!(e.ToolStrip is ToolStripDropDown)) base.OnRenderMenuItemBackground(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            var g = e.Graphics;
            int y = e.Item.Height / 2;
            g.DrawLine(Surface.PenOf(Theme.MenuSep, 1f), 8, y, e.Item.Width - 8, y);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? (e.Item is ToolStripMenuItem mi && mi.ShortcutKeyDisplayString == e.Text ? Theme.Dim : Theme.Text) : Theme.Dim;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Theme.Sub;
            base.OnRenderArrow(e);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            using (var f = new Font(Theme.IconFont, 9f))
                TextRenderer.DrawText(e.Graphics, Theme.GCheck, f, e.ImageRectangle, Theme.AccentText,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    class DarkRenderer : RoundRenderer { }
}
