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
KTC-Monitor Control Center2/
├── KtcControl-App/                   # Published standalone binaries folder
│   ├── ktc.exe                       # CLI tool (synced copy of KtcQuickControl.exe)
│   ├── KtcQuickControl.exe           # CLI binary (.NET 6.0 win-x64)
│   ├── KtcMonitorControl.exe         # WPF GUI application (.NET 6.0 win-x64)
│   ├── gui.log                       # Rolling diagnostic log for GUI actions
│   └── *.dll / *.json                # .NET runtime dependencies
├── KtcQuickControl/                  # CLI Source Code
│   ├── Program.cs                    # CLI parsing, DDC/CI Win32 P/Invoke, JSON formatter
│   └── KtcQuickControl.csproj
├── KtcMonitorControl/                # GUI Source Code
│   ├── MainWindow.xaml               # WPF Layout (Dark Theme, Sidebar Tabs, OSD Hierarchy)
│   ├── MainWindow.xaml.cs            # Async CLI executor, debouncing, state binding
│   ├── DdcciHelper.cs                # Standalone DDC/CI helper with register definitions
│   ├── App.xaml / App.xaml.cs        # Unhandled exception capture & logging
│   └── KtcMonitorControl.csproj
└── build_and_publish.ps1             # Automated build, publish & binary synchronization script
```

### Communication Architecture
Both `KtcMonitorControl.exe` (GUI) and `ktc.exe` (CLI) talk to DDC/CI directly via Win32 `dxva2.dll` and coordinate access to the I2C bus using a shared named system mutex (`Local\KtcMonitorDdcciMutex`):
- **In-Process GUI DDC/CI (`DdcciHelper.cs`)**: The GUI keeps a persistent `PHYSICAL_MONITOR` handle (with automatic stale-handle invalidation/re-acquisition) behind a serialized `SemaphoreSlim`, eliminating process-spawn and monitor-enumeration overhead (~40–60ms per control click instead of ~650ms).
- **Two-Phase Cancellable Polling**: Phase 1 reads essential/visible controls and makes the UI immediately interactive; Phase 2 reads secondary color calibration registers (6-Axis Hue/Sat and inactive User RGB) in the background and yields/cancels immediately if the user interacts with any control.
- **Debounced `WM_DISPLAYCHANGE` & Dual-Mode Readiness Probing**: `WM_DISPLAYCHANGE` (`0x007E`) events are debounced (1200ms) and suppressed during Dual-Mode switches. After a Dual-Mode toggle (`4K ↔ FHD`), the GUI waits for the DP PHY to re-handshake and probes `VCP_DEVICE_ID` (`0xBD`) / `VCP_DUAL_MODE` (`0xE5`) before running a single clean reload.
- **Strict KTC-Only Monitor Binding**: Monitors are matched strictly to the KTC M27P6S via EDID PNP ID (`SKG27AE` / `MONITOR\SKG` / `MONITOR\KTC` via `EnumDisplayDevices`) plus KTC VCP Device ID (`0xBD == 100`). There is **no fallback** to generic monitors answering `VCP_BRIGHTNESS`, ensuring secondary displays are never queried or controlled when KTC temporarily disconnects during a Dual-Mode switch.
- **Target-Specific Display Mode & HDR Query**: Resolution, refresh rate, and Windows HDR state are queried using the matched KTC monitor's `MONITORINFOEX.szDevice`, preventing multi-monitor fallback to a secondary display.
- **Slider Debouncing**: Slider changes are throttled via `DispatcherTimer` (220ms) to prevent I2C bus congestion.

---

## 3. Reverse-Engineered DDC/CI (VCP) Register Specification

Extracted through bytecode de-obfuscation (`vcp.jsc`) from official vendor files and physically verified on the **KTC M27P6S** hardware:

### 3.1 Display Group
| Feature | VCP (Hex) | VCP (Dec) | Valid Range / Values | OSD Label | Notes |
|---|---|---|---|---|---|
| **Brightness** | `0x10` | 16 | `0 – 100` | Brightness | Standard VCP opcode |
| **Contrast** | `0x12` | 18 | `0 – 100` | Contrast | Standard VCP opcode |
| **Black Equalize** | `0x2E` | 46 | `0 – 100` | Black Equalize | Shadow detail booster |
| **Sharpness** | `0x87` | 135 | `0 – 10` | Sharpness | Scaled by ×10 in UI (0% – 100%) |
| **Preset Mode** | `0xDC` | 220 | `1`=Standard, `2`=Movie, `3`=Reader, `4`=RTS, `5`=FPS 1, `6`=FPS 2, `7`=Player 1, `8`=Player 2, `9`=Player 3 | Preset | Display picture profiles |
| **Aspect Ratio** | `0xDB` | 219 | `0`=Full, `1`=16:9, `2`=4:3 | Aspect Ratio | Hardware image scaling |
| **Professional Modes** | `0xF1` | 241 | `0`=Native, `1`=sRGB, `2`=DCI-P3, `3`=Adobe RGB, `4`=BT.2020 | Professional Modes | When not Native, color tuners lock |

### 3.2 Color Group
| Feature | VCP (Hex) | VCP (Dec) | Valid Range / Values | OSD Label | Notes |
|---|---|---|---|---|---|
| **Color Temperature** | `0x14` | 20 | `0`=Preset, `1`=Normal, `2`=Warm, `3`=Cool, `4`=User | Color Temperature | **0-indexed!** (Fixed 1-off shift bug) |
| **User Red** | `0x16` | 22 | `0 – 100` | Red | Only active when Color Temp = User (`4`) |
| **User Green** | `0x18` | 24 | `0 – 100` | Green | Only active when Color Temp = User (`4`) |
| **User Blue** | `0x1A` | 26 | `0 – 100` | Blue | Only active when Color Temp = User (`4`) |
| **Gamma** | `0x72` | 114 | `0`=Off, `1`=1.8, `2`=2.0, `3`=2.2, `4`=2.4 | Gamma | Locked in sRGB/DCI-P3/Adobe/BT2020 |
| **Low Blue Light** | `0xFB` | 251 | `0`, `25`, `50`, `75`, `100` | Low Blue Light | Discrete 25% steps in OSD |
| **Color Range** | `0xF2` | 242 | `0`=Auto, `1`=Full Range, `2`=Limited Range | Color Range | RGB quantization range (fixed from `0xF5`) |
| **6-Axis Hue** | `0x9B`..`0xA0` | 155..160 | `0 – 100` (Red=155, Yellow=156, Green=157, Cyan=158, Blue=159, Magenta=160) | Hue | Native mode only |
| **6-Axis Saturation**| `0x59`..`0x5E` | 89..94 | `0 – 100` (Red=89, Yellow=90, Green=91, Cyan=92, Blue=93, Magenta=94) | Saturation | Native mode only |

### 3.3 Gaming Setup Group
| Feature | VCP (Hex) | VCP (Dec) | Valid Range / Values | OSD Label | Notes |
|---|---|---|---|---|---|
| **Adaptive-Sync** | `0xCF` | 207 | `0`=Off, `1`=On | Adaptive-Sync | G-Sync / FreeSync toggle |
| **Overdrive** | `0xE0` | 224 | `0`=Off, `1`=Standard, `2`=Advanced, `3`=Ultra Fast, `4`=Dynamic Overdrive | Overdrive | `Advanced` (2) optimal for 160/320Hz |
| **Game Timer** | `0xAF` | 175 | `0`=Off, `1`=15:00, `2`=30:00, `3`=45:00, `4`=60:00, `5`=90:00 | Game Assist -> Timer | Part of Game Assist in physical OSD |
| **Crosshair** | `0xD8` | 216 | `0`=Off, `1/2`=Red (`#FF0000`) Dot/Cross, `3/4`=Yellow, `5/6`=Cyan, `7/8`=Green, `9/10`=Purple (`#A855F7`) | Game Assist -> Crosshair | Rendered as colored vector reticles in GUI |
| **FPS Counter** | `0xE4` | 228 | `0`=Off, `1`=On | Game Assist -> FPS Counter | Hardware refresh rate overlay |
| **Low Input Lag** | `0xE2` | 226 | `0`=Off, `1`=On | Low Input Lag | Bypasses frame buffering |
| **Dynamic Clarity** | `0xE1` | 225 | `0`=Off, `1`=DAC+, `2`=DAC Pro | Dynamic Clarity | Backlight strobing (MPRT) |

