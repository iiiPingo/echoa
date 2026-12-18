using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Echoa.CoreAudio;
using System.Threading;
using System.Windows.Forms;

namespace Echoa
{
    // 1.11.0: cleaned device names (+ tooltip for long ones), headphone battery from Juice, per-app output.
    static partial class Tests
    {
        static void RunJuiceNames()
        {
            T("names: leading \"N- \" and \"N - \" are removed", NamePrefix);
            T("names: Windows' trailing \"(2- ...)\" duplicate is removed, nested brackets too", NameDuplicateSuffix);
            T("names: numbers that belong to the name stay (7-Zip, 2-in-1)", NameKeepsRealNumbers);
            T("names: Arabic, mixed and empty names", NameArabicAndEmpty);
            T("names: your Rename always wins over the cleaned name", NameRenameWins);
            T("names: ids and Windows' own name are untouched, hidden still works by id", NameIdsUntouched);
            T("names: cleaning never makes two devices look the same", NameNoTwins);
            T("names: long names get an ellipsis check and a tray-safe cut", NameLongHelpers);
            UI("names: a cut-off name in the flyout shows its full text on hover", NameFlyoutTooltip);
            UI("names: Devices list and mic list give a tooltip for a long name", NameWindowTooltips);

            T("juice: parses the real status.txt format", JuiceParseReal);
            T("juice: bad, partial and odd lines are skipped", JuiceParseBad);
            T("juice: older than 10 minutes is stale (file time or updated line)", JuiceFresh);
            T("juice: names match inside the brackets, case-insensitive, either way round", JuiceMatchNames);
            T("juice: no match, generic names and two matches mean no pill", JuiceMatchNever);
            T("juice: fresh, stale, missing and not-running files", JuiceLiveFiles);
            UI("juice: a rewritten status.txt reaches Echoa through the watcher", JuiceLiveWatcher);
            T("juice: setting is on by default and round-trips", JuiceSetting);
            UI("juice: the pill sits left of the chip, the name leaves room, the colours follow 25 and 15", JuicePillLayout);

            UI("handles: opening and closing the flyout and the window 50 times leaves GDI and USER handles flat", HandlesFlat);

            T("output: unsupported Windows hides the item and logs once", OutputUnsupported);
            T("output: a failing call is caught, logged once and hides the item", OutputFailures);
            T("output: moving and clearing go through the backend", OutputMoveClear);
            T("output: the right interface id for the Windows build", OutputGuid);
        }

        // ------------------------------------------------------------ names
        static void NamePrefix()
        {
            Check(Names.Clean("2- Speakers") == "Speakers", Names.Clean("2- Speakers"));
            Check(Names.Clean("3 - Realtek(R) Audio") == "Realtek(R) Audio", Names.Clean("3 - Realtek(R) Audio"));
            Check(Names.Clean("  12-   WH-1000XM4 ") == "WH-1000XM4", Names.Clean("  12-   WH-1000XM4 "));
            Check(Names.Clean("Speakers") == "Speakers", "plain name");
        }

        static void NameDuplicateSuffix()
        {
            Check(Names.Clean("Speakers (2- Realtek(R) Audio)") == "Speakers", Names.Clean("Speakers (2- Realtek(R) Audio)"));
            Check(Names.Clean("Headphones (3 - WH-1000XM4)") == "Headphones", Names.Clean("Headphones (3 - WH-1000XM4)"));
            Check(Names.Clean("Speakers (Realtek(R) Audio)") == "Speakers (Realtek(R) Audio)", "a real bracket stays");
            Check(Names.Clean("2- Speakers (2- USB Audio)") == "Speakers", Names.Clean("2- Speakers (2- USB Audio)"));
        }

        static void NameKeepsRealNumbers()
        {
            Check(Names.Clean("7-Zip Mic") == "7-Zip Mic", "7-Zip");
            Check(Names.Clean("2-in-1 Speaker") == "2-in-1 Speaker", "2-in-1");
            Check(Names.Clean("Mic 2- Array") == "Mic 2- Array", "number in the middle");
            Check(Names.Clean("Line (2-3)") == "Line (2-3)", "range in brackets");
        }

