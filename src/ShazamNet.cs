// Part of Echoa, GPL-3.0. The Shazam signature and request are ported from SongRec
// (https://github.com/marin-m/SongRec, GPL-3.0, by marin-m).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;

namespace Echoa
{
    // one song Echoa found (a row of shazams.csv)
    sealed class ShazamFind
    {
        public DateTime Time;
        public string Title = "", Artist = "", Album = "", Spotify = "", Cover = "", Key = "";
        public System.Drawing.Bitmap Art;   // the flyout's copy of the cover (not saved)

        public string Query => (Artist + " " + Title).Trim();
        public string CopyText => Artist.Length > 0 ? Artist + " - " + Title : Title;
        public string YouTubeUrl => "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(Query);
        public string SpotifyUrl => Spotify.Length > 0 ? Spotify : "https://open.spotify.com/search/" + Uri.EscapeDataString(Query);
    }

    // Shazam said 429: asked too often
    sealed class ShazamBusyException : WebException
    {
        public ShazamBusyException() : base("song button: Shazam is busy (429)") { }
    }

    // Asks Shazam's servers about a signature, the way SongRec does (fingerprinting/communication.rs).
    // This is Shazam's unofficial endpoint: it can stop working whenever Shazam changes it.
    static class ShazamClient
    {
        public const int TimeoutMs = 10000;
        static readonly string[] Agents =
        {
            "Dalvik/2.1.0 (Linux; U; Android 5.0.2; VS980 4G Build/LRX22G)",
            "Dalvik/2.1.0 (Linux; U; Android 5.1.1; SM-P905V Build/LMY47X)",
            "Dalvik/2.1.0 (Linux; U; Android 6.0.1; SM-G920F Build/MMB29K)",
            "Dalvik/2.1.0 (Linux; U; Android 5.0; SM-G900F Build/LRX21T)",
            "Dalvik/2.1.0 (Linux; U; Android 6.0.1; SM-G928F Build/MMB29K)",
            "Dalvik/2.1.0 (Linux; U; Android 5.1.1; SM-J500FN Build/LMY48B)",
        };
        static readonly Random rnd = new Random();

        public static string RequestUrl(Guid a, Guid b) =>
            "https://amp.shazam.com/discovery/v5/en/US/android/-/tag/" + a.ToString("D").ToUpperInvariant() + "/" + b.ToString("D")
            + "?sync=true&webv3=true&sampling=true&connected=&shazamapiversion=v3&sharehub=true&video=v3";

        public static string RequestBody(ShazamSignature sig, long timestampMs)
        {
            string ts = timestampMs.ToString(CultureInfo.InvariantCulture);
            return "{\"geolocation\":{\"altitude\":300,\"latitude\":45,\"longitude\":2},"
                + "\"signature\":{\"samplems\":" + sig.SampleMs.ToString(CultureInfo.InvariantCulture) + ",\"timestamp\":" + ts + ",\"uri\":\"" + sig.ToUri() + "\"},"
                + "\"timestamp\":" + ts + ",\"timezone\":\"Europe/Paris\"}";
        }

        static void EnsureTls12()
        {
            // .NET 4.8 follows the system (TLS 1.2/1.3) unless something pinned an older list
            var p = ServicePointManager.SecurityProtocol;
            if (p != SecurityProtocolType.SystemDefault && (p & SecurityProtocolType.Tls12) == 0)
                ServicePointManager.SecurityProtocol = p | SecurityProtocolType.Tls12;
        }

