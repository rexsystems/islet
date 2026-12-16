//! Tarn's phone remote and where its connection string is kept.

use std::os::unix::fs::PermissionsExt;
use std::path::PathBuf;

use regex::Regex;
use serde_json::{json, Value};

use crate::web;

/// Saved connections, readable only by this user (mode 0600 in ~/.config/islet).
pub mod vault {
    use super::*;

    fn path_of(name: &str) -> PathBuf {
        crate::prefs::dir().join(format!("{name}.conn"))
    }

    pub fn load(name: &str) -> Option<String> {
        std::fs::read_to_string(path_of(name)).ok().map(|s| s.trim().to_string()).filter(|s| !s.is_empty())
    }

    pub fn save(name: &str, value: Option<&str>) -> bool {
        let path = path_of(name);
        match value {
            None => std::fs::remove_file(&path).is_ok() || !path.exists(),
            Some(value) => {
                let _ = std::fs::create_dir_all(crate::prefs::dir());
                let file = std::fs::OpenOptions::new()
                    .write(true)
                    .create(true)
                    .truncate(true)
                    .open(&path);
                let Ok(mut file) = file else { return false };
                let _ = file.set_permissions(std::fs::Permissions::from_mode(0o600));
                std::io::Write::write_all(&mut file, value.as_bytes()).is_ok()
            }
        }
    }
}

/// Tarn's phone remote. Islet only talks to it on 127.0.0.1.
#[derive(Clone, Debug)]
pub struct Tarn {
    pub saved: String,
    root: String,
    token: String,
}

impl Tarn {
    pub fn from_link(link: &str) -> Option<Tarn> {
        let re = Regex::new(r"^\s*http://[0-9.]+:(\d{2,5})/#([0-9a-fA-F]{32,96})\s*$").unwrap();
        let m = re.captures(link)?;
        Some(Tarn {
            saved: link.trim().to_string(),
            root: format!("http://127.0.0.1:{}", &m[1]),
            token: m[2].to_string(),
        })
    }

    fn header(&self) -> Option<(&str, &str)> {
        Some(("X-Tarn-Token", self.token.as_str()))
    }

    pub fn state(&self) -> Option<Value> {
        web::get(&format!("{}/api/state", self.root), self.header())
    }

    pub fn lyrics(&self) -> Option<Value> {
        web::get(&format!("{}/api/lyrics", self.root), self.header())
    }

    pub fn command(&self, name: &str) -> bool {
        web::post(&format!("{}/api/cmd", self.root), self.header(), &json!({ "cmd": name })).is_some()
    }
}

/// Connection strings carry tokens and stay out of the clipboard history.
pub fn looks_secret(text: &str) -> bool {
    text.contains("Bearer ") || Tarn::from_link(text).is_some()
}

