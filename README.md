# KTC M27P6S Control Center

A lightweight, native **.NET 6.0 (WPF + CLI)** hardware control utility for the **KTC M27P6S** (and probably sibling KTC / `SKG` Mini-LED monitors) over **DDC/CI** (DisplayPort / HDMI cable), plus safe vendor raw I2C for **Native FHD 320Hz `2×2` Integer Scaling**.

Built as a fast replacement for the official Electron-based KTC app, mirroring the physical monitor OSD **1:1** (`Display → Color → Gaming Setup → Advanced Settings → Input → System Set`).

> <sub>**Author's Note:** Developed with AI (Google Antigravity) via reverse-engineering KTC's VCP definitions and **`FW:EUR-1.0.2` (`MERGE.bin`)**, plus live probing on a **KTC M27P6S** running **`EUR-1.0.1`** (`SKG27AE`). **`EUR-1.0.2`-only controls are auto-probed and safely disabled (marked `Untested`) on `EUR-1.0.1`.** Not tested on other machines or monitor revisions beyond the author's setup.</sub>

![KTC M27P6S Control Center — Favorites & Quick Presets](docs/images/preview_favorites.png)

<details>
<summary>More Screenshots (All Settings, Appearance & Favorites Selection)</summary>

**All Settings (Display & Color):**
![All Settings](docs/images/preview_all_settings.png)

**App Settings (Themes, Borders & Loading Behavior):**
![App Settings — Appearance](docs/images/preview_app_settings.png)

**App Settings (Startup Category & Auto-Discovered Favorites Selection):**
![App Settings — Favorites Selection](docs/images/preview_app_settings_favorites.png)

</details>

<details>
<summary>Native FHD 320Hz 2×2 Integer Scaling — 4K Reference vs FHD 320Hz Subpixel Macro</summary>

| Native 4K Reference (`2×2` blocks, Middle) | FHD 320Hz `2×2` Integer Scaling (`SC0 + SC1 = 0x00`, Middle) |
|---|---|
| ![Native 4K Reference 2x2](docs/images/fhd_integer_4k_ref_middle2.jpg) | ![FHD 320Hz 2x2 Integer Scaling](docs/images/fhd_integer_1080p_scaling_middle2.jpg) |

