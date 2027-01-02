using System;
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
        public string ExePath;  // full path to the exe, when known (for saving/renewing the cached icon)
        public string Name;
        public Bitmap Icon;     // null = draw a glyph instead
        public float Vol;
        public bool Muted;
        public bool Active;
        public bool System;
        public List<int> Pids = new List<int>();   // processes behind this row (per-app output works per process)
        public string OutputId;                    // device this app was moved to (null = follows the default)
        public string Note;                        // something the row has to say after a move ("Restart the app to hear it here")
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
        public string Desc, Iface;   // Windows' two halves as they are: the description and the interface (null = not known)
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

    // One row per app. Windows keeps an app's old, silent session on every output it ever played on, so a moved app would
    // show up on all of them. Playing: there, on two outputs only when it really plays on both. Silent: where it was moved
    // to, else on the current output, else where it is. heading: apps on their way right now -> the output they go to.
    static class AppRows
    {
        public static void OneEach(Snapshot s, Func<string, string> heading)
        {
            var all = new Dictionary<string, List<KeyValuePair<DevSnap, AppSnap>>>();
            foreach (var d in s.Devices)
                foreach (var a in d.Apps)
                {
                    if (a.System) continue;
                    if (!all.TryGetValue(a.Key, out var l)) all[a.Key] = l = new List<KeyValuePair<DevSnap, AppSnap>>();
                    l.Add(new KeyValuePair<DevSnap, AppSnap>(d, a));
                }
            foreach (var kv in all)
            {
                var l = kv.Value;
                DevSnap Dev(string id) => id == null ? null : s.Devices.Find(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));
                var to = Dev(heading(kv.Key));
                if (to == null)
                {
                    if (l.Exists(p => p.Value.Active)) { foreach (var p in l) if (!p.Value.Active) p.Key.Apps.Remove(p.Value); continue; }
                    to = Dev(l.Find(p => p.Value.OutputId != null).Value?.OutputId);
                    if (to == null) to = l.Exists(p => p.Key.Id == s.DefaultId) ? Dev(s.DefaultId) : l[0].Key;
                }
                var keep = l.Find(p => p.Key == to).Value;
                bool active = l.Exists(p => p.Value.Active);
                if (keep == null) { keep = l.Find(p => p.Value.Active).Value ?? l[0].Value; to.Apps.Add(keep); }
                foreach (var p in l)
                {
                    foreach (int pid in p.Value.Pids) if (!keep.Pids.Contains(pid)) keep.Pids.Add(pid);
                    if (p.Key != to || p.Value != keep) p.Key.Apps.Remove(p.Value);
                }
                keep.Active = active;
            }
        }
    }

    // What an app is called: the name in its exe, never the title of what it plays.
    static class AppNames
    {
        static readonly Regex Build = new Regex(@"[-_ ]?(win64|win32|wingdk|x64|x86)([-_ ]?shipping)?$|[-_ ]shipping$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // "SilverPalaceClient-Win64-Shipping" -> "Silver Palace"
        public static string FromFile(string file)
        {
            string stem = System.IO.Path.GetFileNameWithoutExtension(file ?? "").Trim(), t = Build.Replace(stem, "");
            t = Regex.Replace(t, @"[-_ ]?client$", "", RegexOptions.IgnoreCase);
            if (t.Length == 0) t = stem;
            if (t.Length == 0) return "Unknown app";
            t = Regex.Replace(t.Replace('_', ' '), @"(?<=[a-z])(?=[A-Z][a-z])", " ").Trim();
            return char.ToUpper(t[0]) + t.Substring(1);
        }

        // the first of the exe's own names that says something; one that is only the file's name again is tidied up
        public static string Pick(string file, params string[] own)
        {
            string stem = System.IO.Path.GetFileNameWithoutExtension(file ?? "");
            foreach (var o in own)
            {
                string t = (o ?? "").Trim();
                if (t.Length == 0 || t.Length > 40 || Build.IsMatch(t) || t.Equals("BootstrapPackagedGame", StringComparison.OrdinalIgnoreCase)) continue;
                if (t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                if (t == t.ToLowerInvariant() && string.Equals(t, stem, StringComparison.OrdinalIgnoreCase)) continue;
                return t;
            }
            return FromFile(file);
        }

        static readonly Regex Tags = new Regex(@"\s*[\[\u3010][^\]\u3011]*[\]\u3011]\s*", RegexOptions.Compiled);
        static readonly Regex Kind = new Regex(@"\.(mkv|mp4|avi|webm|mov|mp3|flac|m4a|ogg|opus|wav)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        // a title without "[1080p]" and the like
        public static string Title(string raw)
        {
            string t = Kind.Replace(Tags.Replace(Kind.Replace((raw ?? "").Trim(), ""), " ").Trim(), "").Trim();
            return t.Length == 0 ? (raw ?? "").Trim() : t;
        }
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

        public static void Apply(IList<DevSnap> list, Func<string, string> renameOf) => Apply(list, new DevSnap[0], renameOf);

        // Sets Name and Sub on the outputs and the microphones: your Rename, else the cleaned Windows name. A maker that gives
        // all its devices one interface name (both Sonar outputs are "SteelSeries Sonar Virtual Audio Device") only tells them
        // apart in the description, so those lead with that. If two devices in one list still show the same name because
        // cleaning took something away, they keep Windows' own names. WinName and WinSub are never touched.
        public static void Apply(IList<DevSnap> outputs, IList<DevSnap> inputs, Func<string, string> renameOf)
        {
            var all = new List<DevSnap>(outputs);
            all.AddRange(inputs);
            var renamed = new HashSet<DevSnap>();
            foreach (var d in all)
            {
                if (d.WinName == null) d.WinName = d.Name;
                if (d.WinSub == null) d.WinSub = d.Sub ?? "";
                string own = renameOf(d.Id);
                if (!string.IsNullOrWhiteSpace(own)) renamed.Add(d);
                d.Name = Shown(own, d.WinName);
                d.Sub = Kind(d, null);
            }
            // an output and a microphone of one maker count together when their descriptions start alike ("SteelSeries Sonar - ...")
            foreach (var l in Alike(all, d => Clean(d.WinName)))
                if (!Lead(l, renamed, true))
                    foreach (var side in new[] { outputs, inputs }) Lead(l.FindAll(side.Contains), renamed, false);
            foreach (var side in new[] { outputs, inputs })
                foreach (var l in Alike(side, d => d.Name))
                {
                    if (l.Count < 2) continue;
                    foreach (var d in l)
                        if (!renamed.Contains(d)) d.Name = string.IsNullOrWhiteSpace(d.WinName) ? "Unknown device" : d.WinName.Trim();
                }
        }

        static List<List<DevSnap>> Alike(IEnumerable<DevSnap> list, Func<DevSnap, string> by)
        {
            var seen = new Dictionary<string, List<DevSnap>>(StringComparer.CurrentCultureIgnoreCase);
            var all = new List<List<DevSnap>>();
            foreach (var d in list)
            {
                string k = by(d);
                if (!seen.TryGetValue(k, out var l)) { seen[k] = l = new List<DevSnap>(); all.Add(l); }
                l.Add(d);
            }
            return all;
        }

        static string[] Words(string t)
        {
            var l = new List<string>();
            foreach (var w in Clean(t).Split(' ')) if (w.Length > 0 && w != "-" && w != "\u2013") l.Add(w);
            return l.ToArray();
        }

        // one name for all of them, but different descriptions: lead with the description, without the words they all start
        // with except the last of those ("Sonar Gaming", and "SteelSeries" below it)
        static bool Lead(List<DevSnap> l, HashSet<DevSnap> renamed, bool mustShare)
        {
            if (l.Count < 2) return false;
            var words = l.ConvertAll(d => string.IsNullOrWhiteSpace(d.Desc) ? null : Words(d.Desc));
            if (words.Contains(null)) return false;
            var different = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var w in words) different.Add(string.Join(" ", w));
            if (different.Count < 2) return false;
            int shared = 0;
            while (words.TrueForAll(w => w.Length > shared && string.Equals(w[shared], words[0][shared], StringComparison.OrdinalIgnoreCase))) shared++;
            if (mustShare && shared == 0) return false;
            int drop = Math.Max(0, shared - 1);
            for (int i = 0; i < l.Count; i++)
            {
                if (renamed.Contains(l[i])) continue;
                l[i].Name = string.Join(" ", words[i], drop, words[i].Length - drop);
                l[i].Sub = Kind(l[i], drop > 0 ? string.Join(" ", words[i], 0, drop) : Maker(l[i].Iface));
            }
            return true;
        }

        // the small line under a name: how it is connected, else who made it
        static string Kind(DevSnap d, string maker)
        {
            string iface = !string.IsNullOrWhiteSpace(d.Iface) ? d.Iface : IsChipset(d.WinSub) ? d.WinSub : "";
            string sub;
            if (d.Bluetooth) sub = "Bluetooth";
            else if (d.FormFactor == 9) sub = "Monitor";
            else if (!d.Input && (d.FormFactor == 3 || d.FormFactor == 5) && IsChipset(iface)) sub = "Cable";
            else if (maker != null) sub = maker;
            else if (string.IsNullOrWhiteSpace(d.WinSub)) sub = "";
            else sub = IsChipset(d.WinSub) ? Maker(d.WinSub) : Clean(d.WinSub);
            return string.Equals(sub, d.Name, StringComparison.OrdinalIgnoreCase) ? "" : sub;
        }

        static readonly Regex MakerNoise = new Regex(@"\((R|TM|C)\)|\b(Audio|Device)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // "Realtek(R) Audio" is "Realtek"
        public static string Maker(string iface)
        {
            if (string.IsNullOrWhiteSpace(iface)) return "";
            string c = Clean(iface), t = Regex.Replace(MakerNoise.Replace(c, " "), @"\s+", " ").Trim();
            return t.Length == 0 ? c : t;
        }

        static bool IsChipset(string iface)
        {
            string low = (iface ?? "").ToLowerInvariant() + " ";
            foreach (var c in Chipset) if (low.Contains(c)) return true;
            return false;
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
            if (IsChipset(iface)) { name = desc; sub = iface; }
            else { name = iface; sub = desc; }
            if (string.Equals(name, sub, StringComparison.OrdinalIgnoreCase)) sub = "";
        }
    }
}
