# KTC M27P6S Control Center

A lightweight, native **.NET 6.0 (WPF + CLI)** hardware control utility for the **KTC M27P6S** (and probably sibling KTC monitors like the M27P6 / `SKG` Mini-LED models) over **DDC/CI** (DisplayPort / HDMI cable).

Built as a fast, rock-solid replacement for the official Electron-based KTC software, with a UI specifically designed to **mirror the physical monitor OSD 1:1** (matching its exact section hierarchy, naming, and layout: `Display → Color → Gaming Setup → Advanced Settings → Input → System Set`). Unlocks **Dual-Mode (`4K @ 160Hz` ↔ `FHD @ 320Hz`)**, **Dynamic Clarity (`DAC+` / `DAC Pro`)**, **Mini-LED Local Dimming**, **custom multi-setting presets**, **hardware scaler telemetry**, and a complete **CLI (`ktc.exe`)** for hotkeys, scripts, or StreamDeck.

> <sub>**Author's Note:** This project was developed entirely with AI (Google Antigravity) through reverse-engineering KTC's VCP definitions and live hardware probing on a **KTC M27P6S** (firmware **`EUR-1.0.1`**). Basically I haven't tested it on other machines or monitor revisions except mine and don't really want to unless someone really needs it, although it should probably work on sibling KTC models (like M27P6) or you can ask an AI agent for help. I did it because the official KTC app was missing core features, mislabeled settings, and froze the monitor.</sub>

![KTC M27P6S Control Center — Favorites & Quick Presets](preview_favorites.png)

<details>
<summary>More Screenshots (All Settings & App Settings)</summary>

**All Settings (Display & Color):**
![All Settings](preview_all_settings.png)

**App Settings (Loading Lock, Startup Tab & Auto-Discovered Favorites):**
![App Settings](preview_app_settings.png)

</details>

---

## Features

- **Native In-Process DDC/CI (~40–60ms per click):** Talks directly to Windows `dxva2.dll` using a persistent physical monitor handle with safe I2C pacing (`20–45ms`) and a cross-process mutex (`Local\KtcMonitorDdcciMutex`) shared with `ktc.exe`.
- **Fast Lazy Loading & Auto-Discovered Favorites (~0.6s startup):** Starts on your **Favorites** tab and queries only the visible controls on demand; other categories load on first visit and stay cached. Any card tagged in XAML is automatically discovered in **App Settings → Favorites Selection**.
- **Custom Editable Presets (`⚡ Presets`):** Create, edit, delete, or capture multi-setting profiles (e.g. *Gaming 320Hz*: `FHD 320Hz + DAC+ + Overdrive Advanced + Brightness 75% + Low Input Lag On` ↔ *Desktop 4K*). Handles **Dual-Mode DP PHY re-negotiation** automatically, waits for hardware `VCP 0xE5` confirmation, applies settings in hardware-safe order (modes → DAC → Brightness), and verifies/retries any register that didn't stick.
- **Multi-Monitor Selector & Strict KTC-Only Binding:** Lists all connected displays with real EDID names (`M27P6S`, `M27P6`, etc.) and Windows display numbers (`DISPLAY1`, `DISPLAY2`…), lets you switch between multiple KTC/SKG monitors (`SKG27AE`, `SKG2774`, `MONITOR\SKG`, `MONITOR\KTC`), remembers your selection in `settings.json`, and keeps non-KTC displays disabled as *Unsupported*. Never touches secondary displays or jumps to another monitor during a Dual-Mode switch.
- **Custom Saved Slider Values:** Save arbitrary custom quick-value pills on **Brightness**, **Contrast**, **Black Equalize**, **Sharpness**, and **Volume** (`+ Save` to add, right-click pill to remove).
- **Live Scaler Telemetry & Header Badge:** Displays actual hardware scaler resolution & exact vertical refresh (`3840×2160 @ 160.34Hz`) alongside Windows display mode (toggleable in App Settings), plus **Monitor Usage Time** (`0xC0`), **Horizontal Frequency** (`0xAC`), **Power Control** (`Standby / Off`), and **Partial Resets**.
- **Loading Lock / Command Queue Toggle:** Grays out and locks monitor controls while reading DDC/CI by default so you never click stale state — or disable in **App Settings** to keep controls active and queue commands.
- **Complete CLI (`ktc.exe`):** Scriptable command-line interface with human-readable and `--json` status output.

