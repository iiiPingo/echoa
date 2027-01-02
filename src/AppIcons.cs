using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using System.Xml.Linq;
using Microsoft.Win32;
using Echoa.ShellCom;

namespace Echoa.ShellCom
{
    [StructLayout(LayoutKind.Sequential)]
    public struct SHELL_SIZE
    {
        public int cx, cy;
        public SHELL_SIZE(int w, int h) { cx = w; cy = h; }
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItem
    {
        [PreserveSig] int BindToHandler(IntPtr pbc, [In] ref Guid bhid, [In] ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);
        [PreserveSig] int GetParent(out IShellItem ppsi);
        [PreserveSig] int GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
        [PreserveSig] int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        [PreserveSig] int Compare(IShellItem psi, uint hint, out int piOrder);
    }

    [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IEnumShellItems
    {
        [PreserveSig] int Next(uint celt, [MarshalAs(UnmanagedType.Interface)] out IShellItem rgelt, out uint pceltFetched);
        [PreserveSig] int Skip(uint celt);
        [PreserveSig] int Reset();
        [PreserveSig] int Clone(out IEnumShellItems ppenum);
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SHELL_SIZE size, int flags, out IntPtr phbm);
    }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellLinkW
    {
        [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        [PreserveSig] int GetIDList(out IntPtr ppidl);
        [PreserveSig] int SetIDList(IntPtr pidl);
        [PreserveSig] int GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        [PreserveSig] int SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        [PreserveSig] int GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        [PreserveSig] int SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        [PreserveSig] int GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        [PreserveSig] int SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        [PreserveSig] int GetHotkey(out short pwHotkey);
        [PreserveSig] int SetHotkey(short wHotkey);
        [PreserveSig] int GetShowCmd(out int piShowCmd);
        [PreserveSig] int SetShowCmd(int iShowCmd);
        [PreserveSig] int GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    public class ShellLinkCo { }
}

namespace Echoa
{
    // Saved app icons (64x64 PNGs in Echoa's data folder, keyed by exe name) and one-shot background lookup
    // for apps remembered before this fix. All cache reads/writes happen on the UI thread; extraction and lookup
    // run on background threads and cancel when the main window closes.
    sealed class AppIcons : IDisposable
    {
        public const int SavedPx = 64;
        public static string Dir => Path.Combine(Log.DirOverride ?? Settings.Dir, "icons");

        readonly SynchronizationContext ui;
        readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> diskChecked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> savedPath = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> searched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> searching = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool disposed;

        public AppIcons(SynchronizationContext ui) => this.ui = ui;

        internal static string FileFor(string exe)
        {
            string e = (exe ?? "").Trim().ToLowerInvariant();
            if (e.Length == 0 || e == "system") return null;
            var bad = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(e.Length);
            foreach (char c in e)
                sb.Append(c == '/' || c == '\\' || c == ':' || Array.IndexOf(bad, c) >= 0 ? '_' : c);
            string safe = sb.ToString().Trim('.');
            if (safe.Length == 0) return null;
            return Path.Combine(Dir, safe + ".png");
        }

        // UI thread: returns cached Bitmap (loading from disk once if saved), or null.
        public Bitmap Get(string exe)
        {
            if (disposed || string.IsNullOrEmpty(exe) || exe.Equals("system", StringComparison.OrdinalIgnoreCase)) return null;
            if (cache.TryGetValue(exe, out var b)) return b;
            if (!diskChecked.Add(exe)) return null;
            string file = FileFor(exe);
            if (file == null || !File.Exists(file)) return null;
            b = LoadPng(file);
            if (b != null) cache[exe] = b;
            return b;
        }

        // UI thread: saves or renews an app's PNG on a background thread when the exe is seen.
        public void EnsureSaved(string exe, string exePath, Action<string, Bitmap> onUpdated)
        {
            if (disposed || string.IsNullOrEmpty(exe) || string.IsNullOrEmpty(exePath) || exe.Equals("system", StringComparison.OrdinalIgnoreCase)) return;
            string key = exe.ToLowerInvariant() + "|" + exePath.ToLowerInvariant();
            if (!savedPath.Add(key)) return;
            string png = FileFor(exe);
            if (png == null) return;
            bool isStore = IsWindowsApps(exePath);
            if (isStore)
            {
                // Store apps need STA for IShellItemImageFactory
                var t = new Thread(() => SaveWorker(exe, exePath, png, true, onUpdated)) { IsBackground = true, Name = "EchoaIconSave" };
                t.SetApartmentState(ApartmentState.STA);
                t.Start();
            }
            else
            {
                ThreadPool.QueueUserWorkItem(_ => SaveWorker(exe, exePath, png, false, onUpdated));
            }
        }

        void SaveWorker(string exe, string exePath, string png, bool isStore, Action<string, Bitmap> onUpdated)
        {
            try
            {
                if (!File.Exists(exePath)) return;
                DateTime exeMtime = File.GetLastWriteTimeUtc(exePath);
                if (File.Exists(png))
                {
                    var fi = new FileInfo(png);
                    if (fi.Length > 0 && fi.LastWriteTimeUtc >= exeMtime) return;
                }
                Bitmap bmp = null;
                if (isStore) bmp = FindStoreIcon(exe, out _);
                if (bmp == null) bmp = Icons.FromExe(exePath, SavedPx);
                if (bmp == null) return;
                SavePng(bmp, png, exeMtime);
                PostToUi(() =>
                {
                    if (disposed) { bmp.Dispose(); return; }
                    ReplaceCached(exe, bmp);
                    onUpdated?.Invoke(exe, bmp);
                }, bmp);
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        // UI thread: deletes the saved PNG and clears cached entry (called when Forget/Show/Unpin leaves no list using exe).
        public void Delete(string exe)
        {
            if (string.IsNullOrEmpty(exe) || exe.Equals("system", StringComparison.OrdinalIgnoreCase)) return;
            diskChecked.Remove(exe);
            searched.Remove(exe);
            string prefix = exe.ToLowerInvariant() + "|";
            foreach (var k in savedPath.Where(x => x.StartsWith(prefix, StringComparison.Ordinal)).ToList()) savedPath.Remove(k);
            if (cache.TryGetValue(exe, out var old))
            {
                cache.Remove(exe);
                DisposeSoon(old);
            }
            string png = FileFor(exe);
            if (png != null) try { if (File.Exists(png)) File.Delete(png); } catch { }
        }

        // UI thread: looks up apps remembered before this fix (missing icon or raw fallback name) once per process.
        // Cancels cleanly when the main window closes.
        public void LookupMissing(IEnumerable<string> exes, Func<string, bool> needsName, CancellationToken ct, Action<string, Bitmap, string> onFound)
        {
            if (disposed || ct.IsCancellationRequested) return;
            var todo = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var exe in exes)
            {
                if (string.IsNullOrEmpty(exe) || exe.Equals("system", StringComparison.OrdinalIgnoreCase)) continue;
                if (!seen.Add(exe)) continue;
                if (searched.Contains(exe) || searching.Contains(exe)) continue;
                bool hasIcon = Get(exe) != null;
                if (hasIcon && !needsName(exe)) { searched.Add(exe); continue; }
                searching.Add(exe);
                todo.Add(exe);
            }
            if (todo.Count == 0) return;

            var t = new Thread(() => LookupWorker(todo, ct, onFound)) { IsBackground = true, Name = "EchoaIconLookup" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        void LookupWorker(List<string> todo, CancellationToken ct, Action<string, Bitmap, string> onFound)
        {
            var pending = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in todo) pending[e] = e;
            var completed = new List<string>();

            void Report(string exe, Bitmap bmp, string name, DateTime? mtime)
            {
                if (bmp != null)
                {
                    string png = FileFor(exe);
                    if (png != null) SavePng(bmp, png, mtime);
                }
                pending.Remove(exe);
                completed.Add(exe);
                PostToUi(() =>
                {
                    if (disposed) { bmp?.Dispose(); return; }
                    searched.Add(exe);
                    searching.Remove(exe);
                    if (bmp != null) ReplaceCached(exe, bmp);
                    if (!ct.IsCancellationRequested) onFound?.Invoke(exe, bmp, name);
                }, bmp);
            }

            try
            {
                // 1. Running processes
                if (pending.Count > 0 && !ct.IsCancellationRequested)
                {
                    var running = ScanRunningProcesses(ct);
                    foreach (var exe in pending.Keys.ToList())
                    {
                        if (ct.IsCancellationRequested) break;
                        if (!running.TryGetValue(exe, out var path)) continue;
                        if (IsWindowsApps(path)) continue; // Store apps: get crisp icon and proper name from Shell below
                        var bmp = Icons.FromExe(path, SavedPx);
                        string name = ProperNameFromFile(path, exe);
                        if (bmp != null) Report(exe, bmp, name, SafeMtime(path));
                    }
                }

                // 2. App Paths in the registry
                if (pending.Count > 0 && !ct.IsCancellationRequested)
                {
                    foreach (var exe in pending.Keys.ToList())
                    {
                        if (ct.IsCancellationRequested) break;
                        string path = LookupAppPath(exe);
                        if (path == null) continue;
                        var bmp = Icons.FromExe(path, SavedPx);
                        string name = ProperNameFromFile(path, exe);
                        if (bmp != null || name != null) Report(exe, bmp, name, SafeMtime(path));
                    }
                }

                // 3. Start menu shortcuts (.lnk)
                if (pending.Count > 0 && !ct.IsCancellationRequested)
                    ScanStartMenu(pending, ct, Report);

                // 4. Installed apps through Windows' shell (shell:AppsFolder) — covers Store apps like Photos & Media Player
                if (pending.Count > 0 && !ct.IsCancellationRequested)
                    ScanAppsFolder(pending, ct, Report);
            }
            catch (Exception ex) { Log.Crash(ex); }
            finally
            {
                bool cancelled = ct.IsCancellationRequested;
                var leftover = pending.Keys.ToList();
                PostToUi(() =>
                {
                    foreach (var exe in todo) searching.Remove(exe);
                    if (!cancelled) foreach (var exe in leftover) searched.Add(exe);
                }, null);
            }
        }

        // ------------------------------------------------------------ source 1: running processes
        static Dictionary<string, string> ScanRunningProcesses(CancellationToken ct)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Process[] procs;
            try { procs = Process.GetProcesses(); } catch { return map; }
            foreach (var p in procs)
            {
                using (p)
                {
                    if (ct.IsCancellationRequested) continue;
                    string path = Native.ProcessPath(p.Id);
                    if (string.IsNullOrEmpty(path)) continue;
                    string file = Path.GetFileName(path);
                    if (!string.IsNullOrEmpty(file) && !map.ContainsKey(file) && File.Exists(path)) map[file] = path;
                }
            }
            return map;
        }

        // ------------------------------------------------------------ source 2: App Paths registry
        static string LookupAppPath(string exe)
        {
            const string Sub = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\";
            foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                try
                {
                    using (var k = root.OpenSubKey(Sub + exe))
                    {
                        string raw = k?.GetValue(null) as string;
                        if (string.IsNullOrWhiteSpace(raw)) continue;
                        string path = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));
                        if (File.Exists(path) && string.Equals(Path.GetFileName(path), exe, StringComparison.OrdinalIgnoreCase))
                            return path;
                    }
                }
                catch { }
            }
            return null;
        }

        // ------------------------------------------------------------ source 3: Start menu shortcuts (.lnk)
        static void ScanStartMenu(Dictionary<string, string> pending, CancellationToken ct, Action<string, Bitmap, string, DateTime?> report)
        {
            var dirs = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            };
            foreach (var dir in dirs)
            {
                if (pending.Count == 0 || ct.IsCancellationRequested) return;
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                foreach (var lnk in EnumFilesSafe(dir, "*.lnk"))
                {
                    if (pending.Count == 0 || ct.IsCancellationRequested) return;
                    if (!ResolveShortcut(lnk, out string target, out string args, out string iconLoc, out int iconIdx)) continue;
                    string matchedExe = null, realPath = null;

                    string targetFile = Path.GetFileName(target ?? "");
                    if (!string.IsNullOrEmpty(targetFile) && pending.ContainsKey(targetFile) && File.Exists(target))
                    {
                        matchedExe = targetFile;
                        realPath = target;
                    }
                    else if (string.Equals(targetFile, "Update.exe", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(args))
                    {
                        // Squirrel apps (e.g. Discord): Update.exe --processStart Discord.exe
                        string startExe = ParseProcessStart(args);
                        if (!string.IsNullOrEmpty(startExe) && pending.ContainsKey(startExe))
                        {
                            string found = FindSiblingExe(Path.GetDirectoryName(target), startExe);
                            if (found != null) { matchedExe = startExe; realPath = found; }
                        }
                    }

                    if (matchedExe == null || realPath == null) continue;
                    if (IsWindowsApps(realPath)) continue;

                    var bmp = Icons.FromExe(realPath, SavedPx);
                    if (bmp == null && !string.IsNullOrEmpty(iconLoc))
                    {
                        string exp = Environment.ExpandEnvironmentVariables(iconLoc.Trim().Trim('"'));
                        if (File.Exists(exp)) bmp = Icons.FromExe(exp, SavedPx, iconIdx);
                    }
                    string name = ProperNameFromFile(realPath, matchedExe);
                    if (name == null)
                    {
                        string lnkName = Path.GetFileNameWithoutExtension(lnk)?.Trim();
                        if (!string.IsNullOrEmpty(lnkName) && lnkName.Length <= 40) name = lnkName;
                    }
                    if (bmp != null || name != null) report(matchedExe, bmp, name, SafeMtime(realPath));
                }
            }
        }

        static bool ResolveShortcut(string lnkPath, out string target, out string args, out string iconLoc, out int iconIdx)
        {
            target = args = iconLoc = null;
            iconIdx = 0;
            IShellLinkW link = null;
            try
            {
                link = (IShellLinkW)new ShellLinkCo();
                var pf = (IPersistFile)link;
                pf.Load(lnkPath, 0 /* STGM_READ */);
                var sb = new StringBuilder(1024);
                if (link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0) == 0 && sb.Length > 0) target = sb.ToString();
                sb.Clear();
                if (link.GetArguments(sb, sb.Capacity) == 0 && sb.Length > 0) args = sb.ToString();
                sb.Clear();
                if (link.GetIconLocation(sb, sb.Capacity, out iconIdx) == 0 && sb.Length > 0) iconLoc = sb.ToString();
                return !string.IsNullOrEmpty(target);
            }
            catch { return false; }
            finally { if (link != null) try { Marshal.ReleaseComObject(link); } catch { } }
        }

