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
            T("theme: Dark is the original look, value for value", ThemeDarkUnchanged);
            T("theme: OLED and Light set every colour", ThemeComplete);
            T("theme: roles carry over when switching", ThemeRemap);
            T("theme: accent text darkens only on Light", ThemeAccentText);
            UI("theme: the main window recolours live and comes back exactly", ThemeLiveWindow);
            UI("theme: the flyout follows the theme", ThemeLiveFlyout);
            UI("theme: OLED and Light draw a hairline under the title bar", ThemeHairline);
            Theme.SetMode(ThemeMode.Dark);
        }

        static void ThemeSetting()
        {
            Check(Settings.Parse(new[] { "theme=oled" }).Theme == "oled", "oled");
            Check(Settings.Parse(new[] { "theme= LIGHT " }).Theme == "light", "light, any case");
            Check(Settings.Parse(new[] { "theme=purple" }).Theme == "dark", "unknown = dark");
            Check(Settings.Parse(new[] { "volumememory=1" }).Theme == "dark", "missing = dark");
            Check(new Settings { Theme = "light" }.Serialize().Contains("theme=light"), "written");
            Check(Theme.ParseMode(null) == ThemeMode.Dark, "null = dark");
        }

        static void ThemeDarkUnchanged()
        {
            var d = Palette.Dark;
            void Is(Color c, int r, int g, int b, string n) => Check(c.A == 255 && c.R == r && c.G == g && c.B == b, n + " is " + c);
            Is(d.Bg, 32, 32, 32, "Bg"); Is(d.Nav, 27, 27, 27, "Nav"); Is(d.Card, 45, 45, 45, "Card"); Is(d.CardSoft, 39, 39, 39, "CardSoft");
            Is(d.CardHi, 52, 52, 52, "CardHi"); Is(d.CardHover, 58, 58, 58, "CardHover"); Is(d.RowIdle, 36, 36, 36, "RowIdle"); Is(d.NavHover, 36, 36, 36, "NavHover");
            Is(d.Field, 52, 52, 52, "Field"); Is(d.Chip, 52, 52, 52, "Chip"); Is(d.Border, 62, 62, 62, "Border");
            Is(d.Text, 242, 242, 242, "Text"); Is(d.Sub, 170, 170, 170, "Sub"); Is(d.Dim, 120, 120, 120, "Dim"); Is(d.Track, 88, 88, 88, "Track");
            Is(d.ThumbOuter, 69, 69, 69, "ThumbOuter"); Is(d.ThumbEdge, 86, 86, 86, "ThumbEdge"); Is(d.Red, 240, 96, 96, "Red");
            Is(d.MenuBack, 40, 40, 40, "MenuBack"); Is(d.MenuHi, 60, 60, 60, "MenuHi"); Is(d.MenuSep, 64, 64, 64, "MenuSep");
            Check(d.Shadow.ToArgb() == Color.FromArgb(70, 0, 0, 0).ToArgb(), "Shadow");
            Check(d.Hairline.IsEmpty, "no hairline on Dark");
        }

        static IEnumerable<FieldInfo> PaletteColours() => typeof(Palette).GetFields(BindingFlags.Instance | BindingFlags.Public).Where(f => f.FieldType == typeof(Color));

        static void ThemeComplete()
        {
            foreach (var p in new[] { Palette.Oled, Palette.Light })
                foreach (var f in PaletteColours())
                    Check(!((Color)f.GetValue(p)).IsEmpty, p.Mode + " has no " + f.Name);
            Check(Palette.Oled.Bg.ToArgb() == Color.Black.ToArgb(), "OLED is pure black");
            Check(Palette.Light.Text.GetBrightness() < 0.2f && Palette.Light.Bg.GetBrightness() > 0.85f, "Light is warm dark ink on soft beige");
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
                foreach (var m in new[] { ThemeMode.Light, ThemeMode.Oled, ThemeMode.Light })
                {
                    h.SetTheme(m);
                    Check(w.BackColor == Theme.Bg, m + ": window");
                    AllNative(w, c =>
                    {
                        Check(c.BackColor == Theme.Bg || c.BackColor == Theme.Field, m + ": " + c.GetType().Name + " back " + c.BackColor);
                        if (c is Label || c is TextBox) Check(c.ForeColor == Theme.Text || c.ForeColor == Theme.Sub || c.ForeColor == Theme.Dim, m + ": " + c.GetType().Name + " text " + c.ForeColor);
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
                    Check(b.GetPixel(2, b.Height / 2).ToArgb() == Palette.Light.Bg.ToArgb(), "flyout canvas is light");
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
                int x = w.ClientSize.Width - 30;
                Color Top() { using (var b = new Bitmap(w.Width, w.Height)) { w.DrawToBitmap(b, new Rectangle(0, 0, w.Width, w.Height)); var o = w.PointToScreen(Point.Empty); return b.GetPixel(o.X - w.Left + x, o.Y - w.Top); } }
                var darkTop = Top();
                foreach (var m in new[] { ThemeMode.Oled, ThemeMode.Light })
                {
                    h.SetTheme(m); Pump(30);
                    Check(Top().ToArgb() == Theme.Hairline.ToArgb(), m + ": no hairline, got " + Top());
                }
                h.SetTheme(ThemeMode.Dark); Pump(30);
                Check(Top().ToArgb() == darkTop.ToArgb(), "Dark changed");
            }
            finally { w.Dispose(); Theme.SetMode(ThemeMode.Dark); }
        }

        // ---------------------------------------------------------------- pictures for a look (not a test)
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
                    using (var b = new Bitmap(w.Width, w.Height))
                    {
                        w.DrawToBitmap(b, new Rectangle(0, 0, w.Width, w.Height));
                        b.Save(Path.Combine(dir, Theme.ModeName(m) + "-" + i + "-" + pages[i] + ".png"));
                    }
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
                using (var b = new Bitmap(w.Width, w.Height))
                {
                    w.DrawToBitmap(b, new Rectangle(0, 0, w.Width, w.Height));
                    b.Save(Path.Combine(dir, Theme.ModeName(m) + "-collapsed.png"));
                }
            }
            w.SetSidebarForTest(false);
            w.Dispose(); p.Dispose();
            Console.WriteLine("rendered to " + dir);
        }
    }
}
