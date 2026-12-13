//! Islet on the session bus as me.rexsystems.Islet: one instance per user, `islet --toggle` for
//! key bindings, and the state the KDE plasmoid and the Waybar module show.

use std::sync::{Arc, Mutex};

use zbus::blocking::{connection, Connection};
use zbus::fdo::RequestNameFlags;
use zbus::interface;

pub const NAME: &str = "me.rexsystems.Islet";
pub const PATH: &str = "/me/rexsystems/Islet";

#[derive(Clone, Debug, Default, PartialEq)]
pub struct Shared {
    /// What the closed pill shows: the lyric line, the song or the timer.
    pub line: String,
    pub title: String,
    pub artist: String,
    pub playing: bool,
    /// The accent colour as #rrggbb.
    pub accent: String,
}

pub enum Request {
    Toggle,
    Open,
    Close,
    Quit,
}

struct Service {
    shared: Arc<Mutex<Shared>>,
    send: Box<dyn Fn(Request) + Send + Sync>,
}

#[interface(name = "me.rexsystems.Islet")]
impl Service {
    fn toggle(&self) {
        (self.send)(Request::Toggle)
    }
    fn open(&self) {
        (self.send)(Request::Open)
    }
    fn close(&self) {
        (self.send)(Request::Close)
    }
    fn quit(&self) {
        (self.send)(Request::Quit)
    }
    /// The same as State, as one JSON object, which is simpler to read from QML.
    fn state_json(&self) -> String {
        let s = self.shared.lock().unwrap().clone();
        serde_json::json!({ "line": s.line, "title": s.title, "artist": s.artist, "playing": s.playing, "accent": s.accent })
            .to_string()
    }

    /// (line, title, artist, playing, accent)
    fn state(&self) -> (String, String, String, bool, String) {
        let s = self.shared.lock().unwrap().clone();
        (s.line, s.title, s.artist, s.playing, s.accent)
    }
}

/// Takes the bus name. Err(false) means another Islet already has it.
pub fn serve(shared: Arc<Mutex<Shared>>, send: impl Fn(Request) + Send + Sync + 'static) -> Result<Connection, bool> {
    let service = Service { shared, send: Box::new(send) };
    let conn = connection::Builder::session()
        .and_then(|b| b.serve_at(PATH, service))
        .and_then(|b| b.build())
        .map_err(|_| true)?;
    match conn.request_name_with_flags(NAME, RequestNameFlags::DoNotQueue.into()) {
        Ok(zbus::fdo::RequestNameReply::PrimaryOwner) | Ok(zbus::fdo::RequestNameReply::AlreadyOwner) => Ok(conn),
        _ => Err(false),
    }
}

/// Calls a method on the running Islet. False when none is running.
pub fn call(method: &str) -> bool {
    let Ok(conn) = Connection::session() else { return false };
    conn.call_method(Some(NAME), PATH, Some(NAME), method, &()).is_ok()
}

pub fn state() -> Option<(String, String, String, bool, String)> {
    let conn = Connection::session().ok()?;
    conn.call_method(Some(NAME), PATH, Some(NAME), "State", &()).ok()?.body().deserialize().ok()
}

/// `islet --waybar`: one JSON line whenever the text changes, for a Waybar custom module with
/// "return-type": "json".
pub fn waybar() -> ! {
    let mut last = String::new();
    loop {
        let out = match state() {
            Some((line, title, artist, playing, _)) => {
                let tooltip = if artist.is_empty() { title.clone() } else { format!("{title}\n{artist}") };
                serde_json::json!({
                    "text": line,
                    "tooltip": tooltip,
                    "class": if playing { "playing" } else { "idle" },
                    "alt": if playing { "playing" } else { "idle" },
                })
                .to_string()
            }
            None => serde_json::json!({ "text": "", "class": "stopped" }).to_string(),
        };
        if out != last {
            println!("{out}");
            last = out;
        }
        std::thread::sleep(std::time::Duration::from_millis(400));
    }
}