### 3.4 Advanced Settings Group
| Feature | VCP (Hex) | VCP (Dec) | Valid Range / Values | OSD Label | Notes |
|---|---|---|---|---|---|
| **Dual-Mode** | `0xE5` | 229 | `0`=4K @ 160Hz, `1`=FHD @ 320Hz | Dual-Mode | Re-initializes display pipeline (~5s) |
| **Local Dimming** | `0xF4` | 244 | `0`=Off, `1`=Auto, `4`=Low, `2`=Standard, `3`=High | Local Dimming | Mini-LED backlight zone dimming |
| **HDR** | `0xE9` | 233 | `0`=Off, `1`=Display HDR, `2`=HDR Game, `3`=HDR Cinema, `4`=HDR 600 | HDR | Fixed from `0xDD` (which was OTA Upgrade) |
| **RGB Light** | `0xD1` | 209 | `0`=Off, `1`=Breathing, `2`=Red, `3`=Green, `4`=Blue, `5`=Yellow, `6`=Magenta, `7`=Cyan, `8`=White | RGB Light | Fixed from `0xE3` |
| **KVM** | `0xD9` | 217 | `0`=Off, `1`=Auto, `2`=USB UP, `3`=Type-C USB 2.0 | KVM | Upstream USB peripheral switch |
| **DSC** | `0xDA` | 218 | Read-only (`0`=Off, `1`=On) | DSC | Display Stream Compression status (toggle in physical OSD) |
| **DCR (Do NOT use as USB Sleep!)** | `0xF3` | 243 | `0`=Off, `1`=On | *(Hidden)* | Dynamic Contrast Ratio — dims backlight below 0% & locks Brightness; removed from GUI |
| **Device ID** | `0xBD` | 189 | Read-only (`100`) | — | Used to identify KTC monitor |
| **DDC/CI Status**| `0xDF` | 223 | Read-only (`513`) | DDC/CI | Physical DDC/CI enabled flag |