        static void NameArabicAndEmpty()
        {
            Check(Names.Clean("2- سماعات الرأس") == "سماعات الرأس", "arabic prefix");
            Check(Names.Clean("سماعات (2- Realtek(R) Audio)") == "سماعات", "arabic with duplicate");
            Check(Names.Clean("Haikyuu الحلقة 3") == "Haikyuu الحلقة 3", "mixed line is untouched");
            Check(Names.Clean(null) == "Unknown device" && Names.Clean("") == "Unknown device" && Names.Clean("   ") == "Unknown device", "empty");
            Check(Names.Clean("2- ") == "2-", "only a number: kept, not blanked: " + Names.Clean("2- "));
            Check(Names.Clean("(2- X)") == "(2- X)", "never ends up empty: " + Names.Clean("(2- X)"));
        }

        static void NameRenameWins()
        {
            Check(Names.Shown("My desk", "2- Speakers") == "My desk", "rename");
            Check(Names.Shown("  My desk ", "Speakers") == "My desk", "rename trimmed");
            Check(Names.Shown("", "2- Speakers") == "Speakers", "empty rename = cleaned");
            Check(Names.Shown(null, "2- Speakers") == "Speakers", "no rename = cleaned");
            Check(Names.Shown("2- keep me", "x") == "2- keep me", "a rename is never cleaned");
        }

        static List<DevSnap> NamedDevs(params string[] winNames)
        {
            var l = new List<DevSnap>();
            for (int i = 0; i < winNames.Length; i++) l.Add(new DevSnap { Id = "id" + i, Name = winNames[i], Sub = i % 2 == 0 ? "2- Realtek(R) Audio" : "" });
            return l;
        }

        static void NameIdsUntouched()
        {
            var l = NamedDevs("2- Speakers", "Headphones");
            Names.Apply(l, id => id == "id1" ? "Desk" : "");
            Check(l[0].Id == "id0" && l[1].Id == "id1", "ids");
            Check(l[0].Name == "Speakers" && l[0].WinName == "2- Speakers", l[0].Name + " / " + l[0].WinName);
            Check(l[0].Sub == "Realtek(R) Audio" && l[0].WinSub == "2- Realtek(R) Audio", "sub cleaned, Windows' kept: " + l[0].Sub);
            Check(l[1].Name == "Desk" && l[1].WinName == "Headphones", "rename shown, Windows' name kept");
            // a second pass (every snapshot) gives the same answer
            Names.Apply(l, id => id == "id1" ? "Desk" : "");
            Check(l[0].Name == "Speakers" && l[1].Name == "Desk", "second pass");
            // hide works by id: the settings entry is found with the id, not the shown name
            var s = new Settings();
            s.Dev("id0").Hidden = true;
            Check(s.Devices.TryGetValue(l[0].Id, out var p) && p.Hidden, "hidden by id");
        }

        static void NameNoTwins()
        {
            var l = NamedDevs("2- Speakers", "Speakers");
            Names.Apply(l, id => "");
            Check(l[0].Name != l[1].Name, "twins: " + l[0].Name + " / " + l[1].Name);
            Check(l[0].Name == "2- Speakers", "the cleaned one goes back to Windows' name: " + l[0].Name);
            // a renamed one is left alone
            var m = NamedDevs("2- Speakers", "Speakers");
            Names.Apply(m, id => id == "id0" ? "Speakers" : "");
            Check(m[0].Name == "Speakers", "rename kept");
        }

        static void NameLongHelpers()
        {
            var f = Theme.Ui(9f);
            Check(Ux.Cut("Speakers", f, 400) == false, "short fits");
            Check(Ux.Cut(new string('W', 80), f, 150), "long is cut");
            Check(Ux.Cut("anything", f, 0) == false, "no room = nothing to say");
            string e = Ux.Ellipsize(new string('a', 200), 90);
            Check(e.Length == 90 && e.EndsWith("…"), "ellipsize length " + e.Length);
            Check(Ux.Ellipsize("short", 90) == "short" && Ux.Ellipsize(null, 5) == null, "ellipsize leaves short ones");
        }

        static string LongName => "Very long Bluetooth headphones name that will never fit in the flyout row, not even close";

        static object[] CallNameTip(EchoaPanel p, Point pt)
        {
            FI(typeof(EchoaPanel), "mouse").SetValue(p, pt);
            FI(typeof(EchoaPanel), "mouseIn").SetValue(p, true);
            var a = new object[] { pt, null };
            string t = (string)C(p, "NameTipAt", a[0], a[1]) ;
            return new object[] { t };
        }

