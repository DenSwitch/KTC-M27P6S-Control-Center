# KTC M27P6S Dual-Mode `FHD @ 320 Hz` — Crisp `2×2` Integer Scaling Guide

Practical host-side workarounds to eliminate the stock horizontal `HSP` bilinear blur (`SC_BK23_16 = 0x03`) in Dual-Mode `1920 × 1080 @ 320 Hz` **without flashing firmware or opening the monitor**.

> **Built-in App Integration:** Method 1 is now built directly into **KTC M27P6S Control Center** (`KtcMonitorControl.exe` toggle + *Auto-apply on 320 Hz* checkbox, and `ktc.exe --fhd-integer status|on|off`). On **Intel IGCL**, running `KtcMonitorControl.exe` as Administrator writes directly in-process without calling `ktc.exe`; running non-elevated spawns a hidden `ktc.exe --fhd-integer on|off` UAC helper only on `0x40000006` (`AdminRequired`). Authoritative firmware details: [FIRMWARE_RE_EUR_1.0.2.md](FIRMWARE_RE_EUR_1.0.2.md).

---

## Before / After Subpixel Comparison (`1920 × 1080 @ 320 Hz`)

Macro photos captured on a KTC M27P6S (`M270QAN07.SXO`) displaying the [`tools/test_1080p_integer.png`](../tools/test_1080p_integer.png) test pattern (helper: [`tools/show_1080p_test.ps1`](../tools/show_1080p_test.ps1)):

| Before — Stock Bilinear (`SC_BK23_16 = 0x03`) | After — Crisp `2×2` Integer (`SC_BK23_16 = 0x00`) |
|---|---|
| ![Before: Stock Bilinear 0x03](images/fhd_integer_before_bilinear_0x03.jpg) | ![After: Crisp 2x2 Integer Scaling 0x00](images/fhd_integer_after_nearest_0x00.jpg) |
| Vertical 1 px lines smear horizontally across 3–4 subpixel columns; checkerboard loses contrast. Horizontal lines are already sharp (T-Con 2-line doubling). | Pure `2×2` pixel blocks in both axes with crisp black gaps between vertical 1 px lines and sharp 2×2 checkerboard squares. |

---

## Comparison of All 3 Hardware-Verified Methods

| Method | Refresh Rate | Desktop & Aspect | Added Latency | Monitor Writes | Notes |
|---|---|---|---|---|---|
| **1. Volatile `SC_BK23_16 = 0x00` (`ktc_hsp_integer.ps1`)** | **Full `320 Hz`** | Native `1920 × 1080` (`16:9`) | **0 ms** | **1 byte in volatile RAM** (zero flash) | Best overall; G-Sync/HDR intact; resets on mode switch / power cycle |
| **2. `1920 × 1080` Desktop → `3840 × 1080` Active (GPU Scaling)** | `240 Hz` (DP 1.4 no DSC) / `320 Hz` (HDMI 2.1 or DSC EDID) | Native `1920 × 1080` (`16:9`) | `<0.2 ms` | **Zero** | Safe inline GPU scanout scaling; slightly softer than strict NN |
| **3. `3840 × 1080` Wire Mode + `2×1` Nearest Neighbor** | `240 Hz` (DP 1.4 no DSC) / `320 Hz` (HDMI 2.1 or DSC EDID) | `3840 × 1080` (`32:9` framebuffer) | Capture lag (1–2 frames) | **Zero** | Macro-verified pixel-exact `2×2` blocks via Lossless Scaling (per-window) |

---

## Method 1: Native `1920 × 1080 @ 320 Hz` Hardware `2×2` (`SC_BK23_16 = 0x00`)

Uses raw DDC/CI (`0xCC 0xA8` read / `0xCC 0xA7` volatile write) to switch the `MT9802` horizontal scaler filter `HSP` from Bilinear (`0x03`) to Bypass / Nearest-Neighbor (`0x00`) while keeping `HSP_EN = 1` (`2.0×`, `SC_BK23_0E..11 = 0x01080000`).

### Verified Wire Protocol (`0x37` / 8-bit `0x6E` write, `0x6F` read, sub-addr `0x51`)
Checksum = XOR of `0x6E ^ 0x51 ^ (0x80 | len) ^ payload...` (reply checksum uses `0x50 ^ rx[0] ^ rx[1] ^ ...`).

