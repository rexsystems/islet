using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Web.Script.Serialization;

static class Updater
{
    const string Repo = "https://github.com/rexsystems/islet/releases/download/";
    static string Self { get { return System.Reflection.Assembly.GetExecutingAssembly().Location; } }
    public class Asset { public string name { get; set; } }
    public class Release
    {
        public string tag_name { get; set; }
        public string published_at { get; set; }
        public Asset[] assets { get; set; }
    }

    class Client : WebClient
    {
        protected override WebRequest GetWebRequest(Uri uri)
        {
            var request = base.GetWebRequest(uri);
            request.Timeout = 30000;
            return request;
        }
    }

    public static byte[] Stage(bool nightly)
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        using (var client = new Client())
        {
            client.Headers["User-Agent"] = "Islet/" + BuildInfo.Version;
            var url = "https://api.github.com/repos/rexsystems/islet/releases/" + (nightly ? "tags/nightly" : "latest");
            Release release;
            try { release = new JavaScriptSerializer().Deserialize<Release>(client.DownloadString(url)); }
            catch (WebException ex)
            {
                var response = ex.Response as HttpWebResponse;
                if (response != null && response.StatusCode == HttpStatusCode.NotFound) return null;
                throw;
            }
            string tag = release.tag_name;
            if (nightly ? tag != "nightly" : !Regex.IsMatch(tag, @"^v\d+\.\d+\.\d+$")) throw new InvalidDataException();
            var asset = Array.Find(release.assets, a => Regex.IsMatch(a.name, @"^Islet-\d+\.\d+\.\d+(-dev\.[a-f0-9]{7})?-windows-portable\.zip$"));
            if (asset == null) throw new InvalidDataException("No Windows package in this release.");
            var version = asset.name.Substring(6).Replace("-windows-portable.zip", "");
            if (version == BuildInfo.Version) return null;
            int compare = new Version(version.Split('-')[0]).CompareTo(new Version(BuildInfo.Version.Split('-')[0]));
            if (compare < 0) return null;
            if (nightly)
            {
                if (!version.Contains("-dev.") || DateTimeOffset.Parse(release.published_at).UtcTicks <= BuildInfo.Built) return null;
            }
            else if (tag != "v" + version || (compare == 0 && !BuildInfo.Version.Contains("-dev."))) return null;

            string prefix = Repo + tag + "/";
            string sums = client.DownloadString(prefix + "SHA256SUMS.txt");
            var bytes = client.DownloadData(prefix + asset.name);
            Verify(bytes, sums, asset.name);
            if (!string.Equals(Path.GetFileName(Self), "Islet.exe", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Keep the executable named Islet.exe to update.");
            using (var zip = new ZipArchive(new MemoryStream(bytes)))
            {
                var entry = zip.GetEntry("Islet.exe");
                if (entry == null || entry.Length < 2 || entry.Length > 67108864) throw new InvalidDataException();
                using (var stream = entry.Open())
                using (var output = new MemoryStream())
                {
                    stream.CopyTo(output);
                    if (output.Length != entry.Length) throw new InvalidDataException();
                    return output.ToArray();
                }
            }
        }
    }

    public static void Verify(byte[] bytes, string sums, string name)
    {
        using (var sha = SHA256.Create())
        {
            string hash = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            if (Array.IndexOf(sums.Replace("\r", "").Split('\n'), hash + "  " + name) < 0)
                throw new InvalidDataException("Package checksum mismatch.");
        }
    }

    const string HelperName = @"^Islet\.update-[a-f0-9]{32}\.exe$";

    static void Discard(string file)
    {
        try { File.Delete(file); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // Keep verified bytes in memory until installation. An abandoned download leaves no executable.
    public static void Launch(byte[] verified, bool restart)
    {
        string staged = Path.Combine(Path.GetDirectoryName(Self), "Islet.update-" + Guid.NewGuid().ToString("N") + ".exe");
        bool created = false;
        try
        {
            using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                output.Write(verified, 0, verified.Length);
            }
            using (var input = new FileStream(staged, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var sha = SHA256.Create())
            {
                if (BitConverter.ToString(sha.ComputeHash(input)) != BitConverter.ToString(sha.ComputeHash(verified)))
                    throw new InvalidDataException("Staged update was modified.");
                var args = (restart ? "--replace " : "--replace-on-exit ") + Process.GetCurrentProcess().Id;
                using (var child = Process.Start(new ProcessStartInfo(staged, args) { UseShellExecute = false }))
                    if (child == null) throw new IOException("Could not start the updater.");
            }
        }
        catch
        {
            if (created) Discard(staged);
            throw;
        }
    }

    public static void Cleanup()
    {
        // Windows locks the helper until it exits. Retry only our uniquely named helpers.
        try
        {
            foreach (string file in Directory.GetFiles(Path.GetDirectoryName(Self), "Islet.update-*.exe"))
            {
                if (!Regex.IsMatch(Path.GetFileName(file), HelperName)) continue;
                for (int i = 0; i < 10 && File.Exists(file); i++)
                {
                    Discard(file);
                    if (File.Exists(file)) System.Threading.Thread.Sleep(150);
                }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // The verified executable runs from beside Islet while the old process releases its file.
    public static bool Finish(string[] args)
    {
        int pid;
        if (args.Length != 2 || (args[0] != "--replace" && args[0] != "--replace-on-exit") ||
            !int.TryParse(args[1], out pid) || !Regex.IsMatch(Path.GetFileName(Self), HelperName)) return false;
        bool restart = args[0] == "--replace";
        string target = Path.Combine(Path.GetDirectoryName(Self), "Islet.exe");
        string backup = Self + ".previous";
        bool replaced = false;
        try
        {
            try { using (var parent = Process.GetProcessById(pid)) if (!parent.WaitForExit(30000)) return true; }
            catch (ArgumentException) { }
            File.Copy(Self, Self + ".new");
            File.Replace(Self + ".new", target, backup);
            replaced = true;
            if (restart) Process.Start(target, "--open");
            Discard(backup);
        }
        catch (Exception ex)
        {
            try
            {
                if (replaced && File.Exists(backup)) File.Replace(backup, target, null);
                if (restart) Process.Start(target);
            }
            catch (Exception) { }
            if (restart) MessageBox.Show(ex.Message, "Islet update failed");
        }
        finally { Discard(Self + ".new"); }
        return true;
    }
}

partial class Islet
{
    bool checking;
    byte[] pendingUpdate;
    TextBlock updateStatus;
    Button installUpdate;

    void BuildUpdates(Panel panel)
    {
        Section(panel, "GitHub updates", "Islet " + BuildInfo.Version + "   ·   rexsystems/islet");
        Toggle(panel, "Automatic updates", "Check at launch and every 12 hours. Install on quit.", () => prefs.AutoUpdate, v => {
            prefs.AutoUpdate = v; SavePrefs(); if (v) CheckUpdates();
        });
        Toggle(panel, "Nightly builds", "Follow development releases instead of stable", () => prefs.Nightly, v => {
            if (checking) return;
            prefs.Nightly = v; SavePrefs();
            pendingUpdate = null;
            installUpdate.Visibility = Visibility.Collapsed;
            updateStatus.Text = "";
        });
        panel.Children.Add(Btn("Check for updates", CheckUpdates));
        updateStatus = Text("", 12, Dim);
        updateStatus.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(updateStatus);
        installUpdate = Btn("Install and restart", InstallUpdate);
        installUpdate.Visibility = pendingUpdate == null ? Visibility.Collapsed : Visibility.Visible;
        panel.Children.Add(installUpdate);
    }

    void StartUpdates()
    {
        Task.Run((Action)Updater.Cleanup);
        bool endingSession = false;
        Application.Current.SessionEnding += delegate { endingSession = true; };
        Application.Current.Exit += delegate
        {
            if (endingSession || !prefs.AutoUpdate || pendingUpdate == null) return;
            try { Updater.Launch(pendingUpdate, false); }
            catch (Exception) { } // Leave the installed version intact and retry next launch.
        };
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromHours(12) };
        timer.Tick += delegate { if (prefs.AutoUpdate) CheckUpdates(); };
        timer.Start();
        if (prefs.AutoUpdate) CheckUpdates();
    }

    async void CheckUpdates()
    {
        if (checking) return;
        checking = true;
        updateStatus.Text = "Checking GitHub…";
        bool nightly = prefs.Nightly;
        try
        {
            var latest = await Task.Run(() => Updater.Stage(nightly));
            pendingUpdate = latest;
            installUpdate.Visibility = pendingUpdate == null ? Visibility.Collapsed : Visibility.Visible;
            updateStatus.Text = pendingUpdate == null ? "No newer release on this channel." : "Download verified. Ready to restart.";
            if (pendingUpdate != null)
            {
                if (tray != null) tray.ShowBalloonTip(5000, "Islet update ready", "Open Settings → More to install and restart.", System.Windows.Forms.ToolTipIcon.Info);
            }
        }
        catch (Exception ex) { updateStatus.Text = "Update failed. " + ex.Message; }
        finally { checking = false; Refit(); }
    }

    void InstallUpdate()
    {
        if (pendingUpdate == null) return;
        try
        {
            Updater.Launch(pendingUpdate, true);
            pendingUpdate = null;
            Application.Current.Shutdown();
        }
        catch (Exception ex) { updateStatus.Text = ex.Message; }
    }
}
