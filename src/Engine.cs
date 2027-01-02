using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Echoa.CoreAudio;

namespace Echoa
{
    // Owns every Core Audio object on one MTA thread. Windows calls our callbacks on its own threads;
    // they only copy values and queue work here. Results go to the UI through the sink, posted.
    class Engine : IDisposable
    {
        public static Guid Ctx = new Guid("5a1c0de5-5195-4e1f-9a7e-51b0c0ffee01");   // tags changes Echoa makes itself

        // settings the UI shares with us (thread-safe)
        public volatile bool AppMemoryOn = true, DeviceMemoryOn = true, BlockSteal = true;
        public readonly ConcurrentDictionary<string, float> AppMemory = new ConcurrentDictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        public readonly ConcurrentDictionary<string, float> DeviceMemory = new ConcurrentDictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        public readonly ConcurrentDictionary<string, byte> NoSteal = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        public volatile int IconPx = 20;
        // stage 2: volume limits, ramp-up, auto-switch rules
        public volatile bool CapsOn, RampOn, RulesOn = true;
        public readonly ConcurrentDictionary<string, float> Caps = new ConcurrentDictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        public readonly ConcurrentDictionary<string, byte> AutoDefault = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        public readonly ConcurrentDictionary<string, string> Fallback = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static readonly int MyPid = Process.GetCurrentProcess().Id;
        // per-app output ("Move to..."): only used from the audio thread; Out.Supported is what the menu looks at
        public readonly AppOutput Out = new AppOutput(AppOutput.OpenReal, Log.Note);
        readonly Dictionary<int, string> outCache = new Dictionary<int, string>();   // pid -> device id it was moved to ("" = none)

        readonly IAudioSink sink;
        readonly SynchronizationContext ui;
        readonly BlockingCollection<Action> q = new BlockingCollection<Action>();
        readonly Thread thread;
        readonly ConcurrentDictionary<string, DateTime> connectTimes = new ConcurrentDictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        IMMDeviceEnumerator en;
        NotifyClient nc;
        IPolicyConfig policy;
        readonly Dictionary<string, Dev> devs = new Dictionary<string, Dev>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Dev> ins = new Dictionary<string, Dev>(StringComparer.OrdinalIgnoreCase);   // microphones
        readonly Dictionary<string, AppInfo> apps = new Dictionary<string, AppInfo>();
        string defaultId, expectDefault, defaultInId, prevDefaultId;
        DateTime expectUntil, prevChangedAt;
        bool disposed;

        // Windows Audio restarting kills every audio object and callback, so check on it (one cheap query)
        const int HealthMs = 5000;
        Timer healthTimer;
        int svcPid = -1, reconnects, brokenTries;

        // debounced refreshes
        readonly object dirtyGate = new object();
        readonly HashSet<string> dirtySessions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool dirtyDevices;
        Timer dirtyTimer;

        public Engine(IAudioSink sink, SynchronizationContext ui)
        {
            this.sink = sink;
            this.ui = ui;
            thread = new Thread(Run) { IsBackground = true, Name = "EchoaAudio" };
            thread.SetApartmentState(ApartmentState.MTA);
        }

        public void Start() => thread.Start();

        void Run()
        {
            try
            {
                svcPid = Native.ServicePid("Audiosrv");
                Init();
                if (devs.Count == 0) reconnects = 6;   // at sign-in the audio service may not be ready yet
            }
            catch (Exception ex) { Log.Crash(ex); reconnects = 6; }
            try { Out.Init(); } catch (Exception ex) { Log.Crash(ex); }
            healthTimer = new Timer(_ => Post(CheckAudio), null, HealthMs, HealthMs);
            foreach (var a in q.GetConsumingEnumerable())
            {
                try { a(); }
                catch (Exception ex) { Log.Crash(ex); }
            }
            try { healthTimer.Dispose(); } catch { }
            try { Shutdown(); } catch { }
        }

        void CheckAudio()
        {
            int pid = Native.ServicePid("Audiosrv");
            if (pid == 0) { svcPid = 0; return; }   // stopped: wait until it's back
            if (pid > 0 && svcPid >= 0 && pid != svcPid) reconnects = 6;   // it restarted
            if (pid > 0) svcPid = pid;
            bool broken = DefaultBroken();
            if (!broken) brokenTries = 0;
            if (reconnects <= 0 && !(broken && brokenTries < 3)) return;
            if (broken) brokenTries++;
            try
            {
                Reconnect();
                reconnects = devs.Count > 0 ? 0 : Math.Max(0, reconnects - 1);
            }
            catch (Exception ex) { Log.Crash(ex); reconnects = Math.Max(0, reconnects - 1); }
        }

        bool DefaultBroken()
        {
            if (defaultId == null || !devs.TryGetValue(defaultId, out var d) || d.Ep == null) return false;
            try { return d.Ep.GetMasterVolumeLevelScalar(out float _) < 0; }
            catch { return true; }
        }

        // start over with fresh audio objects; remembered settings live outside them
        void Reconnect()
        {
            try { if (en != null && nc != null) en.UnregisterEndpointNotificationCallback(nc); } catch { }
            foreach (var d in devs.Values) d.Close();
            foreach (var d in ins.Values) d.Close();
            devs.Clear();
            ins.Clear();
            lock (dirtyGate) { dirtyDevices = false; dirtySessions.Clear(); }
            policy = null;
            en = null;
            nc = null;
            Init();
        }

        void Post(Action a) { if (!disposed) try { q.Add(a); } catch { } }

        void ToUi(Action a) => ui.Post(_ => { try { a(); } catch (Exception ex) { Log.Crash(ex); } }, null);