        static string ParseProcessStart(string args)
        {
            int idx = args.IndexOf("--processStart", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return null;
            string rest = args.Substring(idx + "--processStart".Length).TrimStart(' ', '=');
            if (rest.Length == 0) return null;
            if (rest[0] == '"') { int end = rest.IndexOf('"', 1); return end > 1 ? Path.GetFileName(rest.Substring(1, end - 1)) : null; }
            int sp = rest.IndexOf(' ');
            return Path.GetFileName(sp > 0 ? rest.Substring(0, sp) : rest);
        }

        static string FindSiblingExe(string dir, string exe)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;
            string direct = Path.Combine(dir, exe);
            if (File.Exists(direct)) return direct;
            try
            {
                foreach (var sub in Directory.GetDirectories(dir, "app-*").OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
                {
                    string p = Path.Combine(sub, exe);
                    if (File.Exists(p)) return p;
                }
            }
            catch { }
            return null;
        }

        static IEnumerable<string> EnumFilesSafe(string root, string pattern)
        {
            var stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                string dir = stack.Pop();
                string[] files;
                try { files = Directory.GetFiles(dir, pattern); } catch { continue; }
                foreach (var f in files) yield return f;
                string[] subs;
                try { subs = Directory.GetDirectories(dir); } catch { continue; }
                foreach (var s in subs) stack.Push(s);
            }
        }

