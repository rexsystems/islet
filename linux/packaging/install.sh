#!/usr/bin/env bash
# Installs Islet for this user under ~/.local, or removes it with --uninstall.
#   packaging/install.sh            # from linux/, after `cargo build --release`
#   packaging/install.sh --uninstall
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/.." && pwd)"
data="${XDG_DATA_HOME:-$HOME/.local/share}"
bin="$HOME/.local/bin"

if [ "${1:-}" = "--uninstall" ]; then
  islet --quit 2>/dev/null || true
  rm -f "$bin/islet" "$data/applications/me.rexsystems.Islet.desktop" \
        "$data/icons/hicolor/scalable/apps/me.rexsystems.Islet.svg" \
        "${XDG_CONFIG_HOME:-$HOME/.config}/autostart/islet.desktop"
  kpackagetool6 --type Plasma/Applet --remove me.rexsystems.islet >/dev/null 2>&1 || true
  update-desktop-database "$data/applications" 2>/dev/null || true
  echo "Removed Islet. Settings stay in ~/.config/islet; delete that folder to forget them."
  exit 0
fi

[ -x "$root/target/release/islet" ] || { echo "Build first: cargo build --release" >&2; exit 1; }
install -Dm755 "$root/target/release/islet" "$bin/islet"
install -Dm644 "$here/me.rexsystems.Islet.desktop" "$data/applications/me.rexsystems.Islet.desktop"
install -Dm644 "$here/me.rexsystems.Islet.svg" "$data/icons/hicolor/scalable/apps/me.rexsystems.Islet.svg"
update-desktop-database "$data/applications" 2>/dev/null || true
if command -v kpackagetool6 >/dev/null; then
  kpackagetool6 --type Plasma/Applet --upgrade "$root/plasmoid/me.rexsystems.islet" >/dev/null 2>&1 \
    || kpackagetool6 --type Plasma/Applet --install "$root/plasmoid/me.rexsystems.islet" >/dev/null
fi
echo "Installed to $bin/islet. Start it with: islet"
