using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Echoa
{
    // The flyout's places at 100 and 150%, its order, the fold line, switching, and dragging an app to an output.
    static partial class Tests
    {
        static void RunFlyout()
        {
            UI("flyout: the current output is first, the others keep Windows' order", FlyOrder);
            UI("flyout: places at 100% are the drawn ones", FlyPlaces);
            UI("flyout: nothing overlaps and names keep their room at 100 and 150%", FlyRoom);
            UI("flyout: slider lines and rows lie on whole pixels at 125 and 150%", FlyWhole);
            UI("flyout: a long list keeps to its place between the bars", FlyLong);
            UI("flyout: the Other outputs line folds and says how many", FlyFold);
            UI("flyout: only a visible, awake app on the current output shows its level", FlyLevel);
            UI("flyout: switching glides the picked output up and ends in its place", FlyGlide);
            UI("flyout: menus tell two outputs of one name apart", FlyMenuNames);
            T("move: one row per app, wherever its old sessions are", OneRowPerApp);
            UI("flyout: the apps button and mute are easy to hit", ChipEasyToHit);
            T("drag: lifts only past 6 px", CarryLimit);
            UI("drag: a click on an app row stays a click", CarryClick);
            UI("drag: dropping an app on an output moves it", CarryDrop);
            UI("drag: dropped on the current output it follows again, elsewhere nothing happens", CarryBack);
            UI("drag: Esc, a right click and lost capture call it off", CarryCancel);
            UI("drag: the flyout closes after a drag when another window took the focus", CarryFocusLost);
            UI("drag: a slider drag never lifts the app", CarryNotSlider);
            UI("drag: system sounds, apps without a process and old Windows stay put", CarryRefused);
            UI("drag: folded outputs open for the drop and fold again", CarryFold);
        }

        static AppSnap App1(string key, string name, float vol, bool active = false, bool muted = false, string to = null) =>
            new AppSnap { Key = key, Exe = key + ".exe", Name = name, Vol = vol, Active = active, Muted = muted, OutputId = to, Pids = new List<int> { 4242 } };

        // a made-up PC with this one's device names
        static TestHost RealHost()
        {
            var h = new TestHost { MicOn = true };
            h.Snap.Devices = RealOutputs().Where(d => d.Id != "le" && d.Id != "chat").ToList();
            h.Snap.Devices.Add(Real("media", "SteelSeries Sonar - Media", Sonar, 3));
            h.Snap.Inputs = RealInputs();
            foreach (var d in h.Snap.Inputs) d.Vol = 0.8f;
            Names.Apply(h.Snap.Devices, h.Snap.Inputs, id => id == "bt" ? "Sony XM5" : "");
            h.Snap.DefaultId = "bt"; h.Snap.DefaultInputId = "smic";
            DevSnap D(string id) => h.Snap.Devices.First(d => d.Id == id);
            D("bt").Vol = 0.68f; D("bt").Battery = 60;
            D("g50").Vol = 0.5f; D("jack").Vol = 0.4f; D("spk").Vol = 0.33f; D("game").Vol = 1f; D("media").Vol = 0.72f; D("media").Muted = true;
            D("bt").Apps.AddRange(new[] { App1("discord", "Discord", 0.8f, true), App1("kairos", "Kairos", 0.55f), App1("osu", "osu!(lazer)", 0.37f, true, to: "bt"), App1("refill", "Refill", 1f, muted: true) });
            D("bt").Apps.Add(new AppSnap { Key = "sys", Exe = "", Name = "System sounds", Vol = 0.5f, System = true });
            D("g50").Apps.AddRange(new[] { App1("chrome", "Google Chrome", 0.9f), App1("long", "A rather long application name", 1f) });
            D("jack").Apps.Add(App1("x", "Spotify", 1f));
            D("spk").Apps.AddRange(new[] { App1("y", "Game", 1f), App1("z", "Blend", 1f) });
            D("game").Apps.Add(App1("w", "osu!", 1f));
            h.Levels["discord"] = 0.6f; h.Levels["osu"] = 0.8f;
            h.Media = new NowPlaying { Title = "Blue Bird", Artist = "Ikimono Gakari", Playing = true };
            return h;
        }

        static List<object> Rows(EchoaPanel p) => ((IList)G(p, "rows")).Cast<object>().ToList();
        static object RowOf(EchoaPanel p, string key) => Rows(p).FirstOrDefault(r => (string)G(r, "Key") == key);
        static Rectangle RectOf(object row, string part) => (Rectangle)G(row, part);
        static void AtDpi(int dpi, Action<EchoaPanel, TestHost> a, Action<TestHost> before = null)
        {
            int was = Dpi.ForTest;
            Dpi.ForTest = dpi;
            var h = RealHost(); before?.Invoke(h);
            var p = Flyout(h); h.Panel = p;
            try { a(p, h); }
            finally { p.Dispose(); Dpi.ForTest = was; }
        }

        static void FlyOrder() => AtDpi(96, (p, h) =>
        {
            string Order() => string.Join(",", Rows(p).Where(r => ((string)G(r, "Key")).StartsWith("d|")).Select(r => ((string)G(r, "Key")).Substring(2)));
            Check(Order() == "bt,g50,jack,spk,game,media", Order());
            h.Snap.DefaultId = "spk"; p.ModelChanged(); p.Relayout();
            Check(Order() == "spk,g50,bt,jack,game,media", "after switching: " + Order());
            Check(Rows(p).Count(r => (string)G(r, "Key") == "o|") == 1, "one Other outputs line");
        });

        static void FlyPlaces() => AtDpi(96, (p, h) =>
        {
            Check(p.ClientSize.Width == 380, "width " + p.ClientSize.Width);
            var np = (Rectangle)G2(p, "NpRect");
            Check(np == new Rectangle(10, 10, 360, 60), "now playing " + np);
            var bar = (Rectangle)G2(p, "Bar");
            Check(bar == new Rectangle(10, p.ClientSize.Height - 54, 360, 44), "bottom bar " + bar);
            object a = new object[] { null, null };
            var parts = (List<KeyValuePair<string, Rectangle>>)C(p, "NpLayout", (object[])a);
            int At(string k) { var r = parts.First(x => x.Key == k).Value; return r.X + r.Width / 2; }
            Check(At("np#next") == 344 && At("np#play") == 308 && At("np#prev") == 272, "now playing buttons");
            var cur = RowOf(p, "d|bt");
            var t = (RectangleF)G(cur, "Track");
            Check(t.X == 54 && t.Right == 358 && t.Height == 6 && RectOf(cur, "Num").Right == 358, "current output " + t);
            var app = RowOf(p, "a|bt|discord"); t = (RectangleF)G(app, "Track");
            Check(RectOf(app, "R").Height == 34 && t.X == 196 && t.Right == 320 && t.Height == 3 && Mid(RectOf(app, "Icon")).X == 34 && RectOf(app, "Text").X == 54, "app row " + t);
            var o = RowOf(p, "d|spk"); t = (RectangleF)G(o, "Track");
            Check(RectOf(o, "R").Height == 50 && t.X == 220 && t.Right == 320 && RectOf(o, "Num").Right == 358, "other output " + t);
            Check(RectOf(RowOf(p, "o|"), "R").Height == 30, "the line between");
        });
        static void PaintOnce(EchoaPanel p) { using (var b = new Bitmap(p.ClientSize.Width, p.ClientSize.Height)) using (var g = Graphics.FromImage(b)) p.PaintAll(g); }
        static object G2(object o, string prop)
        {
            for (var t = o.GetType(); t != null; t = t.BaseType) { var i = t.GetProperty(prop, Any | System.Reflection.BindingFlags.DeclaredOnly); if (i != null) return i.GetValue(o); }
            throw new Exception("no " + prop);
        }

        static void FlyRoom()
        {
            foreach (int dpi in new[] { 96, 144 })
                AtDpi(dpi, (p, h) =>
                {
                    Peek(p, "g50");
                    p.Relayout();
                    float k = dpi / 96f;
                    int last = -1;
                    foreach (var r in Rows(p))
                    {
                        string key = (string)G(r, "Key"), at = " at " + dpi + ": " + key;
                        var rr = RectOf(r, "R");
                        Check(rr.Y >= last, "rows overlap" + at);
                        last = rr.Bottom;
                        if (key[0] != 'd' && key[0] != 'a') continue;
                        var parts = new List<Rectangle> { RectOf(r, "Icon"), Rectangle.Round((RectangleF)G(r, "Track")), RectOf(r, "Num") };
                        if (key[0] == 'd')
                        {
                            parts.Add(RectOf(r, "Mute"));
                            parts.Add((Rectangle)C(p, "DeviceNameRect", r));
                            foreach (var n in new[] { "Batt", "Chip" }) if (!RectOf(r, n).IsEmpty) parts.Add(RectOf(r, n));
                        }
                        if (RectOf(r, "Text").Width > 0) parts.Add(RectOf(r, "Text"));
                        for (int i = 0; i < parts.Count; i++)
                        {
                            Check(rr.Contains(parts[i]), "part " + i + " leaves its row" + at + " " + parts[i] + " in " + rr);
                            for (int j = 0; j < i; j++) Check(!parts[i].IntersectsWith(parts[j]), "parts " + i + "+" + j + " overlap" + at + " " + parts[i] + parts[j]);
                        }
                    }
                    // every name of this PC fits, and an app name has its 134 px
                    foreach (var d in h.Snap.Devices)
                    {
                        var r = RowOf(p, "d|" + d.Id);
                        var f = (Font)G(p, d.Id == "bt" ? "fCur" : "fBody");
                        int room = ((Rectangle)C(p, "DeviceNameRect", r)).Width, need = Ux.TextW(d.Name, f);
                        Check(need <= room, d.Name + " needs " + need + " of " + room + " at " + dpi);
                        string sub = (string)G(r, "Sub"); var sf = (Font)G(p, d.Id == "bt" ? "fSmall" : "fSub");
                        if (sub.Length > 0) Check(Ux.TextW(sub, sf) <= RectOf(r, "Text").Width, d.Name + "'s small line is cut at " + dpi + ": " + sub);
                    }
                    Check(Math.Abs(RectOf(RowOf(p, "a|bt|discord"), "Text").Width - 134 * k) <= 1, "app name room at " + dpi);
                    using (var b = new Bitmap(p.ClientSize.Width, p.ClientSize.Height)) using (var g = Graphics.FromImage(b)) p.PaintAll(g);
                });
        }

        static void FlyWhole()
        {
            foreach (int dpi in new[] { 120, 144 })
                AtDpi(dpi, (p, h) =>
                {
                    foreach (var r in Rows(p))
                    {
                        var t = (RectangleF)G(r, "Track");
                        Check(t.X == (int)t.X && t.Y == (int)t.Y && t.Width == (int)t.Width && t.Height == (int)t.Height, dpi + ": " + G(r, "Key") + " " + t);
                    }
                });
        }

        static void FlyLong() => AtDpi(96, (p, h) =>
        {
            int content = (int)G(p, "contentH"), view = (int)G(p, "viewH");
            Check(content > view, "the list is long: " + content + " / " + view);
            var bar = (Rectangle)G2(p, "Bar");
            // a click on the bar never reaches a row below it
            object[] a = { new Point(200, bar.Y + 2), null };
            C(p, "HitKey", a);
            Check(a[1] == null, "a row under the bottom bar was hit");
            PaintOnce(p);
        }, h => { for (int i = 0; i < 40; i++) h.Snap.Devices.First(d => d.Id == "bt").Apps.Add(App1("m" + i, "App " + i, 1)); });

        static void FlyFold() => AtDpi(96, (p, h) =>
        {
            Check(EchoaPanel.OthersText(5, false) == "5 other outputs" && EchoaPanel.OthersText(1, false) == "1 other output" && EchoaPanel.OthersText(5, true) == "Other outputs", "words");
            int all = Rows(p).Count;
            Click(p, Mid(RectOf(RowOf(p, "o|"), "R"))); Pump(500);
            Check(h.S.SimpleFlyout && Rows(p).Count < all && RowOf(p, "d|spk") == null, "folded");
            Click(p, Mid(RectOf(RowOf(p, "o|"), "R"))); Pump(500);
            Check(!h.S.SimpleFlyout && Rows(p).Count == all, "open again");
        });

        static void FlyLevel() => AtDpi(96, (p, h) =>
        {
            h.Levels["chrome"] = 1f;
            p.LevelTick();
            var l = (Dictionary<string, float>)G(p, "levels");
            Check(l["discord"] == 0.6f && !l.ContainsKey("chrome"), "levels " + string.Join(",", l.Keys));
            h.Levels.Clear();
            for (int i = 0; i < 20; i++) p.LevelTick();
            Check(l["discord"] < 0.002f, "falls to nothing in silence");
            p.Hide(); h.Levels["discord"] = 1f; p.LevelTick();
            Check(l["discord"] < 0.002f, "nothing while hidden");
        });

        static void FlyGlide()
        {
            var f = typeof(Motion).GetField("smoothUi", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            object was = f.GetValue(null);
            try
            {
                foreach (bool on in new[] { true, false })
                {
                    f.SetValue(null, on);
                    AtDpi(96, (p, h) =>
                    {
                        Pump(400);
                        h.Snap.DefaultId = "game"; p.ModelChanged(); p.Relayout();
                        Check((bool)G2(p, "Gliding") == Motion.Enabled, "gliding with animations " + on);
                        Check(RectOf(RowOf(p, "d|game"), "R").Y < RectOf(RowOf(p, "d|bt"), "R").Y, "a click already hits the final places");
                        for (int i = 0; i < 6; i++) { PaintOnce(p); Pump(80); }
                        Check(!(bool)G2(p, "Gliding"), "still gliding after 480 ms");
                    });
                }
            }
            finally { f.SetValue(null, was); }
        }

        static void FlyMenuNames()
        {
            var all = RealHost().Snap.Devices;
            string s = string.Join("; ", all.Select(d => App.MenuLabel(d, all)));
            Check(s == "Odyssey G50SF; Sony XM5, Bluetooth; Sony XM5, Cable; Speakers; Sonar Gaming; Sonar Media", s);
        }

        // ------------------------------------------------------------ dragging
        static void CarryLimit()
        {
            var o = new Point(100, 100);
            Check(!EchoaPanel.Lifts(o, new Point(106, 100), 6) && !EchoaPanel.Lifts(o, new Point(104, 104), 6), "6 px or less");
            Check(EchoaPanel.Lifts(o, new Point(107, 100), 6) && EchoaPanel.Lifts(o, new Point(95, 95), 6) && EchoaPanel.Lifts(o, new Point(100, 93), 6), "more than 6 px");
        }
        static void Peek(EchoaPanel p, string id) { ((HashSet<string>)G(p, "peeked")).Add(id); p.Relayout(); }
        static MouseEventArgs M(Point p, MouseButtons b = MouseButtons.Left) => new MouseEventArgs(b, 1, p.X, p.Y, 0);
        static Point NameOf(EchoaPanel p, string row) { var t = RectOf(RowOf(p, row), "Text"); return new Point(t.X + 30, t.Y + t.Height / 2); }
        static void Lift(EchoaPanel p, string row)
        {
            var at = NameOf(p, row);
            C(p, "OnMouseDown", M(at));
            C(p, "OnMouseMove", M(new Point(at.X + 20, at.Y)));
        }
        static void DropAt(EchoaPanel p, Point at) { C(p, "OnMouseMove", M(at)); C(p, "OnMouseUp", M(at)); }

        static void CarryClick() => AtDpi(96, (p, h) =>
        {
            var at = NameOf(p, "a|bt|discord");
            C(p, "OnMouseDown", M(at));
            C(p, "OnMouseMove", M(new Point(at.X + 5, at.Y)));
            Check(!p.CarryingForTest, "5 px lifted it");
            C(p, "OnMouseUp", M(new Point(at.X + 5, at.Y)));
            Check(h.Moves.Count == 0, "moved by a click");
            var app = h.Snap.Devices.First(d => d.Id == "bt").Apps[0];
            bool was = app.Muted;
            Click(p, Mid(RectOf(RowOf(p, "a|bt|discord"), "Icon")));
            Check(h.Moves.Count == 0 && !p.CarryingForTest, "the icon click");
            Check(app.Muted != was || h.MutedApps.Contains("discord"), "the icon still mutes");
        });

        static void CarryDrop() => AtDpi(96, (p, h) =>
        {
            Lift(p, "a|bt|discord");
            Check(p.CarryingForTest, "lifted");
            C(p, "OnDeactivate", EventArgs.Empty);
            Check(p.Visible, "the flyout stays open");
            PaintOnce(p);
            DropAt(p, Mid(RectOf(RowOf(p, "d|spk"), "R")));
            Check(string.Join(",", h.Moves) == "discord>spk" && !p.CarryingForTest, string.Join(",", h.Moves));
        });

        static void CarryBack() => AtDpi(96, (p, h) =>
        {
            Peek(p, "g50"); p.Relayout(); Pump(300);
            Lift(p, "a|g50|chrome");
            DropAt(p, Mid(RectOf(RowOf(p, "a|bt|kairos"), "R")));
            Check(string.Join(",", h.Moves) == "chrome>follow", string.Join(",", h.Moves));
            h.Moves.Clear();
            Lift(p, "a|g50|chrome"); DropAt(p, Mid(RectOf(RowOf(p, "d|g50"), "R")));
            Lift(p, "a|g50|chrome"); DropAt(p, new Point(200, 30));
            Lift(p, "a|g50|chrome"); DropAt(p, new Point(200, p.ClientSize.Height - 20));
            Lift(p, "a|g50|chrome"); DropAt(p, new Point(-50, 200));
            Check(h.Moves.Count == 0, string.Join(",", h.Moves));
        });

        static void CarryFocusLost() => AtDpi(96, (p, h) =>
        {
            Lift(p, "a|bt|discord"); C(p, "OnMouseMove", M(Mid(RectOf(RowOf(p, "d|spk"), "R"))));
            Check(p.CarryingForTest, "lifted");
            using (var other = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-9000, -9000) })
            {
                other.Show(); other.Activate();
                C(p, "OnDeactivate", EventArgs.Empty);
                Check(p.Visible, "it stays for the drag");
                p.Capture = false; Pump(200);
                Check(!p.CarryingForTest && !p.Visible, "and closes after it");
            }
        });

        static void CarryCancel() => AtDpi(96, (p, h) =>
        {
            var to = Mid(RectOf(RowOf(p, "d|spk"), "R"));
            Lift(p, "a|bt|discord"); C(p, "OnMouseMove", M(to));
            C(p, "ProcessCmdKey", new Message(), Keys.Escape);
            Check(!p.CarryingForTest && p.Visible, "Esc ends the drag, not the flyout");
            C(p, "OnMouseUp", M(to));
            Lift(p, "a|bt|discord"); C(p, "OnMouseMove", M(to));
            C(p, "OnMouseDown", M(to, MouseButtons.Right));
            Check(!p.CarryingForTest, "right click");
            C(p, "OnMouseUp", M(to, MouseButtons.Right)); C(p, "OnMouseUp", M(to));
            Lift(p, "a|bt|discord"); C(p, "OnMouseMove", M(to));
            p.Capture = false; Pump(30);
            Check(!p.CarryingForTest, "lost capture");
            C(p, "OnMouseUp", M(to));
            Check(h.Moves.Count == 0, string.Join(",", h.Moves));
        });

        static void CarryNotSlider() => AtDpi(96, (p, h) =>
        {
            var z = RectOf(RowOf(p, "a|bt|discord"), "Zone");
            var app = h.Snap.Devices.First(d => d.Id == "bt").Apps[0];
            C(p, "OnMouseDown", M(Mid(z)));
            C(p, "OnMouseMove", M(new Point(z.X + 20, z.Y + 60)));
            Check(!p.CarryingForTest, "the app was lifted by its slider");
            C(p, "OnMouseUp", M(new Point(z.X + 20, z.Y + 60)));
            Check(h.Moves.Count == 0, "moved");
        });

        static void CarryRefused() => AtDpi(96, (p, h) =>
        {
            Lift(p, "a|bt|sys"); Check(!p.CarryingForTest, "system sounds");
            C(p, "OnMouseUp", M(new Point(300, 5)));
            h.Snap.Devices.First(d => d.Id == "bt").Apps[1].Pids.Clear(); p.ModelChanged();
            Lift(p, "a|bt|kairos"); Check(!p.CarryingForTest, "no process");
            C(p, "OnMouseUp", M(new Point(300, 5)));
            h.CanMoveApps = false;
            Lift(p, "a|bt|discord"); Check(!p.CarryingForTest, "not supported");
            C(p, "OnMouseUp", M(new Point(300, 5)));
        });

        static void CarryFold() => AtDpi(96, (p, h) =>
        {
            Check(RowOf(p, "d|spk") == null, "starts folded");
            Lift(p, "a|bt|discord"); Pump(400);
            Check(RowOf(p, "d|spk") != null && h.S.SimpleFlyout, "open for the drop, the setting is not touched");
            DropAt(p, Mid(RectOf(RowOf(p, "d|spk"), "R"))); Pump(400);
            Check(string.Join(",", h.Moves) == "discord>spk" && RowOf(p, "d|spk") == null, "moved and folded again");
        }, h => h.S.SimpleFlyout = true);

        // EchoaTests.exe shots <dir>: the flyout as it should look (normal, an opened output, folded, 150%)
        static int FlyoutShots(string dir)
        {
            Directory.CreateDirectory(dir);
            Theme.SetMode(ThemeMode.Oled);
            void Shot(string name, int dpi, Action<EchoaPanel, TestHost> then, bool fold = false) => AtDpi(dpi, (p, h) =>
            {
                then?.Invoke(p, h); p.ApplyTheme(); p.Relayout(); p.LevelTick(); Pump(350);
                using (var b = new Bitmap(p.ClientSize.Width, p.ClientSize.Height))
                {
                    using (var g = Graphics.FromImage(b)) { g.Clear(Theme.Bg); p.PaintAll(g); }
                    b.Save(Path.Combine(dir, name + ".png"));
                }
            }, h =>
            {
                h.S.SimpleFlyout = fold;
                var art = new Bitmap(80, 80);
                using (var g = Graphics.FromImage(art)) using (var b = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 80, 80), Color.FromArgb(30, 80, 170), Color.FromArgb(120, 200, 240), 60f)) g.FillRectangle(b, 0, 0, 80, 80);
                h.Media.Art = art;
            });
            Shot("1-normal", 96, null);
            Shot("2-opened", 96, (p, h) => Peek(p, "g50"));
            Shot("3-folded", 96, null, true);
            Shot("4-150", 144, null);
            return 0;
        }
    }
}
