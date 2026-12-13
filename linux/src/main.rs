//! Islet for Linux: a small island for the top of your screen.

mod audio;
mod bus;
mod clipboard;
mod clipboard_x11;
mod icons;
mod island;
mod lyrics;
mod media;
mod place;
mod prefs;
mod services;
mod shortcut;
mod theme;
mod web;

use std::sync::{mpsc, Arc, Mutex};

use gpui::{prelude::*, App};
use gpui_platform::application;

use island::{Channels, Island, Msg};

const HELP: &str = "Islet, a small island for the top of your screen.

Usage: islet [option]

  (none)       Start Islet, or do nothing if it is already running
  --open       Start Islet open, or open the running one
  --toggle     Open or close the running Islet (starts it if needed)
  --close      Close the running Islet's island
  --quit       Quit the running Islet
  --waybar     Print the pill's text as JSON lines for a Waybar custom module
  --version    Print the version
";

fn main() {
    let arg = std::env::args().nth(1).unwrap_or_default();
    match arg.as_str() {
        "--help" | "-h" => {
            print!("{HELP}");
            return;
        }
        "--version" | "-V" => {
            println!("islet {}", env!("CARGO_PKG_VERSION"));
            return;
        }
        "--waybar" => bus::waybar(),
        "--close" | "--quit" => {
            let method = if arg == "--close" { "Close" } else { "Quit" };
            std::process::exit(if bus::call(method) { 0 } else { 1 });
        }
        "--toggle" | "--open" => {
            if bus::call(if arg == "--toggle" { "Toggle" } else { "Open" }) {
                return;
            }
        }
        "" => {}
        other => {
            eprintln!("islet: unknown option {other}\n\n{HELP}");
            std::process::exit(2);
        }
    }
    run(matches!(arg.as_str(), "--toggle" | "--open"));
}

fn run(open_at_start: bool) {
    place::choose();
    let (send, inbox) = futures::channel::mpsc::unbounded::<Msg>();
    let shared = Arc::new(Mutex::new(bus::Shared::default()));

    // The bus name is the single-instance lock.
    let bus_send = Mutex::new(send.clone());
    let _bus = match bus::serve(shared.clone(), move |r| island::bus_request(&bus_send.lock().unwrap(), r)) {
        Ok(conn) => Some(conn),
        Err(false) => {
            eprintln!("islet: already running. Use `islet --toggle` to open it.");
            return;
        }
        Err(true) => {
            eprintln!("islet: no session bus; running without --toggle support.");
            None
        }
    };

    let (media_send, media_commands) = mpsc::channel();
    let to_island = send.clone();
    media::start(move |e| drop(to_island.unbounded_send(Msg::Media(e))), media_commands);

    let to_island = send.clone();
    let audio = audio::start(move |v| island::audio_volume_changed(&to_island, v));

    let (copy, copies) = mpsc::channel();
    let to_island = send.clone();
    clipboard::start(move |e| drop(to_island.unbounded_send(Msg::Clip(e))), copies);

    let (pressed, failed) = (send.clone(), send.clone());
    shortcut::start(
        move || drop(pressed.unbounded_send(Msg::Shortcut)),
        move |text| drop(failed.unbounded_send(Msg::ShortcutFailed(text))),
    );

    let channels = Channels { media: media_send, copy, audio, shared };
    let state = Mutex::new(Some((channels, send, inbox)));

    application().with_assets(icons::Icons).run(move |cx: &mut App| {
        let Some((channels, send, inbox)) = state.lock().unwrap().take() else { return };
        let docked = prefs::Prefs::load().0.in_taskbar;
        let options = place::options(cx, docked);
        cx.open_window(options, move |_, cx| cx.new(|cx| Island::new(channels, send, inbox, open_at_start, cx)))
            .detach_and_log_err(cx);
    });
}