        static void NameFlyoutTooltip()
        {
            var h = Host();
            h.Snap.Devices[1].Name = LongName;
            var p = Flyout(h);
            try
            {
                var rows = (IList)G(p, "rows");
                object row = null;
                foreach (var r in rows) if (((DevSnap)G(r, "D")).Id == "B") row = r;
                Check(row != null, "row for B");
                var nr = (Rectangle)C(p, "DeviceNameRect", row);
                string t = (string)CallNameTip(p, new Point(nr.X + 4, nr.Y + nr.Height / 2))[0];
                Check(t == LongName, "tip for the long name: " + t);
                // a short name never gets one
                object rowA = null;
                foreach (var r in rows) if (((DevSnap)G(r, "D")).Id == "A") rowA = r;
                var na = (Rectangle)C(p, "DeviceNameRect", rowA);
                Check((string)CallNameTip(p, new Point(na.X + 4, na.Y + na.Height / 2))[0] == null, "no tip for a short name");
                // and none when the pointer is elsewhere
                Check((string)CallNameTip(p, new Point(2, 2))[0] == null, "no tip off the name");
            }
            finally { p.Close(); }
        }

        static void NameWindowTooltips()
        {
            var h = Host();
            h.Snap.Devices[0].Name = LongName;
            h.Snap.Inputs[0].Name = LongName;
            var w = Window(h, "Devices", "A");
            try
            {
                Pump(500);
                var pick = (PickList)G(w, "pick");
                var tip = (ToolTip)G(w, "tip");
                var r = (Rectangle)C(pick, "RowRect", 0);
                Move(pick, r.X + S0(60), r.Y + S0(12));
                Check(tip.GetToolTip(pick) == LongName, "devices list tip: " + tip.GetToolTip(pick));
                Move(pick, r.X + S0(60), r.Bottom - S0(4));   // on the second line: no tip
                Check(string.IsNullOrEmpty(tip.GetToolTip(pick)), "no tip off the name");
                var title = (Label)G(w, "dTitle");
                Check(title.AutoEllipsis, "title ends in an ellipsis");
                Check(tip.GetToolTip(title) == LongName, "title tip: " + tip.GetToolTip(title));
                w.Close();
                w = Window(h, "Inputs", null);
                var mix = (MixList)G(w, "mix");
                tip = (ToolTip)G(w, "tip");
                var mr = (Rectangle)C(mix, "Row", 0);
                Move(mix, mr.X + S0(70), mr.Y + S0(18));
                Check(tip.GetToolTip(mix) == LongName, "mic list tip: " + tip.GetToolTip(mix));
            }
            finally { w.Close(); }
        }
        // the pointer moves (called directly: a posted move is followed at once by Windows saying the real cursor left)
        static void Move(Control c, int x, int y) => C(c, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, x, y, 0));
        static int S0(int v) => (int)Math.Round(v * 1f);

        // ------------------------------------------------------------ Juice battery
        const string RealStatus = "# Juice battery status for Minibar. Rewritten on every reading, deleted when Juice closes.\r\nupdated=2026-12-18 18:13:32\r\ndevice=headphones|60|0|SonyXM5\r\ndevice=mouse|76|0|Attack Shark X1\r\n";

        static void JuiceParseReal()
        {
            var l = JuiceBattery.Parse(RealStatus, out var upd);
            Check(upd == new DateTime(2026, 12, 18, 18, 13, 32), "updated " + upd);
            Check(l.Count == 2, "count " + l.Count);
            Check(l[0].Type == "headphones" && l[0].Percent == 60 && !l[0].Charging && l[0].Name == "SonyXM5", "first");
            Check(l[1].Type == "mouse" && l[1].Percent == 76 && l[1].Name == "Attack Shark X1", "second");
            var c = JuiceBattery.Parse("device=headset|8|1|Name | with bar\n", out _);
            Check(c.Count == 1 && c[0].Charging && c[0].Name == "Name | with bar" && c[0].Percent == 8, "charging and a bar in the name");
        }

        static void JuiceParseBad()
        {
            string text = "garbage\n\ndevice=\ndevice=headphones\ndevice=headphones|x|0|A\ndevice=headphones|-1|0|Unknown\ndevice=headphones|101|0|Over\n" +
                          "device=headphones|50|0|\ndevice=headphones|40|0|   \nupdated=not a date\n=oops\nDEVICE=Earbuds|33|1|Pods\n# device=headset|1|0|Comment\ndevice=headset|70|0|Good";
            var l = JuiceBattery.Parse(text, out var upd);
            Check(upd == null, "bad date is no date");
            Check(l.Count == 2 && l[0].Name == "Pods" && l[0].Type == "earbuds" && l[1].Name == "Good", "kept only the good ones: " + string.Join(",", l.Select(x => x.Name)));
            Check(JuiceBattery.Parse(null, out _).Count == 0 && JuiceBattery.Parse("", out _).Count == 0, "empty");
            Check(JuiceBattery.Parse("\0\0\u0001binary", out _).Count == 0, "binary");
        }

