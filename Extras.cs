using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

// Lyrics, the Tarn row and the Azalea page.
partial class Islet
{
    const double LyricPill = 440;

    readonly Border lyricBox = new Border();
    readonly TextBlock lyricNow = Text("", 15, Ink), lyricNext = Text("", 12, Dim);
    List<LyricChoice> choices;
    int pick;
    double offset;
    string album = "";
    readonly StackPanel lyricTools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock lyricOffset = Text("0.0", 10.5, Dim), lyricSource = Text("", 9.5, Dim);
    Button lyricWrong;
    string lyricKey = "", pillLine = "";
    int lyricAt = -2;
    DateTime trackStamp;

    Tarn tarn = Tarn.FromLink(Vault.Load("tarn"));
    Azalea azalea = Azalea.FromText(Vault.Load("azalea"));
    readonly DockPanel tarnRow = new DockPanel();
    readonly TextBlock tarnNext = Text("", 12, Dim);
    Button heart, shuffle, repeat;
    bool askingTarn;

    readonly StackPanel azaleaPage = new StackPanel();
    readonly TextBlock azaleaNote = Text("", 12, Dim);
    readonly UniformGrid azaleaList = new UniformGrid { Columns = 2 };

    static string AppPath(string folder, string exe)
    {
        return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), folder, exe);
    }

    // Re-measures the open island after something on a page appears or disappears.
    void Refit()
    {
        if (!expanded) return;
        openTall = OpenHeight();
        MoveTo(Wide, openTall);
    }

    // The closed pill carries the lyric line; the open island already shows it lower down.
    string Headline()
    {
        if (pillLine.Length > 0 && !expanded) return pillLine;
        return title.Text == "Nothing is playing" ? "Islet" : title.Text;
    }

    double PillWidth() { return pillLine.Length > 0 && !Docked ? LyricPill : Small; }

    void BuildLyrics(Panel page)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        lyricNow.FontWeight = FontWeights.SemiBold;
        lyricNow.TextTrimming = lyricNext.TextTrimming = TextTrimming.CharacterEllipsis;
        lyricNow.HorizontalAlignment = lyricNext.HorizontalAlignment = HorizontalAlignment.Center;
        words.Children.Add(lyricNow); words.Children.Add(lyricNext);
        words.Margin = new Thickness(0, 0, 0, 0);

        // Timing and "wrong lyrics": shown while the pointer is over the lyrics.
        lyricTools.Children.Add(IconButton("minus", "Lyrics half a second later", 24, 13, () => NudgeLyrics(0.5)));
        lyricOffset.Width = 28; lyricOffset.TextAlignment = TextAlignment.Center;
        lyricTools.Children.Add(lyricOffset);
        lyricTools.Children.Add(IconButton("plus", "Lyrics half a second sooner", 24, 13, () => NudgeLyrics(-0.5)));
        lyricWrong = IconButton("flag", "Wrong lyrics: try the next result", 24, 13, NextLyrics);
        lyricTools.Children.Add(lyricWrong);
        foreach (UIElement b in lyricTools.Children) if (b is Button) ((Button)b).Margin = new Thickness(1, 0, 1, 0);
        lyricTools.Visibility = Visibility.Hidden;
        lyricSource.Opacity = 0.55; lyricSource.VerticalAlignment = VerticalAlignment.Bottom; lyricSource.MaxWidth = 160;
        lyricSource.TextTrimming = TextTrimming.CharacterEllipsis;

        var layers = new Grid();
        layers.Children.Add(words); layers.Children.Add(lyricSource); layers.Children.Add(lyricTools);
        lyricBox.Height = 50; lyricBox.Margin = new Thickness(0, 12, 0, 0); lyricBox.ClipToBounds = true;
        lyricBox.Background = Brushes.Transparent; // so the pointer is seen over the empty parts too
        lyricBox.Child = layers; lyricBox.Visibility = Visibility.Collapsed;
        lyricBox.MouseEnter += delegate { if (Lines() != null) lyricTools.Visibility = Visibility.Visible; };
        lyricBox.MouseLeave += delegate { lyricTools.Visibility = Visibility.Hidden; };
        page.Children.Add(lyricBox);
    }

    List<LyricLine> Lines()
    {
        return choices != null && pick < choices.Count && trackLength > TimeSpan.Zero ? choices[pick].Lines : null;
    }

    void NudgeLyrics(double by)
    {
        offset = Math.Round((offset + by) * 10) / 10;
        SaveLyricPick();
    }

    void NextLyrics()
    {
        if (choices == null || choices.Count < 2) return;
        pick = (pick + 1) % choices.Count;
        SaveLyricPick();
    }

    void SaveLyricPick()
    {
        LyricPicks.Set(lyricKey, offset, pick == 0 || choices == null ? "" : choices[pick].Id);
        lyricAt = -2;
        ShowLyricTools();
        FollowLyrics();
    }

    void ShowLyricTools()
    {
        lyricOffset.Text = offset == 0 ? "0.0" : (-offset).ToString("+0.0;-0.0", System.Globalization.CultureInfo.InvariantCulture);
        lyricWrong.Visibility = choices != null && choices.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        var shown = choices != null && pick < choices.Count ? choices[pick] : null;
        lyricSource.Text = shown == null || Lines() == null ? "" : pick > 0 && shown.Source != "Tarn" ? shown.Label : shown.Source;
    }

    bool PlaysInTarn()
    {
        try { return current != null && (current.SourceAppUserModelId ?? "").ToLowerInvariant().Contains("tarn"); }
        catch (Exception) { return false; }
    }

    // Called after each media read; starts a search when the song is a new one.
    async void WantLyrics()
    {
        bool wanted = prefs.Lyrics && current != null;
        var key = wanted ? artist.Text + "|" + title.Text : "";
        if (lyricBox.Visibility == Visibility.Visible != wanted)
        {
            lyricBox.Visibility = wanted ? Visibility.Visible : Visibility.Collapsed;
            Refit();
        }
        if (key == lyricKey) return;
        lyricKey = key; choices = null; pick = 0; offset = 0; lyricAt = -2;
        lyricTools.Visibility = Visibility.Hidden;
        ShowLyricTools();
        ShowLyric(wanted ? "Looking for lyrics" : "", "", "");
        if (!wanted) return;

        string singer = artist.Text, song = title.Text, record = album;
        double seconds = trackLength.TotalSeconds;
        // Tarn has the lyrics YouTube Music shows; lrclib fills in the alternatives.
        var link = PlaysInTarn() ? tarn : null;
        var found = await Task.Run(() =>
        {
            var list = Lyrics.Find(singer, song, record, seconds);
            var own = link == null ? null : Lyrics.FromTarn(link.Lyrics());
            if (own == null) return list;
            list = list == null ? new List<LyricChoice>() : new List<LyricChoice>(list);
            list.Insert(0, own);
            return list;
        });
        if (key != lyricKey) return;
        choices = found; lyricAt = -2;
        offset = LyricPicks.Offset(key);
        var saved = LyricPicks.Pick(key);
        pick = found == null ? 0 : Math.Max(0, found.FindIndex(c => c.Id == saved && saved.Length > 0));
        ShowLyricTools();
        if (found == null) ShowLyric("Could not reach lrclib.net", "", "");
        else if (found.Count == 0) ShowLyric("No synced lyrics for this song", "", "");
        else if (trackLength <= TimeSpan.Zero) { choices = null; ShowLyricTools(); ShowLyric("This player does not report its position", "", ""); }
    }

    void ShowLyric(string now, string next, string pill)
    {
        lyricNow.Text = now; lyricNext.Text = next;
        lyricNow.Foreground = next.Length > 0 || pill.Length > 0 ? Ink : Dim;
        if (now.Length > 0) Fly(lyricNow);
        if (next.Length > 0) Fly(lyricNext);
        var shown = prefs.LyricsInPill ? pill : "";
        if (shown == pillLine) return;
        pillLine = shown;
        if (timerEnd == null) glance.Text = Headline();
        Fly(glance);
        if (!expanded && banner == None && Math.Abs(wideGoal - PillWidth()) > 1) MoveTo(PillWidth(), Bar);
    }

    // A new line rises into place from below.
    static void Fly(UIElement line)
    {
        var rise = line.RenderTransform as TranslateTransform;
        if (rise == null) line.RenderTransform = rise = new TranslateTransform();
        rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(360))
            { EasingFunction = new BackEase { Amplitude = 0.45 } });
        line.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(280)));
    }

    void FollowLyrics()
    {
        var lyrics = Lines();
        if (lyrics == null || lyrics.Count == 0) return;
        double at = trackAt.TotalSeconds + (playing ? (DateTime.Now - trackStamp).TotalSeconds : 0) + 0.2 - offset;
        int index = lyrics.FindLastIndex(l => l.At <= at);
        if (index == lyricAt) return;
        lyricAt = index;
        var now = index < 0 || lyrics[index].Text.Length == 0 ? "..." : lyrics[index].Text;
        var next = index + 1 < lyrics.Count ? lyrics[index + 1].Text : "";
        ShowLyric(now, next.Length > 0 ? next : " ", index >= 0 && playing ? lyrics[index].Text : "");
    }

    void BuildTarnRow(Panel page)
    {
        heart = IconButton("heart", "Like in Tarn", 34, 18, () => TellTarn("like"));
        shuffle = IconButton("shuffle", "Shuffle in Tarn", 34, 18, () => TellTarn("shuffle"));
        repeat = IconButton("repeat", "Repeat in Tarn", 34, 18, () => TellTarn("repeat"));
        foreach (var button in new[] { heart, shuffle, repeat })
        {
            DockPanel.SetDock(button, Dock.Right);
            tarnRow.Children.Add(button);
        }
        tarnNext.TextTrimming = TextTrimming.CharacterEllipsis;
        tarnRow.Children.Add(tarnNext);
        tarnRow.Margin = new Thickness(4, 10, 0, 0);
        tarnRow.Visibility = Visibility.Collapsed;
        page.Children.Add(tarnRow);
    }

    async void PollTarn()
    {
        var link = tarn;
        if (link == null)
        {
            if (tarnRow.Visibility == Visibility.Visible) { tarnRow.Visibility = Visibility.Collapsed; Refit(); }
            return;
        }
        if (askingTarn) return;
        askingTarn = true;
        var state = await Task.Run(() => link.State());
        askingTarn = false;
        if (link != tarn) return;

        bool answered = state != null;
        heart.IsEnabled = shuffle.IsEnabled = repeat.IsEnabled = answered;
        if (!answered) tarnNext.Text = "Tarn is not answering. Copy its remote link again in Settings.";
        else
        {
            var queue = Web.Get(state, "queue") as System.Collections.IEnumerable;
            var after = queue == null ? null : queue.Cast<object>().Skip(1).FirstOrDefault();
            tarnNext.Text = after == null ? "Tarn: nothing queued after this" : "Up next: " + Web.Text(after, "title");
            Lit(heart, Web.Flag(state, "liked"), Web.Flag(state, "liked") ? "heart-full" : "heart");
            Lit(shuffle, Web.Flag(state, "shuffle"), "shuffle");
            var mode = Web.Text(state, "repeat");
            Lit(repeat, mode == "all" || mode == "one", mode == "one" ? "repeat-one" : "repeat");
        }
        if (tarnRow.Visibility != Visibility.Visible) { tarnRow.Visibility = Visibility.Visible; Refit(); }
    }

    void Lit(Button button, bool on, string icon)
    {
        ((Icon)button.Content).Kind = icon;
        if (on) button.Foreground = accent; else button.Foreground = Ink;
    }

    async void TellTarn(string command)
    {
        var link = tarn;
        if (link == null) return;
        await Task.Run(() => link.Command(command));
        await Task.Delay(250);
        PollTarn();
    }

    void BuildAppButtons(DockPanel foot)
    {
        var azaleaExe = AppPath("Azalea", "azalea.exe");
        var tarnExe = AppPath("Tarn", "tarn.exe");
        if (azalea != null || File.Exists(azaleaExe))
        {
            var servers = IconButton("server", "Azalea servers", 32, 18, () => { GoTo(azaleaPage); LoadHosts(); });
            DockPanel.SetDock(servers, Dock.Right);
            foot.Children.Add(servers);
        }
        if (File.Exists(tarnExe))
        {
            var music = IconButton("music", "Open Tarn", 32, 18, () => Launch(tarnExe));
            DockPanel.SetDock(music, Dock.Right);
            foot.Children.Add(music);
        }
    }

    void Launch(string path)
    {
        try { Process.Start(path); }
        catch (System.ComponentModel.Win32Exception) { settingsNote.Text = "Windows could not start " + System.IO.Path.GetFileName(path) + "."; }
    }

    void BuildAzaleaPage()
    {
        azaleaPage.Margin = new Thickness(16, 4, 16, 14);
        azaleaPage.Visibility = Visibility.Collapsed;

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var open = Btn("Open Azalea", () => Launch(AppPath("Azalea", "azalea.exe")));
        open.Padding = new Thickness(14, 0, 14, 0);
        DockPanel.SetDock(open, Dock.Right);
        header.Children.Add(open);
        var back = IconButton("back", "Back", 32, 16, () => GoTo(mainPage));
        header.Children.Add(back);
        var heading = Text("Azalea servers", 17, Ink);
        heading.FontWeight = FontWeights.SemiBold; heading.Margin = new Thickness(8, 0, 0, 0);
        header.Children.Add(heading);
        azaleaPage.Children.Add(header);

        azaleaNote.TextWrapping = TextWrapping.Wrap;
        azaleaNote.Margin = new Thickness(8, 4, 8, 4);
        azaleaPage.Children.Add(azaleaNote);
        azaleaPage.Children.Add(azaleaList);
    }

    async void LoadHosts()
    {
        azaleaList.Children.Clear();
        var link = azalea;
        if (link == null)
        {
            Say("Not connected. In Azalea turn on AI tools (MCP), copy the setup command, then press Connect in Islet's settings.");
            return;
        }
        Say("Asking Azalea for your servers");
        var hosts = await Task.Run(() => link.Hosts());
        if (hosts == null) { Say("Azalea is not answering. Check that it is open and AI tools (MCP) is on."); return; }
        if (hosts.Count == 0) { Say("No servers saved in Azalea yet."); return; }

        azaleaList.Children.Clear();
        foreach (var item in hosts.Take(10))
        {
            var host = item;
            var words = new StackPanel();
            words.Children.Add(new TextBlock { Text = host.Name, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
            words.Children.Add(new TextBlock { Text = host.User + "@" + host.Address, FontSize = 11, Foreground = Dim, TextTrimming = TextTrimming.CharacterEllipsis });
            var row = new DockPanel();
            row.Children.Add(words);
            var button = Btn(row, () => ConnectVia(host));
            button.MouseRightButtonUp += delegate { CopySsh(host); };
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.MinHeight = 44; button.Margin = new Thickness(3);
            Label(button, "Connect to " + host.Name);
            button.ToolTip = "Click to connect in Azalea. Right-click copies the ssh command.";
            azaleaList.Children.Add(button);
        }
        Say(hosts.Count > 10 ? "Showing 10 of " + hosts.Count + ". Click one to connect." : "Click a server to connect in Azalea.");
    }

    void Say(string note) { azaleaNote.Text = note; Refit(); }

    void CopySsh(Server host)
    {
        // Names come from another program, so only plain characters go into a command line.
        var plain = @"^[A-Za-z0-9._%:][A-Za-z0-9._%:\-]*$";
        if (!Regex.IsMatch(host.User ?? "", plain) || !Regex.IsMatch(host.Address ?? "", plain))
        {
            Say("This server has unusual characters in its name or user, so no command was copied.");
            return;
        }
        try
        {
            Clipboard.SetText("ssh " + host.User + "@" + host.Address + (host.Port == 22 ? "" : " -p " + host.Port));
            Say("Copied. Paste it into a terminal.");
        }
        catch (COMException) { Say("The clipboard is busy. Try again."); }
    }

    // Connection strings carry tokens and stay out of the clipboard history.
    static bool LooksSecret(string text)
    {
        return text.Contains("Bearer ") || Tarn.FromLink(text) != null;
    }

    string Connect(bool isTarn)
    {
        string text;
        try { text = Clipboard.ContainsText() ? Clipboard.GetText() : ""; }
        catch (COMException) { return "The clipboard is busy. Try again."; }

        if (isTarn)
        {
            var link = Tarn.FromLink(text);
            if (link == null) return "In Tarn turn on the phone remote, copy its link, then press Connect.";
            if (!Vault.Save("tarn", link.Saved)) return "Could not save the Tarn link.";
            tarn = link;
            PollTarn();
        }
        else
        {
            var link = Azalea.FromText(text);
            if (link == null) return "In Azalea open Settings, AI tools (MCP), copy the setup command, then press Connect.";
            if (!Vault.Save("azalea", link.Saved)) return "Could not save the Azalea connection.";
            azalea = link;
        }
        history.Remove(text);
        ShowClips(null);
        return "";
    }

    void Disconnect(bool isTarn)
    {
        Vault.Save(isTarn ? "tarn" : "azalea", null);
        if (isTarn) { tarn = null; PollTarn(); } else azalea = null;
    }
}
