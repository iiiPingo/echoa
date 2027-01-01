using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Echoa
{
    // one "device=type|percent|charging|name" line of Juice's status.txt
    class JuiceDevice
    {
        public string Type = "", Name = "";
        public int Percent;
        public bool Charging;
        public bool SameAs(JuiceDevice o) => o != null && Type == o.Type && Name == o.Name && Percent == o.Percent && Charging == o.Charging;
    }

    // Headphone battery from Juice (the battery app). Juice writes status.txt for Minibar:
    //   # Juice battery status ...
    //   updated=2026-12-18 18:13:32          (local time)
    //   device=headphones|60|0|SonyXM5       (type|percent, -1 unknown|charging 0/1|name, the name last so it may hold '|')
    // It sits next to Juice.exe, or in %APPDATA%\Juice when that folder can't be written, is rewritten on every reading and is
    // deleted when Juice closes. Echoa only reads it: a FileSystemWatcher (debounced) tells it when it changed, nothing polls.
    // No match, a stale file or no running Juice means no pill, never a wrong one.
    sealed class JuiceBattery : IDisposable
    {
        public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(10);
        const string FileName = "status.txt";

        // ------------------------------------------------------------ reading the file (pure, tested)
        public static List<JuiceDevice> Parse(string text, out DateTime? updated)
        {
            updated = null;
            var list = new List<JuiceDevice>();
            if (string.IsNullOrEmpty(text)) return list;
            foreach (var raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim().ToLowerInvariant(), val = line.Substring(eq + 1);
                if (key == "updated")
                {
                    if (DateTime.TryParseExact(val.Trim(), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) updated = t;
                }
                else if (key == "device")
                {
                    var p = val.Split(new[] { '|' }, 4);
                    if (p.Length < 4) continue;
                    if (!int.TryParse(p[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int pct) || pct < 0 || pct > 100) continue;
                    string name = p[3].Trim();
                    if (name.Length == 0) continue;
                    list.Add(new JuiceDevice { Type = p[0].Trim().ToLowerInvariant(), Percent = pct, Charging = p[2].Trim() == "1", Name = name });
                }
            }
            return list;
        }

        // fresh = written (file time) and stamped (updated= line, when there is a readable one) within the last 10 minutes
        public static bool Fresh(DateTime? updated, DateTime fileTime, DateTime now)
        {
            if (now - fileTime > MaxAge) return false;
            if (updated.HasValue && now - updated.Value > MaxAge) return false;
            return true;
        }

        // ------------------------------------------------------------ matching a Windows audio device to a Juice device
        static readonly string[] Audio = { "headphones", "earbuds", "headset" };
        static readonly string[] Noise = { "hands-free ag audio", "hands-free", "ag audio", "stereo", "a2dp" };
        static readonly HashSet<string> Generic = new HashSet<string>(StringComparer.Ordinal)
        {
            "headphones", "headset", "speakers", "speaker", "earphones", "earbuds", "microphone", "hands-free", "stereo", "bluetooth",
            "audio", "line out", "digital output", "usb audio", "usb audio device", "high definition audio device", "realtek audio", "realtek(r) audio",
            "display audio", "hdmi", "nvidia high definition audio", "bluetooth headphones", "bluetooth headset", "wireless headphones", "wireless headset",
        };

        // lower case, no "2- ", no Bluetooth profile words at the end ("WH-1000XM4 Hands-Free" is "wh-1000xm4")
        public static string Norm(string name)
        {
            string t = Names.Clean(name).ToLowerInvariant();
            t = string.Join(" ", t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries));
            bool again = true;
            while (again)
            {
                again = false;
                foreach (var n in Noise)
                    if (t.EndsWith(" " + n, StringComparison.Ordinal)) { t = t.Substring(0, t.Length - n.Length - 1).TrimEnd(); again = true; }
            }
            return t.Trim(' ', '(', ')', '[', ']', '-');
        }

        // "Sony XM5" and "SonyXM5" are the same name: spaces and dashes don't count
        static string Squash(string n) => new string(n.Where(c => c != ' ' && c != '-' && c != '_' && c != '.').ToArray());

        // the names Windows gives an audio device that can say which device it is: "Headphones (WH-1000XM4)" gives "wh-1000xm4";
        // the part that only says what kind of device it is ("Headphones") is left out
        public static List<string> NameKeys(DevSnap d)
        {
            var keys = new List<string>();
            foreach (var c in new[] { d.WinName ?? d.Name, d.WinSub ?? d.Sub })
            {
                string k = Norm(c ?? "");
                if (k.Length >= 3 && !Generic.Contains(k) && !keys.Contains(k)) keys.Add(k);
            }
            return keys;
        }

        // Puts each battery on its device. Headphones plugged in with a cable can carry the same name as their Bluetooth side:
        // when several outputs match one battery, only the Bluetooth ones show it.
        public static void Assign(IList<JuiceDevice> list, IList<DevSnap> devs)
        {
            var hits = devs.Select(d => Match(list, d)).ToList();
            for (int i = 0; i < devs.Count; i++)
            {
                var j = hits[i];
                if (j != null && !devs[i].Bluetooth && Enumerable.Range(0, devs.Count).Any(k => hits[k] == j && devs[k].Bluetooth)) j = null;
                devs[i].Battery = j == null ? -1 : j.Percent;
                devs[i].BatteryCharging = j != null && j.Charging;
            }
        }

        // The one headphone/earbud/headset in Juice's list that this audio device is. Equal names, or one inside the other
        // (4+ letters, so "Pro" never matches "AirPods Pro"). Two or more matches is "can't tell": null.
        public static JuiceDevice Match(IList<JuiceDevice> devs, DevSnap d)
        {
            if (devs == null || d == null || d.Input) return null;
            var keys = NameKeys(d);
            if (keys.Count == 0) return null;
            JuiceDevice found = null;
            foreach (var j in devs)
            {
                if (!Audio.Contains(j.Type) || j.Percent < 0) continue;
                string jk = Squash(Norm(j.Name));
                if (jk.Length < 3) continue;
                bool hit = false;
                foreach (var k0 in keys)
                {
                    string k = Squash(k0);
                    if (k == jk) { hit = true; break; }
                    if (Math.Min(k.Length, jk.Length) >= 4 && (k.Contains(jk) || jk.Contains(k))) { hit = true; break; }
                }
                if (!hit) continue;
                if (found != null) return null;
                found = j;
            }
            return found;
        }

        // ------------------------------------------------------------ live watching
        readonly SynchronizationContext ui;
        readonly Action changed;
        readonly Func<DateTime> now;
        readonly Func<List<string>> findDirs;
        readonly Func<bool> running;
        readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
        readonly Timer debounce;
        List<string> watched = new List<string>();
        DateTime lastFind = DateTime.MinValue;
        bool disposed, started;
        public IList<JuiceDevice> Current { get; private set; } = new List<JuiceDevice>();

        public JuiceBattery(SynchronizationContext ui, Action changed, Func<DateTime> now = null, Func<List<string>> findDirs = null, Func<bool> running = null)
        {
            this.ui = ui;
            this.changed = changed;
            this.now = now ?? (() => DateTime.Now);
            this.findDirs = findDirs ?? FindDirs;
            this.running = running ?? JuiceRunning;
            debounce = new Timer(_ => { if (!disposed) ui.Post(__ => { try { Reload(false); } catch (Exception ex) { Log.Crash(ex); } }, null); }, null, Timeout.Infinite, Timeout.Infinite);
        }

        public void Start() { started = true; Reload(true); }

        public void Stop()
        {
            started = false;
            Unwatch();
            if (Current.Count > 0) { Current = new List<JuiceDevice>(); changed?.Invoke(); }
        }

        // read it again now (UI thread). rescan = look for Juice's folder again (rate limited, so a missing Juice costs nothing)
        public void Reload(bool rescan)
        {
            if (!started || disposed) return;
            var list = new List<JuiceDevice>();
            try
            {
                if (rescan || watched.Count == 0)
                {
                    var t = now();
                    if (watched.Count > 0 || (t - lastFind).TotalSeconds >= 20 || lastFind == DateTime.MinValue)
                    {
                        lastFind = t;
                        Rewatch(findDirs());
                    }
                }
                if (watched.Count > 0 && running())
                {
                    foreach (var dir in watched)
                    {
                        var r = ReadDir(dir);
                        if (r != null) { list = r; break; }
                    }
                }
            }
            catch (Exception ex) { Log.Crash(ex); list = new List<JuiceDevice>(); }
            bool same = list.Count == Current.Count && list.Zip(Current, (a, b) => a.SameAs(b)).All(x => x);
            if (same) return;
            Current = list;
            changed?.Invoke();
        }

        // the devices in dir's status.txt, null when there is none or it is stale
        List<JuiceDevice> ReadDir(string dir)
        {
            string path = Path.Combine(dir, FileName);
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists || fi.Length == 0 || fi.Length > 64 * 1024) return null;
                string text;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs, new UTF8Encoding(false)))
                    text = sr.ReadToEnd();
                var list = Parse(text, out var upd);
                return Fresh(upd, fi.LastWriteTime, now()) ? list : null;
            }
            catch { return null; }
        }

        void Rewatch(List<string> dirs)
        {
            dirs = dirs.Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (dirs.SequenceEqual(watched, StringComparer.OrdinalIgnoreCase) && watchers.Count == dirs.Count) return;
            Unwatch();
            foreach (var d in dirs)
            {
                try
                {
                    var w = new FileSystemWatcher(d, FileName) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime };
                    FileSystemEventHandler h = (o, e) => Kick();
                    w.Changed += h; w.Created += h; w.Deleted += h;
                    w.Renamed += (o, e) => Kick();
                    w.Error += (o, e) => Kick();
                    w.EnableRaisingEvents = true;
                    watchers.Add(w);
                    watched.Add(d);
                }
                catch (Exception ex) { Log.Crash(ex); }
            }
        }

        void Unwatch()
        {
            foreach (var w in watchers) { try { w.EnableRaisingEvents = false; w.Dispose(); } catch { } }
            watchers.Clear();
            watched = new List<string>();
            lastFind = DateTime.MinValue;
        }

        // Juice rewrites the file in two steps (temp file, then rename): wait a moment, read once
        void Kick() { if (!disposed) try { debounce.Change(300, Timeout.Infinite); } catch { } }

        public void Dispose()
        {
            disposed = true;
            Unwatch();
            try { debounce.Dispose(); } catch { }
        }

        // ------------------------------------------------------------ where Juice lives
        // %APPDATA%\Juice, and the folder of every running Juice.exe (it keeps its files next to itself when it can)
        public static List<string> FindDirs()
        {
            var dirs = new List<string>();
            try
            {
                string roam = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (!string.IsNullOrEmpty(roam)) dirs.Add(Path.Combine(roam, "Juice"));
            }
            catch { }
            try
            {
                foreach (var p in Process.GetProcesses())
                {
                    using (p)
                    {
                        try
                        {
                            if (!p.ProcessName.StartsWith("Juice", StringComparison.OrdinalIgnoreCase)) continue;
                            string exe = p.MainModule.FileName;
                            if (!string.Equals(FileVersionInfo.GetVersionInfo(exe).ProductName, "Juice", StringComparison.OrdinalIgnoreCase)) continue;
                            dirs.Add(Path.GetDirectoryName(exe));
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return dirs;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr OpenMutexW(uint access, bool inherit, string name);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        // Juice holds a named mutex while it runs; a crashed Juice leaves its status.txt behind, the mutex goes with it
        public static bool JuiceRunning()
        {
            foreach (var n in new[] { "Local\\JuiceBatteryTray-Anas", "Local\\JuiceBatteryTray-Anas-Dev" })
            {
                IntPtr h = OpenMutexW(0x00100000, false, n);   // SYNCHRONIZE
                if (h != IntPtr.Zero) { CloseHandle(h); return true; }
            }
            try
            {
                var ps = Process.GetProcessesByName("Juice");
                bool any = ps.Length > 0;
                foreach (var p in ps) p.Dispose();
                return any;
            }
            catch { return false; }
        }
    }
}
