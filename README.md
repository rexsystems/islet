# Islet

A small island for the top of a Windows screen: what is playing, synced lyrics, a timer, clipboard history, and shortcuts into Tarn.

The Linux version lives in [linux/](linux/README.md).

## Build and run

Windows 10 version 1809 or later, including Windows 11. The build uses the C# compiler included with .NET Framework. Run `./build.ps1 -Test` for the Windows smoke tests.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
.\Islet.exe
```

Hover the pill to open it, or press Ctrl+Alt+I. It closes on its own.

`installer\islet.iss` builds a per-user installer with Inno Setup; CI builds both on every push.

## What it does

- Now playing from any app that reports to Windows media controls, with seek, album art and a configurable waveform. The cover is read again after every song change until it settles, so a player that publishes the title before the picture still ends up right. A player with no cover shows its own icon.
- Synced lyrics from [lrclib.net](https://lrclib.net), in the open island and in the closed pill. When the song plays in Tarn, Tarn's own lyrics come first. Hover the lyrics to shift their timing by half a second or to try the next result ("wrong lyrics"); both are remembered per song.
- Pop-ups for a new song and for volume changes.
- 5, 15 and 25 minute timers. Clipboard history (in memory only).
- Two looks: liquid glass or classic black.
- Lives at the top of the screen, or as a strip that follows the taskbar on all four screen edges. The strip is a window owned by the taskbar, so nothing is injected into Explorer.
- A switch decides whether Islet shows up in screenshots and screen sharing. Hidden, the glass also stays live while the island is open.
- Start with Windows, and eight settings tabs. Right-click the tray icon for separate Settings and Waveform windows.
- A tray icon: click to open Islet; right-click for play, next, previous, hide Islet, lock the taskbar strip, start with Windows, settings and quit. The tooltip shows the song.
- The Windows tab changes a few Windows settings for your user: dark or light, taskbar icons left or centre, the search box, file extensions, hidden files, clock seconds, desktop icons, Task view and Widgets buttons, Snap layouts, compact folders, transparency, accent on the taskbar, full path in Explorer titles and the classic right-click menu. Windows 11 controls are hidden on Windows 10.
- Lyrics show the line before, the current one and the next, fade at the edges, and the current line lights up as it is sung. Size, neighbouring lines and the light-up are in settings. The lyrics source shows only while the pointer is over them.
- Change the keyboard shortcut (Ctrl+Alt+I by default), the pill width and the animation feel (calm, smooth or bouncy), hide the clock, or hide the island when nothing is playing.
- Open it on hover, with a wait you choose, or only on click. Set how long it stays after the pointer leaves.
- Taskbar strip: sit it on the left, centre or right, nudge it, change its width, hide the cover, the words or the play button, or drag it anywhere along the taskbar. Right-click it to lock it in place (or use Lock position in Strip). Four styles (Clear, Frost, Accent, Outline), one or two lines of text, a round or rounded cover, and an optional progress line for the song.
- Pick the accent colour, the distance from the top of the screen and a sideways shift for the pill.
- On Windows: pick the monitor or let the island follow the mouse; hide for games and films that fill the monitor, exclusive or borderless, and stay hidden while you type on another monitor or open Start; a file shelf (drag files in, drag them out later); CPU, memory and network readings; a pop-up for Caps Lock and Num Lock; scroll over the island for volume, over the timer to set any length; middle click for play or pause.

## Windows controls

- **Place** scales the island and its glass from 50% to 150%. The strip fits the taskbar separately, including compact taskbars.
- **Windows** controls taskbar auto-hide, slideshow navigation, the slideshow folder and its interval. Album art replaces the current wallpaper on all screens. Use the folder button to restart a slideshow.
- **Devices** changes pointer speed, keyboard repeat speed and delay, and the default output for music and calls. Refresh the mixer after opening an app or connecting headphones.
- **Profiles** applies Gaming, Lucru or Noapte. Saving a profile replaces its file in `%APPDATA%\Islet\profile-*.txt`. Profiles cover appearance, fullscreen hiding, strip styling, Windows switches and slideshow interval. They leave the wallpaper itself and devices alone.
- **Waveform** in the tray defaults to the current player's audio session. Choose **App** to pick an audio session manually. Both use the default output and group processes by name, so browser tabs can share a meter. **Output** analyses the whole selected device in four bands, including voice calls. No microphone is opened. Turn off **Enabled** to stop analysis.
- **More** checks GitHub Releases. Automatic updates are off by default. When enabled, Islet checks at startup and every 12 hours and installs a verified download on normal exit. You can also install and restart manually. Stable follows version tags. Enable Nightly for builds from main. Keep the executable named `Islet.exe` in a writable folder.

## Tarn

- Turn on the phone remote, copy its link, press Connect in Islet's settings. Adds like, shuffle, repeat and "up next". Newer Tarn keeps the link across restarts; older versions make a new one each time, so connect again after that.
The link is stored encrypted for your Windows user, and is kept out of the clipboard history.

## What leaves your computer

Update checks contact GitHub and compare the portable archive with the release's SHA-256 checksum. With lyrics on, the artist, title, album and length of the current song are sent to lrclib.net. Turn lyrics off in settings to stop that. Tarn is only contacted on `127.0.0.1`.

## Known limits

- These Windows controls are specific to the Windows app.
- The glass is a picture of the screen behind the island. While Islet shows in screenshots, it stays as it was when the island opened.
- The Windows tab changes only per-user settings and has been drawn but not run against every Windows build. Some of them, such as the classic right-click menu, need Explorer to restart before they show.
- Hover and animation feel have not been tested on other machines or with display scaling above 100%.

## License

[AGPL-3.0](LICENSE).