### 3.5 Input & System Set Group
| Feature | VCP (Hex) | VCP (Dec) | Valid Range / Values | OSD Label | Notes |
|---|---|---|---|---|---|
| **Input** | `0x60` | 96 | Read-only (`0`=Auto, `17`=HDMI 1, `18`=HDMI 2, `15`=DP, `16`/`27`=Type-C) | Input | Writing `0x60` crashes/reboots M27P6S scaler firmware — disabled (OSD Only) in GUI |
| **Language** | `0xCB` | 203 | `1`=English, `2`=简体中文 | Language | Only EN/ZH exposed over DDC/CI; other languages are OSD-only |
| **OSD H Position** | `0x90` | 144 | `0 – 100` | OSD Setup -> H Position | Horizontal OSD placement |
| **OSD V Position** | `0xAD` | 173 | `0 – 100` | OSD Setup -> V Position | Vertical OSD placement |
| **OSD Timeout** | `0x3F` | 63 | `15`, `30`, `45`, `60` | OSD Setup -> OSD Timeout | Seconds before OSD hides |
| **OSD Transparency** | `0xA7` | 167 | `0`=0%, `1`=20%, `2`=40%, `3`=60%, `4`=80%, `5`=100% | OSD Setup -> Transparency | OSD background opacity |
| **OSD Style** | `0xBE` | 190 | `0`=Glow orange, `1`=Crystal blue, `2`=Begonia Red, `3`=Cypress green | OSD Setup -> OSD Style | OSD accent theme (OSD Rotation is OSD-only) |
| **LED Indicator** | `0xEA` | 234 | `0`=Off, `1`=On | LED Indicator | Front power LED light |
| **Audio Mute** | `0x8D` | 141 | `0`=Off, `1`=On | Audio -> Mute | Hardware audio mute |
| **Audio Volume** | `0x63` | 99 | `0 – 100` | Audio -> Volume | 3.5mm headphone jack output volume |
| **Factory Reset** | `0x04` | 4 | Write `1` | Reset | Restores OSD defaults (guarded by confirmation) |

---

## 4. Hardware Quirks & Critical Bugs Solved