        static void JuiceFresh()
        {
            var now = new DateTime(2026, 12, 18, 12, 0, 0);
            Check(JuiceBattery.Fresh(now.AddMinutes(-1), now.AddMinutes(-1), now), "1 minute");
            Check(JuiceBattery.Fresh(null, now.AddMinutes(-9), now), "no updated line, file 9 min");
            Check(!JuiceBattery.Fresh(null, now.AddMinutes(-11), now), "file 11 min");
            Check(!JuiceBattery.Fresh(now.AddMinutes(-11), now, now), "updated line 11 min, file just touched");
            Check(JuiceBattery.Fresh(now.AddSeconds(30), now.AddSeconds(30), now), "a clock a little ahead is fine");
        }

        static DevSnap Audio(string winName, string winSub = "", bool input = false) => new DevSnap { Id = "x", Name = winName, WinName = winName, Sub = winSub, WinSub = winSub, Input = input };
        static JuiceDevice J(string type, int pct, string name, bool chg = false) => new JuiceDevice { Type = type, Percent = pct, Name = name, Charging = chg };

        static void JuiceMatchNames()
        {
            var one = new List<JuiceDevice> { J("headphones", 60, "WH-1000XM4"), J("mouse", 70, "Attack Shark X1") };
            Check(JuiceBattery.Match(one, Audio("WH-1000XM4", "Headphones")) != null, "Headphones (WH-1000XM4)");
            Check(JuiceBattery.Match(one, Audio("wh-1000xm4", "Headphones")) != null, "case-insensitive");
            Check(JuiceBattery.Match(one, Audio("WH-1000XM4 Hands-Free", "Headset")) != null, "Hands-Free profile word is ignored");
            Check(JuiceBattery.Match(one, Audio("WH-1000XM4 Stereo", "Headphones")) != null, "Stereo profile word is ignored");
            Check(JuiceBattery.Match(one, Audio("2- WH-1000XM4", "Headphones")) != null, "a \"2- \" in front is ignored");
            var longer = new List<JuiceDevice> { J("headphones", 55, "Sony WH-1000XM4") };
            Check(JuiceBattery.Match(longer, Audio("WH-1000XM4", "Headphones")) != null, "the Juice name holds the Windows name");
            var shorter = new List<JuiceDevice> { J("earbuds", 44, "Buds") };
            Check(JuiceBattery.Match(shorter, Audio("Galaxy Buds Pro", "Headphones")) != null, "the Windows name holds the Juice name");
            Check(JuiceBattery.Match(new List<JuiceDevice> { J("headphones", 60, "SonyXM5") }, Audio("WH-1000XM5", "Sony XM5")) != null, "spaces don't count: Sony XM5 = SonyXM5");
            Check(JuiceBattery.Match(new List<JuiceDevice> { J("headset", 30, "ARCTIS NOVA 5") }, Audio("Arctis Nova 5", "Headset")) != null, "headset type");
            Check(JuiceBattery.Match(new List<JuiceDevice> { J("headphones", 50, "سماعاتي") }, Audio("سماعاتي", "Headphones")) != null, "Arabic name");
        }

        static void JuiceMatchNever()
        {
            var one = new List<JuiceDevice> { J("headphones", 60, "SonyXM5") };
            Check(JuiceBattery.Match(one, Audio("WH-1000XM4", "Headphones")) == null, "another headphone never matches");
            Check(JuiceBattery.Match(new List<JuiceDevice> { J("headphones", 60, "Headphones") }, Audio("Realtek(R) Audio", "Headphones")) == null, "a generic word is no match");
            Check(JuiceBattery.Match(new List<JuiceDevice> { J("headphones", 60, "Speakers") }, Audio("Speakers", "Realtek(R) Audio")) == null, "generic on both sides");
            Check(JuiceBattery.Match(new List<JuiceDevice> { J("mouse", 60, "WH-1000XM4") }, Audio("WH-1000XM4", "Headphones")) == null, "a mouse is not headphones");
            Check(JuiceBattery.Match(new List<JuiceDevice> { J("headphones", -1, "WH-1000XM4") }, Audio("WH-1000XM4", "Headphones")) == null, "unknown percent");
            Check(JuiceBattery.Match(new List<JuiceDevice> { J("headphones", 60, "Pro") }, Audio("AirPods Pro", "Headphones")) == null, "too short to match inside another name");
            Check(JuiceBattery.Match(new List<JuiceDevice> { J("headphones", 60, "XM") }, Audio("XM", "Headphones")) == null, "two letters is no name");
            var two = new List<JuiceDevice> { J("headphones", 60, "WH-1000XM4"), J("headset", 20, "WH-1000XM4 Hands-Free") };
            Check(JuiceBattery.Match(two, Audio("WH-1000XM4", "Headphones")) == null, "two matches: can't tell");
            Check(JuiceBattery.Match(one, Audio("SonyXM5", "Microphone", input: true)) == null, "a microphone gets no pill");
            Check(JuiceBattery.Match(null, Audio("SonyXM5")) == null && JuiceBattery.Match(one, null) == null, "nothing in, nothing out");
            Check(JuiceBattery.Match(new List<JuiceDevice>(), Audio("SonyXM5")) == null, "empty list");
            Check(JuiceBattery.Match(one, Audio("", "")) == null && JuiceBattery.Match(one, Audio(null, null)) == null, "empty names");
        }

