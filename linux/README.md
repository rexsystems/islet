# Islet for Linux

The same island as the Windows build, written in Rust on GPUI (like Tarn and Azalea): what is playing, synced lyrics, a timer, clipboard history, and shortcuts into Tarn and Azalea.

## Build and run

```sh
cargo build --release
./target/release/islet
```

Building needs the usual GPUI packages: xkbcommon, Wayland, Vulkan, fontconfig and freetype headers. On Fedora: `sudo dnf install libxkbcommon-devel wayland-devel vulkan-loader-devel fontconfig-devel`. Nothing else is needed at run time; sound goes through the PulseAudio protocol, which PipeWire answers.

`packaging/install.sh` installs it for your user under `~/.local`, with its menu entry, icon and the KDE panel widget. `packaging/install.sh --uninstall` removes all of that. `packaging/package.sh` makes the `.tar.gz`, and the `.rpm`, `.deb` and `.AppImage` when `rpmbuild`, `dpkg-deb` and `appimagetool` are installed. CI builds all four.

## Using it

Hover the pill to open it, or press Ctrl+Alt+I. The first time, the desktop asks you to allow that shortcut. It closes on its own.

```
islet --toggle   open or close (starts Islet if it is not running)
islet --open     open
islet --close    close
islet --quit     quit
islet --waybar   the pill's text as JSON lines, for a Waybar module
```

## Where it works

| Desktop | Island | Glass | Clipboard history |
| --- | --- | --- | --- |
| KDE Plasma (Wayland) | layer-shell, top or bottom edge | live blur from KWin | yes (ext-data-control) |
| Hyprland, Sway, other wlroots | layer-shell | blur where the compositor offers it | yes |
| GNOME (Wayland) | through XWayland, above other windows | denser glass, no blur | yes, through XWayland |
| X11 | override-redirect window | denser glass, no blur | yes (X11 selections) |

Hyprland, Sway and GNOME have not been tested yet; KDE Plasma 6.8 on Fedora has.

## In the panel

"In the panel" in Settings hides the pill. The island then opens from the bottom edge, above your panel, when you click Islet's widget:

- **KDE Plasma:** add the "Islet" widget to the panel (Add Widgets, search for Islet). It shows the line the pill would show, with the equalizer, and a click opens Islet.
- **Waybar:**

  ```json
  "custom/islet": {
      "exec": "islet --waybar",
      "return-type": "json",
      "on-click": "islet --toggle",
      "max-length": 40
  }
  ```

## Tarn and Azalea

- **Tarn:** turn on the phone remote, copy its link, press Connect in Islet's settings. Adds like, shuffle, repeat and "up next". When the song plays in Tarn, the lyrics come from Tarn (YouTube Music) first.
- **Azalea:** turn on AI tools (MCP), copy the setup command, press Connect. Islet lists your servers. A click asks Azalea to open that server through its single-instance socket, with no typing into its window. Right-click copies the `ssh` command.

Connection strings are kept in `~/.config/islet`, readable only by you, and stay out of the clipboard history.

## Lyrics

Lyrics come from lrclib.net, which is asked in a few ways: an exact match, a search on the cleaned title, the "Artist - Title" form video uploads use, and free text. Results are scored on title, artist and length. Hover the lyrics to shift their timing by half a second or, with "wrong lyrics", step to the next result. Both are remembered per song in `~/.config/islet/lyrics.json`.

## What leaves your computer

With lyrics on, the artist, title, album and length of the current song are sent to lrclib.net. Turn lyrics off in Settings to stop that. Tarn and Azalea are only contacted on `127.0.0.1`.

"Equalizer from the sound" (off by default) reads the output's monitor to split the sound into frequency bands. That is analysed in memory and never stored, but to the desktop it is a recording stream, so KDE shows its microphone icon while it runs. With it off, the bars sway with the music instead.

## Known limits

- The island follows the primary display. One island per monitor is not done yet.
- Keyboard focus: the island takes the keyboard when clicked (Escape closes it), not when opened with the shortcut.
- The global shortcut needs xdg-desktop-portal with GlobalShortcuts (KDE, GNOME 48+, Hyprland). Elsewhere, bind a key to `islet --toggle`.
