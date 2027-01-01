using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace Echoa
{
    // The room beside an auto-hidden taskbar, and the names of this PC's real devices.
    static partial class Tests
    {
        static void RunScreens()
        {
            T("taskbar: an auto-hidden bar is taken off on all four edges", BarEdges);
            T("taskbar: a bar that is always there is never taken off twice", BarNotTwice);
            T("taskbar: a screen left of and above the main one", BarNegative);
            T("taskbar: a thickness that can't be right is held to a quarter, and nothing gives the working area", BarOdd);
            T("taskbar: the edge of a hidden bar comes from where its window lies", BarEdgeOf);
            T("taskbar: the flyout opens beside the bar and never on it", BarFlyoutPlace);
            T("taskbar: menus stay off the bar", BarMenus);
            T("names: this PC's real devices", RealNames);
            T("names: a rename wins over a shared maker name, and Windows' names stay", RealNamesRename);
            T("names: an output and a mic of one headset don't change each other", NamesHeadset);
            T("names: the maker without (R) and Audio", NamesMaker);
            T("juice: headphones on Bluetooth and on a cable show one battery, on Bluetooth", BatteryOnce);
        }

        static readonly Rectangle Scr = new Rectangle(0, 0, 1920, 1080);

        static void BarEdges()
        {
            Check(WorkAreas.Without(Scr, Scr, WorkAreas.Bottom, 48) == new Rectangle(0, 0, 1920, 1032), "bottom");
            Check(WorkAreas.Without(Scr, Scr, WorkAreas.Top, 48) == new Rectangle(0, 48, 1920, 1032), "top");
            Check(WorkAreas.Without(Scr, Scr, WorkAreas.Left, 62) == new Rectangle(62, 0, 1858, 1080), "left");
            Check(WorkAreas.Without(Scr, Scr, WorkAreas.Right, 62) == new Rectangle(0, 0, 1858, 1080), "right");
        }

        static void BarNotTwice()
        {
            var work = new Rectangle(0, 0, 1920, 1032);
            Check(WorkAreas.Without(Scr, work, WorkAreas.Bottom, 48) == work, "already left out");
            Check(WorkAreas.Without(Scr, new Rectangle(0, 0, 1920, 1078), WorkAreas.Bottom, 48) == work, "a 2 px strip counts towards it");
            Check(WorkAreas.Without(Scr, new Rectangle(0, 40, 1920, 1040), WorkAreas.Bottom, 48) == new Rectangle(0, 40, 1920, 992), "another program's bar on top stays out too");
            Check(WorkAreas.SideOf(Scr, work) == WorkAreas.Bottom && WorkAreas.SideOf(Scr, new Rectangle(0, 48, 1920, 1032)) == WorkAreas.Top
                && WorkAreas.SideOf(Scr, new Rectangle(62, 0, 1858, 1080)) == WorkAreas.Left && WorkAreas.SideOf(Scr, new Rectangle(0, 0, 1858, 1080)) == WorkAreas.Right, "sides");
        }

        static void BarNegative()
        {
            var s = new Rectangle(-2560, -300, 2560, 1440);
            Check(WorkAreas.Without(s, s, WorkAreas.Bottom, 60) == new Rectangle(-2560, -300, 2560, 1380), "bottom");
            Check(WorkAreas.Without(s, s, WorkAreas.Left, 60) == new Rectangle(-2500, -300, 2500, 1440), "left");
        }

        static void BarOdd()
        {
            Check(WorkAreas.Without(Scr, Scr, WorkAreas.Bottom, 900).Height == 810, "a quarter at most");
            Check(WorkAreas.Without(Scr, Scr, WorkAreas.None, 48) == Scr && WorkAreas.Without(Scr, Scr, WorkAreas.Bottom, 0) == Scr && WorkAreas.Without(Scr, Scr, 9, 48) == Scr, "nothing found");
        }

        static void BarEdgeOf()
        {
            Check(WorkAreas.EdgeOf(Scr, new Rectangle(0, 1078, 1920, 48)) == WorkAreas.Bottom, "bottom, hidden");
            Check(WorkAreas.EdgeOf(Scr, new Rectangle(0, -46, 1920, 48)) == WorkAreas.Top, "top, hidden");
            Check(WorkAreas.EdgeOf(Scr, new Rectangle(-60, 0, 62, 1080)) == WorkAreas.Left, "left, hidden");
            Check(WorkAreas.EdgeOf(Scr, new Rectangle(1918, 0, 62, 1080)) == WorkAreas.Right, "right, hidden");
            Check(WorkAreas.Thickness(new Rectangle(0, 1078, 1920, 48), WorkAreas.Bottom) == 48, "its size, not what shows");
        }

        static void BarFlyoutPlace()
        {
            var size = new Size(380, 600);
            foreach (int side in new[] { WorkAreas.Left, WorkAreas.Top, WorkAreas.Right, WorkAreas.Bottom })
            {
                var room = WorkAreas.Without(Scr, Scr, side, 48);
                var r = new Rectangle(EchoaPanel.PlaceFor(new WorkAreas.Area { Room = room, Side = side }, size, 12), size);
                Check(room.Contains(r), "on the bar at side " + side);
                bool near = side == WorkAreas.Left ? r.X == 60 : side == WorkAreas.Top ? r.Y == 60 : side == WorkAreas.Right ? r.Right == 1860 : r.Bottom == 1020;
                Check(near, "12 px from the bar at side " + side + ": " + r);
            }
        }

        static void BarMenus()
        {
            var room = new Rectangle(0, 0, 1920, 1032);
            var sz = new Size(200, 150);
            Check(App.PlaceMenu(new Point(1000, 500), sz, false, room) == new Point(800, 500), "below left");
            Check(App.PlaceMenu(new Point(1000, 1000), sz, false, room) == new Point(800, 850), "turned over near the bottom");
            Check(App.PlaceMenu(new Point(1800, 1060), sz, true, room) == new Point(1600, 882), "the tray menu sits above the bar");
            Check(App.PlaceMenu(new Point(50, 20), sz, false, room) == new Point(0, 20), "held inside on the left");
        }

        // as Windows gave them on this PC (2026-12-31)
        static DevSnap Real(string id, string desc, string iface, int ff, bool bt = false, bool input = false)
        {
            Names.Split(null, desc, iface, out var n, out var sub);
            return new DevSnap { Id = id, Name = n, Sub = sub, Desc = desc, Iface = iface, FormFactor = ff, Bluetooth = bt, Input = input };
        }
        const string Sonar = "SteelSeries Sonar Virtual Audio Device";
        static List<DevSnap> RealOutputs() => new List<DevSnap>
        {
            Real("g50", "3 - Odyssey G50SF", "AMD High Definition Audio Device", 9),
            Real("bt", "Sony XM5", "WH-1000XM5", 3, true),
            Real("jack", "Sony XM5", "Realtek(R) Audio", 3),
            Real("spk", "Speakers", "Realtek(R) Audio", 1),
            Real("le", "Headset", "AMD Bluetooth Render Audio Device", 5, true),
            Real("game", "SteelSeries Sonar - Gaming", Sonar, 3),
            Real("chat", "SteelSeries Sonar - Chat", Sonar, 5),
        };
        static List<DevSnap> RealInputs() => new List<DevSnap>
        {
            Real("smic", "SteelSeries Sonar - Microphone", Sonar, 4, input: true),
            Real("arr", "Microphone Array", "AMD Audio Device", 4, input: true),
            Real("steam", "Microphone", "Steam Streaming Microphone", 4, input: true),
        };
        static string Show(IEnumerable<DevSnap> l) => string.Join("; ", l.Select(d => d.Name + "|" + d.Sub));

        static void RealNames()
        {
            var o = RealOutputs(); var i = RealInputs();
            for (int pass = 0; pass < 2; pass++)
            {
                Names.Apply(o, i, id => id == "bt" ? "SonyXM5" : "");
                Check(Show(o) == "Odyssey G50SF|Monitor; SonyXM5|Bluetooth; Sony XM5|Cable; Speakers|Realtek; Headset|Bluetooth; Sonar Gaming|SteelSeries; Sonar Chat|SteelSeries", Show(o));
                Check(Show(i) == "Sonar Microphone|SteelSeries; Microphone Array|AMD; Steam Streaming Microphone|Microphone", Show(i));
            }
            Check(o[5].WinName == Sonar && o[5].WinSub == "SteelSeries Sonar - Gaming", "Windows' names are untouched");
            Check(string.Join(",", o.Select(d => d.Id)) == "g50,bt,jack,spk,le,game,chat", "the order is untouched");
        }

        static void RealNamesRename()
        {
            var o = RealOutputs();
            Names.Apply(o, new DevSnap[0], id => id == "game" ? "My game" : "");
            Check(o[5].Name == "My game" && o[6].Name == "Sonar Chat" && o[5].WinName == Sonar, Show(o));
        }

        static void NamesHeadset()
        {
            var o = new List<DevSnap> { Real("a", "Headphones", "SteelSeries Arctis Nova 5", 3) };
            var i = new List<DevSnap> { Real("b", "Microphone", "SteelSeries Arctis Nova 5", 4, input: true) };
            Names.Apply(o, i, id => "");
            Check(o[0].Name == "SteelSeries Arctis Nova 5" && i[0].Name == "SteelSeries Arctis Nova 5", Show(o) + " / " + Show(i));
        }

        static void NamesMaker()
        {
            Check(Names.Maker("Realtek(R) Audio") == "Realtek", Names.Maker("Realtek(R) Audio"));
            Check(Names.Maker("2- Realtek(R) Audio") == "Realtek", "with a number");
            Check(Names.Maker("Audio Device") == "Audio Device", "never empty");
            Check(Names.Maker(null) == "", "none");
        }

        static void BatteryOnce()
        {
            var o = RealOutputs();
            Names.Apply(o, new DevSnap[0], id => "");
            var list = new List<JuiceDevice> { new JuiceDevice { Type = "headphones", Percent = 60, Name = "SonyXM5" } };
            JuiceBattery.Assign(list, o);
            Check(o[1].Battery == 60 && o.Where(d => d.Id != "bt").All(d => d.Battery < 0), string.Join(",", o.Select(d => d.Battery)));
            o.RemoveAt(1);
            JuiceBattery.Assign(list, o);
            Check(o.First(d => d.Id == "jack").Battery == 60, "alone, the one match still shows it");
            JuiceBattery.Assign(null, o);
            Check(o.All(d => d.Battery < 0), "off");
        }
    }
}
