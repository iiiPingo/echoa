using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Echoa
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            using (var mutex = new Mutex(true, "Echoa.SingleInstance.v1", out bool created))
            {
                bool exit = args.Contains("--exit");
                if (!created)
                {
                    Native.PostMessage((IntPtr)0xffff, exit ? Native.WM_EXITECHOA : Native.WM_SHOWSIP, IntPtr.Zero, IntPtr.Zero);
                    return;
                }
                if (exit) return;   // asked to close, but Echoa wasn't running
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                FocusRing.Install();
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (o, e) => Log.Crash(e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (o, e) => Log.Crash(e.ExceptionObject as Exception);
                TaskScheduler.UnobservedTaskException += (o, e) => { Log.Crash(e.Exception); e.SetObserved(); };
                // audio events arrive on background threads and are posted through this context,
                // so it has to exist before anything is created
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                App app;
                try { app = new App(); }
                catch (Exception ex)
                {
                    Log.Crash(ex);
                    MessageBox.Show("Echoa couldn't start:\n\n" + ex.Message + "\n\nDetails are in " + Log.Path, "Echoa", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                Application.Run(app);
                GC.KeepAlive(mutex);
            }
        }
    }

    static class Log
    {
#pragma warning disable CS0649   // set only by the tests
        internal static string DirOverride;   // the tests log to a temp folder, never to the real crash.log
#pragma warning restore CS0649
        public static string Path => System.IO.Path.Combine(DirOverride ?? Settings.Dir, "crash.log");
        static readonly object gate = new object();
        public static void Safe(Action a) { try { a(); } catch (Exception ex) { Crash(ex); } }
        public static void Note(string message) { if (!string.IsNullOrEmpty(message)) Crash(new Exception(message)); }
        public static void Crash(Exception ex)
        {
            if (ex == null) return;
            try
            {
                lock (gate)
                {
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
                    var fi = new FileInfo(Path);
                    if (fi.Exists && fi.Length > 1024 * 1024) File.Delete(Path);   // never let it grow forever
                    File.AppendAllText(Path, "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + ex + "\r\n\r\n");
                }
            }
            catch { }
        }
    }

    class App : ApplicationContext, IAudioSink, IPanelHost, IMainHost
    {
        public Settings S { get; }
        public Snapshot Snap { get; private set; } = new Snapshot();
        public NowPlaying Media { get; private set; }
        public Icon AppIcon { get; }

        readonly SynchronizationContext ui;
        readonly AppIcons appIcons;
        readonly Engine engine;
        readonly TrayIcon tray;
        readonly EchoaPanel panel;
        readonly Media media;
        readonly System.Windows.Forms.Timer saveTimer, mediaTimer, micTimer, shazamMsgTimer;
        MicMeter micMeter;
        DateTime micTestUntil;
        readonly ContextMenuStrip menu;
        MainWindow main;
        int trayPct = -1, trayPx;
        bool trayMuted, trayEmpty;
        string trayTip;
        bool firstSnapshot = true;

        public App()
        {
            ui = SynchronizationContext.Current;
            appIcons = new AppIcons(ui);
            S = Settings.Load();
            if (S.FirstRun) Settings.StartWithWindows = true;
            Theme.SetMode(Theme.ParseMode(S.Theme));
            if (Theme.TryHex(S.Accent, out var accent)) Theme.SetAccent(accent);
            S.ToGlass();
            Motion.SetSmoothUi(S.SmoothUi);
            Theme.Zoom = S.Zoom / 100f;
            try { AppIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { AppIcon = SystemIcons.Application; }

            panel = new EchoaPanel(this);
            panel.VisibleChanged += (o, e) => Safe(PanelVisibility);
            menu = Menus.Make(MenuFont(Dpi.OfSystem));
            menu.Closed += (o, e) => ReleasePanel();

            engine = new Engine(this, ui) { IconPx = panel.IconPx };
            PushSettings();

            saveTimer = new System.Windows.Forms.Timer { Interval = 800 };
            saveTimer.Tick += (o, e) => { saveTimer.Stop(); S.Save(); };

            // "Now playing" is only asked for while the flyout is open
            media = new Media(ui, np => { Media = np; panel.ModelChanged(); }, panel.ArtPx);
            mediaTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            mediaTimer.Tick += (o, e) => media.Refresh();
            micTimer = new System.Windows.Forms.Timer { Interval = 33 };
            micTimer.Tick += (o, e) => Safe(MicTimerTick);
            shazamMsgTimer = new System.Windows.Forms.Timer { Interval = 10000 };
            shazamMsgTimer.Tick += (o, e) => Safe(() =>
            {
                shazamMsgTimer.Stop();
                if (ShazamPhase == ShazamPhase.Message) { ShazamPhase = ShazamPhase.Idle; panel.ModelChanged(); }
                else panel.FoldSongCard();
            });

            tray = new TrayIcon { WheelEnabled = S.ScrollTray };
            tray.Activated += kb => Safe(() => ToggleFlyout(kb));
            tray.MenuRequested += pt => Safe(() => ShowTrayMenu(pt));
            tray.Wheel += n => Safe(() => TrayWheel(n));
            tray.MiddleClick += () => Safe(() =>
            {
                var d = Default;
                if (!S.MiddleMute || d == null) return;
                DeviceMute(d.Id, !d.Muted);
                panel.ValuesChanged();
            });
            tray.OtherMessage = m =>
            {
                if (m.Msg == 0x7E /* WM_DISPLAYCHANGE */ || m.Msg == Dpi.WM_DPICHANGED) Safe(() => UpdateTray());
                if (StageHub.MeansAfresh(m)) Safe(StageHub.AfreshAll);
                if (m.Msg == SongKey.WM_HOTKEY && (int)m.WParam == SongKey.Id) Safe(SongKeyPressed);
                else if (m.Msg == Native.WM_SHOWSIP) Safe(() => OpenMain(null, null));
                else if (Native.WM_MBTHEME != 0 && m.Msg == Native.WM_MBTHEME) Safe(TakeOutsideTheme);
                else if (m.Msg == Native.WM_EXITECHOA)
                {
                    // close cleanly after this message is handled, not inside it
                    var t = new System.Windows.Forms.Timer { Interval = 10 };
                    t.Tick += (o, e) => { t.Stop(); t.Dispose(); Safe(Exit); };
                    t.Start();
                }
            };
            UpdateTray(true);
            tray.Show();
            if (S.SongKey.Length > 0 && !SongKey.Register(tray.Handle, S.SongKey)) Log.Crash(new InvalidOperationException("song shortcut " + S.SongKey + " is taken by another program"));
            TrayPromote.Start();
            Glass.FollowWindows(a => ui.Post(_ => Safe(a), null));
            StageHub.Begin();      // off this thread: the glass is ready before the first click, and never holds up the start
            try { Microsoft.Win32.SystemEvents.SessionSwitch += (o, e) => { if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock || e.Reason == Microsoft.Win32.SessionSwitchReason.ConsoleConnect) ui.Post(_ => Safe(StageHub.AfreshAll), null); }; } catch (Exception ex) { Log.Crash(ex); }

            engine.Levels = l => { levels = l; panel.LevelTick(); };
            engine.Start();
            StartBattery();
            if (S.FirstRun)
            {
                S.Save();
                ui.Post(_ => Safe(() => { panel.FirstHint = "Scroll over the ring to change the volume"; ToggleFlyout(false); }), null);
            }
            if (S.SaveBlocked) tray.Balloon("Echoa couldn't read its settings", "Your settings file wasn't changed. Restart Echoa to load it again.");
        }

        static void Safe(Action a) { try { a(); } catch (Exception ex) { Log.Crash(ex); } }

        public void SaveSoon() { saveTimer.Stop(); saveTimer.Start(); }

        DevSnap Default => Snap.Devices.FirstOrDefault(d => d.Id == Snap.DefaultId);
        DevSnap FindDev(string id) => Snap.Devices.FirstOrDefault(d => d.Id == id) ?? Snap.Inputs.FirstOrDefault(d => d.Id == id);

        static string Label(DevSnap d) { string sub = d.WinSub ?? d.Sub; return string.IsNullOrEmpty(sub) ? d.WinName : d.WinName + " (" + sub + ")"; }

        public float CapOf(string id) => S.CapsOn && S.Devices.TryGetValue(id, out var p) && p.Cap < 0.995f ? p.Cap : 1f;

        // copy every setting the engine acts on (call after any change)
        void PushSettings()
        {
            engine.AppMemoryOn = S.AppMemory;
            engine.DeviceMemoryOn = S.VolumeMemory;
            engine.BlockSteal = S.BlockSteal;
            engine.RulesOn = S.RulesOn;
            engine.CapsOn = S.CapsOn;
            engine.RampOn = S.RampOn;
            engine.AppMemory.Clear();
            foreach (var kv in S.AppVolumes) engine.AppMemory[kv.Key] = kv.Value;
            foreach (var kv in S.Devices) PushDevice(kv.Key, kv.Value);
        }

        void PushDevice(string id, DevPrefs p)
        {
            if (p.Vol >= 0) engine.DeviceMemory[id] = p.Vol; else engine.DeviceMemory.TryRemove(id, out _);
            if (p.NoSteal) engine.NoSteal[id] = 1; else engine.NoSteal.TryRemove(id, out _);
            if (p.Cap < 0.995f) engine.Caps[id] = p.Cap; else engine.Caps.TryRemove(id, out _);
            if (p.AutoDefault) engine.AutoDefault[id] = 1; else engine.AutoDefault.TryRemove(id, out _);
            if (p.Fallback.Length > 0) engine.Fallback[id] = p.Fallback; else engine.Fallback.TryRemove(id, out _);
        }

        // your names replace Windows' ones everywhere in Echoa; without one, the Windows name is shown cleaned up (no "2- ")
        void ApplyNames(Snapshot s)
        {
            Func<string, string> rename = id => S.Devices.TryGetValue(id, out var p) ? p.Rename : "";
            Names.Apply(s.Devices, s.Inputs, rename);   // the outputs stay in Windows' own order
            s.Inputs.Sort((x, y) => string.Compare(x.Name, y.Name, StringComparison.CurrentCultureIgnoreCase));
        }

        // ------------------------------------------------------------ engine -> UI
        // ---- headphone battery from Juice: only reads its status.txt, only while the setting is on
        JuiceBattery battery;

        void StartBattery()
        {
            if (S.JuiceBattery && battery == null)
            {
                battery = new JuiceBattery(ui, () => Safe(BatteryChanged));
                battery.Start();
            }
            else if (!S.JuiceBattery && battery != null)
            {
                var b = battery; battery = null;
                b.Dispose();
                BatteryChanged();
            }
        }

        void ApplyBattery(Snapshot s)
        {
            JuiceBattery.Assign(battery?.Current, s.Devices);
        }

        void BatteryChanged()
        {
            ApplyBattery(Snap);
            panel.ModelChanged();
        }

        public void OnSnapshot(Snapshot s)
        {
            ApplyNames(s);
            ApplyBattery(s);
            // Windows couldn't report a volume this time: keep showing the last real one
            foreach (var d in s.Devices.Concat(s.Inputs))
                if (!d.VolKnown && FindDev(d.Id) is DevSnap old) { d.Vol = old.Vol; d.Muted = old.Muted; }
            Snap = s;
            bool dirty = false;
            foreach (var d in s.Devices)
            {
                var p = S.Dev(d.Id);
                if (S.VolumeMemory && p.Vol < 0 && d.VolKnown) { p.Vol = d.Vol; engine.DeviceMemory[d.Id] = d.Vol; dirty = true; }
                string label = Label(d);
                if (p.Label != label) { p.Label = label; dirty = true; }
            }
            // the names and icons of the apps on the Apps page, kept for when they aren't running
            foreach (var a in s.Devices.SelectMany(d => d.Apps))
                if (!a.System && OnAppsPage(a.Exe))
                {
                    if (!(S.AppNames.TryGetValue(a.Exe, out var was) && was == a.Name)) { S.AppNames[a.Exe] = a.Name; dirty = true; }
                    SaveLiveAppIcon(a);
                }
            if (dirty && !firstSnapshot) SaveSoon();
            else if (dirty) S.Save();
            firstSnapshot = false;
            UpdateTray();
            panel.ModelChanged();
            main?.ModelChanged();
        }

        public void OnDeviceVolume(string id, float vol, bool muted, bool remember)
        {
            var d = FindDev(id);
            if (d != null) { d.Vol = vol; d.Muted = muted; }
            if (remember && S.VolumeMemory && d != null && !d.Input) { S.Dev(id).Vol = vol; engine.DeviceMemory[id] = vol; SaveSoon(); }
            if (id == Snap.DefaultId) UpdateTray();
            panel.ValuesChanged();
            main?.ValuesChanged();
        }

        public void OnAppVolume(string devId, string key, float vol, bool muted)
        {
            var a = FindDev(devId)?.Apps.FirstOrDefault(x => x.Key == key);
            if (a == null) return;
            a.Vol = vol;
            a.Muted = muted;
            panel.ValuesChanged();
        }

        // ------------------------------------------------------------ UI -> audio
        public void SetDefault(string id)
        {
            engine.SetDefault(id);
            Snap.DefaultId = id;   // show it right away; the engine confirms a moment later
            UpdateTray();
            main?.ModelChanged();
        }

        public void SetDefaultInput(string id)
        {
            engine.SetDefault(id);
            Snap.DefaultInputId = id;
            main?.ValuesChanged();
            panel.ValuesChanged();
        }

        // ------------------------------------------------------------ mic area in the flyout footer
        public bool MicOn => S.MicFooter;
        public DevSnap Mic => Snap.Inputs.FirstOrDefault(d => d.Id == Snap.DefaultInputId);
        public bool MicTesting => micMeter != null;
        public bool MicTestFailed => micMeter != null && micMeter.Failed;
        public float MicLevel => micMeter?.Level ?? 0f;

        public void MicMute()
        {
            var m = Mic;
            if (m != null) DeviceMute(m.Id, !m.Muted);
        }

        // the test opens the mic only while it runs: until Stop, the flyout closes, or 30 s pass
        public void MicTest(bool on)
        {
            micMeter?.Dispose();
            micMeter = null;
            var m = Mic;
            if (on && m != null)
            {
                micMeter = new MicMeter(m.Id);
                micTestUntil = DateTime.UtcNow.AddSeconds(30);
                micTimer.Start();
            }
            else micTimer.Stop();
            panel.ValuesChanged();
        }

        void MicTimerTick()
        {
            if (micMeter == null) { micTimer.Stop(); return; }
            var m = Mic;
            if (m == null || DateTime.UtcNow > micTestUntil || !panel.Visible) { MicTest(false); return; }
            if (m.Id != micMeter.DeviceId) MicTest(true);   // the default mic changed: test the new one
            panel.MicTick();
        }

        public void DeviceVolume(string id, float v, bool final)
        {
            var d = FindDev(id);
            if (d == null) return;
            if (!d.Input) v = Math.Min(v, CapOf(id));
            if (d.Muted && v > 0) { d.Muted = false; engine.SetDeviceMute(id, false); }
            d.Vol = v;
            engine.SetDeviceVolume(id, v);
            if (!d.Input && S.VolumeMemory) { S.Dev(id).Vol = v; engine.DeviceMemory[id] = v; if (final) SaveSoon(); }
            if (id == Snap.DefaultId) UpdateTray();
            if (d.Input) main?.ValuesChanged(); else panel.ValuesChanged();
        }

        public void DeviceMute(string id, bool m)
        {
            var d = FindDev(id);
            if (d == null) return;
            d.Muted = m;
            engine.SetDeviceMute(id, m);
            if (id == Snap.DefaultId) UpdateTray();
            panel.ValuesChanged();
            main?.ValuesChanged();
        }

        public void AppVolume(string devId, string key, float v, bool final)
        {
            var a = FindDev(devId)?.Apps.FirstOrDefault(x => x.Key == key);
            if (a == null) return;
            if (a.Muted && v > 0) { a.Muted = false; engine.SetAppMute(devId, key, false); }
            a.Vol = v;
            engine.SetAppVolume(devId, key, v);
            if (final && S.AppMemory && !a.System)
            {
                S.AppVolumes[a.Exe] = v;
                engine.AppMemory[a.Exe] = v;
                SaveLiveAppIcon(a);
                SaveSoon();
                if (main != null && final) main.ModelChanged();
            }
        }

        public void AppMute(string devId, string key, bool m)
        {
            var a = FindDev(devId)?.Apps.FirstOrDefault(x => x.Key == key);
            if (a == null) return;
            a.Muted = m;
            engine.SetAppMute(devId, key, m);
            panel.ValuesChanged();
        }

        // ---- the live part in the app sliders, and dragging an app to an output
        Dictionary<string, float> levels = new Dictionary<string, float>();
        public float AppLevel(string key) => levels.TryGetValue(key, out float v) ? v : 0f;
        public bool CanMoveApps => engine.Out.Supported;
        public void MoveApp(string key, string deviceId) => engine.SetAppOutput(key, deviceId);

        public void PlayTest(string id) => engine.PlayTest(id);

        public void MediaCommand(int c) => media.Command(c);

        // an output that isn't connected: everything Echoa kept about it
        public void ForgetDevice(string id)
        {
            if (Snap.Devices.Any(d => d.Id == id)) return;
            foreach (var kv in S.Devices.Where(x => x.Value.Fallback == id).ToList()) { kv.Value.Fallback = ""; PushDevice(kv.Key, kv.Value); }
            S.Devices.Remove(id);
            PushDevice(id, new DevPrefs());
            engine.DeviceMemory.TryRemove(id, out _);
            SaveSoon();
            panel.ModelChanged();
        }

        bool OnAppsPage(string exe) =>
            !string.IsNullOrEmpty(exe) && (S.AppVolumes.ContainsKey(exe) || S.HiddenApps.ContainsKey(exe) || S.Pinned.Contains(exe, StringComparer.OrdinalIgnoreCase));

        void SaveLiveAppIcon(AppSnap a)
        {
            if (a == null || a.System || string.IsNullOrEmpty(a.ExePath)) return;
            appIcons.EnsureSaved(a.Exe, a.ExePath, (exe, bmp) => main?.AppIconUpdated(exe, bmp));
        }

        void PruneAppIcon(string exe)
        {
            if (!OnAppsPage(exe)) appIcons.Delete(exe);
        }

        public Bitmap AppIconOf(string exe) => appIcons.Get(exe);

        public void LookupAppIcons(IEnumerable<string> exes, CancellationToken ct, Action<string, Bitmap, string> onFound)
        {
            bool NeedsName(string exe) =>
                !S.AppNames.TryGetValue(exe, out var n) || string.IsNullOrWhiteSpace(n)
                || string.Equals(n, AppNames.FromFile(exe), StringComparison.OrdinalIgnoreCase);

            appIcons.LookupMissing(exes, NeedsName, ct, (exe, bmp, name) =>
            {
                string appliedName = null;
                if (!string.IsNullOrWhiteSpace(name))
                {
                    bool dirty = false;
                    if (NeedsName(exe)) { S.AppNames[exe] = name; appliedName = name; dirty = true; }
                    if (S.HiddenApps.TryGetValue(exe, out var h) && (string.IsNullOrWhiteSpace(h) || string.Equals(h, AppNames.FromFile(exe), StringComparison.OrdinalIgnoreCase)))
                    { S.HiddenApps[exe] = name; appliedName = name; dirty = true; }
                    if (dirty) SaveSoon();
                }
                onFound?.Invoke(exe, bmp, appliedName);
            });
        }

        public void ForgetAppVolume(string exe)
        {
            S.AppVolumes.Remove(exe);
            engine.AppMemory.TryRemove(exe, out _);
            PruneAppIcon(exe);
            SaveSoon();
        }

        public void UnhideApp(string exe)
        {
            S.HiddenApps.Remove(exe);
            PruneAppIcon(exe);
            SaveSoon();
            panel.ModelChanged();
        }

        // a device's own settings changed in the main window
        public void DevicePrefsChanged(string id)
        {
            var p = S.Dev(id);
            var d = Snap.Devices.FirstOrDefault(x => x.Id == id);
            if (d != null) p.Label = Label(d);
            PushDevice(id, p);
            if (S.CapsOn && p.Cap < 0.995f) engine.EnforceCap(id);
            SaveSoon();
            ApplyNames(Snap);
            UpdateTray(true);
            panel.ModelChanged();
            main?.ModelChanged();
        }

        // a toggle on the Settings page changed
        // the fold arrow in the flyout; the panel animates itself, so no relayout from here
        public void SetSimpleFlyout(bool on)
        {
            S.SimpleFlyout = on;
            SaveSoon();
            main?.SyncSettings();
        }

        public void SettingsChanged()
        {
            Motion.SetSmoothUi(S.SmoothUi);
            PushSettings();
            if (!S.ShazamButton && ShazamPhase != ShazamPhase.Idle) { CancelShazam(); ShowShazamIdle(); }
            if (!S.MicFooter) MicTest(false);
            tray.WheelEnabled = S.ScrollTray;
            StartBattery();
            if (S.CapsOn) foreach (var d in Snap.Devices) engine.EnforceCap(d.Id);
            SaveSoon();
            PanelVisibility();
            panel.ModelChanged();
        }

        public Rectangle MainBounds
        {
            get => S.WinW == 0 ? Rectangle.Empty : new Rectangle(S.WinX, S.WinY, S.WinW, S.WinH);
            set { S.WinX = value.X; S.WinY = value.Y; S.WinW = value.Width; S.WinH = value.Height; SaveSoon(); }
        }

        public void SetAccent(Color c)
        {
            var accentBefore = Theme.AccentText;
            LookCover.Behind(main, () =>
            {
                Theme.SetAccent(c);
                S.Accent = c.ToArgb() == Theme.DefaultAccent.ToArgb() ? "" : Theme.Hex(c);
                SaveSoon();
                UpdateTray(true);
                panel.Invalidate();
                main?.ApplyTheme(Theme.P, accentBefore);
            });
        }

        // a glass setting changed: on, off and other colours come in behind a picture of the old look, the rest shows at once
        public void GlassChanged()
        {
            var accentBefore = Theme.AccentText;
            void Do()
            {
                if (!S.ToGlass()) return;
                UpdateTray(true);
                panel.ApplyTheme();
                main?.ApplyTheme(Theme.P, accentBefore);
            }
            if (S.LiquidGlass != Glass.Active || S.GlassAccent != Glass.KeepAccent) LookCover.Behind(main, Do); else Do();
            SaveSoon();
            main?.SyncSettings();
        }

        // the Size picker: the flyout redraws at the new size; the main window is built again at the same place and page
        public void SetZoom(int percent)
        {
            percent = Theme.SnapZoom(percent);
            if (percent == S.Zoom) return;
            S.Zoom = percent;
            Theme.Zoom = percent / 100f;
            SaveSoon();
            panel.Rescale();
            if (main != null && !main.IsDisposed) main.Rescale();
        }

        // the main window went to a screen with another scale: built again for it, like a new Size, at the same page
        public void MainMovedTo(int dpi, Rectangle bounds)
        {
            if (main == null || main.IsDisposed) return;
            string page = main.PageName, dev = main.DeviceShown;
            var way = main.TakeWay();
            bool max = main.WindowState == FormWindowState.Maximized;
            main.Close();
            MainBounds = max ? new Rectangle(bounds.Location, new Size(-bounds.Width, -bounds.Height)) : bounds;
            OpenMain(page, dev, dpi);
            main?.GiveWay(way);
        }

        // Minibar's "Apply theme to all apps" wrote theme= and accent= into settings.ini and broadcast Minibar.Theme.v1
        // (see the drink apps' shared theme contract). Only those two values are read back: everything else in memory may
        // be newer than the file. They go into S too, so Echoa's next save keeps them instead of writing the old theme back.
        void TakeOutsideTheme()
        {
            var f = Settings.LoadFile(Settings.FilePath, out var error, 4, 100);
            if (error != null) { Log.Crash(error); return; }
            OutsideTheme(f, out var mode, out var accent);
            bool modeChanged = mode != Theme.Mode, accentChanged = accent.ToArgb() != Theme.Picked.ToArgb();
            if (!modeChanged && !accentChanged) return;
            var before = Theme.P;
            var accentBefore = Theme.AccentText;
            LookCover.Behind(main, () =>
            {
            if (accentChanged)
            {
                Theme.SetAccent(accent);
                S.Accent = accent.ToArgb() == Theme.DefaultAccent.ToArgb() ? "" : Theme.Hex(accent);
            }
            if (modeChanged)
            {
                Theme.SetMode(mode);
                S.Theme = Theme.ModeName(mode);
            }
            UpdateTray(true);
            panel.ApplyTheme();
            main?.ApplyTheme(before, accentBefore);
            });
        }

        // what the file asks for: an empty or unreadable accent, or Echoa's own cocoa, means Echoa's default
        internal static void OutsideTheme(Settings f, out ThemeMode mode, out Color accent)
        {
            mode = Theme.ParseMode(f.Theme);
            accent = Theme.TryHex(f.Accent, out var a) ? a : Theme.DefaultAccent;
        }

        public void SetTheme(ThemeMode m)
        {
            var before = Theme.P;
            var accentBefore = Theme.AccentText;
            LookCover.Behind(main, () =>
            {
                Theme.SetMode(m);
                S.Theme = Theme.ModeName(m);
                SaveSoon();
                panel.ApplyTheme();
                main?.ApplyTheme(before, accentBefore);
            });
        }

        // ------------------------------------------------------------ tray
        void UpdateTray(bool force = false)
        {
            var d = Default;
            int pct = d == null ? 0 : (int)Math.Round(d.Vol * 100);
            bool muted = d != null && d.Muted, empty = d == null;
            string tip = d == null ? "Echoa · no output device" : Ux.Ellipsize(d.Name, 90) + " · " + (muted ? "muted" : pct + "%");
            if (!force && pct == trayPct && muted == trayMuted && empty == trayEmpty && tip == trayTip && trayPx == Dpi.TrayIconPx) return;
            trayPx = Dpi.TrayIconPx;
            trayPct = pct; trayMuted = muted; trayEmpty = empty; trayTip = tip;
            tray.Update(TrayArt.Render(pct / 100f, muted || empty, trayPx), tip);
        }

        void TrayWheel(int notches)
        {
            if (!S.ScrollTray) return;
            var d = Default;
            if (d == null) return;
            float v = Math.Max(0, Math.Min(1, (float)Math.Round(d.Vol * 100 + notches * S.ScrollStep) / 100f));
            DeviceVolume(d.Id, v, true);
            panel.ValuesChanged();
        }

        void ToggleFlyout(bool keyboard)
        {
            if (panel.Visible) { panel.HidePanel(); panel.LastHidden = DateTime.MinValue; return; }
            // a click on the tray icon first takes focus from the open flyout (closing it): don't reopen it
            if (!keyboard && (DateTime.UtcNow - panel.LastHidden).TotalMilliseconds < 300) { panel.LastHidden = DateTime.MinValue; return; }      // only that one click: the next one counts, however quick
            var r = tray.IconRect;
            var anchor = r.IsEmpty ? Cursor.Position : new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
            panel.ShowAt(anchor, keyboard);
        }

        void PanelVisibility()
        {
            // a found song stays in the strip until the flyout has shown it and closed
            if (ShazamPhase == ShazamPhase.Found)
            {
                if (panel.Visible) shazamSeen = true;
                else if (shazamSeen) ShowShazamIdle();
            }
            if (!panel.Visible && micMeter != null) MicTest(false);
            engine.SetMeter(panel.Visible);
            if (!panel.Visible) levels = new Dictionary<string, float>();
            if (panel.Visible && battery != null) battery.Reload(true);   // a file that went stale since the last change
            bool on = panel.Visible && S.NowPlaying;
            if (on && !mediaTimer.Enabled) { media.Refresh(); mediaTimer.Start(); }
            else if (!on && mediaTimer.Enabled) mediaTimer.Stop();
            if (!S.NowPlaying) Media = null;
        }

        public bool ShowNowPlaying => S.NowPlaying && Media != null;

        // ------------------------------------------------------------ "what song is this?"
        public bool ShazamOn => S.ShazamButton;
        public ShazamPhase ShazamPhase { get; private set; }
        public ShazamFind ShazamFound { get; private set; }
        public string ShazamMessage { get; private set; } = "";
        ShazamJob shazamJob;
        LoopbackCapture shazamCap;
        bool shazamSeen;
        List<ShazamFind> shazams;
        bool shazamsBlocked;

        public bool ShazamWaiting => shazamJob != null && !shazamJob.SoundBegun;
        public float ShazamLevel => shazamJob?.Level ?? 0;
        SongCapsule capsule;
        public bool SetSongKey(string text)
        {
            string was = S.SongKey;
            SongKey.Release(tray.Handle);
            if (text.Length > 0 && !SongKey.Register(tray.Handle, text))
            {
                if (was.Length > 0) SongKey.Register(tray.Handle, was);
                return false;
            }
            S.SongKey = text;
            SaveSoon();
            return true;
        }

        // the shortcut: starts, and pressed again stops. With the flyout closed only the capsule shows.
        void SongKeyPressed()
        {
            if (main?.TakesSongKey() == true) return;
            bool was = ShazamPhase == ShazamPhase.Listening;
            ShazamClick();
            if (!panel.Visible) Capsule(was ? "Stopped listening" : "Listening. Press again to stop");
        }

        void Capsule(string words)
        {
            if (capsule == null) capsule = new SongCapsule { Clicked = () => Safe(() => { if (!panel.Visible) ToggleFlyout(true); }) };
            capsule.Say(words);
        }

        public void SaveSongService() => S.Save();
        public void ShazamDismiss() { CancelShazam(); ShowShazamIdle(); }
        public void ShazamTouch()
        {
            if (ShazamPhase != ShazamPhase.Found) return;
            shazamMsgTimer.Stop();
            shazamMsgTimer.Start();
        }

        public void ShazamClick()
        {
            if (ShazamPhase == ShazamPhase.Listening) { CancelShazam(); ShowShazamIdle(); return; }
            CancelShazam();
            ShowShazamIdle();
            var cap = new LoopbackCapture();
            ShazamJob job = null;
            // the answer comes on a worker thread; after Exit there is no UI left to tell
            job = new ShazamJob(cap, (o, f) => { if (exiting) return; try { ui.Post(_ => Safe(() => ShazamDone(job, o, f)), null); } catch { } });
            shazamCap = cap;
            shazamJob = job;
            engine.StartListen(cap);
            job.Start();
            ShazamPhase = ShazamPhase.Listening;
            panel.ModelChanged();
        }

        void CancelShazam()
        {
            if (shazamJob == null) return;
            shazamJob.Cancel();
            engine.StopListen(shazamCap);
            shazamJob = null;
            shazamCap = null;
        }

        void ShowShazamIdle()
        {
            shazamMsgTimer.Stop();
            var old = ShazamFound;
            ShazamFound = null;
            ShazamPhase = ShazamPhase.Idle;
            shazamSeen = false;
            if (old?.Art != null) { var a = old.Art; old.Art = null; a.Dispose(); }
            panel.ModelChanged();
        }

        void ShazamMessageFor(string text)
        {
            ShazamMessage = text;
            ShazamPhase = ShazamPhase.Message;
            shazamMsgTimer.Stop();
            shazamMsgTimer.Start();
        }

        void ShazamDone(ShazamJob job, ShazamOutcome o, ShazamFind f)
        {
            if (job != shazamJob) return;   // one that was stopped
            engine.StopListen(shazamCap);
            shazamJob = null;
            shazamCap = null;
            switch (o)
            {
                case ShazamOutcome.Found:
                    f.Art = ShazamHistory.LoadCover(f, panel.ArtPx);
                    AddShazam(f);
                    ShazamFound = f;
                    ShazamPhase = ShazamPhase.Found;
                    shazamSeen = panel.Visible;
                    ShazamTouch();
                    break;
                case ShazamOutcome.Silence: ShazamMessageFor("Nothing is playing"); break;
                case ShazamOutcome.Cancelled: ShazamPhase = ShazamPhase.Idle; break;
                case ShazamOutcome.Failed: ShazamMessageFor(Snap.Devices.Count == 0 ? "No output to listen to" : "No answer from Shazam"); break;
                default: ShazamMessageFor("Couldn't find it"); break;
            }
            panel.ModelChanged();
            if (capsule != null && !panel.Visible && o != ShazamOutcome.Cancelled)
                Capsule(o == ShazamOutcome.Found ? f.Title + (f.Artist.Length > 0 ? " - " + f.Artist : "") : ShazamMessage);
        }

        // the history, read the first time it's needed
        public List<ShazamFind> Shazams
        {
            get
            {
                if (shazams == null)
                {
                    shazams = ShazamHistory.Load(ShazamHistory.FilePath, out shazamsBlocked);
                    if (shazamsBlocked) Log.Crash(new System.IO.InvalidDataException("shazams.csv couldn't be read completely, so Echoa won't write to it"));
                }
                return shazams;
            }
        }

        void SaveShazams() { if (!shazamsBlocked) ShazamHistory.Save(ShazamHistory.FilePath, Shazams); }

        void AddShazam(ShazamFind f)
        {
            if (ShazamHistory.IsRepeat(Shazams, f, TimeSpan.FromMinutes(10))) return;   // still shown in the flyout
            Shazams.Add(f);
            SaveShazams();
            main?.ShazamsChanged();
        }

        public void ForgetShazam(ShazamFind f)
        {
            if (!Shazams.Remove(f)) return;
            if (!shazamsBlocked) ShazamHistory.DeleteCover(f, Shazams);
            SaveShazams();
            main?.ShazamsChanged();
        }

        public void ClearShazams()
        {
            var all = Shazams.ToList();
            Shazams.Clear();
            if (!shazamsBlocked) foreach (var f in all) ShazamHistory.DeleteCover(f, Shazams);
            SaveShazams();
            main?.ShazamsChanged();
        }

        // only web links Echoa made itself (YouTube / Spotify), in the default browser
        public void OpenLink(string url)
        {
            if (!Uri.TryCreate(url ?? "", UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return;
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Crash(ex); }
        }

        public void CopyText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            try { Clipboard.SetDataObject(text, true, 5, 100); } catch (Exception ex) { Log.Crash(ex); }
        }

        // ------------------------------------------------------------ main window
        public void OpenMain(string page, string devId) => OpenMain(page, devId, 0);

        void OpenMain(string page, string devId, int dpi)
        {
            if (panel.Visible) panel.HidePanel();
            if (main == null || main.IsDisposed)
            {
                // its fonts and measures are made for the screen it opens on
                var b = MainBounds;
                Theme.ScreenDpi = dpi > 0 ? dpi : Dpi.At(b.IsEmpty ? Point.Empty : new Point(b.X + Math.Abs(b.Width) / 2, b.Y + Math.Abs(b.Height) / 2));
                main = new MainWindow(this, page, devId);
                main.FormClosed += (o, e) => main = null;
                main.Show();
            }
            else
            {
                main.ShowPageFor(page, devId);
                main.RestoreIfMinimized();
            }
            main.Activate();
            Native.SetForegroundWindow(main.Handle);
        }

        // ------------------------------------------------------------ menus
        void ReleasePanel()
        {
            if (!panel.IsHandleCreated) { panel.SuppressHide = false; return; }
            panel.BeginInvoke((Action)(() =>
            {
                panel.SuppressHide = false;
                if (panel.Visible && Form.ActiveForm != panel) panel.Activate();
            }));
        }

        ToolStripMenuItem Mi(string text, Action click, bool check = false, bool isChecked = false, bool enabled = true)
        {
            var it = new ToolStripMenuItem(text) { ForeColor = Theme.Text, Checked = check && isChecked, Enabled = enabled };
            if (click != null) it.Click += (o, e) => Safe(click);
            return it;
        }

        void ShowMenu(ContextMenuStrip m, Point screen)
        {
            if (panel.Visible) panel.SuppressHide = true;
            else Native.SetForegroundWindow(tray.Handle);
            m.Show(PlaceMenu(screen, m.GetPreferredSize(Size.Empty), !panel.Visible, WorkAreas.At(screen).Room));
        }

        // left of the pointer, below it (above for the tray), turned over when there is no room, and never on the taskbar
        internal static Point PlaceMenu(Point at, Size size, bool above, Rectangle room)
        {
            int y = above ? at.Y - size.Height : at.Y;
            if (!above && y + size.Height > room.Bottom && at.Y - size.Height >= room.Top) y = at.Y - size.Height;
            return WorkAreas.Inside(new Rectangle(at.X - size.Width, y, size.Width, size.Height), room).Location;
        }

        // menu fonts per screen scale and Size, kept: a menu can still be on the screen when the next one is made
        readonly Dictionary<string, Font> menuFonts = new Dictionary<string, Font>();
        Font MenuFont(int dpi, bool bold = false)
        {
            string key = dpi + "|" + S.Zoom + bold;
            if (!menuFonts.TryGetValue(key, out var f))
                using (Theme.ForScreen(dpi)) menuFonts[key] = f = bold ? Theme.UiSemi(9.5f) : Theme.Ui(9.5f);
            return f;
        }

        void ShowTrayMenu(Point screen)
        {
            menu.Items.Clear();
            menu.Font = MenuFont(Dpi.At(screen));
            var open = Mi("Open Echoa", () => OpenMain(null, null));
            open.Font = MenuFont(Dpi.At(screen), true);   // Lexend Bold has only a Bold face
            menu.Items.Add(open);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Mi("Exit Echoa", Exit));
            ShowMenu(menu, screen);
        }

        ContextMenuStrip TempMenu(Point screen)
        {
            ContextMenuStrip m;
            using (Theme.ForScreen(Dpi.At(screen))) m = Menus.Make(MenuFont(Dpi.At(screen)));
            m.Closed += (o, e) => { ReleasePanel(); ui.Post(_ => { try { m.Dispose(); } catch { } }, null); };
            return m;
        }

        public void ShowDeviceMenu(DevSnap d, Point screen)
        {
            var p = S.Dev(d.Id);
            bool isDefault = d.Id == Snap.DefaultId;
            var m = TempMenu(screen);
            m.Items.Add(Mi(isDefault ? "This is your default output" : "Make default", () => { SetDefault(d.Id); panel.ModelChanged(); }, enabled: !isDefault));
            int apps = d.Apps.Count(a => !S.HiddenApps.ContainsKey(a.Exe));
            if (!isDefault && apps > 0) m.Items.Add(Mi(panel.IsPeeked(d.Id) ? "Hide its apps" : "Show its apps", () => panel.TogglePeek(d.Id)));
            m.Items.Add(Mi("Play test sound", () => engine.PlayTest(d.Id)));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Mi("Don't let it take over when it connects", () => { p.NoSteal = !p.NoSteal; DevicePrefsChanged(d.Id); }, true, p.NoSteal, S.BlockSteal));
            m.Items.Add(Mi(p.Hidden ? "Show device" : "Hide device", () => { p.Hidden = !p.Hidden; DevicePrefsChanged(d.Id); }));
            m.Items.Add(Mi("Device settings…", () => OpenMain("Devices", d.Id)));
            ShowMenu(m, screen);
        }

        public void SetPinned(string exe, bool on)
        {
            S.Pinned.RemoveAll(p => string.Equals(p, exe, StringComparison.OrdinalIgnoreCase));
            if (on)
            {
                S.Pinned.Add(exe);
                SaveLiveAppIcon(Snap.Devices.SelectMany(d => d.Apps).FirstOrDefault(a => string.Equals(a.Exe, exe, StringComparison.OrdinalIgnoreCase)));
            }
            else PruneAppIcon(exe);
            SaveSoon();
            panel.ModelChanged();
            main?.ModelChanged();
        }

        public void ShowAppMenu(DevSnap d, AppSnap a, Point screen)
        {
            var m = TempMenu(screen);
            m.Items.Add(Mi(a.Muted ? "Unmute" : "Mute", () => AppMute(d.Id, a.Key, !a.Muted)));
            if (!a.System && S.AppVolumes.TryGetValue(a.Exe, out float rem))
                m.Items.Add(Mi("Forget remembered volume (" + (int)Math.Round(rem * 100) + ")", () => { ForgetAppVolume(a.Exe); main?.ModelChanged(); }));
            // "Play on" only where Windows lets us (checked once at start); otherwise the item isn't there at all
            if (engine.Out.Supported && !a.System && a.Pids.Count > 0)
            {
                var mv = Mi("Play on", null);
                var sub = Menus.Make(m.Font);
                sub.Items.Add(Mi("Follow the current output", () => engine.SetAppOutput(a.Key, null), true, a.OutputId == null));
                sub.Items.Add(new ToolStripSeparator());
                foreach (var dev in Snap.Devices)
                {
                    bool here = a.OutputId != null && string.Equals(a.OutputId, dev.Id, StringComparison.OrdinalIgnoreCase);
                    if (S.Devices.TryGetValue(dev.Id, out var dp) && dp.Hidden && !here) continue;
                    string id = dev.Id;
                    string label = MenuLabel(dev, Snap.Devices);
                    var it = Mi(Ux.Ellipsize(label, 48), () => engine.SetAppOutput(a.Key, id), true, here);
                    if (label.Length > 48) it.ToolTipText = label;
                    sub.Items.Add(it);
                }
                mv.DropDown = sub;
                m.Items.Add(mv);
            }
            m.Items.Add(new ToolStripSeparator());
            if (!a.System)
            {
                bool pinned = S.Pinned.Exists(p => string.Equals(p, a.Exe, StringComparison.OrdinalIgnoreCase));
                m.Items.Add(Mi(pinned ? "Unpin" : "Pin to top", () => SetPinned(a.Exe, !pinned)));
            }
            m.Items.Add(Mi("Hide " + a.Name, () => { S.HiddenApps[a.Exe] = a.Name; SaveLiveAppIcon(a); SaveSoon(); panel.ModelChanged(); main?.ModelChanged(); }));
            ShowMenu(m, screen);
        }

        // two outputs with one name are told apart by the small line: "Sony XM5, Bluetooth" and "Sony XM5, Cable"
        internal static string MenuLabel(DevSnap d, IList<DevSnap> all) =>
            !string.IsNullOrEmpty(d.Sub) && all.Count(x => string.Equals(x.Name, d.Name, StringComparison.CurrentCultureIgnoreCase)) > 1 ? d.Name + ", " + d.Sub : d.Name;

        // every step runs even if an earlier one fails, so Exit, --exit and Minibar's Stop always finish
        bool exiting;
        void Exit()
        {
            if (exiting) return;
            exiting = true;
            Safe(panel.HidePanel);
            Safe(() => main?.Close());
            Safe(Motion.Shutdown);
            Safe(saveTimer.Stop);
            Safe(mediaTimer.Stop);
            Safe(() => MicTest(false));
            Safe(CancelShazam);
            Safe(shazamMsgTimer.Stop);
            Safe(() => SongKey.Release(tray.Handle));
            Safe(() => capsule?.Dispose());
            Safe(S.Save);
            Safe(media.Dispose);
            Safe(() => battery?.Dispose());
            Safe(engine.Dispose);
            Safe(appIcons.Dispose);
            Safe(tray.Dispose);
            ExitThread();
        }
    }
}