        // ------------------------------------------------------------ source 4: shell:AppsFolder (Win32 + Store/MSIX apps)
        static readonly Guid BHID_EnumItems = new Guid("94f60519-2850-4924-aa5a-d15e84868039");
        const uint SIGDN_NORMALDISPLAY = 0x00000000;
        const uint SIGDN_PARENTRELATIVEPARSING = 0x80018001;

        static void ScanAppsFolder(Dictionary<string, string> pending, CancellationToken ct, Action<string, Bitmap, string, DateTime?> report)
        {
            IShellItem folder = null;
            IEnumShellItems enumerator = null;
            var manifestCache = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                Guid iidFolder = typeof(IShellItem).GUID;
                if (SHCreateItemFromParsingName("shell:AppsFolder", IntPtr.Zero, ref iidFolder, out folder) != 0 || folder == null) return;
                Guid bhid = BHID_EnumItems, iidEnum = typeof(IEnumShellItems).GUID;
                if (folder.BindToHandler(IntPtr.Zero, ref bhid, ref iidEnum, out object obj) != 0 || !(obj is IEnumShellItems en)) return;
                enumerator = en;

                while (pending.Count > 0 && !ct.IsCancellationRequested)
                {
                    if (enumerator.Next(1, out var item, out uint fetched) != 0 || fetched == 0 || item == null) break;
                    try
                    {
                        if (item.GetDisplayName(SIGDN_PARENTRELATIVEPARSING, out string rel) != 0 || string.IsNullOrEmpty(rel))
                            continue;

                        string matchedExe = null;
                        string realPath = null;
                        bool isStore = false;

                        int bang = rel.IndexOf('!');
                        if (bang > 0 && bang < rel.Length - 1)
                        {
                            // Packaged / Store app: verify exact Executable in AppxManifest.xml
                            string pfn = rel.Substring(0, bang);
                            string appId = rel.Substring(bang + 1);
                            if (TryMatchPackageExe(pfn, appId, pending, manifestCache, out string pkgExe, out string pkgExePath))
                            {
                                matchedExe = pkgExe;
                                realPath = pkgExePath;
                                isStore = true;
                            }
                        }
                        else if (rel.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        {
                            // Win32 app in AppsFolder: exact exe file name in its parsing path
                            string file = Path.GetFileName(rel);
                            if (!string.IsNullOrEmpty(file) && pending.ContainsKey(file))
                            {
                                matchedExe = file;
                                if (File.Exists(rel)) realPath = rel;
                            }
                        }

                        if (matchedExe == null) continue;

                        string displayName = null;
                        if (item.GetDisplayName(SIGDN_NORMALDISPLAY, out string dn) == 0 && !string.IsNullOrWhiteSpace(dn))
                            displayName = dn.Trim();

                        Bitmap bmp = null;
                        if (!isStore && realPath != null) bmp = Icons.FromExe(realPath, SavedPx);
                        if (bmp == null) bmp = ExtractShellBitmap(item, SavedPx);
                        if (bmp == null && realPath != null) bmp = Icons.FromExe(realPath, SavedPx);

                        if (bmp != null || displayName != null)
                            report(matchedExe, bmp, displayName, realPath != null ? SafeMtime(realPath) : (DateTime?)null);
                    }
                    finally { try { Marshal.ReleaseComObject(item); } catch { } }
                }
            }
            catch (Exception ex) { Log.Crash(ex); }
            finally
            {
                if (enumerator != null) try { Marshal.ReleaseComObject(enumerator); } catch { }
                if (folder != null) try { Marshal.ReleaseComObject(folder); } catch { }
            }
        }

