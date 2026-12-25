# KTC M27P6S Monitor Control Project — Complete Agent Documentation

> **Target Audience:** Future AI Agents, Developers, and Maintainers.  
> **Document Purpose:** Complete knowledge base of all reverse engineering, hardware architecture, DDC/CI VCP registers, software design, known quirks, and bug fixes for the **KTC M27P6S** monitor control software.

---

## 1. Project Background & Motivation

The **KTC M27P6S** is a high-end Mini-LED Fast-IPS gaming monitor featuring:
- **Dual-Mode scaler**: 4K (3840×2160) @ 160Hz ↔ FHD (1920×1080) @ 320Hz.
- **Full-Array Local Dimming** (Mini-LED zones).
- **Dynamic Clarity (DAC / MPRT)** backlight strobing.
- **KVM Switch**, USB Type-C 90W PD, RGB bias lighting, and hardware gaming overlays.

### Problem with the Official KTC Software
The official Windows application (`KTC-Monitor Control Center`) had major flaws:
1. **Completely missing core features**: No Dual-Mode switching, no DAC (strobe backlight) controls, no Local Dimming controls.
2. **Translation & mapping errors**: Overdrive modes and Local Dimming modes had inverted or wrong labels.
3. **Bloated & Unreliable**: Built on an obsolete Electron wrapper that frequently crashed, failed to detect the monitor, or froze the display scaler via unthrottled I2C calls.

### Project Goals
Build a lightweight, rock-solid, native C#/.NET 6.0 solution:
1. **`ktc.exe` (`KtcQuickControl`)**: High-performance console CLI with complete hardware control and JSON output (`-s --json`).
2. **`KtcMonitorControl.exe` (`KtcMonitorControl`)**: Sleek dark-mode WPF GUI matching the physical monitor OSD 1:1 in layout, naming, and hierarchy.

---

## 2. Architecture & Tech Stack

```
KTC-M27P6S-Control-Center/
├── KtcControl-App/                   # Published standalone binaries folder (gitignored)
│   ├── ktc.exe                       # CLI binary (.NET 6.0 win-x64 single-file, AssemblyName=ktc)
│   ├── KtcMonitorControl.exe         # WPF GUI binary (.NET 6.0-windows win-x64 single-file)
│   ├── settings.json                 # User settings, themes, presets, window size (gitignored)
│   └── gui.log                       # Opt-in diagnostic log (rotates to gui.log.old at 256 KB)
├── KtcQuickControl/                  # CLI Source Code
│   ├── Program.cs                    # CLI parsing, DDC/CI Win32 P/Invoke, JSON formatter
│   └── KtcQuickControl.csproj        # AssemblyName=ktc; links ../KtcMonitorControl/HspScalingService.cs
├── KtcMonitorControl/                # GUI Source Code
│   ├── MainWindow.xaml               # Adaptive Dark/Light WPF UI, Seamless WindowChrome, OSD Hierarchy
│   ├── MainWindow.xaml.cs            # In-process DDC/CI, theme engine, presets, auto-apply FHD integer
│   ├── DdcciHelper.cs                # In-process DDC/CI engine, DisplayConfig EDID naming, EUR-1.0.2 probes
│   ├── HspScalingService.cs          # Multi-GPU raw I2C (NVAPI/ADL2/IGCL) for FHD 320Hz 2x2 Integer Scaling
│   ├── AppSettings.cs                # Persistent settings, SavedTheme, dynamic UserPreset + 51-setting PresetSettingCatalog
│   ├── app.ico                       # Minimal geometric monitor icon (16/32/48/256px)
│   ├── App.xaml / App.xaml.cs        # Unhandled exception capture & logging
│   └── KtcMonitorControl.csproj
├── docs/                             # Technical docs & cumulative history
│   ├── DUALMODE_INTEGER_SCALING_GUIDE.md
│   ├── FIRMWARE_RE_EUR_1.0.2.md
│   ├── images/                       # UI screenshots (preview_*.png) & subpixel macro photos (4K ref vs FHD 320Hz SC0+SC1)
│   └── history/                      # Preserved earlier research snapshots & screenshots_v1.1/
├── tools/                            # Visual test helper (show_1080p_test.ps1, test_1080p_integer.png)
├── ktc_hsp_integer.ps1               # Standalone PowerShell reference script for FHD 320Hz integer scaling
└── build_and_publish.ps1             # Automated single-file Release build & publish script
```