        void Init()
        {
            en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
            SyncDevices(true);
            SyncInputs();
            defaultId = GetDefaultId();
            defaultInId = GetDefaultId(EDataFlow.Capture);
            nc = new NotifyClient(this);
            Marshal.ThrowExceptionForHR(en.RegisterEndpointNotificationCallback(nc));
            Publish();
        }

        // ------------------------------------------------------------ "what song is this?": loopback capture on this thread
        LoopbackCapture listen;
        Timer listenTimer;

        public void StartListen(LoopbackCapture c) => Post(() =>
        {
            StopListenNow();
            listen = c;
            if (c.Open(en)) listenTimer = new Timer(_ => Post(PumpListen), null, 20, 20);
            else listen = null;
        });

        public void StopListen(LoopbackCapture c) => Post(() => { if (listen == c) StopListenNow(); else c.Close(); });

        void PumpListen()
        {
            if (listen != null && !listen.Pump()) StopListenNow();
        }

        void StopListenNow()
        {
            try { listenTimer?.Dispose(); } catch { }
            listenTimer = null;
            listen?.Close();
            listen = null;
        }

        void Shutdown()
        {
            try { meterTimer?.Dispose(); meterTimer = null; } catch { }
            try { StopListenNow(); } catch { }
            try { if (en != null && nc != null) en.UnregisterEndpointNotificationCallback(nc); } catch { }
            foreach (var d in devs.Values) d.Close();
            foreach (var d in ins.Values) d.Close();
            devs.Clear();
            ins.Clear();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { q.CompleteAdding(); } catch { }
            try { thread.Join(1500); } catch { }
        }

        // ------------------------------------------------------------ commands from the UI
        public void SetDeviceVolume(string id, float v) => Post(() =>
        {
            var d = Any(id);
            if (d?.Ep == null) return;
            d.RampGen++;              // you moved it yourself: stop any ramp-up
            d.RampUntil = DateTime.MinValue;
            d.RampTimer?.Dispose();
            d.RampTimer = null;
            d.Ep.SetMasterVolumeLevelScalar(Clamp(v), ref Ctx);
        });
        public void SetDeviceMute(string id, bool m) => Post(() => { Any(id)?.Ep?.SetMute(m, ref Ctx); });
        public void EnforceCap(string id) => Post(() => { if (devs.TryGetValue(id, out var d)) ApplyCap(d); });
        public void PlayTest(string id) => ThreadPool.QueueUserWorkItem(_ => { try { TestSound.Play(id); } catch (Exception ex) { Log.Crash(ex); } });

        Dev Any(string id) => id == null ? null : devs.TryGetValue(id, out var d) ? d : ins.TryGetValue(id, out d) ? d : null;

        float CapOf(string id) => CapsOn && Caps.TryGetValue(id, out float c) && c < 0.995f ? c : 1f;

        // over the limit (from anywhere): bring it down to the limit
        bool ApplyCap(Dev d)
        {
            float cap = CapOf(d.Id);
            if (cap >= 1f || d.Ep == null) return false;
            d.Ep.GetMasterVolumeLevelScalar(out float v);
            if (v <= cap + 0.005f) return false;
            d.Ep.SetMasterVolumeLevelScalar(cap, ref Ctx);
            d.Ep.GetMute(out bool m);
            ToUi(() => sink.OnDeviceVolume(d.Id, cap, m, false));
            return true;
        }
        public void SetAppVolume(string devId, string key, float v) => Post(() => ForApp(devId, key, s => s.V.SetMasterVolume(Clamp(v), ref Ctx)));
        public void SetAppMute(string devId, string key, bool m) => Post(() => ForApp(devId, key, s => s.V.SetMute(m, ref Ctx)));
        public void SetDefault(string id) => Post(() =>
        {
            try { MakeDefault(id); }
            catch (Exception ex) { Log.Crash(ex); Publish(); }   // put the UI back to what Windows really has
        });
        public void Refresh() => Post(() => { outCache.Clear(); SyncDevices(false); foreach (var d in devs.Values) SyncSessions(d, false); Publish(); });

        static float Clamp(float v) => v < 0 ? 0 : v > 1 ? 1 : v;

        void ForApp(string devId, string key, Action<Sess> f)
        {
            if (!devs.TryGetValue(devId, out var d)) return;
            // a moved app that is still silent has its row on the new output and its sessions on the old one
            var on = d.Sessions.Values.Any(s => s.Info.Key == key) ? new[] { d } : devs.Values.ToArray();
            foreach (var o in on)
                foreach (var s in o.Sessions.Values)
                    if (s.Info.Key == key && s.V != null)
                        try { f(s); } catch (Exception ex) when (IsGone(ex)) { MarkSessions(o.Id); }
        }

        static bool IsGone(Exception ex) => ex is COMException || ex is InvalidComObjectException || ex is InvalidCastException;

        void MakeDefault(string id)
        {
            if (policy == null) policy = (IPolicyConfig)new PolicyConfigClientCo();
            expectDefault = id;
            expectUntil = DateTime.UtcNow.AddSeconds(4);
            int failed = 0;
            for (int r = 0; r < 3; r++)
            {
                int hr = policy.SetDefaultEndpoint(id, (ERole)r);
                if (hr < 0) failed = hr;
            }
            if (failed < 0)
            {
                expectDefault = null;
                Marshal.ThrowExceptionForHR(failed);   // the caller puts the UI back to what Windows really has
            }
        }

        string GetDefaultId(EDataFlow flow = EDataFlow.Render)
        {
            try
            {
                if (en.GetDefaultAudioEndpoint(flow, ERole.Console, out var d) != 0 || d == null) return null;
                d.GetId(out var id);
                return id;
            }
            catch { return null; }
        }

