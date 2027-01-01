using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Echoa
{
    // Direct3D 11 and DirectComposition without a package: a COM object is a pointer to a table of functions,
    // and the slot numbers are the order the methods have in Windows' own headers. From Refill (Glass\GlassGpu.cs).
    static unsafe class Ptr
    {
        public static void* At(IntPtr o, int slot) => (*(void***)o)[slot];
        public static void Ok(int hr, string what) { if (hr < 0) throw new InvalidOperationException(what + " failed (0x" + hr.ToString("X8") + ")"); }
        public static void Free(ref IntPtr o) { if (o != IntPtr.Zero) { Marshal.Release(o); o = IntPtr.Zero; } }
        public static bool As(IntPtr o, string iid, out IntPtr got) { var id = new Guid(iid); return Marshal.QueryInterface(o, ref id, out got) >= 0; }
        public static IntPtr Need(IntPtr o, string iid) { if (!As(o, iid, out var got)) throw new InvalidOperationException("no interface " + iid); return got; }

        [DllImport("d3d11.dll")] public static extern int D3D11CreateDevice(IntPtr adapter, int driver, IntPtr software, uint flags, int[] levels, int count, int sdk, out IntPtr device, out int level, out IntPtr context);
        [DllImport("dxgi.dll")] public static extern int CreateDXGIFactory2(uint flags, ref Guid iid, out IntPtr factory);
        [DllImport("dcomp.dll")] public static extern int DCompositionCreateDevice(IntPtr dxgi, ref Guid iid, out IntPtr device);
        [DllImport("d3dcompiler_47.dll")] public static extern int D3DCompile(byte[] text, IntPtr size, IntPtr name, IntPtr defines, IntPtr include, [MarshalAs(UnmanagedType.LPStr)] string entry, [MarshalAs(UnmanagedType.LPStr)] string target, uint flags, uint flags2, out IntPtr code, out IntPtr errors);
    }

    // a texture on the graphics card
    sealed class GlassTex : IDisposable
    {
        public IntPtr Res, View, Target;
        public int W, H;
        public void Dispose() { Ptr.Free(ref View); Ptr.Free(ref Target); Ptr.Free(ref Res); }
    }

    // One graphics card and the stage's shaders on it. Made on any thread, used on the windows' one. From Refill, but the card
    // is picked (a laptop has two) and the shaders are the stage's own.
    sealed unsafe class GlassGpu : IDisposable
    {
        public const int Vecs = 1024;                    // the numbers a shader can see: groups of four
        IntPtr dev, ctx, sampler, over, consts;
        IntPtr[] shaders = new IntPtr[0];                // in the order of StageShaders.All
        public IntPtr Dxgi;
        public IntPtr Device => dev;

        [StructLayout(LayoutKind.Sequential)] struct TexDesc { public uint W, H, Mips, Count, Format, Samples, Quality, Usage, Bind, Cpu, Misc; }
        [StructLayout(LayoutKind.Sequential)] struct BufDesc { public uint Size, Usage, Bind, Cpu, Misc, Stride; }
        [StructLayout(LayoutKind.Sequential)] struct SamplerDesc { public uint Filter, U, V, W; public float Bias; public uint Aniso, Compare; public float B0, B1, B2, B3, Min, Max; }
        [StructLayout(LayoutKind.Sequential)] struct View4 { public float X, Y, W, H, Near, Far; }
        [StructLayout(LayoutKind.Sequential)] struct Map4 { public IntPtr Data; public uint Row, Depth; }
        [StructLayout(LayoutKind.Sequential)] struct Box { public uint L, T, Front, R, B, Back; }

        /// <summary>adapter: none = Windows gives the one the desktop is drawn with. bare: the device alone (a test that looks at a screen).</summary>
        public GlassGpu(IntPtr adapter, bool bare = false)
        {
            var levels = new[] { 0xb000, 0xa100, 0xa000 };
            Ptr.Ok(Ptr.D3D11CreateDevice(adapter, adapter == IntPtr.Zero ? 1 : 0, IntPtr.Zero, 0x20, levels, 3, 7, out dev, out _, out ctx), "graphics device");
            try
            {
                Dxgi = Ptr.Need(dev, "54ec77fa-1377-44e6-8c32-88fd5f44c84c");
                if (bare) return;
                shaders = Shaders(StageShaders.All);
                IntPtr s;
                var sd = new SamplerDesc { Filter = 0x14, U = 2, V = 2, W = 2, Aniso = 1, Compare = 1, Max = float.MaxValue };   // smooth, mirrored at the edge
                Ptr.Ok(((delegate* unmanaged[Stdcall]<IntPtr, SamplerDesc*, IntPtr*, int>)Ptr.At(dev, 23))(dev, &sd, &s), "sampler"); sampler = s;
                // colour already multiplied by how solid it is: new + old x (1 - new's strength)
                uint* bd = stackalloc uint[2 + 8 * 8];
                for (int i = 0; i < 2 + 8 * 8; i++) bd[i] = 0;
                bd[2] = 1; bd[3] = 2; bd[4] = 6; bd[5] = 1; bd[6] = 2; bd[7] = 6; bd[8] = 1; bd[9] = 15;
                Ptr.Ok(((delegate* unmanaged[Stdcall]<IntPtr, uint*, IntPtr*, int>)Ptr.At(dev, 20))(dev, bd, &s), "blend"); over = s;
                var b = new BufDesc { Size = Vecs * 16, Usage = 2, Bind = 4, Cpu = 0x10000 };   // rewritten for each pass
                Ptr.Ok(((delegate* unmanaged[Stdcall]<IntPtr, BufDesc*, IntPtr, IntPtr*, int>)Ptr.At(dev, 3))(dev, &b, IntPtr.Zero, &s), "numbers"); consts = s;
            }
            catch { Dispose(); throw; }
        }

        // Building the shaders takes up to a second, so what comes out is kept on disk. A kept one the card refuses is built again
        IntPtr[] Shaders((string text, string target)[] want)
        {
            var kept = ShaderStore.Load();
            var keys = want.Select(w => ShaderStore.Key(w.text, w.target)).ToArray();
            var code = new byte[want.Length][];
            Parallel.For(0, want.Length, i => { if (!kept.TryGetValue(keys[i], out code[i])) code[i] = Compile(want[i].text, want[i].target); });
            bool fresh = keys.Any(k => !kept.ContainsKey(k)) || kept.Count != want.Length;
            var made = new IntPtr[want.Length];
            try
            {
                for (int i = 0; i < want.Length; i++)
                {
                    if (kept.ContainsKey(keys[i]) && Shader(code[i], want[i].target, out made[i]) >= 0) continue;
                    if (kept.ContainsKey(keys[i])) { code[i] = Compile(want[i].text, want[i].target); fresh = true; }
                    Ptr.Ok(Shader(code[i], want[i].target, out made[i]), "shader");
                }
            }
            catch { for (int i = 0; i < made.Length; i++) Ptr.Free(ref made[i]); throw; }
            if (fresh) ShaderStore.Save(keys, code);
            return made;
        }

        int Shader(byte[] code, string target, out IntPtr made)
        {
            IntPtr s = IntPtr.Zero; int hr;
            fixed (byte* data = code) hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr*, int>)Ptr.At(dev, target[0] == 'v' ? 12 : 15))(dev, (IntPtr)data, (IntPtr)code.Length, IntPtr.Zero, &s);
            made = hr < 0 ? IntPtr.Zero : s;
            return hr;
        }

        internal static int BuiltForTest;
        static byte[] Compile(string text, string target)
        {
            Interlocked.Increment(ref BuiltForTest);
            var bytes = Encoding.ASCII.GetBytes(text);
            int hr = Ptr.D3DCompile(bytes, (IntPtr)bytes.Length, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, "main", target, 1 << 15, 0, out var code, out var err);
            string why = "";
            if (err != IntPtr.Zero) { why = Marshal.PtrToStringAnsi(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr>)Ptr.At(err, 3))(err)); Ptr.Free(ref err); }
            if (hr < 0) throw new InvalidOperationException("shader: " + why);
            try
            {
                var data = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr>)Ptr.At(code, 3))(code);
                var size = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr>)Ptr.At(code, 4))(code);
                var b = new byte[(long)size];
                Marshal.Copy(data, b, 0, b.Length);
                return b;
            }
            finally { Ptr.Free(ref code); }
        }

        // GetDeviceRemovedReason is 39 (38 is GetCreationFlags, which is never 0 here)
