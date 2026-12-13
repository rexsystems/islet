using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

// Everything Islet asks of the outside: lyrics from lrclib.net, and Tarn and Azalea on this computer.
static class Web
{
    static Web() { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; }

    // Returns null when the server cannot be reached or says no.
    public static string Send(string url, string headerName, string headerValue, string body)
    {
        try
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "Islet/0.2";
            request.Timeout = 8000;
            request.AllowAutoRedirect = false; // a token must never follow a redirect
            if (request.RequestUri.IsLoopback) request.Proxy = null;
            if (headerName != null) request.Headers[headerName] = headerValue;
            if (body != null)
            {
                var bytes = Encoding.UTF8.GetBytes(body);
                request.Method = "POST";
                request.ContentType = "application/json";
                request.ServicePoint.Expect100Continue = false;
                using (var stream = request.GetRequestStream()) stream.Write(bytes, 0, bytes.Length);
            }
            using (var response = request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                return reader.ReadToEnd();
        }
        catch (WebException) { return null; }
        catch (IOException) { return null; }
    }

    public static object Parse(string json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try { return new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 }.DeserializeObject(json); }
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    public static object Get(object node, string key)
    {
        var map = node as IDictionary<string, object>;
        object value;
        return map != null && map.TryGetValue(key, out value) ? value : null;
    }

    public static string Text(object node, string key) { return Convert.ToString(Get(node, key), CultureInfo.InvariantCulture); }
    public static bool Flag(object node, string key) { var v = Get(node, key); return v is bool && (bool)v; }
}

class LyricLine { public double At; public string Text; }

// One set of timed lyrics and where it came from. Score ranks lrclib results against the song.
class LyricChoice { public string Id, Source, Label; public List<LyricLine> Lines; public double Score; }

// Synced lyrics from lrclib.net, asked in several ways: lrclib's own exact match, a search on the
// cleaned title, the "Artist - Title" form video uploads use, and free text. Every synced result is
// scored on title, artist and length, so "wrong lyrics" can step to the next best one.
// Find returns null when lrclib.net could not be reached, and an empty list when it has nothing.
static class Lyrics
{
    static readonly Dictionary<string, List<LyricChoice>> cache = new Dictionary<string, List<LyricChoice>>();

    public static List<LyricChoice> Find(string artist, string title, string album, double seconds)
    {
        var key = artist + "|" + title;
        lock (cache)
        {
            List<LyricChoice> known;
            if (cache.TryGetValue(key, out known)) return known;
        }

        var name = Clean(title);
        var singer = FirstArtist(artist);
        var all = new List<LyricChoice>();
        bool reached = false;

        if (seconds > 0)
        {
            var url = "https://lrclib.net/api/get?artist_name=" + Uri.EscapeDataString(singer) + "&track_name=" + Uri.EscapeDataString(name)
                + "&duration=" + Math.Round(seconds).ToString(CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(album)) url += "&album_name=" + Uri.EscapeDataString(album);
            var exact = Web.Parse(Web.Send(url, null, null, null));
            if (exact != null) { reached = true; Take(all, new[] { exact }, singer, name, seconds); }
        }
        // Always searched too, so "wrong lyrics" has others to offer.
        reached |= Search(all, "track_name=" + Uri.EscapeDataString(name) + "&artist_name=" + Uri.EscapeDataString(singer), singer, name, seconds);
        var parts = name.Split(new[] { " - " }, 2, StringSplitOptions.None);
        if (!Good(all) && parts.Length == 2)
        {
            var a = parts[0].Trim(); var t = Clean(parts[1]);
            reached |= Search(all, "track_name=" + Uri.EscapeDataString(t) + "&artist_name=" + Uri.EscapeDataString(a), a, t, seconds);
        }
        if (!Good(all)) reached |= Search(all, "q=" + Uri.EscapeDataString(singer + " " + name), singer, name, seconds);
        if (!reached) return null;

        all.RemoveAll(c => c.Score <= 0.9);
        all.Sort((x, y) => y.Score.CompareTo(x.Score));
        if (all.Count > 8) all.RemoveRange(8, all.Count - 8);
        lock (cache) cache[key] = all;
        return all;
    }

    static bool Good(List<LyricChoice> all) { return all.Exists(c => c.Score > 2.4); }

    static bool Search(List<LyricChoice> all, string query, string artist, string title, double seconds)
    {
        var found = Web.Parse(Web.Send("https://lrclib.net/api/search?" + query, null, null, null)) as IEnumerable;
        if (found == null) return false;
        Take(all, found, artist, title, seconds);
        return true;
    }