---

## How It Works

1. **Discovery (`DdcciHelper.cs` / `Program.cs`):** Enumerates active displays via `EnumDisplayMonitors` + `EnumDisplayDevices` (`MONITORINFOEX.szDevice`). Matches `MONITOR\SKG...` / `MONITOR\KTC...` instantly without sending I2C probes to non-KTC monitors, and binds to the KTC physical monitor handle (note: on Windows `dxva2.dll`, handle `0` / `IntPtr.Zero` is a valid 0-based handle!).
2. **Serialized I2C Bus Access:** All reads/writes pass through an in-process `SemaphoreSlim(1, 1)` and a named Windows `Mutex` (`Local\KtcMonitorDdcciMutex`), with `20–45ms` pacing and 3-attempt retries so the monitor's I2C scaler MCU is never flooded or corrupted.
3. **Dual-Mode Recovery (`4K @ 160Hz` ↔ `FHD @ 320Hz`):** Switching `VCP 0xE5` drops the DisplayPort link for ~3–5 seconds and triggers a storm of `WM_DISPLAYCHANGE` events. The GUI suppresses intermediate events, debounces external display changes (`1200ms`), probes `VCP 0xE5` until the hardware confirms the new mode (resolution-agnostic, works even if Windows runs 720p/1440p), waits `1.1s` for scaler stabilization, and runs one clean reload.
4. **Auto-Discovered UI Architecture:** Every controllable setting card in `MainWindow.xaml` carries a `Tag="<key>"`. On startup, `DiscoverFeatureCards()` walks all 6 OSD sections to dynamically build **App Settings → Favorites Selection** and manage **Favorites** visibility — no hardcoded lists to maintain when adding new settings.

---

## Quick Start

### 1. Run the Precompiled App (`KtcControl-App/`)

*(Requires Windows 10/11 x64 with **.NET 6.0 Desktop Runtime** and **DDC/CI = On** in the monitor OSD).*

- **GUI:** Launch `KtcControl-App\KtcMonitorControl.exe` (or run `.\ktc.exe --gui`).
- **CLI:** Use `KtcControl-App\ktc.exe` from PowerShell, batch scripts, AutoHotkey, or StreamDeck:

```powershell
# List all connected monitors and compatibility status
.\ktc.exe --list
.\ktc.exe --list --json

# Target a specific KTC monitor in multi-monitor setups (1-based index, name, or DISPLAYn)
.\ktc.exe -m M27P6S -s
.\ktc.exe -m 3 -b 50

# Print current status (human-readable or JSON)
.\ktc.exe -s
.\ktc.exe -s --json

# Switch Dual-Mode (4k=0, fhd=1, or toggle)
.\ktc.exe -dm fhd
.\ktc.exe -dm 4k

# Combine multiple settings in one command
.\ktc.exe -b 75 -od adv --dac dac+ --lag on

# HDR (off|0, display|1, game|2, cinema|3, 600|4) & Local Dimming (off|0, auto|1, low|4, std|2, high|3)
.\ktc.exe --hdr game -ld high

# RGB Light (off|0, breathing|1, red|2, green|3, blue|4, yellow|5, magenta|6, cyan|7, white|8)
.\ktc.exe --rgb cyan

# Game Assist (timer: off|15|30|45|60|90, crosshair: off|1..10, fps: on|off)
.\ktc.exe --timer 30 --crosshair 2 --fps on

# Color & Professional Spaces
.\ktc.exe --prof native --gamma 2.2 --colortemp warm --lowblue 25
```

---

### 2. Build from Source

