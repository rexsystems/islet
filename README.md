# Islet

A small island for the top of a Windows screen: what is playing, synced lyrics, a timer, clipboard history, and shortcuts into Tarn and Azalea.

## Build and run

Windows 10 or 11. Nothing to install: it uses the C# compiler that ships with .NET Framework.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
.\Islet.exe
```

Hover the pill to open it, or press Ctrl+Alt+I. It closes on its own.

## What it does

- Now playing from any app that reports to Windows media controls, with seek, album art and an equalizer that moves with the sound level.
- Synced lyrics from [lrclib.net](https://lrclib.net), in the open island and in the closed pill.
- Pop-ups for a new song and for volume changes.
- 5, 15 and 25 minute timers. Clipboard history (in memory only).
- Two looks: liquid glass or classic black.
- Lives at the top of the screen, or as a strip on the taskbar that opens upwards. The strip is a window owned by the taskbar, so nothing is injected into Explorer.
- A switch decides whether Islet shows up in screenshots and screen sharing. Hidden, the glass also stays live while the island is open.
- Start with Windows, and a settings page.

## Tarn and Azalea

- **Tarn:** turn on the phone remote, copy its link, press Connect in Islet's settings. Adds like, shuffle, repeat and "up next". Tarn makes a new link every time it restarts, so connect again after that.
- **Azalea:** turn on AI tools (MCP), copy the setup command, press Connect. Islet lists your servers. Clicking one brings Azalea forward, opens its Ctrl+/ menu, types the server and presses Enter, so Azalea itself makes the connection. Right-click copies the `ssh` command. Over MCP it only asks for the host list.

Connection strings are stored encrypted for your Windows user, and are kept out of the clipboard history.

## What leaves your computer

With lyrics on, the artist and title of the current song are sent to lrclib.net. Turn lyrics off in settings to stop that. Tarn and Azalea are only contacted on `127.0.0.1`.

## Known limits

- Windows only for now. See [PLAN.md](PLAN.md) for the other systems.
- The glass is a picture of the screen behind the island. While Islet shows in screenshots, it stays as it was when the island opened.
- Connecting through Azalea types into its window. If you switch windows during that second, it stops.
- Hover and animation feel have not been tested on other machines or with display scaling above 100%.
