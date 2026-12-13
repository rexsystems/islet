//! Ctrl+Alt+I through the XDG GlobalShortcuts portal. The desktop asks the user once, and the key
//! can be changed in its own shortcut settings afterwards.

use futures::StreamExt;

use ashpd::desktop::global_shortcuts::{BindShortcutsOptions, GlobalShortcuts, NewShortcut};

pub const APP_ID: &str = "me.rexsystems.Islet";

/// Calls `pressed` every time the shortcut fires. `failed` gets a sentence for the settings page.
pub fn start(pressed: impl Fn() + Send + 'static, failed: impl Fn(String) + Send + 'static) {
    std::thread::Builder::new()
        .name("islet-shortcut".into())
        .spawn(move || {
            if let Err(e) = futures::executor::block_on(run(&pressed)) {
                eprintln!("islet: global shortcut unavailable: {e}");
                failed("The desktop did not give Islet a global shortcut. Open it from the pill, or bind a key to `islet --toggle`.".into());
            }
        })
        .ok();
}

async fn run(pressed: &impl Fn()) -> ashpd::Result<()> {
    // The portal files shortcuts under the app that asks. Outside a sandbox it guesses that from
    // the process, which for a terminal launch is the terminal, so Islet names itself first, on
    // the same connection, and asks for nothing if the portal will not take the name.
    let conn = ashpd::zbus::Connection::session().await?;
    let id = APP_ID.parse().map_err(|_| ashpd::Error::InvalidAppID)?;
    ashpd::register_host_app_with_connection(conn.clone(), id).await?;
    let portal = GlobalShortcuts::with_connection(conn).await?;
    let session = portal.create_session(Default::default()).await?;
    let wanted = [NewShortcut::new("toggle", "Open or close Islet").preferred_trigger("CTRL+ALT+I")];
    portal.bind_shortcuts(&session, &wanted, None, BindShortcutsOptions::default()).await?.response()?;
    let mut activated = portal.receive_activated().await?;
    while let Some(event) = activated.next().await {
        if event.shortcut_id() == "toggle" {
            pressed();
        }
    }
    Ok(())
}