Requires the **.NET 6.0 SDK** (`win-x64`). Run the included publish script from the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File .\build_and_publish.ps1
```

This stops any running instances, publishes both `KtcQuickControl` and `KtcMonitorControl` in `Release` mode (`win-x64`) into `KtcControl-App/`, and syncs `KtcQuickControl.exe` → `ktc.exe`.

---

## Configuration (`KtcControl-App/settings.json`)

All GUI preferences, custom presets, favorites, and saved slider pills are stored automatically in `settings.json` alongside `KtcMonitorControl.exe`:

```json
{
  "DefaultTab": "favorites",
  "LockControlsWhileLoading": true,
  "LazyLoadCategories": true,
  "ShowPresetsInFavorites": true,
  "HideWindowsModeInHeader": false,
  "EnableDiagnosticLogging": false,
  "SelectedMonitorId": null,
  "FavoriteIds": [
    "brightness",
    "dualmode",
    "dac",
    "overdrive",
    "localdimming"
  ],
  "Presets": [
    {
      "Id": "preset_gaming_320",
      "Name": "Gaming 320Hz",
      "DualMode": 1,
      "Brightness": 75,
      "Overdrive": 2,
      "Dac": 1,
      "LowInputLag": 1
    },
    {
      "Id": "preset_desktop_4k",
      "Name": "Desktop 4K",
      "DualMode": 0,
      "Brightness": 30,
      "Dac": 0,
      "LocalDimming": 0
    }
  ],
  "CustomSliderValues": {
    "brightness": [15, 35, 60]
  }
}
```

Diagnostic logging (`gui.log`) is **disabled by default** so nothing is written to disk during normal use; you can enable it in **App Settings** when troubleshooting.

---

## Complete Reverse-Engineered DDC/CI (VCP) Reference

Mapped by decoding V8 SMI constants from KTC's official `vcp.jsc` bytecode and scanning all 256 VCP registers (`0x00–0xFF`) directly on live **KTC M27P6S** hardware (`EUR-1.0.1`, EDID `SKG27AE`). Out of **91** readable registers on the monitor, **54** are implemented.

### Display
| Feature | VCP (Hex) | Dec | Values / Range | Notes |
|---|---:|---:|---|---|
| **Brightness** | `0x10` | 16 | `0 – 100` | Standard VCP luminance |
| **Contrast** | `0x12` | 18 | `0 – 100` | Standard VCP contrast |
| **Black Equalize** | `0x2E` | 46 | `0 – 100` (step 5) | Shadow detail booster |
| **Sharpness** | `0x87` | 135 | `0 – 10` | Displayed ×10 (`0% – 100%`) |
| **Preset Mode** | `0xDC` | 220 | `1`=Standard, `2`=Movie, `3`=Reader, `4`=RTS, `5`=FPS 1, `6`=FPS 2, `7`=Player 1, `8`=Player 2, `9`=Player 3 | Picture presets |
| **Aspect Ratio** | `0xDB` | 219 | `0`=Full, `1`=16:9, `2`=4:3 | Hardware scaling |
| **Professional Modes** | `0xF1` | 241 | `0`=Native, `1`=sRGB, `2`=DCI-P3, `3`=Adobe RGB, `4`=BT.2020 | Non-Native modes lock Gamma, Hue, Saturation & Low Blue Light |

### Color
| Feature | VCP (Hex) | Dec | Values / Range | Notes |
|---|---:|---:|---|---|
| **Color Temperature** | `0x14` | 20 | `0`=Preset, `1`=Normal, `2`=Warm, `3`=Cool, `4`=User | 0-indexed |
| **User RGB** | `0x16` / `0x18` / `0x1A` | 22 / 24 / 26 | `0 – 100` (R / G / B) | Active when Color Temp = `User` (`4`) |
| **Gamma** | `0x72` | 114 | `0`=Off, `1`=1.8, `2`=2.0, `3`=2.2, `4`=2.4 | Native mode only |
| **6-Axis Hue** | `0x9B – 0xA0` | 155 – 160 | `0 – 100` (R=155, Y=156, G=157, C=158, B=159, M=160) | Native mode only |
| **6-Axis Saturation** | `0x59 – 0x5E` | 89 – 94 | `0 – 100` (R=89, Y=90, G=91, C=92, B=93, M=94) | Native mode only |
| **Low Blue Light** | `0xFB` | 251 | `0`, `25`, `50`, `75`, `100` | Discrete 25% steps; Native mode only |
| **Color Range** | `0xF2` | 242 | `0`=Auto, `1`=Full Range, `2`=Limited Range | Real opcode is `0xF2` (`0xF5` does not respond) |

### Gaming Setup
| Feature | VCP (Hex) | Dec | Values / Range | Notes |
|---|---:|---:|---|---|
| **Adaptive-Sync** | `0xCF` | 207 | `0`=Off, `1`=On | FreeSync / G-Sync |
| **Overdrive** | `0xE0` | 224 | `0`=Off, `1`=Standard, `2`=Advanced, `3`=Ultra Fast, `4`=Dynamic Overdrive | `Advanced` (`2`) recommended for 160/320Hz |
| **Game Timer** | `0xAF` | 175 | `0`=Off, `1`=15:00, `2`=30:00, `3`=45:00, `4`=60:00, `5`=90:00 | No 75:00 timer exists in firmware (`5` = 90:00) |
| **Crosshair** | `0xD8` | 216 | `0`=Off, `1/2`=Red, `3/4`=Yellow, `5/6`=Cyan, `7/8`=Green, `9/10`=Purple (Dot / Cross) | Rendered as crisp colored vector reticles in GUI |
| **FPS Counter** | `0xE4` | 228 | `0`=Off, `1`=On | Hardware refresh overlay |
| **Low Input Lag** | `0xE2` | 226 | `0`=Off, `1`=On | Frame buffer bypass |
| **Dynamic Clarity (DAC)** | `0xE1` | 225 | `0`=Off, `1`=DAC+, `2`=DAC Pro | Backlight strobing (MPRT); requires ≥100Hz, incompatible with FreeSync/HDR |

### Advanced Settings
| Feature | VCP (Hex) | Dec | Values / Range | Notes |
|---|---:|---:|---|---|
| **HDR** | `0xE9` | 233 | `0`=Off, `1`=Display HDR, `2`=HDR Game, `3`=HDR Cinema, `4`=HDR 600 | Real opcode is `0xE9` (`0xDD` is `OTA_UPGRADE`) |
| **RGB Light** | `0xD1` | 209 | `0`=Off, `1`=Breathing, `2`=Red, `3`=Green, `4`=Blue, `5`=Yellow, `6`=Magenta, `7`=Cyan, `8`=White | Real opcode is `0xD1` (`0xE3` is unrelated) |
| **Local Dimming** | `0xF4` | 244 | `0`=Off, `1`=Auto, `4`=Low, `2`=Standard, `3`=High | Mini-LED full-array zone dimming |
| **KVM** | `0xD9` | 217 | `0`=Off, `1`=Auto, `2`=USB UP, `3`=Type-C USB 2.0 | Upstream USB switch |
| **Dual-Mode** | `0xE5` | 229 | `0`=4K @ 160Hz, `1`=FHD @ 320Hz | Re-initializes DP PHY (~4–5s) |
| **DSC** | `0xDA` | 218 | `0`=Off, `1`=On | Required for 4K 160Hz / FHD 320Hz over DP 1.4 (reverts to On at max refresh) |
| **DCR *(Hidden)*** | `0xF3` | 243 | `0`=Off, `1`=On | Hidden scaler Dynamic Contrast Ratio (absent from OSD); dims backlight below 0% and locks Brightness while On |
| **DDC/CI Status** | `0xDF` | 223 | Read-only (`513`) | Active DDC/CI flag |
| **Device ID** | `0xBD` | 189 | Read-only (`100`) | KTC hardware identifier |

### Input, System Set & Telemetry
| Feature | VCP (Hex) | Dec | Values / Range | Notes |
|---|---:|---:|---|---|
| **Input** | `0x60` | 96 | Read-only (`0`=Auto, `17`=HDMI 1, `18`=HDMI 2, `15`=DP, `16`/`27`=Type-C) | **Disabled for writing** — writing `0x60` crashes/reboots M27P6S firmware |
| **OSD Language (Read)** | `0xCB` | 203 | `1`=EN, `2`=ZH, `3`=PT/DE… | Reads current OSD language index |
| **OSD Language (Write)** | `0x68` | 104 | `2`=English, `1`=简体中文, `13`=Português | Firmware only accepts writes for these 3 languages; others are OSD-only |
| **OSD H / V Position** | `0x90` / `0xAD` | 144 / 173 | `0 – 100` | OSD placement |
| **OSD Timeout** | `0x3F` | 63 | `15`, `30`, `45`, `60` | Seconds before OSD hides |
| **OSD Transparency** | `0xA7` | 167 | `0`=0%, `1`=20%, `2`=40%, `3`=60%, `4`=80%, `5`=100% | Background opacity |
| **OSD Style** | `0xBE` | 190 | `0`=Glow orange, `1`=Crystal blue, `2`=Begonia Red, `3`=Cypress green | OSD accent theme |
| **LED Indicator** | `0xEA` | 234 | `0`=Off, `1`=On | Front power LED |
| **Audio Mute / Volume** | `0x8D` / `0x63` | 141 / 99 | Mute `0/1`, Volume `0 – 100` | 3.5mm audio output (`0x62` mirrors `0x63`) |
| **Power Control** | `0xD6` | 214 | `1`=On, `4`=Standby (DPMS), `5`=Power Off | Affects KTC monitor only |
| **Resets** | `0x05` / `0x08` / `0x04` | 5 / 8 / 4 | Write `1` | `0x05`=Brightness/Contrast, `0x08`=Color, `0x04`=Factory Reset *(Untested)* |
| **Telemetry (Read-Only)** | `0xC0`, `0x22`, `0x32`, `0xAE`, `0xAC` | 192, 34, 50, 174, 172 | Usage Hours, Width, Height, V-Freq×100, H-Freq×100 | Live hardware scaler metrics |

---

## Known Limitations & Hardware Quirks

Verified via full 256-register (`0x00–0xFF`) before/after diff scans on the **KTC M27P6S (`EUR-1.0.1`)**:

- **OSD-Only Settings (not exposed over DDC/CI in firmware):**
  - **AI Crosshair** (requires static Crosshair On; works in both SDR and HDR)
  - **Halo Control** (`0–100` under Local Dimming)
  - **USB Sleep Power**, **Smart Uniformity**, **Input Auto-Switch**, **OSD Rotation (`0°/90°/270°`)**, **OSD Joystick Lock (`0xCA`)**, and **Hot Key (Left / Right / Down)**
  - **Other OSD Languages** (`한국인`, `日本語`, `German`, `Français`, `Italian`, `Español`, `العربية`, `Türkçe`) — shown grayed out in GUI as read-only (`OSD Only`).
- **Input Switching (`0x60`) Crashes Firmware:** Writing to `0x60` causes a brief screen artifact, solid gray screen, and scaler reboot on M27P6S. Kept read-only in GUI for safety.
- **Unimplemented / Unused Readable Registers (37 total):** Includes standard MCCS telemetry/legacy VGA codes, `0xDD` (`OTA_UPGRADE` — do not write), `0xE3` (`NIGHT_VISION / OVER_CLOCK` — undocumented on M27P6S, intentionally omitted), `0x8A` (global saturation), and `0x6C/0x6E/0x70` (RGB Black Level).
- **Never Remove I2C Pacing:** The `20–45ms` delays in `DdcciHelper.cs` and `Program.cs` are mandatory — unthrottled DDC/CI calls will starve the scaler MCU and cause dropped reads or zeroed settings.

---

## Project Structure

- `KtcMonitorControl/` — WPF GUI application (`.NET 6.0-windows`, dark theme, in-process DDC/CI):
  - `DdcciHelper.cs` — Win32 `dxva2.dll` / `user32.dll` P/Invoke wrapper, strict KTC EDID discovery, cross-process mutex, selective VCP polling, and scaler telemetry.
  - `MainWindow.xaml` / `MainWindow.xaml.cs` — Dark UI matching physical OSD hierarchy, auto-discovered Favorites, Custom Presets engine/editor, debounced sliders with custom saved pills, and Dual-Mode recovery.
  - `AppSettings.cs` — JSON persistence (`settings.json`) for app behavior, favorites, presets, and custom slider pills.
  - `App.xaml.cs` — Global unhandled exception logger (`gui.log` / `crash.log`).
- `KtcQuickControl/` — Standalone console CLI (`.NET 6.0`):
  - `Program.cs` — CLI argument parser, shared cross-process I2C mutex, strict KTC discovery, text & `--json` status output.
- `KtcControl-App/` — Published release binaries (`KtcMonitorControl.exe`, `ktc.exe`, `KtcQuickControl.exe`).
- `build_and_publish.ps1` — Automated build, publish, and `ktc.exe` sync script.
- `AGENT_DOCUMENTATION.md` — Technical notes and bug history for maintainers / AI agents.
