//! Clipboard history on Wayland through ext-data-control, the protocol clipboard managers use
//! (KDE, Hyprland, Sway and others). Text only, kept in memory by the island.
//!
//! Items a password manager marks as secret (KDE's x-kde-passwordManagerHint) are skipped.

use std::io::Read;
use std::os::fd::{AsFd, AsRawFd, FromRawFd, OwnedFd};
use std::sync::mpsc::{Receiver, TryRecvError};
use std::time::Duration;

use wayland_client::protocol::{wl_registry, wl_seat};
use wayland_client::{event_created_child, Connection, Dispatch, EventQueue, Proxy, QueueHandle};
use wayland_protocols::ext::data_control::v1::client::{
    ext_data_control_device_v1::{self, ExtDataControlDeviceV1},
    ext_data_control_manager_v1::ExtDataControlManagerV1,
    ext_data_control_offer_v1::{self, ExtDataControlOfferV1},
    ext_data_control_source_v1::{self, ExtDataControlSourceV1},
};

const TEXT: [&str; 4] = ["text/plain;charset=utf-8", "UTF8_STRING", "text/plain", "STRING"];
const SECRET: &str = "x-kde-passwordManagerHint";

pub enum Event {
    Copied(String),
    /// The compositor does not offer clipboard access to other apps.
    Unsupported,
}

#[derive(Default)]
struct State {
    seat: Option<wl_seat::WlSeat>,
    manager: Option<ExtDataControlManagerV1>,
    offers: Vec<(ExtDataControlOfferV1, Vec<String>)>,
    selection: Option<ExtDataControlOfferV1>,
    fresh: bool,
    ours: Option<(ExtDataControlSourceV1, String)>,
}

pub fn start(send: impl Fn(Event) + Send + 'static, copies: Receiver<String>) {
    std::thread::Builder::new()
        .name("islet-clipboard".into())
        .spawn(move || {
            // Wayland data-control first; X11 selections where it is missing (X11, GNOME's XWayland).
            let wayland = run(&send, &copies);
            if let Err(e) = wayland {
                if std::env::var_os("DISPLAY").is_some() {
                    if let Err(x) = crate::clipboard_x11::run(&send, &copies) {
                        eprintln!("islet: clipboard history unavailable: {e}; X11: {x}");
                        send(Event::Unsupported);
                    }
                } else {
                    eprintln!("islet: clipboard history unavailable: {e}");
                    send(Event::Unsupported);
                }
            }
        })
        .ok();
}

fn run(send: &impl Fn(Event), copies: &Receiver<String>) -> anyhow::Result<()> {
    let conn = Connection::connect_to_env()?;
    let mut queue: EventQueue<State> = conn.new_event_queue();
    let qh = queue.handle();
    conn.display().get_registry(&qh, ());
    let mut state = State::default();
    queue.roundtrip(&mut state)?;
    queue.roundtrip(&mut state)?;
    let (Some(seat), Some(manager)) = (state.seat.clone(), state.manager.clone()) else {
        anyhow::bail!("no ext-data-control");
    };
    let device = manager.get_data_device(&seat, &qh, ());

    loop {
        queue.flush()?;
        if let Some(guard) = queue.prepare_read() {
            let fd = guard.connection_fd().as_raw_fd();
            let mut poll = libc::pollfd { fd, events: libc::POLLIN, revents: 0 };
            let ready = unsafe { libc::poll(&mut poll, 1, 120) };
            if ready > 0 {
                guard.read()?;
            }
        }
        queue.dispatch_pending(&mut state)?;

        if std::mem::take(&mut state.fresh) {
            if let Some(offer) = state.selection.clone() {
                let types = state.offers.iter().find(|(o, _)| *o == offer).map(|(_, t)| t.clone()).unwrap_or_default();
                // While our own "copy again" is the selection there is nothing new to read.
                if state.ours.is_none() && !types.iter().any(|t| t == SECRET) {
                    if let Some(mime) = TEXT.iter().find(|m| types.iter().any(|t| t == *m)) {
                        if let Some(text) = receive(&conn, &mut queue, &mut state, &offer, mime) {
                            if !text.trim().is_empty() && text.len() < 1 << 20 {
                                send(Event::Copied(text));
                            }
                        }
                    }
                }
            }
        }

        loop {
            match copies.try_recv() {
                Ok(text) => {
                    let source = manager.create_data_source(&qh, ());
                    for mime in TEXT {
                        source.offer(mime.into());
                    }
                    device.set_selection(Some(&source));
                    if let Some((old, _)) = state.ours.replace((source, text)) {
                        old.destroy();
                    }
                }
                Err(TryRecvError::Empty) => break,
                Err(TryRecvError::Disconnected) => return Ok(()),
            }
        }
    }
}

