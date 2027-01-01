using System;
using System.Collections.Generic;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Echoa
{
    // 1.9.0: "what song is this?"
    static partial class Tests
    {
        static void RunShazam()
        {
            UI("shazam: the Songs list groups by day and searches", ShazamSongList);
            T("shazam: pins, the shortcut's words and 1.11.0 settings", ExtrasSettings);
            UI("shazam: nothing overlaps on the new pages and card, 100% and 150%", Part3Overlap);
            UI("sidebar: the four \"When it connects\" combinations", ConnectChoices);
            UI("song: setting the shortcut ends when the button is left", ShortcutRecording);
            T("shazam: CRC-32 is the standard one", ShazamCrc);
            T("shazam: signature bytes follow Shazam's format", ShazamFormat);
            T("shazam: FFT matches a plain DFT", ShazamFft);
            T("shazam: peaks match SongRec's reference for the same audio", ShazamMatchesReference);
            T("shazam: silence gives no peaks", ShazamSilence);
            T("shazam: 48 kHz audio is brought to 16 kHz without losing the tone", ShazamResample);
            T("shazam: request URL and body are SongRec's", ShazamRequest);
            T("shazam: a match is read from Shazam's answer", ShazamParseMatch);
            T("shazam: no match and broken answers", ShazamParseNoMatch);
            T("shazam: Spotify and YouTube links", ShazamLinks);
            T("shazam: history file keeps commas, quotes, accents and formulas safe", ShazamHistoryRoundTrip);
            T("shazam: a history file Echoa can't fully read is never written over", ShazamHistoryBlocked);
            T("shazam: captured formats are mixed down to mono", ShazamDownmix);
            T("shazam: silence at the first try says nothing is playing", ShazamJobSilence);
            T("shazam: tries three times, then gives up", ShazamJobGivesUp);
            T("shazam: a later try can still find it", ShazamJobFindsLater);
            T("shazam: network trouble ends as a failure, logged", ShazamJobFails);
            T("shazam: a click while listening stops it at once", ShazamJobCancel);
            T("shazam: one failed request doesn't end the search", ShazamJobErrors);
            T("shazam: silence at the start waits for the music", ShazamJobWaits);
            T("shazam: music on another output than the default (SteelSeries Sonar) is still heard", ShazamJobOtherOutput);
            T("shazam: a loud game on one output doesn't hide the music on another", ShazamJobTwoOutputs);
            T("shazam: times read Today / Yesterday / date", ShazamWhen);
            T("shazam: the same song found again within minutes is saved once", ShazamRepeat);
            UI("shazam: flyout shows the song strip even with nothing playing", ShazamStripCompact);
            UI("shazam: strip buttons listen, open links and open song card", ShazamStripClicks);
            UI("shazam: turning the button off removes the strip", ShazamStripOff);
            T("shazam: pulse animation math is smooth, staggered and bounded", ShazamPulseMath);
            UI("shazam: pulse timer starts on listen and stops on finish or hide", ShazamPulseTimerLifecycle);
            UI("shazam: song found card actions, fallbacks and dismiss without closing flyout", ShazamSongCard);
            UI("shazam: button hover tooltip shows Shazam and Cancel Shazam", ShazamHoverTooltip);
        }

        // integers only, so SongRec's reference script makes exactly the same samples
        internal static short[] Synth(int n)
        {
            var x = new short[n];
            long seed = 12345, p1 = 0, p2 = 0, p3 = 0;
            int[] notes = { 220, 277, 330, 440, 554, 659, 880, 1108, 1318, 1760, 2217, 2637, 3520, 4434 };
            long FloorDiv(long a, long b) => (long)Math.Floor(a / (double)b);
            for (int i = 0; i < n; i++)
            {
                int step = i / 4000;
                long f1 = notes[(step * 3) % 14], f2 = notes[(step * 5 + 2) % 14], f3 = notes[(step * 7 + 5) % 14];
                p1 = (p1 + f1 * 65536 / 16000 * 65536) & 0xFFFFFFFF;
                p2 = (p2 + f2 * 65536 / 16000 * 65536) & 0xFFFFFFFF;
                p3 = (p3 + f3 * 65536 / 16000 * 65536) & 0xFFFFFFFF;
                seed = (seed * 1103515245 + 12345) & 0x7FFFFFFF;
                long s = FloorDiv((p1 >> 16) - 32768, 4) + FloorDiv((p2 >> 16) - 32768, 6) + FloorDiv((p3 >> 16) - 32768, 8) + ((seed >> 16) % 2001 - 1000);
                x[i] = (short)Math.Max(-32768, Math.Min(32767, s));
            }
            return x;
        }

        static void ShazamCrc()
        {
            var b = System.Text.Encoding.ASCII.GetBytes("123456789");
            Check(ShazamSignature.Crc32(b, 0, b.Length) == 0xCBF43926u, "check value");
        }

        static uint U32(byte[] b, int at) => (uint)(b[at] | b[at + 1] << 8 | b[at + 2] << 16 | b[at + 3] << 24);

        static void ShazamFormat()
        {
            var sig = new ShazamSignature { Samples = 48000 };
            sig.Bands[0].Add(new ShazamPeak { Pass = 1, Magnitude = 100, Bin = 30 });
            sig.Bands[0].Add(new ShazamPeak { Pass = 300, Magnitude = 200, Bin = 40 });   // a jump of 255+ uses the 0xff escape
            sig.Bands[3].Add(new ShazamPeak { Pass = 5, Magnitude = 120, Bin = 900 });
            var b = sig.Encode();
            Check(U32(b, 0) == 0xcafe2580u && U32(b, 12) == 0x94119c00u, "magic numbers");
            Check(U32(b, 8) == b.Length - 48 && U32(b, 52) == b.Length - 48, "sizes");
            Check(U32(b, 4) == ShazamSignature.Crc32(b, 8, b.Length - 8), "crc");
            Check(U32(b, 28) == 3u << 27, "16 kHz id");
            Check(U32(b, 40) == 48000 + 3840, "samples + 0.24 s");
            Check(U32(b, 44) == (15u << 19) + 0x40000, "fixed value");
            Check(U32(b, 48) == 0x40000000u, "first chunk");
            Check(U32(b, 56) == 0x60030040u, "band 0 tag");
            int len0 = (int)U32(b, 60);
            Check(len0 == 5 + 5 + 5, "band 0 = two peaks + one escape, got " + len0);
            Check(b[64] == 1 && b[69] == 0xff && U32(b, 70) == 300 && b[74] == 0, "pass offsets");
            int next = 64 + len0 + (4 - len0 % 4) % 4;
            Check(U32(b, next) == 0x60030043u && U32(b, next + 4) == 5, "band 3 follows, empty bands are left out");
            Check(b.Length % 4 == 0, "padded to 4 bytes");
            Check(sig.ToUri().StartsWith("data:audio/vnd.shazam.sig;base64,"), "uri");
            Check(sig.SampleMs == 3000, "samplems");
        }

        static void ShazamFft()
        {
            var rnd = new Random(7);
            var re = new double[2048]; var im = new double[2048];
            for (int i = 0; i < 2048; i++) re[i] = rnd.NextDouble() * 2 - 1;
            var src = (double[])re.Clone();
            new Fft2048().Forward(re, im);
            foreach (int k in new[] { 0, 1, 17, 512, 1024 })
            {
                double r = 0, m = 0;
                for (int n = 0; n < 2048; n++) { double a = -2 * Math.PI * k * n / 2048; r += src[n] * Math.Cos(a); m += src[n] * Math.Sin(a); }
                Check(Math.Abs(r - re[k]) < 1e-6 && Math.Abs(m - im[k]) < 1e-6, "bin " + k);
            }
        }

        static void ShazamMatchesReference()
        {
            var expect = new List<string>();
            using (var s = typeof(Tests).Assembly.GetManifestResourceStream("shazam-ref-peaks.txt"))
            using (var r = new StreamReader(s))
                for (string l; (l = r.ReadLine()) != null;) if (l.Trim().Length > 0) expect.Add(l.Trim());
            var pcm = Synth(16000 * 6);
            var sig = ShazamSignature.Make(pcm, pcm.Length);
            var got = new List<string>();
            for (int b = 0; b < 4; b++) foreach (var p in sig.Bands[b]) got.Add(b + " " + p.Pass + " " + p.Magnitude + " " + p.Bin);
            int same = got.Intersect(expect).Count();
            // SongRec works in 32-bit floats, its reference script in 64-bit: allow a hair of rounding difference
            double share = same / (double)Math.Max(expect.Count, got.Count);
            Check(expect.Count > 100, "reference has peaks");
            Console.WriteLine("  reference: " + same + " of " + expect.Count + " peaks identical, " + got.Count + " made");
            Check(share >= 0.97, "only " + same + " of " + expect.Count + " reference peaks match (got " + got.Count + ")");
        }

        static void ShazamSilence()
        {
            var sig = ShazamSignature.Make(new short[16000 * 4], 16000 * 4);
            Check(sig.PeakCount == 0, "peaks in silence");
            Check(ShazamAudio.Peak(new float[100], 100) < ShazamAudio.SilentPeak, "silent");
        }

        static void ShazamResample()
        {
            int rate = 48000, n = rate * 2;
            var x = new float[n];
            for (int i = 0; i < n; i++) x[i] = 0.1f * (float)Math.Sin(2 * Math.PI * 1000 * i / rate) + 0.1f * (float)Math.Sin(2 * Math.PI * 11000 * i / rate);
            var y = ShazamAudio.To16k(x, n, rate);
            Check(y.Length == 32000, "length " + y.Length);
            // 1 kHz stays, 11 kHz (above 8 kHz) must not fold back in as 5 kHz
            double Power(double hz) { double r = 0, m = 0; for (int i = 4000; i < 28000; i++) { double a = 2 * Math.PI * hz * i / 16000; r += y[i] * Math.Cos(a); m += y[i] * Math.Sin(a); } return Math.Sqrt(r * r + m * m); }
            Check(Power(1000) > 50 * Power(5000), "aliasing: 1k " + Power(1000) + " vs 5k " + Power(5000));
            Check(y.Max() > 10000, "quiet audio is brought up");
        }
    

        static void ShazamRequest()
        {
            var a = new Guid("0c8b1e5a-1111-2222-3333-444455556666");
            var b = new Guid("abcdefab-1111-2222-3333-444455556666");
            string url = ShazamClient.RequestUrl(a, b);
            Check(url == "https://amp.shazam.com/discovery/v5/en/US/android/-/tag/0C8B1E5A-1111-2222-3333-444455556666/abcdefab-1111-2222-3333-444455556666?sync=true&webv3=true&sampling=true&connected=&shazamapiversion=v3&sharehub=true&video=v3", url);
            var sig = new ShazamSignature { Samples = 3 * 16000 };
            var body = MiniJson.Parse(ShazamClient.RequestBody(sig, 1731400000000L)) as Dictionary<string, object>;
            Check((double)body["timestamp"] == 1731400000000.0, "timestamp in ms, past 32 bits");
            var sg = (Dictionary<string, object>)body["signature"];
            Check((double)sg["samplems"] == 3000 && (double)sg["timestamp"] == 1731400000000.0, "signature fields");
            Check(((string)sg["uri"]).StartsWith(ShazamSignature.UriPrefix), "uri");
            var geo = (Dictionary<string, object>)body["geolocation"];
            Check((double)geo["altitude"] == 300 && (double)geo["latitude"] == 45 && (double)geo["longitude"] == 2, "geolocation");
            Check((string)body["timezone"] == "Europe/Paris", "timezone");
        }

        const string MatchJson = @"{""matches"":[{""id"":""1"",""offset"":12.3}],""timestamp"":1,""track"":{""key"":""12345"",""title"":""Beyonc\u00e9 \""Live\"""",""subtitle"":""Some, Artist"",
            ""images"":{""coverart"":""https://example.org/a.jpg"",""coverarthq"":""https://example.org/hq.jpg""},
            ""hub"":{""providers"":[{""type"":""DEEZER"",""actions"":[{""uri"":""deezer-query://x""}]},{""type"":""SPOTIFY"",""actions"":[{""name"":""hub:spotify:searchdeeplink"",""type"":""uri"",""uri"":""spotify:search:Some%2C%20Artist%20Song""}]}]}},""tagid"":""X""}";

        static void ShazamParseMatch()
        {
            var f = ShazamClient.Parse(MatchJson);
            Check(f != null, "match");
            Check(f.Title == "Beyonc\u00e9 \"Live\"" && f.Artist == "Some, Artist", "title/artist: " + f.Title + " / " + f.Artist);
            Check(f.Key == "12345" && f.Cover == "https://example.org/hq.jpg", "key and HQ cover");
            Check(f.SpotifyUrl == "https://open.spotify.com/search/Some%2C%20Artist%20Song", "spotify from the answer: " + f.SpotifyUrl);
            Check(f.CopyText == "Some, Artist - Beyonc\u00e9 \"Live\"", "copy text");
        }

        static void ShazamParseNoMatch()
        {
            Check(ShazamClient.Parse(@"{""matches"":[],""timestamp"":1,""tagid"":""X"",""retryms"":12000}") == null, "no match");
            Check(ShazamClient.Parse(@"{""matches"":[],""track"":{""title"":""x""}}") == null, "empty matches wins");
            Check(ShazamClient.Parse(@"{""matches"":[{}],""track"":{""title"":""T"",""images"":{""coverart"":""http://insecure/x.jpg""}}}").Cover == "", "only https covers");
            foreach (var bad in new[] { "", "<html>", "{\"a\":", "[1,2", "{\"a\":tru}", "\"x" })
            {
                bool threw = false;
                try { ShazamClient.Parse(bad); } catch (FormatException) { threw = true; } catch (System.IO.InvalidDataException) { threw = true; }
                Check(threw, "should refuse " + bad);
            }
            var deep = new string('[', 200) + new string(']', 200);
            bool t2 = false; try { MiniJson.Parse(deep); } catch (FormatException) { t2 = true; }
            Check(t2, "deep nesting refused");
        }

        static void ShazamLinks()
        {
            Check(ShazamClient.SpotifyLink("spotify:track:4uLU6hMCjMI75M1A2tKUQC") == "https://open.spotify.com/track/4uLU6hMCjMI75M1A2tKUQC", "track");
            Check(ShazamClient.SpotifyLink("spotify:track:abc/../x") == null, "odd track id");
            Check(ShazamClient.SpotifyLink("https://open.spotify.com/track/x") == "https://open.spotify.com/track/x", "web link");
            Check(ShazamClient.SpotifyLink("https://evil.example/track/x") == null, "other hosts");
            Check(ShazamClient.SpotifyLink("javascript:alert(1)") == null, "scripts");
            var f = new ShazamFind { Title = "Rock & Roll", Artist = "AC/DC" };
            Check(f.YouTubeUrl == "https://www.youtube.com/results?search_query=AC%2FDC%20Rock%20%26%20Roll", f.YouTubeUrl);
            Check(f.SpotifyUrl == "https://open.spotify.com/search/AC%2FDC%20Rock%20%26%20Roll", f.SpotifyUrl);
            Check(new ShazamFind { Title = "Solo" }.CopyText == "Solo", "no artist");
            var k1 = ShazamClient.FallbackKey(new ShazamFind { Title = "A", Artist = "B" });
            Check(k1 == ShazamClient.FallbackKey(new ShazamFind { Title = "A", Artist = "B" }) && k1 != ShazamClient.FallbackKey(new ShazamFind { Title = "B", Artist = "A" }) && k1.Length == 17, "stable cover key " + k1);
        }

        static void ShazamHistoryRoundTrip()
        {
            string f = TempFile();
            try
            {
                var t = new DateTime(2026, 12, 3, 14, 5, 9);
                var list = new List<ShazamFind>
                {
                    new ShazamFind { Time = t, Title = "Hello, \"World\"", Artist = "Zoë", Spotify = "https://open.spotify.com/track/abc", Cover = "https://x.org/c.jpg", Key = "123" },
                    new ShazamFind { Time = t.AddMinutes(1), Title = "=SUM(A1)", Artist = "-M-", Key = "" },
                    new ShazamFind { Time = t.AddMinutes(2), Title = " spaced ", Artist = "@home" },
                };
                Check(ShazamHistory.Save(f, list), "saved");
                Check(!System.IO.File.Exists(f + ".tmp"), "temp file left");
                var back = ShazamHistory.Load(f, out bool blocked);
                Check(!blocked && back.Count == 3, "read back " + back.Count);
                for (int i = 0; i < 3; i++)
                {
                    Check(back[i].Title == list[i].Title && back[i].Artist == list[i].Artist && back[i].Time == list[i].Time, "row " + i + ": " + back[i].Title + "|" + back[i].Artist);
                    Check(back[i].Spotify == list[i].Spotify && back[i].Cover == list[i].Cover && back[i].Key == list[i].Key, "links " + i);
                }
                string raw = System.IO.File.ReadAllText(f);
                Check(!raw.Contains(",=SUM") && !raw.Contains(",-M-") && !raw.Contains(",@home"), "formulas are defused in the file");
                Check(ShazamHistory.Load(f + ".missing", out bool b2).Count == 0 && !b2, "missing file = empty");
            }
            finally { Clean(f); }
        }

        static void ShazamHistoryBlocked()
        {
            string f = TempFile();
            try
            {
                System.IO.File.WriteAllText(f, "time,title,artist,spotify,cover,key\r\n2026-12-03 10:00:00,Good,Row,,,\r\nnot a row at all\r\n");
                var l = ShazamHistory.Load(f, out bool blocked);
                Check(blocked && l.Count == 1, "unreadable row blocks saving, good rows still show");
                using (new System.IO.FileStream(f, System.IO.FileMode.Open, System.IO.FileAccess.ReadWrite, System.IO.FileShare.None))
                {
                    ShazamHistory.Load(f, out bool locked);
                    Check(locked, "a locked file blocks saving");
                }
            }
            finally { Clean(f); }
        }

        static void ShazamDownmix()
        {
            var dst = new float[2];
            var s16 = new byte[8];
            BitConverter.GetBytes((short)16384).CopyTo(s16, 0); BitConverter.GetBytes((short)-16384).CopyTo(s16, 2);
            BitConverter.GetBytes((short)32767).CopyTo(s16, 4); BitConverter.GetBytes((short)32767).CopyTo(s16, 6);
            LoopbackCapture.Downmix(s16, 2, 2, 16, false, dst, 0);
            Check(Math.Abs(dst[0]) < 1e-4 && Math.Abs(dst[1] - 1f) < 1e-3, "16-bit stereo " + dst[0] + " " + dst[1]);
            var f32 = new byte[16];
            BitConverter.GetBytes(0.5f).CopyTo(f32, 0); BitConverter.GetBytes(0.25f).CopyTo(f32, 4);
            BitConverter.GetBytes(float.NaN).CopyTo(f32, 8); BitConverter.GetBytes(0f).CopyTo(f32, 12);
            LoopbackCapture.Downmix(f32, 2, 2, 32, true, dst, 0);
            Check(Math.Abs(dst[0] - 0.375f) < 1e-6 && dst[1] == 0f, "float stereo, NaN dropped");
            var s24 = new byte[] { 0x00, 0x00, 0xC0, 0xFF, 0xFF, 0x3F };   // -0.5, ~+0.5
            var one = new float[2];
            LoopbackCapture.Downmix(s24, 2, 1, 24, false, one, 0);
            Check(Math.Abs(one[0] + 0.5f) < 1e-4 && Math.Abs(one[1] - 0.5f) < 1e-4, "24-bit " + one[0] + " " + one[1]);
            var s32 = BitConverter.GetBytes(int.MinValue);
            LoopbackCapture.Downmix(s32, 1, 1, 32, false, one, 0);
            Check(Math.Abs(one[0] + 1f) < 1e-6, "32-bit");
        }

        static ShazamJob Job(Func<int, float[]> audio, Func<ShazamSignature, ShazamFind> rec, List<ShazamOutcome> got)
        {
            var j = new ShazamJob(null, (o, f) => got.Add(o)) { Audio = audio, Recognizer = rec, Rate = 16000, Marks = new[] { 0, 0, 0 } };
            return j;
        }

        static float[] Music(int secs) { var p = Synth(16000 * secs); return p.Select(v => v / 32768f).ToArray(); }

        static void ShazamJobSilence()
        {
            var got = new List<ShazamOutcome>(); int calls = 0;
            Job(a => new float[16000 * 4], s => { calls++; return null; }, got).Run();
            Check(got.SequenceEqual(new[] { ShazamOutcome.Silence }) && calls == 0, "silence, no request");
            got.Clear();
            Job(a => new float[0], s => null, got).Run();
            Check(got.SequenceEqual(new[] { ShazamOutcome.Silence }), "nothing captured at all (nothing plays: loopback sends no packets)");
        }

        static void ShazamJobGivesUp()
        {
            var got = new List<ShazamOutcome>(); var lens = new List<int>();
            Job(a => Music(4 * (a + 1)), s => { lens.Add(s.SampleMs); return null; }, got).Run();
            Check(got.SequenceEqual(new[] { ShazamOutcome.NotFound }), "not found");
            Check(lens.Count == 3 && lens[0] == 4000 && lens[1] == 8000 && lens[2] == 12000, "tries with 4, 8 and 12 s: " + string.Join(",", lens));
            Check(ShazamJob.TryAtMs.SequenceEqual(new[] { 4000, 8000, 12000 }), "real marks");
        }

        static void ShazamJobFindsLater()
        {
            var got = new List<ShazamOutcome>(); int n = 0;
            Job(a => a == 1 ? new float[16000 * 8] : Music(4 * (a + 1)), s => ++n == 2 ? new ShazamFind { Title = "T" } : null, got).Run();
            Check(got.SequenceEqual(new[] { ShazamOutcome.Found }) && n == 2, "a quiet middle try is skipped, the third finds it (" + n + ")");
        }

        static void ShazamJobFails()
        {
            var got = new List<ShazamOutcome>();
            long before = System.IO.File.Exists(Log.Path) ? new System.IO.FileInfo(Log.Path).Length : 0;
            Job(a => Music(4), s => throw new System.Net.WebException("timed out"), got).Run();
            Check(got.SequenceEqual(new[] { ShazamOutcome.Failed }), "failed: " + string.Join(",", got));
            Check(System.IO.File.Exists(Log.Path) && new System.IO.FileInfo(Log.Path).Length > before && System.IO.File.ReadAllText(Log.Path).Contains("timed out"), "logged to crash.log");
        }

        static void ShazamJobCancel()
        {
            var got = new List<ShazamOutcome>();
            var j = new ShazamJob(null, (o, f) => { lock (got) got.Add(o); }) { Audio = a => Music(4), Recognizer = s => null, Rate = 16000, Marks = new[] { 4000, 8000, 12000 } };
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var t = System.Threading.Tasks.Task.Run(() => j.Run());
            System.Threading.Thread.Sleep(100);
            j.Cancel();
            Check(t.Wait(2000), "stopped");
            Check(sw.ElapsedMilliseconds < 1500 && got.SequenceEqual(new[] { ShazamOutcome.Cancelled }), "cancelled quickly");
        }

        static List<ShazamOutcome> Ran(Func<ShazamSignature, ShazamFind> rec, Func<int, float[]> audio = null)
        {
            var got = new List<ShazamOutcome>();
            Job(audio ?? (a => Music(4)), rec, got).Run();
            return got;
        }

        static void ShazamJobErrors()
        {
            Func<ShazamFind> fail = () => throw new System.Net.WebException("no route");
            var song = new ShazamFind { Title = "T" };
            int n = 0;
            Check(Ran(s => ++n == 1 ? fail() : song).SequenceEqual(new[] { ShazamOutcome.Found }) && n == 2, "error, then a match");
            var got = new List<ShazamOutcome>(); n = 0;
            new ShazamJob(null, (o, f) => got.Add(o)) { Heard = a => new List<KeyValuePair<float[], int>> { Out(Music(4)), Out(Music(4)) }, Recognizer = s => ++n == 1 ? fail() : song, Marks = new[] { 0, 0, 0 } }.Run();
            Check(got.SequenceEqual(new[] { ShazamOutcome.Found }) && n == 2, "the first source fails, the second matches");
            n = 0;
            Check(Ran(s => { n++; return fail(); }).SequenceEqual(new[] { ShazamOutcome.Failed }) && n == 3, "all errors: every try made");
            n = 0;
            Check(Ran(s => ++n == 2 ? (ShazamFind)null : fail()).SequenceEqual(new[] { ShazamOutcome.NotFound }) && n == 3, "one answer among errors");
            n = 0;
            Check(Ran(s => { n++; throw new ShazamBusyException(); }).SequenceEqual(new[] { ShazamOutcome.Failed }) && n == 1, "429 stops the search");
            var j = new ShazamJob(null, (o, f) => { }) { Marks = ShazamJob.TryAtMs };
            Check(j.TimeLimit(0) == 3500 && j.TimeLimit(1) == 3500 && j.TimeLimit(2) == 8000, "time limits");
        }

        static void ShazamJobWaits()
        {
            // the fake clock: 'loud' says how much new sound arrived by this time
            Func<Func<int, int>, List<ShazamOutcome>> run = loud =>
            {
                var got = new List<ShazamOutcome>();
                var job = new ShazamJob(null, (o, f) => got.Add(o)) { Loud = loud, Audio = a => Music(4), Recognizer = s => null, Marks = new[] { 0, 0, 0 }, PollMs = 5, SilenceMs = 150 };
                job.Run();
                return got;
            };
            int sum = 0;
            Check(run(ms => { if (ms < 60) return 0; sum += 100; return 100; }).SequenceEqual(new[] { ShazamOutcome.NotFound }) && sum == 500, "silence, then music: begins after half a second of sound");
            Check(run(ms => 0).SequenceEqual(new[] { ShazamOutcome.Silence }), "silence to the end");
            bool blip = false;
            Check(run(ms => { if (blip) return 0; blip = true; return 200; }).SequenceEqual(new[] { ShazamOutcome.Silence }), "a blip doesn't start it");
            // cancel while waiting for music, between tries, and during a request
            foreach (var when in new[] { "waiting", "between", "asking" })
            {
                var got = new List<ShazamOutcome>();
                var job = new ShazamJob(null, (o, f) => { lock (got) got.Add(o); }) { Audio = a => Music(4), Marks = new[] { 0, 60000, 60000 } };
                if (when == "waiting") job.Loud = ms => 0;
                job.Recognizer = s => { if (when == "asking") { job.Cancel(); throw new System.Net.WebException("aborted"); } return null; };
                var t = System.Threading.Tasks.Task.Run(() => job.Run());
                System.Threading.Thread.Sleep(150);
                job.Cancel(); job.Cancel();
                Check(t.Wait(2000) && got.SequenceEqual(new[] { ShazamOutcome.Cancelled }), "cancel while " + when + ": " + string.Join(",", got));
            }
        }

        static void ShazamSongList()
        {
            using (var f = new System.Windows.Forms.Form())
            using (var l = new ShazamList(1f) { Size = new Size(700, 500) })
            {
                f.Controls.Add(l);
                var now = DateTime.Now;
                var a = new ShazamFind { Title = "Paper Lanterns", Artist = "Mio Arai", Time = now };
                var b = new ShazamFind { Title = "Low Tide", Artist = "The Quiet Hours", Time = now.AddDays(-1) };
                l.SetItems(new[] { a, b });
                Check(l.Count == 2 && l.DaysForTest.SequenceEqual(new[] { "Today", "Yesterday" }), "days: " + string.Join(",", l.DaysForTest));
                Check(l.PartForTest(a, "sp").X < l.PartForTest(a, "yt").X && l.PartForTest(a, "copy").X < l.PartForTest(a, "forget").X, "Spotify first");
                l.YouTubeFirst = () => true;
                Check(l.PartForTest(a, "yt").X < l.PartForTest(a, "sp").X, "then the service used last");
                l.Filter = "quiet";
                Check(l.Count == 2 && l.DaysForTest.SequenceEqual(new[] { "Yesterday" }) && l.PartForTest(a, "sp").IsEmpty, "search by artist");
            }
        }

        static void ExtrasSettings()
        {
            Check(SongKey.Text(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Shift | System.Windows.Forms.Keys.S, false) == "Ctrl+Shift+S", "words");
            Check(SongKey.Text(System.Windows.Forms.Keys.D5, true) == "Win+5", "digit with Win");
            Check(SongKey.Text(System.Windows.Forms.Keys.S, false) == null && SongKey.Text(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.ControlKey, false) == null, "needs a modifier and a key");
            Check(SongKey.TryParse("Ctrl+Alt+F9", out int m, out var k) && m == 3 && k == System.Windows.Forms.Keys.F9, "read back");
            Check(!SongKey.TryParse("S", out _, out _) && !SongKey.TryParse("Ctrl+123", out _, out _) && !SongKey.TryParse("", out _, out _), "junk");
            // a file from 1.11.0 has none of the new lines, and none are added by loading and saving it
            var old = Settings.Parse(new[] { "scrolltray=1", "shazambutton=1" });
            Check(old.MiddleMute && old.SongKey == "" && old.Pinned.Count == 0, "defaults");
            var again = old.Serialize();
            Check(!again.Any(l => l.StartsWith("middlemute") || l.StartsWith("songkey") || l.StartsWith("pinned") || l.StartsWith("songservice")), "nothing new written");
            old.Pinned.AddRange(new[] { "b.exe", "a.exe" }); old.SongKey = "Win+S"; old.MiddleMute = false; old.SongYouTube = true;
            var back = Settings.Parse(old.Serialize());
            Check(back.Pinned.SequenceEqual(new[] { "b.exe", "a.exe" }) && back.SongKey == "Win+S" && !back.MiddleMute && back.SongYouTube, "round trip");
        }

        static void NoOverlap(string where, IEnumerable<Rectangle> parts, Rectangle within)
        {
            var list = parts.ToList();
            for (int i = 0; i < list.Count; i++)
            {
                Check(within.Contains(list[i]), where + ": " + list[i] + " leaves " + within);
                for (int j = i + 1; j < list.Count; j++) Check(!list[i].IntersectsWith(list[j]), where + ": " + list[i] + " over " + list[j]);
            }
        }

        static void Part3Overlap()
        {
            string shots = Environment.GetEnvironmentVariable("ECHOA_SHOTS");
            int was = Dpi.ForTest;
            foreach (int dpi in new[] { 96, 144 })
            {
                Dpi.ForTest = dpi;
                try
                {
                    var h = Host();
                    h.S.RulesOn = h.S.BlockSteal = h.S.CapsOn = false;
                    h.S.Dev("A").AutoDefault = true;
                    h.Shazams.Add(new ShazamFind { Title = "Paper Lanterns", Artist = "Mio Arai", Time = DateTime.Now });
                    var w = Window(h, "Devices", "A");
                    try
                    {
                        w.Size = w.LeastForTest; Pump(60);
                        var card = ((Control)G(w, "dTest")).Parent;
                        var on = card.Controls.Cast<Control>().Where(x => x.Visible && !(x is Label)).Select(x => x.Bounds).ToList();
                        // the cap slider reaches past the text column to draw its knob
                        NoOverlap("Outputs card " + dpi, on, new Rectangle(0, 0, card.Width, card.Height));
                        Check(card.Bottom <= card.Parent.ClientSize.Height, "Outputs card fits the page at " + dpi);
                        if (shots != null && dpi == 96) { w.ClientSize = new Size(820, 660); Pump(100); using (var b = SnapWindow(w)) b.Save(Path.Combine(shots, "outputs.png")); }
                        w.ShowPageFor("Shazams", null); Pump(400);
                        var list = (ShazamList)G(w, "shazamList");
                        NoOverlap("song row " + dpi, new[] { "sp", "yt", "copy", "forget" }.Select(k => list.PartForTest(h.Shazams[0], k)), new Rectangle(0, 0, list.Width, list.Height));
                    }
                    finally { w.Dispose(); }
                    h.ShazamPhase = ShazamPhase.Found;
                    h.ShazamFound = new ShazamFind { Title = "A very long song title that will not fit on two lines of the card at all", Artist = "NAOKI", Album = "Album name" };
                    var p = Flyout(h);
                    try
                    {
                        Pump(600);
                        NoOverlap("song card " + dpi, new[] { "song#close", "song#yt", "song#sp", "song#copy" }.Select(p.SongCardPartForTest), p.SongCardPartForTest("song#card"));
                        if (shots != null && dpi == 96) using (var b = new Bitmap(p.ClientSize.Width, p.ClientSize.Height)) { using (var g = Graphics.FromImage(b)) p.PaintAll(g); b.Save(Path.Combine(shots, "card.png")); }
                    }
                    finally { p.Dispose(); }
                }
                finally { Dpi.ForTest = was; }
            }
        }

        static void ShortcutRecording()
        {
            var h = Host();
            h.S.SongKey = "Ctrl+Alt+F9";
            var w = Window(h, "Settings", null);
            try
            {
                var b = (FlatBtn)G(w, "songKeySet");
                C(b, "OnClick", EventArgs.Empty);
                Check((bool)G(w, "recording") && w.ActiveControl == b, "the button has the focus, so leaving it ends the recording");
                Check(w.TakesSongKey() && !(bool)G(w, "recording") && h.S.SongKey == "Ctrl+Alt+F9", "the same shortcut again stays");
                Check(!w.TakesSongKey(), "otherwise it finds the song");
                C(b, "OnClick", EventArgs.Empty);
                C(b, "OnLostFocus", EventArgs.Empty);
                Check(!(bool)G(w, "recording"), "left without a shortcut");
            }
            finally { w.Dispose(); }
        }

        static void ConnectChoices()
        {
            // auto, no-take-over -> what is shown: Windows picks, Switch to it, Don't switch, and both on = Switch to it, as the engine does
            foreach (var c in new[] { new[] { 0, 0, 0 }, new[] { 1, 0, 1 }, new[] { 0, 1, 2 }, new[] { 1, 1, 1 } })
            {
                var h = Host();
                h.S.Dev("A").AutoDefault = c[0] == 1;
                h.S.Dev("A").NoSteal = c[1] == 1;
                var w = Window(h, "Devices", "A");
                try
                {
                    var seg = (Segmented)G(w, "dConnect");
                    Check(seg.Index == c[2], "auto " + c[0] + " nosteal " + c[1] + " shows " + seg.Index);
                    Check(h.S.Dev("A").AutoDefault == (c[0] == 1) && h.S.Dev("A").NoSteal == (c[1] == 1), "shown, not changed");
                    foreach (var pick in new[] { 1, 0, 2 })
                    {
                        seg.Pick(pick);
                        if (pick == c[2] && pick == 1) continue;      // already on it: nothing is picked
                        Check(h.S.Dev("A").AutoDefault == (pick == 1) && h.S.Dev("A").NoSteal == (pick == 2), "picking " + pick);
                    }
                }
                finally { w.Dispose(); }
            }
        }

        static KeyValuePair<float[], int> Out(float[] a) => new KeyValuePair<float[], int>(a, 16000);

        // Sonar: the default output ("Gaming") is silent, the song plays on "Media" / "Aux"
        static void ShazamJobOtherOutput()
        {
            var got = new List<ShazamOutcome>(); int calls = 0;
            var j = new ShazamJob(null, (o, f) => got.Add(o))
            {
                Heard = a => new List<KeyValuePair<float[], int>> { Out(Music(4)), Out(new float[16000 * 4]), Out(new float[16000 * 4]) },
                Recognizer = s => { calls++; return new ShazamFind { Title = "T" }; }, Rate = 16000, Marks = new[] { 0, 0, 0 }
            };
            j.Run();
            Check(got.SequenceEqual(new[] { ShazamOutcome.Found }) && calls == 1, "found from the playing output: " + string.Join(",", got));
            got.Clear(); calls = 0;
            var all = new ShazamJob(null, (o, f) => got.Add(o))
            {
                Heard = a => new List<KeyValuePair<float[], int>> { Out(new float[16000 * 4]), Out(new float[16000 * 4]) },
                Recognizer = s => { calls++; return null; }, Rate = 16000, Marks = new[] { 0, 0, 0 }
            };
            all.Run();
            Check(got.SequenceEqual(new[] { ShazamOutcome.Silence }) && calls == 0, "every output silent: nothing is playing");
        }

        static void ShazamJobTwoOutputs()
        {
            var got = new List<ShazamOutcome>(); var tried = new List<int>();
            var game = Music(4).Select((v, i) => (float)Math.Sin(i * 0.37) * 0.9f).ToArray();
            var song = Music(4);
            var j = new ShazamJob(null, (o, f) => got.Add(o))
            {
                Heard = a => new List<KeyValuePair<float[], int>> { Out(game), Out(song), Out(Music(4)) },
                Recognizer = s => { tried.Add(s.PeakCount); return tried.Count == 2 ? new ShazamFind { Title = "T" } : null; },
                Rate = 16000, Marks = new[] { 0, 0, 0 }
            };
            j.Run();
            Check(got.SequenceEqual(new[] { ShazamOutcome.Found }) && tried.Count == 2, "the second output found it in the first try: " + tried.Count);
            got.Clear(); tried.Clear();
            var k = new ShazamJob(null, (o, f) => got.Add(o))
            {
                Heard = a => new List<KeyValuePair<float[], int>> { Out(song), Out(song), Out(song) },
                Recognizer = s => { tried.Add(1); return null; }, Rate = 16000, Marks = new[] { 0, 0, 0 }
            };
            k.Run();
            Check(got.SequenceEqual(new[] { ShazamOutcome.NotFound }) && tried.Count == 3 * ShazamJob.MaxOutputsPerTry, "at most two outputs per try: " + tried.Count);
        }

        static void ShazamRepeat()
        {
            var t = new DateTime(2026, 12, 3, 2, 42, 35);
            var list = new List<ShazamFind> { new ShazamFind { Time = t, Title = "Alchemist", Artist = "Alan Jones", Key = "430832263" } };
            Check(ShazamHistory.IsRepeat(list, new ShazamFind { Time = t.AddMinutes(2), Title = "Alchemist", Artist = "Alan Jones", Key = "430832263" }, TimeSpan.FromMinutes(10)), "same key, 2 min later");
            Check(ShazamHistory.IsRepeat(list, new ShazamFind { Time = t.AddMinutes(2), Title = "alchemist", Artist = "alan jones", Key = "" }, TimeSpan.FromMinutes(10)), "same title and artist");
            Check(!ShazamHistory.IsRepeat(list, new ShazamFind { Time = t.AddMinutes(30), Title = "Alchemist", Artist = "Alan Jones", Key = "430832263" }, TimeSpan.FromMinutes(10)), "later on it counts again");
            Check(!ShazamHistory.IsRepeat(list, new ShazamFind { Time = t.AddMinutes(1), Title = "Ring Of Fortune", Artist = "Eri Sasaki", Key = "271991534" }, TimeSpan.FromMinutes(10)), "another song");
            Check(!ShazamHistory.IsRepeat(new List<ShazamFind>(), list[0], TimeSpan.FromMinutes(10)), "empty history");
        }

        static void ShazamWhen()
        {
            var now = new DateTime(2026, 12, 3, 20, 0, 0);
            Check(ShazamList.Day(new DateTime(2026, 12, 3, 9, 5, 0), now) == "Today", "today");
            Check(ShazamList.Day(new DateTime(2026, 12, 2, 23, 59, 0), now) == "Yesterday", "yesterday");
            Check(ShazamList.Day(new DateTime(2026, 11, 20, 8, 0, 0), now) == "20 November", "this year");
            Check(ShazamList.Day(new DateTime(2025, 1, 2, 8, 0, 0), now) == "2 January 2025", "older");
        }

        static void Click(Control c, Point p)
        {
            C(c, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0));
            C(c, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0));
        }
        static Point Mid(Rectangle r) => new Point(r.X + r.Width / 2, r.Y + r.Height / 2);

        static void ShazamStripCompact()
        {
            var h = Host();
            var p = Flyout(h);
            try
            {
                Check(p.StripShownForTest && p.StripCompactForTest, "compact strip with nothing playing");
                Check(!p.StripPartForTest("np#shz").IsEmpty && p.StripPartForTest("np#play").IsEmpty, "only the song button");
                int bottom = p.Bottom;
                h.Media = new NowPlaying { Title = "S", Artist = "A", Playing = true };
                p.Relayout(); Pump(30);
                Check(!p.StripCompactForTest && !p.StripPartForTest("np#play").IsEmpty, "full strip with media");
                var shz = p.StripPartForTest("np#shz"); var prev = p.StripPartForTest("np#prev");
                Check(shz.Right <= prev.Left, "song button sits left of previous");
            }
            finally { p.Dispose(); }
        }

        static void ShazamStripClicks()
        {
            var h = Host();
            var p = Flyout(h);
            try
            {
                Click(p, Mid(p.StripPartForTest("np#shz")));
                Check(h.ShazamClicks == 1, "song button starts listening");
                h.ShazamPhase = ShazamPhase.Found;
                h.ShazamFound = new ShazamFind { Title = "Song", Artist = "Band", Spotify = "https://open.spotify.com/track/x" };
                p.Relayout(); Pump(30);
                C(p, "OnMouseLeave", EventArgs.Empty); p.FoldSongCard(); Pump(600);
                Check(!p.StripCompactForTest, "found shows the full strip with the cover");
                Click(p, Mid(p.StripPartForTest("np#yt")));
                Click(p, Mid(p.StripPartForTest("np#sp")));
                Check(h.Opened.SequenceEqual(new[] { h.ShazamFound.YouTubeUrl, "https://open.spotify.com/track/x" }), "links: " + string.Join(" ", h.Opened));
                var foundR = p.StripPartForTest("np#found");
                Check(!foundR.IsEmpty, "found area is clickable");
                Click(p, Mid(foundR));
                Check(p.SongCardOpenForTest, "clicking found song opens song card");
                Click(p, Mid(p.SongCardPartForTest("song#copy")));
                Check(h.Copied == "Band - Song" && p.SongCardCopiedForTest, "card Copy copies artist - title: " + h.Copied);
            }
            finally { p.Dispose(); }
        }

        static void ShazamPulseMath()
        {
            var s0 = ShazamPulse.Evaluate(0);
            var sNeg = ShazamPulse.Evaluate(-3.5);
            Check(s0.Cycle == 0f && sNeg.Cycle == 0f, "negative time clamps to 0");
            Check(s0.Ring0.Alpha == 0f && s0.Ring0.Radius == 0f, "ring 0 starts invisible at origin");
            Check(s0.Ring1.Progress >= 0.49f && s0.Ring1.Progress <= 0.51f && s0.Ring1.Alpha > 0.1f, "ring 1 is half a cycle ahead");
            Check(s0.DiscScale == 1f && s0.GlyphScale == 1f, "breathe starts at 1");

            var mid = ShazamPulse.Evaluate(ShazamPulse.PeriodSeconds * 0.5);
            Check(mid.DiscScale > 1.04f && mid.DiscScale <= 1.07f, "disc breathes out at half cycle: " + mid.DiscScale);
            Check(mid.GlyphScale > 1.06f && mid.GlyphScale <= 1.09f, "glyph breathes out at half cycle: " + mid.GlyphScale);

            var wrap = ShazamPulse.Evaluate(ShazamPulse.PeriodSeconds * 3.0 + 0.35);
            var first = ShazamPulse.Evaluate(0.35);
            Check(Math.Abs(wrap.Cycle - first.Cycle) < 1e-4f && Math.Abs(wrap.Ring0.Alpha - first.Ring0.Alpha) < 1e-4f, "wraps cleanly across periods");

            float prevR = -1f;
            for (int i = 0; i < 20; i++)
            {
                var st = ShazamPulse.Evaluate(ShazamPulse.PeriodSeconds * i / 20.0);
                Check(st.Ring0.Radius >= prevR && st.Ring0.Radius <= 1f, "ring radius expands monotonically");
                Check(st.Ring0.Alpha >= 0f && st.Ring0.Alpha <= 1f, "ring alpha stays in [0,1]");
                prevR = st.Ring0.Radius;
            }
        }

        static void ShazamPulseTimerLifecycle()
        {
            var h = Host();
            var p = Flyout(h);
            try
            {
                Check(!p.PulseRunningForTest, "idle: pulse timer is off");
                h.ShazamPhase = ShazamPhase.Listening;
                p.Relayout(); Pump(30);
                Check(p.PulseRunningForTest, "visible + listening: pulse timer runs");

                // song found -> timer stops immediately
                h.ShazamPhase = ShazamPhase.Found;
                h.ShazamFound = new ShazamFind { Title = "Track", Artist = "Artist" };
                p.Relayout(); Pump(30);
                Check(!p.PulseRunningForTest, "found: pulse timer stops");

                // listening -> message/error -> timer stops
                h.ShazamPhase = ShazamPhase.Listening;
                p.Relayout(); Pump(30);
                Check(p.PulseRunningForTest, "listening again: pulse timer runs");
                h.ShazamPhase = ShazamPhase.Message; h.ShazamMessage = "Couldn't find it";
                p.Relayout(); Pump(30);
                Check(!p.PulseRunningForTest, "message/timeout: pulse timer stops");

                // listening -> flyout hides -> timer stops immediately and stays off while hidden
                h.ShazamPhase = ShazamPhase.Listening;
                p.Relayout(); Pump(30);
                Check(p.PulseRunningForTest, "listening before hide");
                p.HidePanel(); Pump(30);
                Check(!p.PulseRunningForTest, "hide: pulse timer stops");
                p.Relayout(); Pump(30);
                Check(!p.PulseRunningForTest, "hidden + listening: pulse timer stays off");
            }
            finally { p.Dispose(); }
        }

        static void ShazamSongCard()
        {
            // album parsed from Shazam sections metadata when present
            const string withAlbum = @"{""matches"":[{""id"":""1""}],""track"":{""key"":""99"",""title"":""Nightcall"",""subtitle"":""Kavinsky"",""sections"":[{""type"":""SONG"",""metadata"":[{""title"":""Album"",""text"":""OutRun""}]}]}}";
            var parsed = ShazamClient.Parse(withAlbum);
            Check(parsed != null && parsed.Album == "OutRun" && parsed.CopyText == "Kavinsky - Nightcall", "album & copy text parsed");
            Check(new ShazamFind { Title = "Instrumental" }.CopyText == "Instrumental", "title-only copy text");

            var h = Host();
            var p = Flyout(h);
            try
            {
                // missing art fallback paints cleanly without throwing
                h.ShazamPhase = ShazamPhase.Found;
                h.ShazamFound = new ShazamFind { Title = "Nightcall", Artist = "Kavinsky", Album = "OutRun", Spotify = "https://open.spotify.com/track/0U0ldCRmgCqhVvD6ksG63j" };
                h.Panel = p;
                var song = h.ShazamFound;
                Action again = () => { h.ShazamPhase = ShazamPhase.Found; h.ShazamFound = new ShazamFind { Title = song.Title, Artist = song.Artist }; p.Relayout(); Pump(600); };
                p.Relayout(); Pump(600);
                Check(p.SongCardOpenForTest && p.Visible, "the bar grows into the card by itself");
                using (var bmp = new Bitmap(p.ClientSize.Width, p.ClientSize.Height))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Theme.Bg);
                    p.PaintAll(g);
                }

                // card actions: YouTube, Spotify, Copy
                Click(p, Mid(p.SongCardPartForTest("song#yt")));
                Click(p, Mid(p.SongCardPartForTest("song#sp")));
                Check(h.Opened.SequenceEqual(new[] { h.ShazamFound.YouTubeUrl, h.ShazamFound.SpotifyUrl }), "card links open");
                Click(p, Mid(p.SongCardPartForTest("song#copy")));
                Check(h.Copied == "Kavinsky - Nightcall" && p.SongCardCopiedForTest, "card copy sets Copied state");
                Check(p.SongCardOpenForTest && p.Visible, "Copy keeps card and flyout open");

                // Esc closes the card without closing the flyout
                var msg = new Message();
                C(p, "ProcessCmdKey", new object[] { msg, Keys.Escape });
                Check(!p.SongCardOpenForTest && p.Visible && h.Dismissed == 1, "Esc closes card only, flyout stays visible");

                again();
                Click(p, Mid(p.SongCardPartForTest("song#close")));
                Check(!p.SongCardOpenForTest && p.Visible && h.Dismissed == 2, "close x dismisses card");

                // folds to the bar showing the song; a click opens it again
                again();
                C(p, "OnMouseLeave", EventArgs.Empty);
                p.FoldSongCard(); Pump(600);
                Check(!p.SongCardOpenForTest && !p.StripPartForTest("np#found").IsEmpty, "folded");
                Click(p, Mid(p.StripPartForTest("np#found"))); Pump(600);
                Check(p.SongCardOpenForTest, "reopened");

                // with cover art bitmap + HidePanel dismisses card cleanly
                using (var art = new Bitmap(64, 64))
                {
                    using (var g = Graphics.FromImage(art)) g.Clear(Color.Crimson);
                    h.ShazamFound.Art = art;
                    again(); h.ShazamFound.Art = art; p.Relayout();
                    using (var bmp = new Bitmap(p.ClientSize.Width, p.ClientSize.Height))
                    using (var g = Graphics.FromImage(bmp)) { g.Clear(Theme.Bg); p.PaintAll(g); }
                    p.HidePanel();
                    Check(!p.SongCardOpenForTest && !p.Visible, "HidePanel closes card");
                }
            }
            finally { p.Dispose(); }
        }

        static void ShazamHoverTooltip()
        {
            var h = Host();
            var p = Flyout(h);
            try
            {
                Check(p.ShazamHoverLabelForTest == null, "no tooltip before hover");
                var btn = Mid(p.StripPartForTest("np#shz"));
                C(p, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, btn.X, btn.Y, 0));
                Check(p.ShazamHoverLabelForTest == "What song is this?", "idle hover shows Shazam: " + p.ShazamHoverLabelForTest);

                foreach (var m in new[] { ThemeMode.Dark, ThemeMode.Oled, ThemeMode.Light })
                {
                    h.SetTheme(m);
                    using (var bmp = new Bitmap(p.ClientSize.Width, p.ClientSize.Height))
                    using (var g = Graphics.FromImage(bmp)) { g.Clear(Theme.Bg); p.PaintAll(g); }
                }

                h.ShazamPhase = ShazamPhase.Listening;
                p.Relayout(); Pump(30);
                Check(p.ShazamHoverLabelForTest == "Click to stop", "listening hover says click to stop: " + p.ShazamHoverLabelForTest);

                C(p, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, 2, 2, 0));
                Check(p.ShazamHoverLabelForTest == null, "moving away clears tooltip");
            }
            finally { p.Dispose(); Theme.SetMode(ThemeMode.Dark); }
        }

        static void ShazamStripOff()
        {
            var h = Host();
            h.S.ShazamButton = false;
            var p = Flyout(h);
            try
            {
                Check(!p.StripShownForTest, "no strip with nothing playing and the button off");
                h.Media = new NowPlaying { Title = "S", Playing = true };
                p.Relayout(); Pump(30);
                Check(p.StripShownForTest && p.StripPartForTest("np#shz").IsEmpty, "media strip without the song button");
                Check(Settings.Parse(new[] { "shazambutton=0" }).ShazamButton == false && new Settings().ShazamButton, "setting, on by default");
            }
            finally { p.Dispose(); }
        }
    }
}
