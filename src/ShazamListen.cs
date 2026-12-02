// Part of Echoa, GPL-3.0. The Shazam signature and request are ported from SongRec
// (https://github.com/marin-m/SongRec, GPL-3.0, by marin-m).
using System;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Echoa.CoreAudio;

namespace Echoa
{
    // What the PC is playing, from WASAPI loopback on the default output (no microphone). Open, Pump and
    // Close run on the engine's audio thread; Take can be called from any thread.
    sealed class LoopbackCapture
    {
        const int StreamFlagsLoopback = 0x00020000, BufferFlagsSilent = 0x2;
        const int KeepSeconds = 13;
        IAudioClient client;
        IAudioCaptureClient capture;
        bool started;
        public int Rate { get; private set; }
        int channels, bits, blockAlign;
        bool isFloat;
        byte[] scratch = new byte[0];
        readonly object gate = new object();
        float[] buf = new float[0];
        int count;
        public volatile bool Failed;

        public bool Open(IMMDeviceEnumerator en)
        {
            IntPtr fmt = IntPtr.Zero;
            try
            {
                if (en == null) en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
                int hr = en.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Console, out var dev);
                if (hr != 0 || dev == null) { Log.Crash(new COMException("song button: no default output to listen to", hr)); Failed = true; return false; }
                try
                {
                    var iid = Iids.AudioClient;
                    Marshal.ThrowExceptionForHR(dev.Activate(ref iid, Iids.CLSCTX_ALL, IntPtr.Zero, out object o));
                    client = (IAudioClient)o;
                }
                finally { try { Marshal.ReleaseComObject(dev); } catch { } }
                Marshal.ThrowExceptionForHR(client.GetMixFormat(out fmt));
                if (!ReadFormat(fmt)) { Log.Crash(new NotSupportedException("song button: unsupported output format, tag/bits " + Marshal.ReadInt16(fmt, 0) + "/" + bits)); Failed = true; Close(); return false; }
                Marshal.ThrowExceptionForHR(client.Initialize(0 /* shared */, StreamFlagsLoopback, 20_000_000 /* 2 s */, 0, fmt, IntPtr.Zero));
                var cid = Iids.CaptureClient;
                Marshal.ThrowExceptionForHR(client.GetService(ref cid, out object co));
                capture = (IAudioCaptureClient)co;
                lock (gate) buf = new float[Rate * KeepSeconds];
                Marshal.ThrowExceptionForHR(client.Start());
                started = true;
                return true;
            }
            catch (Exception ex) { Log.Crash(ex); Failed = true; Close(); return false; }
            finally { if (fmt != IntPtr.Zero) Ole.CoTaskMemFree(fmt); }
        }

        // WAVEFORMATEX / WAVEFORMATEXTENSIBLE: float or integer PCM, any channel count
        bool ReadFormat(IntPtr f)
        {
            int tag = (ushort)Marshal.ReadInt16(f, 0);
            channels = (ushort)Marshal.ReadInt16(f, 2);
            Rate = Marshal.ReadInt32(f, 4);
            blockAlign = (ushort)Marshal.ReadInt16(f, 12);
            bits = (ushort)Marshal.ReadInt16(f, 14);
            if (tag == 0xFFFE)
            {
                var sub = (Guid)Marshal.PtrToStructure(IntPtr.Add(f, 24), typeof(Guid));
                if (sub == new Guid("00000003-0000-0010-8000-00aa00389b71")) tag = 3;
                else if (sub == new Guid("00000001-0000-0010-8000-00aa00389b71")) tag = 1;
            }
            isFloat = tag == 3;
            bool ok = channels > 0 && Rate >= 8000 && Rate <= 384000 && blockAlign == channels * bits / 8
                && (isFloat ? bits == 32 : tag == 1 && (bits == 16 || bits == 24 || bits == 32));
            return ok;
        }

        // drain what Windows captured; false when the stream broke
        public bool Pump()
        {
            if (capture == null) return false;
            try
            {
                for (int guard = 0; guard < 256; guard++)
                {
                    int hr = capture.GetNextPacketSize(out int n);
                    if (hr != 0) { Log.Crash(new COMException("song button: capture stopped", hr)); Failed = true; return false; }
                    if (n == 0) break;
                    hr = capture.GetBuffer(out IntPtr data, out int frames, out int flags, out _, out _);
                    if (hr != 0) { Log.Crash(new COMException("song button: capture stopped", hr)); Failed = true; return false; }
                    try
                    {
                        if (frames > 0)
                        {
                            int bytes = frames * blockAlign;
                            if ((flags & BufferFlagsSilent) != 0 || data == IntPtr.Zero) Append(null, frames);
                            else
                            {
                                if (scratch.Length < bytes) scratch = new byte[bytes];
                                Marshal.Copy(data, scratch, 0, bytes);
                                Append(scratch, frames);
                            }
                        }
                    }
                    finally { capture.ReleaseBuffer(frames); }
                }
                return true;
            }
            catch (Exception ex) { Log.Crash(ex); Failed = true; return false; }
        }

        void Append(byte[] data, int frames)
        {
            lock (gate)
            {
                if (buf.Length == 0) return;
                if (frames > buf.Length) frames = buf.Length;
                if (count + frames > buf.Length)
                {
                    int drop = count + frames - buf.Length;
                    Array.Copy(buf, drop, buf, 0, count - drop);
                    count -= drop;
                }
                if (data == null) Array.Clear(buf, count, frames);
                else Downmix(data, frames, channels, bits, isFloat, buf, count);
                count += frames;
            }
        }

