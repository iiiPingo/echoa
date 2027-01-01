using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Echoa
{
    // The two questions Echoa asks Windows about an app's own output device.
    interface IAppOutputBackend
    {
        string Get(uint pid);                 // the device id this process was moved to, null = it follows the default
        void Set(uint pid, string deviceId);  // null = back to Default
    }

    // "Move to..." for one app, the way Windows' own Settings > Sound > Volume mixer does it. Windows has no public API for it:
    // it goes through the undocumented IAudioPolicyConfigFactory (Windows.Media.Internal.AudioPolicyConfig), which is why every
    // step is guarded. If it isn't there or a call fails, Supported turns false (the menu item disappears), one line goes to
    // crash.log, and nothing else happens. Call it from the audio thread only.
    sealed class AppOutput
    {
        readonly Func<IAppOutputBackend> open;
        readonly Action<string> log;
        IAppOutputBackend be;
        bool logged;
        volatile bool supported;
        public bool Supported => supported;

        public AppOutput(Func<IAppOutputBackend> open, Action<string> log) { this.open = open; this.log = log; }

        void Fail(string what, Exception ex)
        {
            supported = false;
            if (logged) return;
            logged = true;
            try { log?.Invoke("Per-app output is off: " + what + (ex == null ? "" : " (" + ex.GetType().Name + ": " + ex.Message + ")")); } catch { }
        }

        // detect support once, at start: open the interface and ask about our own process
        public void Init()
        {
            try
            {
                be = open();
                if (be == null) { Fail("Windows doesn't offer it", null); return; }
                be.Get((uint)Process.GetCurrentProcess().Id);
                supported = true;
            }
            catch (Exception ex) { be = null; Fail("it can't be opened on this Windows", ex); }
        }

        public string Current(int pid)
        {
            if (!supported || be == null) return null;
            try { return be.Get((uint)pid); }
            catch (Exception ex) { Fail("reading an app's output failed", ex); return null; }
        }

        // every process of the app, so a browser with many processes moves as one. A process that ended meanwhile is skipped
        // (Windows calls its number invalid): that says nothing about the others. Stops at the first real failure.
        public bool Move(IEnumerable<int> pids, string deviceId)
        {
            if (!supported || be == null) return false;
            try
            {
                foreach (var pid in pids)
                    try { be.Set((uint)pid, deviceId); }
                    catch (ArgumentException) { }
                return true;
            }
            catch (Exception ex) { Fail("moving an app failed", ex); return false; }
        }

        // ------------------------------------------------------------ device id <-> the path Windows stores
        const string Token = "\\\\?\\SWD#MMDEVAPI#";
        const string RenderSuffix = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}", CaptureSuffix = "#{2eef81be-33fa-4800-9670-1cd474972c3f}";

        public static string EndpointPath(string deviceId, bool capture) => Token + deviceId + (capture ? CaptureSuffix : RenderSuffix);

        public static string EndpointId(string path)
        {
            if (string.IsNullOrEmpty(path) || !path.StartsWith(Token, StringComparison.OrdinalIgnoreCase)) return null;
            string id = path.Substring(Token.Length);
            foreach (var suf in new[] { RenderSuffix, CaptureSuffix })
                if (id.EndsWith(suf, StringComparison.OrdinalIgnoreCase)) { id = id.Substring(0, id.Length - suf.Length); break; }
            return id.Length == 0 ? null : id;
        }

        // ------------------------------------------------------------ the interface behind it
        // The interface id changed with Windows 10 21H2 (build 21390); the methods are the same. Windows 11 is past that.
        // (Checked against EarTrumpet's IAudioPolicyConfigFactoryVariantFor21H2 / ...ForDownlevel.)
        static readonly Guid IidNew = new Guid("ab3d4648-e242-459f-b02f-541c70306324");
        static readonly Guid IidOld = new Guid("2a59116d-6c4f-45e0-a74f-707e3fef9258");
        public static Guid FactoryIid(int build) => build >= 21390 ? IidNew : IidOld;

        [DllImport("ntdll.dll")] static extern int RtlGetVersion(ref OsVersion v);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct OsVersion { public int Size, Major, Minor, Build, Platform; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string CSD; }
        static int BuildNumber()
        {
            try { var v = new OsVersion { Size = Marshal.SizeOf(typeof(OsVersion)) }; return RtlGetVersion(ref v) == 0 ? v.Build : 0; }
            catch { return 0; }
        }

        [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr classId, ref Guid iid, out IntPtr factory);
        [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int len, out IntPtr h);
        [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr h);
        [DllImport("combase.dll")] static extern IntPtr WindowsGetStringRawBuffer(IntPtr h, out int len);

        public static IAppOutputBackend OpenReal()
        {
            const string cls = "Windows.Media.Internal.AudioPolicyConfig";
            if (WindowsCreateString(cls, cls.Length, out IntPtr hs) != 0) throw new InvalidOperationException("no WinRT strings");
            try
            {
                var first = FactoryIid(BuildNumber());
                int hr = 0;
                foreach (var iid0 in new[] { first, first == IidNew ? IidOld : IidNew })
                {
                    var iid = iid0;
                    hr = RoGetActivationFactory(hs, ref iid, out IntPtr f);
                    if (hr == 0 && f != IntPtr.Zero) return new WinRtBackend(f);
                }
                throw new COMException("AudioPolicyConfig is not available", hr);
            }
            finally { WindowsDeleteString(hs); }
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int FnSet(IntPtr self, uint pid, int flow, int role, IntPtr hstring);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int FnGet(IntPtr self, uint pid, int flow, int role, out IntPtr hstring);

        // Raw vtable calls: IInspectable takes slots 0-5, then 19 methods Echoa never calls (volume groups, ringer, chat), then
        // SetPersistedDefaultAudioEndpoint (slot 25), GetPersistedDefaultAudioEndpoint (26) and ClearAll (27).
        sealed class WinRtBackend : IAppOutputBackend
        {
            const int SlotSet = 25, SlotGet = 26;
            const int E_INVALIDARG = unchecked((int)0x80070057);
            const int Render = 0, Console = 0, Multimedia = 1;
            readonly IntPtr obj;
            readonly FnSet set;
            readonly FnGet get;

            public WinRtBackend(IntPtr factory)
            {
                obj = factory;
                IntPtr vt = Marshal.ReadIntPtr(obj);
                set = (FnSet)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt, SlotSet * IntPtr.Size), typeof(FnSet));
                get = (FnGet)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt, SlotGet * IntPtr.Size), typeof(FnGet));
            }

            public string Get(uint pid)
            {
                // Windows keeps one value for both roles; it is read with the multimedia role
                int hr = get(obj, pid, Render, Multimedia, out IntPtr h);
                if (hr == E_INVALIDARG) return null;   // Windows answers this for an app that has no entry yet (found on Windows 11 build 26300)
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                try
                {
                    if (h == IntPtr.Zero) return null;
                    IntPtr raw = WindowsGetStringRawBuffer(h, out int len);
                    return raw == IntPtr.Zero || len == 0 ? null : EndpointId(Marshal.PtrToStringUni(raw, len));
                }
                finally { if (h != IntPtr.Zero) WindowsDeleteString(h); }
            }

            public void Set(uint pid, string deviceId)
            {
                IntPtr h = IntPtr.Zero;
                try
                {
                    if (deviceId != null)
                    {
                        string path = EndpointPath(deviceId, false);
                        int c = WindowsCreateString(path, path.Length, out h);
                        if (c < 0) Marshal.ThrowExceptionForHR(c);
                    }
                    foreach (int role in new[] { Multimedia, Console })
                    {
                        int hr = set(obj, pid, Render, role, h);
                        if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                    }
                }
                finally { if (h != IntPtr.Zero) WindowsDeleteString(h); }
            }
        }
    }
}