    static void Take(List<LyricChoice> all, IEnumerable items, string artist, string title, double seconds)
    {
        foreach (var item in items)
        {
            var synced = Web.Text(item, "syncedLyrics");
            if (string.IsNullOrWhiteSpace(synced)) continue;
            double length = Web.Get(item, "duration") == null ? 0 : Convert.ToDouble(Web.Get(item, "duration"), CultureInfo.InvariantCulture);
            double gap = seconds > 0 && length > 0 ? Math.Abs(length - seconds) : 0;
            if (gap > 15) continue;
            var id = Web.Text(item, "id");
            if (all.Exists(c => c.Id == id)) continue;
            var theirTitle = Web.Text(item, "trackName"); var theirArtist = Web.Text(item, "artistName");
            var lines = ParseTimed(synced);
            if (lines.Count == 0) continue;
            all.Add(new LyricChoice { Id = id, Source = "lrclib.net", Label = theirArtist + " – " + theirTitle, Lines = lines,
                Score = 2 * Likeness(Clean(theirTitle), title) + Likeness(theirArtist, artist) - gap / 8 });
        }
    }

    // Shared words over all words, after folding case and punctuation: 1 is the same, 0 nothing alike.
    static double Likeness(string a, string b)
    {
        var x = Words(a); var y = Words(b);
        if (x.Count == 0 || y.Count == 0) return 0;
        int shared = x.FindAll(w => y.Contains(w)).Count;
        return (double)shared / Math.Max(x.Count, y.Count);
    }

    static List<string> Words(string s)
    {
        var list = new List<string>();
        foreach (Match m in Regex.Matches((s ?? "").ToLowerInvariant(), @"[\p{L}\p{N}]+")) list.Add(m.Value);
        return list;
    }

    public static string FirstArtist(string artist)
    {
        return Regex.Split(artist ?? "", @",|&| x | feat\.? | ft\.? | - Topic$", RegexOptions.IgnoreCase)[0].Trim();
    }

    public static string Clean(string title)
    {
        var s = Regex.Replace(title ?? "", @"[\(\[][^\)\]]*(official|video|audio|lyric|visuali[sz]er|remaster|clip|4k|hd|live|explicit|mv)[^\)\]]*[\)\]]", "", RegexOptions.IgnoreCase);
        s = s.Split('|')[0];
        s = Regex.Replace(s, @"\s[\(\[]?(feat\.?|ft\.?|featuring)\s.*$", "", RegexOptions.IgnoreCase);
        return Regex.Replace(s, @"\s+", " ").Trim();
    }

    // Tarn's own lyrics for its current song, from YouTube Music. Only synced ones are used.
    public static LyricChoice FromTarn(object answer)
    {
        if (answer == null || !Web.Flag(answer, "synced")) return null;
        var rows = Web.Get(answer, "lines") as IEnumerable;
        if (rows == null) return null;
        var lines = new List<LyricLine>();
        foreach (var row in rows)
        {
            var at = Web.Get(row, "start_ms");
            if (at == null) continue;
            lines.Add(new LyricLine { At = Convert.ToDouble(at, CultureInfo.InvariantCulture) / 1000, Text = Web.Text(row, "text").Trim() });
        }
        return lines.Count == 0 ? null : new LyricChoice { Id = "tarn", Source = "Tarn", Label = "Tarn", Lines = lines, Score = 10 };
    }

    public static List<LyricLine> ParseTimed(string text)
    {
        var lines = new List<LyricLine>();
        foreach (var row in text.Split('\n'))
        {
            var tags = Regex.Matches(row, @"\[(\d+):(\d+(?:\.\d+)?)\]");
            if (tags.Count == 0) continue;
            var last = tags[tags.Count - 1];
            var words = row.Substring(last.Index + last.Length).Trim();
            foreach (Match tag in tags)
                lines.Add(new LyricLine { Text = words,
                    At = int.Parse(tag.Groups[1].Value) * 60 + double.Parse(tag.Groups[2].Value, CultureInfo.InvariantCulture) });
        }
        lines.Sort((a, b) => a.At.CompareTo(b.At));
        return lines;
    }
}

// What the user picked per song: a timing offset in seconds and which result to show.
// Kept in %APPDATA%\Islet\lyrics.txt as key, offset and result id separated by tabs.
static class LyricPicks
{
    static readonly string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Islet", "lyrics.txt");
    static Dictionary<string, KeyValuePair<double, string>> all;

