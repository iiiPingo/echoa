using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Echoa
{
    // 2.0 premium look: glass surfaces, keyboard-only focus rings, Size (UI zoom), drawn icons and the Settings cards.
    static partial class Tests
    {
        static void RunPremium()
        {
            T("premium: glass surfaces lay back over the page to the solid colour", PremiumGlassRoundTrip);
            T("premium: popups stay solid inside Theme.Opaque()", PremiumOpaqueScope);
            T("premium: focus rings show only after Tab or arrows, and a click hides them", PremiumFocusRingRules);
            T("premium: no owner-drawn ring keys off Focused alone", PremiumNoFocusedRings);
            T("premium: Size snaps to 90, 100, 115, 130 and round-trips", PremiumZoomSetting);
            T("premium: every icon glyph in the code has a drawn shape", PremiumDrawnCoverage);
            T("premium: Settings cards share one centred column", PremiumSettingsCards);
            T("premium: Minibar's Apply theme to all is read back from settings.ini", PremiumOutsideTheme);
            T("premium: theme previews (OLED, Dark) fill the Look card and show the chosen theme", PremiumThemePicker);
            T("premium: every Settings row ends at the card's right inset", PremiumRightInset);
            T("premium: the drawn + and - sit exactly on their centre", PremiumPlusMinus);
        }

        static Color OverOf(Color fg, Color bg)
        {
            float a = fg.A / 255f;
            return Color.FromArgb((int)Math.Round(fg.R * a + bg.R * (1 - a)), (int)Math.Round(fg.G * a + bg.G * (1 - a)), (int)Math.Round(fg.B * a + bg.B * (1 - a)));
        }

        static void PremiumGlassRoundTrip()
        {
            var keep = Theme.Mode;
            try
            {
                foreach (ThemeMode m in Enum.GetValues(typeof(ThemeMode)))
                {
                    Theme.SetMode(m);
                    foreach (var c in new[] { Theme.Card, Theme.CardHi, Theme.CardHover, Theme.Nav })
                    {
                        var g = Theme.Glass(c);
                        if (g.A == 255) continue;   // OLED black surfaces may stay solid
                        var back = OverOf(g, Theme.Bg);
                        Check(Math.Abs(back.R - c.R) <= 3 && Math.Abs(back.G - c.G) <= 3 && Math.Abs(back.B - c.B) <= 3, m + " " + Theme.Hex(c) + " came back as " + Theme.Hex(back));
                        Check(g.A <= 160, m + " glass too solid: " + g.A);
                    }
                    Check(Theme.Glass(Theme.Text).A == 255 && Theme.Glass(Theme.Field).A == 255, m + " text and fields stay solid");
                }
            }
            finally { Theme.SetMode(keep); }
        }

        static void PremiumOpaqueScope()
        {
            var c = Theme.Card;
            using (Theme.Opaque()) Check(Theme.Glass(c).A == 255, "solid inside the scope");
            Check(Theme.Glass(c).A < 255 || Theme.Mode == ThemeMode.Oled, "glass again after the scope");
        }

        static void PremiumFocusRingRules()
        {
            var keep = FocusRing.Keyboard;
            try
            {
                FocusRing.SetForTest(false);
                FocusRing.Saw(0x0100, Keys.Tab, altOrWin: true);
                Check(!FocusRing.Keyboard, "Alt+Tab does not turn rings on");
                FocusRing.Saw(0x0100, Keys.A);
                Check(!FocusRing.Keyboard, "typing a letter does not turn rings on");
                FocusRing.Saw(0x0100, Keys.Tab);
                Check(FocusRing.Keyboard, "Tab turns rings on");
                FocusRing.Saw(0x0201, Keys.None);
                Check(!FocusRing.Keyboard, "a click turns them off");
                FocusRing.Saw(0x0100, Keys.Down);
                Check(FocusRing.Keyboard, "an arrow turns them on");
                FocusRing.Saw(0x00A1, Keys.None);
                Check(!FocusRing.Keyboard, "a title bar click turns them off");
            }
            finally { FocusRing.SetForTest(keep); }
        }

        static string SrcDir()
        {
            for (var d = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory); d != null; d = d.Parent)
            {
                var s = Path.Combine(d.FullName, "src");
                if (File.Exists(Path.Combine(s, "Theme.cs"))) return s;
            }
            return null;
        }

        static void PremiumNoFocusedRings()
        {
            var src = SrcDir();
            Check(src != null, "src folder not found");
            var ctl = File.ReadAllText(Path.Combine(src, "Controls.cs"));
            // the ring animation target must come from Ring (keyboard mode), never from a bare Focused
            var bad = Regex.Matches(ctl, @"focusT[^;\n]*(?<![\.\w])Focused\b").Cast<Match>().Select(m => m.Value).ToList();
            Check(bad.Count == 0, "ring keyed off Focused: " + string.Join(" | ", bad));
            Check(Regex.Matches(ctl, @"\bRing\b").Count >= 5, "controls use Ring");
        }

        static void PremiumZoomSetting()
        {
            Check(Theme.SnapZoom(87) == 90 && Theme.SnapZoom(100) == 100 && Theme.SnapZoom(120) == 115 && Theme.SnapZoom(124) == 130 && Theme.SnapZoom(400) == 130 && Theme.SnapZoom(0) == 100, "snapping");
            var s = new Settings();
            Check(s.Zoom == 100, "default Normal");
            s.Zoom = 130;
            var back = Settings.Parse(s.Serialize());
            Check(back.Zoom == 130, "round trip " + back.Zoom);
            Check(Settings.Parse(new[] { "zoom=117" }).Zoom == 115, "hand-edited value snaps");
        }

        static void PremiumDrawnCoverage()
        {
            var src = SrcDir();
            Check(src != null, "src folder not found");
            var missing = Directory.GetFiles(src, "*.cs")
                .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\\u(E[0-9A-F]{3})").Cast<Match>().Select(m => (char)Convert.ToInt32(m.Groups[1].Value, 16)))
                .Distinct().Where(ch => !Drawn.Has(ch.ToString())).Select(ch => ((int)ch).ToString("X4")).ToList();
            Check(missing.Count == 0, "no drawn shape for " + string.Join(", ", missing));
        }

        static void PremiumSettingsCards()
        {
            var h = Host();
            var w = Window(h, "Settings", null);
            try
            {
                foreach (var size in new[] { new Size(760, 560), new Size(1200, 760) })
                {
                    w.Size = size; Pump(60);
                    var cards = w.SettingsCardsForTest;
                    Check(cards.Count >= 4, "cards " + cards.Count);
                    Check(cards.Select(c => c.Width).Distinct().Count() == 1, "equal widths: " + string.Join(",", cards.Select(c => c.Width)));
                    Check(cards.Select(c => c.Left).Distinct().Count() == 1, "one column");
                    var body = cards[0].Parent;
                    int left = cards[0].Left, right = body.ClientSize.Width - cards[0].Right;
                    Check(Math.Abs(left - right) <= 2 || cards[0].Width >= body.ClientSize.Width - 40, "centred: " + left + " vs " + right);
                    foreach (var c in cards) foreach (Control k in c.Controls) Check(k.Right <= c.Width && k.Left >= 0, "inside its card: " + k.GetType().Name);
                }
            }
            finally { w.Close(); w.Dispose(); }
        }
    
        static void PremiumThemePicker()
        {
            var h = Host();
            var w = Window(h, "Settings", null);
            try
            {
                foreach (var size in new[] { w.LeastForTest, new Size(1200, 760) })
                {
                    w.Size = size; Pump(60);
                    var cards = w.SettingsCardsForTest;
                    var pick = cards.SelectMany(c => c.Controls.Cast<Control>()).OfType<ThemePicker>().Single();
                    Check(pick.Mode == Theme.Mode, "shows " + pick.Mode + ", theme is " + Theme.Mode);
                    var card = pick.Parent;
                    var title = card.Controls.OfType<SLabel>().First();
                    Check(pick.Left == title.Left && pick.Right == title.Right, "spans the card: " + pick.Bounds + " vs title " + title.Bounds);
                    for (int i = 0; i < ThemePicker.Modes.Length; i++)
                    {
                        var r = pick.CardRect(i);
                        Check(r.Width >= 60 && r.Left >= 0 && r.Right <= pick.Width, "preview " + i + " " + r);
                        if (i > 0) Check(r.Left > pick.CardRect(i - 1).Right, "previews do not overlap");
                    }
                    Check(pick.CardRect(ThemePicker.Modes.Length - 1).Right == pick.Width && pick.CardRect(0).Left == 0, "previews end at both edges");
                }
                var keep = Theme.Mode;
                try
                {
                    var pick = w.SettingsCardsForTest.SelectMany(c => c.Controls.Cast<Control>()).OfType<ThemePicker>().Single();
                    ThemeMode got = keep;
                    pick.Picked += m => got = m;
                    int other = Array.IndexOf(ThemePicker.Modes, keep) == 0 ? 1 : 0;
                    pick.Pick(other);
                    Check(got == ThemePicker.Modes[other] && pick.Mode == got, "Pick raises the theme");
                    var src = File.ReadAllText(Path.Combine(SrcDir(), "MainWindow.cs"));
                    Check(src.Contains("themePick.Mode = Theme.Mode"), "Apply theme to all moves the selection too");
                    pick.Mode = keep;
                }
                finally { Theme.SetMode(keep); }
            }
            finally { w.Close(); w.Dispose(); }
        }

        static void PremiumRightInset()
        {
            var h = Host();
            var w = Window(h, "Settings", null);
            try
            {
                foreach (var size in new[] { w.LeastForTest, new Size(1200, 760) })
                {
                    w.Size = size; Pump(60);
                    foreach (var card in w.SettingsCardsForTest)
                    {
                        var title = card.Controls.OfType<SLabel>().First();
                        int inset = card.Width - title.Right;
                        foreach (Control k in card.Controls)
                        {
                            if (k is FlatBtn) continue;   // a button keeps its own width, on the left
                            if (k is SLabel l && l != title)
                            {
                                // a caption: vertically centred on its control, which ends at the same inset
                                var ctl = card.Controls.Cast<Control>().FirstOrDefault(c => !(c is SLabel) && c.Top < l.Top + l.Height / 2 && c.Bottom > l.Top + l.Height / 2);
                                Check(ctl != null && l.Right < ctl.Left && l.Left == title.Left, "caption " + l.Text + " lines up with its control");
                                continue;
                            }
                            Check(card.Width - k.Right == inset, k.GetType().Name + " ends " + (card.Width - k.Right) + " from the edge, not " + inset);
                        }
                    }
                }
            }
            finally { w.Close(); w.Dispose(); }
        }

        static void PremiumPlusMinus()
        {
            foreach (float scale in new[] { 1f, 1.15f, 1.25f, 1.5f, 2f })
                foreach (bool plus in new[] { true, false })
                    using (var bmp = new Bitmap(40, 40))
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.Black);
                        Drawn.PlusMinus(g, new PointF(20, 20), 5.5f * scale, Math.Max(1f, 1.6f * scale), Color.White, plus);
                        int minX = 99, maxX = -1, minY = 99, maxY = -1, n = 0;
                        for (int y = 0; y < 40; y++) for (int x = 0; x < 40; x++)
                                if (bmp.GetPixel(x, y).R > 128) { n++; minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y); }
                        Check(n > 0, "drew nothing");
                        Check(Math.Abs((minX + maxX + 1) / 2f - 20) <= 0.5f, scale + " " + plus + " off-centre across: " + minX + ".." + maxX);
                        Check(Math.Abs((minY + maxY + 1) / 2f - 20) <= 0.5f, scale + " " + plus + " off-centre down: " + minY + ".." + maxY);
                        if (plus) Check(maxX - minX == maxY - minY, scale + " arms equal");
                    }
        }

        static void PremiumOutsideTheme()
        {
            var dir = Path.Combine(Path.GetTempPath(), "echoa-theme-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var file = Path.Combine(dir, "settings.ini");
                var s = new Settings { Theme = "dark", Accent = "", Zoom = 115 };
                File.WriteAllLines(file, s.Serialize().Select(l => l.StartsWith("theme=") ? "theme=light" : l.StartsWith("accent=") ? "accent=#4CA8FF" : l).ToArray());
                var f = Settings.LoadFile(file, out var err, 1, 0);
                Check(err == null, "read: " + err?.Message);
                App.OutsideTheme(f, out var mode, out var accent);
                Check(mode == ThemeMode.Dark, "mode " + mode);
                Check(accent.ToArgb() == Color.FromArgb(0x4C, 0xA8, 0xFF).ToArgb(), "accent " + Theme.Hex(accent));
                App.OutsideTheme(Settings.Parse(new[] { "theme=oled", "accent=" }), out mode, out accent);
                Check(mode == ThemeMode.Oled && accent.ToArgb() == Theme.DefaultAccent.ToArgb(), "empty accent is Echoa's cocoa");
                var app = File.ReadAllText(Path.Combine(SrcDir(), "App.cs"));
                Check(app.Contains("m.Msg == Native.WM_MBTHEME") && app.Contains("Native.WM_MBTHEME != 0"), "the tray window listens for Minibar.Theme.v1");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }
    }
}