### Bug 1: I2C Scaler Flooding & Settings Corruption (Gamma, Brightness Resetting)
* **Symptom:** Starting the GUI occasionally set Brightness to 0%, Contrast to 0%, or wiped Gamma to Off.
* **Root Cause:** DDC/CI communicates over the display cable via I2C at ~100kHz. Querying 35+ VCP registers back-to-back with zero delay starved the scaler MCU. The scaler returned timeout errors (`0`), which the GUI deserialized and applied to controls, pushing zeroes back to the monitor.
* **Solution Implemented:**
  1. `GetVcpSafe` and `SetVcpSafe` in [`KtcQuickControl/Program.cs`](KtcQuickControl/Program.cs) now use a **3-attempt retry loop** with `Thread.Sleep(20..45ms)` pacing between calls.
  2. Safe fallbacks in `PrintStatusJson`: If DDC/CI read fails for critical parameters (`brightness`, `contrast`, `gamma`), default non-zero values (e.g. 25/50/3) are preserved instead of returning 0.
  3. `MainWindow.xaml.cs` includes a zero-protection check: sliders are never overwritten with 0 unless the slider was already 0.

### Bug 2: Color Temperature 1-Off Shift
* **Symptom:** Clicking "Preset" set "Normal", clicking "Normal" set "Warm".
* **Root Cause:** The physical monitor OSD indexing starts at `0`:
  `0 = Preset`, `1 = Normal`, `2 = Warm`, `3 = Cool`, `4 = User`.
  The original codebase started at `1`.
* **Solution Implemented:** Both CLI and GUI mappings were changed to `0..4`. The User RGB panel is conditionally displayed only when `data.colorTemp == 4`.

### Bug 3: Game Assist Single-Opcode Assumption
* **Symptom:** Official code attempted to treat Game Assist as a single integer, causing crosshairs, timer, and FPS display to overwrite each other or fail.
* **Root Cause:** The KTC scaler controls Game Assist via 3 separate registers:
  * `0xAF` (175): Timer (Off, 15m, 30m, 45m, 60m, 75m, 90m).
  * `0xD8` (216): Crosshair (Off, 1–10).
  * `0xE4` (228): FPS Counter (Off, On).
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

---

## 5. Command-Line Interface (`ktc.exe`) Reference

Location: `KtcControl-App\ktc.exe`

### Common Commands
```bash
# Query status (human-readable)
ktc.exe -s

# Query status (JSON format for scripts/GUI)
ktc.exe -s --json

# Set Brightness & Contrast
ktc.exe -b 40 -c 50

# Switch Dual-Mode (4k=0, fhd=1, or toggle)
ktc.exe -dm fhd
ktc.exe -dm 4k

# Set Local Dimming (off=0, auto=1, low=4, std=2, high=3)
ktc.exe -ld high
ktc.exe -ld auto

# Set Overdrive (off=0, std=1, adv=2, ultra=3, dynamic=4)
ktc.exe -od adv

# Dynamic Clarity (DAC / MPRT backlight strobing: off=0, dac+=1, dacpro=2)
ktc.exe --dac dac+

# Game Assist controls
ktc.exe --timer 15:00      # 15m, 30m, 45m, 60m, 75m, 90m, or off
ktc.exe --crosshair 1      # Reticle styles 1 to 10, or off
ktc.exe --fps on           # Real-time refresh rate HUD overlay

# Color Temperature (preset=0, normal=1, warm=2, cool=3, user=4)
ktc.exe --colortemp warm
ktc.exe --userred 52 --usergreen 50 --userblue 48

# Professional Color Spaces
ktc.exe --prof native
ktc.exe --prof srgb
ktc.exe --prof dcip3
ktc.exe --prof adobergb

# Low Blue Light (discrete 25% steps: 0, 25, 50, 75, 100)
ktc.exe --lowblue 25

# Launch the GUI from CLI
ktc.exe --gui
```

---

## 6. How to Build & Publish

An automated build script is provided in the repository root: [`build_and_publish.ps1`](build_and_publish.ps1).

### Build Script Steps:
1. Gracefully terminates any running instances of `KtcMonitorControl.exe` or `ktc.exe`.
2. Publishes `KtcQuickControl` in Release mode (`win-x64`) to `KtcControl-App`.
3. Publishes `KtcMonitorControl` in Release mode (`win-x64`) to `KtcControl-App`.
4. Copies `KtcControl-App\KtcQuickControl.exe` to `KtcControl-App\ktc.exe` to keep CLI execution synchronized.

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
3. **Keep GUI Matching OSD:**
   - If adding or reordering settings, always follow the exact order and naming of the physical monitor OSD:
     `Display` → `Color` → `Gaming Setup` → `Advanced Settings` → `Input` → `System Set`.
4. **Log Diagnostics:**
   - `KtcMonitorControl` outputs timestamped logs to `KtcControl-App\gui.log`. Always check this file first when debugging GUI initialization or DDC/CI communication.
