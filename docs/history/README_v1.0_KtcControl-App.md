# KTC M27P6S Control Center

Direct hardware monitor control for **KTC M27P6 / M27P6S** via DDC/CI (over DisplayPort / HDMI cable).

---

## 1. Graphical User Interface (GUI) — `KtcMonitorControl.exe`
Launch directly:
```
KtcMonitorControl.exe
```
Or via CLI:
```powershell
.\ktc.exe --gui
```

### Features (matching the physical monitor OSD):
* **Brightness (0–100%)**: Smooth slider and quick presets (25%, 50%, 75%, 100%).
* **Dual-Mode**: 
  - `4K @ 160Hz` (Default)
  - `FHD @ 320Hz` (High refresh rate)
* **Overdrive**:
  - `Off` (0)
  - `Standard` (1)
  - `Advanced` (2)
  - `Ultra Fast` (3)
  - `Dynamic Overdrive` (4)
* **Dynamic Clarity (DAC)**:
  - `Off` (0)
  - `DAC+` (1)
  - `DAC Pro` (2)
  *(Requires refresh rate ≥ 100 Hz. Incompatible with FreeSync/HDR).*
* **Local Dimming (Mini-LED)**:
  - `Off` (0)
  - `Auto` (1)
  - `Low` (4)
  - `Standard` (2)
  - `High` (3)

---

## 2. Command-Line Utility (CLI) — `ktc.exe`

Quick automation for terminal, scripts, desktop shortcuts, or hotkeys (AutoHotkey, StreamDeck).

### Check current state:
```powershell
.\ktc.exe --status
```
Example output:
```text
[Monitor: KTC M27P6S]
  Brightness        (0x10): 30%
  Dual-Mode         (0xE5): 0 (4K @ 160Hz)
  Overdrive         (0xE0): 2 (Advanced)
  Dynamic Clarity   (0xE1): 1 (DAC+)
  Local Dimming     (0xF4): 2 (Standard)
```

### CLI Commands:
* **Dual-Mode:**
  ```powershell
  .\ktc.exe -dm fhd         # Switch to FHD @ 320Hz
  .\ktc.exe -dm 4k          # Switch to 4K @ 160Hz
  .\ktc.exe -dm toggle      # Toggle mode back and forth
  ```
* **Overdrive:**
  ```powershell
  .\ktc.exe -od adv         # Options: off|0, std|1, adv|2, ultra|3, dynamic|4
  ```
* **Dynamic Clarity (DAC):**
  ```powershell
  .\ktc.exe --dac dac+      # Set DAC+
  .\ktc.exe --dac dacpro    # Set DAC Pro
  .\ktc.exe --dac off       # Turn off
  .\ktc.exe --dac toggle    # Cycle: Off -> DAC+ -> DAC Pro
  ```
* **Local Dimming:**
  ```powershell
  .\ktc.exe -ld std         # Options: off|0, auto|1, low|4, std|2, high|3
  ```
* **Brightness:**
  ```powershell
  .\ktc.exe -b 65           # 0 to 100%
  ```
* **Combined example:**
  ```powershell
  .\ktc.exe -b 60 -od adv -ld std
  ```