        // Single-app Store lookup (used when a live Store app's icon needs saving/renewing)
        static Bitmap FindStoreIcon(string exe, out string displayName)
        {
            displayName = null;
            Bitmap found = null;
            string foundName = null;
            var pending = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [exe] = exe };
            ScanAppsFolder(pending, CancellationToken.None, (e, b, n, _) => { found = b; foundName = n; });
            displayName = foundName;
            return found;
        }

        static bool TryMatchPackageExe(string pfn, string appId, Dictionary<string, string> pending,
            Dictionary<string, Dictionary<string, string>> manifestCache, out string matchedExe, out string fullPath)
        {
            matchedExe = fullPath = null;
            if (!manifestCache.TryGetValue(pfn, out var apps))
            {
                apps = ReadPackageExecutables(pfn);
                manifestCache[pfn] = apps;
            }
            if (apps == null || apps.Count == 0) return false;
            if (!apps.TryGetValue(appId, out string exeFull))
            {
                if (apps.Count == 1) exeFull = apps.Values.First();
                else return false;
            }
            string file = Path.GetFileName(exeFull ?? "");
            if (string.IsNullOrEmpty(file) || !pending.ContainsKey(file)) return false;
            matchedExe = file;
            fullPath = File.Exists(exeFull) ? exeFull : null;
            return true;
        }

