using System;
using System.IO;
using System.Threading;

namespace Echoa
{
    // EchoaTests.exe live: on real Windows, capture what plays (a short quiet tone) and ask Shazam once
    static partial class Tests
    {
        static int LiveCheck()
        {
            int fails = 0;
            // 1. loopback capture while a quiet 1 kHz tone plays for 1.5 s
            string wav = Path.Combine(Path.GetTempPath(), "echoa-live-" + Guid.NewGuid().ToString("N") + ".wav");
            try
            {
                int rate = 44100, n = rate * 3 / 2;
                using (var w = new BinaryWriter(File.Create(wav)))
                {
                    w.Write(0x46464952); w.Write(36 + n * 2); w.Write(0x45564157); w.Write(0x20746d66); w.Write(16);
                    w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
                    w.Write(0x61746164); w.Write(n * 2);
                    for (int i = 0; i < n; i++) w.Write((short)(Math.Sin(2 * Math.PI * 1000 * i / rate) * 3000));
                }
                var cap = new LoopbackCapture();
                bool opened = false; float peak = 0; int got = 0, outs = 0;
                var t = new Thread(() =>
                {
                    opened = cap.Open(null);
                    if (!opened) return;
                    outs = cap.Outputs;
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 2200) { cap.Pump(); Thread.Sleep(20); }
                    var a = cap.Take(12);
                    got = a.Length; peak = ShazamAudio.Peak(a, a.Length);
                    cap.Close();
                });
                t.SetApartmentState(ApartmentState.MTA);
                t.Start();
                Thread.Sleep(300);
                using (var sp = new System.Media.SoundPlayer(wav)) sp.PlaySync();
                t.Join(5000);
                Console.WriteLine("LIVE loopback: opened=" + opened + " outputs=" + outs + " rate=" + cap.Rate + " samples=" + got + " peak=" + peak.ToString("0.0000") + " failed=" + cap.Failed);
                if (!opened || got == 0 || peak < 0.01f) fails++;
            }
            catch (Exception ex) { Console.WriteLine("LIVE loopback error: " + ex.Message); fails++; }
            finally { try { File.Delete(wav); } catch { } }

            // 2. one request to Shazam with synthetic audio: a well-formed "no match" answer means the request is right
            try
            {
                var pcm = Synth(16000 * 5);
                var sig = ShazamSignature.Make(pcm, pcm.Length);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var f = ShazamClient.Recognize(sig, ShazamClient.TimeoutMs, null);
                Console.WriteLine("LIVE shazam: answered in " + sw.ElapsedMilliseconds + " ms, " + (f == null ? "no match (expected for synthetic audio)" : "match: " + f.CopyText));
            }
            catch (Exception ex) { Console.WriteLine("LIVE shazam error: " + ex.GetType().Name + ": " + ex.Message); fails++; }
            return fails;
        }
    }
}
