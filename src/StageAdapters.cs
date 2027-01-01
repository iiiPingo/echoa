using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Echoa
{
    // Which graphics card drives which screen (a laptop can have two). Kept until the screens change.
    static unsafe class Adapters
    {
        sealed class Card { public long Id; public readonly List<IntPtr> Screens = new List<IntPtr>(); }
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, int orElse);
        static List<Card> cards;
        public static long? ForTest;

        /// <summary>The screens may be other ones now.</summary>
        public static void Forget() => cards = null;

        /// <summary>The card behind this window's screen (of no window: the main screen); 0 leaves the choice to Windows.</summary>
        public static long For(IntPtr window)
        {
            if (ForTest != null) return ForTest.Value;
            if (cards == null)
            {
                var found = new List<Card>();
                try { Each((a, id) => { found.Add(Screens(a, id)); return false; }); } catch (Exception ex) { Log.Note("graphics cards: " + ex.Message); }
                cards = found;
            }
            var screen = MonitorFromWindow(window, 1);
            return cards.Find(c => c.Screens.Contains(screen))?.Id ?? 0;
        }

        /// <summary>The card with this number, or none. The caller frees it. Any thread.</summary>
        public static IntPtr Open(long want)
        {
            var got = IntPtr.Zero;
            if (want != 0) Each((a, id) => { if (id != want) return false; Marshal.AddRef(a); got = a; return true; });
            return got;
        }

        internal static List<long> AllForTest() { var ids = new List<long>(); Each((a, id) => { ids.Add(id); return false; }); return ids; }

        // look at every card until one is the one
        static void Each(Func<IntPtr, long, bool> look)
        {
            var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
            Ptr.Ok(Ptr.CreateDXGIFactory2(0, ref iid, out var factory), "graphics cards");
            try
            {
                bool done = false; IntPtr a;
                for (uint i = 0; !done && ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Ptr.At(factory, 7))(factory, i, &a) >= 0; i++)
                    try
                    {
                        // DXGI_ADAPTER_DESC: a name of 128 letters, four numbers, three sizes, then the number Windows knows it by
                        var desc = new byte[256 + 16 + 3 * IntPtr.Size + 8];
                        int hr; fixed (byte* p = desc) hr = ((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Ptr.At(a, 8))(a, p);
                        done = look(a, hr < 0 ? 0 : BitConverter.ToInt64(desc, desc.Length - 8));
                    }
                    finally { Marshal.Release(a); }
            }
            finally { Ptr.Free(ref factory); }
        }

        static Card Screens(IntPtr adapter, long id)
        {
            var c = new Card { Id = id }; IntPtr o;
            for (uint i = 0; ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Ptr.At(adapter, 7))(adapter, i, &o) >= 0; i++)
            {
                // DXGI_OUTPUT_DESC: a name of 32 letters, its place, attached, turned, then the screen
                var desc = new byte[64 + 16 + 8 + IntPtr.Size];
                int hr; fixed (byte* p = desc) hr = ((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Ptr.At(o, 7))(o, p);
                if (hr >= 0) c.Screens.Add((IntPtr)(IntPtr.Size == 8 ? BitConverter.ToInt64(desc, 88) : BitConverter.ToInt32(desc, 88)));
                Marshal.Release(o);
            }
            return c;
        }
    }
}