        // null = no match. Throws on network or server trouble. 'started' receives the request so it can be aborted.
        public static ShazamFind Recognize(ShazamSignature sig, int limitMs, Action<WebRequest> started)
        {
            EnsureTls12();
            long now = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
            var req = (HttpWebRequest)WebRequest.Create(RequestUrl(Guid.NewGuid(), Guid.NewGuid()));
            req.Method = "POST";
            req.ContentType = "application/json";
            lock (rnd) req.UserAgent = Agents[rnd.Next(Agents.Length)];
            req.Headers["Content-Language"] = "en_US";
            req.Timeout = limitMs;
            req.ReadWriteTimeout = limitMs;
            req.ProtocolVersion = HttpVersion.Version11;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            started?.Invoke(req);
            byte[] body = Encoding.UTF8.GetBytes(RequestBody(sig, now));
            req.ContentLength = body.Length;
            string json;
            // one deadline for the whole request (Timeout alone counts each step, and not DNS)
            using (Deadline(req, limitMs))
            {
                try
                {
                    using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var rs = resp.GetResponseStream())
                        json = ReadAll(rs, 4 * 1024 * 1024);
                }
                catch (WebException ex) when (ex.Response is HttpWebResponse r && (int)r.StatusCode == 429) { throw new ShazamBusyException(); }
            }
            return Parse(json);
        }

        static IDisposable Deadline(WebRequest req, int ms) =>
            new System.Threading.Timer(_ => { try { req.Abort(); } catch { } }, null, ms, System.Threading.Timeout.Infinite);

