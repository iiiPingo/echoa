using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Echoa
{
    static partial class Tests
    {
        static void PagesSet()
        {
            T("size: Ctrl with +, - and 0 walk the picker's steps", SzKeys);
            UI("size: the window changes where it stands, page, place, typed text and all", SzWindow);
            UI("size: the name shows once after a change", SzName);
            UI("size: the flyout changes where it stands and stays open", SzFlyout);
            UI("size: the flyout's corner follows the hand and settles on a size", SzCorner);
            UI("size: nothing is left behind by changing it", SzHandles);
            T("pages: an app is called what its exe says, never a title or a file name", PgNames);
            T("pages: app names are kept for apps that aren't running", PgKept);
            UI("pages: outputs come in groups, doubles once, unplugged ones folded", PgGroups);
            UI("pages: the limit's slider is there only while the limit is on", PgLimit);
            UI("pages: Forget asks once more, then forgets the double too", PgForget);
            UI("pages: every microphone's slider starts and ends on one line", PgMics);
            UI("pages: nothing on the output card overlaps or leaves it, at any size", PgCard);
            UI("pages: Forget on the Apps page works from the keyboard", PgKeys);
            UI("flyout: playing apps first on opening, and no jumping after that", PgFirst);
            UI("flyout: a click on a name mutes like its icon", PgNameMutes);
            UI("flyout: the song's title has no tags, a lone line has the app under it", PgTitle);
        }

        static void SzKeys()
        {
            const Keys C1 = Keys.Control;
            Check(Theme.ZoomKey(C1 | Keys.Oemplus, 100) == 115 && Theme.ZoomKey(C1 | Keys.Shift | Keys.Oemplus, 115) == 130 && Theme.ZoomKey(C1 | Keys.Add, 130) == 130, "+");
            Check(Theme.ZoomKey(C1 | Keys.OemMinus, 100) == 90 && Theme.ZoomKey(C1 | Keys.Subtract, 90) == 90, "-");
            Check(Theme.ZoomKey(C1 | Keys.D0, 130) == 100 && Theme.ZoomKey(C1 | Keys.NumPad0, 90) == 100, "0");
            Check(Theme.ZoomKey(Keys.Add, 100) == 0 && Theme.ZoomKey(C1 | Keys.Alt | Keys.Oemplus, 100) == 0 && Theme.ZoomKey(C1 | Keys.D1, 100) == 0, "other keys");
        }

        static void SzWindow()
        {
            float zoom = Theme.Zoom;
            var w = RealWindow("Devices", out var h); h.Main = w; h.ZoomLive = true;
            try
            {
                var handle = w.Handle; var list = (PickList)G(w, "pick"); list.Select("cab");
                w.Activate(); var box = ((DarkBox)G(w, "dName")).Box; box.Focus(); box.Text = "half a na"; box.Select(4, 2);
                bool typing = box.Focused;
                h.SetZoom(130); Pump(60);
                Check(w.Handle == handle && !w.IsDisposed && w.Visible, "another window");
                Check(box.IsDisposed && w.DeviceShown == "cab" && w.PageName == "Devices", "page or output: " + w.DeviceShown);
                Check(h.S.Dev("cab").Rename != "half a na", "half a name was saved");
                var now = ((DarkBox)G(w, "dName")).Box;
                if (typing) Check(now.Text == "half a na" && now.SelectionStart == 4 && now.SelectionLength == 2, "typed text: " + now.Text);
                Check(w.SizeWordsForTest == "130%", "it doesn't say so");
                h.SetZoom(90); w.ShowPageForTest(4); Pump(30);
                var scroll = (IKeepsPlace)G(w, "settingsScroll"); scroll.Down = 200; int was = scroll.Down; Check(was > 50, "nothing to scroll");
                h.SetZoom(115); Pump(60);
                scroll = (IKeepsPlace)G(w, "settingsScroll"); Check(Math.Abs(scroll.Down - was * 115 / 90) <= 3, "scrolled to " + scroll.Down + " from " + was);
                Check(((List<Panel>)G(w, "pagePanels")).Count == 5 && w.Controls.Count == 6, "old pages are still there");
                Check((bool)C(w, "ProcessCmdKey", new Message(), Keys.Control | Keys.D0), "the key"); Pump(60); Check(h.S.Zoom == 100, "Ctrl 0");
            }
            finally { w.Dispose(); Theme.Zoom = zoom; }
        }

        static void SzFlyout()
        {
            float zoom = Theme.Zoom;
            try
            {
                GlassFlyout(96, (p, h) =>
                {
                    h.ZoomLive = true; var handle = p.Handle; int right = p.Right, bottom = p.Bottom, w = p.Width;
                    h.SetZoom(130);
                    Check(p.Visible && p.Handle == handle && p.Staged, "it closed");
                    Check(p.Right == right && p.Bottom == bottom && p.Width == (int)Math.Round(w * 1.3f), $"{p.Bounds} not from {right},{bottom}");
                    Pump(700); Check(p.Right == right && p.Bottom == bottom, "it moved after");
                }, h => Real(h));
            }
            finally { Theme.Zoom = zoom; }
        }

        // the real text box shows nothing on the stage, also after the window was made again
        static void SzName()
        {
            float zoom = Theme.Zoom; var was = StageHub.AllowedForTest; StageHub.AllowedForTest = null; MainWindow w = null;
            try
            {
                if (!StageHub.Probe()) return;
                w = RealWindow("Devices", out var h); h.Main = w; h.ZoomLive = true; Pump(200);
                Check(((DarkBox)G(w, "dName")).Box.Region != null, "before"); h.SetZoom(130); Check(((DarkBox)G(w, "dName")).Box.Region != null, "its text shows twice");
            }
            finally { w?.Dispose(); Pump(30); Theme.Zoom = zoom; StageHub.AllowedForTest = was; }
        }

        static void SzCorner()
        {
            float zoom = Theme.Zoom;
            try
            {
                GlassFlyout(96, (p, h) =>
                {
                    h.ZoomLive = true; int w = p.Width, tall = p.Height, right = p.Right, bottom = p.Bottom;
                    C(p, "OnMouseMove", M(new Point(4, 5))); Check(p.Cursor == Cursors.SizeNWSE, "no sign it can be dragged");
                    C(p, "OnMouseDown", M(new Point(4, 5))); Check(p.SizingForTest, "not taken");
                    C(p, "OnMouseMove", M(new Point(4 - w / 10, 5 - tall / 10))); Check(Math.Abs(p.StretchForTest - 1.1f) < .01f, "it doesn't follow: " + p.StretchForTest);
                    Pump(60); Check(h.ZoomSet == 0, "set before letting go");
                    C(p, "OnMouseUp", M(new Point(4 - w / 10, 5 - tall / 10)));
                    Check(h.S.Zoom == 115 && p.Right == right && p.Bottom == bottom && p.StretchForTest == 1, "settled on " + h.S.Zoom);
                    Pump(500);
                    C(p, "OnMouseDown", M(new Point(4, 5))); C(p, "OnMouseMove", M(new Point(-900, -900))); Check(p.StretchForTest * 1.15f < 1.301f, "past the largest");
                    C(p, "ProcessCmdKey", new Message(), Keys.Escape); Check(!p.SizingForTest && h.S.Zoom == 115, "Escape");
                }, h => Real(h));
            }
            finally { Theme.Zoom = zoom; }
        }

        static void SzHandles()
        {
            float zoom = Theme.Zoom;
            var w = RealWindow("Settings", out var h); h.Main = w; h.ZoomLive = true;
            var p = Flyout(h); h.Panel = p;
            try
            {
                void Round() { foreach (int z in new[] { 115, 130, 90, 100 }) { h.SetZoom(z); Pump(5); } }
                for (int i = 0; i < 4; i++) Round();
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                long gdi = GetGuiResources(new IntPtr(-1), 0), user = GetGuiResources(new IntPtr(-1), 1);
                for (int i = 0; i < 12; i++) Round();
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                long g2 = GetGuiResources(new IntPtr(-1), 0) - gdi, u2 = GetGuiResources(new IntPtr(-1), 1) - user;
                Check(g2 < 24 && u2 < 12, $"48 changes left {g2} GDI and {u2} USER handles");
            }
            finally { p.Dispose(); w.Dispose(); Theme.Zoom = zoom; }
        }

        static void PgNames()
        {
            void Is(string want, string got) => Check(want == got, "wanted " + want + ", got " + got);
            Is("Silver Palace", AppNames.Pick(@"C:\g\SilverPalaceClient-Win64-Shipping.exe", "silverpalaceclient-win64-shipping", ""));
            Is("Silver Palace", AppNames.Pick("SilverPalaceClient-Win64-Shipping.exe", "BootstrapPackagedGame", "Silver Palace"));
            Is("Google Chrome", AppNames.Pick("chrome.exe", "Google Chrome", "Google Chrome"));
            Is("Blend", AppNames.Pick("Blend.exe", null, null)); Is("osu!", AppNames.Pick("osu!.exe", "osu!", null).ToLower());
            Is("Haikyuu!! Tokushuu!", AppNames.Title("[Group] Haikyuu!! Tokushuu! [1080p][x265].mkv")); Is("[abc]", AppNames.Title("[abc]")); Is("Mr. Brightside", AppNames.Title("Mr. Brightside")); Is("", AppNames.Title(null));
        }

        static void PgKept()
        {
            var s = new Settings(); s.AppNames["a.exe"] = "The App = one"; s.AppVolumes["a.exe"] = .3f;
            Check(Settings.Parse(s.Serialize().ToArray()).AppNames["a.exe"] == "The App = one", "not kept");
        }

        static MainWindow RealWindow(string page, out TestHost h) { h = GlassHostData(); Real(h); return Window(h, page, null); }

        static void PgGroups()
        {
            var w = RealWindow("Devices", out var h);
            try
            {
                var list = (PickList)G(w, "pick");
                Check(string.Join(",", list.ItemsForTest.Select(i => i.Id)) == "xm,cab,sp,g5,sm,sc", "groups: " + string.Join(",", list.ItemsForTest.Select(i => i.Id)));
                Check(list.ItemsForTest[0].Now && list.ItemsForTest[0].Sub == "Bluetooth, playing", list.ItemsForTest[0].Sub);
                Check(list.ItemsForTest[4].Glyph == Theme.GMic && list.ItemsForTest[5].Glyph == Theme.GHeadphones, "icons");
                var r = list.FoldForTest; C(list, "OnMouseUp", M(new Point(r.X + 30, r.Y + r.Height / 2)));
                Check(list.ItemsForTest.Count == 8, "two that look the same are one: " + list.ItemsForTest.Count);
                h.S.Dev("o2").Rename = "Old ones"; w.ModelChanged(); Check(list.ItemsForTest.Count == 9, "set differently they are two");
            }
            finally { w.Dispose(); }
        }

        static void PgLimit()
        {
            var w = RealWindow("Devices", out var h);
            try
            {
                var limit = (Toggle)G(w, "dLimit"); var cap = (CapSlider)G(w, "dCap");
                Check(limit.On && cap.Visible && cap.Value == .85f, "on at 85");
                C(limit, "OnClick", EventArgs.Empty); Check(!limit.On && !cap.Visible && h.S.Dev("xm").Cap == 1, "off");
                C(limit, "OnClick", EventArgs.Empty); Check(limit.On && cap.Visible && Math.Abs(h.S.Dev("xm").Cap - .85f) < .001f, "back at what it was");
            }
            finally { w.Dispose(); }
        }

        static void PgForget()
        {
            var w = RealWindow("Devices", out var h);
            try
            {
                var list = (PickList)G(w, "pick"); list.Folded = false; w.ModelChanged(); list.Select("o1");
                var b = (FlatBtn)G(w, "dForget"); Check(b.Visible && !((Control)G(w, "dTest")).Visible, "not there");
                C(b, "OnClick", EventArgs.Empty); Check(h.S.Devices.ContainsKey("o1"), "at the first click");
                C(b, "OnClick", EventArgs.Empty); Check(!h.S.Devices.ContainsKey("o1") && !h.S.Devices.ContainsKey("o2") && h.S.Devices.ContainsKey("o3"), "not gone");
            }
            finally { w.Dispose(); }
        }

        static void PgMics()
        {
            var w = RealWindow("Inputs", out _);
            try
            {
                var m = (MixList)G(w, "mix");
                var z = Enumerable.Range(0, 3).Select(i => (Rectangle)C(m, "Zone", (Rectangle)C(m, "Row", i))).ToList();
                Check(z.All(r => r.Left == z[0].Left && r.Right == z[0].Right && r.Height == z[0].Height) && z[0].Width > 100, "not in line");
            }
            finally { w.Dispose(); }
        }

        static void PgCard()
        {
            float zoom = Theme.Zoom;
            try
            {
                foreach (int z in Theme.ZoomSteps)
                {
                    Theme.Zoom = z / 100f;
                    var w = RealWindow("Devices", out _);
                    try
                    {
                        var list = (PickList)G(w, "pick"); list.Folded = false; w.ModelChanged();
                        foreach (var size in new[] { w.LeastForTest, new Size(1200, 900) }) foreach (var id in new[] { "xm", "cab", "o1" })
                        {
                            w.Size = size; list.Select(id); Pump(30);
                            var card = (CardPanel)G(w, "devCard");
                            Check(card.Bottom <= card.Parent.Height + 1, $"past the page at {z}: {card.Bottom} of {card.Parent.Height}");
                            var now = (Label)G(w, "dNow"); var win = (Label)G(w, "dWin");
                            Check(now.Width >= Ux.TextW(now.Text, now.Font) && win.Right >= card.Width - 21 * (float)G(w, "s"), $"the line under the name lost room at {z}: {now.Width}, {win.Right} of {card.Width}");
                            var all = card.Controls.Cast<Control>().Where(c => c.Visible && c.Width > 0).ToList();
                            foreach (var a in all)
                            {
                                Check(a.Left >= 0 && a.Right <= card.Width && a.Bottom <= card.Height, $"{a.GetType().Name} {a.Text} leaves the card at {z}");
                                foreach (var b in all) if (a != b && Rectangle.Inflate(a.Bounds, -2, -2).IntersectsWith(Rectangle.Inflate(b.Bounds, -2, -2))) throw new Exception($"{a.GetType().Name} {a.Text} on {b.GetType().Name} {b.Text} at {z}, {id}");
                            }
                        }
                    }
                    finally { w.Dispose(); }
                }
            }
            finally { Theme.Zoom = zoom; }
        }

        static void PgKeys()
        {
            int gone = 0;
            using (var l = new ItemList(1) { Size = new Size(400, 100) })
            {
                l.SetItems(Enumerable.Range(0, 6).Select(i => new ItemList.Item { Title = "A" + i, Action = "Forget", Click = () => gone = i }).ToList());
                for (int i = 0; i < 4; i++) C(l, "OnKeyDown", new KeyEventArgs(Keys.Down));
                Check(l.Down > 0, "the row in use isn't in view"); C(l, "OnKeyDown", new KeyEventArgs(Keys.Enter)); Check(gone == 3, "forgot " + gone);
            }
        }

        static void PgFirst()
        {
            GlassFlyout(96, (p, h) =>
            {
                string Order() => string.Join(",", ((System.Collections.IEnumerable)G(p, "rows")).Cast<object>().Select(r => (string)G(r, "Key")).Where(k => k.StartsWith("a|xm")).Select(k => k.Substring(5)));
                p.HidePanel(); Pump(300); p.ShowAt(new Point(p.Left + 20, p.Top + 20), false); Pump(100);
                Check(Order().StartsWith("blend.exe,spotify.exe,discord.exe"), Order());
                string was = Order(); h.Snap.Devices[0].Apps[0].Active = true; h.Snap.Devices[0].Apps[2].Active = false; p.ModelChanged(); Check(Order() == was, "it jumped");
                // the sound helper of Windows is listed only while sound goes through it
                var help = App1("audiodg.exe", "Windows Audio Device Graph", 1); help.Exe = "audiodg.exe"; h.Snap.Devices[0].Apps.Add(help); p.ModelChanged(); Check(!Order().Contains("audiodg"), "a silent helper of Windows is listed");
                help.Active = true; p.ModelChanged(); Check(Order().Contains("audiodg"), "a playing one can't be reached");
            }, h => Real(h));
        }

        static void PgNameMutes()
        {
            GlassFlyout(96, (p, h) =>
            {
                void Click(Rectangle t) { var e = M(new Point(t.X + 4, t.Y + t.Height / 2)); C(p, "OnMouseMove", e); C(p, "OnMouseDown", e); C(p, "OnMouseUp", e); }
                Click((Rectangle)G(RowOf(p, "a|xm|spotify.exe"), "Text")); Check(h.MutedApps.SequenceEqual(new[] { "spotify.exe" }), "the app");
                bool was = h.Snap.Devices[0].Muted; Click((Rectangle)C(p, "DeviceNameRect", RowOf(p, "d|xm"))); Check(h.Snap.Devices[0].Muted != was, "the output");
                Click((Rectangle)C(p, "DeviceNameRect", RowOf(p, "d|sp"))); Check(h.Snap.DefaultId == "sp", "another output's name still switches to it");
            }, h => Real(h));
        }

        static void PgTitle()
        {
            GlassFlyout(96, (p, h) =>
            {
                p.NpLines(new NowPlaying { Title = "Film [1080p].mkv", App = "blend" }, out var a, out var b); Check(a == "Film" && b == "Blend", a + "/" + b);
                p.NpLines(new NowPlaying { Title = "Song", Artist = "Someone", App = "spotify" }, out a, out b); Check(b == "Someone", b);
                p.NpLines(new NowPlaying { Title = "Song", App = "nobody" }, out a, out b); Check(b == "", b);
            }, h => Real(h));
        }
    }
}
