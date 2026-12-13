//! Now playing from any MPRIS player on the session bus (Tarn publishes MPRIS too).
//!
//! A thread polls the players twice a second, like the Windows build reads media controls, and
//! sends what changed to the island. Covers are read and decoded on that thread.

use std::collections::HashMap;
use std::sync::mpsc::{Receiver, RecvTimeoutError};
use std::sync::Arc;
use std::time::{Duration, Instant};

use gpui::{Rgba, RenderImage};
use zbus::blocking::{fdo::DBusProxy, Connection, Proxy};
use zbus::proxy::CacheProperties;
use zbus::zvariant::{ObjectPath, OwnedValue, Value};

#[derive(Clone, Debug, Default, PartialEq)]
pub struct Track {
    /// The player's bus name, e.g. org.mpris.MediaPlayer2.tarn
    pub bus: String,
    pub title: String,
    pub artist: String,
    pub album: String,
    /// Seconds; 0 when the player does not report a length (live streams).
    pub length: f64,
    pub position: f64,
    pub playing: bool,
    pub can_seek: bool,
    pub track_id: String,
    pub art: String,
}

impl Track {
    pub fn is_tarn(&self) -> bool {
        self.bus.to_lowercase().contains("tarn")
    }
}

pub struct Cover {
    pub image: Arc<RenderImage>,
    pub color: Rgba,
}

pub enum Event {
    /// None when nothing is playing anywhere.
    Track(Option<Track>, Instant),
    Cover(Option<Cover>),
}

pub enum Command {
    PlayPause,
    Next,
    Previous,
    SeekTo(f64),
}

const PLAYER: &str = "org.mpris.MediaPlayer2.Player";
const PATH: &str = "/org/mpris/MediaPlayer2";

pub fn start(send: impl Fn(Event) + Send + 'static, commands: Receiver<Command>) {
    std::thread::Builder::new()
        .name("islet-mpris".into())
        .spawn(move || loop {
            match Connection::session() {
                Ok(conn) => run(&conn, &send, &commands),
                Err(e) => eprintln!("islet: no session bus: {e}"),
            }
            send(Event::Track(None, Instant::now()));
            std::thread::sleep(Duration::from_secs(5));
        })
        .ok();
}

fn proxy<'a>(conn: &'a Connection, bus: &'a str) -> zbus::Result<Proxy<'a>> {
    zbus::blocking::proxy::Builder::new(conn)
        .destination(bus)?
        .path(PATH)?
        .interface(PLAYER)?
        .cache_properties(CacheProperties::No)
        .build()
}

fn run(conn: &Connection, send: &impl Fn(Event), commands: &Receiver<Command>) {
    let Ok(dbus) = DBusProxy::new(conn) else { return };
    let mut chosen: Option<String> = None;
    let mut last: Option<Track> = None;
    let mut cover_key = String::new();
    // Some players (Tarn among them) report a Position that does not move while playing. The time
    // a reported value was first seen is kept, so the island counts on from there.
    let mut anchor: Option<(String, f64, bool, Instant)> = None;
    loop {
        let Ok(names) = dbus.list_names() else { return };
        let players: Vec<String> = names
            .iter()
            .map(|n| n.to_string())
            .filter(|n| n.starts_with("org.mpris.MediaPlayer2.") && !n.contains("playerctld"))
            .collect();

        // The player that is playing wins; the one shown before stays while it is only paused.
        let mut states: Vec<(String, String)> = Vec::new();
        for bus in &players {
            if let Ok(p) = proxy(conn, bus) {
                if let Ok(status) = p.get_property::<String>("PlaybackStatus") {
                    states.push((bus.clone(), status));
                }
            }
        }
        let playing = |b: &str| states.iter().any(|(n, s)| n == b && s == "Playing");
        let present = |b: &str| states.iter().any(|(n, s)| n == b && s != "Stopped");
        chosen = if chosen.as_deref().is_some_and(playing) {
            chosen
        } else if let Some((bus, _)) = states.iter().find(|(_, s)| s == "Playing") {
            Some(bus.clone())
        } else if chosen.as_deref().is_some_and(present) {
            chosen
        } else {
            states.iter().find(|(_, s)| s == "Paused").map(|(b, _)| b.clone())
        };

        let track = chosen.as_deref().and_then(|bus| read(conn, bus));
        let seen = match &track {
            Some(t) => {
                let key = format!("{}|{}|{}", t.bus, t.title, t.artist);
                match &anchor {
                    Some((k, pos, playing, at)) if *k == key && *pos == t.position && *playing == t.playing => *at,
                    _ => {
                        let at = Instant::now();
                        anchor = Some((key, t.position, t.playing, at));
                        at
                    }
                }
            }
            None => {
                anchor = None;
                Instant::now()
            }
        };
        send(Event::Track(track.clone(), seen));

        let key = track.as_ref().map(|t| format!("{}|{}|{}", t.title, t.artist, t.art)).unwrap_or_default();
        if key != cover_key {
            let art = track.as_ref().map(|t| t.art.clone()).unwrap_or_default();
            // Players often publish the title before the cover, so keep asking until one arrives.
            if art.is_empty() {
                if track.is_none() || last.as_ref().map(|l| (&l.title, &l.artist)) != track.as_ref().map(|t| (&t.title, &t.artist)) {
                    send(Event::Cover(None));
                }
            } else {
                let image = load_cover(&art);
                send(Event::Cover(image.map(|(image, color)| Cover { image, color })));
            }
            cover_key = key;
        }
        last = track;

        match commands.recv_timeout(Duration::from_millis(450)) {
            Ok(command) => {
                if let Some(bus) = chosen.as_deref() {
                    perform(conn, bus, command, last.as_ref());
                }
                // Read again soon so the button shows the new state.
                std::thread::sleep(Duration::from_millis(60));
            }
            Err(RecvTimeoutError::Timeout) => {}
            Err(RecvTimeoutError::Disconnected) => std::thread::sleep(Duration::from_millis(450)),
        }
    }
}