#pragma warning disable CS0649   // set only by the tests
        internal bool LostForTest;
#pragma warning restore CS0649
        public bool Lost => LostForTest || dev == IntPtr.Zero || ((delegate* unmanaged[Stdcall]<IntPtr, int>)Ptr.At(dev, 39))(dev) != 0;

        public GlassTex Make(int w, int h, bool target)
        {
            var t = new GlassTex { W = w, H = h };
            var d = new TexDesc { W = (uint)w, H = (uint)h, Mips = 1, Count = 1, Format = 87, Samples = 1, Bind = target ? 40u : 8u };
            try
            {
                IntPtr p;
                Ptr.Ok(((delegate* unmanaged[Stdcall]<IntPtr, TexDesc*, IntPtr, IntPtr*, int>)Ptr.At(dev, 5))(dev, &d, IntPtr.Zero, &p), "texture"); t.Res = p;
                Ptr.Ok(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, IntPtr*, int>)Ptr.At(dev, 7))(dev, t.Res, IntPtr.Zero, &p), "texture view"); t.View = p;
                if (target) { Ptr.Ok(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, IntPtr*, int>)Ptr.At(dev, 9))(dev, t.Res, IntPtr.Zero, &p), "texture target"); t.Target = p; }
                return t;
            }
            catch { t.Dispose(); throw; }
        }

        // a drawn picture into its place in a texture
        public void Upload(GlassTex t, Point at, Bitmap b)
        {
            var bits = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                var box = new Box { L = (uint)at.X, T = (uint)at.Y, R = (uint)(at.X + b.Width), B = (uint)(at.Y + b.Height), Back = 1 };
                ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, Box*, IntPtr, uint, uint, void>)Ptr.At(ctx, 48))(ctx, t.Res, 0, &box, bits.Scan0, (uint)bits.Stride, 0);
            }
            finally { b.UnlockBits(bits); }
        }

        public void Copy(IntPtr from, Rectangle r, IntPtr to, int x, int y)
        {
            if (r.Width < 1 || r.Height < 1) return;
            var box = new Box { L = (uint)r.X, T = (uint)r.Y, R = (uint)r.Right, B = (uint)r.Bottom, Back = 1 };
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, uint, IntPtr, uint, Box*, void>)Ptr.At(ctx, 46))(ctx, to, 0, (uint)x, (uint)y, 0, from, 0, &box);
        }

        public void Clear(GlassTex t) { float* z = stackalloc float[4]; z[0] = z[1] = z[2] = z[3] = 0; ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, float*, void>)Ptr.At(ctx, 50))(ctx, t.Target, z); }

        // ------------------------------------------------------------ drawing
        void Numbers(float[] c, int vecs)
        {
            Map4 m;
            Ptr.Ok(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int, uint, Map4*, int>)Ptr.At(ctx, 14))(ctx, consts, 0, 4, 0, &m), "map");
            Marshal.Copy(c, 0, m.Data, Math.Min(c.Length, vecs * 4));
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)Ptr.At(ctx, 15))(ctx, consts, 0);
        }

        void Aim(GlassTex to, Rectangle at, IntPtr vs, IntPtr ps, bool blend, int strip, GlassTex a, GlassTex b)
        {
            IntPtr* v = stackalloc IntPtr[2]; v[0] = v[1] = IntPtr.Zero;
            var views = (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void>)Ptr.At(ctx, 8);
            views(ctx, 0, 2, v);   // a texture can't be read and drawn on at once: let go of the last ones first
            IntPtr rt = to.Target, cb = consts, sm = sampler;
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, IntPtr, void>)Ptr.At(ctx, 33))(ctx, 1, &rt, IntPtr.Zero);
            v[0] = a?.View ?? IntPtr.Zero; v[1] = b?.View ?? IntPtr.Zero;
            views(ctx, 0, 2, v);
            var vp = new View4 { X = at.X, Y = at.Y, W = at.Width, H = at.Height, Far = 1 };
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, View4*, void>)Ptr.At(ctx, 44))(ctx, 1, &vp);
            ((delegate* unmanaged[Stdcall]<IntPtr, int, void>)Ptr.At(ctx, 24))(ctx, strip);
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, uint, void>)Ptr.At(ctx, 11))(ctx, vs, IntPtr.Zero, 0);
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, uint, void>)Ptr.At(ctx, 9))(ctx, ps, IntPtr.Zero, 0);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void>)Ptr.At(ctx, 7))(ctx, 0, 1, &cb);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void>)Ptr.At(ctx, 16))(ctx, 0, 1, &cb);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void>)Ptr.At(ctx, 10))(ctx, 0, 1, &sm);
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, float*, uint, void>)Ptr.At(ctx, 35))(ctx, blend ? over : IntPtr.Zero, null, 0xffffffff);
        }

        /// <summary>One shader over a rectangle of the target. c: the numbers it sees, vecs: how many groups of four of them count.</summary>
        public void Run(StageShaders.Full what, GlassTex to, Rectangle at, bool blend, float[] c, int vecs, GlassTex a = null, GlassTex b = null)
        {
            if (at.Width < 1 || at.Height < 1) return;
            Numbers(c, vecs);
            Aim(to, at, shaders[0], shaders[3 + (int)what], blend, 4, a, b);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, void>)Ptr.At(ctx, 13))(ctx, 3, 0);
        }

        /// <summary>Many small pieces in one call: sprites, or lenses.</summary>
        public void Many(bool drops, GlassTex to, int count, float[] c, int vecs, GlassTex a, GlassTex b)
        {
            if (count < 1) return;
            Numbers(c, vecs);
            Aim(to, new Rectangle(0, 0, to.W, to.H), shaders[drops ? 2 : 1], shaders[drops ? 8 : 7], true, 5, a, b);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint, uint, void>)Ptr.At(ctx, 21))(ctx, 4, (uint)count, 0, 0);
        }

        // back to the processor: slow, only for checking what was drawn
        public Bitmap Read(GlassTex t, Rectangle r)
        {
            var d = new TexDesc { W = (uint)r.Width, H = (uint)r.Height, Mips = 1, Count = 1, Format = 87, Samples = 1, Usage = 3, Cpu = 0x20000 };
            IntPtr p;
            Ptr.Ok(((delegate* unmanaged[Stdcall]<IntPtr, TexDesc*, IntPtr, IntPtr*, int>)Ptr.At(dev, 5))(dev, &d, IntPtr.Zero, &p), "read back");
            try
            {
                Copy(t.Res, r, p, 0, 0);
                Map4 m;
                Ptr.Ok(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int, uint, Map4*, int>)Ptr.At(ctx, 14))(ctx, p, 0, 1, 0, &m), "map");
                var b = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppRgb);
                var bits = b.LockBits(new Rectangle(0, 0, r.Width, r.Height), ImageLockMode.WriteOnly, b.PixelFormat);
                for (int y = 0; y < r.Height; y++) Buffer.MemoryCopy((byte*)m.Data + y * m.Row, (byte*)bits.Scan0 + y * bits.Stride, bits.Stride, r.Width * 4);
                b.UnlockBits(bits);
                ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)Ptr.At(ctx, 15))(ctx, p, 0);
                return b;
            }
            finally { Ptr.Free(ref p); }
        }

        public void Dispose()
        {
            Ptr.Free(ref consts); Ptr.Free(ref over); Ptr.Free(ref sampler);
            for (int i = 0; i < shaders.Length; i++) Ptr.Free(ref shaders[i]);
            Ptr.Free(ref Dxgi); Ptr.Free(ref ctx); Ptr.Free(ref dev);
        }
    }

    // the built shaders, in one file: a mark, a checksum of the rest, then each one under a hash of its text and target.
    // Anything wrong with the file and it is as if there were none
    static class ShaderStore
    {
        const int Mark = 0x31534745;
        internal static string FilePath => Path.Combine(Log.DirOverride ?? Settings.Dir, "glass-shaders.bin");
        public static string Key(string text, string target) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(target + "\n" + text))); }

        public static Dictionary<string, byte[]> Load()
        {
            var got = new Dictionary<string, byte[]>();
            try
            {
                if (!File.Exists(FilePath) || new FileInfo(FilePath).Length > 4 << 20) return got;
                var all = File.ReadAllBytes(FilePath);
                if (all.Length < 40 || BitConverter.ToInt32(all, 0) != Mark) return got;
                using (var h = SHA256.Create()) if (!h.ComputeHash(all, 36, all.Length - 36).SequenceEqual(all.Skip(4).Take(32))) return got;
                using (var r = new BinaryReader(new MemoryStream(all, 36, all.Length - 36)))
                    for (int n = r.ReadInt32(); n > 0; n--) { string key = r.ReadString(); got[key] = r.ReadBytes(r.ReadInt32()); }
            }
            catch { got.Clear(); }      // built again
            return got;
        }

        // written beside it and then swapped in
        public static void Save(string[] keys, byte[][] code)
        {
            string tmp = FilePath + "." + System.Diagnostics.Process.GetCurrentProcess().Id + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var body = new MemoryStream();
                var w = new BinaryWriter(body);
                w.Write(keys.Length);
                for (int i = 0; i < keys.Length; i++) { w.Write(keys[i]); w.Write(code[i].Length); w.Write(code[i]); }
                w.Flush();
                var all = body.ToArray();
                using (var h = SHA256.Create())
                using (var f = new BinaryWriter(File.Create(tmp))) { f.Write(Mark); f.Write(h.ComputeHash(all)); f.Write(all); }
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
            }
            catch { try { File.Delete(tmp); } catch { } }      // only kept to save time
        }
    }

    // The graphics cards in use, one for each that drives a screen with a window of ours. Making one takes from a tenth of a
    // second to nearly two, so it is done off the windows' thread; until it is there the windows paint themselves.
    static class GlassCards
    {
        static readonly Dictionary<long, GlassGpu> here = new Dictionary<long, GlassGpu>();
        static readonly Dictionary<long, Task<GlassGpu>> making = new Dictionary<long, Task<GlassGpu>>();
        static readonly List<DateTime> losses = new List<DateTime>();
        public static bool Broken { get; private set; }      // too many losses: solid colours until Echoa starts again
        /// <summary>A card is ready: windows that wait for it can go on the glass.</summary>
        public static event Action Came;
        public static bool Any => here.Count > 0;
        internal static int MadeOnForTest;
        internal static Action SlowForTest;

        public static void Begin(long id)
        {
            if (Broken || here.ContainsKey(id) || making.ContainsKey(id)) return;
            var t = making[id] = Task.Run(() =>
            {
                MadeOnForTest = Thread.CurrentThread.ManagedThreadId;
                SlowForTest?.Invoke();
                if (losses.Count > 0) Thread.Sleep(1000);       // just lost: the driver is still starting again
                var a = Adapters.Open(id);
                try { return new GlassGpu(a); } finally { Ptr.Free(ref a); }
            });
            // a thread without messages (some tests) asks for it itself
            if (SynchronizationContext.Current is System.Windows.Forms.WindowsFormsSynchronizationContext ui)
                t.ContinueWith(_ => { try { ui.Post(x => Log.Safe(() => Take(id, t)), null); } catch { } });
        }

        /// <summary>This card, if it is there. Never waits: a null sets it going, and Came says when it is.</summary>
        public static GlassGpu Get(long id)
        {
            if (here.TryGetValue(id, out var g)) return g;
            Begin(id);
            return making.TryGetValue(id, out var t) && t.IsCompleted ? Take(id, t) : null;
        }

        /// <summary>Waits for it. Only for tests and tools.</summary>
        public static GlassGpu Wait(long id)
        {
            var g = Get(id);
            if (g != null || !making.TryGetValue(id, out var t)) return g;
            try { t.Wait(); } catch (AggregateException) { }      // Take says what went wrong
            return Take(id, t);
        }

        static GlassGpu Take(long id, Task<GlassGpu> t)
        {
            if (!making.TryGetValue(id, out var now) || now != t) return here.TryGetValue(id, out var had) ? had : null;
            making.Remove(id);
            try { var g = t.GetAwaiter().GetResult(); here[id] = g; }
            catch (Exception ex) { Lost(ex); Begin(id); return null; }
            Came?.Invoke();
            return here.TryGetValue(id, out var got) ? got : null;
        }

        // more than two in ten minutes: something is really wrong. One now and then (sleep, a new driver, another card) isn't
        internal static bool TooMany(List<DateTime> times, DateTime now)
        {
            times.RemoveAll(t => now - t > TimeSpan.FromMinutes(10));
            times.Add(now);
            return times.Count > 2;
        }

        /// <summary>A card was reset or taken away, or couldn't be made. The stages on it are gone already.</summary>
        public static void Lost(Exception ex)
        {
            Log.Note("glass on the graphics card: " + ex.GetType().Name + " " + ex.Message);
            if (TooMany(losses, DateTime.UtcNow)) Broken = true;
            foreach (var id in here.Where(c => c.Value.Lost || Broken).Select(c => c.Key).ToList()) { here[id].Dispose(); here.Remove(id); }
        }

        internal static void ResetLossesForTest() { losses.Clear(); Broken = false; }
        internal static void ResetForTest() { foreach (var g in here.Values) g.Dispose(); here.Clear(); making.Clear(); losses.Clear(); Broken = false; }
    }
}