        static string TempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "EchoaTests-juice-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        static string Stamp(DateTime t) => t.ToString("yyyy-MM-dd HH:mm:ss");

        static void JuiceLiveFiles()
        {
            string dir = TempDir();
            string file = Path.Combine(dir, "status.txt");
            var now = DateTime.Now;
            bool running = true;
            var b = new JuiceBattery(new SynchronizationContext(), () => { }, () => now, () => new List<string> { dir }, () => running);
            try
            {
                b.Start();
                Check(b.Current.Count == 0, "missing file: no pill");
                File.WriteAllText(file, "updated=" + Stamp(now) + "\r\ndevice=headphones|60|0|SonyXM5\r\n");
                b.Reload(true);
                Check(b.Current.Count == 1 && b.Current[0].Percent == 60, "fresh file");
                running = false;
                b.Reload(false);
                Check(b.Current.Count == 0, "Juice not running: no pill");
                running = true;
                b.Reload(false);
                Check(b.Current.Count == 1, "running again");
                now = now.AddMinutes(11);
                b.Reload(false);
                Check(b.Current.Count == 0, "11 minutes later it is stale");
                now = DateTime.Now;
                File.WriteAllText(file, "updated=" + Stamp(now.AddMinutes(-30)) + "\r\ndevice=headphones|60|0|SonyXM5\r\n");
                File.SetLastWriteTime(file, now);
                b.Reload(false);
                Check(b.Current.Count == 0, "old updated line, new file time: stale");
                File.WriteAllText(file, "updated=" + Stamp(now) + "\r\nnonsense\r\ndevice=headphones|x|0|A\r\n");
                b.Reload(false);
                Check(b.Current.Count == 0, "only bad lines: no pill");
                File.WriteAllBytes(file, new byte[0]);
                b.Reload(false);
                Check(b.Current.Count == 0, "empty file");
                File.Delete(file);
                b.Reload(false);
                Check(b.Current.Count == 0, "deleted file");
            }
            finally { b.Dispose(); try { Directory.Delete(dir, true); } catch { } }
        }

        static void JuiceLiveWatcher()
        {
            string dir = TempDir();
            string file = Path.Combine(dir, "status.txt");
            int changes = 0;
            JuiceBattery b = null;
            b = new JuiceBattery(SynchronizationContext.Current, () => changes++, null, () => new List<string> { dir }, () => true);
            try
            {
                b.Start();
                Check(b.Current.Count == 0, "starts empty");
                // Juice writes a temp file and renames it over status.txt
                string tmp = file + ".tmp";
                File.WriteAllText(tmp, "updated=" + Stamp(DateTime.Now) + "\r\ndevice=headphones|42|0|SonyXM5\r\n");
                File.Move(tmp, file);
                for (int i = 0; i < 40 && b.Current.Count == 0; i++) Pump(50);
                Check(b.Current.Count == 1 && b.Current[0].Percent == 42, "picked up the new file");
                int seen = changes;
                File.Delete(file);   // Juice closed
                for (int i = 0; i < 40 && b.Current.Count > 0; i++) Pump(50);
                Check(b.Current.Count == 0 && changes > seen, "the pill goes when the file goes");
                // a burst of writes gives one read, not a storm
                int before = changes;
                for (int i = 0; i < 5; i++) File.WriteAllText(file, "updated=" + Stamp(DateTime.Now) + "\r\ndevice=headphones|" + (50 + i) + "|0|SonyXM5\r\n");
                Pump(900);
                Check(b.Current.Count == 1 && b.Current[0].Percent == 54, "last write wins");
                Check(changes - before <= 2, "debounced: " + (changes - before) + " changes");
            }
            finally { b.Dispose(); try { Directory.Delete(dir, true); } catch { } }
        }

