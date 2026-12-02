// Part of Echoa, GPL-3.0. The Shazam signature and request are ported from SongRec
// (https://github.com/marin-m/SongRec, GPL-3.0, by marin-m).
using System;
using System.Collections.Generic;
using System.IO;

namespace Echoa
{
    // Shazam's audio signature: spectral peaks of 16 kHz mono audio in four frequency bands, packed in
    // Shazam's binary format. The peak picking, constants and format follow SongRec
    // (github.com/marin-m/SongRec, fingerprinting/algorithm.rs and signature_format.rs).
    struct ShazamPeak
    {
        public int Pass;        // FFT pass number (one pass per 128 samples, 8 ms)
        public int Magnitude;   // log magnitude, 16 bits
        public int Bin;         // corrected frequency bin x 64, 16 bits
    }

    sealed class ShazamSignature
    {
        public const string UriPrefix = "data:audio/vnd.shazam.sig;base64,";
        public int SampleRate = 16000;
        public int Samples;
        public readonly List<ShazamPeak>[] Bands = { new List<ShazamPeak>(), new List<ShazamPeak>(), new List<ShazamPeak>(), new List<ShazamPeak>() };

        public int PeakCount { get { int n = 0; foreach (var b in Bands) n += b.Count; return n; } }
        public int SampleMs => (int)(Samples / (float)SampleRate * 1000f);

        // ------------------------------------------------------------ the binary format
        public byte[] Encode()
        {
            int rateId;
            switch (SampleRate)
            {
                case 8000: rateId = 1; break;
                case 11025: rateId = 2; break;
                case 16000: rateId = 3; break;
                case 32000: rateId = 4; break;
                case 44100: rateId = 5; break;
                case 48000: rateId = 6; break;
                default: throw new InvalidOperationException("unsupported sample rate " + SampleRate);
            }
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);   // little-endian
            w.Write(0xcafe2580u);            // magic 1
            w.Write(0u);                     // CRC-32 of everything after the first 8 bytes (written last)
            w.Write(0u);                     // size minus the 48-byte header (written last)
            w.Write(0x94119c00u);            // magic 2
            w.Write(0u); w.Write(0u); w.Write(0u);
            w.Write((uint)rateId << 27);
            w.Write(0u); w.Write(0u);
            w.Write((uint)(Samples + (int)(SampleRate * 0.24f)));
            w.Write((uint)((15 << 19) + 0x40000));
            w.Write(0x40000000u);
            w.Write(0u);                     // size minus header again (written last)
            for (int band = 0; band < 4; band++)
            {
                var peaks = Bands[band];
                if (peaks.Count == 0) continue;
                var pm = new MemoryStream();
                var pw = new BinaryWriter(pm);
                int pass = 0;
                foreach (var p in peaks)
                {
                    if (p.Pass < pass) throw new InvalidOperationException("peaks out of order");
                    if (p.Pass - pass >= 255)
                    {
                        pw.Write((byte)0xff);
                        pw.Write((uint)p.Pass);
                        pass = p.Pass;
                    }
                    pw.Write((byte)(p.Pass - pass));
                    pw.Write((ushort)p.Magnitude);
                    pw.Write((ushort)p.Bin);
                    pass = p.Pass;
                }
                pw.Flush();
                byte[] data = pm.ToArray();
                w.Write((uint)(0x60030040 + band));
                w.Write((uint)data.Length);
                w.Write(data);
                for (int i = 0; i < (4 - data.Length % 4) % 4; i++) w.Write((byte)0);
            }
            w.Flush();
            byte[] buf = ms.ToArray();
            uint size = (uint)(buf.Length - 48);
            Put(buf, 8, size);
            Put(buf, 52, size);
            Put(buf, 4, Crc32(buf, 8, buf.Length - 8));
            return buf;
        }

        public string ToUri() => UriPrefix + Convert.ToBase64String(Encode());

