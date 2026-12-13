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
- Start with Windows, and a settings page.

## Tarn and Azalea

- **Tarn:** turn on the phone remote, copy its link, press Connect in Islet's settings. Adds like, shuffle, repeat and "up next". Tarn makes a new link every time it restarts, so connect again after that.
- **Azalea:** turn on AI tools (MCP), copy the setup command, press Connect. Islet lists your servers and copies the `ssh` command. It only asks for the host list and never runs anything on a server.

Connection strings are stored encrypted for your Windows user, and are kept out of the clipboard history.

## What leaves your computer

With lyrics on, the artist and title of the current song are sent to lrclib.net. Turn lyrics off in settings to stop that. Tarn and Azalea are only contacted on `127.0.0.1`.

## Known limits

- Windows only for now. See [PLAN.md](PLAN.md) for the other systems.
- The glass is a picture of the screen behind the island. While the island is open it stays as it was when it opened.
- Hover and animation feel have not been tested on other machines or with display scaling above 100%.