        static void JuiceSetting()
        {
            Check(new Settings().JuiceBattery, "on by default");
            Check(Settings.Parse(new[] { "juicebattery=0" }).JuiceBattery == false, "off");
            Check(Settings.Parse(new[] { "juicebattery=1" }).JuiceBattery, "on");
            var s = new Settings { JuiceBattery = false };
            Check(Settings.Parse(s.Serialize()).JuiceBattery == false, "round trip");
            Check(s.Serialize().Contains("juicebattery=0"), "written to settings.ini");
        }

        static void JuicePillLayout()
        {
            var h = Host();
            h.Snap.Devices[0].Battery = 60;                       // A: default
            h.Snap.Devices[1].Battery = 20;                       // B: amber, has apps
            h.Snap.Devices[1].BatteryCharging = true;
            h.Snap.Devices[1].Apps.Add(new AppSnap { Key = "k", Exe = "k.exe", Name = "K" });
            h.Snap.Devices[2].Battery = 10;                       // C: red
            h.Snap.Devices[2].Name = LongName;
            var p = Flyout(h);
            try
            {
                var rows = (IList)G(p, "rows");
                foreach (var r in rows)
                {
                    var d = (DevSnap)G(r, "D");
                    if (d == null || (int)G(r, "K") != 0) continue;
                    var batt = (Rectangle)G(r, "Batt");
                    var rr = (Rectangle)G(r, "R");
                    Check(!batt.IsEmpty && batt.Width > 0, d.Id + " has a pill");
                    Check(rr.Contains(batt), d.Id + " pill inside the row");
                    var chip = (Rectangle)G(r, "Chip");
                    if (!chip.IsEmpty) Check(batt.Right <= chip.X, d.Id + " pill left of the chip");
                    var fold = (Rectangle)G(r, "Fold");
                    if (!fold.IsEmpty) Check(batt.Right <= fold.X, d.Id + " pill left of the fold arrow");
                    var nr = (Rectangle)C(p, "DeviceNameRect", r);
                    Check(nr.Right <= batt.X, d.Id + " name ends before the pill");
                }
                // it paints without trouble in every theme
                foreach (ThemeMode m in Enum.GetValues(typeof(ThemeMode)))
                {
                    var keep = Theme.Mode;
                    try { Theme.SetMode(m); p.ApplyTheme(); using (var bmp = new Bitmap(p.Width, p.Height)) p.DrawToBitmap(bmp, new Rectangle(0, 0, p.Width, p.Height)); }
                    finally { Theme.SetMode(keep); p.ApplyTheme(); }
                }
                Check(Theme.Amber != Theme.Red && Theme.Amber.A == 255, "amber is its own colour");
                // no battery = no pill
                h.Snap.Devices[0].Battery = -1;
                p.ModelChanged();
                foreach (var r in (IList)G(p, "rows"))
                    if (((DevSnap)G(r, "D"))?.Id == "A") Check(((Rectangle)G(r, "Batt")).IsEmpty, "no pill without a battery");
            }
            finally { p.Close(); }
        }

        [DllImport("user32.dll")] static extern uint GetGuiResources(IntPtr process, uint flags);

        static void HandlesFlat()
        {
            var h = Host();
            h.Snap.Devices[0].Battery = 20; h.Snap.Devices[0].BatteryCharging = true;
            h.Snap.Devices[1].Name = LongName;
            h.Snap.Devices[1].Apps.Add(new AppSnap { Key = "k", Exe = "k.exe", Name = "K", OutputId = "x" });
            var me = new IntPtr(-1);   // the current process
            string mode = Environment.GetEnvironmentVariable("HMODE") ?? "all";
            int n = int.Parse(Environment.GetEnvironmentVariable("HN") ?? "50");
            if (mode == "plain") { h.Snap.Devices[0].Battery = -1; h.Snap.Devices[1].Name = "B"; h.Snap.Devices[1].Apps.Clear(); }
            // the flyout is one window that is shown and hidden; the main window is made and closed each time
            var panel = Flyout(h);
            Action once = () =>
            {
                if (mode != "window")
                {
                    panel.Hide(); Pump(10); panel.Show(); Pump(10);
                    C(panel, "UpdateNameTip");
                    using (var bmp = new Bitmap(panel.Width, panel.Height)) panel.DrawToBitmap(bmp, new Rectangle(0, 0, panel.Width, panel.Height));
                }
                if (mode != "flyout")
                {
                    var w = Window(h, "Devices", "A");
                    Pump(30);
                    w.Close();
                }
            };
            for (int i = 0; i < 8; i++) once();   // warm-up: fonts and caches fill once
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long gdi0 = GetGuiResources(me, 0), user0 = GetGuiResources(me, 1);
            for (int i = 0; i < n; i++) once();
            panel.Close();
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long gdi1 = GetGuiResources(me, 0), user1 = GetGuiResources(me, 1);
            Console.WriteLine("  handles: GDI " + gdi0 + " -> " + gdi1 + ", USER " + user0 + " -> " + user1);
            Check(gdi1 - gdi0 <= 20, "GDI handles " + gdi0 + " -> " + gdi1);
            Check(user1 - user0 <= 20, "USER handles " + user0 + " -> " + user1);
        }

