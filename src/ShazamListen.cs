// Part of Echoa, GPL-3.0. The Shazam signature and request are ported from SongRec
// (https://github.com/marin-m/SongRec, GPL-3.0, by marin-m).
using System;
using System.Collections.Generic;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Echoa.CoreAudio;

namespace Echoa
{
    // What the PC is playing, from WASAPI loopback (no microphone). Listens to every active output at once,
    // not only the default one: with SteelSeries Sonar, Voicemeeter and the like, music often plays on a
    // different (virtual) output than the default, e.g. Sonar's "Media" or "Aux" while "Gaming" is the default.
    // Take hands back the loudest of them. Open, Pump and Close run on the engine's audio thread; Take can be
    // called from any thread.
    sealed class LoopbackCapture
    {
        const int KeepSeconds = 13;
        readonly object gate = new object();
        readonly List<LoopbackStream> streams = new List<LoopbackStream>();
        public volatile bool Failed;

        // the rate of what the last Take returned (0 before any)
        public int Rate { get; private set; }

        public bool Open(IMMDeviceEnumerator en)
        {
            var errors = new List<Exception>();
            IMMDeviceCollection all = null;
            try
            {
                if (en == null) en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
                var ids = new List<string>();
                // the default output first, so it wins a tie
                if (en.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Console, out var def) == 0 && def != null)
                {
                    try { if (def.GetId(out string id) == 0 && id != null) ids.Add(id); }
                    finally { try { Marshal.ReleaseComObject(def); } catch { } }
                }
                if (en.EnumAudioEndpoints(EDataFlow.Render, DeviceState.Active, out all) == 0 && all != null && all.GetCount(out int n) == 0)
                    for (int i = 0; i < n; i++)
                    {
                        if (all.Item(i, out var d) != 0 || d == null) continue;
                        try { if (d.GetId(out string id) == 0 && id != null && !ids.Contains(id)) ids.Add(id); }
                        finally { try { Marshal.ReleaseComObject(d); } catch { } }
                    }
                foreach (var id in ids)
                {
                    var st = new LoopbackStream();
                    try { st.Open(en, id, KeepSeconds); lock (gate) streams.Add(st); }
                    catch (Exception ex) { st.Close(); errors.Add(ex); }
                }
            }
            catch (Exception ex) { errors.Add(ex); }
            finally { if (all != null) try { Marshal.ReleaseComObject(all); } catch { } }
            lock (gate)
            {
                if (streams.Count > 0) return true;   // one output that can't be listened to is fine
            }
            if (errors.Count == 0) errors.Add(new COMException("song button: no output to listen to"));
            foreach (var e in errors) Log.Crash(e);
            Failed = true;
            return false;
        }

        // drain what Windows captured; false when every stream broke
        public bool Pump()
        {
            lock (gate)
            {
                for (int i = streams.Count - 1; i >= 0; i--)
                {
                    if (streams[i].Pump(out Exception err)) continue;
                    // an output that went away (unplugged, Sonar restarted) just stops counting
                    if (streams.Count == 1) Log.Crash(err);
                    streams[i].Close();
                    streams.RemoveAt(i);
                }
                if (streams.Count == 0) { Failed = true; return false; }
                return true;
            }
        }

        // the last 'seconds' of audio from each output, the one that played the most first
        public List<KeyValuePair<float[], int>> TakeAll(double seconds)
        {
            var r = new List<KeyValuePair<float[], int>>();
            var energy = new List<double>();
            lock (gate)
            {
                foreach (var st in streams)
                {
                    var a = st.Take(seconds);
                    double e = ShazamAudio.Rms(a, a.Length);
                    int at = 0;
                    while (at < energy.Count && energy[at] >= e) at++;   // stable: the default output wins a tie
                    energy.Insert(at, e);
                    r.Insert(at, new KeyValuePair<float[], int>(a, st.Rate));
                }
            }
            return r;
        }

        // the last 'seconds' of audio (mono float at Rate) from the output that played the most
        public float[] Take(double seconds)
        {
            var all = TakeAll(seconds);
            if (all.Count == 0) return new float[0];
            Rate = all[0].Value;
            return all[0].Key;
        }

        // how many outputs are being listened to (for the live check)
        public int Outputs { get { lock (gate) return streams.Count; } }

        public void Close()
        {
            lock (gate)
            {
                foreach (var st in streams) st.Close();
                streams.Clear();
            }
        }