        static string ReadAll(Stream s, int max)
        {
            var ms = new MemoryStream();
            var buf = new byte[16384];
            int n;
            while ((n = s.Read(buf, 0, buf.Length)) > 0)
            {
                ms.Write(buf, 0, n);
                if (ms.Length > max) throw new InvalidDataException("response too large");
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        // Shazam's answer -> the song, or null when it found nothing
        public static ShazamFind Parse(string json)
        {
            var root = MiniJson.Parse(json) as Dictionary<string, object>;
            if (root == null) throw new InvalidDataException("not a JSON object");
            if (!(MiniJson.Get(root, "track") is Dictionary<string, object> track)) return null;
            var matches = MiniJson.Get(root, "matches") as List<object>;
            if (matches != null && matches.Count == 0) return null;
            var f = new ShazamFind
            {
                Time = DateTime.Now,
                Title = Clean(MiniJson.Str(track, "title")),
                Artist = Clean(MiniJson.Str(track, "subtitle")),
                Key = SafeKey(MiniJson.Str(track, "key")),
            };
            if (f.Title.Length == 0) return null;
            if (MiniJson.Get(track, "sections") is List<object> sections)
                foreach (var sec in sections)
                {
                    if (!(MiniJson.Get(sec, "metadata") is List<object> meta)) continue;
                    foreach (var m in meta)
                    {
                        if (!string.Equals(MiniJson.Str(m, "title"), "Album", StringComparison.OrdinalIgnoreCase)) continue;
                        string alb = Clean(MiniJson.Str(m, "text"));
                        if (alb.Length > 0) { f.Album = alb; break; }
                    }
                    if (f.Album.Length > 0) break;
                }
            string cover = MiniJson.Str(MiniJson.Get(track, "images"), "coverarthq");
            if (cover.Length == 0) cover = MiniJson.Str(MiniJson.Get(track, "images"), "coverart");
            if (cover.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) f.Cover = cover;
            if (MiniJson.Get(MiniJson.Get(track, "hub"), "providers") is List<object> providers)
                foreach (var p in providers)
                {
                    if (!string.Equals(MiniJson.Str(p, "type"), "SPOTIFY", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!(MiniJson.Get(p, "actions") is List<object> actions)) continue;
                    foreach (var a in actions)
                    {
                        string url = SpotifyLink(MiniJson.Str(a, "uri"));
                        if (url != null) { f.Spotify = url; break; }
                    }
                    if (f.Spotify.Length > 0) break;
                }
            if (f.Key.Length == 0) f.Key = FallbackKey(f);
            return f;
        }

        // spotify:track:ID / spotify:search:QUERY / an open.spotify.com link -> a web link (anything else: none)
        public static string SpotifyLink(string uri)
        {
            uri = (uri ?? "").Trim();
            if (uri.StartsWith("spotify:track:", StringComparison.OrdinalIgnoreCase))
            {
                string id = uri.Substring(14);
                foreach (char c in id) if (!char.IsLetterOrDigit(c)) return null;
                return id.Length > 0 ? "https://open.spotify.com/track/" + id : null;
            }
            if (uri.StartsWith("spotify:search:", StringComparison.OrdinalIgnoreCase))
            {
                string q;
                try { q = Uri.UnescapeDataString(uri.Substring(15)); } catch { return null; }
                q = q.Trim();
                return q.Length > 0 ? "https://open.spotify.com/search/" + Uri.EscapeDataString(q) : null;
            }
            if (Uri.TryCreate(uri, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host.Equals("open.spotify.com", StringComparison.OrdinalIgnoreCase))
                return u.AbsoluteUri;
            return null;
        }

        // no track key in the answer: a stable name for the cover file, from the artist and title
        internal static string FallbackKey(ShazamFind f)
        {
            var b = Encoding.UTF8.GetBytes(f.Artist + "|" + f.Title);
            uint a = ShazamSignature.Crc32(b, 0, b.Length);
            Array.Reverse(b);
            return "t" + a.ToString("x8") + ShazamSignature.Crc32(b, 0, b.Length).ToString("x8");
        }

        static string Clean(string s) => (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim();

        static string SafeKey(string k)
        {
            var sb = new StringBuilder();
            foreach (char c in k ?? "") if (char.IsLetterOrDigit(c) && c < 128) sb.Append(c);
            return sb.Length > 40 ? sb.ToString(0, 40) : sb.ToString();
        }

        // cover art into %APPDATA%\Echoa\shazam\<key>.jpg (kept between runs); false if it couldn't be fetched
        public static bool FetchCover(ShazamFind f, string dir, Action<WebRequest> started)
        {
            if (f.Cover.Length == 0 || f.Key.Length == 0) return false;
            string path = Path.Combine(dir, f.Key + ".jpg");
            if (File.Exists(path)) return true;
            EnsureTls12();
            var req = (HttpWebRequest)WebRequest.Create(f.Cover);
            req.Timeout = TimeoutMs;
            req.ReadWriteTimeout = TimeoutMs;
            lock (rnd) req.UserAgent = Agents[rnd.Next(Agents.Length)];
            started?.Invoke(req);
            byte[] data;
            using (Deadline(req, TimeoutMs))
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var rs = resp.GetResponseStream())
            {
                var ms = new MemoryStream();
                var buf = new byte[16384];
                int n;
                while ((n = rs.Read(buf, 0, buf.Length)) > 0) { ms.Write(buf, 0, n); if (ms.Length > 8 * 1024 * 1024) return false; }
                data = ms.ToArray();
            }
            // only keep it if it really is a picture
            using (var img = System.Drawing.Image.FromStream(new MemoryStream(data))) { if (img.Width < 8) return false; }
            Directory.CreateDirectory(dir);
            string tmp = path + ".tmp";
            File.WriteAllBytes(tmp, data);
            if (File.Exists(path)) File.Delete(tmp); else File.Move(tmp, path);
            return true;
        }
    }

    // a small JSON reader (objects, arrays, strings, numbers, true/false/null), enough for Shazam's answers
    static class MiniJson
    {
        public static object Parse(string s)
        {
            int i = 0;
            var v = Value(s, ref i, 0);
            Ws(s, ref i);
            if (i != s.Length) throw new FormatException("JSON: trailing text at " + i);
            return v;
        }

        public static object Get(object o, string key) => o is Dictionary<string, object> d && d.TryGetValue(key, out var v) ? v : null;
        public static string Str(object o, string key) => Get(o, key) as string ?? "";

        static void Ws(string s, ref int i) { while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) i++; }

        static object Value(string s, ref int i, int depth)
        {
            if (depth > 64) throw new FormatException("JSON: too deep");
            Ws(s, ref i);
            if (i >= s.Length) throw new FormatException("JSON: unexpected end");
            char c = s[i];
            if (c == '{')
            {
                i++;
                var d = new Dictionary<string, object>();
                Ws(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return d; }
                while (true)
                {
                    Ws(s, ref i);
                    if (i >= s.Length || s[i] != '"') throw new FormatException("JSON: expected a key at " + i);
                    string k = Str(s, ref i);
                    Ws(s, ref i);
                    if (i >= s.Length || s[i] != ':') throw new FormatException("JSON: expected : at " + i);
                    i++;
                    d[k] = Value(s, ref i, depth + 1);
                    Ws(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == '}') { i++; return d; }
                    throw new FormatException("JSON: expected , or } at " + i);
                }
            }
            if (c == '[')
            {
                i++;
                var l = new List<object>();
                Ws(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return l; }
                while (true)
                {
                    l.Add(Value(s, ref i, depth + 1));
                    Ws(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == ']') { i++; return l; }
                    throw new FormatException("JSON: expected , or ] at " + i);
                }
            }
            if (c == '"') return Str(s, ref i);
            if (Word(s, ref i, "true")) return true;
            if (Word(s, ref i, "false")) return false;
            if (Word(s, ref i, "null")) return null;
            int start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            if (i == start) throw new FormatException("JSON: unexpected '" + c + "' at " + i);
            if (!double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double num)) throw new FormatException("JSON: bad number at " + start);
            return num;
        }

        static bool Word(string s, ref int i, string w)
        {
            if (string.CompareOrdinal(s, i, w, 0, w.Length) != 0) return false;
            i += w.Length;
            return true;
        }

        static string Str(string s, ref int i)
        {
            i++;   // opening quote
            var sb = new StringBuilder();
            while (true)
            {
                if (i >= s.Length) throw new FormatException("JSON: unterminated string");
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) throw new FormatException("JSON: bad escape");
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 > s.Length || !int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int u)) throw new FormatException("JSON: bad \\u");
                        sb.Append((char)u);
                        i += 4;
                        break;
                    default: throw new FormatException("JSON: bad escape \\" + e);
                }
            }
        }
    }

    // %APPDATA%\Echoa\shazams.csv: time,title,artist,spotify,cover,key (oldest first). Never replaced by updates;
    // a file Echoa can't read completely is never written over.
    static class ShazamHistory
    {
        public static string FilePath => Path.Combine(Settings.Dir, "shazams.csv");
        public static string CoverDir => Path.Combine(Settings.Dir, "shazam");
        const string Header = "time,title,artist,spotify,cover,key";
        const string TimeFormat = "yyyy-MM-dd HH:mm:ss";

        public static List<ShazamFind> Load(string path, out bool blocked)
        {
            blocked = false;
            var list = new List<ShazamFind>();
            if (!File.Exists(path)) return list;
            string[] lines;
            try { lines = File.ReadAllLines(path, Encoding.UTF8); }
            catch (Exception ex) { Log.Crash(ex); blocked = true; return list; }
            foreach (var line in lines)
            {
                if (line.Trim().Length == 0 || line.Trim() == Header) continue;
                var f = Row(line);
                if (f == null) { blocked = true; continue; }   // keep what we can show, but never write over the file
                list.Add(f);
            }
            return list;
        }

        static ShazamFind Row(string line)
        {
            var c = SplitCsv(line);
            if (c == null || c.Count < 3) return null;
            if (!DateTime.TryParseExact(c[0], TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return null;
            var f = new ShazamFind { Time = t, Title = c[1], Artist = c[2] };
            if (c.Count > 3) f.Spotify = ShazamClient.SpotifyLink(c[3]) ?? "";
            if (c.Count > 4 && c[4].StartsWith("https://", StringComparison.OrdinalIgnoreCase)) f.Cover = c[4];
            if (c.Count > 5) f.Key = c[5];
            foreach (char ch in f.Key) if (!(char.IsLetterOrDigit(ch) && ch < 128)) { f.Key = ""; break; }
            return f.Title.Length > 0 ? f : null;
        }

        public static bool Save(string path, List<ShazamFind> list)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var sb = new StringBuilder();
                sb.Append(Header).Append("\r\n");
                foreach (var f in list)
                    sb.Append(Csv(f.Time.ToString(TimeFormat, CultureInfo.InvariantCulture))).Append(',').Append(Csv(f.Title)).Append(',').Append(Csv(f.Artist)).Append(',')
                      .Append(Csv(f.Spotify)).Append(',').Append(Csv(f.Cover)).Append(',').Append(Csv(f.Key)).Append("\r\n");
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(true));   // with BOM, so Excel shows accents right
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
                return true;
            }
            catch (Exception ex) { Log.Crash(ex); return false; }
        }

        static string Csv(string v)
        {
            v = (v ?? "").Replace("\r", " ").Replace("\n", " ");
            // a leading = + - @ would run as a formula in Excel
            if (v.Length > 0 && "=+-@".IndexOf(v[0]) >= 0) v = "'" + v;
            return v.IndexOfAny(new[] { ',', '"' }) >= 0 || v.StartsWith(" ") || v.EndsWith(" ") ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        }

        internal static List<string> SplitCsv(string line)
        {
            var r = new List<string>();
            var sb = new StringBuilder();
            bool q = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (q)
                {
                    if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                    else if (c == '"') q = false;
                    else sb.Append(c);
                }
                else if (c == '"' && sb.Length == 0) q = true;
                else if (c == ',') { r.Add(Unformula(sb.ToString())); sb.Clear(); }
                else sb.Append(c);
            }
            if (q) return null;
            r.Add(Unformula(sb.ToString()));
            return r;
        }

        static string Unformula(string v) => v.Length > 1 && v[0] == '\'' && "=+-@".IndexOf(v[1]) >= 0 ? v.Substring(1) : v;

        // the same song as the last saved find, a few minutes ago (a second click on the same song): don't save it twice
        public static bool IsRepeat(List<ShazamFind> list, ShazamFind f, TimeSpan within)
        {
            if (list.Count == 0) return false;
            var last = list[list.Count - 1];
            bool same = last.Key.Length > 0 && last.Key == f.Key
                || string.Equals(last.Title, f.Title, StringComparison.OrdinalIgnoreCase) && string.Equals(last.Artist, f.Artist, StringComparison.OrdinalIgnoreCase);
            return same && f.Time - last.Time >= TimeSpan.Zero && f.Time - last.Time <= within;
        }

        public static string CoverPath(ShazamFind f) => f.Key.Length == 0 ? null : Path.Combine(CoverDir, f.Key + ".jpg");

        // a square copy of the cached cover, or null (read into memory, so the file is never kept open)
        public static System.Drawing.Bitmap LoadCover(ShazamFind f, int px)
        {
            try
            {
                string p = CoverPath(f);
                if (p == null || !File.Exists(p)) return null;
                using (var src = System.Drawing.Image.FromStream(new MemoryStream(File.ReadAllBytes(p))))
                {
                    int side = Math.Min(src.Width, src.Height);
                    var bmp = new System.Drawing.Bitmap(px, px);
                    using (var g = System.Drawing.Graphics.FromImage(bmp))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                        g.DrawImage(src, new System.Drawing.Rectangle(0, 0, px, px), new System.Drawing.Rectangle((src.Width - side) / 2, (src.Height - side) / 2, side, side), System.Drawing.GraphicsUnit.Pixel);
                    }
                    return bmp;
                }
            }
            catch { return null; }
        }

        // the cached cover of a find nobody else in the list uses
        public static void DeleteCover(ShazamFind f, List<ShazamFind> remaining)
        {
            try
            {
                if (f.Key.Length == 0 || remaining.Exists(x => x.Key == f.Key)) return;
                string p = CoverPath(f);
                if (p != null && File.Exists(p)) File.Delete(p);
            }
            catch (Exception ex) { Log.Crash(ex); }
        }
    }
}