### Communication Architecture
Both `KtcMonitorControl.exe` (GUI) and `ktc.exe` (CLI) talk to DDC/CI directly via Win32 `dxva2.dll` (standard VCP) and GPU vendor raw I2C (`HspScalingService.cs` for `0xCC` RIU access), coordinating all bus access via a single shared named system mutex (`Local\KtcMonitorDdcciMutex`):
- **In-Process GUI DDC/CI (`DdcciHelper.cs`)**: The GUI keeps a persistent `PHYSICAL_MONITOR` handle (with automatic stale-handle invalidation/re-acquisition) behind a serialized `SemaphoreSlim`, eliminating process-spawn and monitor-enumeration overhead (~40–60ms per control click instead of ~650ms).
- **Multi-Monitor Selection & Strict KTC Binding**: Enumerates all active displays using `DisplayConfig` real EDID friendly names (`M27P6S`, `M27P6`, etc.) and persists `SelectedMonitorId`. Compatible displays match `SKG27AE` / `MONITOR\SKG` / `MONITOR\KTC` (Pass 1), with a strict Pass-2 fallback requiring BOTH `VCP 0xBD == 100` AND `VCP 0xEF` (`max == 0x55CC`). Non-KTC displays are shown as `[Unsupported]` and never probed unless Pass 2 is needed.
- **EUR-1.0.2 Auto-Probing (`EUR-1.0.1` Backward Compatibility)**: Optional `EUR-1.0.2` VCPs (`0xF0` USB Sleep, `0xF8` AI Crosshair) are probed once via single-attempt `GetVcp(..., attempts: 1)` without incrementing `consecutiveFailures`. On `EUR-1.0.1` (or other monitors), all `EUR-1.0.2` controls (`0xF0`, `0xF8`, `0xD1=9`, `0xE5=2`, `0xDA` write) remain visible but greyed-out/disabled with explicit `Untested` badges/labels.
- **Multi-GPU Raw I2C (`HspScalingService.cs`)**: Implements `IRawDdcTransport` across **NVIDIA NVAPI** (`nvapi64.dll`), **AMD ADL2** (`atiadlxx.dll`, split `ADL2_Display_DDCBlockAccess_Get`), and **Intel IGCL** (`ControlLib.dll`, `ctlI2CAccess` with I2C EDID fallback). Probes ALL installed vendors until one binds EDID **`SKG27AE`** (supports hybrid dGPU+iGPU setups). Enforces a 60 ms post-command guard before releasing `Local\KtcMonitorDdcciMutex`. On Intel IGCL, `SetIntegerScaling(...)` always runs in-process first: when `KtcMonitorControl.exe` is already elevated, writes succeed directly and `ktc.exe` is **not** spawned. Only when non-elevated (driver returns `0x40000006` / `AdminRequired`) does the GUI elevate on-demand via a hidden `ktc.exe --fhd-integer on|off` helper (`Verb = "runas"`, fallback `KtcQuickControl.exe`) without restarting the GUI. Auto-apply additionally checks `1920×1080` before prompting UAC.
- **Debounced `WM_DISPLAYCHANGE` & Dual-Mode Readiness Probing**: `WM_DISPLAYCHANGE` (`0x007E`) events are debounced (1200ms) and suppressed during Dual-Mode / DSC switches. Auto-apply for FHD 320Hz 2×2 Integer Scaling hooks `SystemEvents.DisplaySettingsChanged` and `SystemEvents.PowerModeChanged` (`Resume`) with 1500–1800ms debounce.
- **Adaptive Theme Engine & Custom Chrome**: Supports Dark/Light themes, Neutral / Tinted-by-Accent (0–100% strength) / Custom background surfaces, inline mouse HSL color picker, Saved Themes, independent border/divider toggles without surface brightness shift, seamless split-color `WindowChrome` title bar (toggleable back to standard Windows 11 title bar), `Window border` toggle (`DWMWA_BORDER_COLOR`), and `PopupPlacementHelper` (`Placement="Custom"`) to keep ComboBox dropdowns left-aligned even when Windows tablet `MenuDropAlignment = true` is active.

---

## 3. Reverse-Engineered DDC/CI (VCP) Register Specification

