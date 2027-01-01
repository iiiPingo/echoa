using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Echoa.CoreAudio;

namespace Echoa
{
    // EchoaTests.exe live-move [seconds]: a separate Edge with its own empty profile plays a quiet tone; Echoa's engine moves it to
    // another real output and back. Prints processes, routes read back, session states and levels, then puts Edge's routes back.
    static partial class Tests
    {
        class QuietSink : IAudioSink
        {
            public Snapshot Last;
            public void OnSnapshot(Snapshot s) { Last = s; }
            public void OnDeviceVolume(string id, float vol, bool muted, bool remember) { }
            public void OnAppVolume(string devId, string key, float vol, bool muted) { }
        }

        static int LiveMove()
        {
            string dir = Path.Combine(Path.GetTempPath(), "echoa-move-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string edge = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe";
            var ao = new AppOutput(AppOutput.OpenReal, m => Console.WriteLine("LOG " + m));
            ao.Init();
            var routes = new Dictionary<int, string>();
            foreach (var p in Process.GetProcessesByName("msedge")) routes[p.Id] = ao.Current(p.Id);
            Console.WriteLine("Edge routes before: " + string.Join(", ", routes.Select(r => r.Key + "=" + (r.Value ?? "none"))));
            File.WriteAllText(Path.Combine(dir, "t.html"),
                "<title>tone</title><video id=v autoplay loop></video><script>const r=44100,n=r*2,b=new DataView(new ArrayBuffer(44+n*2));" +
                "[0x52494646,36+n*2,0x57415645,0x666d7420,16,0,r,r*2,0,0x64617461,n*2].forEach(()=>0);" +
                "const s=(o,t)=>[...t].forEach((c,i)=>b.setUint8(o+i,c.charCodeAt(0)));s(0,'RIFF');b.setUint32(4,36+n*2,true);s(8,'WAVEfmt ');b.setUint32(16,16,true);" +
                "b.setUint16(20,1,true);b.setUint16(22,1,true);b.setUint32(24,r,true);b.setUint32(28,r*2,true);b.setUint16(32,2,true);b.setUint16(34,16,true);s(36,'data');b.setUint32(40,n*2,true);" +
                "for(let i=0;i<n;i++)b.setInt16(44+i*2,Math.sin(2*Math.PI*300*i/r)*500,true);v.src=URL.createObjectURL(new Blob([b.buffer],{type:'audio/wav'}));v.play()</script>");
            var before = new HashSet<int>(Process.GetProcessesByName("msedge").Select(p => p.Id));
            Process.Start(new ProcessStartInfo(edge, "--user-data-dir=\"" + dir + "\\p\" --no-first-run --no-default-browser-check --autoplay-policy=no-user-gesture-required --disable-features=CalculateNativeWinOcclusion --disable-backgrounding-occluded-windows --disable-renderer-backgrounding --window-size=300,200 --app=\"file:///" + dir.Replace('\\', '/') + "/t.html\"") { UseShellExecute = false });
            var sink = new QuietSink();
            var eng = new Engine(sink, SynchronizationContext.Current) { AppMemoryOn = false, DeviceMemoryOn = false, BlockSteal = false, RulesOn = false };
            eng.Start();
            HashSet<int> mine = new HashSet<int>();
            void Look() { foreach (var p in Process.GetProcessesByName("msedge")) if (!before.Contains(p.Id)) mine.Add(p.Id); }
            string[] Dump(string what)
            {
                Look();
                var live = new List<string>();
                Console.WriteLine("-- " + what);
                foreach (var g in mine.GroupBy(p => ao.Current(p) ?? "none")) Console.WriteLine("   route " + g.Key + ": pids " + string.Join(",", g));
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
                en.EnumAudioEndpoints(EDataFlow.Render, DeviceState.Active, out var c); c.GetCount(out int n);
                for (int i = 0; i < n; i++)
                {
                    c.Item(i, out var d); d.GetId(out var id);
                    var iid = Iids.SessionManager2;
                    if (d.Activate(ref iid, 23, IntPtr.Zero, out object o) != 0) continue;
                    ((IAudioSessionManager2)o).GetSessionEnumerator(out var se); se.GetCount(out int k);
                    for (int j = 0; j < k; j++)
                    {
                        se.GetSession(j, out var sc); var s2 = (IAudioSessionControl2)sc;
                        s2.GetProcessId(out int pid); if (!mine.Contains(pid)) continue;
                        s2.GetState(out var st); float peak = 0;
                        for (int t = 0; t < 6; t++) { ((IAudioMeterInformation)sc).GetPeakValue(out float p); peak = Math.Max(peak, p); Thread.Sleep(15); }
                        Console.WriteLine("   session on " + id.Substring(18) + " pid " + pid + " " + st + " peak " + peak.ToString("0.0000"));
                        if (st == SessionState.Active && peak > 0.001f) live.Add(id);
                    }
                }
                var snap = sink.Last;
                Console.WriteLine("   Echoa's rows: " + (snap == null ? "-" : string.Join(", ", snap.Devices.Where(d => d.Apps.Any(a => a.Exe == "msedge.exe")).Select(d => d.Name + (d.Apps.First(a => a.Exe == "msedge.exe").Active ? " (playing)" : "")))));
                return live.ToArray();
            }
            int fails = 0;
            try
            {
                // a locked PC is slower to start it
                for (int i = 0; i < 10 && (i < 2 || Dump("playing").Length == 0); i++) Pump(2500);
                var snap = sink.Last;
                var app = snap.Devices.SelectMany(d => d.Apps).FirstOrDefault(a => a.Exe == "msedge.exe");
                if (app == null) { Console.WriteLine("Edge never played"); return 1; }
                var def = snap.DefaultId;
                Console.WriteLine("default " + snap.Devices.First(d => d.Id == def).Name);
                foreach (var to in snap.Devices.Where(d => d.Id != def && !(d.Desc ?? "").Contains("Sonar")).ToList())
                    foreach (var back in new[] { null, def })
                    {
                        Console.WriteLine("==== to " + to.Name + " / " + to.Sub + ", back by " + (back == null ? "clearing" : "naming the current output"));
                        eng.SetAppOutput(app.Key, to.Id); Pump(500); Dump("there 0.5 s"); Pump(2500);
                        bool there = Dump("there 3 s").Contains(to.Id);
                        eng.SetAppOutput(app.Key, back); Pump(500); Dump("back 0.5 s"); Pump(3500);
                        bool home = Dump("back 4 s").Contains(def);
                        Console.WriteLine((there && home ? "OK   " : "FAIL ") + "there=" + there + " back=" + home);
                        if (!there || !home) fails++;
                    }
            }
            finally
            {
                foreach (var pid in mine) ao.Move(new[] { pid }, null);
                foreach (var kv in routes) if (kv.Value != null) ao.Move(new[] { kv.Key }, kv.Value);
                Console.WriteLine("Edge routes after: " + string.Join(", ", routes.Select(r => r.Key + "=" + (ao.Current(r.Key) ?? "none"))));
                foreach (var pid in mine) try { Process.GetProcessById(pid).Kill(); } catch { }
                eng.Dispose();
                Thread.Sleep(800);
                try { Directory.Delete(dir, true); } catch { }
            }
            return fails;
        }
    }
}