        // interleaved frames -> mono float (the average of the channels)
        internal static void Downmix(byte[] d, int frames, int channels, int bits, bool isFloat, float[] dst, int at)
            => LoopbackStream.Downmix(d, frames, channels, bits, isFloat, dst, at);
    }

    // WASAPI loopback on one output, kept as the last few seconds of mono float. Not thread-safe on its own:
    // LoopbackCapture locks around it.
    sealed class LoopbackStream
    {
        const int StreamFlagsLoopback = 0x00020000, BufferFlagsSilent = 0x2;
        IAudioClient client;
        IAudioCaptureClient capture;
        bool started;
        public int Rate { get; private set; }
        public string Id { get; private set; }
        int channels, bits, blockAlign;
        bool isFloat;
        byte[] scratch = new byte[0];
        float[] buf = new float[0];
        int count;

        // throws when this output can't be listened to
        public void Open(IMMDeviceEnumerator en, string id, int keepSeconds)
        {
            Id = id;
            IntPtr fmt = IntPtr.Zero;
            try
            {
                int hr = en.GetDevice(id, out var dev);
                if (hr != 0 || dev == null) throw new COMException("song button: output not found", hr);
                try
                {
                    var iid = Iids.AudioClient;
                    Marshal.ThrowExceptionForHR(dev.Activate(ref iid, Iids.CLSCTX_ALL, IntPtr.Zero, out object o));
                    client = (IAudioClient)o;
                }
                finally { try { Marshal.ReleaseComObject(dev); } catch { } }
                Marshal.ThrowExceptionForHR(client.GetMixFormat(out fmt));
                if (!ReadFormat(fmt)) throw new NotSupportedException("song button: unsupported output format, tag/bits " + Marshal.ReadInt16(fmt, 0) + "/" + bits);
                Marshal.ThrowExceptionForHR(client.Initialize(0 /* shared */, StreamFlagsLoopback, 20_000_000 /* 2 s */, 0, fmt, IntPtr.Zero));
                var cid = Iids.CaptureClient;
                Marshal.ThrowExceptionForHR(client.GetService(ref cid, out object co));
                capture = (IAudioCaptureClient)co;
                buf = new float[Rate * keepSeconds];
                Marshal.ThrowExceptionForHR(client.Start());
                started = true;
            }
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

        // drain what Windows captured; false (with the reason) when the stream broke
        public bool Pump(out Exception error)
        {
            error = null;
            if (capture == null) { error = new InvalidOperationException("song button: capture not open"); return false; }
            try
            {
                for (int guard = 0; guard < 256; guard++)
                {
                    int hr = capture.GetNextPacketSize(out int n);
                    if (hr != 0) { error = new COMException("song button: capture stopped", hr); return false; }
                    if (n == 0) break;
                    hr = capture.GetBuffer(out IntPtr data, out int frames, out int flags, out _, out _);
                    if (hr != 0) { error = new COMException("song button: capture stopped", hr); return false; }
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
            catch (Exception ex) { error = ex; return false; }
        }

        void Append(byte[] data, int frames)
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

        public float[] Take(double seconds)
        {
            int n = Math.Min(count, (int)(Rate * seconds));
            var r = new float[n];
            Array.Copy(buf, count - n, r, 0, n);
            return r;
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
        public const int MaxOutputsPerTry = 2;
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
        internal Func<int, List<KeyValuePair<float[], int>>> Heard;   // attempt -> (audio, rate) per output, loudest first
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
                    var heard = Heard != null ? Heard(attempt)
                        : Audio != null ? new List<KeyValuePair<float[], int>> { new KeyValuePair<float[], int>(Audio(attempt), Rate) }
                        : cap.TakeAll(12);
                    // outputs that are really playing, loudest first; a loud game or call on one output
                    // shouldn't hide the music on another, so the two loudest get a try
                    var playing = new List<KeyValuePair<float[], int>>();
                    foreach (var h in heard)
                        if (h.Key.Length >= h.Value / 2 && ShazamAudio.Peak(h.Key, h.Key.Length) >= ShazamAudio.SilentPeak && playing.Count < MaxOutputsPerTry)
                            playing.Add(h);
                    if (playing.Count == 0)
                    {
                        if (attempt == 0) { Finish(ShazamOutcome.Silence, null); return; }
                        continue;   // it went quiet: still try the later marks
                    }
                    foreach (var h in playing)
                    {
                        var pcm = ShazamAudio.To16k(h.Key, h.Key.Length, h.Value);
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
