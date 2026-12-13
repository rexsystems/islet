//! Tarn's phone remote, Azalea's local MCP server and where their connection strings are kept.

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

#[derive(Clone, Debug)]
pub struct Server {
    pub id: String,
    pub name: String,
    pub user: String,
    pub address: String,
    pub port: u16,
}

/// Azalea's local MCP server. Islet only ever asks it for the host list.
#[derive(Clone, Debug)]
pub struct Azalea {
    pub saved: String,
    url: String,
    token: String,
}

impl Azalea {
    /// Accepts the command or the JSON that Azalea offers to copy. Only addresses on this computer.
    pub fn from_text(text: &str) -> Option<Azalea> {
        let place = Regex::new(r"http://(127\.0\.0\.1|localhost):\d{2,5}/mcp").unwrap();
        let key = Regex::new(r"Bearer\s+([A-Za-z0-9_\-.+/=]{16,})").unwrap();
        let url = place.find(text)?.as_str().to_string();
        let token = key.captures(text)?[1].to_string();
        Some(Azalea { saved: format!("{url} Bearer {token}"), url, token })
    }

    pub fn hosts(&self) -> Option<Vec<Server>> {
        let call = json!({"jsonrpc": "2.0", "id": 1, "method": "tools/call",
            "params": {"name": "list_hosts", "arguments": {}}});
        let bearer = format!("Bearer {}", self.token);
        let answer: Value = serde_json::from_str(&web::post(&self.url, Some(("Authorization", &bearer)), &call)?).ok()?;
        let content = answer.get("result")?.get("content")?.as_array()?;
        let part = content.first()?;
        let rows: Value = serde_json::from_str(&web::text(part, "text")).ok()?;
        Some(
            rows.as_array()?
                .iter()
                .map(|row| Server {
                    id: web::text(row, "id"),
                    name: web::text(row, "name"),
                    user: web::text(row, "username"),
                    address: web::text(row, "hostname"),
                    port: web::text(row, "port").parse().unwrap_or(22),
                })
                .collect(),
        )
    }
}

/// Connection strings carry tokens and stay out of the clipboard history.
pub fn looks_secret(text: &str) -> bool {
    text.contains("Bearer ") || Tarn::from_link(text).is_some()
}

/// The ssh command for a server, or None when its name or user has unusual characters.
pub fn ssh_command(host: &Server) -> Option<String> {
    let plain = Regex::new(r"^[A-Za-z0-9._%:][A-Za-z0-9._%:\-]*$").unwrap();
    if !plain.is_match(&host.user) || !plain.is_match(&host.address) {
        return None;
    }
    let port = if host.port == 22 { String::new() } else { format!(" -p {}", host.port) };
    Some(format!("ssh {}@{}{port}", host.user, host.address))
}

/// Azalea's single-instance socket. `connect <id>` opens that server; older Azalea builds only
/// understand `show`, which still brings the window forward.
pub fn azalea_socket() -> Option<PathBuf> {
    let base = dirs::data_dir()?;
    ["me.rexsystems.azalea.desktop", "azalea"]
        .iter()
        .map(|d| base.join(d).join("instance.sock"))
        .find(|p| p.exists())
}

pub fn tell_azalea(line: &str) -> bool {
    use std::io::{Read, Write};
    let Some(path) = azalea_socket() else { return false };
    let Ok(mut stream) = std::os::unix::net::UnixStream::connect(path) else { return false };
    let _ = stream.set_read_timeout(Some(std::time::Duration::from_millis(600)));
    if stream.write_all(format!("{line}\n").as_bytes()).is_err() {
        return false;
    }
    let mut hello = [0u8; 6];
    stream.read_exact(&mut hello).is_ok() && &hello == b"azalea"
}