        // interleaved frames -> mono float (the average of the channels)
        internal static void Downmix(byte[] d, int frames, int channels, int bits, bool isFloat, float[] dst, int at)
        {
            int bps = bits / 8;
            float inv = 1f / channels;
            for (int f = 0; f < frames; f++)
            {
                float sum = 0;
                int o = f * channels * bps;
                for (int c = 0; c < channels; c++, o += bps)
                {
                    if (isFloat) sum += BitConverter.ToSingle(d, o);
                    else if (bits == 16) sum += BitConverter.ToInt16(d, o) / 32768f;
                    else if (bits == 24) sum += ((d[o] << 8 | d[o + 1] << 16 | d[o + 2] << 24) >> 8) / 8388608f;
                    else sum += BitConverter.ToInt32(d, o) / 2147483648f;
                }
                float v = sum * inv;
                dst[at + f] = float.IsNaN(v) || float.IsInfinity(v) ? 0f : v;
            }
        }

        // the last 'seconds' of audio (mono float at Rate)
        public float[] Take(double seconds)
        {
            lock (gate)
            {
                int n = Math.Min(count, (int)(Rate * seconds));
                var r = new float[n];
                Array.Copy(buf, count - n, r, 0, n);
                return r;
            }
        }

        public void Close()
        {
            try { if (started) client.Stop(); } catch { }
            started = false;
            try { if (capture != null) Marshal.ReleaseComObject(capture); } catch { }
            try { if (client != null) Marshal.ReleaseComObject(client); } catch { }
            capture = null;
            client = null;
        }
    }

    enum ShazamOutcome { Found, NotFound, Silence, Failed, Cancelled }

    // what the flyout's strip shows for it
    enum ShazamPhase { Idle, Listening, Found, Message }

    // One "what song is this?": listens, tries Shazam after about 4 s, again at 8 s and 12 s, then gives up.
    // Network only here, on a click; every failure ends as Failed (shown as "Couldn't find it") and goes to crash.log.
    sealed class ShazamJob
    {
        public static readonly int[] TryAtMs = { 4000, 8000, 12000 };
        readonly LoopbackCapture cap;
        readonly Action<ShazamOutcome, ShazamFind> done;   // called once, on a thread-pool thread
        readonly CancellationTokenSource cts = new CancellationTokenSource();
        readonly object reqGate = new object();
        WebRequest req;
        int finished;

        // for the tests: what to call instead of Shazam's servers
#pragma warning disable CS0649   // set only by the tests
        internal Func<ShazamSignature, ShazamFind> Recognizer;
        internal Func<int, float[]> Audio;   // attempt -> audio (instead of the capture)
#pragma warning restore CS0649
        internal int Rate = 16000;
        internal int[] Marks = TryAtMs;

        public ShazamJob(LoopbackCapture capture, Action<ShazamOutcome, ShazamFind> done)
        {
            cap = capture;
            this.done = done;
        }

        public void Start() => Task.Run(() => Run());

        public void Cancel()
        {
            try { cts.Cancel(); } catch { }
            lock (reqGate) { try { req?.Abort(); } catch { } }
        }

        void Finish(ShazamOutcome o, ShazamFind f)
        {
            if (Interlocked.Exchange(ref finished, 1) != 0) return;
            try { done(o, f); } catch (Exception ex) { Log.Crash(ex); }
        }

        internal void Run()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                for (int attempt = 0; attempt < Marks.Length; attempt++)
                {
                    int wait = Marks[attempt] - (int)clock.ElapsedMilliseconds;
                    if (wait > 0 && cts.Token.WaitHandle.WaitOne(wait)) { Finish(ShazamOutcome.Cancelled, null); return; }
                    if (cts.IsCancellationRequested) { Finish(ShazamOutcome.Cancelled, null); return; }
                    if (cap != null && cap.Failed) { Finish(ShazamOutcome.Failed, null); return; }
                    float[] audio = Audio != null ? Audio(attempt) : cap.Take(12);
                    int rate = Audio != null ? Rate : cap.Rate;
                    bool silent = audio.Length < rate / 2 || ShazamAudio.Peak(audio, audio.Length) < ShazamAudio.SilentPeak;
                    if (silent)
                    {
                        if (attempt == 0) { Finish(ShazamOutcome.Silence, null); return; }
                        continue;   // it went quiet: still try the later marks
                    }
                    var pcm = ShazamAudio.To16k(audio, audio.Length, rate);
                    var sig = ShazamSignature.Make(pcm, pcm.Length);
                    if (sig.PeakCount == 0) continue;
                    ShazamFind found;
                    if (Recognizer != null) found = Recognizer(sig);
                    else
                    {
                        found = ShazamClient.Recognize(sig, r => { lock (reqGate) req = r; if (cts.IsCancellationRequested) r.Abort(); });
                        lock (reqGate) req = null;
                    }
                    if (cts.IsCancellationRequested) { Finish(ShazamOutcome.Cancelled, null); return; }
                    if (found != null)
                    {
                        if (Recognizer == null)
                        {
                            try { ShazamClient.FetchCover(found, ShazamHistory.CoverDir, r => { lock (reqGate) req = r; if (cts.IsCancellationRequested) r.Abort(); }); }
                            catch (Exception ex) { if (!cts.IsCancellationRequested) Log.Crash(ex); }   // the song still counts without its cover
                            lock (reqGate) req = null;
                        }
                        Finish(ShazamOutcome.Found, found);
                        return;
                    }
                }
                Finish(ShazamOutcome.NotFound, null);
            }
            catch (Exception ex)
            {
                if (cts.IsCancellationRequested) { Finish(ShazamOutcome.Cancelled, null); return; }
                Log.Crash(ex);
                Finish(ShazamOutcome.Failed, null);
            }
        }
    }
}
