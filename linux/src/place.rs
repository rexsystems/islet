//! Where the island lives. On Wayland compositors with wlr-layer-shell (KDE, Hyprland, Sway and
//! others) it is a layer surface anchored to the top or bottom edge. Elsewhere, GNOME included,
//! it is an override-redirect X11 window (through XWayland on a Wayland session) that Islet
//! keeps centred itself.

use std::sync::OnceLock;

use gpui::{
    layer_shell::*, px, size, App, Bounds, Pixels, WindowBackgroundAppearance, WindowBounds, WindowKind,
    WindowOptions,
};

use crate::theme;

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Mode {
    LayerShell,
    X11,
}

static MODE: OnceLock<Mode> = OnceLock::new();

/// Decides before GPUI starts. Without layer-shell on Wayland, GPUI is pointed at XWayland.
pub fn choose() -> Mode {
    *MODE.get_or_init(|| {
        let wayland = std::env::var_os("WAYLAND_DISPLAY").is_some();
        let x11 = std::env::var_os("DISPLAY").is_some();
        if wayland && std::env::var_os("ISLET_X11").is_none() && has_layer_shell() {
            return Mode::LayerShell;
        }
        if wayland && x11 {
            // Safe here: no other threads exist yet.
            unsafe { std::env::remove_var("WAYLAND_DISPLAY") };
        }
        Mode::X11
    })
}

pub fn mode() -> Mode {
    *MODE.get().unwrap_or(&Mode::LayerShell)
}

fn has_layer_shell() -> bool {
    use wayland_client::{protocol::wl_registry, Connection, Dispatch, QueueHandle};
    struct Seen(bool);
    impl Dispatch<wl_registry::WlRegistry, ()> for Seen {
        fn event(s: &mut Self, _: &wl_registry::WlRegistry, e: wl_registry::Event, _: &(), _: &Connection, _: &QueueHandle<Self>) {
            if let wl_registry::Event::Global { interface, .. } = e {
                if interface == "zwlr_layer_shell_v1" {
                    s.0 = true;
                }
            }
        }
    }
    let Ok(conn) = Connection::connect_to_env() else { return false };
    let mut queue = conn.new_event_queue();
    conn.display().get_registry(&queue.handle(), ());
    let mut seen = Seen(false);
    queue.roundtrip(&mut seen).is_ok() && seen.0
}

pub fn options(cx: &App, docked: bool) -> WindowOptions {
    let display = cx.primary_display();
    let start = size(px(theme::SMALL), px(theme::BAR));
    let (kind, origin) = match mode() {
        Mode::LayerShell => (
            WindowKind::LayerShell(LayerShellOptions {
                namespace: "islet".into(),
                layer: Layer::Top,
                anchor: if docked { Anchor::BOTTOM } else { Anchor::TOP },
                margin: Some(if docked { (px(0.), px(0.), px(8.), px(0.)) } else { (px(8.), px(0.), px(0.), px(0.)) }),
                keyboard_interactivity: KeyboardInteractivity::OnDemand,
                ..Default::default()
            }),
            gpui::point(px(0.), px(0.)),
        ),
        Mode::X11 => {
            let area = x11_primary().or(display.as_ref().map(|d| d.bounds())).unwrap_or(Bounds {
                origin: gpui::point(px(0.), px(0.)),
                size: size(px(1920.), px(1080.)),
            });
            (WindowKind::PopUp, spot(area, theme::SMALL, theme::BAR, docked))
        }
    };
    WindowOptions {
        titlebar: None,
        window_bounds: Some(WindowBounds::Windowed(Bounds { origin, size: start })),
        app_id: Some(crate::shortcut::APP_ID.into()),
        window_background: WindowBackgroundAppearance::Blurred,
        // On Wayland the compositor puts the surface on the active output; GPUI's "primary" there is
        // only the first output announced, not the one set in the desktop's display settings.
        display_id: if mode() == Mode::X11 { display.map(|d| d.id()) } else { None },
        kind,
        is_movable: false,
        is_resizable: false,
        focus: false,
        show: true,
        ..Default::default()
    }
}

/// Top-left corner for an island of this size, centred on the display.
fn spot(area: Bounds<Pixels>, w: f32, h: f32, docked: bool) -> gpui::Point<Pixels> {
    let x = f32::from(area.origin.x) + (f32::from(area.size.width) - w) / 2.0;
    let y = if docked {
        // Above a typical bottom panel; X11 has no reliable way to ask for its height.
        f32::from(area.origin.y) + f32::from(area.size.height) - h - 56.0
    } else {
        f32::from(area.origin.y) + 8.0
    };
    gpui::point(px(x.round()), px(y.round()))
}

/// On X11 a resize keeps the top-left corner, so the window is moved back to the centre.
pub fn recentre(window: &gpui::Window, cx: &App, w: f32, h: f32, docked: bool) {
    if mode() != Mode::X11 {
        return;
    }
    use raw_window_handle::{HasWindowHandle, RawWindowHandle};
    use x11rb::connection::Connection as _;
    use x11rb::protocol::xproto::{ConnectionExt as _, ConfigureWindowAux};

    let Some((conn, _)) = x11() else { return };
    let Ok(handle) = HasWindowHandle::window_handle(window) else { return };
    let RawWindowHandle::Xcb(xcb) = handle.as_raw() else { return };
    let Some(area) = x11_primary().or_else(|| cx.primary_display().map(|d| d.bounds())) else { return };
    let scale = window.scale_factor();
    let at = spot(area, w, h, docked);
    if std::env::var_os("ISLET_DEBUG").is_some() {
        eprintln!("x11: display {area:?} scale {scale} -> {at:?} for {w}x{h}");
    }
    let aux = ConfigureWindowAux::new()
        .x((f32::from(at.x) * scale) as i32)
        .y((f32::from(at.y) * scale) as i32);
    let _ = conn.configure_window(xcb.window.get(), &aux);
    let _ = conn.flush();
}

fn x11() -> Option<&'static (x11rb::rust_connection::RustConnection, usize)> {
    static X: OnceLock<Option<(x11rb::rust_connection::RustConnection, usize)>> = OnceLock::new();
    X.get_or_init(|| x11rb::connect(None).ok()).as_ref()
}

/// The primary monitor from RandR. GPUI reports the whole X screen as one display.
fn x11_primary() -> Option<Bounds<Pixels>> {
    use x11rb::connection::Connection as _;
    use x11rb::protocol::randr::ConnectionExt as _;
    let (conn, screen) = x11()?;
    let root = conn.setup().roots.get(*screen)?.root;
    let monitors = conn.randr_get_monitors(root, true).ok()?.reply().ok()?.monitors;
    let m = monitors.iter().find(|m| m.primary).or(monitors.first())?;
    Some(Bounds {
        origin: gpui::point(px(m.x as f32), px(m.y as f32)),
        size: size(px(m.width as f32), px(m.height as f32)),
    })
}