> **Authoritative Source:** [`docs/FIRMWARE_RE_EUR_1.0.2.md`](docs/FIRMWARE_RE_EUR_1.0.2.md) (static reverse engineering of `MERGE.bin` `FW:EUR-1.0.2`, `AlignControl()` implementing **106 VCP codes** + 3 hidden protocols: `zycolor 0x81/0x82`, `0x7B` factory tunnel, and top-level `0xCC/0xF0/0xF1`, plus read-only live probe on `EUR-1.0.1`). Where earlier `vcp.jsc` bytecode or `EUR-1.0.1` scan notes differ, `FIRMWARE_RE_EUR_1.0.2.md` takes precedence. See [Section 8](#8-cumulative-research-history--notes) for notes.

### 3.1 Display Group
| Feature | VCP (Hex) | VCP (Dec) | Valid Range / Values | OSD Label | Notes |
|---|---|---|---|---|---|
| **Brightness** | `0x10` | 16 | `0 – 100` | Brightness | Standard VCP opcode |
| **Contrast** | `0x12` | 18 | `0 – 100` | Contrast | Standard VCP opcode |
| **Black Equalize** | `0x2E` | 46 | `0 – 100` | Black Equalize | Shadow detail booster (FW quirk: `max` reports `10`) |
| **Sharpness** | `0x87` | 135 | `0 – 10` | Sharpness | Scaled by ×10 in UI (0% – 100%) |
| **Preset Mode** | `0xDC` | 220 | `1`=Standard, `2`=Movie, `3`=Reader, `4`=RTS, `5`=FPS 1, `6`=FPS 2, `7`=Player 1, `8`=Player 2, `9`=Player 3 *(static RE lists `max=11`, `6..8`=Player 1–3)* | Preset | GUI values verified on live monitor |
| **Aspect Ratio** | `0xDB` | 219 | `0`=Full, `1`=16:9, `2`=4:3 (RE also notes `3`=24.5", `4`=Native internal paths) | Aspect Ratio | Hardware image scaling |
| **Professional Modes** | `0xF1` | 241 | `0`=Native, `1`=sRGB, `2`=DCI-P3, `3`=Adobe RGB, `4`=BT.2020 | Professional Modes | When not Native, color tuners lock |

### 3.2 Color Group
| Feature | VCP (Hex) | VCP (Dec) | Valid Range / Values | OSD Label | Notes |
|---|---|---|---|---|---|
| **Color Temperature** | `0x14` | 20 | `5`=Preset, `1`=Normal, `2`=Warm, `3`=Cool, `4`=User *(static RE text lists `1`=Warm, `2`=Normal, `5`=Native)* | Color Temperature | GUI values verified on live monitor (`0` is invalid on `EUR-1.0.1`/`1.0.2`) |
| **User Red** | `0x16` | 22 | `0 – 100` | Red | Only active when Color Temp = User (`4`) |
| **User Green** | `0x18` | 24 | `0 – 100` | Green | Only active when Color Temp = User (`4`) |
| **User Blue** | `0x1A` | 26 | `0 – 100` | Blue | Only active when Color Temp = User (`4`) |
| **Reset User RGB (1-Shot)** | `0x0A` | 10 | Write `1` | — | Resets User R/G/B to 50 in 1 I2C write (fallback: 3 writes) |
| **Gamma** | `0x72` | 114 | `0`=Off, `1`=1.8, `2`=2.0, `3`=2.2, `4`=2.4 | Gamma | Locked in sRGB/DCI-P3/Adobe/BT2020 |
| **Low Blue Light** | `0xFB` | 251 | `0`, `25`, `50`, `75`, `100` | Low Blue Light | Discrete 25% steps in OSD |
| **Color Range** | `0xF2` | 242 | `0`=Auto, `1`=Full Range, `2`=Limited Range | Color Range | RGB quantization range (fixed from `0xF5`) |
| **6-Axis Hue** | `0x9B`..`0xA0` | 155..160 | `0 – 100` (Red=155, Yellow=156, Green=157, Cyan=158, Blue=159, Magenta=160) | Hue | Native mode only |
| **Reset 6-Axis Hue (1-Shot)** | `0xEC` | 236 | Write `1` | — | Resets all 6 Hue channels to 50 in 1 I2C write (fallback: 6 writes) |
| **6-Axis Saturation**| `0x59`..`0x5E` | 89..94 | `0 – 100` (Red=89, Yellow=90, Green=91, Cyan=92, Blue=93, Magenta=94) | Saturation | Native mode only |
| **Reset 6-Axis Saturation (1-Shot)** | `0xCE` | 206 | Write `1` | — | Resets all 6 Saturation channels to 50 in 1 I2C write (fallback: 6 writes) |
| **6-Axis Luminance** | *(None in std VCP)* | — | `+0x02E9..+0x02EE` | — | Exposed **only** via hidden `zycolor` (`0x81`/`0x82`), NOT standard VCP |

### 3.3 Gaming Setup Group
| Feature | VCP (Hex) | VCP (Dec) | Valid Range / Values | OSD Label | Notes |
|---|---|---|---|---|---|
| **Adaptive-Sync** | `0xCF` | 207 | `0`=Off, `1`=On | Adaptive-Sync | G-Sync / FreeSync toggle |
| **Overdrive** | `0xE0` | 224 | `0`=Off, `1`=Standard, `2`=Advanced, `3`=Ultra Fast, `4`=Dynamic Overdrive | Overdrive | `Advanced` (`2`) optimal for 160/320Hz; FW auto-selects separate 4K vs 320Hz LUTs/strengths |
| **Game Timer** | `0xAF` | 175 | `0`=Off, `1`=15:00, `2`=30:00, `3`=45:00, `4`=60:00, `5`=90:00 *(CLI also maps `6`=00:00)* | Game Assist -> Timer | GUI & CLI values verified on live monitor (per-preset mirror in Player 1–3 `+0x0212`) |
| **Crosshair** | `0xD8` | 216 | `0`=Off, `1/2`=Red (`#FF0000`) Dot/Cross, `3/4`=Yellow, `5/6`=Cyan, `7/8`=Green, `9/10`=Purple (`#A855F7`) *(static RE probe reported `max=8`)* | Game Assist -> Crosshair | GUI values verified on live monitor |
| **AI Crosshair** | `0xF8` | 248 | `0`=Off, `1`=Mode 1, `2`=Mode 2 | Game Assist -> AI Crosshair | **EUR-1.0.2 only (untested)** (auto-probed; auto-cleared when `0xD8=0`; dual 11-bit RGB HW sampling windows, no neural net) |
| **FPS Counter** | `0xE4` | 228 | `0`=Off, `1`=On | Game Assist -> FPS Counter | Hardware refresh rate overlay |
| **Low Input Lag** | `0xE2` | 226 | `0`=Off, `1`=On | Low Input Lag | Controls Frame-Buffer-Less (`FBL`) bypass path |
| **Dynamic Clarity** | `0xE1` | 225 | `0`=Off, `1`=DAC+, `2`=DAC Pro | Dynamic Clarity | Backlight strobing (MPRT) |

### 3.4 Advanced Settings Group
| Feature | VCP (Hex) | VCP (Dec) | Valid Range / Values | OSD Label | Notes |
|---|---|---|---|---|---|
| **Dual-Mode** | `0xE5` | 229 | `0`=4K @ 160Hz, `1`=FHD @ 320Hz, `2`=Hidden 24.5" `3520×1960` Crop EDID (EUR-1.0.2, untested) | Dual-Mode | Re-initializes display pipeline (~5s). `2` pairs with EDID `0x053760` + `Z_eASPECT_24_5` (`+100 px` V-offset). **Warning:** `2` tested live on `EUR-1.0.1` → black screen + dead OSD (recoverable via `ktc.exe -dm 4k`); disabled unless `EUR-1.0.2` is detected |
| **Local Dimming** | `0xF4` | 244 | `0`=Off, `1`=Auto, `4`=Low, `2`=Standard, `3`=High | Local Dimming | Mini-LED backlight zone dimming (FW swaps `2 ↔ 4` at `0x00492A0F`!) |
| **HDR** | `0xE9` | 233 | `0`=Off, `1`=Display HDR, `2`=HDR Game, `3`=HDR Cinema, `4`=HDR 600 *(static RE reports `max=5`)* | HDR | Fixed from `0xDD` (which is USB OTA Upgrade). GUI values verified on live monitor |
| **RGB Light** | `0xD1` | 209 | `0`=Off, `1`=Breathing, `2`=Red, `3`=Green, `4`=Blue, `5`=Yellow, `6`=Magenta, `7`=Cyan, `8`=White, `9`=Rainbow (EUR-1.0.2, untested) | RGB Light | Fixed from `0xE3` (which is unrelated timing/port status flag `0..1`). RE identifies `9` as `Rainbow` (still disabled/`Untested` on `1.0.1` in GUI) |
| **KVM** | `0xD9` | 217 | `0`=Off, `1`=Auto, `2`=USB UP, `3`=Type-C USB 2.0 | KVM | Upstream USB peripheral switch |
| **DSC** | `0xDA` | 218 | `0`=Off, `1`=On (read-only on `EUR-1.0.1`; writable in `EUR-1.0.2`, untested) | DSC | On `EUR-1.0.1`, writing triggers HPD reconnect without changing state (disabled in GUI); on `EUR-1.0.2` (`0x00491FF7`), updates DPCD/EEPROM + HPD, gated behind confirmation & recovery |
| **DCR** | `0xF3` | 243 | `0`=Off, `1`=On | *(Hidden)* | Dynamic Contrast Ratio (`+0x00D1`) — dims backlight below 0% & locks Brightness |
| **USB Sleep Power** | `0xF0` | 240 | `0`=Off, `1`=Mode 1, `2`=Mode 2 | USB Sleep Power | **EUR-1.0.2 only (untested)** (`+0x02C9`, gates standby USB GPIO `0x0420/0x0422` bit 7; auto-probed; OSD-only on `EUR-1.0.1`) |
| **Smart Uniformity / Halo Control / OSD Rotation / Hotkeys / Backlight Temp** | *(None)* | — | OSD Only | — | Confirmed OSD-only in firmware (`0xED` mirrors Adaptive-Sync `+0x00CE`; `0xAA` is a read-only stub on `+0x00C7`, does NOT touch OSD Rotation `+0x02CB`) |
| **Device ID** | `0xBD` | 189 | Read-only (`100`, `max=0xF82F`) | — | Used to identify KTC monitor |
| **KTC Signature Ping** | `0xEF` | 239 | Read-only (`cur=0, max=0x55CC`) | — | Secondary Pass-2 KTC signature check alongside `0xBD == 100` |
| **DDC/CI Status**| `0xDF` | 223 | Read-only (`0x0202` = MCCS 2.2; live `1.0.1` returned `FAIL 0xC0262589`) | DDC/CI | Physical DDC/CI enabled / VCP version |

### 3.5 Input & System Set Group
| Feature | VCP (Hex) | VCP (Dec) | Valid Range / Values | OSD Label | Notes |
|---|---|---|---|---|---|
| **Input** | `0x60` | 96 | Read-only (`15`=DP `0x0F`, `16`=Type-C `0x10`, `17`=HDMI 1 `0x11`, `18`=HDMI 2 `0x12`) | Input | **No `0` (`Auto`) or `27` (`0x1B`) exist in firmware.** 3 static bugs in `0x00490C27` (`EUR-1.0.1`/`1.0.2`): (1) unconditional 16-port reset `0x00437487()` before validation, (2) skipped OSD teardown (`0x0047CB46`/`0x0037B577`), `+0x0061`, and `0x005CF821 |= 0x011C`, (3) HDMI 2 port index mismatch (`3` vs `4`) — strictly read-only in GUI & CLI |
| **OSD Language (Read)** | `0xCB` | 203 | `1..14` (`1`=ZH, `2`=EN, etc.) | Language | Write accepts only internal `0/1/2` |
| **OSD Language (Write)** | `0x68` | 104 | `1`=简体中文, `2`=English, `13`=Português | Language | Firmware only accepts DDC/CI writes for these 3 languages; others are OSD-only |
| **OSD Language Std** | `0xCC` | 204 | Read-only (`max=6, cur=6`) | — | **NEW in `EUR-1.0.2`** (returns `0xC0262584` on `1.0.1`) |
| **OSD Control / Lock** | `0xCA` | 202 | Read-only stub (`EUR-1.0.2`: `max=2, cur=1`) | — | Confirmed **no-op stub** on SET in firmware |
| **OSD H Position** | `0x90` | 144 | `0 – 100` | OSD Setup -> H Position | Horizontal OSD placement |
| **OSD V Position** | `0xAD` | 173 | `0 – 100` | OSD Setup -> V Position | Vertical OSD placement |
| **OSD Timeout** | `0x3F` | 63 | `15`, `30`, `45`, `60` s *(FW allows `5 – 60` s)* | OSD Setup -> OSD Timeout | Seconds before OSD hides |
| **OSD Transparency** | `0xA7` | 167 | `0`=0%, `1`=20%, `2`=40%, `3`=60%, `4`=80%, `5`=100% | OSD Setup -> Transparency | OSD background opacity |
| **OSD Style** | `0xBE` | 190 | `0`=Glow orange, `1`=Crystal blue, `2`=Begonia Red, `3`=Cypress green *(static RE reports `max=4`)* | OSD Setup -> OSD Style | GUI values verified on live monitor (`OSD Rotation` is OSD-only) |
| **LED Indicator** | `0xEA` | 234 | `0`=Off, `1`=On | LED Indicator | Front power LED light |
| **Audio Mute** | `0x8D` | 141 | `0`=Off, `1`=On | Audio -> Mute | Hardware audio mute |
| **Audio Volume** | `0x63` | 99 | `0 – 100` | Audio -> Volume | 3.5mm headphone jack output volume (`0x62` is standard MCCS alias) |
| **Factory Reset** | `0x04` | 4 | Write `1` | Reset | Restores OSD defaults (guarded by confirmation; GET returned `FAIL 0xC0262589` on `1.0.1`) |

### 3.6 Volatile RIU Registers — Native FHD 320Hz `2×2` Integer Scaling (`HspScalingService.cs`)
Accessed strictly over raw DDC/CI (`0xCC 0xF1` handshake → `0xCC 0xA8` read / `0xCC 0xA7` write) with EDID lock **`SKG27AE`**:
| Register | RIU Address | Access | Valid Values | Purpose |
|---|---|---|---|---|
| **SC0 HSP Ratio (Left, LE32)** | `0x0014230E..0x00142311` | **RO** | `0x01080000` in FHD 320Hz | Pre-check confirming left pipe `HSP_EN = 1`, exact `2.0×` horizontal scaling |
| **SC0 VSP Ratio (LE32)** | `0x00142312..0x00142315` | **RO** | `0x00000000` in FHD 320Hz | Pre-check confirming `VSP_EN = 0`, 1:1 vertical bypass |
| **SC1 HSP Ratio (Right, LE32)** | `0x0015230E..0x00152311` | **RO** | `0x01080000` in FHD 320Hz | Pre-check confirming right pipe `HSP_EN = 1`, exact `2.0×` horizontal scaling |
| **SC0 HSP Filter (Left)** | `0x00142316` (`SC0_BK23_16`) | **R/W** | **`0x00`** (Nearest) or **`0x03`** (Bilinear) | Left half (`x=0..1919`) volatile RAM only — zero flash/EEPROM writes |
| **SC1 HSP Filter (Right)** | `0x00152316` (`SC1_BK23_16`) | **R/W** | **`0x00`** (Nearest) or **`0x03`** (Bilinear) | Right half (`x=1920..3839`) volatile RAM only — both SC0 & SC1 must be set together |

### 3.7 Read-Only Factory Calibration & LUT Telemetry (`VCP 0x81`, `zycolor V5.0.1`)
Accessed **strictly on-demand** (never background auto-polled, because `VCP 0x81` sets internal firmware flag `0x005D02C4 = 1`) over raw DDC/CI (`IRawDdcTransport`: NVIDIA NVAPI → AMD ADL2 → Intel IGCL) in `HspScalingService.ReadFactoryCalibrationTelemetry()`, locked to EDID **`SKG27AE`** and guarded by `Local\KtcMonitorDdcciMutex`:
- **Protocol**: Non-MCCS `VCP 0x81` reply (`rx[0] == 0x6E && rx[1] == 0x6F`, payload length `rx[2] & 0x7F`, `120 ms` write-to-read + `40 ms` post-read settle).
- **Read-only subcommands queried**: `0x01` (`"zycolor"`), `0x69` (`"V5.0.1"`), `0x0D` (Factory WB RGB Gain), `0x51` (Active LUT Slot), `0x55` (Calibration Header), `0x43` (Capabilities), `0x57` (Gamut Metadata), `0x58` (Preset LUT Metadata), `0x62` (HDR/LD Cal State), `0x05` (per-axis 6-Axis Luminance `0..5`).
- **UI / CLI**: `System Set → Monitor Telemetry → Inspect Factory Calibration (0x81)` button (with on-demand Intel IGCL UAC fallback via hidden `ktc.exe --calibration-info --json --out <temp>`); `ktc.exe --calibration-info [--json]` (`--calibration` alias kept).
- **Hard constraint**: Read-only `VCP 0x81` only — **never** transmit `VCP 0x82`, and never attempt to read `BlakLightTemp` or SAR ADC (`V-Sensor 0..3`).

### 3.8 Permanent Hard-Block List (NEVER Implement or Transmit)
- **`VCP 0xDD` SET**: USB OTA firmware flash trigger.
- **`VCP 0x82` SET**: `zycolor` LUT/EEPROM/factory white-balance overwrite.
- **`VCP 0x7B` SET**: KTC Factory tunnel (Factory Mode, Panel Time zeroing, SN/Burn-In writes).
- **`VCP 0xDE` SET**: Internal pipeline/port reset.
- **`VCP 0x60` SET**: Defective input switcher (`0x00490C27`) — crashes/reboots scaler.
- **Arbitrary `DDC_CMD 0xCC` writes**: Only whitelisted `SC_BK23_16` (`0x00`/`0x03`) inside `HspScalingService.cs` is permitted.

---

## 4. Hardware Quirks & Critical Bugs Solved

### Bug 1: I2C Scaler Flooding & Settings Corruption (Gamma, Brightness Resetting)
* **Symptom:** Starting the GUI occasionally set Brightness to 0%, Contrast to 0%, or wiped Gamma to Off.
* **Root Cause:** DDC/CI communicates over the display cable via I2C at ~100kHz. Querying 35+ VCP registers back-to-back with zero delay starved the scaler MCU. The scaler returned timeout errors (`0`), which the GUI deserialized and applied to controls, pushing zeroes back to the monitor.
* **Solution Implemented:**
  1. `GetVcpSafe` and `SetVcpSafe` in [`KtcQuickControl/Program.cs`](KtcQuickControl/Program.cs) now use a **3-attempt retry loop** with `Thread.Sleep(20..45ms)` pacing between calls.
  2. Safe fallbacks in `PrintStatusJson`: If DDC/CI read fails for critical parameters (`brightness`, `contrast`, `gamma`), default non-zero values (e.g. 25/50/3) are preserved instead of returning 0.
  3. `MainWindow.xaml.cs` includes a zero-protection check: sliders are never overwritten with 0 unless the slider was already 0.

### Bug 2: Color Temperature Preset Code (`5` vs `0`)
* **Symptom:** Sending `VCP 0x14 = 0` for "Preset" did nothing (closed OSD without switching).
* **Root Cause:** On KTC M27P6S (`EUR-1.0.1` / `EUR-1.0.2`), `VCP 0x14` maps `5 = Preset`, `1 = Normal`, `2 = Warm`, `3 = Cool`, `4 = User`.
* **Solution Implemented:** Updated GUI (`MainWindow.xaml` / `MainWindow.xaml.cs`), `AppSettings.cs`, and CLI (`Program.cs`) to send `5` for Preset while accepting both `5` and `0` on read. The User RGB panel is conditionally displayed only when `data.ColorTemp == 4`.

### Bug 3: Game Assist Single-Opcode Assumption
* **Symptom:** Official code attempted to treat Game Assist as a single integer, causing crosshairs, timer, and FPS display to overwrite each other or fail.
* **Root Cause:** The KTC scaler controls Game Assist via 3 separate registers:
  * `0xAF` (175): Timer (FW RE: `0..6`; UI: `0..5` = Off, 15m, 30m, 45m, 60m, 90m; CLI: `0..6` with `6` = `00:00` stopwatch).
  * `0xD8` (216): Crosshair (FW RE `max=8`; UI/CLI expose `0..10`).
  * `0xE4` (228): FPS Counter (Off, On).
  * *(Added in `EUR-1.0.2`: `0xF8` AI Crosshair `0..2`, auto-cleared when `0xD8 = 0`.)*
* **Solution Implemented:** Split in [`KtcMonitorControl/MainWindow.xaml`](KtcMonitorControl/MainWindow.xaml) into 3 discrete button groups with individual click handlers and CLI flags (`--timer`, `--crosshair`, `--fps`).

### Bug 4: Professional Color Space Lockout
* **Symptom:** Adjusting Gamma or 6-Axis Hue/Saturation had no effect or corrupted picture when in sRGB.
* **Root Cause:** The M27P6S hardware scaler physically locks out Gamma, 6-Axis Hue, 6-Axis Saturation, and Low Blue Light when any Professional Mode (`sRGB`, `DCI-P3`, `Adobe RGB`, `BT.2020`) is active.
* **Solution Implemented:** When `profMode != 0`, the GUI disables `ContainerNativeColor` with 40% opacity and shows an informative banner advising the user to select `Native` mode to unlock color calibration.

### Bug 5: Dual-Mode Display Disconnects & 30–60s Post-Switch Hang
* **Symptom:** Switching Dual-Mode (`4K 160Hz ↔ FHD 320Hz`) caused a 30–60 second freeze where the UI stayed stuck on "Querying monitor settings..." and occasionally reported a secondary monitor's resolution or reset Brightness to 30%.
* **Root Cause:**
  1. Toggling Dual-Mode causes Windows to emit 4+ consecutive `WM_DISPLAYCHANGE` messages as the DP PHY drops and re-handshakes. Un-debounced `WndProc` handlers + `RbDualMode_Click` spawned 5 concurrent `ktc.exe -s --json` processes that hammered the I2C bus simultaneously while the monitor was still dark.
  2. `_isUpdatingUi` remained `true` across overlapping async polls, locking out all user input until every colliding process timed out.
  3. `EnumDisplaySettings(null, ...)` queried the temporary primary display (secondary monitor) during reconnect.
* **Solution Implemented:**
  1. Migrated GUI to in-process `DdcciHelper` with a shared cross-process mutex (`Local\KtcMonitorDdcciMutex`) and a single serialized `SemaphoreSlim` + `CancellationTokenSource` for polling.
  2. Suppressed intermediate `WM_DISPLAYCHANGE` events during Dual-Mode switching and debounced external `WM_DISPLAYCHANGE` events (1200ms).
  3. Added lightweight `ProbeReady()` polling after Dual-Mode switch so a single clean refresh runs only once the KTC monitor answers DDC/CI, with fail-fast abort on 3 consecutive I2C failures.
  4. Scoped `_isUpdatingUi = true` strictly to the synchronous UI-binding step (<1ms) and added a refresh generation counter so stale polls can never overwrite newer UI state.
  5. Bound display mode and Windows HDR queries to the KTC monitor's `MONITORINFOEX.szDevice`.

### Bug 6: Double-Send on Quick Preset & Reset Buttons
* **Symptom:** Clicking quick Brightness/Contrast buttons or RGB/Hue/Sat Reset buttons sent the same VCP command twice (once immediately and once 220ms later via the slider's debounce timer).
* **Solution Implemented:** Stopped the corresponding debounce timer(s) and wrapped programmatic slider updates in `_isUpdatingUi = true/false` before sending a single DDC/CI write.

### Bug 7: Windows Tablet `MenuDropAlignment` Shifting ComboBox Popups Left
* **Symptom:** On PCs with drawing tablets connected (e.g. Wacom/HUION), Windows sets `SystemParameters.MenuDropAlignment = true`, causing WPF `<Popup Placement="Bottom">` to anchor to the right edge and expand leftward outside the window.
* **Solution Implemented:** Added `PopupPlacementHelper.ForceLeftAlign="True"` (`PlacementMode.Custom` with `CustomPopupPlacementCallback`) on `DarkComboBox`, plus `Padding="4"`, `CornerRadius="6"` on `ComboBoxItem`, and a subtle `DropShadowEffect` so rounded corners never clip.

---

## 5. Command-Line Interface (`ktc.exe`) Reference

Location: `KtcControl-App\ktc.exe`

### Common Commands
```bash
# List all connected monitors and compatibility
ktc.exe --list

# Target a specific KTC monitor (1-based index, DISPLAYn, or name)
ktc.exe -m 1 -s
ktc.exe -m M27P6S -b 50

# Query status (human-readable or JSON)
ktc.exe -s
ktc.exe -s --json

# Set Brightness & Contrast
ktc.exe -b 40 -c 50

# Switch Dual-Mode (4k=0, fhd=1, 24.5=2 [EUR-1.0.2 untested], or toggle)
ktc.exe -dm fhd
ktc.exe -dm 4k

# Native FHD 320Hz 2x2 Integer Scaling (NVIDIA NVAPI / AMD ADL2 / Intel IGCL)
ktc.exe --fhd-integer status
ktc.exe --fhd-integer on
ktc.exe --fhd-integer off

# On-demand Read-Only Factory Calibration & LUT Telemetry (zycolor V5.0.1, VCP 0x81)
ktc.exe --calibration-info
ktc.exe --calibration-info --json

# Set Local Dimming (off=0, auto=1, low=4, std=2, high=3)
ktc.exe -ld high

# Set Overdrive (off=0, std=1, adv=2, ultra=3, dynamic=4)
ktc.exe -od adv

# Dynamic Clarity (DAC / MPRT: off=0, dac+=1, dacpro=2, toggle)
ktc.exe --dac dac+

# Game Assist controls
ktc.exe --timer 15:00          # 15m, 30m, 45m, 60m, 90m, 00:00 (6), or off
ktc.exe --crosshair 1          # Reticle styles 1 to 10 (FW RE max=8), or off
ktc.exe --aicrosshair 1        # EUR-1.0.2 (untested): off|0, 1, 2
ktc.exe --fps on               # Real-time refresh rate HUD overlay

# Color Temperature & 1-Shot Color Calibration Resets (with per-channel fallback)
ktc.exe --colortemp preset     # preset|5, normal|1, warm|2, cool|3, user|4
ktc.exe --userred 52 --usergreen 50 --userblue 48
ktc.exe --reset-rgb
ktc.exe --reset-hue
ktc.exe --reset-sat
ktc.exe --reset-color-all

# Advanced (DCR 0xF3, USB Sleep 0xF0 [EUR-1.0.2 untested])
ktc.exe --dcr off
ktc.exe --usbsleep 1

# Professional Color Spaces & Low Blue Light
ktc.exe --prof native          # native|0, srgb|1, dcip3|2, adobergb|3, bt2020|4
ktc.exe --lowblue 25           # 0, 25, 50, 75, 100

# Note: --input SET is intentionally disabled (known M27P6S VCP 0x60 firmware bug; read-only in -s)

# Launch the GUI from CLI
ktc.exe --gui
```

---

## 6. How to Build & Publish

An automated build script is provided in the repository root: [`build_and_publish.ps1`](build_and_publish.ps1).

### Build Script Steps:
1. Gracefully terminates any running instances of `KtcMonitorControl`, `ktc`, or `KtcQuickControl`.
2. Publishes `KtcQuickControl` (`AssemblyName=ktc`) as a single-file framework-dependent `win-x64` binary (`KtcControl-App\ktc.exe`).
3. Publishes `KtcMonitorControl` as a single-file framework-dependent `win-x64` binary (`KtcControl-App\KtcMonitorControl.exe`).

### Execution:
```powershell
powershell -ExecutionPolicy Bypass -File .\build_and_publish.ps1
```

---

## 7. Guidelines for Future Agent Tasks

1. **PowerShell Variable Escaping:**
   - In automated agent sessions on Windows, running raw `$` variables in PowerShell commands via subshell runners may cause variable interpolation/stripping. Always execute multi-line automation from `.ps1` files.
2. **Never Remove I2C Pacing:**
   - Do NOT reduce the `Thread.Sleep(20..45)` delays in `GetVcpSafe` or `SetVcpSafe`. Faster requests will corrupt monitor memory or cause missed commands.
3. **Keep GUI Matching OSD & Keep `PresetSettingCatalog` in Sync (Exact OSD Order):**
   - If adding or reordering settings, always follow the exact order and naming of the physical monitor OSD:
     `Display` → `Color` → `Gaming Setup` → `Advanced Settings` → `Input` → `System Set`.
   - **Mandatory:** Whenever a new writable monitor setting/feature is added to the app, also register it in `PresetSettingCatalog.All` in `KtcMonitorControl/AppSettings.cs` **in the exact same category and card order** as the sidebar/OSD (`Display` → `Color` → `Gaming` → `Advanced` → `System`, matching each section's top-to-bottom order), using `ApplyOrder` separately for hardware-safe write sequencing.
4. **Log Diagnostics:**
   - Diagnostic logging (`gui.log`, auto-rotated to `gui.log.old` at 256 KB) is **off by default** and enabled via `App Settings → Enable diagnostic logging` (`EnableDiagnosticLogging` in `settings.json`).
5. **Respect Permanent Hard-Block List & `EUR-1.0.1` Compatibility:**
   - Never transmit `0xDD`, `0x82`, `0x7B`, `0xDE`, `0x60` SET, or arbitrary `0xCC` writes.
   - Always probe `EUR-1.0.2`-only VCPs (`0xF0`, `0xF8`) before enabling and keep them clearly marked `Untested` and disabled on `EUR-1.0.1`.
   - Never hardcode local user paths, usernames, or machine-specific strings in tracked files.

---

## 8. Cumulative Research History & Notes

Older research documents are retained as cumulative history (not deleted). For register addresses and hidden protocols, **`FIRMWARE_RE_EUR_1.0.2.md`** is authoritative; for live user-facing labels already verified on the connected monitor (`0x14`, `0xAF`, `0xD8`, `0xDC`, `0xBE`, `0xE9`, `0x3F`), the current GUI (`MainWindow.xaml`) reflects tested behavior.

| Date / Artifact | Summary & Status |
|---|---|
| `2026-10-18` · `KtcControl-App/README.md` | Initial minimal CLI/GUI README (historical snapshot; superseded). |
| `2026-11-29` · `AGENT_DOCUMENTATION.md` (root) / `GitHub - Copy/` | v1.1 docs before UI redesign, multi-GPU HSP scaling, and `EUR-1.0.2` RE (historical snapshot; superseded). |
| `2026-12-04` · `README.md` (old) | `EUR-1.0.1` `vcp.jsc` + 91-register brute-force scan (54 reported implemented); contained outdated `0x14=0`, `0x60` `0`/`27`, and `0xF0`/`0xF8` OSD-only claims (superseded). |
| `2026-12-24 10:38` · `AI_NATIVE_1080P_320HZ_INTEGER_SPEC.md` | Multi-GPU `HspScalingService` spec — **completed** in commits `f644007`/`49a9916`. Errata added at top (`VCP 0xF2` typo → `VCP 0xE5` for Dual-Mode). |
| `2026-12-24 11:03` · `AI_VCP60_INPUT_SOURCE_NOTE.md` | `VCP 0x60` 3-bug disassembly audit — **completed** in commit `761c0c9`; matches `FIRMWARE_RE_EUR_1.0.2.md`. |
| `2026-12-24 11:18` · `docs/DUALMODE_INTEGER_SCALING_GUIDE.md` | Host-side scaling & timing guide (`SC_BK23_16`, `3840×1080` manual timing `0x00299AF0`, IPS inversion retention note). |
| `2026-12-24 11:19` · **`docs/FIRMWARE_RE_EUR_1.0.2.md`** | **Authoritative firmware reference** (`MERGE.bin` `FW:EUR-1.0.2`, 106 VCPs, `zycolor 0x81/0x82`, `0x7B`, `0xCC/0xF0/0xF1`, 5 EDIDs, GPIO/SAR). |

### Minor CLI & Static-RE Notes
- **GUI values treated as live-verified:** `0x14` (`1`=Normal, `2`=Warm, `5`=Preset), `0xAF` (`0..5`=Off/15/30/45/60/90), `0xD8` (`0..10`), `0xDC` (`1..9`, `7..9`=Player 1–3), `0xBE` (`0..3`), `0xE9` (`0..4`), `0x3F` (`15/30/45/60` s). Static RE wording in `FIRMWARE_RE_EUR_1.0.2.md` differs slightly on labels/max values (`0x14` `1`/`2`, `0xDC` `max=11`/`6..8`, `0xD8` `max=8`, `0xBE` `max=4`, `0xE9` `max=5`, `0xAF` `max=6`).
- **CLI help & build cleanup:** Completed in commits `c39b9cf` (`90|5, 00:00|6`, `-h`/`--help`, expanded `PrintStatusText` for `0xE5=2`, `0xE9`, `0xD1`) and `953af57` (`AssemblyName=ktc`, single-file `build_and_publish.ps1`).
- **Note on latest compiled binaries:** In `KTC-M27P6S-Control-Center-GitHub`, the latest single-file build (`KtcMonitorControl.exe` from `49a9916`, `ktc.exe` from `953af57`) resides in `_test_eur102/`, while root `KtcControl-App/` holds older `2026-12-04` binaries.