        static Dictionary<string, string> ReadPackageExecutables(string pfn)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string pkgPath = GetPackagePath(pfn);
            if (string.IsNullOrEmpty(pkgPath)) return result;
            string manifest = Path.Combine(pkgPath, "AppxManifest.xml");
            if (!File.Exists(manifest)) return result;
            try
            {
                var doc = XDocument.Load(manifest);
                foreach (var app in doc.Descendants().Where(e => e.Name.LocalName == "Application"))
                {
                    string id = (string)app.Attribute("Id");
                    string exe = (string)app.Attribute("Executable");
                    if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(exe)) continue;
                    result[id.Trim()] = Path.Combine(pkgPath, exe.Trim());
                }
            }
            catch { }
            return result;
        }

        static string GetPackagePath(string pfn)
        {
            try
            {
                uint count = 0, bufLen = 0;
                int rc = GetPackagesByPackageFamily(pfn, ref count, null, ref bufLen, IntPtr.Zero);
                if (rc != 122 /* ERROR_INSUFFICIENT_BUFFER */ || count == 0 || bufLen == 0) return null;
                var ptrs = new IntPtr[count];
                IntPtr buf = Marshal.AllocHGlobal((int)bufLen * 2);
                try
                {
                    if (GetPackagesByPackageFamily(pfn, ref count, ptrs, ref bufLen, buf) != 0 || count == 0) return null;
                    string fullName = Marshal.PtrToStringUni(ptrs[0]);
                    if (string.IsNullOrEmpty(fullName)) return null;
                    uint pathLen = 0;
                    if (GetPackagePathByFullName(fullName, ref pathLen, null) != 122 || pathLen == 0) return null;
                    var sb = new StringBuilder((int)pathLen);
                    return GetPackagePathByFullName(fullName, ref pathLen, sb) == 0 ? sb.ToString() : null;
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            catch { return null; }
        }

        // Extracts a 32bpp ARGB Bitmap from IShellItemImageFactory, preserving alpha and always freeing the HBITMAP.
        static Bitmap ExtractShellBitmap(IShellItem item, int px)
        {
            var factory = item as IShellItemImageFactory;
            if (factory == null) return null;
            IntPtr hbm = IntPtr.Zero;
            try
            {
                // SIIGBF_ICONONLY (0x04) | SIIGBF_BIGGERSIZEOK (0x01)
                int hr = factory.GetImage(new SHELL_SIZE(px, px), 0x05, out hbm);
                if (hr != 0 || hbm == IntPtr.Zero)
                    hr = factory.GetImage(new SHELL_SIZE(px, px), 0x00 /* SIIGBF_RESIZETOFIT */, out hbm);
                if (hr != 0 || hbm == IntPtr.Zero) return null;
                using (var raw = HBitmapToArgb(hbm))
                {
                    if (raw == null) return null;
                    if (raw.Width == px && raw.Height == px) return (Bitmap)raw.Clone();
                    var scaled = new Bitmap(px, px, PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(scaled))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.Clear(Color.Transparent);
                        g.DrawImage(raw, new Rectangle(0, 0, px, px));
                    }
                    return scaled;
                }
            }
            catch { return null; }
            finally { if (hbm != IntPtr.Zero) DeleteObject(hbm); }
        }

        static Bitmap HBitmapToArgb(IntPtr hbm)
        {
            if (GetObject(hbm, Marshal.SizeOf(typeof(GDI_BITMAP)), out var bm) == 0 || bm.bmWidth <= 0 || bm.bmHeight <= 0)
                return null;
            int w = bm.bmWidth, h = bm.bmHeight;
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                var bi = new BITMAPINFOHEADER
                {
                    biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER)),
                    biWidth = w,
                    biHeight = -h, // top-down
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0, // BI_RGB
                };
                IntPtr hdc = GetDC(IntPtr.Zero);
                try
                {
                    if (GetDIBits(hdc, hbm, 0, (uint)h, data.Scan0, ref bi, 0) == 0)
                    {
                        bmp.UnlockBits(data);
                        bmp.Dispose();
                        return null;
                    }
                }
                finally { ReleaseDC(IntPtr.Zero, hdc); }

                // If the source bitmap had no alpha channel (all A==0), make non-zero pixels opaque or fall back.
                bool anyAlpha = false, anyColor = false;
                unsafe
                {
                    byte* p = (byte*)data.Scan0;
                    int total = w * h;
                    for (int i = 0; i < total; i++)
                    {
                        byte b = p[0], g = p[1], r = p[2], a = p[3];
                        if (a != 0) { anyAlpha = true; break; }
                        if (r != 0 || g != 0 || b != 0) anyColor = true;
                        p += 4;
                    }
                    if (!anyAlpha && anyColor)
                    {
                        p = (byte*)data.Scan0;
                        for (int i = 0; i < total; i++) { p[3] = 255; p += 4; }
                    }
                }
                bmp.UnlockBits(data);
                return bmp;
            }
            catch
            {
                try { bmp.UnlockBits(data); } catch { }
                bmp.Dispose();
                return null;
            }
        }

        // ------------------------------------------------------------ helpers
        static bool IsWindowsApps(string path) =>
            !string.IsNullOrEmpty(path) && path.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) >= 0;

        static DateTime? SafeMtime(string path)
        {
            try { return File.GetLastWriteTimeUtc(path); } catch { return null; }
        }

        static string ProperNameFromFile(string path, string exe)
        {
            try
            {
                var v = FileVersionInfo.GetVersionInfo(path);
                string picked = AppNames.Pick(path, v.FileDescription, v.ProductName);
                string fallback = AppNames.FromFile(exe);
                return string.Equals(picked, fallback, StringComparison.OrdinalIgnoreCase) ? null : picked;
            }
            catch { return null; }
        }

        static Bitmap LoadPng(string path)
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                using (var ms = new MemoryStream(bytes))
                using (var img = Image.FromStream(ms))
                    return new Bitmap(img);
            }
            catch { return null; }
        }

        static void SavePng(Bitmap bmp, string pngPath, DateTime? sourceMtime)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(pngPath));
                string tmp = pngPath + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
                bmp.Save(tmp, ImageFormat.Png);
                if (sourceMtime.HasValue && sourceMtime.Value > DateTime.UtcNow)
                    try { File.SetLastWriteTimeUtc(tmp, sourceMtime.Value); } catch { }
                try
                {
                    if (File.Exists(pngPath)) File.Replace(tmp, pngPath, null);
                    else File.Move(tmp, pngPath);
                }
                catch
                {
                    try { File.Copy(tmp, pngPath, true); } catch { }
                    try { File.Delete(tmp); } catch { }
                }
            }
            catch { }
        }

        void ReplaceCached(string exe, Bitmap bmp)
        {
            diskChecked.Add(exe);
            if (cache.TryGetValue(exe, out var old) && !ReferenceEquals(old, bmp)) DisposeSoon(old);
            cache[exe] = bmp;
        }

        void DisposeSoon(Bitmap old)
        {
            if (old == null) return;
            try { ui.Post(_ => { try { old.Dispose(); } catch { } }, null); }
            catch { try { old.Dispose(); } catch { } }
        }

        void PostToUi(Action a, Bitmap ownedIfDropped)
        {
            try
            {
                ui.Post(_ => { try { a(); } catch (Exception ex) { Log.Crash(ex); } }, null);
            }
            catch
            {
                ownedIfDropped?.Dispose();
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            foreach (var b in cache.Values) try { b.Dispose(); } catch { }
            cache.Clear();
        }

        // ------------------------------------------------------------ P/Invoke
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, [In] ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItem ppv);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern int GetPackagesByPackageFamily(string packageFamilyName, ref uint count, [Out] IntPtr[] packageFullNames, ref uint bufferLength, IntPtr buffer);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern int GetPackagePathByFullName(string packageFullName, ref uint pathLength, [Out] StringBuilder path);

        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObject);
        [DllImport("gdi32.dll")] static extern int GetObject(IntPtr hgdiobj, int cbBuffer, out GDI_BITMAP lpvObject);
        [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint uStartScan, uint cScanLines, IntPtr lpvBits, ref BITMAPINFOHEADER lpbi, uint uUsage);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [StructLayout(LayoutKind.Sequential)]
        struct GDI_BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight;
            public ushort biPlanes, biBitCount;
            public uint biCompression, biSizeImage;
            public int biXPelsPerMeter, biYPelsPerMeter;
            public uint biClrUsed, biClrImportant;
        }
    }
}
