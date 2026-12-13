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

// Lines is null when lrclib.net could not be reached, and empty when it has no timed lyrics.
static class Lyrics
{
    static readonly Dictionary<string, List<LyricLine>> cache = new Dictionary<string, List<LyricLine>>();

    public static List<LyricLine> Find(string artist, string title, double seconds)
    {
        var key = artist + "|" + title;
        lock (cache)
        {
            List<LyricLine> known;
            if (cache.TryGetValue(key, out known)) return known;
        }

        var name = Clean(title);
        var singer = Regex.Split(artist, @",|&| x | feat\.? | ft\.? ", RegexOptions.IgnoreCase)[0].Trim();
        var lines = Ask(singer, name, seconds);
        // Video uploads often put "Artist - Title" in the title and the channel in the artist field.
        var parts = name.Split(new[] { " - " }, 2, StringSplitOptions.None);
        if (lines != null && lines.Count == 0 && parts.Length == 2) lines = Ask(parts[0].Trim(), parts[1].Trim(), seconds);

        if (lines != null) lock (cache) cache[key] = lines;
        return lines;
    }

    static string Clean(string title)
    {
        var s = Regex.Replace(title, @"[\(\[][^\)\]]*(official|video|audio|lyric|visuali[sz]er|remaster|clip|4k|hd)[^\)\]]*[\)\]]", "", RegexOptions.IgnoreCase);
        s = s.Split('|')[0];
        s = Regex.Replace(s, @"\s(feat\.?|ft\.?)\s.*$", "", RegexOptions.IgnoreCase);
        return Regex.Replace(s, @"\s+", " ").Trim();
    }

    static List<LyricLine> Ask(string artist, string title, double seconds)
    {
        var query = "artist_name=" + Uri.EscapeDataString(artist) + "&track_name=" + Uri.EscapeDataString(title);
        var raw = Web.Send("https://lrclib.net/api/search?" + query, null, null, null);
        var found = Web.Parse(raw) as IEnumerable;
        if (found == null) return null;

        // Prefer the entry whose length is closest to what is playing, so the timing matches.
        string best = null;
        double gap = double.MaxValue;
        foreach (var item in found)
        {
            var synced = Web.Text(item, "syncedLyrics");
            if (string.IsNullOrEmpty(synced)) continue;
            double length = Web.Get(item, "duration") == null ? 0 : Convert.ToDouble(Web.Get(item, "duration"), CultureInfo.InvariantCulture);
            double off = seconds > 0 ? Math.Abs(length - seconds) : 0;
            if (off < gap) { gap = off; best = synced; }
        }
        return best == null || gap > 12 ? new List<LyricLine>() : ParseTimed(best);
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

// Tarn's phone remote. The link changes every time Tarn restarts.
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

    public bool Command(string name) { return Web.Send(root + "/api/cmd", "X-Tarn-Token", token, "{\"cmd\":\"" + name + "\"}") != null; }
}

class Server { public string Name, User, Address; public int Port; }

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
                hosts.Add(new Server { Name = Web.Text(row, "name"), User = Web.Text(row, "username"), Address = Web.Text(row, "hostname"), Port = port });
            }
            return hosts;
        }
        return null;
    }
}