fn receive(conn: &Connection, queue: &mut EventQueue<State>, state: &mut State, offer: &ExtDataControlOfferV1, mime: &str) -> Option<String> {
    let mut fds = [0; 2];
    if unsafe { libc::pipe2(fds.as_mut_ptr(), libc::O_CLOEXEC) } != 0 {
        return None;
    }
    let (read, write) = unsafe { (OwnedFd::from_raw_fd(fds[0]), OwnedFd::from_raw_fd(fds[1])) };
    offer.receive(mime.into(), write.as_fd());
    drop(write);
    let _ = conn.flush();
    let _ = queue.dispatch_pending(state);
    let mut file = std::fs::File::from(read);
    let mut out = Vec::new();
    // The other app writes on its own; give it a moment and stop if it stalls.
    let fd = file.as_raw_fd();
    let deadline = std::time::Instant::now() + Duration::from_millis(800);
    let mut chunk = [0u8; 16384];
    while std::time::Instant::now() < deadline {
        let mut poll = libc::pollfd { fd, events: libc::POLLIN, revents: 0 };
        if unsafe { libc::poll(&mut poll, 1, 100) } <= 0 {
            continue;
        }
        match file.read(&mut chunk) {
            Ok(0) => return String::from_utf8(out).ok(),
            Ok(n) => out.extend_from_slice(&chunk[..n]),
            Err(_) => return None,
        }
    }
    None
}

impl Dispatch<wl_registry::WlRegistry, ()> for State {
    fn event(state: &mut Self, registry: &wl_registry::WlRegistry, event: wl_registry::Event, _: &(), _: &Connection, qh: &QueueHandle<Self>) {
        if let wl_registry::Event::Global { name, interface, version } = event {
            match interface.as_str() {
                "wl_seat" if state.seat.is_none() => state.seat = Some(registry.bind(name, version.min(5), qh, ())),
                "ext_data_control_manager_v1" => state.manager = Some(registry.bind(name, 1, qh, ())),
                _ => {}
            }
        }
    }
}

impl Dispatch<wl_seat::WlSeat, ()> for State {
    fn event(_: &mut Self, _: &wl_seat::WlSeat, _: wl_seat::Event, _: &(), _: &Connection, _: &QueueHandle<Self>) {}
}

impl Dispatch<ExtDataControlManagerV1, ()> for State {
    fn event(_: &mut Self, _: &ExtDataControlManagerV1, _: <ExtDataControlManagerV1 as Proxy>::Event, _: &(), _: &Connection, _: &QueueHandle<Self>) {}
}

impl Dispatch<ExtDataControlDeviceV1, ()> for State {
    fn event(state: &mut Self, _: &ExtDataControlDeviceV1, event: ext_data_control_device_v1::Event, _: &(), _: &Connection, _: &QueueHandle<Self>) {
        match event {
            ext_data_control_device_v1::Event::DataOffer { id } => state.offers.push((id, Vec::new())),
            ext_data_control_device_v1::Event::Selection { id } => {
                // Offers other than the new selection are finished with.
                let keep = id.clone();
                state.offers.retain(|(o, _)| {
                    let live = Some(o) == keep.as_ref();
                    if !live {
                        o.destroy();
                    }
                    live
                });
                state.selection = id;
                state.fresh = true;
            }
            _ => {}
        }
    }

    event_created_child!(State, ExtDataControlDeviceV1, [
        ext_data_control_device_v1::EVT_DATA_OFFER_OPCODE => (ExtDataControlOfferV1, ()),
    ]);
}

impl Dispatch<ExtDataControlOfferV1, ()> for State {
    fn event(state: &mut Self, offer: &ExtDataControlOfferV1, event: ext_data_control_offer_v1::Event, _: &(), _: &Connection, _: &QueueHandle<Self>) {
        if let ext_data_control_offer_v1::Event::Offer { mime_type } = event {
            if let Some((_, types)) = state.offers.iter_mut().find(|(o, _)| o == offer) {
                types.push(mime_type);
            }
        }
    }
}

impl Dispatch<ExtDataControlSourceV1, ()> for State {
    fn event(state: &mut Self, source: &ExtDataControlSourceV1, event: ext_data_control_source_v1::Event, _: &(), _: &Connection, _: &QueueHandle<Self>) {
        match event {
            ext_data_control_source_v1::Event::Send { fd, .. } => {
                if let Some((_, text)) = state.ours.as_ref().filter(|(s, _)| s == source) {
                    let text = text.clone();
                    // Written on a thread so a slow reader cannot stall the clipboard loop.
                    std::thread::spawn(move || {
                        let mut file = std::fs::File::from(fd);
                        let _ = std::io::Write::write_all(&mut file, text.as_bytes());
                    });
                }
            }
            ext_data_control_source_v1::Event::Cancelled => {
                if state.ours.as_ref().is_some_and(|(s, _)| s == source) {
                    state.ours = None;
                }
                source.destroy();
            }
            _ => {}
        }
    }
}
