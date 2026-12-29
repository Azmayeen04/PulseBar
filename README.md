# PulseBar

**Your music, living on the Windows taskbar.** A quiet, local-only media pill and live audio visualizer for Windows 10 & 11 — no bloat, no cloud, no drama.

<p align="center">
<img width="426" height="66" alt="PulsBar" src="https://github.com/user-attachments/assets/51f71d6f-47ac-4863-9778-3d34086296c0" />
</p>

> **Requires:** Windows 10 (build 19041+) or Windows 11 with a bottom-edge horizontal taskbar. Built on **.NET 10 LTS** (`net10.0-windows10.0.19041.0`) with automatic roll-forward.

## Quick Start

### Option A — Download & Run (Recommended · No .NET Needed)
1. Grab **`PulseBar-win-x64-Portable.zip`** (or `win-arm64` for ARM64 PCs) from **GitHub Releases**.
2. Extract it and double-click **`PulseBar.exe`**. Done.
   - Already have the .NET 10 Desktop Runtime? The smaller `-Standard.zip` build works too.

### Option B — Build from Source (.NET 10 LTS SDK)
- **Run now:** double-click `launch.bat`.
- **Export a release:** run `build-release.bat`, pick a folder, and choose **Portable** (`ENTER`) or **Standard** (`S`).

<p align="center">
  <img width="330" height="286" alt="PulseBar media flyout card" src="https://github.com/user-attachments/assets/e16d8b37-6aac-4586-9528-ac96b78fb8d8" />
</p>

## Highlights
<img width="985" height="55" alt="PulseBar taskbar media visualizer" src="https://github.com/user-attachments/assets/c01905e7-41b2-42cb-b088-1fc9e16e1c4a" />
- **7 visualizer presets** reacting smoothly to live WASAPI loopback audio — from tight studio bars to vinyl horizon and neon wave.
- **5 borderless preview card themes**: **Translucent Glass**, **Album Tint** (live album-color gradient with adjustable **Tint Strength**), **Match Pill**, **Clear Frost**, and **Midnight Solid** — with compact mode and custom corner rounding.
- **Auto-hide native**: slides in lockstep with the Windows taskbar, stays open while a card or menu is active, and keeps out of the way of fullscreen apps and shell overlays.
- **Quick controls everywhere**: inline transport, tray menu preset cycler, wheel volume, live output device readout, and keyboard shortcuts (`Space`, `←/→`, `Ctrl+←/→`, `↑/↓`, `M`, `Tab`, `Ctrl+C`).
- **Backup & restore**: one-click JSON export/import in Settings, plus built-in diagnostics when you need them.

### Using PulseBar
1. **Customize**: click the pill and hit `⚙`, or right-click the widget / tray icon → **Customize PulseBar...**.
   - **Host Mode:** **Overlay** (default, recommended for Windows 11) or **Taskbar-Attached** (experimental, best on Windows 10).
   - **Filtering:** defaults to **All Media** (Spotify, Apple Music, browsers, podcasts). Flip to **Music Only** anytime. Visualizer bars react to all sound on your default audio output device.
2. **Move & Seek**: **Shift + Drag** (or **Alt + Drag**) to place anywhere, **Ctrl + Shift + Drag** to slide horizontally along the taskbar, or drag the flyout progress bar to seek.
3. **Update & Uninstall**: quit from the tray and replace `PulseBar.exe` to update. Run `uninstall.bat` to remove cleanly (keeps settings by default).

<p align="center">
  <img width="377" height="417" alt="PulseBar settings window" src="https://github.com/user-attachments/assets/f49d82ce-ebd5-48fa-bdc3-217f8dd89667" />
</p>

## Privacy & SmartScreen
Runs **100% locally** — zero internet requests, zero telemetry, zero audio saved to disk. Album art lives in RAM only (up to 2 images), settings live in `%LOCALAPPDATA%\PulseBar\`, and capped diagnostic logs (`--diag`) are off by default. Review/redact paths before sharing a `pulsebar-diag.log`.

Community builds may be unsigned. If SmartScreen pops up on first launch, verify the file against `SHA256SUMS-*.txt` before clicking **More info → Run anyway** — or build straight from source.

## Files
| Path | Purpose | In Release? |
| --- | --- | --- |
| `launch.bat` | Build & run from source (supports `--diag`) | Source only |
| `build-release.bat` | Exports `PulseBar.exe`, `uninstall.bat`, and `LICENSE` | Source only |
| `uninstall.bat` | Prompts first, refuses to run inside source folders, cleans up Startup & files, deletes itself | **Yes** |
| `LICENSE` | MIT License + NAudio 2.2.1 attribution | **Yes** |
| `.github/workflows/release.yml` | Builds `win-x64` & `win-arm64` zips, audits packages & generates SHA-256 checksums | GitHub Actions |
| `config/` & `src/` | Embedded defaults, icons, manifest, audio engine & WPF UI | Source only |
