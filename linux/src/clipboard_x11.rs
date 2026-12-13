//! Clipboard history on X11, and on Wayland desktops without data-control through XWayland,
//! which mirrors the Wayland clipboard into the X11 CLIPBOARD selection.

use std::sync::mpsc::{Receiver, TryRecvError};

use x11rb::connection::Connection;
use x11rb::protocol::xfixes::{self, ConnectionExt as _};
use x11rb::protocol::xproto::{self, AtomEnum, ConnectionExt as _, CreateWindowAux, EventMask, PropMode, WindowClass};
use x11rb::protocol::Event;
use x11rb::rust_connection::RustConnection;
use x11rb::wrapper::ConnectionExt as _;
use x11rb::CURRENT_TIME;

use crate::clipboard::Event as ClipEvent;

struct Atoms {
    clipboard: u32,
    utf8: u32,
    targets: u32,
    incoming: u32,
    secret: u32,
}

fn atom(conn: &RustConnection, name: &str) -> anyhow::Result<u32> {
    Ok(conn.intern_atom(false, name.as_bytes())?.reply()?.atom)
}

pub fn run(send: &impl Fn(ClipEvent), copies: &Receiver<String>) -> anyhow::Result<()> {
    let (conn, screen) = x11rb::connect(None)?;
    let root = conn.setup().roots[screen].root;
    conn.xfixes_query_version(5, 0)?.reply()?;
    let a = Atoms {
        clipboard: atom(&conn, "CLIPBOARD")?,
        utf8: atom(&conn, "UTF8_STRING")?,
        targets: atom(&conn, "TARGETS")?,
        incoming: atom(&conn, "ISLET_CLIP")?,
        secret: atom(&conn, "x-kde-passwordManagerHint")?,
    };
    let me = conn.generate_id()?;
    conn.create_window(0, me, root, -10, -10, 1, 1, 0, WindowClass::INPUT_ONLY, 0, &CreateWindowAux::new().event_mask(EventMask::PROPERTY_CHANGE))?;
    conn.xfixes_select_selection_input(me, a.clipboard, xfixes::SelectionEventMask::SET_SELECTION_OWNER)?;
    conn.flush()?;

    let mut ours: Option<String> = None;
    let mut asked_targets = false;
    loop {
        while let Some(event) = conn.poll_for_event()? {
            match event {
                Event::XfixesSelectionNotify(e) if e.selection == a.clipboard => {
                    if e.owner == me || e.owner == x11rb::NONE {
                        continue;
                    }
                    ours = None;
                    // Ask which types are offered first, so secret items can be skipped.
                    conn.convert_selection(me, a.clipboard, a.targets, a.incoming, CURRENT_TIME)?;
                    asked_targets = true;
                    conn.flush()?;
                }
                Event::SelectionNotify(e) if e.requestor == me => {
                    if e.property == x11rb::NONE {
                        asked_targets = false;
                        continue;
                    }
                    let reply = conn.get_property(true, me, a.incoming, AtomEnum::ANY, 0, 1 << 18)?.reply()?;
                    if asked_targets {
                        asked_targets = false;
                        let offered: Vec<u32> = reply.value32().map(|v| v.collect()).unwrap_or_default();
                        if offered.contains(&a.secret) || !offered.contains(&a.utf8) {
                            continue;
                        }
                        conn.convert_selection(me, a.clipboard, a.utf8, a.incoming, CURRENT_TIME)?;
                        conn.flush()?;
                    } else if let Ok(text) = String::from_utf8(reply.value) {
                        if !text.trim().is_empty() {
                            send(ClipEvent::Copied(text));
                        }
                    }
                }
                Event::SelectionRequest(r) if ours.is_some() => {
                    let text = ours.clone().unwrap_or_default();
                    let property = if r.property == x11rb::NONE { r.target } else { r.property };
                    let ok = if r.target == a.targets {
                        conn.change_property32(PropMode::REPLACE, r.requestor, property, AtomEnum::ATOM, &[a.targets, a.utf8, AtomEnum::STRING.into()])?;
                        true
                    } else if r.target == a.utf8 || r.target == u32::from(AtomEnum::STRING) {
                        conn.change_property8(PropMode::REPLACE, r.requestor, property, r.target, text.as_bytes())?;
                        true
                    } else {
                        false
                    };
                    let notify = xproto::SelectionNotifyEvent {
                        response_type: xproto::SELECTION_NOTIFY_EVENT,
                        sequence: 0,
                        time: r.time,
                        requestor: r.requestor,
                        selection: r.selection,
                        target: r.target,
                        property: if ok { property } else { x11rb::NONE },
                    };
                    conn.send_event(false, r.requestor, EventMask::NO_EVENT, notify)?;
                    conn.flush()?;
                }
                Event::SelectionClear(_) => ours = None,
                _ => {}
            }
        }
        match copies.try_recv() {
            Ok(text) => {
                ours = Some(text);
                conn.set_selection_owner(me, a.clipboard, CURRENT_TIME)?;
                conn.flush()?;
            }
            Err(TryRecvError::Disconnected) => return Ok(()),
            Err(TryRecvError::Empty) => {}
        }
        let fd = std::os::fd::AsRawFd::as_raw_fd(conn.stream());
        let mut poll = libc::pollfd { fd, events: libc::POLLIN, revents: 0 };
        unsafe { libc::poll(&mut poll, 1, 120) };
    }
}