fn perform(conn: &Connection, bus: &str, command: Command, track: Option<&Track>) {
    let Ok(p) = proxy(conn, bus) else { return };
    let _ = match command {
        Command::PlayPause => p.call_method("PlayPause", &()).map(|_| ()),
        Command::Next => p.call_method("Next", &()).map(|_| ()),
        Command::Previous => p.call_method("Previous", &()).map(|_| ()),
        Command::SeekTo(seconds) => {
            let Some(track) = track else { return };
            let micros = (seconds.clamp(0.0, track.length.max(0.0)) * 1e6) as i64;
            match ObjectPath::try_from(track.track_id.as_str()) {
                Ok(id) if !track.track_id.is_empty() => p.call_method("SetPosition", &(id, micros)).map(|_| ()),
                // Without a track id, a relative seek gets to the same place.
                _ => p.call_method("Seek", &(micros - (track.position * 1e6) as i64)).map(|_| ()),
            }
        }
    };
}

fn read(conn: &Connection, bus: &str) -> Option<Track> {
    let p = proxy(conn, bus).ok()?;
    let meta: HashMap<String, OwnedValue> = p.get_property("Metadata").ok()?;
    let status: String = p.get_property("PlaybackStatus").unwrap_or_default();
    let position: i64 = match p.get_property("Position") {
        Ok(v) => v,
        Err(e) => {
            if std::env::var_os("ISLET_DEBUG").is_some() {
                eprintln!("islet: Position from {bus}: {e}");
            }
            0
        }
    };
    let can_seek: bool = p.get_property("CanSeek").unwrap_or(false);

    let string = |key: &str| -> String {
        match meta.get(key).map(|v| &**v) {
            Some(Value::Str(s)) => s.to_string(),
            Some(Value::ObjectPath(p)) => p.to_string(),
            Some(Value::Array(a)) => a
                .iter()
                .filter_map(|v| if let Value::Str(s) = v { Some(s.to_string()) } else { None })
                .collect::<Vec<_>>()
                .join(", "),
            _ => String::new(),
        }
    };
    let length = match meta.get("mpris:length").map(|v| &**v) {
        Some(Value::I64(n)) => *n as f64 / 1e6,
        Some(Value::U64(n)) => *n as f64 / 1e6,
        Some(Value::I32(n)) => *n as f64 / 1e6,
        Some(Value::U32(n)) => *n as f64 / 1e6,
        Some(Value::F64(n)) => *n / 1e6,
        _ => 0.0,
    };
    let title = string("xesam:title");
    Some(Track {
        bus: bus.to_string(),
        title: if title.is_empty() { "Untitled track".into() } else { title },
        artist: string("xesam:artist"),
        album: string("xesam:album"),
        length,
        position: (position as f64 / 1e6).clamp(0.0, if length > 0.0 { length } else { f64::MAX }),
        playing: status == "Playing",
        can_seek: can_seek && length > 0.0,
        track_id: string("mpris:trackid"),
        art: string("mpris:artUrl"),
    })
}

fn load_cover(url: &str) -> Option<(Arc<RenderImage>, Rgba)> {
    let bytes = if let Some(path) = url.strip_prefix("file://") {
        let path = url::Url::parse(url).ok().and_then(|u| u.to_file_path().ok()).unwrap_or_else(|| path.into());
        std::fs::read(path).ok()?
    } else if url.starts_with("http://") || url.starts_with("https://") {
        crate::web::bytes(url)?
    } else {
        return None;
    };
    let decoded = image::load_from_memory(&bytes).ok()?;
    let small = decoded.thumbnail(240, 240).to_rgba8();
    let color = pick(&small);
    let mut bgra = small;
    for px in bgra.pixels_mut() {
        px.0.swap(0, 2);
    }
    let frame = image::Frame::new(bgra);
    Some((Arc::new(RenderImage::new(smallvec::smallvec![frame])), color))
}

/// Saturation-weighted average, then brightened so it stays readable on the near-black surface.
pub fn pick(image: &image::RgbaImage) -> Rgba {
    let (mut r, mut g, mut b, mut sum) = (0.0, 0.0, 0.0, 0.0);
    for px in image.pixels().step_by(4) {
        let [pr, pg, pb, _] = px.0;
        let max = pr.max(pg).max(pb) as f64;
        let min = pr.min(pg).min(pb) as f64;
        let weight = (max - min) * (max - min) + 1.0;
        r += pr as f64 * weight;
        g += pg as f64 * weight;
        b += pb as f64 * weight;
        sum += weight;
    }
    if sum == 0.0 {
        return crate::theme::AMBER;
    }
    let (mut r, mut g, mut b) = (r / sum, g / sum, b / sum);
    let peak = r.max(g).max(b).max(1.0);
    r *= 255.0 / peak;
    g *= 255.0 / peak;
    b *= 255.0 / peak;
    let lift = |c: f64| ((c * 0.7 + 76.0).min(255.0) / 255.0) as f32;
    Rgba { r: lift(r), g: lift(g), b: lift(b), a: 1.0 }
}
