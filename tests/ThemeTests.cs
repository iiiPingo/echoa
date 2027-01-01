using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace Echoa
{
    // 1.8.0: Dark / OLED / Light, like Minibar
    static partial class Tests
    {
        static void RunThemes()
        {
            T("theme: settings read and write theme=", ThemeSetting);
            T("theme: Dark is the deep gradient look", ThemeDarkUnchanged);
            T("theme: OLED and Light set every colour", ThemeComplete);
            T("theme: roles carry over when switching", ThemeRemap);
            T("theme: accent text darkens only on Light", ThemeAccentText);
            T("theme: a spring past its end still mixes a colour", ThemeMixPast);
            T("theme: the main window recolours live and comes back exactly", ThemeLiveWindow);
            UI("theme: the flyout follows the theme", ThemeLiveFlyout);
            T("theme: the page runs to the top edge, without a line", ThemeHairline);
            Theme.SetMode(ThemeMode.Dark);
        }

        static void ThemeMixPast()
        {
            Color a = Color.FromArgb(40, 40, 40), b = Color.FromArgb(255, 250, 255);
            Check(Theme.Mix(a, b, 1.02f) == Theme.Mix(a, b, 1) && Theme.Mix(a, b, 1) == b, "past the end");
            Check(Theme.Mix(b, a, -.02f) == b, "before the start");
        }

        static void ThemeSetting()
        {
            Check(Settings.Parse(new[] { "theme=oled" }).Theme == "oled", "oled");
            Check(Settings.Parse(new[] { "theme= LIGHT " }).Theme == "dark", "light is off for now: dark");
            Check(Settings.Parse(new[] { "theme=purple" }).Theme == "dark", "unknown = dark");
            Check(Settings.Parse(new[] { "volumememory=1" }).Theme == "dark", "missing = dark");
            Check(new Settings { Theme = "oled" }.Serialize().Contains("theme=oled"), "written");
            Check(Theme.ParseMode(null) == ThemeMode.Dark, "null = dark");
        }

        // 2.0: Dark is Refill's deep gradient look; every surface is glass laid over the page, so mixes of them still work
        static void ThemeDarkUnchanged()
        {
            var d = Palette.Dark;
            Check(Theme.Hex(d.CanvasTop) == "#1E1C27" && Theme.Hex(d.CanvasBottom) == "#0E0D13", "Dark canvas " + Theme.Hex(d.CanvasTop) + " to " + Theme.Hex(d.CanvasBottom));
            Check(d.CanvasTop.GetBrightness() > d.CanvasBottom.GetBrightness(), "lighter at the top");
            Check(d.Card.GetBrightness() > d.Bg.GetBrightness() && d.CardHi.GetBrightness() > d.Card.GetBrightness() && d.CardHover.GetBrightness() > d.CardHi.GetBrightness(), "cards get lighter as they rise");
            Check(d.Nav.GetBrightness() < d.Bg.GetBrightness(), "the side menu is darker than the page");
            Check(d.Text.ToArgb() == Color.FromArgb(0xF5, 0xF4, 0xF8).ToArgb(), "Text");
            Check(d.Shadow.A > 0, "Shadow");
        }

        static IEnumerable<FieldInfo> PaletteColours() => typeof(Palette).GetFields(BindingFlags.Instance | BindingFlags.Public).Where(f => f.FieldType == typeof(Color));

        static void ThemeComplete()
        {
            foreach (var p in new[] { Palette.Oled, Palette.Light })
                foreach (var f in PaletteColours())
                    Check(!((Color)f.GetValue(p)).IsEmpty, p.Mode + " has no " + f.Name);
            Check(Palette.Oled.Bg.ToArgb() == Color.Black.ToArgb(), "OLED is pure black");
            Check(Palette.Light.Text.GetBrightness() < 0.2f && Palette.Light.Bg.GetBrightness() > 0.75f, "Light is dark ink on a light page");
        }

        static void ThemeRemap()
        {
            Theme.SetMode(ThemeMode.Dark);
            var acc = Theme.AccentText;
            Theme.SetMode(ThemeMode.Light);
            Check(Theme.Remap(Palette.Dark.Bg, Palette.Dark, acc) == Palette.Light.Bg, "Bg");
            Check(Theme.Remap(Palette.Dark.Sub, Palette.Dark, acc) == Palette.Light.Sub, "Sub");
            Check(Theme.Remap(Palette.Dark.Field, Palette.Dark, acc) == Palette.Light.Field, "Field");
            Check(Theme.Remap(Color.FromArgb(1, 2, 3), Palette.Dark, acc) == Color.FromArgb(1, 2, 3), "other colours are left alone");
            Theme.SetMode(ThemeMode.Dark);
        }

        static void ThemeAccentText()
        {
            Theme.SetMode(ThemeMode.Dark); Check(Theme.AccentText == Theme.Accent, "dark");
            Theme.SetMode(ThemeMode.Oled); Check(Theme.AccentText == Theme.Accent, "oled");
            Theme.SetMode(ThemeMode.Light); Check(Theme.AccentText.GetBrightness() < Theme.Accent.GetBrightness(), "light is darker");
            Theme.SetMode(ThemeMode.Dark);
        }

        static List<string> Colours(Control c, List<string> into = null)
        {
            into = into ?? new List<string>();
            into.Add(c.GetType().Name + ":" + c.BackColor.ToArgb() + "/" + c.ForeColor.ToArgb());
            foreach (Control k in c.Controls) Colours(k, into);
            return into;
        }

        static void AllNative(Control c, Action<Control> check) { if (c is Label || c is TextBox || c.GetType() == typeof(Panel)) check(c); foreach (Control k in c.Controls) AllNative(k, check); }

        static void ThemeLiveWindow()
        {
            Theme.SetMode(ThemeMode.Dark);
            var h = Host();
            var w = Window(h, "Settings", null);
            h.Main = w;
            try
            {
                var start = Colours(w);
                foreach (var m in new[] { ThemeMode.Oled })
                {
                    h.SetTheme(m);
                    Check(w.BackColor == Theme.Bg, m + ": window");
                    AllNative(w, c =>
                    {
                        // 2.0: controls on a Settings or Devices card take the card's colour (their own back is the glass key)
                        bool onCard = c.Parent is CardPanel || c is CardPanel;
                        Check(c.BackColor == Theme.Bg || c.BackColor == Theme.Field || (onCard && c.BackColor == Theme.Card), m + ": " + c.GetType().Name + " back " + c.BackColor);
                        if (c is Label || c is TextBox) Check(c.ForeColor == Theme.Text || c.ForeColor == Theme.Sub || c.ForeColor == Theme.Dim || c.ForeColor == Theme.AccentText, m + ": " + c.GetType().Name + " text " + c.ForeColor);
                    });
                    Check(Settings.Parse(h.S.Serialize().ToArray()).Theme == Theme.ModeName(m), m + ": saved");
                }
                h.SetTheme(ThemeMode.Dark);
                var end = Colours(w);
                var diff = Enumerable.Range(0, Math.Min(start.Count, end.Count)).Where(i => start[i] != end[i]).Select(i => start[i] + " -> " + end[i]).ToList();
                Check(start.Count == end.Count && diff.Count == 0, "Dark came back different: " + string.Join("; ", diff.Take(4)));
            }
            finally { w.Dispose(); Theme.SetMode(ThemeMode.Dark); }
        }

        static void ThemeLiveFlyout()
        {
            Theme.SetMode(ThemeMode.Dark);
            var h = Host();
            var p = Flyout(h);
            h.Panel = p;
            try
            {
                h.SetTheme(ThemeMode.Light);
                Check(p.BackColor == Palette.Light.Bg, "light");
                using (var b = new Bitmap(p.ClientSize.Width, p.ClientSize.Height))
                {
                    using (var g = Graphics.FromImage(b)) { g.Clear(Theme.Bg); p.PaintAll(g); }
                    var px = b.GetPixel(2, b.Height / 2); var bg = Palette.Light.Bg;   // the page is a gradient with a little grain: near is right
                    Check(Math.Abs(px.R - bg.R) <= 8 && Math.Abs(px.G - bg.G) <= 8 && Math.Abs(px.B - bg.B) <= 8, "flyout canvas is light: " + px);
                }
                h.SetTheme(ThemeMode.Oled);
                Check(p.BackColor == Color.FromArgb(0, 0, 0), "oled");
                h.SetTheme(ThemeMode.Dark);
                Check(p.BackColor == Palette.Dark.Bg, "dark");
            }
            finally { p.Dispose(); Theme.SetMode(ThemeMode.Dark); }
        }

        static void ThemeHairline()
        {
            Theme.SetMode(ThemeMode.Dark);
            var h = Host();
            var w = Window(h, "Inputs", null);
            h.Main = w;
            try
            {
                int x = w.ClientSize.Width / 2;
                Color Top() { using (var b = new Bitmap(w.Width, w.Height)) { w.DrawToBitmap(b, new Rectangle(0, 0, w.Width, w.Height)); var o = w.PointToScreen(Point.Empty); return b.GetPixel(o.X - w.Left + x, o.Y - w.Top); } }
                var darkTop = Top();
                foreach (var m in new[] { ThemeMode.Oled, ThemeMode.Light })
                {
                    h.SetTheme(m); Pump(30);
                    Check(Top().ToArgb() != Theme.Hairline.ToArgb(), m + ": a line at the top");
                }
                h.SetTheme(ThemeMode.Dark); Pump(30);
                Check(Top().ToArgb() == darkTop.ToArgb(), "Dark changed");
            }
            finally { w.Dispose(); Theme.SetMode(ThemeMode.Dark); }
        }

        // ---------------------------------------------------------------- pictures for a look (not a test)
        // a window's client area with every visible child drawn in place (Mono's DrawToBitmap leaves child controls out)
        internal static Bitmap SnapWindow(Form w)
        {
            var b = new Bitmap(w.ClientSize.Width, w.ClientSize.Height);
            using (var g = Graphics.FromImage(b))
            {
                g.Clear(Theme.Bg);
                using (var pe = new PaintEventArgs(g, new Rectangle(Point.Empty, w.ClientSize)))
                    typeof(Control).GetMethod("OnPaint", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(w, new object[] { pe });
                for (int i = w.Controls.Count - 1; i >= 0; i--) SnapChild(g, w.Controls[i], w.Controls[i].Location);
            }
            return b;
        }
        static void SnapChild(Graphics g, Control c, Point at)
        {
            if (!c.Visible || c.Width <= 0 || c.Height <= 0) return;
            var st = g.Save();
            g.TranslateTransform(at.X, at.Y);
            g.SetClip(new Rectangle(0, 0, c.Width, c.Height), System.Drawing.Drawing2D.CombineMode.Intersect);
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            using (var pe = new PaintEventArgs(g, new Rectangle(0, 0, c.Width, c.Height)))
            {
                try { typeof(Control).GetMethod("OnPaintBackground", flags).Invoke(c, new object[] { pe }); } catch { }
                try { c.GetType().GetMethod("OnPaint", flags, null, new[] { typeof(PaintEventArgs) }, null).Invoke(c, new object[] { pe }); } catch { }
            }
            g.Restore(st);
            // children in z-order: the last added is at the back
            for (int i = c.Controls.Count - 1; i >= 0; i--)
            {
                var k = c.Controls[i];
                SnapChild(g, k, new Point(at.X + k.Left, at.Y + k.Top));
            }
        }

        static void RenderThemes(string dir)
        {
            Directory.CreateDirectory(dir);
            var h = Host();
            h.Snap.Inputs.Add(Dev("M1", true));
            h.Snap.Devices[1].Muted = true;
            h.Media = new NowPlaying { Title = "Song title", Artist = "Artist", Playing = true };
            var w = Window(h, "Inputs", null);
            var p = Flyout(h);
            h.Main = w; h.Panel = p;
            h.Shazams.Add(new ShazamFind { Time = DateTime.Now.AddDays(-3), Title = "Older song", Artist = "Another artist", Key = "" });
            h.Shazams.Add(new ShazamFind { Time = DateTime.Now, Title = "Found song", Artist = "Some artist", Key = "" });
            w.ShazamsChanged();
            string[] pages = { "Inputs", "Devices", "Apps", "Shazams", "Settings" };
            foreach (var m in new[] { ThemeMode.Dark, ThemeMode.Oled, ThemeMode.Light })
            {
                h.SetTheme(m);
                p.ModelChanged(); p.Relayout(); Pump(200);
                using (var b = new Bitmap(p.ClientSize.Width, p.ClientSize.Height))
                {
                    using (var g = Graphics.FromImage(b)) { g.Clear(Theme.Bg); p.PaintAll(g); }
                    b.Save(Path.Combine(dir, Theme.ModeName(m) + "-flyout.png"));
                }
                for (int i = 0; i < pages.Length; i++)
                {
                    w.ShowPageForTest(i); Pump(60);
                    using (var b = SnapWindow(w))
                        b.Save(Path.Combine(dir, Theme.ModeName(m) + "-" + i + "-" + pages[i] + ".png"));
                }
            }
            // the song strip: nothing playing, listening (mid-animation), found, and open Song Found card
            var media = h.Media;
            using (var sampleArt = new Bitmap(80, 80))
            {
                using (var ag = Graphics.FromImage(sampleArt))
                {
                    ag.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    using (var br = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 80, 80), Color.FromArgb(46, 26, 71), Color.FromArgb(217, 102, 134), 45f))
                        ag.FillRectangle(br, 0, 0, 80, 80);
                    using (var sun = new SolidBrush(Color.FromArgb(245, 200, 110)))
                        ag.FillEllipse(sun, 22, 18, 36, 36);
                }
                foreach (var m in new[] { ThemeMode.Dark, ThemeMode.Oled, ThemeMode.Light })
                {
                    h.SetTheme(m);
                    void Shot(string name)
                    {
                        p.Relayout(); Pump(30);
                        using (var b = new Bitmap(p.ClientSize.Width, p.ClientSize.Height))
                        {
                            using (var g = Graphics.FromImage(b)) { g.Clear(Theme.Bg); p.PaintAll(g); }
                            b.Save(Path.Combine(dir, Theme.ModeName(m) + "-flyout-" + name + ".png"));
                        }
                    }
                    h.Media = null; h.ShazamPhase = ShazamPhase.Idle; Shot("song-idle");
                    h.ShazamPhase = ShazamPhase.Listening; p.PulseSecondsForTest = 0.42; Shot("song-listening");
                    h.Media = media; Shot("song-listening-media");
                    p.PulseSecondsForTest = null;
                    h.ShazamPhase = ShazamPhase.Found;
                    h.ShazamFound = new ShazamFind { Title = "A found song with a long title", Artist = "The artist", Album = "Midnight Drive", Art = sampleArt };
                    Shot("song-found");
                    p.OpenSongCardForTest(true);
                    Shot("song-card");
                    p.OpenSongCardForTest(false);
                    h.Media = null; h.ShazamPhase = ShazamPhase.Message; h.ShazamMessage = "Couldn't find it"; Shot("song-message");
                    h.ShazamPhase = ShazamPhase.Idle; h.ShazamFound = null; h.Media = media;
                }
            }
            // the sidebar folded to icons, in each theme
            w.SetSidebarForTest(true);
            foreach (var m in new[] { ThemeMode.Dark, ThemeMode.Oled, ThemeMode.Light })
            {
                h.SetTheme(m);
                w.ShowPageForTest(0); Pump(60);
                using (var b = SnapWindow(w))
                    b.Save(Path.Combine(dir, Theme.ModeName(m) + "-collapsed.png"));
            }
            w.SetSidebarForTest(false);
            w.Dispose(); p.Dispose();
            // Size (UI zoom): Small and Larger, Settings and the flyout, in Dark
            h.SetTheme(ThemeMode.Dark);
            foreach (var z in new[] { 90, 130 })
            {
                Theme.Zoom = z / 100f; h.S.Zoom = z;
                var zw = Window(h, "Settings", null);
                var zp = Flyout(h);
                zw.ShowPageForTest(4); Pump(80);
                using (var b = SnapWindow(zw)) b.Save(Path.Combine(dir, "dark-size" + z + "-Settings.png"));
                zp.ModelChanged(); zp.Relayout(); Pump(120);
                using (var b = new Bitmap(zp.ClientSize.Width, zp.ClientSize.Height))
                {
                    using (var g = Graphics.FromImage(b)) { g.Clear(Theme.Bg); zp.PaintAll(g); }
                    b.Save(Path.Combine(dir, "dark-size" + z + "-flyout.png"));
                }
                zw.Dispose(); zp.Dispose();
            }
            Theme.Zoom = 1f; h.S.Zoom = 100;
            // the smallest window, where layouts run out of room first: Devices and Settings, in OLED
            h.SetTheme(ThemeMode.Oled);
            var mw = Window(h, "Settings", null);
            mw.Size = mw.LeastForTest;
            foreach (var pg in new[] { 1, 4 })
            {
                mw.ShowPageForTest(pg); Pump(400);
                using (var b = SnapWindow(mw)) b.Save(Path.Combine(dir, "oled-min-" + (pg == 1 ? "Devices" : "Settings") + ".png"));
            }
            mw.Dispose();
            h.SetTheme(ThemeMode.Dark);
            Console.WriteLine("rendered to " + dir);
        }
    }
}