        // ------------------------------------------------------------ per-app output
        class FakeBackend : IAppOutputBackend
        {
            public Dictionary<uint, string> Map = new Dictionary<uint, string>();
            public bool FailGet, FailSet;
            public int Gets, Sets;
            public string Get(uint pid) { Gets++; if (FailGet) throw new InvalidOperationException("get failed"); return Map.TryGetValue(pid, out var v) ? v : null; }
            public void Set(uint pid, string id) { Sets++; if (FailSet) throw new InvalidOperationException("set failed"); if (id == null) Map.Remove(pid); else Map[pid] = id; }
        }

        static void OutputUnsupported()
        {
            int logs = 0;
            var ao = new AppOutput(() => throw new COMException("No such interface", unchecked((int)0x80004002)), m => logs++);
            ao.Init();
            Check(!ao.Supported, "unsupported");
            Check(ao.Current(1) == null, "no answer");
            Check(!ao.Move(new[] { 1 }, "dev"), "move refused");
            Check(!ao.Move(new[] { 1 }, null), "clear refused");
            Check(logs == 1, "logged once, not " + logs);
            // a backend that opens but can't answer the first question is unsupported too
            var fb = new FakeBackend { FailGet = true };
            var ao2 = new AppOutput(() => fb, m => logs++);
            ao2.Init();
            Check(!ao2.Supported && logs == 2, "probe failure hides it: " + logs);
            // nothing opens, nothing is asked
            var ao3 = new AppOutput(() => null, m => logs++);
            ao3.Init();
            Check(!ao3.Supported, "null backend");
        }

        static void OutputFailures()
        {
            int logs = 0;
            var fb = new FakeBackend();
            var ao = new AppOutput(() => fb, m => logs++);
            ao.Init();
            Check(ao.Supported, "supported to begin with");
            fb.FailSet = true;
            bool ok = true;
            try { ok = ao.Move(new[] { 5, 6 }, "dev"); } catch (Exception ex) { throw new Exception("escaped: " + ex.Message); }
            Check(!ok, "a failed move says so");
            Check(!ao.Supported, "and hides the item");
            Check(logs == 1, "logged once");
            Check(!ao.Move(new[] { 5 }, "dev") && logs == 1 && fb.Sets == 1, "no second try, no second log");
            var fb2 = new FakeBackend();
            var ao2 = new AppOutput(() => fb2, m => logs++);
            ao2.Init();
            fb2.FailGet = true;
            Check(ao2.Current(9) == null && !ao2.Supported, "a failed read is caught");
        }

        static void OutputMoveClear()
        {
            var fb = new FakeBackend();
            var ao = new AppOutput(() => fb, m => { });
            ao.Init();
            Check(ao.Supported, "supported");
            Check(ao.Move(new[] { 10, 11 }, "{0.0.0.00000000}.{abc}"), "move");
            Check(ao.Current(10) == "{0.0.0.00000000}.{abc}" && ao.Current(11) == "{0.0.0.00000000}.{abc}", "both processes moved");
            Check(ao.Move(new[] { 10, 11 }, null), "back to Default");
            Check(ao.Current(10) == null && ao.Current(11) == null, "cleared");
            Check(ao.Move(new int[0], "x"), "no processes is harmless");
            Check(AppOutput.EndpointPath("{0.0.0.00000000}.{abc}", false) == "\\\\?\\SWD#MMDEVAPI#{0.0.0.00000000}.{abc}#{e6327cad-dcec-4949-ae8a-991e976a79d2}", "render path");
            Check(AppOutput.EndpointId("\\\\?\\SWD#MMDEVAPI#{0.0.0.00000000}.{abc}#{e6327cad-dcec-4949-ae8a-991e976a79d2}") == "{0.0.0.00000000}.{abc}", "id back from the path");
            Check(AppOutput.EndpointId(null) == null && AppOutput.EndpointId("") == null && AppOutput.EndpointId("junk") == null, "odd values read as no override");
        }

