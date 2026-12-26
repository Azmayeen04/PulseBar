# PulseBar — Lightweight Windows Taskbar Media Visualizer

> **System Requirements:** Windows 10 (2004 / build 19041+) or Windows 11 with a **bottom-edge horizontal taskbar**. Built for **.NET 10 LTS** (`net10.0-windows10.0.19041.0`) with automatic roll-forward to newer .NET versions. *(Note: .NET 8 reached End of Support on November 10, 2026; .NET 10 LTS is recommended.)*

<img width="985" height="55" alt="PulseBar taskbar media visualizer" src="https://github.com/user-attachments/assets/c01905e7-41b2-42cb-b088-1fc9e16e1c4a" />

## Quick Start (x64 & ARM64)
### Option A — Download & Run (Recommended · No .NET Needed)
1. Open **GitHub Releases** and download **`PulseBar-win-x64-Portable.zip`** (or `PulseBar-win-arm64-Portable.zip` for ARM64 laptops).
2. Extract the zip and double-click **`PulseBar.exe`** — **no .NET SDK or runtime install required**.
   - *(Smaller `-Standard.zip` builds are also provided for PCs that already have the .NET 10 Desktop Runtime installed.)*

### Option B — Build from Source (Developers · .NET 10 LTS SDK)
1. **Run from source**: double-click `launch.bat` to build and start PulseBar on this PC (requires the **.NET 10 LTS SDK**).
2. **Export a standalone release**: run `build-release.bat` and choose any folder (or drive like `D:\`) plus:
   - **Portable Standalone (`ENTER`, Recommended)**: compressed self-contained `PulseBar.exe` that runs on **any** Windows 10/11 PC with zero .NET install.
   - **Standard (`S`)**: compact (~2 MB) `PulseBar.exe` for PCs that already have the .NET 10+ Desktop Runtime installed.
   - Output includes `PulseBar.exe`, `uninstall.bat`, and `LICENSE`. User settings are saved cleanly in `%LOCALAPPDATA%\PulseBar\`.

<p align="center">
  <img width="330" height="286" alt="PulseBar media flyout card" src="https://github.com/user-attachments/assets/e16d8b37-6aac-4586-9528-ac96b78fb8d8" />
</p>

### What's New in v1.1.0
- **Instant Output Device Detection**: live Windows audio endpoint event updates with queued switches, full friendly device names, transient-error protection, and automatic re-verification.
- **4 Distinct Preview Card Themes**: **Neutral Glass**, **Album Wash** (live diagonal album-color gradient), **Crystal Frost** (airy translucent glass rim), and **Midnight Solid** (opaque matte).
- **Card Density & Layout Controls**: adjustable corner radius (`6–20 px`), compact card mode, and toggles to hide the volume slider or output device row.
- **7 Built-In Visualizer Presets**: adds **Studio Bars**, **Vinyl Horizon**, and **Neon Wave** alongside the 4 originals.
- **Tray Quick Controls & Preset Cycler**: Prev / Play / Pause / Next / Mute row, **Next Preset** cycler with live badge, and **Copy Now Playing** right in the right-click / System Tray menu.
- **Flyout Keyboard Shortcuts & Wheel Volume**: `Space` (play/pause), `←/→` (seek ±5s), `Ctrl+←/→` (track skip), `↑/↓` or mouse wheel on volume, `M` (mute), `Tab` (switch session), and `Ctrl+C` (copy track).
- **Settings Backup & Restore + Double-Click Action**: one-click JSON **Export / Import** in Settings, configurable widget double-click action, shortcuts cheat sheet, and expanded diagnostics (`PrivateMem`, `ManagedHeap`, uptime, active sessions & device).

### Using PulseBar
1. **Customize**: click the pill to open the **Flyout card** and click the gear icon (`⚙`), or right-click the widget / System Tray icon > **Customize PulseBar...**.
   - **Host Mode:** **Overlay** is the default (recommended for Windows 11). **Taskbar-Attached** is available as an experimental toggle (best for Windows 10).
   - **First-run note:** PulseBar defaults to **All Media** so Spotify, Apple Music, YouTube (Edge/Chrome/Brave), and podcasts appear immediately. Switch to **Music Only** anytime from the Tray Menu or Settings. The visualizer bars react to all sound on your default audio output device (music, games, videos, and notifications).
2. **Move & Seek**: hold **Shift + Left-Drag** (or **Alt + Drag**) to place the pill anywhere (switches Dock Position to `Manual`), **Ctrl + Shift + Drag** to slide horizontally along the taskbar, or click/drag the **Flyout progress bar** to seek tracks.
3. **Updating & Uninstalling**: to update, quit PulseBar from the System Tray and replace `PulseBar.exe`. To uninstall, run `uninstall.bat` (portable apps do not appear in Windows *Installed Apps*).

<p align="center">
  <img width="377" height="417" alt="PulseBar settings window" src="https://github.com/user-attachments/assets/f49d82ce-ebd5-48fa-bdc3-217f8dd89667" />
</p>

## Privacy
PulseBar runs **100% locally** on your PC. It makes **no internet requests**, sends **no telemetry or analytics**, and has no auto-updater. Audio captured via Windows WASAPI loopback stays strictly in RAM to render the visualizer and is never recorded or saved to disk. Album art is cached in memory only (up to 2 images). Settings and presets live in `%LOCALAPPDATA%\PulseBar\`. Errors are written locally to `pulsebar-error.log` (256 KB cap). Diagnostic logging is **off by default**; running `launch.bat --diag` (or `PulseBar.exe --diag`) writes app IDs, playback actions, and local executable paths to `pulsebar-diag.log` (512 KB cap) — review/redact paths before sharing logs publicly.

## Unsigned Binary & SmartScreen Note
Community releases may be unsigned. On first launch, Windows Defender SmartScreen may display *"Windows protected your PC"*. Verify the download matches the published `SHA256SUMS-*.txt` file before clicking **More info → Run anyway**, or build directly from source using `build-release.bat`.

## Folder & File Guide
| Path | Purpose | Needed in Release? |
| --- | --- | --- |
| `launch.bat` | One-click build & launch from source (pass `--diag` for a startup diagnostic log) | Source only |
| `build-release.bat` | Exports `PulseBar.exe`, `uninstall.bat`, and `LICENSE` | Source only |
| `uninstall.bat` | Prompts first, refuses to run inside source folders, removes Startup entries & release files, keeps saved settings by default, and deletes itself | **Yes** |
| `LICENSE` | MIT License for PulseBar & NAudio 2.2.1 attribution | **Yes** |
| `.github/workflows/release.yml` | Builds `win-x64` & `win-arm64` zips, audits NuGet vulns & writes SHA-256 checksums | GitHub Actions |
| `config/settings.json` / `presets.json` | Default settings & presets embedded into `PulseBar.exe` | Embedded |
| `src/PulseBar.csproj` / `src/app.manifest` | .NET 10 LTS project & Windows manifest (`asInvoker`, `PerMonitorV2`) | Source only |
| `src/PulseBar.ico` | Multi-resolution (16/32/48 px) tray & executable icon embedded into `PulseBar.exe` | Embedded |
| `src/App.xaml` + `.cs` | Single-instance guard, System32 DLL search hardening & capped logging | Source only |
| `src/Core/` | `Models.cs` + `MediaAudioEngine.cs` (WASAPI FFT, SMTC, bounded art LRU cache & seek) | Source only |
| `src/UI/` | `MainWindow`, `FlyoutWindow`, `ContextMenuWindow`, `SettingsWindow`, `VisualizerCanvas` | Source only |