    static Dictionary<string, KeyValuePair<double, string>> All()
    {
        if (all != null) return all;
        all = new Dictionary<string, KeyValuePair<double, string>>();
        try
        {
            if (File.Exists(FilePath))
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    var parts = line.Split('\t');
                    double offset;
                    if (parts.Length == 3 && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out offset))
                        all[parts[0]] = new KeyValuePair<double, string>(offset, parts[2]);
                }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return all;
    }

    public static double Offset(string key) { KeyValuePair<double, string> v; return All().TryGetValue(key, out v) ? v.Key : 0; }
    public static string Pick(string key) { KeyValuePair<double, string> v; return All().TryGetValue(key, out v) ? v.Value : ""; }

    public static void Set(string key, double offset, string pick)
    {
        if (key.Contains("\t") || key.Contains("\n")) return;
        if (offset == 0 && string.IsNullOrEmpty(pick)) All().Remove(key);
        else All()[key] = new KeyValuePair<double, string>(offset, pick ?? "");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            var lines = new List<string>();
            foreach (var pair in All()) lines.Add(pair.Key + "\t" + pair.Value.Key.ToString(CultureInfo.InvariantCulture) + "\t" + pair.Value.Value);
            File.WriteAllLines(FilePath, lines, Encoding.UTF8);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

// Saved connections, encrypted for the current Windows user.
static class Vault
{
    static string PathOf(string name)
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Islet", name + ".bin");
    }

    public static string Load(string name)
    {
        try
        {
            if (!File.Exists(PathOf(name))) return null;
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(PathOf(name)), null, DataProtectionScope.CurrentUser));
        }
        catch (IOException) { return null; }
        catch (CryptographicException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public static bool Save(string name, string value)
    {
        try
        {
            if (value == null) { File.Delete(PathOf(name)); return true; }
            Directory.CreateDirectory(Path.GetDirectoryName(PathOf(name)));
            File.WriteAllBytes(PathOf(name), ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
            return true;
        }
        catch (IOException) { return false; }
        catch (CryptographicException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}

// Tarn's phone remote. Newer Tarn keeps the link across restarts; older ones make a new one each time.
class Tarn
{
    public readonly string Saved;
    readonly string root, token;

    Tarn(string saved, string port, string token)
    {
        Saved = saved; this.token = token;
        root = "http://127.0.0.1:" + port;
    }

    public static Tarn FromLink(string link)
    {
        var m = Regex.Match(link ?? "", @"^\s*http://[0-9\.]+:(\d{2,5})/#([0-9a-fA-F]{32,96})\s*$");
        return m.Success ? new Tarn(link.Trim(), m.Groups[1].Value, m.Groups[2].Value) : null;
    }

    public object State() { return Web.Parse(Web.Send(root + "/api/state", "X-Tarn-Token", token, null)); }

    public object Lyrics() { return Web.Parse(Web.Send(root + "/api/lyrics", "X-Tarn-Token", token, null)); }

    public bool Command(string name) { return Web.Send(root + "/api/cmd", "X-Tarn-Token", token, "{\"cmd\":\"" + name + "\"}") != null; }
}

class Server { public string Id, Name, User, Address; public int Port; }

// Azalea's local MCP server. Islet only ever asks it for the host list.
class Azalea
{
    public readonly string Saved;
    readonly string url, token;

    Azalea(string url, string token)
    {
        this.url = url; this.token = token;
        Saved = url + " Bearer " + token;
    }

    // Accepts the command or the JSON that Azalea offers to copy. Only addresses on this computer are allowed.
    public static Azalea FromText(string text)
    {
        var where = Regex.Match(text ?? "", @"http://(127\.0\.0\.1|localhost):\d{2,5}/mcp");
        var key = Regex.Match(text ?? "", @"Bearer\s+([A-Za-z0-9_\-\.\+/=]{16,})");
        return where.Success && key.Success ? new Azalea(where.Value, key.Groups[1].Value) : null;
    }

    public List<Server> Hosts()
    {
        var call = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"list_hosts\",\"arguments\":{}}}";
        var answer = Web.Parse(Web.Send(url, "Authorization", "Bearer " + token, call));
        var content = Web.Get(Web.Get(answer, "result"), "content") as IEnumerable;
        if (content == null) return null;
        foreach (var part in content)
        {
            var rows = Web.Parse(Web.Text(part, "text")) as IEnumerable;
            if (rows == null) return null;
            var hosts = new List<Server>();
            foreach (var row in rows)
            {
                int port;
                if (!int.TryParse(Web.Text(row, "port"), out port)) port = 22;
                hosts.Add(new Server { Id = Web.Text(row, "id"), Name = Web.Text(row, "name"), User = Web.Text(row, "username"), Address = Web.Text(row, "hostname"), Port = port });
            }
            return hosts;
        }
        return null;
    }
}