        static void OutputGuid()
        {
            Check(AppOutput.FactoryIid(22000) == new Guid("ab3d4648-e242-459f-b02f-541c70306324"), "Windows 11 uses the 21H2 interface");
            Check(AppOutput.FactoryIid(21390) == new Guid("ab3d4648-e242-459f-b02f-541c70306324"), "21H2 boundary");
            Check(AppOutput.FactoryIid(19045) == new Guid("2a59116d-6c4f-45e0-a74f-707e3fef9258"), "older Windows 10 uses the other one");
            Check(AppOutput.FactoryIid(0) == new Guid("2a59116d-6c4f-45e0-a74f-707e3fef9258"), "unknown build tries the older one first");
        }
    }
}

namespace Echoa
{
    static partial class Tests
    {
        // EchoaTests.exe pillshot <dir>: the flyout with battery pills, a long name with its tooltip and a moved app, in every theme
        static int PillShot(string dir)
        {
            Directory.CreateDirectory(dir);
            var h = Host();
            h.Snap.Devices[0].Name = "WH-1000XM5"; h.Snap.Devices[0].Sub = "Headphones"; h.Snap.Devices[0].Battery = 62; h.Snap.Devices[0].Bluetooth = true;
            h.Snap.Devices[0].Apps.Add(new AppSnap { Key = "a", Exe = "a.exe", Name = "Spotify", Vol = 0.5f, OutputId = "x", Active = true });
            h.Snap.Devices[0].Apps.Add(new AppSnap { Key = "b", Exe = "b.exe", Name = "Chrome", Vol = 0.8f });
            h.Snap.Devices[1].Name = LongName; h.Snap.Devices[1].Battery = 22; h.Snap.Devices[1].BatteryCharging = true; h.Snap.Devices[1].Apps.Add(new AppSnap { Key = "c", Exe = "c.exe", Name = "Game" });
            h.Snap.Devices[2].Name = "Speakers"; h.Snap.Devices[2].Sub = "Realtek(R) Audio"; h.Snap.Devices[2].Battery = 9; h.Snap.Devices[2].Apps.Add(new AppSnap { Key = "d", Exe = "d.exe", Name = "Music" });
            foreach (ThemeMode m in Enum.GetValues(typeof(ThemeMode)))
            {
                Theme.SetMode(m);
                var p = Flyout(h);
                p.ApplyTheme();
                var rows = (IList)G(p, "rows");
                foreach (var r in rows) if (((DevSnap)G(r, "D"))?.Id == "B") { var nr = (Rectangle)C(p, "DeviceNameRect", r); CallNameTip(p, new Point(nr.X + 6, nr.Y + 10)); C(p, "UpdateNameTip"); }
                Pump(250);
                using (var bmp = new Bitmap(p.Width, p.Height)) { p.DrawToBitmap(bmp, new Rectangle(0, 0, p.Width, p.Height)); bmp.Save(Path.Combine(dir, "flyout-" + m + ".png")); }
                p.Close();
            }
            return 0;
        }

        // EchoaTests.exe live-output: asks the real Windows about this process only (reads, sets and clears its own entry)
        static int LiveOutput()
        {
            var ao = new AppOutput(AppOutput.OpenReal, m => Console.WriteLine("LOG " + m));
            ao.Init();
            Console.WriteLine("supported=" + ao.Supported + " build=" + Environment.OSVersion.Version);
            if (!ao.Supported) return 1;
            int me = System.Diagnostics.Process.GetCurrentProcess().Id;
            Console.WriteLine("own override before: " + (ao.Current(me) ?? "(none)"));
            var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
            en.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Console, out var dev);
            dev.GetId(out string id);
            Console.WriteLine("default device: " + id);
            Console.WriteLine("set: " + ao.Move(new[] { me }, id));
            Console.WriteLine("read back: " + (ao.Current(me) ?? "(none)"));
            Console.WriteLine("clear: " + ao.Move(new[] { me }, null));
            Console.WriteLine("after clear: " + (ao.Current(me) ?? "(none)"));
            Console.WriteLine("supported still=" + ao.Supported);
            return ao.Supported ? 0 : 1;
        }
    }
}