Test pattern: [tanalin.com/_x/dual-mode-monitor-test/](https://tanalin.com/_x/dual-mode-monitor-test/) · Full guide: [`docs/DUALMODE_INTEGER_SCALING_GUIDE.md`](docs/DUALMODE_INTEGER_SCALING_GUIDE.md)

</details>

---

## Contents

1. [What's Where (Repository & Release Map)](#whats-where-repository--release-map)
2. [Features](#features)
3. [Quick Start (Precompiled Release)](#quick-start-precompiled-release)
4. [Build from Source](#build-from-source)
5. [CLI Reference (`ktc.exe`)](#cli-reference-ktcexe)
6. [Configuration (`settings.json`)](#configuration-settingsjson)
7. [DDC/CI (VCP) Reference](#ddcci-vcp-reference)
8. [Safety & Hard-Block List](#safety--hard-block-list)

---

## What's Where (Repository & Release Map)

### Release Archive (`KTC-M27P6S-Control-Center-win-x64.zip`)
Contains only what you need to run the app (no research docs or build clutter):
| File | Purpose |
|---|---|
| `KtcMonitorControl.exe` | WPF GUI application (`.NET 6.0-windows`, single-file, framework-dependent) |
| `ktc.exe` | Standalone CLI tool (compiled from `KtcQuickControl`) |
| `LICENSE` | MIT License |

### Repository Layout
| Path | Description |
|---|---|
| `KtcMonitorControl/` | **WPF GUI source** (`.NET 6.0-windows`) |
| ├─ `MainWindow.xaml` / `.xaml.cs` | OSD-mirrored UI, adaptive themes, custom chrome, Favorites, Presets, Dual-Mode recovery |
| ├─ `DdcciHelper.cs` | In-process Win32 `dxva2.dll` / `DisplayConfig`, strict KTC binding (`0xBD` + `0xEF`), `EUR-1.0.2` probes |
| ├─ `HspScalingService.cs` | Multi-GPU raw I2C (`NVAPI` / `ADL2` / `IGCL`) for volatile `SC_BK23_16` FHD 320Hz `2×2` integer scaling |
| ├─ `AppSettings.cs`, `App.xaml*`, `app.ico` | Persistent `settings.json` models, exception logging, geometric monitor icon |
| `KtcQuickControl/` | **CLI source** (`.NET 6.0`, links `../KtcMonitorControl/HspScalingService.cs`) |
| ├─ `Program.cs` | CLI parser, shared cross-process mutex (`Local\KtcMonitorDdcciMutex`), text & `--json` output |
| `build_and_publish.ps1` | Automated Release single-file build & publish (`KtcMonitorControl.exe` + `ktc.exe` into `KtcControl-App/`) |
| `ktc_hsp_integer.ps1` | Standalone PowerShell reference script for FHD 320Hz `2×2` integer scaling |
| `tools/` | Test pattern for checking FHD 320Hz `2×2` scaling (`test_1080p_integer.png`, `show_1080p_test.ps1`) |
| **`docs/`** | **Technical documentation & guides** |
| ├─ [`docs/DUALMODE_INTEGER_SCALING_GUIDE.md`](docs/DUALMODE_INTEGER_SCALING_GUIDE.md) | FHD 320Hz `2×2` integer scaling guide, before/after macro photos, `3840×1080` timings, IPS retention note |
| ├─ [`docs/FIRMWARE_RE_EUR_1.0.2.md`](docs/FIRMWARE_RE_EUR_1.0.2.md) | Complete `MERGE.bin` (`FW:EUR-1.0.2`) reverse-engineering reference (106 VCPs, `zycolor`, `0x7B`, `0xCC`, EDIDs, GPIO/SAR) |
| ├─ `docs/images/` | UI screenshots (`preview_*.png`) & subpixel macro photos (`fhd_integer_4k_ref_middle2.jpg`, `fhd_integer_1080p_scaling_middle2.jpg`) |
| ├─ [`docs/history/`](docs/history/) | Cumulative archive of earlier research snapshots & superseded specs (with errata banners) |
| [`AGENT_DOCUMENTATION.md`](AGENT_DOCUMENTATION.md) | Maintainer & AI agent knowledge base, architecture, solved hardware bugs, and history table |
| `LICENSE` / `.gitignore` | MIT License & Git exclusions |

> **Where to look first:**  
> - Just using the app? → Download the Release ZIP and follow [Quick Start](#quick-start-precompiled-release).  
> - Want sharp `1920×1080 @ 320Hz` pixel scaling? → Toggle it inside the GUI / `ktc.exe --fhd-integer on`, or read [`docs/DUALMODE_INTEGER_SCALING_GUIDE.md`](docs/DUALMODE_INTEGER_SCALING_GUIDE.md).  
> - Developing or automating? → Read [`AGENT_DOCUMENTATION.md`](AGENT_DOCUMENTATION.md) and [`docs/FIRMWARE_RE_EUR_1.0.2.md`](docs/FIRMWARE_RE_EUR_1.0.2.md).

---

## Features

- **Native In-Process DDC/CI (~40–60ms per click):** Persistent `PHYSICAL_MONITOR` handle via `dxva2.dll` with safe `20–45ms` I2C pacing and a cross-process mutex (`Local\KtcMonitorDdcciMutex`) shared with `ktc.exe`.
- **Native FHD 320Hz Crisp `2×2` Integer Scaling (Multi-GPU Raw I2C):** Switches volatile `SC0` + `SC1` HSP filter registers (`0x00142316` & `0x00152316`: `0x03 → 0x00`) across both split-screen scaler pipes to eliminate stock horizontal bilinear blur across the entire screen — 0 ms added lag, full 320Hz, resets on mode switch or power cycle. Supports **NVIDIA NVAPI**, **AMD ADL2** (Ryzen iGPU & Radeon dGPU), and **Intel IGCL** (in-process if GUI runs as Admin; otherwise on-demand hidden `ktc.exe` UAC helper), strictly locked to EDID **`SKG27AE`**. Includes optional **Auto-apply on 320Hz** (`DisplaySettingsChanged` + `Resume`).
- **Adaptive Dark/Light Theme Engine & Custom Chrome:** Neutral, Tinted-by-Accent (`0–100%`), or Custom surfaces; inline HSL picker; Saved Themes; independent card/control/divider toggles; seamless split-color `WindowChrome` title bar (toggleable to native Windows 11 chrome); `Window border` toggle; geometric `app.ico`; and tablet-safe ComboBox popup alignment (`PopupPlacementHelper` for Wacom/HUION `MenuDropAlignment`).
- **EUR-1.0.2 Auto-Probing & Safe Gating:** Single-attempt probes for `VCP 0xF0` (USB Sleep Power) and `VCP 0xF8` (AI Crosshair). On `EUR-1.0.1`, all `EUR-1.0.2`-only controls (`0xF0`, `0xF8`, `0xD1=9`, `0xE5=2`, `0xDA` write) remain greyed-out/disabled with explicit `Untested` labels.
- **1-Shot Color Calibration Resets:** Firmware 1-shot opcodes (`0x0A` User RGB, `0xEC` 6-Axis Hue, `0xCE` 6-Axis Saturation) with automatic per-channel fallback.
- **Fast Lazy Loading & Auto-Discovered Favorites (~0.6s startup):** Queries visible controls on demand; other categories load on first visit and stay cached.
- **Dynamic Custom Presets (`Presets`):** Add any of **all 51 writable monitor settings** (ordered 1:1 with the OSD — including **Crisp 2×2 Integer Scaling (FHD 320Hz)**, `Black Equalize`, `Gamma`, `User RGB`, `6-Axis Hue/Sat`, `Crosshair`, `RGB Light`, `Audio`, and `OSD` settings) via `+ Add Setting` or **Capture Current State**, with automatic Dual-Mode DP PHY re-negotiation, hardware-safe apply order, verification/retries, and backward-compatible migration of older `settings.json` presets.
- **Multi-Monitor Selector & Strict KTC-Only Binding:** Real EDID friendly names (`M27P6S`, `M27P6`, etc.) persisted via `SelectedMonitorId`. Pass 1 matches `SKG27AE` / `MONITOR\SKG` / `MONITOR\KTC`; Pass 2 requires **both** `VCP 0xBD == 100` **and** `VCP 0xEF` (`max == 0x55CC`). Non-KTC displays show as *Unsupported* and are never probed in Pass 1.
- **Live Scaler Telemetry, Factory Calibration Inspector (`VCP 0x81`), Custom Slider Pills & Loading Lock:** Hardware resolution & exact refresh (`3840×2160 @ 160.34Hz`), Usage Time (`0xC0`), H-Freq (`0xAC`), Power Control (`Standby / Off`), on-demand read-only **`zycolor V5.0.1` (`VCP 0x81`)** factory WB RGB gain / LUT / 6-axis luminance telemetry via raw GPU I2C, saved slider quick-value pills, and toggleable control locking while reading.

---

## Quick Start (Precompiled Release)

**Prerequisites:**
1. Windows 10/11 x64.
2. **.NET 6.0 Desktop Runtime**.
3. **DDC/CI = On** in the monitor's physical OSD.

**Steps:**
1. Extract `KTC-M27P6S-Control-Center-win-x64.zip` to any folder.
2. Run **`KtcMonitorControl.exe`** (or `.\ktc.exe --gui`) for the GUI.
3. Optional: use **`ktc.exe`** from PowerShell, batch scripts, AutoHotkey, or StreamDeck (see [CLI Reference](#cli-reference-ktcexe)).
4. *(Intel GPU only, for FHD 320Hz Integer Scaling & `VCP 0x81` Calibration Info):*
   - Running **`KtcMonitorControl.exe` normally (non-elevated):** prompts UAC on demand by launching a hidden `ktc.exe` helper (`--fhd-integer on|off` or `--calibration-info --json`), keeping the GUI non-elevated.
   - Running **`KtcMonitorControl.exe` as Administrator:** executes directly in-process via Intel IGCL — `ktc.exe` is **not** spawned.

---

## Build from Source

**Prerequisites:** **.NET 6.0 SDK** (`win-x64`).

```powershell
powershell -ExecutionPolicy Bypass -File .\build_and_publish.ps1
```

The script stops running instances and publishes both **`ktc.exe`** (`KtcQuickControl`, `AssemblyName=ktc`) and **`KtcMonitorControl.exe`** as single-file framework-dependent executables (`Release`, `win-x64`) directly into `KtcControl-App/`.

*(For the standalone PowerShell FHD integer scaling reference without the GUI, run `powershell -ExecutionPolicy Bypass -File .\ktc_hsp_integer.ps1 -Mode status|on|off` — see [`docs/DUALMODE_INTEGER_SCALING_GUIDE.md`](docs/DUALMODE_INTEGER_SCALING_GUIDE.md).)*

---

## CLI Reference (`ktc.exe`)

```powershell
# Multi-monitor discovery & targeting
.\ktc.exe --list
.\ktc.exe --list --json
.\ktc.exe -m M27P6S -s
.\ktc.exe -m 1 -b 50

# Status (human-readable or JSON)
.\ktc.exe -s
.\ktc.exe -s --json

# Dual-Mode (4k=0, fhd=1, 24.5=2 [EUR-1.0.2 untested], toggle)
.\ktc.exe -dm fhd
.\ktc.exe -dm 4k

# Native FHD 320Hz 2x2 Integer Scaling (NVIDIA NVAPI / AMD ADL2 / Intel IGCL)
.\ktc.exe --fhd-integer status
.\ktc.exe --fhd-integer on
.\ktc.exe --fhd-integer off

# On-demand Read-Only Factory Calibration & LUT Telemetry (zycolor V5.0.1, VCP 0x81)
.\ktc.exe --calibration-info
.\ktc.exe --calibration-info --json

# Gaming & image settings
.\ktc.exe -b 75 -od adv --dac dac+ --lag on
.\ktc.exe --hdr game -ld high
.\ktc.exe --rgb cyan                              # mode9|9 = Rainbow (EUR-1.0.2, untested)
.\ktc.exe --timer 30 --crosshair 2 --fps on       # timer: off|15|30|45|60|90|00:00; aicrosshair: off|1|2 (1.0.2)

# Color, Professional Spaces & 1-Shot Calibration Resets
.\ktc.exe --prof native --gamma 2.2 --colortemp preset --lowblue 25
.\ktc.exe --reset-rgb
.\ktc.exe --reset-hue
.\ktc.exe --reset-sat
.\ktc.exe --reset-color-all

# Advanced (DCR 0xF3, USB Sleep Power 0xF0 [EUR-1.0.2 untested])
.\ktc.exe --dcr off
.\ktc.exe --usbsleep 1

# Launch GUI
.\ktc.exe --gui
```

> **Note:** `--input` SET is intentionally disabled (known M27P6S `VCP 0x60` firmware bug; input source is read-only in `-s`).

---

## Configuration (`settings.json`)

Created automatically alongside `KtcMonitorControl.exe`:

```json
{
  "DefaultTab": "favorites",
  "LockControlsWhileLoading": true,
  "LazyLoadCategories": true,
  "ShowPresetsInFavorites": true,
  "HideWindowsModeInHeader": false,
  "EnableDiagnosticLogging": false,
  "AutoApplyFhdIntegerScaling": false,
  "RememberWindowSize": true,
  "WindowWidth": null,
  "WindowHeight": null,
  "SelectedMonitorId": null,
  "AccentColor": "#5B9CF6",
  "ThemeMode": "dark",
  "SurfaceMode": "neutral",
  "SurfaceTintStrength": 35,
  "CustomBackgroundColor": "#141415",
  "ShowCardBorders": true,
  "ShowControlBorders": true,
  "ShowSectionDividers": true,
  "ShowSidebarDivider": false,
  "UseSeamlessTitleBar": true,
  "ShowWindowBorder": false,
  "ShowSidebarIcon": true,
  "FavoriteIds": ["brightness", "dualmode", "dac", "overdrive", "localdimming"],
  "SavedThemes": [],
  "Presets": [],
  "CustomSliderValues": {
    "brightness": [15, 35, 60]
  }
}
```

Diagnostic logging (`gui.log`, auto-rotated to `gui.log.old` at 256 KB) is **disabled by default** and can be toggled in **App Settings**.

---

## DDC/CI (VCP) Reference

> **Technical Deep Dive:** [`docs/FIRMWARE_RE_EUR_1.0.2.md`](docs/FIRMWARE_RE_EUR_1.0.2.md) documents all **106 VCP codes** in `AlignControl()` plus hidden protocols (`zycolor 0x81/0x82`, `0x7B`, `0xCC/0xF0/0xF1`).  
> Labels below reflect live-verified behavior in the GUI; minor differences vs static RE text are noted in parentheses.

### Display
| Feature | VCP (Hex) | Dec | Values / Range | Notes |
|---|---:|---:|---|---|
| **Brightness** | `0x10` | 16 | `0 – 100` | Standard VCP luminance |
| **Contrast** | `0x12` | 18 | `0 – 100` | Standard VCP contrast |
| **Black Equalize** | `0x2E` | 46 | `0 – 100` (step 5) | Shadow detail booster (FW quirk: `max` reports `10`) |
| **Sharpness** | `0x87` | 135 | `0 – 10` | Displayed ×10 (`0% – 100%`) |
| **Preset Mode** | `0xDC` | 220 | `1`=Standard, `2`=Movie, `3`=Reader, `4`=RTS, `5`=FPS 1, `6`=FPS 2, `7`=Player 1, `8`=Player 2, `9`=Player 3 | Verified in GUI *(static RE notes `max=11`, `6..8`=Player 1–3)* |
| **Aspect Ratio** | `0xDB` | 219 | `0`=Full, `1`=16:9, `2`=4:3 (RE notes internal `3`=24.5", `4`=Native) | Hardware scaling |
| **Professional Modes** | `0xF1` | 241 | `0`=Native, `1`=sRGB, `2`=DCI-P3, `3`=Adobe RGB, `4`=BT.2020 | Non-Native locks Gamma, Hue, Saturation & Low Blue Light |

### Color
| Feature | VCP (Hex) | Dec | Values / Range | Notes |
|---|---:|---:|---|---|
| **Color Temperature** | `0x14` | 20 | `5`=Preset, `1`=Normal, `2`=Warm, `3`=Cool, `4`=User | Verified in GUI (`0` is invalid on `EUR-1.0.1`/`1.0.2`; static RE text swaps `1`/`2`) |
| **User RGB** | `0x16` / `0x18` / `0x1A` | 22 / 24 / 26 | `0 – 100` (R / G / B) | Active when Color Temp = `User` (`4`) |
| **Reset User RGB (1-Shot)** | `0x0A` | 10 | Write `1` | Resets R/G/B to `50` in 1 write (app falls back to 3 writes) |
| **Gamma** | `0x72` | 114 | `0`=Off, `1`=1.8, `2`=2.0, `3`=2.2, `4`=2.4 | Native mode only |
| **6-Axis Hue** | `0x9B – 0xA0` | 155 – 160 | `0 – 100` (R, Y, G, C, B, M) | Native mode only |
| **Reset 6-Axis Hue (1-Shot)** | `0xEC` | 236 | Write `1` | Resets all 6 Hue channels to `50` (app falls back to 6 writes) |
| **6-Axis Saturation** | `0x59 – 0x5E` | 89 – 94 | `0 – 100` (R, Y, G, C, B, M) | Native mode only |
| **Reset 6-Axis Sat (1-Shot)** | `0xCE` | 206 | Write `1` | Resets all 6 Saturation channels to `50` (app falls back to 6 writes) |
| **6-Axis Luminance** | *(zycolor only)* | — | `+0x02E9..+0x02EE` | **Not** in standard VCP (`0x81`/`0x82` only) |
| **Low Blue Light** | `0xFB` | 251 | `0`, `25`, `50`, `75`, `100` | Discrete 25% steps; Native mode only |
| **Color Range** | `0xF2` | 242 | `0`=Auto, `1`=Full Range, `2`=Limited Range | RGB quantization range |

### Gaming Setup
| Feature | VCP (Hex) | Dec | Values / Range | Notes |
|---|---:|---:|---|---|
| **Adaptive-Sync** | `0xCF` | 207 | `0`=Off, `1`=On | FreeSync / G-Sync (`0xED` is a read-only mirror) |
| **Overdrive** | `0xE0` | 224 | `0`=Off, `1`=Standard, `2`=Advanced, `3`=Ultra Fast, `4`=Dynamic Overdrive | Separate 4K / 320Hz LUTs & strength tables in FW |
| **Game Timer** | `0xAF` | 175 | `0`=Off, `1`=15:00, `2`=30:00, `3`=45:00, `4`=60:00, `5`=90:00 *(CLI also maps `6`=00:00)* | Verified in GUI (per-preset mirror in Player 1–3 `+0x0212`) |
| **Crosshair** | `0xD8` | 216 | `0`=Off, `1/2`=Red, `3/4`=Yellow, `5/6`=Cyan, `7/8`=Green, `9/10`=Purple (Dot / Cross) | Verified in GUI; setting `0` auto-clears `0xF8` *(static RE probe reported `max=8`)* |
| **AI Crosshair** | `0xF8` | 248 | `0`=Off, `1`=Mode 1, `2`=Mode 2 | **NEW in `EUR-1.0.2` (untested)**; OSD-only on `1.0.1` (dual 11-bit RGB HW sampler) |
| **FPS Counter** | `0xE4` | 228 | `0`=Off, `1`=On | Hardware refresh overlay |
| **Low Input Lag** | `0xE2` | 226 | `0`=Off, `1`=On | Frame-Buffer-Less (`FBL`) bypass |
| **Dynamic Clarity (DAC)** | `0xE1` | 225 | `0`=Off, `1`=DAC+, `2`=DAC Pro | Backlight strobing (MPRT); incompatible with FreeSync/HDR |

### Advanced Settings
| Feature | VCP (Hex) | Dec | Values / Range | Notes |
|---|---:|---:|---|---|
| **HDR** | `0xE9` | 233 | `0`=Off, `1`=Display HDR, `2`=HDR Game, `3`=HDR Cinema, `4`=HDR 600 | Verified in GUI (`0xDD` is USB OTA Upgrade — **do not write**; static RE reports `max=5`) |
| **RGB Light** | `0xD1` | 209 | `0`=Off, `1`=Breathing, `2..8`=Colors, `9`=Rainbow (`EUR-1.0.2`, untested) | `0xE3` is an unrelated timing/port flag (`0..1`) |
| **Local Dimming** | `0xF4` | 244 | `0`=Off, `1`=Auto, `4`=Low, `2`=Standard, `3`=High | FW swaps `2 ↔ 4` internally (`0x00492A0F`) |
| **KVM** | `0xD9` | 217 | `0`=Off, `1`=Auto, `2`=USB UP, `3`=Type-C USB 2.0 | Upstream USB switch |
| **Dual-Mode** | `0xE5` | 229 | `0`=4K @ 160Hz, `1`=FHD @ 320Hz, `2`=Hidden 24.5" `3520×1960` Crop (`EUR-1.0.2`, untested) | `2` black-screens on `EUR-1.0.1` (recoverable via `ktc.exe -dm 4k`); disabled unless `EUR-1.0.2` detected |
| **DSC** | `0xDA` | 218 | `0`=Off, `1`=On (RO on `1.0.1`; writable on `EUR-1.0.2`, untested) | `1.0.2` (`0x00491FF7`) updates DPCD/EEPROM + HPD; gated behind confirmation & recovery |
| **DCR *(Hidden)*** | `0xF3` | 243 | `0`=Off, `1`=On | Dynamic Contrast Ratio (`+0x00D1`); dims backlight below 0% & locks Brightness |
| **USB Sleep Power** | `0xF0` | 240 | `0`=Off, `1`=Mode 1, `2`=Mode 2 | **NEW in `EUR-1.0.2` (untested)**; OSD-only on `1.0.1` (gates standby USB GPIO `0x0420/0x0422` bit 7) |
| **Device ID / KTC Sig** | `0xBD` / `0xEF` | 189 / 239 | RO: `100` (`max=0xF82F`) / `cur=0, max=0x55CC` | Used together in strict Pass-2 KTC detection |
| **DDC/CI Status** | `0xDF` | 223 | RO (`0x0202` = MCCS 2.2) | Live `1.0.1` returned `FAIL 0xC0262589` |

### Input, System Set & Telemetry
| Feature | VCP (Hex) | Dec | Values / Range | Notes |
|---|---:|---:|---|---|
| **Input** | `0x60` | 96 | **Read-only:** `15`=DP (`0x0F`), `16`=Type-C (`0x10`), `17`=HDMI 1 (`0x11`), `18`=HDMI 2 (`0x12`) | **No `0` (`Auto`) or `27` (`0x1B`) exist.** SET (`0x00490C27`) has 3 static FW bugs — strictly disabled in GUI & CLI |
| **OSD Language (Read / Write / Std)** | `0xCB` / `0x68` / `0xCC` | 203 / 104 / 204 | `0xCB` R: `1..14`; `0x68` W: `1`=ZH, `2`=EN, `13`=PT; `0xCC` R (`1.0.2`): `max=6, cur=6` | Other languages are OSD-only |
| **OSD Control / Lock** | `0xCA` | 202 | RO stub (`EUR-1.0.2`: `max=2, cur=1`) | SET is a no-op stub |
| **OSD H / V Position** | `0x90` / `0xAD` | 144 / 173 | `0 – 100` | OSD placement |
| **OSD Timeout** | `0x3F` | 63 | `15`, `30`, `45`, `60` s *(FW allows `5 – 60` s)* | Seconds before OSD hides |
| **OSD Transparency** | `0xA7` | 167 | `0`=0%, `1`=20%, `2`=40%, `3`=60%, `4`=80%, `5`=100% | Background opacity |
| **OSD Style** | `0xBE` | 190 | `0`=Glow orange, `1`=Crystal blue, `2`=Begonia Red, `3`=Cypress green | Verified in GUI (`OSD Rotation` is OSD-only; static RE reports `max=4`) |
| **LED Indicator** | `0xEA` | 234 | `0`=Off, `1`=On | Front power LED |
| **Audio Mute / Volume** | `0x8D` / `0x63` | 141 / 99 | Mute `0/1`, Volume `0 – 100` | 3.5mm audio output (`0x62` is standard MCCS alias) |
| **Power Control** | `0xD6` | 214 | `1`=On, `4`=Standby (DPMS), `5`=Power Off | Handled directly by PM51 during sleep |
| **Resets** | `0x05` / `0x08` / `0x04` | 5 / 8 / 4 | Write `1` | `0x05`=Brightness/Contrast, `0x08`=Color, `0x04`=Factory Reset *(untested; GET failed on `1.0.1`)* |
| **Telemetry (RO)** | `0xC0`, `0x22`, `0x32`, `0xAE`, `0xAC` | 192, 34, 50, 174, 172 | Hours, Width, Height, V-Freq×100, H-Freq | Live hardware scaler metrics |

---

## Safety & Hard-Block List

The app **never** transmits:
- **`VCP 0xDD` SET** — USB OTA firmware flash trigger.
- **`VCP 0x82` SET** — `zycolor V5.0.1` calibration/LUT/EEPROM overwrite.
- **`VCP 0x7B` SET** — KTC Factory tunnel (Factory Mode, Panel Time zeroing, SN/Burn-In writes).
- **`VCP 0xDE` SET** — Internal pipeline/port reset.
- **`VCP 0x60` SET** — Defective input switcher (`0x00490C27`) that crashes/hangs the scaler.
- **Arbitrary `DDC_CMD 0xCC` writes** — Only whitelisted volatile `SC0` (`0x00142316`) and `SC1` (`0x00152316`) HSP filter registers (`0x00` / `0x03`) inside `HspScalingService.cs` are allowed after strict `SKG27AE` EDID and `SC0`/`SC1` `HSP`/`VSP` ratio verification.

Confirmed **OSD-Only** features (zero VCP handlers in `EUR-1.0.2`): **OSD Rotation (`+0x02CB`)**, **Halo Control**, **Smart Uniformity**, **Joystick Hotkeys (`+0x02A3..+0x02A5`)**, **Backlight Temperature (`BlakLightTemp`)**, and **SAR Voltage Rails**.
