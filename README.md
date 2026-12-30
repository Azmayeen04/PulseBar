<div align="center">

# PulseBar

**Give your Windows taskbar a pulse.**  
A featherweight, live-audio media pill & visualizer for Windows 10 and 11 — pure local magic, zero cloud, zero bloat.

<<<<<<< Updated upstream
<p align="center">
<img width="426" height="66" alt="PulsBar" src="https://github.com/user-attachments/assets/51f71d6f-47ac-4863-9778-3d34086296c0" />
</p>
=======
<p>
  <img alt="Windows 10 & 11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=flat-square&logo=windows&logoColor=white" />
  <img alt=".NET 10 LTS" src="https://img.shields.io/badge/.NET-10%20LTS-512BD4?style=flat-square&logo=dotnet&logoColor=white" />
  <img alt="License: MIT" src="https://img.shields.io/badge/License-MIT-22C55E?style=flat-square" />
  <img alt="100% Local" src="https://img.shields.io/badge/Telemetry-Zero-0EA5E9?style=flat-square" />
</p>

<img width="426" height="66" alt="PulsBar" src="https://github.com/user-attachments/assets/51f71d6f-47ac-4863-9778-3d34086296c0" />
>>>>>>> Stashed changes

</div>

<p align="center">
  <img width="985" height="55" alt="PulseBar taskbar media visualizer" src="https://github.com/user-attachments/assets/c01905e7-41b2-42cb-b088-1fc9e16e1c4a" />
</p>

---

## Why you'll vibe with it

- **Bars that actually feel the beat** — 7 hand-tuned presets powered by live WASAPI loopback audio, from crisp **Fluent Spectrum** bars to **Silk Waveform**, **Mirror Equalizer**, **Ambient Pulse**, **Vinyl Horizon**, and **Neon Wave**.
- **Color-matched to what's spinning** — pulls vibrant accents straight from your album art for both the visualizer and the card.
- **5 glassy card moods** — **Translucent Glass**, **Album Tint** (with adjustable **Tint Strength**), **Match Pill**, **Clear Frost**, and **Midnight Solid**, in full or compact layouts.
- **Crisp in Dark & Light mode** — tuned surfaces, hairline edges, and readable contrast whether your desktop is midnight-sleek or bright daylight.
- **Respects your taskbar** — slides away with auto-hide, steps aside for Start / `Win+A` / Alt+Tab / fullscreen games, and sleeps quietly when audio pauses.
- **Built for real setups** — Spotify, Apple Music, Tidal, YouTube Music, Deezer, SoundCloud, foobar2000, MusicBee, AIMP, VLC, Pocket Casts, Edge, Chrome, Brave, Firefox, Vivaldi, Zen, and more.

<p align="center">
  <img width="330" height="286" alt="PulseBar media flyout card" src="https://github.com/user-attachments/assets/e16d8b37-6aac-4586-9528-ac96b78fb8d8" />
</p>

<<<<<<< Updated upstream
## Highlights
<img width="985" height="55" alt="PulseBar taskbar media visualizer" src="https://github.com/user-attachments/assets/c01905e7-41b2-42cb-b088-1fc9e16e1c4a" />

- **7 visualizer presets** reacting smoothly to live WASAPI loopback audio — from tight studio bars to vinyl horizon and neon wave.
- **5 preview card themes**: **Translucent Glass**, **Album Tint** (live album-color gradient with adjustable **Tint Strength**), **Match Pill**, **Clear Frost**, and **Midnight Solid** — with compact mode and custom corner rounding.
- **Auto-hide native**: slides in lockstep with the Windows taskbar, stays open while a card or menu is active, and keeps out of the way of fullscreen apps and shell overlays.
- **Quick controls everywhere**: inline transport, tray menu preset cycler, wheel volume, live output device readout, and keyboard shortcuts (`Space`, `←/→`, `Ctrl+←/→`, `↑/↓`, `M`, `Tab`, `Ctrl+C`).
- **Backup & restore**: one-click JSON export/import in Settings, plus built-in diagnostics when you need them.
=======
---
>>>>>>> Stashed changes

## Get PulseBar

> **Requirements:** Windows 10 (build 19041+) or Windows 11 with a bottom-edge horizontal taskbar.

### Download & Run *(No .NET needed)*
1. Grab **`PulseBar-win-x64-Portable.zip`** *(or `win-arm64` for ARM64 PCs)* from **[Releases](../../releases)**.
2. Unzip it anywhere and double-click **`PulseBar.exe`**. That's it — enjoy the bounce.
   - Already have the .NET 10 Desktop Runtime? The tiny `-Standard.zip` build works too.

### Build from Source *(.NET 10 LTS SDK)*
- **Try it right away:** double-click `launch.bat`.
- **Make a clean release folder:** run `build-release.bat`, pick a folder, choose **Portable** (`ENTER`) or **Standard** (`S`), and optionally add a Start Menu shortcut.

---

## Make it yours

<p align="center">
  <img width="377" height="417" alt="PulseBar settings window" src="https://github.com/user-attachments/assets/f49d82ce-ebd5-48fa-bdc3-217f8dd89667" />
</p>

- **Open Settings:** click the pill → hit `⚙`, or right-click the widget / tray icon → **Customize PulseBar...**.
- **Move it anywhere:** **Shift + Drag** (or **Alt + Drag**) to place freely, or **Ctrl + Shift + Drag** to glide along the taskbar.
- **Filter what shows up:** defaults to **All Media**; flip to **Music Only** anytime. *(Note: the visualizer bars dance to all sound on your default audio output device.)*
- **Backup & restore:** one-click JSON export/import in Settings.

### Quick shortcuts *(inside the preview card)*

| Action | Control |
| --- | --- |
| Play / Pause | `Space` |
| Seek / Previous & Next Track | `← / →` or `Ctrl + ← / →` |
| App Volume & Mute | `↑ / ↓` · `M` · or Mouse Wheel |
| Switch Media App | `Tab` |
| Copy Now Playing | `Ctrl + C` |

---

## Good to know

- **Updating & uninstalling:** quit from the tray and swap `PulseBar.exe` to update. Run **`uninstall.bat`** to remove everything cleanly (it removes Startup & Start Menu shortcuts and keeps your settings unless you ask it to wipe them).
- **Host mode:** **Overlay** (default) is recommended for Windows 11. **Taskbar-Attached** is experimental and best left for Windows 10.
- **VLC track info:** VLC is allowed by default so its audio animates the bars right away, but standard VLC 3.x on Windows doesn't publish track titles/artwork to Windows SMTC unless you add a community SMTC plugin (such as `vlc-smtc`).
- **Privacy:** **100% local.** Zero telemetry, zero internet calls, zero audio written to disk. Album art stays in RAM only (up to 2 covers), settings live in `%LOCALAPPDATA%\PulseBar\`, and diagnostic logs (`--diag`) are off by default.
- **SmartScreen:** unsigned community builds can trigger Windows SmartScreen on first launch. Verify your zip against `SHA256SUMS-*.txt` before clicking **More info → Run anyway** — or build from source.

---

## License

MIT License · Audio powered by **NAudio 2.2.1** (shipped as `PulseBar-LICENSE.txt` in releases).  
Found a glitch or want to tune the vibe? Open an issue or send a PR — just keep it snappy, clean, and light on the taskbar.