        static void Put(byte[] b, int at, uint v) { b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); b[at + 2] = (byte)(v >> 16); b[at + 3] = (byte)(v >> 24); }

        // ------------------------------------------------------------ CRC-32 (zlib / IEEE, reflected 0xEDB88320)
        static readonly uint[] CrcTable = MakeCrcTable();
        static uint[] MakeCrcTable()
        {
            var t = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                t[n] = c;
            }
            return t;
        }

        public static uint Crc32(byte[] data, int offset, int count)
        {
            uint c = 0xFFFFFFFFu;
            for (int i = offset; i < offset + count; i++) c = CrcTable[(c ^ data[i]) & 0xFF] ^ (c >> 8);
            return c ^ 0xFFFFFFFFu;
        }

        // ------------------------------------------------------------ making one from audio
        // Hann window over 2048 samples without its zero ends: 0.5 - 0.5 cos(2 pi (i + 1) / 2049)
        static readonly float[] Hann = MakeHann();
        static float[] MakeHann()
        {
            var h = new float[2048];
            for (int i = 0; i < 2048; i++) h[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * (i + 1) / 2049.0));
            return h;
        }

        static readonly int[] FreqNeighbours = { -10, -7, -4, -3, 1, 2, 5, 8 };
        static readonly int[] TimeNeighbours = { -53, -45, 165, 172, 179, 186, 193, 200, 214, 221, 228, 235, 242, 249 };

        // signed 16-bit, 16 kHz, mono samples -> signature (only whole 128-sample chunks are used)
        public static ShazamSignature Make(short[] pcm, int count)
        {
            var sig = new ShazamSignature { SampleRate = 16000, Samples = count };
            var ring = new short[2048];
            int ringIdx = 0;
            var ffts = new float[256][];
            var spread = new float[256][];
            for (int i = 0; i < 256; i++) { ffts[i] = new float[1025]; spread[i] = new float[1025]; }
            int fftIdx = 0, spreadIdx = 0, spreadDone = 0;
            var fft = new Fft2048();
            var re = new double[2048];
            var im = new double[2048];
            var copy = new float[1025];

            for (int chunk = 0; chunk + 128 <= count; chunk += 128)
            {
                // the newest 128 samples go into the ring; the window reads it oldest first
                Array.Copy(pcm, chunk, ring, ringIdx, 128);
                ringIdx = (ringIdx + 128) & 2047;
                for (int i = 0; i < 2048; i++) { re[i] = (float)(ring[(i + ringIdx) & 2047] * Hann[i]); im[i] = 0; }
                fft.Forward(re, im);
                var outp = ffts[fftIdx];
                for (int k = 0; k <= 1024; k++)
                {
                    float p = (float)((float)(re[k] * re[k]) + (float)(im[k] * im[k])) / 131072f;
                    outp[k] = Math.Max(p, 0.0000000001f);
                }
                fftIdx = (fftIdx + 1) & 255;

                // spread peaks: across 3 neighbouring bins, then back into the passes 1, 3 and 6 before
                var sp = spread[spreadIdx];
                Array.Copy(ffts[(fftIdx - 1) & 255], sp, 1025);
                for (int p = 0; p <= 1022; p++) sp[p] = Math.Max(sp[p], Math.Max(sp[p + 1], sp[p + 2]));
                Array.Copy(sp, copy, 1025);
                for (int p = 0; p <= 1024; p++)
                {
                    spread[(spreadIdx - 1) & 255][p] = Math.Max(spread[(spreadIdx - 1) & 255][p], copy[p]);
                    spread[(spreadIdx - 3) & 255][p] = Math.Max(spread[(spreadIdx - 3) & 255][p], copy[p]);
                    spread[(spreadIdx - 6) & 255][p] = Math.Max(spread[(spreadIdx - 6) & 255][p], copy[p]);
                }
                spreadIdx = (spreadIdx + 1) & 255;
                spreadDone++;
                if (spreadDone >= 46) FindPeaks(sig, ffts, spread, fftIdx, spreadIdx, spreadDone);
            }
            return sig;
        }

        static float Mag(float v) => Math.Max((float)Math.Log(v), 1f / 64f) * 1477.3f + 6144f;

        static void FindPeaks(ShazamSignature sig, float[][] ffts, float[][] spread, int fftIdx, int spreadIdx, int spreadDone)
        {
            var f46 = ffts[(fftIdx - 46) & 255];
            var f49 = spread[(spreadIdx - 49) & 255];
            for (int bin = 10; bin <= 1014; bin++)
            {
                float v = f46[bin];
                if (!(v >= 1f / 64f && v >= f49[bin - 1])) continue;
                // larger than its neighbours in frequency...
                float maxN = 0;
                foreach (int o in FreqNeighbours) maxN = Math.Max(maxN, f49[bin + o]);
                if (!(v > maxN)) continue;
                // ...and in time
                float maxT = maxN;
                foreach (int o in TimeNeighbours) maxT = Math.Max(maxT, spread[(spreadIdx + o) & 255][bin - 1]);
                if (!(v > maxT)) continue;

                float mag = Mag(v), before = Mag(f46[bin - 1]), after = Mag(f46[bin + 1]);
                float var1 = mag * 2 - before - after;
                float var2 = (after - before) * 32f / var1;
                int shift = float.IsNaN(var2) ? 0 : var2 >= int.MaxValue ? int.MaxValue : var2 <= int.MinValue ? int.MinValue : (int)var2;
                int corrected = (ushort)unchecked(bin * 64 + shift);
                float hz = corrected * (16000f / 2f / 1024f / 64f);
                int h = (int)hz, band;
                if (h >= 250 && h <= 519) band = 0;
                else if (h >= 520 && h <= 1449) band = 1;
                else if (h >= 1450 && h <= 3499) band = 2;
                else if (h >= 3500 && h <= 5500) band = 3;
                else continue;
                sig.Bands[band].Add(new ShazamPeak { Pass = spreadDone - 46, Magnitude = (ushort)Math.Max(0, Math.Min(65535, (int)mag)), Bin = corrected });
            }
        }
    }

    // radix-2 complex FFT of 2048 points (in place), twiddles and bit reversal computed once
    sealed class Fft2048
    {
        const int N = 2048;
        static readonly double[] Cos = new double[N / 2], Sin = new double[N / 2];
        static readonly int[] Rev = new int[N];

        static Fft2048()
        {
            for (int i = 0; i < N / 2; i++) { Cos[i] = Math.Cos(-2 * Math.PI * i / N); Sin[i] = Math.Sin(-2 * Math.PI * i / N); }
            int bits = 11;
            for (int i = 0; i < N; i++)
            {
                int r = 0;
                for (int b = 0; b < bits; b++) if ((i & (1 << b)) != 0) r |= 1 << (bits - 1 - b);
                Rev[i] = r;
            }
        }

        public void Forward(double[] re, double[] im)
        {
            for (int i = 0; i < N; i++)
            {
                int j = Rev[i];
                if (j > i) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
            }
            for (int size = 2; size <= N; size <<= 1)
            {
                int half = size >> 1, step = N / size;
                for (int start = 0; start < N; start += size)
                {
                    for (int k = 0; k < half; k++)
                    {
                        double wr = Cos[k * step], wi = Sin[k * step];
                        int a = start + k, b = a + half;
                        double tr = re[b] * wr - im[b] * wi, ti = re[b] * wi + im[b] * wr;
                        re[b] = re[a] - tr; im[b] = im[a] - ti;
                        re[a] += tr; im[a] += ti;
                    }
                }
            }
        }
    }

    // turning captured audio (any rate, mono float) into what the signature needs
    static class ShazamAudio
    {
        public const float SilentPeak = 0.003f;   // about -50 dBFS

        public static float Peak(float[] x, int count)
        {
            float p = 0;
            for (int i = 0; i < count; i++) { float a = Math.Abs(x[i]); if (a > p) p = a; }
            return p;
        }

        // root-mean-square level, to tell which output is really playing (a short ding has a high peak but little energy)
        public static double Rms(float[] x, int count)
        {
            if (count <= 0) return 0;
            double s = 0;
            for (int i = 0; i < count; i++) s += (double)x[i] * x[i];
            return Math.Sqrt(s / count);
        }

        // low-pass at 7.2 kHz (windowed sinc), then read it at 16 kHz with linear steps between samples;
        // quiet audio is brought up so the peak sits near full scale (Shazam's peak picking has a floor)
        public static short[] To16k(float[] x, int count, int rate)
        {
            if (count <= 0 || rate <= 0) return new short[0];
            float peak = Peak(x, count);
            float gain = peak < 1e-6f ? 1f : Math.Min(0.9f / peak, 40f);
            if (rate == 16000)
            {
                var same = new short[count];
                for (int i = 0; i < count; i++) same[i] = ToShort(x[i] * gain);
                return same;
            }
            int half = rate > 16000 ? Math.Max(8, (int)Math.Ceiling(rate / 16000.0 * 10)) : 0;
            float[] taps = null;
            if (half > 0)
            {
                double fc = 7200.0 / rate;   // cycles per sample
                taps = new float[2 * half + 1];
                double sum = 0;
                for (int i = -half; i <= half; i++)
                {
                    double sinc = i == 0 ? 2 * fc : Math.Sin(2 * Math.PI * fc * i) / (Math.PI * i);
                    double win = 0.42 + 0.5 * Math.Cos(Math.PI * i / (half + 1)) + 0.08 * Math.Cos(2 * Math.PI * i / (half + 1));   // Blackman
                    taps[i + half] = (float)(sinc * win);
                    sum += sinc * win;
                }
                for (int i = 0; i < taps.Length; i++) taps[i] = (float)(taps[i] / sum);
            }
            float At(int i)
            {
                if (taps == null) return i >= 0 && i < count ? x[i] : 0f;
                float acc = 0;
                int lo = Math.Max(0, i - half), hi = Math.Min(count - 1, i + half);
                for (int j = lo; j <= hi; j++) acc += x[j] * taps[j - i + half];
                return acc;
            }
            int outN = (int)((long)count * 16000 / rate);
            var y = new short[outN];
            double stepIn = rate / 16000.0;
            for (int n = 0; n < outN; n++)
            {
                double t = n * stepIn;
                int i0 = (int)t;
                float frac = (float)(t - i0);
                float v = frac < 1e-4f ? At(i0) : At(i0) * (1 - frac) + At(i0 + 1) * frac;
                y[n] = ToShort(v * gain);
            }
            return y;
        }

        static short ToShort(float v) => (short)Math.Round(Math.Max(-1f, Math.Min(1f, v)) * 32767f);
    }
}
