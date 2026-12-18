using System.Collections.Generic;
using System.Drawing;
using System.Text.RegularExpressions;

namespace Echoa
{
    // UI-side view of the audio world. The engine builds these on its own thread and hands them over;
    // after that only the UI thread touches them.
    class AppSnap
    {
        public string Key;      // grouping key: exe path (lowercase), "exe:<name>" or "system"
        public string Exe;      // file name, lowercase ("osu!.exe"), "system" for system sounds
        public string Name;
        public Bitmap Icon;     // null = draw a glyph instead
        public float Vol;
        public bool Muted;
        public bool Active;
        public bool System;
        public List<int> Pids = new List<int>();   // processes behind this row (per-app output works per process)
        public string OutputId;                    // device this app was moved to (null = follows the default)
    }

    class DevSnap
    {
        public string Id;
        public string Name;     // e.g. "WH-1000XM5", "Speakers"
        public string Sub;      // the other half of the Windows name, e.g. "Headphones", "Realtek(R) Audio"
        public int FormFactor;  // EndpointFormFactor
        public bool Bluetooth;
        public bool Input;      // a microphone
        public string WinName;  // the name Windows uses, before any rename
        public string WinSub;   // Windows' other half of the name, untouched (Sub is the cleaned one)
        public int Battery = -1;       // headphone battery from Juice, -1 = none to show (setting off, no match, stale)
        public bool BatteryCharging;
        public float Vol;
        public bool VolKnown = true;   // false = Windows couldn't report it this time, so Vol is not real
        public bool Muted;
        public List<AppSnap> Apps = new List<AppSnap>();
    }

    class Snapshot
    {
        public List<DevSnap> Devices = new List<DevSnap>();
        public string DefaultId;
        public List<DevSnap> Inputs = new List<DevSnap>();
        public string DefaultInputId;
    }

    interface IAudioSink
    {
        void OnSnapshot(Snapshot s);
        // a device's volume changed outside Echoa; remember = worth saving for volume memory
        void OnDeviceVolume(string id, float vol, bool muted, bool remember);
        void OnAppVolume(string devId, string key, float vol, bool muted);
    }

    static class Names
    {
        static readonly Regex LeadNum = new Regex(@"^\s*\d{1,2}\s*-\s+", RegexOptions.Compiled);
        static readonly Regex TailDup = new Regex(@"\s*\(\s*\d{1,2}\s*-\s+.*\)\s*$", RegexOptions.Compiled);

        // What Echoa shows for a Windows device name: no "2- " in front, no "(2- Realtek(R) Audio)" tacked on the end.
        // Display only: the endpoint id and Windows' own name (DevSnap.WinName) stay as they are. Never returns an empty name
        // for a non-empty one, and a missing name is "Unknown device".
        public static string Clean(string raw)
        {
            string t = (raw ?? "").Trim();
            if (t.Length == 0) return "Unknown device";
            string c = LeadNum.Replace(t, "");
            c = TailDup.Replace(c, "").Trim();
            return c.Length == 0 ? t : c;
        }

        // The name to show: your own (Rename) always wins, else the cleaned one.
        public static string Shown(string rename, string winName) =>
            !string.IsNullOrWhiteSpace(rename) ? rename.Trim() : Clean(winName);

        // Sets Name and Sub on a list of devices: your Rename, else the cleaned Windows name. If cleaning would make two
        // devices show the same name, those two keep Windows' own names so you can still tell them apart.
        public static void Apply(IList<DevSnap> list, System.Func<string, string> renameOf)
        {
            foreach (var d in list)
            {
                if (d.WinName == null) d.WinName = d.Name;
                if (d.WinSub == null) d.WinSub = d.Sub ?? "";
                d.Name = Shown(renameOf(d.Id), d.WinName);
                d.Sub = string.IsNullOrWhiteSpace(d.WinSub) ? "" : Clean(d.WinSub);
            }
            var seen = new Dictionary<string, List<DevSnap>>(System.StringComparer.CurrentCultureIgnoreCase);
            foreach (var d in list)
            {
                if (!seen.TryGetValue(d.Name, out var l)) seen[d.Name] = l = new List<DevSnap>();
                l.Add(d);
            }
            foreach (var l in seen.Values)
            {
                if (l.Count < 2) continue;
                foreach (var d in l)
                {
                    bool renamed = !string.IsNullOrWhiteSpace(renameOf(d.Id));
                    if (renamed) continue;
                    d.Name = string.IsNullOrWhiteSpace(d.WinName) ? "Unknown device" : d.WinName.Trim();
                    d.Sub = d.WinSub ?? "";
                }
            }
        }

        static readonly string[] Chipset = { "realtek", "high definition audio", "nvidia", "amd ", "amd(", "intel", "conexant", "cirrus", "via hd", "idt ", "sound blaster", "usb audio device", "usb pnp", "microsoft" };

        // Windows calls a device "<description> (<interface>)": "Speakers (Realtek(R) Audio)", "Headphones (WH-1000XM5)".
        // Lead with whichever half actually identifies it.
        public static void Split(string friendly, string desc, string iface, out string name, out string sub)
        {
            desc = (desc ?? "").Trim();
            iface = (iface ?? "").Trim();
            if (desc.Length == 0 && iface.Length == 0) { name = (friendly ?? "Unknown device").Trim(); sub = ""; return; }
            if (iface.Length == 0) { name = desc; sub = ""; return; }
            if (desc.Length == 0) { name = iface; sub = ""; return; }
            string low = iface.ToLowerInvariant() + " ";
            bool chip = false;
            foreach (var c in Chipset) if (low.Contains(c)) { chip = true; break; }
            if (chip) { name = desc; sub = iface; }
            else { name = iface; sub = desc; }
            if (string.Equals(name, sub, System.StringComparison.OrdinalIgnoreCase)) sub = "";
        }
    }
}