        // ------------------------------------------------------------ devices
        void SyncDevices(bool initial)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // a failed listing says nothing about the devices: keep them instead of treating them as unplugged
            if (en == null || en.EnumAudioEndpoints(EDataFlow.Render, DeviceState.Active, out var coll) != 0 || coll == null) return;
            {
                coll.GetCount(out int n);
                for (int i = 0; i < n; i++)
                {
                    if (coll.Item(i, out var md) != 0 || md == null) continue;
                    if (md.GetId(out var id) != 0 || id == null) continue;
                    seen.Add(id);
                    if (devs.TryGetValue(id, out var known)) { known.Order = i; continue; }
                    var d = new Dev(this, id, md);
                    try { d.Open(); }
                    catch (Exception ex) { Log.Crash(ex); d.Close(); continue; }
                    d.Order = i;
                    devs[id] = d;
                    SyncSessions(d, true);
                    if (!initial) Connected(d);
                }
                try { Marshal.ReleaseComObject(coll); } catch { }
            }
            var now = DateTime.UtcNow;
            foreach (var id in devs.Keys.Where(k => !seen.Contains(k)).ToList())
            {
                devs[id].Close();
                devs.Remove(id);
                // rule: when this device goes away while it's the output, switch to its chosen fallback
                bool wasDefault = string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase)
                    || (string.Equals(id, prevDefaultId, StringComparison.OrdinalIgnoreCase) && now - prevChangedAt < TimeSpan.FromSeconds(6));
                if (!initial && RulesOn && wasDefault && Fallback.TryGetValue(id, out var fb) && fb != null && seen.Contains(fb))
                    try { MakeDefault(fb); } catch (Exception ex) { Log.Crash(ex); }
            }
        }

        void SyncInputs()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (en == null || en.EnumAudioEndpoints(EDataFlow.Capture, DeviceState.Active, out var coll) != 0 || coll == null) return;
            {
                coll.GetCount(out int n);
                for (int i = 0; i < n; i++)
                {
                    if (coll.Item(i, out var md) != 0 || md == null) continue;
                    if (md.GetId(out var id) != 0 || id == null) continue;
                    seen.Add(id);
                    if (ins.ContainsKey(id)) continue;
                    var d = new Dev(this, id, md);
                    try { d.Open(false); }
                    catch (Exception ex) { Log.Crash(ex); d.Close(); continue; }
                    ins[id] = d;
                }
                try { Marshal.ReleaseComObject(coll); } catch { }
            }
            foreach (var id in ins.Keys.Where(k => !seen.Contains(k)).ToList())
            {
                ins[id].Close();
                ins.Remove(id);
            }
        }

        // a device just showed up: give it back its remembered volume once Bluetooth has settled
        void Connected(Dev d)
        {
            d.ConnectedAt = DateTime.UtcNow;
            // rule: this device becomes the output as soon as it connects
            if (RulesOn && AutoDefault.ContainsKey(d.Id) && !string.Equals(d.Id, defaultId, StringComparison.OrdinalIgnoreCase))
                try { MakeDefault(d.Id); } catch (Exception ex) { Log.Crash(ex); }
            if (!DeviceMemoryOn || !DeviceMemory.TryGetValue(d.Id, out float v0)) { ApplyCap(d); return; }
            float v = Math.Min(v0, CapOf(d.Id));
            d.RestoreTimer = new Timer(_ => Post(() =>
            {
                if (!devs.TryGetValue(d.Id, out var cur) || cur != d || d.Ep == null) return;
                d.RestoreVal = v;
                d.RestoreUntil = DateTime.UtcNow.AddSeconds(4);
                d.Restores = 0;
                if (DateTime.UtcNow < d.RampUntil) { d.RampTarget = v; return; }   // the ramp-up will land on it
                d.Ep.SetMasterVolumeLevelScalar(v, ref Ctx);
                d.Ep.GetMute(out bool m);
                ToUi(() => sink.OnDeviceVolume(d.Id, v, m, false));
            }), null, 1200, Timeout.Infinite);
        }

        void OnDeviceVolume(string id, float v, bool m, Guid ctx)
        {
            if (ctx == Ctx) return;   // our own change: the UI already shows it
            if (ins.ContainsKey(id)) { ToUi(() => sink.OnDeviceVolume(id, v, m, false)); return; }
            if (!devs.TryGetValue(id, out var d)) return;
            var now = DateTime.UtcNow;
            if (now < d.RampUntil) { d.Ep.SetMasterVolumeLevelScalar(d.RampNow, ref Ctx); return; }   // mid ramp-up: keep ramping
            if (ApplyCap(d)) return;
            if (now < d.RestoreUntil && d.Restores < 3 && Math.Abs(v - d.RestoreVal) > 0.005f && DeviceMemoryOn)
            {
                // the headset pushed its own level right after connecting: put ours back
                d.Restores++;
                d.Ep.SetMasterVolumeLevelScalar(d.RestoreVal, ref Ctx);
                return;
            }
            bool settled = now > d.RestoreUntil && (d.ConnectedAt == DateTime.MinValue || now > d.ConnectedAt.AddSeconds(5));
            ToUi(() => sink.OnDeviceVolume(id, v, m, DeviceMemoryOn && settled));
        }

        void OnDefaultChanged(string newId)
        {
            if (newId != null && !devs.ContainsKey(newId)) SyncDevices(false);
            if (string.Equals(newId, defaultId, StringComparison.OrdinalIgnoreCase)) return;
            var now = DateTime.UtcNow;
            bool ours = newId != null && string.Equals(newId, expectDefault, StringComparison.OrdinalIgnoreCase) && now < expectUntil;
            if (!ours && BlockSteal && newId != null && defaultId != null && devs.ContainsKey(defaultId)
                && NoSteal.ContainsKey(newId) && JustConnected(newId, now))
            {
                MakeDefault(defaultId);   // it tried to take over as it connected: switch straight back
                return;
            }
            prevDefaultId = defaultId;
            prevChangedAt = now;
            defaultId = newId;
            if (RampOn && newId != null && devs.TryGetValue(newId, out var nd) && (nd.FormFactor == 3 || nd.FormFactor == 5)) StartRamp(nd);
            Publish();
        }

        void OnDefaultInputChanged(string id)
        {
            if (id != null && !ins.ContainsKey(id)) SyncInputs();
            if (string.Equals(id, defaultInId, StringComparison.OrdinalIgnoreCase)) return;
            defaultInId = id;
            Publish();
        }

        // switching to headphones: start at a quarter and ease up to the real level over ~1.2 s
        void StartRamp(Dev d)
        {
            if (d.Ep == null) return;
            d.Ep.GetMasterVolumeLevelScalar(out float cur);
            // already mid ramp: cur is only a step on the way, the real level is the old target
            float target = DeviceMemoryOn && DeviceMemory.TryGetValue(d.Id, out float mem) ? mem
                : DateTime.UtcNow < d.RampUntil ? d.RampTarget : cur;
            target = Math.Min(target, CapOf(d.Id));
            if (target < 0.04f) return;
            int gen = ++d.RampGen;
            d.RampTarget = target;
            d.RampStart = DateTime.UtcNow;
            d.RampUntil = d.RampStart.AddMilliseconds(1600);
            d.RampNow = target * 0.25f;
            d.Ep.SetMasterVolumeLevelScalar(d.RampNow, ref Ctx);
            d.RampTimer?.Dispose();
            d.RampTimer = new Timer(_ => Post(() => RampStep(d, gen)), null, 60, 60);
        }

        void RampStep(Dev d, int gen)
        {
            if (gen != d.RampGen) return;   // a leftover tick from an older ramp: never touch the current one
            if (d.Ep == null || !devs.ContainsKey(d.Id)) { d.RampTimer?.Dispose(); d.RampTimer = null; return; }
            double t = Math.Min(1, (DateTime.UtcNow - d.RampStart).TotalMilliseconds / 1200.0);
            double e = 1 - Math.Pow(1 - t, 2);
            d.RampNow = (float)(d.RampTarget * (0.25 + 0.75 * e));
            d.Ep.SetMasterVolumeLevelScalar(d.RampNow, ref Ctx);
            d.Ep.GetMute(out bool m);
            float v = d.RampNow;
            ToUi(() => sink.OnDeviceVolume(d.Id, v, m, false));
            if (t >= 1)
            {
                d.RampTimer?.Dispose();
                d.RampTimer = null;
                d.RampUntil = DateTime.MinValue;
            }
        }

        bool JustConnected(string id, DateTime now)
        {
            if (connectTimes.TryGetValue(id, out var t) && now - t < TimeSpan.FromSeconds(10)) return true;
            return devs.TryGetValue(id, out var d) && d.ConnectedAt != DateTime.MinValue && now - d.ConnectedAt < TimeSpan.FromSeconds(10);
        }

        // ------------------------------------------------------------ sessions
        void SyncSessions(Dev d, bool initial)
        {
            if (d.Sm == null) return;
            if (d.Sm.GetSessionEnumerator(out var e) != 0 || e == null) return;
            var seen = new HashSet<string>();
            e.GetCount(out int n);
            for (int i = 0; i < n; i++)
            {
                try
                {
                    if (e.GetSession(i, out var ctl) != 0 || ctl == null) continue;
                    var c2 = ctl as IAudioSessionControl2;
                    if (c2 == null) continue;
                    c2.GetState(out var st);
                    if (st == SessionState.Expired) continue;
                    if (c2.GetSessionInstanceIdentifier(out var iid) != 0 || iid == null) continue;
                    c2.GetProcessId(out int pid);
                    bool system = c2.IsSystemSoundsSession() == 0;
                    if (!system && pid != 0 && !Native.ProcessAlive(pid)) continue;
                    if (pid == MyPid) continue;   // Echoa's own test sound
                    seen.Add(iid);
                    if (d.Sessions.ContainsKey(iid)) continue;

                    var s = new Sess { Iid = iid, C = c2, V = ctl as ISimpleAudioVolume, Pid = pid, Created = DateTime.UtcNow };
                    if (s.V == null) continue;
                    s.Info = Resolve(pid, c2, system);
                    s.Ev = new SessEvents(this, d.Id, iid);
                    try { c2.RegisterAudioSessionNotification(s.Ev); } catch { s.Ev = null; }
                    d.Sessions[iid] = s;

                    if (!initial && AppMemoryOn && !system && AppMemory.TryGetValue(s.Info.Exe, out float v))
                    {
                        s.RestoreVal = v;
                        s.RestoreUntil = DateTime.UtcNow.AddSeconds(3);
                        s.V.SetMasterVolume(v, ref Ctx);
                    }
                }
                catch (Exception ex) when (IsGone(ex)) { }
            }
            try { Marshal.ReleaseComObject(e); } catch { }
            foreach (var iid in d.Sessions.Keys.Where(k => !seen.Contains(k)).ToList())
            {
                d.Sessions[iid].Close();
                d.Sessions.Remove(iid);
            }
        }

        void OnAppVolume(string devId, string iid, float v, bool m, Guid ctx)
        {
            if (ctx == Ctx) return;
            if (!devs.TryGetValue(devId, out var d) || !d.Sessions.TryGetValue(iid, out var s)) return;
            if (DateTime.UtcNow < s.RestoreUntil && !s.Reapplied && Math.Abs(v - s.RestoreVal) > 0.005f)
            {
                // the app reset its own volume while starting up: apply the remembered one again, once
                s.Reapplied = true;
                s.V.SetMasterVolume(s.RestoreVal, ref Ctx);
                return;
            }
            string key = s.Info.Key;
            ToUi(() => sink.OnAppVolume(devId, key, v, m));
        }

        AppInfo Resolve(int pid, IAudioSessionControl2 c, bool system)
        {
            if (system)
            {
                if (!apps.TryGetValue("system", out var sys)) apps["system"] = sys = new AppInfo { Key = "system", Exe = "system", Name = "System sounds", System = true };
                return sys;
            }
            string path = Native.ProcessPath(pid), key, exe;
            if (path != null) { key = path.ToLowerInvariant(); exe = Path.GetFileName(path).ToLowerInvariant(); }
            else
            {
                string pn = null;
                try { pn = Process.GetProcessById(pid).ProcessName; } catch { }
                exe = ((pn ?? ("pid " + pid)) + ".exe").ToLowerInvariant();
                key = "exe:" + exe;
            }
            if (apps.TryGetValue(key, out var info)) return info;
            info = new AppInfo { Key = key, Exe = exe, ExePath = path };
            // the name a sound session gives itself is often the title of what it plays, so it is not asked
            string fd = null, pr = null;
            if (path != null) try { var v = FileVersionInfo.GetVersionInfo(path); fd = v.FileDescription; pr = v.ProductName; } catch { }
            info.Name = AppNames.Pick(path ?? exe, fd, pr);
            if (path != null) info.Icon = Icons.FromExe(path, IconPx);
            apps[key] = info;
            return info;
        }

        // ------------------------------------------------------------ live levels of the current output's apps, only while the flyout is open
        public Action<Dictionary<string, float>> Levels;   // on the UI thread: app key -> peak 0..1
        Timer meterTimer;
        int meterBusy, meterQuiet;

        public void SetMeter(bool on) => Post(() =>
        {
            if (on == (meterTimer != null)) return;
            try { meterTimer?.Dispose(); } catch { }
            meterTimer = null;
            meterQuiet = 0;
            Interlocked.Exchange(ref meterBusy, 0);
            // one reading waits at a time, so a slow moment never piles them up
            if (on) meterTimer = new Timer(_ => { if (Interlocked.Exchange(ref meterBusy, 1) == 0) Post(ReadLevels); }, null, 0, 33);
        });

        void ReadLevels()
        {
            try
            {
                if (meterTimer == null || Levels == null) return;
                var all = new Dictionary<string, float>();
                float most = 0;
                if (defaultId != null && devs.TryGetValue(defaultId, out var d))
                    foreach (var s in d.Sessions.Values)
                        try
                        {
                            if (s.M == null && !s.NoMeter) { s.M = s.C as IAudioMeterInformation; s.NoMeter = s.M == null; }
                            if (s.M == null || s.M.GetPeakValue(out float p) < 0) continue;
                            if (p > most) most = p;
                            if (!all.TryGetValue(s.Info.Key, out float was) || p > was) all[s.Info.Key] = p;
                        }
                        catch (Exception ex) when (IsGone(ex)) { s.M = null; s.NoMeter = true; }
                // in silence the bars get a moment to fall, then nothing is sent until there is sound again
                meterQuiet = most > 0.0005f ? 0 : Math.Min(meterQuiet + 1, 1000);
                if (meterQuiet > 30) return;
                var tell = Levels;
                ToUi(() => tell(all));
            }
            finally { Interlocked.Exchange(ref meterBusy, 0); }
        }

        // ------------------------------------------------------------ publishing
        internal void MarkDevices() { lock (dirtyGate) { dirtyDevices = true; Arm(); } }
        internal void MarkSessions(string devId) { lock (dirtyGate) { dirtySessions.Add(devId); Arm(); } }

        void Arm()
        {
            if (dirtyTimer == null) dirtyTimer = new Timer(_ => Post(Flush), null, Timeout.Infinite, Timeout.Infinite);
            dirtyTimer.Change(120, Timeout.Infinite);
        }

        void Flush()
        {
            bool devices;
            string[] sess;
            lock (dirtyGate)
            {
                devices = dirtyDevices; dirtyDevices = false;
                sess = dirtySessions.ToArray(); dirtySessions.Clear();
            }
            if (devices)
            {
                outCache.Clear();
                SyncDevices(false);
                SyncInputs();
                var def = GetDefaultId();
                if (!string.Equals(def, defaultId, StringComparison.OrdinalIgnoreCase)) { OnDefaultChanged(def); }
                defaultInId = GetDefaultId(EDataFlow.Capture);
            }
            foreach (var id in sess) if (devs.TryGetValue(id, out var d)) SyncSessions(d, false);
            Publish();
        }

        void Publish()
        {
            SettleRoutes();
            var snap = new Snapshot { DefaultId = defaultId };
            foreach (var d in devs.Values.OrderBy(x => x.Order))
            {
                var ds = new DevSnap { Id = d.Id, Name = d.Name, Sub = d.Sub, Desc = d.Desc, Iface = d.Iface, FormFactor = d.FormFactor, Bluetooth = d.Bluetooth };
                ReadVolume(d, ds);
                foreach (var g in d.Sessions.Values.GroupBy(s => s.Info.Key))
                {
                    AppSnap a = null;
                    foreach (var s in g)
                    {
                        float v = 0; bool m = false; SessionState st = SessionState.Inactive;
                        try { s.V.GetMasterVolume(out v); s.V.GetMute(out m); s.C.GetState(out st); }
                        catch { continue; }
                        if (st == SessionState.Expired) continue;
                        if (a == null) a = new AppSnap { Key = s.Info.Key, Exe = s.Info.Exe, ExePath = s.Info.ExePath, Name = s.Info.Name, Icon = s.Info.Icon, System = s.Info.System, Vol = v, Muted = m };
                        if (s.Pid > 0 && !a.Pids.Contains(s.Pid)) a.Pids.Add(s.Pid);
                        if (st == SessionState.Active && !a.Active) { a.Active = true; a.Vol = v; a.Muted = m; }
                    }
                    if (a != null)
                    {
                        if (Out.Supported && !a.System)
                            foreach (var pid in a.Pids) { string o = OutputOf(pid); if (o.Length > 0) { a.OutputId = o; break; } }
                        ds.Apps.Add(a);
                    }
                }
                snap.Devices.Add(ds);
            }
            AppRows.OneEach(snap, k => routes.TryGetValue(k, out var r) && r.Heading ? r.To ?? defaultId : null);
            foreach (var d in snap.Devices)
            {
                d.Apps.Sort((x, y) => x.System != y.System ? (x.System ? 1 : -1) : string.Compare(x.Name, y.Name, StringComparison.CurrentCultureIgnoreCase));
                foreach (var a in d.Apps) if (routes.TryGetValue(a.Key, out var r)) a.Note = r.Note;
            }
            snap.DefaultInputId = defaultInId;
            foreach (var d in ins.Values)
            {
                var ds = new DevSnap { Id = d.Id, Name = d.Name, Sub = d.Sub, Desc = d.Desc, Iface = d.Iface, FormFactor = d.FormFactor, Bluetooth = d.Bluetooth, Input = true };
                ReadVolume(d, ds);
                snap.Inputs.Add(ds);
            }
            snap.Inputs.Sort((x, y) => string.Compare(x.Name, y.Name, StringComparison.CurrentCultureIgnoreCase));
            ToUi(() => sink.OnSnapshot(snap));
        }

        string OutputOf(int pid)
        {
            if (outCache.TryGetValue(pid, out var o)) return o;
            o = Out.Current(pid) ?? "";
            outCache[pid] = o;
            return o;
        }

        // ------------------------------------------------------------ moving an app
        // Taking an app's output away does not move the sound it has open, naming one does. So "follow the current output" names
        // that output first and takes the name away once the sound has arrived. A browser starts new processes and sessions
        // seconds later, so the move is looked after for a while; what the rows show is only what Windows answers.
        class Route
        {
            public string Key, To;          // To: null = follow the current output
            public bool Heading = true;     // the row stands on the new output already
            public bool Played;             // it was playing when it was moved, so silence afterwards means something
            public int Step;
            public bool Cleared;
            public string Note;
            public Timer Timer;
        }
        readonly Dictionary<string, Route> routes = new Dictionary<string, Route>();
        static readonly int[] RouteSteps = { 300, 700, 1200, 2000, 4000 };      // ms between the looks; the third one is past 2 s
        public const string RestartNote = "Restart the app to hear it here", SonarNote = "Sonar keeps it here";

        // null = back to the current output; shown at once
        public void SetAppOutput(string appKey, string deviceId) => Post(() =>
        {
            if (!devs.Values.Any(d => d.Sessions.Values.Any(s => s.Info.Key == appKey))) return;
            if (routes.TryGetValue(appKey, out var old)) old.Timer?.Dispose();
            var r = new Route { Key = appKey, To = deviceId, Played = PlayingOn(appKey, null) };
            string first = deviceId ?? defaultId;
            var pids = PidsOf(appKey);
            if (!Out.Move(pids, first)) { routes.Remove(appKey); Publish(); return; }
            foreach (var pid in pids) outCache[pid] = deviceId ?? "";
            routes[appKey] = r;
            r.Timer = new Timer(_ => Post(() => RouteStep(r)), null, RouteSteps[0], Timeout.Infinite);
            Publish();
        });

        void RouteStep(Route r)
        {
            if (!routes.TryGetValue(r.Key, out var now) || now != r) return;
            string to = r.To ?? defaultId;
            var pids = PidsOf(r.Key);
            bool here = PlayingOn(r.Key, to), end = r.Step >= RouteSteps.Length - 1;
            if (r.To == null && !r.Cleared && (here || !r.Played || end)) r.Cleared = r.Step > 0 && Out.Move(pids, null);
            else
            {
                string want = r.To == null && r.Cleared ? null : to;
                var off = pids.Where(p => !string.Equals(Out.Current(p), want, StringComparison.OrdinalIgnoreCase)).ToList();
                if (off.Count > 0) Out.Move(off, want);
            }
            foreach (var p in pids) outCache[p] = r.To == null ? "" : Out.Current(p) ?? "";
            if (here || r.Step >= 2) r.Heading = false;
            if (here) r.Note = null;
            else if (r.Played && r.Step >= 2)
            {
                // Sonar sends apps to its own outputs by itself; that is not argued with, only said
                bool sonar = devs.Values.Any(d => d.Id != to && (d.Desc + d.Iface).IndexOf("Sonar", StringComparison.OrdinalIgnoreCase) >= 0 && PlayingOn(r.Key, d.Id));
                r.Note = sonar ? SonarNote : RestartNote;
                if (!sonar) r.Heading = true;       // the hint belongs on the output it was moved to
            }
            r.Step++;
            if (r.Step < RouteSteps.Length) r.Timer.Change(RouteSteps[r.Step], Timeout.Infinite);
            else { r.Timer.Dispose(); r.Timer = null; if (r.Note == null) routes.Remove(r.Key); }
            Publish();
        }

        // a note goes as soon as the app is heard where it belongs, or is gone
        void SettleRoutes()
        {
            foreach (var r in routes.Values.ToList())
            {
                if (r.Note == null) continue;
                bool gone = !devs.Values.Any(d => d.Sessions.Values.Any(s => s.Info.Key == r.Key));
                if (!gone && !PlayingOn(r.Key, r.To ?? defaultId)) continue;
                r.Note = null; r.Heading = false;
                if (r.Timer == null) routes.Remove(r.Key);
            }
        }

        bool PlayingOn(string key, string devId)
        {
            foreach (var d in devs.Values)
                if (devId == null || string.Equals(d.Id, devId, StringComparison.OrdinalIgnoreCase))
                    foreach (var s in d.Sessions.Values)
                        if (s.Info.Key == key) try { if (s.C.GetState(out var st) >= 0 && st == SessionState.Active) return true; } catch (Exception ex) when (IsGone(ex)) { }
            return false;
        }

        // the processes that have sound, and every other one of the same program
        List<int> PidsOf(string key)
        {
            var pids = new List<int>();
            foreach (var d in devs.Values)
                foreach (var s in d.Sessions.Values)
                    if (s.Info.Key == key && s.Pid > 0 && !pids.Contains(s.Pid) && Native.ProcessAlive(s.Pid)) pids.Add(s.Pid);
            if (key.StartsWith("exe:")) return pids;
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(key)))
                using (p)
                    if (!pids.Contains(p.Id) && string.Equals(Native.ProcessPath(p.Id), key, StringComparison.OrdinalIgnoreCase)) pids.Add(p.Id);
            return pids;
        }

        // a failed read leaves VolKnown false, so a made-up 0 is never shown or remembered
        static void ReadVolume(Dev d, DevSnap ds)
        {
            try
            {
                ds.VolKnown = d.Ep.GetMasterVolumeLevelScalar(out float v) >= 0;
                if (ds.VolKnown) ds.Vol = v;
                if (d.Ep.GetMute(out bool m) >= 0) ds.Muted = m;
            }
            catch { ds.VolKnown = false; }
        }

        // ------------------------------------------------------------ live objects
        class AppInfo
        {
            public string Key, Exe, ExePath, Name;
            public Bitmap Icon;
            public bool System;
        }

        class Sess
        {
            public string Iid;
            public IAudioSessionControl2 C;
            public ISimpleAudioVolume V;
            public IAudioMeterInformation M;
            public bool NoMeter;
            public SessEvents Ev;
            public int Pid;
            public AppInfo Info;
            public DateTime Created, RestoreUntil;
            public float RestoreVal;
            public bool Reapplied;

            public void Close()
            {
                try { if (Ev != null) C.UnregisterAudioSessionNotification(Ev); } catch { }
                Ev = null; M = null; NoMeter = true;
            }
        }

        class Dev
        {
            readonly Engine e;
            public readonly string Id;
            IMMDevice md;
            public IAudioEndpointVolume Ep;
            public IAudioSessionManager2 Sm;
            EpCallback cb;
            SessNotify sn;
            public string Name = "", Sub = "", Desc, Iface;
            public int Order;            // its place in Windows' own list
            public int FormFactor = 10;
            public bool Bluetooth;
            public readonly Dictionary<string, Sess> Sessions = new Dictionary<string, Sess>();
            public DateTime ConnectedAt = DateTime.MinValue, RestoreUntil = DateTime.MinValue;
            public float RestoreVal;
            public int Restores;
            public Timer RestoreTimer, RampTimer;
            public int RampGen;
            public DateTime RampStart, RampUntil = DateTime.MinValue;
            public float RampTarget, RampNow;

            public Dev(Engine e, string id, IMMDevice md) { this.e = e; Id = id; this.md = md; }

            public void Open(bool sessions = true)
            {
                ReadProps();
                var iid = Iids.EndpointVolume;
                Marshal.ThrowExceptionForHR(md.Activate(ref iid, Iids.CLSCTX_ALL, IntPtr.Zero, out object o));
                Ep = (IAudioEndpointVolume)o;
                cb = new EpCallback(e, Id);
                Ep.RegisterControlChangeNotify(cb);
                var sid = Iids.SessionManager2;
                if (sessions && md.Activate(ref sid, Iids.CLSCTX_ALL, IntPtr.Zero, out object so) == 0 && so != null)
                {
                    Sm = (IAudioSessionManager2)so;
                    sn = new SessNotify(e, Id);
                    Sm.RegisterSessionNotification(sn);
                }
            }

            public void ReadProps()
            {
                if (md.OpenPropertyStore(0, out var ps) != 0 || ps == null) return;
                try
                {
                    string friendly = Str(ps, Keys.FriendlyName), desc = Str(ps, Keys.DeviceDesc), iface = Str(ps, Keys.InterfaceName);
                    Names.Split(friendly, desc, iface, out Name, out Sub);
                    Desc = desc; Iface = iface;
                    int ff = Int(ps, Keys.FormFactor);
                    if (ff >= 0) FormFactor = ff;
                    string parent = (Str(ps, Keys.ParentId) ?? "") + " " + (Str(ps, Keys.EnumeratorName) ?? "");
                    Bluetooth = parent.IndexOf("BTH", StringComparison.OrdinalIgnoreCase) >= 0
                        || (friendly ?? "").IndexOf("Hands-Free", StringComparison.OrdinalIgnoreCase) >= 0
                        || (iface ?? "").IndexOf("Bluetooth", StringComparison.OrdinalIgnoreCase) >= 0;   // LE Audio: "AMD Bluetooth Render Audio Device"
                }
                finally { try { Marshal.ReleaseComObject(ps); } catch { } }
            }

            static string Str(IPropertyStore ps, PropertyKey k)
            {
                try
                {
                    if (ps.GetValue(ref k, out var pv) != 0) return null;
                    string s = pv.AsString();
                    Ole.PropVariantClear(ref pv);
                    return s;
                }
                catch { return null; }
            }

            static int Int(IPropertyStore ps, PropertyKey k)
            {
                try
                {
                    if (ps.GetValue(ref k, out var pv) != 0) return -1;
                    int v = pv.AsInt();
                    Ole.PropVariantClear(ref pv);
                    return v;
                }
                catch { return -1; }
            }

            public void Close()
            {
                try { RestoreTimer?.Dispose(); RampTimer?.Dispose(); } catch { }
                foreach (var s in Sessions.Values) s.Close();
                Sessions.Clear();
                try { if (Sm != null && sn != null) Sm.UnregisterSessionNotification(sn); } catch { }
                try { if (Ep != null && cb != null) Ep.UnregisterControlChangeNotify(cb); } catch { }
                Sm = null; Ep = null; md = null;
            }
        }

        internal void PropsChanged(string id) => Post(() => { var d = Any(id); if (d != null) { d.ReadProps(); Publish(); } });
        internal void NoteConnected(string id) { if (id != null) connectTimes[id] = DateTime.UtcNow; }
        internal void DefaultChanged(string id) => Post(() => OnDefaultChanged(id));
        internal void DefaultInputChanged(string id) => Post(() => OnDefaultInputChanged(id));
        internal void DeviceVolumeEvent(string id, float v, bool m, Guid ctx) => Post(() => OnDeviceVolume(id, v, m, ctx));
        internal void AppVolumeEvent(string dev, string iid, float v, bool m, Guid ctx) => Post(() => OnAppVolume(dev, iid, v, m, ctx));
    }

    // ---------------------------------------------------------------- callbacks
    // Windows calls these on its own threads: copy values and queue work on the engine thread, nothing else.
    // Public so the CLR can hand them to COM.
    [ComVisible(true)]
    public sealed class NotifyClient : IMMNotificationClient
    {
        readonly Engine e;
        internal NotifyClient(Engine e) { this.e = e; }
        public void OnDeviceStateChanged(string id, int state)
        {
            try { if (state == DeviceState.Active) e.NoteConnected(id); e.MarkDevices(); } catch { }
        }
        public void OnDeviceAdded(string id) { try { e.NoteConnected(id); e.MarkDevices(); } catch { } }
        public void OnDeviceRemoved(string id) { try { e.MarkDevices(); } catch { } }
        public void OnDefaultDeviceChanged(EDataFlow flow, ERole role, string id)
        {
            if (role != ERole.Console) return;
            try { if (flow == EDataFlow.Render) e.DefaultChanged(id); else if (flow == EDataFlow.Capture) e.DefaultInputChanged(id); } catch { }
        }
        public void OnPropertyValueChanged(string id, PropertyKey key)
        {
            try { if (id != null && (key.Is(Echoa.CoreAudio.Keys.FriendlyName) || key.Is(Echoa.CoreAudio.Keys.DeviceDesc))) e.PropsChanged(id); } catch { }
        }
    }

    [ComVisible(true)]
    public sealed class EpCallback : IAudioEndpointVolumeCallback
    {
        readonly Engine e; readonly string id;
        internal EpCallback(Engine e, string id) { this.e = e; this.id = id; }
        public int OnNotify(IntPtr data)
        {
            try
            {
                // AUDIO_VOLUME_NOTIFICATION_DATA: GUID ctx; BOOL muted; float master; ...
                var ctx = (Guid)Marshal.PtrToStructure(data, typeof(Guid));
                bool m = Marshal.ReadInt32(data, 16) != 0;
                float v = BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(data, 20)), 0);
                e.DeviceVolumeEvent(id, v, m, ctx);
            }
            catch { }
            return 0;
        }
    }

    [ComVisible(true)]
    public sealed class SessNotify : IAudioSessionNotification
    {
        readonly Engine e; readonly string id;
        internal SessNotify(Engine e, string id) { this.e = e; this.id = id; }
        public int OnSessionCreated(IAudioSessionControl s) { try { e.MarkSessions(id); } catch { } return 0; }
    }

    [ComVisible(true)]
    public sealed class SessEvents : IAudioSessionEvents
    {
        readonly Engine e; readonly string dev, iid;
        internal SessEvents(Engine e, string dev, string iid) { this.e = e; this.dev = dev; this.iid = iid; }
        public int OnDisplayNameChanged(string name, ref Guid ctx) => 0;
        public int OnIconPathChanged(string path, ref Guid ctx) => 0;
        public int OnSimpleVolumeChanged(float level, bool mute, ref Guid ctx)
        {
            try { e.AppVolumeEvent(dev, iid, level, mute, ctx); } catch { }
            return 0;
        }
        public int OnChannelVolumeChanged(int count, IntPtr volumes, int changed, ref Guid ctx) => 0;
        public int OnGroupingParamChanged(ref Guid g, ref Guid ctx) => 0;
        public int OnStateChanged(SessionState state) { try { e.MarkSessions(dev); } catch { } return 0; }
        public int OnSessionDisconnected(int reason) { try { e.MarkSessions(dev); } catch { } return 0; }
    }
}
