//! Settings, kept as name=True / name=False lines like the Windows build, in ~/.config/islet.

use std::path::PathBuf;

#[derive(Clone, Debug, PartialEq)]
pub struct Prefs {
    pub glass: bool,
    pub clear: bool,
    pub cover_color: bool,
    pub song_popup: bool,
    pub volume_popup: bool,
    pub clipboard: bool,
    pub lyrics: bool,
    pub lyrics_in_pill: bool,
    pub in_taskbar: bool,
    pub spectrum: bool,
}

impl Default for Prefs {
    fn default() -> Self {
        Self {
            glass: true,
            clear: false,
            cover_color: true,
            song_popup: true,
            volume_popup: true,
            clipboard: true,
            lyrics: true,
            lyrics_in_pill: true,
            in_taskbar: false,
            // Reading the output is a recording stream, and KDE shows its microphone icon for it.
            spectrum: false,
        }
    }
}

pub fn dir() -> PathBuf {
    dirs::config_dir().unwrap_or_else(|| PathBuf::from(".")).join("islet")
}

fn file() -> PathBuf {
    dir().join("settings.txt")
}

impl Prefs {
    fn fields(&mut self) -> [(&'static str, &mut bool); 10] {
        [
            ("Glass", &mut self.glass),
            ("Clear", &mut self.clear),
            ("CoverColor", &mut self.cover_color),
            ("SongPopup", &mut self.song_popup),
            ("VolumePopup", &mut self.volume_popup),
            ("Clipboard", &mut self.clipboard),
            ("Lyrics", &mut self.lyrics),
            ("LyricsInPill", &mut self.lyrics_in_pill),
            ("InTaskbar", &mut self.in_taskbar),
            ("Spectrum", &mut self.spectrum),
        ]
    }

    /// The defaults, then whatever the file says. The error is for the settings page.
    pub fn load() -> (Self, Option<String>) {
        let mut prefs = Prefs::default();
        let text = match std::fs::read_to_string(file()) {
            Ok(text) => text,
            Err(e) if e.kind() == std::io::ErrorKind::NotFound => return (prefs, None),
            Err(_) => return (prefs, Some("Could not read your saved settings. Using the defaults.".into())),
        };
        for line in text.lines() {
            let Some((name, value)) = line.split_once('=') else { continue };
            let value = match value.trim() {
                "True" | "true" => true,
                "False" | "false" => false,
                _ => continue,
            };
            for (field, slot) in prefs.fields() {
                if field == name.trim() {
                    *slot = value;
                }
            }
        }
        (prefs, None)
    }

    pub fn save(&self) -> Result<(), String> {
        let mut copy = self.clone();
        let text: String = copy
            .fields()
            .iter()
            .map(|(name, value)| format!("{name}={}\n", if **value { "True" } else { "False" }))
            .collect();
        std::fs::create_dir_all(dir())
            .and_then(|_| std::fs::write(file(), text))
            .map_err(|_| "Could not save. This change lasts until you quit.".to_string())
    }
}

fn autostart_file() -> PathBuf {
    dirs::config_dir().unwrap_or_else(|| PathBuf::from(".")).join("autostart").join("islet.desktop")
}

pub fn starts_at_login() -> bool {
    autostart_file().exists()
}

/// Writes or removes ~/.config/autostart/islet.desktop, pointing at this executable.
pub fn set_start_at_login(on: bool) -> Result<(), String> {
    let path = autostart_file();
    if !on {
        return match std::fs::remove_file(&path) {
            Err(e) if e.kind() != std::io::ErrorKind::NotFound => Err("Could not remove the autostart entry.".into()),
            _ => Ok(()),
        };
    }
    // An AppImage runs from a temporary mount; the file it came from is in $APPIMAGE.
    let exe = std::env::var("APPIMAGE")
        .ok()
        .map(PathBuf::from)
        .or_else(|| std::env::current_exe().ok())
        .ok_or("Could not find where Islet is installed.")?;
    let exe = exe.to_string_lossy().replace('"', "");
    let entry = format!(
        "[Desktop Entry]\nType=Application\nName=Islet\nComment=A small island for the top of your screen\nExec=\"{exe}\"\nIcon=islet\nX-GNOME-Autostart-enabled=true\nNoDisplay=false\n"
    );
    std::fs::create_dir_all(path.parent().unwrap())
        .and_then(|_| std::fs::write(&path, entry))
        .map_err(|_| "Could not write the autostart entry.".into())
}