- **Handshake (read-only):** Write `[0x82, 0xCC, 0xF1, chk]` → expect `[0x6E, 0x84, 0xEF, 0xCD, 0xAB, 0x89, 0xBA]`
- **Read `SC_BK23_16`:** Write `[0x86, 0xCC, 0xA8, 0x00, 0x14, 0x23, 0x16, chk]` → expect `[0x6E, 0x81, <val>, chk]` (`0x03` = stock Bilinear, `0x00` = Integer Bypass)
- **Write `SC_BK23_16`:** Write `[0x87, 0xCC, 0xA7, 0x00, 0x14, 0x23, 0x16, <val>, chk]` (always guard by confirming `0x0014230E..11 == 0x01080000` and `0x00142312..15 == 0x00000000`, retry reads with `80–120 ms` pacing, and verify readback).

### GPU Backend Support (All 3 Verified Live on Windows)
- **NVIDIA (`nvapi64.dll`):** `NvAPI_I2CWrite` / `NvAPI_I2CRead` (no Admin required; verified on DP).
- **AMD (`atiadlxx.dll`):** `ADL2_Display_DDCBlockAccess_Get` with split Write → `80 ms` delay → Read (`[0x6F]`) (no Admin required; works identically on Ryzen iGPU and Radeon dGPU).
- **Intel (`ControlLib.dll`):** `ctlI2CAccess` (verified on Iris Xe HDMI; **requires Administrator elevation** for write, otherwise returns `0x40000006`).
- **Linux (all GPUs):** Direct `/dev/i2c-*`.

### Reference Script Usage (`ktc_hsp_integer.ps1`)
```powershell
powershell -ExecutionPolicy Bypass -File ".\ktc_hsp_integer.ps1" -Mode status
powershell -ExecutionPolicy Bypass -File ".\ktc_hsp_integer.ps1" -Mode on
powershell -ExecutionPolicy Bypass -File ".\ktc_hsp_integer.ps1" -Mode off
```

---

## Methods 2 & 3: Bypassing `HSP` via `3840 × 1080` Wire Timing (Zero Monitor Writes)

Feeding a true **`3840 × 1080`** active wire timing matches the scaler's native Dual-Mode output window, triggering 1:1 horizontal bypass (`3840 → 3840`, `SC_BK23_16 = 0x00`) automatically while keeping T-Con 2-line vertical doubling (`1080 → 2160`).

### Exact Manual Timing (Matches Firmware Panel Table `0x00299AF0`)
- **Active Pixels:** `3840 × 1080`
- **Front Porch:** `48` (H) / `3` (V)
- **Sync Width:** `32` (H) / `5` (V)
- **Total Pixels:** `4000 × 1105`
- **Polarity:** `+` (H) / `-` (V)
- **Important:** Always select **Manual** timing. GPU "Automatic" timing keeps a `2200 × 1125` wire signal and squishes the image horizontally.

### Link Bandwidth Limits
- **`3840 × 1080 @ 240 Hz`:** Pixel clock **`1060.80 MHz`** — fits within uncompressed DP 1.4 HBR3 (`~1080 MHz` at 8 bpc RGB); works directly in GPU Custom Resolution without DSC.
- **`3840 × 1080 @ 320 Hz`:** Pixel clock **`1414.40 MHz`** — exceeds uncompressed DP 1.4 HBR3; requires **HDMI 2.1 FRL (48 Gbps)** or an EDID DisplayID override with DSC enabled (GPU Custom Resolution UI typically rejects DSC modes).

### Presentation Setup
- **Method 2 (GPU Scaling, Desktop + Games):** Set Windows resolution to `1920 × 1080` while outputting `3840 × 1080` active signal with GPU Scaling (`Full-screen`, `Scaling Device: GPU`).
- **Method 3 (Lossless Scaling, Pixel-Exact `2×2`):** Run `3840 × 1080` desktop/wire mode (`Display` scaling `Full-screen`) and scale a `1920 × 1080` window/game using Lossless Scaling (`Scaling Type: Nearest Neighbor`, `Mode: Auto + Fullscreen`, `Frame Generation: Off`, `Max frame latency: 1`).

---

## Panel Image Retention Note (`320 Hz` Dual-Mode)

In `320 Hz` Dual-Mode on `M270QAN07.SXO`, high-contrast patterns moving at exact integer pixels per frame (specifically the **TestUFO Ghosting Pursuit Sync Track**) can trigger **temporary IPS inversion image retention** visible on mid-gray backgrounds. This occurs identically on **100% stock `SC_BK23_16 = 0x03`** (verified in A/B hardware tests) as well as `0x00`, and clears cleanly after ~15–30 minutes of dynamic fullscreen video in `4K @ 160 Hz` (brightness `60–80%`).
