using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Echoa
{
    // Words the glass needs help with: a text box's own, and lines with Arabic in them. Both are laid out by Uniscribe, the
    // part of Windows that text boxes use too, so order, widths and joined letters are always Windows' own.
    static class Ink
    {
        /// <summary>White on black, turned into white that is as see-through as it was dark. From Refill (GlassPen.Whiten).</summary>
        public static Bitmap Whiten(Bitmap b)
        {
            var to = new Bitmap(b.Width, b.Height, PixelFormat.Format32bppPArgb);
            var all = new Rectangle(0, 0, b.Width, b.Height);
            var from = b.LockBits(all, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            var into = to.LockBits(all, ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            var row = new int[b.Width];
            for (int y = 0; y < b.Height; y++)
            {
                Marshal.Copy(from.Scan0 + y * from.Stride, row, 0, row.Length);
                for (int x = 0; x < row.Length; x++) { int v = row[x], m = ((v & 255) + (v >> 8 & 255) + (v >> 16 & 255)) / 3; row[x] = m << 24 | m << 16 | m << 8 | m; }
                Marshal.Copy(row, 0, into.Scan0 + y * into.Stride, row.Length);
            }
            b.UnlockBits(from); to.UnlockBits(into);
            return to;
        }
    }

    // One line with right to left words in it. Windows says which pieces it has and where each goes; the Arabic ones are drawn
    // in the Arabic font, because Echoa's own has no such letters.
    static class ArabicLine
    {
        struct Piece { public string Text; public bool Arabic, Back; public int X, W; }      // Back: it reads right to left
        sealed class Line { public readonly List<Piece> Pieces = new List<Piece>(); public int Width; public bool Back; }
        static readonly Dictionary<(string, string, float, bool, int), Line> kept = new Dictionary<(string, string, float, bool, int), Line>();
        const TextFormatFlags Plain = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        // Hebrew and Arabic, and their older ready-made shapes
        static bool Backward(char c) => c >= 0x590 && c < 0x900 || c >= 0xFB1D && c < 0xFE00 || c >= 0xFE70 && c < 0xFEFF;
        static bool Arabic(char c) => Backward(c) && (c >= 0x600 && c < 0xFB00 || c >= 0xFB50);
        public static bool In(string t) => !string.IsNullOrEmpty(t) && t.Any(Backward);

        static Line Lay(string t, Font own, Font arabic)
        {
            var line = new Line { Back = Backward(t.FirstOrDefault(char.IsLetter)) };
            var items = new Item[t.Length + 2]; var control = 0; var state = (ushort)(line.Back ? 1 : 0);
            if (ScriptItemize(t, t.Length, items.Length, ref control, ref state, items, out int n) != 0) { items[0] = default; items[1].At = t.Length; n = 1; }
            var levels = new byte[n]; var order = new int[n]; var places = new int[n];
            for (int i = 0; i < n; i++) { levels[i] = (byte)(items[i].State & 31); order[i] = i; }
            ScriptLayout(n, levels, order, places);
            foreach (int i in order)
            {
                var p = new Piece { Text = t.Substring(items[i].At, items[i + 1].At - items[i].At), Back = (levels[i] & 1) == 1, X = line.Width };
                p.Arabic = p.Text.Any(Arabic) || p.Back && p.Text.Trim().Length == 0;
                // measured between two letters: spaces at an end would not count
                var f = p.Arabic ? arabic : own; var flags = Plain | (p.Back ? TextFormatFlags.RightToLeft : 0);
                p.W = p.Text.Trim().Length == 0 ? Wide("." + p.Text + ".", f, Plain) - Wide("..", f, Plain) : Wide(p.Text, f, flags);
                line.Width += p.W;
                line.Pieces.Add(p);
            }
            return line;
        }
        static int Wide(string t, Font f, TextFormatFlags flags) => TextRenderer.MeasureText(Glaze.Nowhere, t, f, new Size(int.MaxValue, int.MaxValue), flags).Width;

        static Font ArabicFor(Font f) => Theme.UiArabicPx(f.Unit == GraphicsUnit.Pixel ? f.Size : f.SizeInPoints * Glaze.Nowhere.DpiY / 72, f.Bold);

        static Line Get(string t, Font f, int room)
        {
            var key = (t, f.Name, f.Size, f.Bold, room);
            if (kept.TryGetValue(key, out var line)) return line;
            var ar = ArabicFor(f);
            line = Lay(t, f, ar);
            if (line.Width > room)
            {
                // the longest beginning that fits with its dots, never half a letter
                bool back = line.Back; int fits = 0, not = t.Length;
                while (not - fits > 1) { int mid = (fits + not) / 2; if (Lay(Cut(t, mid), f, ar).Width <= room) fits = mid; else not = mid; }
                line = Lay(Cut(t, fits), f, ar); line.Back = back;
            }
            if (kept.Count > 500) kept.Clear();
            return kept[key] = line;
        }
        static string Cut(string t, int n) => t.Substring(0, n > 0 && char.IsHighSurrogate(t[n - 1]) ? n - 1 : n).TrimEnd() + "\u2026";

        public static int Width(string t, Font f) => Get(t, f, int.MaxValue).Width;

        /// <summary>The line in white, as wide as its picture (2 pixels free at each side); cut with dots when it has to be.</summary>
        public static Bitmap Draw(string t, Font f, Size size)
        {
            var line = Get(t, f, size.Width - 4); var ar = ArabicFor(f);
            using (var b = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppRgb))
            {
                using (var g = Graphics.FromImage(b))
                {
                    g.Clear(Color.Black);
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    int from = line.Back ? Math.Max(2, size.Width - 2 - line.Width) : 2;
                    foreach (var p in line.Pieces)
                        TextRenderer.DrawText(g, p.Text, p.Arabic ? ar : f, new Rectangle(from + p.X, 0, p.W, size.Height), Color.White, Plain | TextFormatFlags.VerticalCenter | TextFormatFlags.NoClipping | (p.Back ? TextFormatFlags.Right | TextFormatFlags.RightToLeft : 0));
                }
                return Ink.Whiten(b);
            }
        }

        [StructLayout(LayoutKind.Sequential)] struct Item { public int At; public ushort Script, State; }
        [DllImport("usp10.dll", CharSet = CharSet.Unicode)] static extern int ScriptItemize(string text, int length, int most, ref int control, ref ushort state, [Out] Item[] items, out int count);
        [DllImport("usp10.dll")] static extern int ScriptLayout(int count, byte[] levels, [Out] int[] order, [Out] int[] places);
    }

    // A real text box, out of sight, as it looks on the glass: its letters, the marked part and its caret. Typing, clicking,
    // the clipboard and undo are all the box's own. From Refill (GlassHost.Words).
    sealed class StageField : IDisposable
    {
        readonly TextBox box;
        readonly StagePicture ink = new StagePicture();
        string shown;

        public StageField(TextBox b, Action wake)
        {
            box = b;
            EventHandler any = (o, e) => wake(); KeyEventHandler key = (o, e) => wake(); MouseEventHandler hand = (o, e) => wake();
            b.TextChanged += any; b.GotFocus += any; b.LostFocus += any; b.KeyDown += key; b.KeyUp += key; b.MouseDown += hand; b.MouseUp += hand;
            b.MouseMove += (o, e) => { if (e.Button != MouseButtons.None) wake(); };
        }

        public static int Tall(Font f) => EditLine.LineHeight(f);

        /// <summary>at: where the box is, on the stage.</summary>
        public void Compose(StageFrame f, StageLayer l, string key, RectangleF at, float alpha, float u)
        {
            if (!box.IsHandleCreated || at.Width < 4 || alpha < .01f) return;
            string text = box.Text;
            var line = EditLine.Of(box, text);
            int from = line.From(box), tall = Tall(box.Font), y = text.Length == 0 ? 0 : box.GetPositionFromCharIndex(0).Y, w = Math.Min(2000, (int)Math.Ceiling(at.Width));
            void Shape(RectangleF r, float round, Color c) => l.Sprites.Add(new StageSprite { Tint = Color.FromArgb(255, c), At = r, Clip = r, ClipRadius = round, Alpha = alpha * c.A / 255 });
            if (box.Focused && box.SelectionLength > 0)
                foreach (var (left, right) in line.Marked(box.SelectionStart, box.SelectionLength))
                {
                    var m = RectangleF.Intersect(RectangleF.FromLTRB(at.X + from + left - u, at.Y + y - u, at.X + from + right + u, at.Y + y + tall + u), RectangleF.Inflate(at, 2 * u, 2 * u));
                    if (m.Width > 0) Shape(m, 5 * u, Color.FromArgb(92, Theme.Wash));
                }
            if (text.Length > 0)
            {
                string now = text + "\n" + from + "|" + w + "|" + box.Font.Name + box.Font.Size;
                if (now != shown) { using (var letters = line.Letters(from, w, tall + 2)) ink.Show(Ink.Whiten(letters)); shown = now; }
                l.Sprites.Add(new StageSprite { Of = ink, Tint = Theme.Text, At = new RectangleF((float)Math.Round(at.X), (float)Math.Round(at.Y + y), w, tall + 2), Clip = at, Alpha = alpha });
            }
            if (box.Focused && box.SelectionLength == 0)
            {
                // where it is in the line: the edge of the letter before it
                int i = box.SelectionStart, x = from + line.Caret(i);
                float cx = f.S(key + "cx", x, 60, 1);
                if (cx >= -2 && cx <= at.Width + 2) Shape(new RectangleF(at.X + cx - .5f * u, at.Y + y, 1.7f * u, tall), .8f * u, Theme.Text);
            }
        }

        public void Dispose() => ink.Dispose();
    }

    // One line of a text box as Windows itself lays it out (Uniscribe, which the edit control uses), so the letters the glass
    // draws, the marked part, the caret and the letter a click lands on all come from one measure. Any other way of measuring
    // comes out a few pixels wider or narrower, and Arabic runs the other way. From Refill (Glass\EditLine.cs).
    sealed class EditLine
    {
        static readonly ConditionalWeakTable<TextBoxBase, EditLine> last = new ConditionalWeakTable<TextBoxBase, EditLine>();
        readonly string text;
        readonly IntPtr font;
        readonly int[] near, far;   // where each letter starts and ends; in Arabic the end is left of the start
        public readonly int Width, Height;

        public static EditLine Of(TextBoxBase box, string text)
        {
            var hf = SendMessage(box.Handle, 0x31, IntPtr.Zero, IntPtr.Zero);   // WM_GETFONT: the very font the control has
            if (last.TryGetValue(box, out var had))
            {
                if (had.text == text && had.font == hf) return had;
                last.Remove(box);
            }
            var l = new EditLine(text, hf);
            last.Add(box, l);
            return l;
        }

        EditLine(string text, IntPtr font)
        {
            this.text = text; this.font = font; near = new int[text.Length]; far = new int[text.Length];
            int w = 0, h = 0;
            On(1, 1, (dc, _) =>
            {
                h = GetTextMetrics(dc, out var tm) ? tm.Height : 0;
                With(dc, ssa =>
                {
                    for (int i = 0; i < text.Length; i++) { ScriptStringCPtoX(ssa, i, false, out near[i]); ScriptStringCPtoX(ssa, i, true, out far[i]); }
                    var size = ScriptString_pSize(ssa);
                    if (size != IntPtr.Zero) w = Marshal.ReadInt32(size);
                });
            });
            Width = w; Height = h;
        }

        // where the line starts in the text box, from where Windows has the first letter (left of the box once it has scrolled)
        public int From(TextBoxBase box) => text.Length == 0 ? 0 : box.GetPositionFromCharIndex(0).X - near[0];

        /// <summary>Where the caret stands before letter i.</summary>
        public int Caret(int i) => text.Length == 0 ? 0 : i < text.Length ? near[Math.Max(0, i)] : far[text.Length - 1];

        // the marked letters as pieces from left to right: one, or a few where Arabic and Latin letters meet
        public List<(int l, int r)> Marked(int at, int count)
        {
            var bits = new List<(int l, int r)>();
            foreach (var b in Enumerable.Range(at, Math.Max(0, Math.Min(count, text.Length - at))).Select(i => (l: Math.Min(near[i], far[i]), r: Math.Max(near[i], far[i]))).Where(b => b.r > b.l).OrderBy(b => b.l))
            {
                if (bits.Count > 0 && b.l <= bits[bits.Count - 1].r + 1) bits[bits.Count - 1] = (bits[bits.Count - 1].l, Math.Max(bits[bits.Count - 1].r, b.r));
                else bits.Add(b);
            }
            return bits;
        }

        // the letters, white on black, for the part of the line that shows
        public Bitmap Letters(int from, int w, int h)
        {
            Bitmap b = null;
            On(w, h, (dc, bmp) =>
            {
                SetTextColor(dc, 0xFFFFFF); SetBkMode(dc, 1);
                With(dc, ssa => ScriptStringOut(ssa, from, 0, 0, IntPtr.Zero, 0, 0, false));
                GdiFlush();
                b = Image.FromHbitmap(bmp);
            });
            return b;
        }

        // the height of a line in this font as a text box has it (its caret is as tall)
        static readonly Dictionary<(string, float, FontStyle), int> tall = new Dictionary<(string, float, FontStyle), int>();
        public static int LineHeight(Font f)
        {
            var key = (f.Name, f.SizeInPoints, f.Style);
            lock (tall) if (tall.TryGetValue(key, out int had)) return had;
            int h = f.Height;
            if (Environment.OSVersion.Platform == PlatformID.Win32NT)
            {
                var hf = f.ToHfont(); var dc = CreateCompatibleDC(IntPtr.Zero); var old = SelectObject(dc, hf);
                if (GetTextMetrics(dc, out var tm)) h = tm.Height;
                SelectObject(dc, old); DeleteDC(dc); DeleteObject(hf);
            }
            lock (tall) tall[key] = h;
            return h;
        }

        void On(int w, int h, Action<IntPtr, IntPtr> draw)
        {
            IntPtr dc = CreateCompatibleDC(IntPtr.Zero), bmp = IntPtr.Zero, oldB = IntPtr.Zero, oldF = IntPtr.Zero;
            try
            {
                using (var b = new Bitmap(w, h, PixelFormat.Format32bppRgb)) bmp = b.GetHbitmap(Color.Black);
                oldB = SelectObject(dc, bmp); oldF = SelectObject(dc, font);
                draw(dc, bmp);
            }
            finally { if (oldF != IntPtr.Zero) SelectObject(dc, oldF); if (oldB != IntPtr.Zero) SelectObject(dc, oldB); DeleteDC(dc); if (bmp != IntPtr.Zero) DeleteObject(bmp); }
        }

        void With(IntPtr dc, Action<IntPtr> use)
        {
            if (text.Length == 0) return;
            IntPtr ssa = IntPtr.Zero;
            // fMergeNeutralItems: a dot or a dash stays with the word beside it, so the two are fitted to each other ("W.")
            int control = 1 << 24;
            // SSA_GLYPHS | SSA_FALLBACK | SSA_LINK: letters the font doesn't have come from another one, as in the control
            if (ScriptStringAnalyse(dc, text, text.Length, text.Length * 3 / 2 + 16, -1, 0x80 | 0x20 | 0x1000, 0, ref control, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref ssa) != 0) return;
            try { use(ssa); } finally { ScriptStringFree(ref ssa); }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct TM { public int Height, Ascent, Descent, Internal, External, Ave, Max, Weight, Overhang, AspectX, AspectY; public char First, Last, Default, Break; public byte Italic, Under, Struck, Pitch, Charset; }
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern bool GetTextMetrics(IntPtr dc, out TM tm);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] static extern int SetTextColor(IntPtr dc, int c);
        [DllImport("gdi32.dll")] static extern int SetBkMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")] static extern bool GdiFlush();
        [DllImport("usp10.dll", CharSet = CharSet.Unicode)] static extern int ScriptStringAnalyse(IntPtr dc, string s, int len, int glyphs, int charset, int flags, int width, ref int control, IntPtr state, IntPtr dx, IntPtr tab, IntPtr inClass, ref IntPtr ssa);
        [DllImport("usp10.dll")] static extern int ScriptStringCPtoX(IntPtr ssa, int at, bool trailing, out int x);
        [DllImport("usp10.dll")] static extern int ScriptStringOut(IntPtr ssa, int x, int y, int options, IntPtr rect, int selMin, int selMax, bool disabled);
        [DllImport("usp10.dll")] static extern IntPtr ScriptString_pSize(IntPtr ssa);
        [DllImport("usp10.dll")] static extern int ScriptStringFree(ref IntPtr ssa);
    }
}
