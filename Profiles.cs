using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;

partial class Islet
{
    // Only these fields travel with a profile. Connections, privacy and startup are global.
    static readonly string[] ProfileFields = {
        "Glass", "Clear", "CoverColor", "Accent", "HideFullscreen", "WidgetStyle",
        "WidgetLines", "WidgetShape", "WidgetCover", "WidgetText", "WidgetPlay", "WidgetProgress", "SlideMinutes"
    };
    static readonly string[,] WindowsFields = {
        { Personalize, "AppsUseLightTheme", "0" }, { Personalize, "SystemUsesLightTheme", "0" },
        { Personalize, "EnableTransparency", "1" }, { Personalize, "ColorPrevalence", "0" },
        { Advanced, "TaskbarAl", "1" }, { "Search", "SearchboxTaskbarMode", "1" },
        { Advanced, "HideFileExt", "1" }, { Advanced, "Hidden", "2" }, { Advanced, "ShowSecondsInSystemClock", "0" },
        { Advanced, "HideIcons", "0" }, { Advanced, "ShowTaskViewButton", "1" }, { Advanced, "TaskbarDa", "1" },
        { Advanced, "EnableSnapAssistFlyout", "1" }, { Advanced, "UseCompactMode", "0" },
        { @"Explorer\CabinetState", "FullPath", "0" }
    };

    static bool SupportedField(string name)
    {
        return Windows11 || (name != "TaskbarAl" && name != "TaskbarDa" && name != "EnableSnapAssistFlyout" && name != "UseCompactMode");
    }

    static string ProfilePath(string name) { return DataFile("profile-" + name.ToLowerInvariant() + ".txt"); }

    void SaveProfile(string name)
    {
        try
        {
            var lines = new List<string>();
            foreach (var key in ProfileFields) lines.Add(key + "=" + typeof(Prefs).GetField(key).GetValue(prefs));
            for (int i = 0; i < WindowsFields.GetLength(0); i++)
                if (SupportedField(WindowsFields[i,1])) lines.Add(WindowsFields[i,1] + "=" + ExplorerSetting(WindowsFields[i,0], WindowsFields[i,1], int.Parse(WindowsFields[i,2])));
            lines.Add("AutoHide=" + AutoHide());
            if (Windows11) lines.Add("ClassicMenu=" + ClassicMenu());
            Directory.CreateDirectory(Path.GetDirectoryName(PrefsFile));
            File.WriteAllLines(ProfilePath(name), lines);
            Notice("Saved current settings to " + name + ".");
        }
        catch (Exception ex) { Notice("Could not save " + name + ". " + ex.Message); }
    }

    void ApplyProfile(string name)
    {
        try
        {
            var path = ProfilePath(name);
            if (!File.Exists(path))
            {
                bool work = name == "Lucru", night = name == "Noapte";
                Directory.CreateDirectory(Path.GetDirectoryName(PrefsFile));
                File.WriteAllLines(path, new[] {
                    "Glass=" + !night, "Clear=False", "CoverColor=False", "HideFullscreen=" + !work,
                    "Accent=" + (work ? "#5AA9FF" : night ? "#A78BFA" : "#FF6B6B"),
                    "WidgetStyle=" + (work ? "frost" : night ? "outline" : "accent"),
                    "AppsUseLightTheme=" + (work ? 1 : 0), "SystemUsesLightTheme=" + (work ? 1 : 0),
                    "AutoHide=" + !work
                });
            }
            var values = new Dictionary<string,string>();
            foreach (var line in File.ReadAllLines(path))
            {
                int at = line.IndexOf('=');
                if (at > 0) values[line.Substring(0, at)] = line.Substring(at + 1);
            }
            string value;
            foreach (var key in ProfileFields)
            {
                if (!values.TryGetValue(key, out value)) continue;
                var field = typeof(Prefs).GetField(key);
                if (key == "Accent" && !System.Text.RegularExpressions.Regex.IsMatch(value, "^#[0-9a-fA-F]{6}$")) continue;
                bool flag; int number;
                if (field.FieldType == typeof(string)) field.SetValue(prefs, value);
                else if (field.FieldType == typeof(bool) && bool.TryParse(value, out flag)) field.SetValue(prefs, flag);
                else if (field.FieldType == typeof(int) && int.TryParse(value, out number)) field.SetValue(prefs, number);
            }
            prefs.Clamp();
            bool failed = false;
            for (int i = 0; i < WindowsFields.GetLength(0); i++)
            {
                string key = WindowsFields[i,0], field = WindowsFields[i,1];
                if (!SupportedField(field)) continue;
                int n;
                if (!values.TryGetValue(field, out value) || !int.TryParse(value, out n) || n < 0 ||
                    n > (field == "SearchboxTaskbarMode" && Windows11 ? 3 : field == "Hidden" || field == "SearchboxTaskbarMode" ? 2 : 1)) continue;
                if (ExplorerSetting(key, field, int.Parse(WindowsFields[i,2])) != n) SetExplorer(key, field, n);
                failed |= ExplorerSetting(key, field, int.Parse(WindowsFields[i,2])) != n;
            }
            bool on = false;
            if (values.TryGetValue("AutoHide", out value) && bool.TryParse(value, out on) && AutoHide() != on) failed |= AutoHide(on) != on;
            bool restart = Windows11 && values.TryGetValue("ClassicMenu", out value) && bool.TryParse(value, out on) && ClassicMenu() != on;
            if (restart) { SetClassicMenu(on); failed |= ClassicMenu() != on; }
            Announce("ImmersiveColorSet");
            Announce("TraySettings");
            bool saved = ApplyPrefs();
            BuildSettings();
            if (settingsWindow == null) ShowPage(settingsPage);
            else settingsPage.Visibility = Visibility.Visible;
            if (!saved) { Refit(); return; }
            Notice(name + (failed ? " applied partially. Check Windows settings." : " applied.") +
                (restart ? " Restart Explorer for the menu change." : ""));
        }
        catch (Exception ex) { Notice("Could not apply " + name + ". " + ex.Message); }
    }

    void BuildProfiles(Panel panel)
    {
        Section(panel, "Apply a profile", "Changes the island, strip and Windows settings immediately.");
        Actions(panel, "Gaming", () => ApplyProfile("Gaming"), "Lucru", () => ApplyProfile("Lucru"), "Noapte", () => ApplyProfile("Noapte"));
        Section(panel, "Save current settings", "Replaces the selected profile. Wallpaper actions and device levels stay separate.");
        Actions(panel, "Save Gaming", () => SaveProfile("Gaming"), "Save Lucru", () => SaveProfile("Lucru"), "Save Noapte", () => SaveProfile("Noapte"));
    }
}
