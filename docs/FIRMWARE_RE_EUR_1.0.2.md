# KTC M27P6S Complete Firmware Reverse Engineering Encyclopedia (`MERGE.bin` — `FW:EUR-1.0.2`)

> **Target:** KTC M27P6S 27" 4K 160Hz / FHD 320Hz Mini-LED Monitor (`MONITOR\SKG27AE`, PCB `K270WD-U41400S9`, SoC `MT9802QDQT/BG` / `MST9U6`, Open Cell `M270QAN07.SXO`).
> **Firmware Build:** `FW:EUR-1.0.2` · Build ID `SDA2611070015` · Date `20261120` (`Nov 23 2026 14:29:45`) · File size `2,902,700` bytes (`0x2C4AAC`).
> **Audience:** Firmware researchers, reverse engineers, and developers seeking a complete, byte-accurate technical reference of the KTC M27P6S monitor firmware.
>
> **Safety Legend (used throughout every table):**
> - **`🟢 SAFE`** — Pure read-only (`GET`) or normal, reversible user setting (`SET`).
> - **`🟡 CAUTION`** — Triggers video/HPD re-train, EDID/mode switch, input switch, power state change, Burn-In arming, or resets user preferences.
> - **`🔴 DANGER`** — Can permanently overwrite factory color calibration / 3D LUTs / 1D Gamma / White Balance in SPI flash, corrupt EDID, write arbitrary MMIO registers, trigger USB OTA firmware flashing (`0xDD`), reboot the scaler (`0xCC 0xFB`), unlock Factory/Burn-In modes, or zero panel usage hours. **Never send automatically or blindly.**

---

## Table of Contents

1. [Evidence & Verification Boundary](#1-evidence--verification-boundary)
2. [Hardware Architecture, Multi-Core SoC, `MERGE.bin` & SPI Flash Layout](#2-hardware-architecture-multi-core-soc-mergebin--spi-flash-layout)
3. [Co-Processors: PM51 (8051), `MST9U6_SECU` (HDCP/Crypto) & `DPRX`](#3-co-processors-pm51-8051-mst9u6_secu-hdcpcrypto--dprx)
4. [Complete `UserPref` RAM & 6-Block NVRAM Struct Map (+ Factory Defaults)](#4-complete-userpref-ram--6-block-nvram-struct-map--factory-defaults)
5. [Standard & Vendor DDC/CI VCP Reference — All 106 Codes (`AlignControl`)](#5-standard--vendor-ddcci-vcp-reference--all-106-codes-aligncontrol)
6. [Hidden Protocol #1: `zycolor V5.0.1` Calibration (`VCP 0x81` / `0x82`)](#6-hidden-protocol-1-zycolor-v501-calibration-vcp-0x81--0x82)
7. [Hidden Protocol #2: `VCP 0x7B` KTC Factory Line Command Tunnel](#7-hidden-protocol-2-vcp-0x7b-ktc-factory-line-command-tunnel)
8. [Hidden Protocol #3: Top-Level `DDC_CMD 0xCC` / `0xF0` / `0xF1` (MStar Factory / ISP)](#8-hidden-protocol-3-top-level-ddc_cmd-0xcc--0xf0--0xf1-mstar-factory--isp)
9. [Display Pipeline, Mini-LED, Overdrive, HDR/PQ/CFD, HDMI FRL, DSC, Type-C & Audio](#9-display-pipeline-mini-led-overdrive-hdrpqcfd-hdmi-frl-dsc-type-c--audio)
10. [Complete Parse of All 5 Embedded `SKG27AE` (`U27LGSUQ`) EDIDs](#10-complete-parse-of-all-5-embedded-skg27ae-u27lgsuq-edids)
11. [OSD Engine, 5-Way Joystick Hardware, Hotkeys & Factory Service Menu](#11-osd-engine-5-way-joystick-hardware-hotkeys--factory-service-menu)
12. [Hardware GPIO Pinout, SAR ADC Voltage Sensors & Thermal Telemetry](#12-hardware-gpio-pinout-sar-adc-voltage-sensors--thermal-telemetry)

---

## 1. Evidence & Verification Boundary

Every fact in this document belongs to one of three strictly separated provenance tiers:

1. **Static Firmware Reverse Engineering (`MERGE.bin`, `FW:EUR-1.0.2`):** Byte-exact container parsing, raw-DEFLATE decompression (`zlib.decompressobj(-15)`), BA22 (Beyond Architecture 2 / MStar Aeon-R2) disassembly, jump-table extraction, `UserPref` struct cross-referencing, and EDID decoding on `MERGE.bin` (`2,902,700` bytes). All Virtual Addresses (`0x00200000..0x0059A00F`) refer to the unified HK-R2 RAM image below.
2. **Live Hardware Verification (Minimal Scope):**
   - **Standard VCP Read-Only Probe:** Executed against a physically connected KTC M27P6S (`MONITOR\SKG27AE`, `3840×2160 @ 160 Hz`) via Win32 `dxva2.dll` (`GetVCPFeatureAndVCPFeatureReply` ONLY) with `50 ms` I2C pacing across 97 readable VCP codes. Returned `0xC0262584` (*not supported*) for `VCP 0xF0` (USB Sleep Power), `VCP 0xF8` (AI Crosshair), and `VCP 0xCC` (OSD Language Std), proving those 3 codes were newly added in `EUR-1.0.2`.
   - **Raw I2C `0xCC` Verification:** Read-only `0xCC 0xF1`, `0xCC 0x3A`, and `0xCC 0xA8` (`SC0` `0x0014230E..19` + `SC1` `0x0015230E..17`) plus volatile scaler RAM toggle `0xCC 0xA7` on both `SC_BK23_16` pipes (`0x00142316` left half + `0x00152316` right half: `0x03 ↔ 0x00`, resets on mode change/power cycle) were verified live across NVIDIA NVAPI, AMD ADL2, and Intel IGCL.
3. **Untested Write Paths:** Every `🔴 DANGER` and `🟡 CAUTION` write path (`0x7B`, `0x82`, `0xCC` flash/ISP/register writes outside volatile `SC_BK23_16`, `0xDD`, `0xDA`, `0xE5`, Factory Menu edits) was verified **statically only** and was **never** transmitted to live hardware.

---

## 2. Hardware Architecture, Multi-Core SoC, `MERGE.bin` & SPI Flash Layout

### Hardware Identification

| Property | Observed Value | Evidence Offset (`MERGE.bin` / RAM VA) |
|---|---|---|
| **Monitor Model / Product Code** | `M27P6S` / `27AE` (EDID `SKG27AE` / `U27LGSUQ`) | `0x00311F79`, `0x0048C03E`, `0x0531E0` |
| **Mainboard PCB** | `K270WD-U41400S9` | `MERGE.bin 0x151FE9` (`VA 0x00311F69`) |
| **Open Cell LCD Panel** | `OC:M270QAN07.SXO` (`27.0"`, `60×33 cm`, Mini-LED) | `MERGE.bin 0x15202F` (`VA 0x00311FAF`) |
| **Main Scaler SoC** | MediaTek / MStar **`MT9802QDQT/BG`** (`MST9U6` / `KM4E`) | `MERGE.bin 0x00FF00`, `VA 0x00311F86` |
| **Board SDK Template** | `BD_MSTxxxA_DxxA_S` · Bootloader compiled `Aug 22 2025 16:09:02` (`D32133e`, `MSVC0000S3`, `SBT_YYMMDD00536735000`) | `MERGE.bin 0x008569`, `0x00FF00..0x00FFFB` |
| **DRAM (KGD Integrated)** | DDR3/DDR2 Known-Good-Die (`Nanya2` / `Nanya3` detected via `u8DDRSel`), tested by bootloader MIU BIST | `MERGE.bin 0x0079E3..0x007A15`, `0x008526` |
| **Firmware Build** | **`FW:EUR-1.0.2`** · `SDA2611070015` · `20261120` (`Nov 23 2026 14:29:45`) | `MERGE.bin 0x041280`, `VA 0x00311F52..0x00311F85` |
| **CPU Architecture (4 Cores)** | 1. **HK-R2** (Main Host CPU: 32-bit BA22 / Aeon-R2)<br>2. **PM51** (Standby 8051 MCU)<br>3. **`MST9U6_SECU`** (Security/HDCP R2, compiled `Jul 12 2024`)<br>4. **`DPRX`** (DisplayPort AUX/DPCD R2) | `0x000000`, `0x010000`, `0x2A4B8A`, `0x2B5E20` |

### Exact `MERGE.bin` Container Map (`2,902,700` bytes / `0x2C4AAC`)

Header at `MERGE.bin 0x010000`:
`00040080  00200000  00457553  002975D3  00000000  D1706A09  00000000  00000000  002C4AA8  00010000`
- Flash payload start: `0x00040080`
- Target DRAM load VA: `0x00200000`
- End of compressed payload in file: `0x002975D3` (`payload_end - 0x040080 = 0x257553`, hence `0x00200000 + 0x257553 = 0x00457553`)
- Image total size before trailing 4-byte CRC32: `0x002C4AA8` (CRC32 stored at `0x2C4AA8..0x2C4AAB`)

| File Offset | Size | Target RAM VA | Contents |
|---|---|---|---|
| `0x000000 – 0x00FFFF` | `64 KB` | Boot SRAM / ROM | 1st/2nd-stage BA22 bootloader: MIU/DDR init + Self-Refresh guard + BIST, zlib `0.95P` raw-DEFLATE inflate, Dual-Image A/B CRC32 verification, Version Rollback (`MODE_1` / `MODE_2`), USB Port0/Port1 recovery flasher |
| `0x010000 – 0x04007F` | `192 KB` | PM51 SRAM | Image header (`0x010000`) + **PM51 8051 standby firmware** (standby wakeup monitor, DP/Type-C AUX/DPCD111, DDC/CI `0xD6`, 5-way joystick scan → mailbox `0x5F80`, UART debug console) |
| `0x040080 – 0x1AB8D7` | `1,488,984 B` | `0x00200000 – 0x0036B857` | Uncompressed HK-R2 `.rodata`: 5× `SKG27AE` EDIDs (`0x0531E0..0x0547E0`), DualMode timing table (`0x00299AB8`), OSD `tblMenus` (`0x002D5380`), Factory Menu strings (`0x00311EA0`), DDC capabilities (`0x0031F0B0`), Overdrive strength table (`0x0032EE7C`), OSD proportional fonts, PQ/Gamma/Mini-LED LUTs |
| `0x1AB8D8 – 0x2975CC` | `965,877 B` (deflated) | `0x0036B858 – 0x0059A00F` | **Raw DEFLATE** (`zlib.decompressobj(-15)`) → **`2,287,544` bytes (`0x22E7B8`)** main HK-R2 `.text` (entry aligned at `0x0036C000`) + jump tables + debug strings |
| `0x2975D3 – 0x2B5CAF` | `~124 KB` | SECU R2 SRAM | **`MST9U6_SECU`** security co-processor firmware (HDCP 1.4/2.2 Rx/Tx + SecureStorm AES/SHA) |
| `0x2B5CB0 – 0x2C4AA7` | `~61 KB` | DPRX R2 SRAM | **`DPRX`** DisplayPort co-processor firmware (shared-memory DPCD/AUX handler) |
| `0x2C4AA8 – 0x2C4AAB` | `4 B` | — | Whole-image CRC32 trailer |

### Reproducing the Unified HK-R2 RAM Image (Python)

```python
import zlib

with open("MERGE.bin", "rb") as f:
    merge = f.read()

rodata = merge[0x040080:0x1AB8D8]  # RAM 0x00200000 .. 0x0036B857
text_and_ro = zlib.decompressobj(-15).decompress(merge[0x1AB8D8:0x2975CD])  # RAM 0x0036B858 .. 0x0059A00F
ram_image = rodata + text_and_ro   # Base VA = 0x00200000 (len = 3,776,528 bytes)
```

### SPI NOR Flash Dual-Image Architecture & USB OTA Update Flow

Statically extracted from bootloader (`0x0073FE..0x0077CD`) and `MW_UsbDownload_*` (`0x004A7DFA`, `0x00478B58`, `0x00594349..0x00595A0E`):

- **Dual-Image Slot Offset (`0x004A7E14`):** `g_u32DualImgOffset = 0x00300000` (**3.0 MB** = `3,145,728` bytes per slot).
  - **Slot A (`0x000000 – 0x2FFFFF`):** Primary firmware (`Merge.bin`, max `3,145,728` bytes; `EUR-1.0.2` is `2,902,700` bytes).
  - **Slot B (`0x300000 – 0x5FFFFF`):** Secondary / backup dual-image slot (`Merge2.bin`, max `3,145,728` bytes).
  - **Upper Flash (`0x600000+` on 8 MB SPI NOR):** NVRAM (`UserPref` 6 blocks + isolated Factory ColorTemp block), factory 3D/1D LUTs, HDCP 1.4/2.2 SecureStore keys, Serial Number, and EDID backup.
- **Bootloader Slot Selection & Version Rollback (`0x0073FE..0x00765E`, `0x0045D5F7`):**
  - Compares `1st Date` (`CodeTmie1st`) vs `2nd Date` and runs full CRC32 on both slots (`CRC32 of original merge.bin PASS/FAIL`, `CRC32 of dual image merge.bin PASS/FAIL`).
  - If the newer slot fails CRC32 (`1st Newer Image CRC Error`), automatically falls back (`Start using A` / `Start using B`).
  - Supports user/service **Version Rollback** (`VERSION_ROLLBACK_MODE_1` and `VERSION_ROLLBACK_MODE_2`), controlled by `UserPref+0x02CC..+0x02CF` (`USER_PREF_VERSION_ROLLBACK_ENABLE`, `MODE`, `ENABLE_OLD`, `EXECUTED_FLAG`) with OSD confirmation `DrawVersionRollbackNoticeMenuWindow`.
- **USB OTA Upgrade (`VCP 0xDD = 1` or Factory Menu `MCU Upgrade` → `0x00478B58`):**
  1. Powers USB host port via GPIO `0x0420` / `0x0422` and waits 3 s for enumeration (`MDrv_UsbDeviceConnect`, `USB Port1 is detected`).
  2. Searches FAT root (`_MW_UsbDownload_SearchFileInRoot`) for **`Merge.bin`**, **`Merge2.bin`**, or **`AP.bin`** (`bAPBinFlag`).
  3. Validates `File size <= 0x00300000` (`g_u32DualImgOffset`) and copies file from USB to DRAM (`Copying image from USB to DRAM`).
  4. Disables SPI flash block write-protect (`MDrv_SERFLASH_WriteProtect`, `HAL_SPI_GangBlockLock`), erases target 4KB/64KB blocks (`MDrv_SERFLASH_BlockErase`), writes via `HAL_SERFLASH_Write`, verifies CRC32, and reboots (`system reboot...`).
  5. Note: `MW_UsbDownload` also contains a debug flash-dump routine (`Create usb file:%s OK`, `Dump size too big, size limit:%x`) compiled into the middleware.

### Key HK-R2 RAM Globals & Functions

| Symbol / Role | Virtual Address (VA) | Notes |
|---|---|---|
| `AlignControl()` (Main DDC/CI Dispatcher) | `0x0048DAED – 0x00493500` | Dispatches standard MCCS, all 106 VCPs, `0x81/0x82` (`zycolor`), `0x7B` (KTC factory), `0xCC/0xF0/0xF1` (MStar factory) |
| `MStarFactoryDDC()` (`0xCC/0xF0/0xF1`) | `0x0036D374 → 0x0036C2CA` | 45 subcommands (`0x29..0xFF`), jump table `0x004F95F8`, helper table `0x004F9E0C` |
| `ZyColorDispatcher()` (`VCP 0x81/0x82`) | `0x00498511` | `0x81` → `0x004964A1` (read-only); `0x82` → `0x00496F15` or `0x004960C8` (when `b3==0xFF`) |
| `KtcFactory7B()` (`VCP 0x7B`) | `0x0048C6E8` + `0x0048BC80` | Lock gate `0x005CCB1C`; `0x35 0x1F` unlock → `0x39`/`0x32` commands (`b4 = 0x13..0x48`) |
| `UserPref_ptr` | `[0x0029B702]` | Pointer to active `UserPref` struct (`4,397` B) in RAM |
| `SaveMonitorSetting()` | `0x0047AEA4` | Commits 6 NVRAM blocks (`+0x0059..+0x112C`); `0x0047AECA` separately commits Factory Calibration (`+0x0000..+0x0058`) |
| `Init_MonitorSetting()` (Factory Defaults) | `0x0047B000 – 0x0047B600` | Populates factory default bytes for all `UserPref` fields |
| `CalcFirmwareChecksum()` | `0x0047AE20` | Sums 11 flash blocks (`0..10` via `0x00443D96`) → stores 16-bit checksum at `UserPref+0x02A8..+0x02A9` |
| `DDC_CMD` / `VCP_CODE` / `VCP_PAGE` | `0x0059A276` / `0x0059A268` / `0x0059A269` | Active DDC/CI packet header bytes |
| `ValH` / `ValL(MaxL)` / `CurH` / `CurL` | `0x0059A275` / `0x0059A274` / `0x0059A26E` / `0x0059A26A` | VCP reply/argument registers |
| `DDCBuffer` | `0x0069EF28` | Raw DDC/CI I2C Rx/Tx packet buffer |
| `g_u8MenuPageIndex` / `ItemIndex` | `0x005CF679` / `0x005CF67A` | `6`=`MENU_ROOT`, `0x53`=QuickMenu, `0x59`=USB OTA, `0x80`=BurnIn, `0x81`=FactoryMenu |
| `KeypadButton` / `PrevKey` / `HoldTimer` | `0x005CF826` / `0x005CF825` / `0x005CCB3D` | `0=UP, 1=DOWN, 2=LEFT, 3=RIGHT, 4=CENTER/POWER, 7=NONE` |
| `GPIO_WriteMask(reg, val, mask)` | `0x00438CC9` | Low-level MMIO/GPIO bitfield writer (51 unique register addresses) |

---

## 3. Co-Processors: PM51 (8051), `MST9U6_SECU` (HDCP/Crypto) & `DPRX`

### 3.1 PM51 Standby MCU (8051 Core, `MERGE.bin 0x010000 – 0x04007F`)

Runs continuously while the main HK-R2 scaler core and DRAM are powered down or in self-refresh:

- **Clock & Power Management:** Dynamically scales between `XTAL`, `FRO24`, `RCOSC`, and `SLOW CLOCK` (`24 MHz / (DIV + 1)`, `DIV = 0..31`). Puts integrated DRAM into self-refresh (`MIU_EnterSelfRefresh` / `MIU_EnterSelfRefresh2`), backs up DQS timing (`msAutoDQSBackup`), and performs safe reset/handoff back to HK-R2 (`51 -> R2`, `ePM_ENTER_PM, 51 Reset R2`).
- **Standby Wakeup Triggers (`msPM_WaitingEvent`, `ucWakeupStatus`):**
  - **DisplayPort & USB-C:** `AUXN` activity, Squelch (`SQ`), Target Swing, `DPCD 0x111` (both DP & Type-C), `DownReq` / `UpReply` MST/AUX messages, `108 wake up`, Aux PN Swap.
  - **HDMI:** `SCDC_DET_0..2`, `DVI_CLK_DET_0..2`, `SQH_DET_0..2`.
  - **DDC/CI Power Wake:** Monitors `VCP 0xD6` directly in standby (`**DDCCI ACT D6 01 wake up`, `D6 04`, `D6 05` on DPRx/System IDs).
  - **Physical Joystick & Factory Flag:** Scans the 5-way joystick and publishes button bits to shared mailbox **`0x5F80`**; tracks `ePMSTS_FACTORY_ACT` for power-on Factory Mode entry.
- **Standby DDC/CI Identity (`MERGE.bin 0x011D5F`):** PM51 holds its own fallback MCCS 2.1 capabilities string (`MStar_01`) so hosts can still query basic power/input capabilities while HK-R2 is asleep.
- **PM51 UART Debug Console (`MERGE.bin 0x010912..0x010953`):** Built-in `<Debug>` / `<Free>` interactive register & I2C read/write console (`w I2C 0x%x`, `w [0x%x]=`, `I2C 0x%x`).

### 3.2 `MST9U6_SECU` Security Co-Processor (BA22 R2, `MERGE.bin 0x2975D3 – 0x2B5CAF`)

Compiled `Jul 12 2024` (`MStar_MST9U4-V10`), executes in hardware-isolated secure DRAM/IMI SRAM (`DramSecuRange Set Special mode`, traps `non-secure client access secure range!!!!`):

- **Crypto Engine (`SecureStorm`):** Hardware-accelerated AES (with HW key slot `SecureStorm Using HW Key`), SHA-1, SHA-256, and HMAC-SHA256 (`Calculate AES/SHA-1/SHA256/HMAC-SHA256`), validating keys sealed with magic `MSTAR_SECURE_STORE_FILE_MAGIC_ID`.
- **HDCP 1.4 & 2.2 Rx/Tx Protocol Stack:** Complete mailbox-driven (`HDCPMBX_GetCmd`, `EN_HDCPMBX_CC_LOAD_HDCP2X_RX_KEY_WITH_CUSTOMIZE_KEY`, `EN_HDCPMBX_CC_SECU_POWER_DOWN`) implementation of `AKE_Init`, `VerifyCert`, `ProcessEkhKm`, `ProcessDkey`, `ComputeKh/H/L/V/M`, `LCInit`, `AKESendPairingInfo`, `RepAuthStreamMsg/Ready`, `Hdcp1xTxCompareVPrime`, and `Hdcp2xFillCipherKey`.

### 3.3 `DPRX` DisplayPort Co-Processor (BA22 R2, `MERGE.bin 0x2B5CB0 – 0x2C4AA8`)

Dedicated DisplayPort controller communicating with HK-R2 via shared memory (`Enable ShareMemory plus offset`, `check releaseMCU flag`, `HK get ack`):

- Manages both PM-domain and Non-PM-domain DPCD AUX transactions (`[DPRXAUX%d] MCU READ/WRITE PM/NPM DPCD`) with idle arbitration, relieving HK-R2 of strict DP 1.4 / Type-C Alt-Mode AUX timing deadlines.

---

## 4. Complete `UserPref` RAM & 6-Block NVRAM Struct Map (+ Factory Defaults)

`UserPref` is a `4,397`-byte (`0x112D`) RAM structure pointed to by `[0x0029B702]`. A total of **366 distinct offsets** are accessed across the firmware.

### NVRAM Persistence Architecture (`SaveMonitorSetting` @ `0x0047AEA4` — 6 User Blocks + 1 Isolated Factory Block)

Crucially, **Factory Calibration (`+0x0000..+0x0058`) is physically isolated** from user settings (`SaveMonitorSetting` never touches it; only `0x0047AECA` writes `+0x0000..+0x0058`):

| NVRAM Block | Offset Range | Size | Saver Function | Contents |
|---|---|---|---|---|
| **Block 0 (Factory)** | `0x0000 – 0x0058` | `89 B` | `0x0047AECA` (Factory only!) | Factory ColorTemp Gains/Offsets (`6500K/7500K/9300K/Preset/User`), ADC calibration |
| **Block 1 (System)** | `0x0059 – 0x02D1` | `633 B` (`0x279`) | `0x0047AE99` | `MonitorFlags`, Input Port, DSC, HDR, Adaptive-Sync, DCR, Overdrive, Panel Hours, Picture Preset, Crosshair/AI Crosshair, DualMode, Hotkeys, Checksum, SN, Local Dimming, RGB Ambient, KVM, USB Sleep, OSD Rotate, Version Rollback |
| **Block 2 (Color)** | `0x02D2 – 0x08A9` | `1,496 B` (`0x5D8`) | `0x0047AE8D` | Per-port/per-color-mode Contrast, ColorTemp, User RGB, Gamma, 6-Axis Hue, 6-Axis Saturation, 6-Axis Luminance |
| **Block 3 (Sharpness)** | `0x08AA – 0x08ED` | `68 B` (`0x44`) | `0x0047AE82` | Per-input Sharpness & PQ parameters |
| **Block 4 (Ext Cal)** | `0x08EE – 0x0D03` | `1,046 B` (`0x416`) | `0x0047AE6C` | Extended factory/mode calibration arrays |
| **Block 5 (Ext Mode)** | `0x0D04 – 0x1123` | `1,056 B` (`0x420`) | `0x0047AE60` | Extended per-mode/per-preset tables |
| **Block 6 (OSD)** | `0x1124 – 0x112C` | `9 B` (`0x09`) | `0x0047AE78` | OSD Language, Transparency, HPos, VPos, Style |

### `MonitorFlags` 16-Bit Bitfield (`UserPref+0x0059..+0x005A`)

| Bit | Mask | Meaning | Notes |
|---|---|---|---|
| Bit 0 | `0x0001` | `PowerOnFlag` | Active power state |
| Bit 1 | `0x0002` | **`FactoryModeFlag`** | Set by power-on hold DOWN (`0x08`) or `VCP 0x7B 0x35 0x1F` unlock |
| Bit 2 | `0x0004` | **`BurninModeFlag`** | Arms auto Burn-In (`Page 0x80`) on no-signal |
| Bit 6 | `0x0040` | `DDCCIEnableFlag` | Enables DDC/CI communication |
| Bit 7 | `0x0080` | `ProductModeFlag` | Factory production line mode |
| Bit 8 | `0x0100` | `UserMode / OSDLockFlag` | Checked by QuickMenu & 10s hold |
| Bit 9 | `0x0200` | `OverDriveEnableFlag` | Global OD enable |
| Bit 14 | `0x4000` | `OSDRotateFlag` | OSD rotation active flag |

### Key Mapped `UserPref` Offsets & Factory Defaults (`Init_MonitorSetting` @ `0x0047B000`)

| Offset | Factory Default | Access (R/W) | Field / Meaning | Linked VCP / Protocol |
|---|---|---|---|---|
| `+0x0016..+0x0018` | Factory Cal | 18/5 | Factory Native/6500K R/G/B Gain | `zycolor 0x82 0x66`, Factory Menu |
| `+0x001B..+0x001D` | Factory Cal | 13/5 | Factory 7500K R/G/B Gain | `zycolor 0x82 0x66`, Factory Menu |
| `+0x0020..+0x0022` | Factory Cal | 14/5 | Factory 9300K R/G/B Gain | Factory Menu |
| `+0x0025..+0x0027` | Factory Cal | 13/5 | Factory Preset/User R/G/B Gain | Factory Menu |
| `+0x0059..+0x005A` | PowerOn/DDC | 76/12 | `MonitorFlags` (16-bit, see above) | `0x7B`, Factory Key |
| `+0x0061` | Input | 133/12 | Active Input Source Index (per port) | `0x60`, `0xCC 0x8C` |
| `+0x0082..+0x0083` | `1` (On) | 12/5 | **DSC Enable** (per port) | **`0xDA`** (writable in `1.0.2`) |
| `+0x00A4` | `50` | 17/10 | Audio Volume (`0..100`) | `0x62` / `0x63` |
| `+0x00A7` | `0` | 27/7 | Audio Mute (`0=Unmuted, 1=Muted`) | `0x8D` |
| `+0x00AF` | `0` (Full) | 39/4 | Aspect Ratio (`0=Full, 1=16:9, 2=4:3, 3=24.5", 4=Native`) | `0xDB` |
| `+0x00C7` | `0` | 9/4 | Port Mode / Orientation Stub Flag | `0x82` GET, `0x84`, `0xAA` |
| `+0x00CB` | `2` (Med) | 17/9 | Overdrive Response Time (`0..5`) | `0xE0` |
| `+0x00CE` | `0` (Off) | 32/5 | Adaptive-Sync / FreeSync / VRR (`0..1`) | `0xCF` (and `0xED` mirror) |
| `+0x00CF` | `0/1` | 71/8 | HDR Mode (`0..5`) | `0xE9` |
| `+0x00D1` | `0` (Off) | 19/9 | **DCR (Dynamic Contrast Ratio)** (`0..1`) | **`0xF3`** |
| `+0x00E1` | `0` (Off) | 13/4 | Low Input Lag (`0..1`) | `0xE2` |
| `+0x00E3` | Active Port | 1499/11 | Active Port Index (base index for per-port arrays!) | Used everywhere |
| `+0x00FA` | `15` (s) | 6/5 | OSD Timeout (`5..60` sec) | `0x3F` |
| `+0x00FB..+0x00FE` | `0` | 5/3 | **Panel Usage Time** (Hours/Minutes 32-bit counter) | `0xC0` (read), `0x7B 0x40` (zero!) |
| `+0x0100` | `17` (or `100` per mode) | 26/11 | Brightness (`0..100`, indexed by port/mode) | `0x10`, `zycolor 0x02` |
| `+0x010B` | `0` (Native) | 794/35 | **Professional Color Space** (`0=Native, 1=sRGB, 2=DCI-P3, ...`) | `0xF1`, `0x7B 0x48`, `zycolor 0x31` |
| `+0x0149..+0x014A` | `0` (4K) | 49/4 | **Dual Mode** (`0=4K 160Hz, 1=FHD 320Hz, 2=24.5" 3520×1960`) | `0xE5` |
| `+0x014C` | `0` | 19/10 | Game Timer (`0..6`; Player 1–3 mirror at `+0x0212`) | `0xAF` |
| `+0x014F` | `0` | 13/10 | **AI Crosshair** (`0..2`; Player 1–3 mirror at `+0x0210`) | **`0xF8`** (NEW in `1.0.2`) |
| `+0x0150` | `0` | 22/10 | Crosshair (`0..8`; Player 1–3 mirror at `+0x020F`) | `0xD8` |
| `+0x0151` | `0` | 11/10 | FPS Counter (`0..1`; Player 1–3 mirror at `+0x0213`) | `0xE4` |
| `+0x0153` | `1` | 11/4 | Power LED Indicator (`0/1`) | `0xEA` |
| `+0x0154` | `0` | 34/4 | Dynamic Clarity / MPRT (`0..2`) | `0xE1` |
| `+0x0155` | `0` | 263/18 | Picture Preset Mode (`1..11`; `6..8` = Player 1/2/3) | `0xDC` |
| `+0x020E` | `0` | — | Low Blue Light (`0..100`, step 25) | `0xFB` |
| `+0x02A3..+0x02A5` | `4, 5, 13` | 11/3 | **Joystick Hotkey Bindings** (3 customizable directions, `1..13`) | OSD-only |
| `+0x02A6..+0x02BA` | `0` / Cal | 11/8 | Flash Calibration / LUT transfer metadata (`zycolor`) | `zycolor 0x1E..0x21, 0x53..0x54` |
| `+0x02A8..+0x02A9` | Dynamic | 3/2 | **16-bit Firmware Checksum** (sum of flash blocks `0..10`) | `0x7B 0x3C`, Factory Menu |
| `+0x02AB..+0x02BC` | `0` | 2/3 | **Monitor Serial Number (`SN`, 14 bytes)** (`+0x02BD` = valid flag) | `0x7B 0x34/0x3D/0x3E`, Factory Menu |
| `+0x02BE` | `0` (Off) | 21/15 | **Local Dimming** (`0=Off, 1=Auto, 2=Standard, 3=High, 4=Low`) | `0xF4`, `zycolor 0x47` |
| `+0x02C5..+0x02C6` | `1, 1` | 19/7 | RGB Ambient Light Mode (`0..9`) & sub-state | `0xD1` |
| `+0x02C7` | `0` | 17/5 | KVM Switch (`0=Off, 1=Auto, 2=USB-B, 3=Type-C`) | `0xD9` |
| `+0x02C9` | `0` | 10/4 | **USB Sleep Power** (`0..2`) | **`0xF0`** (NEW in `1.0.2`) |
| `+0x02CB` | `0` (0°) | 8/2 | **OSD Rotation** (`0=0°, 1=90°, 2=180°, 3=270°`) | OSD-only |
| `+0x02CC..+0x02CF` | `0,0,0,0` | 8/3 | Version Rollback (`ENABLE`, `MODE`, `ENABLE_OLD`, `EXECUTED_FLAG`) | Bootloader / OSD |
| `+0x02D2` | `50` | 11/0 | Contrast (`0..100`, indexed by port/color mode) | `0x12`, `zycolor 0x32` |
| `+0x02D6` | `5` | 15/5 | Color Temperature Preset (`1=Warm, 2=Normal, 3=Cool, 4=User, 5=Native`) | `0x14`, `zycolor 0x2F` |
| `+0x02D7..+0x02D9` | `50, 50, 50` | 17/4 | User R / G / B Gain (`0..100`; internal `0x80` = `50`) | `0x16/18/1A`, `0x6C/6E/70`, `0x0A` reset |
| `+0x02DA` | `3` (2.2) | 4/1 | Gamma (`0..4`) | `0x72`, `zycolor 0x07` |
| `+0x02DD..+0x02E2` | `50` × 6 | 5/4 | **6-Axis Hue** (R, Y, G, C, B, M; `0..100`) | `0x9B..0xA0`, `0xEC` reset, `zycolor 0x03` |
| `+0x02E3..+0x02E8` | `50` × 6 | 10/9 | **6-Axis Saturation** (R, Y, G, C, B, M; `0..100`) | `0x59..0x5E`, `0xCE` reset, `zycolor 0x04` |
| `+0x02E9..+0x02EE` | `50` × 6 | 1/2 | **6-Axis Luminance** (R, Y, G, C, B, M; `0..100`) | **`zycolor 0x05` / `0x41` ONLY** (not in standard VCP!) |
| `+0x08AB` | `5` | 14/6 | Sharpness (`0..10`, per input) | `0x87` |
| `+0x1124` | `2` (EN) | 713/7 | OSD Language (`1..14`) | `0x68` (W: 1/2/13), `0xCB` (R: 1..14) |
| `+0x1126` | `2` | 18/5 | OSD Transparency (`0..5`) | `0xA7` |
| `+0x112A..+0x112B` | `100, 0` | 17/4 | OSD Horizontal / Vertical Position (`0..100`) | `0x90`, `0xAD` |
| `+0x112C` | `3` | 8/4 | OSD Style (`0..4`) | `0xBE` |

---

## 5. Standard & Vendor DDC/CI VCP Reference — All 106 Codes (`AlignControl`)

### Advertised DDC/CI Capabilities String (`MERGE.bin 0x15F0B0`, VA `0x0031F0B0`)

```text
(prot(monitor)type(lcd)MStarcmds(01 02 03 07 0C E3 F3)vcp(02 04 05 08 10 12 14(04 05 06 08 0B) 16 18 1A 52 59 5A 5B 5C 5D 5E 60( 11 12 0F 10) 62 6C 6E 70 72(05 00 FB 00 50 64 78 8C) 7C 82 84 8A 8D 90 9B 9C 9D 9E 9F A0 AA(01 02) AC AE B2 B6 C6 C8 C9 CC(01 02 0D) D6(01 04 05) DC(00 03 05) DF FD)mccs_ver(2.2)mswhql(1))
```

> **Quirk:** The string advertises only 46 VCP codes, while `AlignControl()` (`0x0048DAED`) actually implements **106 VCP codes** + 3 hidden protocols (`0x81/0x82`, `0x7B`, top-level `0xCC/0xF0/0xF1`). On the live monitor over DisplayPort, Win32 `GetCapabilitiesStringLength` returned `0xC0262589` (*invalid command field*).

### Complete Master Table of All 106 VCP Codes

| Hex | Dec | Access | Safety | `UserPref` / Target | Live Probe (`SKG27AE` `1.0.1`) | Name & Exact Firmware Behavior (`EUR-1.0.2`) |
|---|---|---|---|---|---|---|
| `0x02` | 2 | R/W | 🟢 SAFE | `0x0059A079` | `cur=1, max=2` | **New Control Value** (MCCS change flag) |
| `0x04` | 4 | R/W | 🔴 DANGER | `0x00488DC3` | `FAIL 0xC0262589` | **Restore Factory Defaults** — Write `1` resets all user settings & NVRAM |
| `0x05` | 5 | R/W | 🟡 CAUTION | `0x0043351D/C3` | `cur=0, max=1` | **Restore Brightness & Contrast** — Write `1` resets Brightness/Contrast |
| `0x06` | 6 | R/W | 🟡 CAUTION | `0x0048B0CE` | `cur=0, max=255` | **Restore Geometry** (legacy MCCS stub/reset) |
| `0x08` | 8 | R/W | 🟡 CAUTION | `0x00458A49` | `cur=0, max=255` | **Restore Color Defaults** — Write `1` resets color settings |
| **`0x0A`** | **10** | **-W** | 🟢 SAFE | `+0x02D7..+0x02D9` | — *(W-only)* | **1-Shot Reset User RGB** — Write `1` resets User R/G/B gains (`50/50/50`) in one call |
| `0x0B` | 11 | R- | 🟢 SAFE | `0x002EB935` | `cur=0, max=1500` | **Color Temp Increment** (MCCS standard) |
| `0x0C` | 12 | R/W | 🟢 SAFE | `+0x00A4/+0x00A7` | `cur=2, max=255` | **Color Temp Request** (MCCS standard) |
| `0x10` | 16 | R/W | 🟢 SAFE | `+0x0100[port]` | `cur=25, max=100` | **Brightness** (`0..100`) |
| `0x12` | 18 | R/W | 🟢 SAFE | `+0x02D2[mode]` | `cur=50, max=100` | **Contrast** (`0..100`) |
| `0x14` | 20 | R/W | 🟢 SAFE | `+0x02D6[mode]` | `cur=5, max=5` | **Color Temperature Preset** (`1=Warm, 2=Normal, 3=Cool, 4=User, 5=Native`) |
| `0x16` | 22 | R/W | 🟢 SAFE | `+0x02D7` | `cur=50, max=100` | **User Red Gain** (`0..100`) |
| `0x18` | 24 | R/W | 🟢 SAFE | `+0x02D8` | `cur=50, max=100` | **User Green Gain** (`0..100`) |
| `0x1A` | 26 | R/W | 🟢 SAFE | `+0x02D9` | `cur=50, max=100` | **User Blue Gain** (`0..100`) |
| `0x1E` | 30 | R/W | 🟡 CAUTION | `0x0048B8A7` | `cur=0, max=2` | **Auto Setup** (legacy analog stub) |
| `0x20` | 32 | R/W | 🟡 CAUTION | `0x0048471D` | `cur=0, max=100` | **Horizontal Position** (legacy analog) |
| `0x22` | 34 | R- | 🟢 SAFE | Timing struct | `cur=3840, max=65535` | **Active Horizontal Resolution (px)** |
| `0x2E` | 46 | R/W | 🟢 SAFE | `UserPref` | `cur=50, max=10` | **Black Equalize** (`0..100`; FW quirk: `max` reports `10`) |
| `0x30` | 48 | R/W | 🟡 CAUTION | `0x004898C5` | `cur=0, max=100` | **Vertical Position** (legacy analog) |
| `0x32` | 50 | R- | 🟢 SAFE | Timing struct | `cur=2160, max=65535` | **Active Vertical Resolution (px)** |
| `0x37` | 55 | -W | 🟡 CAUTION | `0x005A72C4` | — *(W-only)* | **Internal Write** (checks `MonitorFlags` bit 0, clears `0x005A72C4`) |
| `0x3E` | 62 | R/W | 🟡 CAUTION | `0x004898C5` | `cur=50, max=100` | **Clock Phase** (legacy analog) |
| `0x3F` | 63 | R/W | 🟢 SAFE | `+0x00FA` | `cur=60, max=60` | **OSD Timeout** (`5..60` seconds) |
| `0x52` | 82 | R- | 🟢 SAFE | `0x0069F778` | `FAIL 0xC0262589` | **Active Control** (MCCS changed-VCP FIFO) |
| `0x59` | 89 | R/W | 🟢 SAFE | `+0x02E3` | `cur=50, max=100` | **6-Axis Saturation: Red** (`0..100`) |
| `0x5A` | 90 | R/W | 🟢 SAFE | `+0x02E4` | `cur=50, max=100` | **6-Axis Saturation: Yellow** (`0..100`) |
| `0x5B` | 91 | R/W | 🟢 SAFE | `+0x02E5` | `cur=50, max=100` | **6-Axis Saturation: Green** (`0..100`) |
| `0x5C` | 92 | R/W | 🟢 SAFE | `+0x02E6` | `cur=50, max=100` | **6-Axis Saturation: Cyan** (`0..100`) |
| `0x5D` | 93 | R/W | 🟢 SAFE | `+0x02E7` | `cur=50, max=100` | **6-Axis Saturation: Blue** (`0..100`) |
| `0x5E` | 94 | R/W | 🟢 SAFE | `+0x02E8` | `cur=50, max=100` | **6-Axis Saturation: Magenta** (`0..100`) |
| `0x60` | 96 | R/W | 🔴 BUGGY (SET) | `0x0043AEC4` | `cur=15 (DP), max=14` | **Input Source** — `0x0F`(15)=DP, **`0x10`(16)=Type-C**, `0x11`(17)=HDMI1, `0x12`(18)=HDMI2 (no `0`/`Auto`). **3 static FW bugs in `SET` (`0x00490C27`, even in `1.0.2`):** (1) runs 16-port reset `0x00437487()` before validating code; (2) skips OSD teardown (`0x0047CB46`/`0x0037B577`), `+0x0061` update & `0x005CF821 |= 0x011C` flags (`0x004853AF`); (3) passes port `3` for HDMI 2 (`0x12`), whereas `0x7B 0x45` (`0x0048C229`) maps HDMI 2 to `4`. |
| `0x62` | 98 | R/W | 🟢 SAFE | `0x0047CAF7/D136` | `cur=0, max=100` | **Audio Speaker Volume (Standard MCCS)** (`0..100`) |
| `0x63` | 99 | R/W | 🟢 SAFE | `+0x00A4/+0x00A7` | `cur=0, max=100` | **Audio Volume (KTC)** (`0..100`) |
| `0x64` | 100 | -W | 🟡 CAUTION | `0x00432A96` | — *(W-only)* | **Internal Write Handler** (`0x005B72C4` & `DDCBuffer`) |
| `0x68` | 104 | R/W | 🟢 SAFE | `+0x1124` | `cur=2, max=0` | **OSD Language Write** — Accepts only `1`=Chinese, `2`=English, `13`=Portuguese |
| `0x6C` | 108 | R/W | 🟢 SAFE | `+0x02D7` | `cur=50, max=100` | **Video Black Level: Red** (`0..100`, aliases User R) |
| `0x6E` | 110 | R/W | 🟢 SAFE | `+0x02D8` | `cur=50, max=100` | **Video Black Level: Green** (`0..100`, aliases User G) |
| `0x70` | 112 | R/W | 🟢 SAFE | `+0x02D9` | `cur=50, max=100` | **Video Black Level: Blue** (`0..100`, aliases User B) |
| `0x72` | 114 | R/W | 🟢 SAFE | `+0x02DA` | `cur=3, max=4` | **Gamma** (`0..4`; `1=1.8, 2=2.0, 3=2.2, 4=2.4`) |
| **`0x7B`** | **123** | **-W** | **🔴 DANGER** | **`0x0048C6E8`** | — *(W-only)* | **HIDDEN KTC Factory Command Tunnel** — See [Section 7](#7-hidden-protocol-2-vcp-0x7b-ktc-factory-line-command-tunnel) |
| `0x7C` | 124 | R/W | 🟡 CAUTION | `0x003D337B` | `cur=160, max=65535` | **Live Panel Refresh Rate (Hz)** — GET returns integer Hz (`160`); SET calls `0x0047D136` (untested) |
| **`0x81`** | **129** | **R-** | 🟢 SAFE | **`0x004964A1`** | — *(skipped)* | **HIDDEN `zycolor V5.0.1` GET** (38 read-only calibration queries) — See [Section 6](#6-hidden-protocol-1-zycolor-v501-calibration-vcp-0x81--0x82) |
| **`0x82`** | **130** | **R/W** | **🔴 DANGER (SET)** | **`0x00496F15`** | `FAIL 0xC0262585` | **GET:** checks `+0x00C7 == 4`. **SET (`🔴 DANGER`):** **`zycolor V5.0.1` SET** (59+11 commands writing 3D/1D LUTs & EEPROM!) — See [Section 6](#6-hidden-protocol-1-zycolor-v501-calibration-vcp-0x81--0x82) |
| `0x84` | 132 | R- | 🟢 SAFE | `+0x00C7[port]` | `cur=0, max=1` | **Port Mode Flag (`+0x00C7 == 5`)** |
| `0x87` | 135 | R/W | 🟢 SAFE | `+0x08AB[port]` | `cur=5, max=10` | **Sharpness** (`0..10`) |
| `0x8A` | 138 | R- | 🟢 SAFE | `0x0047C10E` | `cur=50, max=100` | **Color Saturation (Global)** (`0..100`) |
| `0x8D` | 141 | R/W | 🟢 SAFE | `+0x00A7` | `cur=0, max=1` | **Audio Mute** (`0=Unmuted, 1=Muted`) |
| `0x90` | 144 | R/W | 🟢 SAFE | `+0x112A` | `cur=100, max=100` | **OSD Horizontal Position** (`0..100`) |
| `0x9B` | 155 | R/W | 🟢 SAFE | `+0x02DD` | `cur=50, max=100` | **6-Axis Hue: Red** (`0..100`) |
| `0x9C` | 156 | R/W | 🟢 SAFE | `+0x02DE` | `cur=50, max=100` | **6-Axis Hue: Yellow** (`0..100`) |
| `0x9D` | 157 | R/W | 🟢 SAFE | `+0x02DF` | `cur=50, max=100` | **6-Axis Hue: Green** (`0..100`) |
| `0x9E` | 158 | R/W | 🟢 SAFE | `+0x02E0` | `cur=50, max=100` | **6-Axis Hue: Cyan** (`0..100`) |
| `0x9F` | 159 | R/W | 🟢 SAFE | `+0x02E1` | `cur=50, max=100` | **6-Axis Hue: Blue** (`0..100`) |
| `0xA0` | 160 | R/W | 🟢 SAFE | `+0x02E2` | `cur=50, max=100` | **6-Axis Hue: Magenta** (`0..100`) |
| `0xA7` | 167 | R/W | 🟢 SAFE | `+0x1126` | `cur=2, max=5` | **OSD Transparency** (`0..5`) |
| `0xA8` | 168 | R- | 🟢 SAFE | `0x0059A091` | `cur=0, max=3` | **Sync Type / Port Flag** |
| `0xAA` | 170 | R- | 🟢 SAFE | `+0x00C7[port]` | `cur=1, max=255` | **Screen Orientation (Read-Only Stub)** — Does NOT touch OSD Rotation (`+0x02CB`) |
| `0xAC` | 172 | R- | 🟢 SAFE | Timing struct | `cur=25220, max=5` | **Horizontal Frequency** (HW telemetry) |
| `0xAD` | 173 | R/W | 🟢 SAFE | `+0x112B` | `cur=0, max=100` | **OSD Vertical Position** (`0..100`) |
| `0xAE` | 174 | R- | 🟢 SAFE | Timing struct | `cur=16034, max=0` | **Vertical Frequency × 100** (`16034` = `160.34 Hz`) |
| `0xAF` | 175 | R/W | 🟢 SAFE | `+0x014C` / `+0x0212` | `cur=0, max=6` | **Game Timer** (`0=Off, 1..6` presets; per-preset in Player 1–3) |
| `0xB2` | 178 | R- | 🟢 SAFE | Constant | `cur=1, max=8` | **Sub-Pixel Layout** (`1` = RGB Vertical Stripe) |
| `0xB4` | 180 | R- | 🟢 SAFE | Constant | `cur=1, max=2` | **Source Timing Mode** |
| `0xB6` | 182 | R- | 🟢 SAFE | Constant | `cur=3, max=5` | **Display Technology** (`3` = LCD Active Matrix) |
| `0xBD` | 189 | R- | 🟢 SAFE | Constant (`0x00493433`) | `cur=100, max=0xF82F` | **KTC Device ID** (`cur=100`, `max=0xF82F`) |
| `0xBE` | 190 | R/W | 🟢 SAFE | `+0x112C` | `cur=2, max=4` | **OSD Style** (`0..4`) |
| `0xC0` | 192 | R- | 🟢 SAFE | `+0x00FB..+0x00FE` | `cur=<hours>, max=65535` | **Display Usage Time** (total panel operating hours) |
| `0xC6` | 198 | R- | 🟢 SAFE | Constant (`0x00491E6D`) | `cur=0x45CC, max=65535` | **Application Enable Key** (`0x45CC` = `17868`) |
| `0xC8` | 200 | R- | 🟢 SAFE | Constant (`0x00491FBD`) | `cur=0x5605, max=0` | **Display Controller Type** (`0x56` = MStar/MediaTek, `0x05`) |
| `0xC9` | 201 | R- | 🟢 SAFE | `0x0031F16E` | `cur=0, max=65535` | **Display Firmware Level** |
| `0xCA` | 202 | R/W | 🟢 SAFE | Stub (`0x00491FD5`) | `cur=0, max=2` | **OSD Control / Lock (No-Op Stub)** — `EUR-1.0.2` GET returns `max=2, cur=1`; SET is no-op |
| `0xCB` | 203 | R/W | 🟢 SAFE | `+0x1124` | `cur=1, max=14` | **OSD Language Read** (`1..14`; SET only `0/1/2` internal) |
| **`0xCC`** | **204** | **R-** | 🟢 SAFE | Constant (`0x004932BB`) | **`Not supported (1.0.1)`** | **OSD Language Std (NEW in `EUR-1.0.2`)** — Returns `max=6, cur=6` |
| **`0xCE`** | **206** | **-W** | 🟢 SAFE | `+0x02E3..+0x02E8` | — *(W-only)* | **1-Shot Reset 6-Axis Saturation** — Write `1` resets all 6 channels to `50` |
| `0xCF` | 207 | R/W | 🟡 CAUTION | `+0x00CE` | `cur=0, max=1` | **Adaptive-Sync / FreeSync / VRR** (`0=Off, 1=On`; triggers video re-sync) |
| `0xD1` | 209 | R/W | 🟢 SAFE | `+0x02C5` / `+0x02C6` | `cur=0, max=9` | **RGB Ambient Light** (`0=Off, 1=Breathing, 2..8=Colors, 9=Rainbow`) |
| `0xD6` | 214 | R/W | 🟡 CAUTION | PM51 / `0x005CCB35` | `cur=1, max=255` | **Power Mode** (`1=On, 4=Standby, 5=Off`; monitored by PM51 during sleep) |
| `0xD8` | 216 | R/W | 🟢 SAFE | `+0x0150` / `+0x020F` | `cur=0, max=8` | **Crosshair** (`0=Off, 1..8`; writing `0` auto-clears `0xF8` AI Crosshair!) |
| `0xD9` | 217 | R/W | 🟡 CAUTION | `+0x02C7` | `cur=1, max=3` | **KVM Switch** (`0=Off, 1=Auto, 2=USB-B, 3=Type-C`) |
| **`0xDA`** | **218** | **R/W** | 🟡 CAUTION | `+0x0082/+0x0083` | `cur=1, max=0` | **DSC (Display Stream Compression)** — `0=Off, 1=On`. **Writable in `EUR-1.0.2` (`0x00491FF7`)!** Saves EEPROM, updates DPCD, toggles HPD! |
| `0xDB` | 219 | R/W | 🟡 CAUTION | `+0x00AF[port]` | `FAIL 0xC0262589` | **Aspect Ratio** (`0=Full, 1=16:9, 2=4:3`, plus `24.5"` & `Native` paths) |
| `0xDC` | 220 | R/W | 🟢 SAFE | `+0x0155` | `cur=1, max=11` | **Picture Preset Mode** (`1..11`; `6..8` = Player 1/2/3 with per-preset gaming fields) |
| **`0xDD`** | **221** | **R/W** | **🔴 DANGER (SET)** | `0x00490F18 → 0x00478B58` | `cur=1, max=1` | **USB OTA Firmware Upgrade** — GET harmless (`cur=1, max=1`). **SET `1` powers USB GPIO `0x0420/0x0422`, waits 3 s, and starts USB firmware flash!** |
| `0xDE` | 222 | -W | 🔴 DANGER | `0x003D7D2C/0043A20E` | — *(W-only)* | **Internal Pipeline / Port Reset** (untested) |
| `0xDF` | 223 | R- | 🟢 SAFE | `0x0031F16E` | `FAIL 0xC0262589` | **VCP Version** (`0x0202` = MCCS 2.2) |
| `0xE0` | 224 | R/W | 🟢 SAFE | `+0x00CB` / `+0x0211` | `cur=2, max=5` | **Overdrive (Response Time)** (`0..5`; auto-selects 4K vs DualMode LUT) |
| `0xE1` | 225 | R/W | 🟢 SAFE | `+0x0154` | `cur=0, max=2` | **Dynamic Clarity / MPRT** (`0..2`) |
| `0xE2` | 226 | R/W | 🟢 SAFE | `+0x00E1` | `cur=1, max=1` | **Low Input Lag** (`0=Off, 1=On`) |
| `0xE3` | 227 | R- | 🟢 SAFE | `0x0059A091` | `cur=0, max=1` | **Port / Timing Status Flag** (`0..1`) |
| `0xE4` | 228 | R/W | 🟢 SAFE | `+0x0151` / `+0x0213` | `cur=0, max=1` | **FPS Counter** (`0=Off, 1=On`) |
| `0xE5` | 229 | R/W | 🟡 CAUTION | `+0x0149` / `+0x014A` | `cur=0, max=2` | **Dual Mode** (`0=4K 160Hz, 1=FHD 320Hz, 2=Hidden 24.5" 3520×1960 Crop EDID!`). Switches EDID + HPD. |
| `0xE9` | 233 | R/W | 🟢 SAFE | `+0x00CF` | `cur=1, max=5` | **HDR Mode** (`0=Off, 1=DisplayHDR/Auto, 2=HDR Game, 3=HDR Cinema, 4=HDR 600/Std, 5=...`) |
| `0xEA` | 234 | R/W | 🟢 SAFE | `+0x0153` | `cur=0, max=1` | **Power LED Indicator** (`0=On/Auto, 1=Off`) |
| **`0xEC`** | **236** | **-W** | 🟢 SAFE | `+0x02DD..+0x02E2` | — *(W-only)* | **1-Shot Reset 6-Axis Hue** — Write `1` resets all 6 channels to `50` |
| `0xED` | 237 | R- | 🟢 SAFE | `+0x00CE` | `cur=0, max=1` | **Adaptive-Sync Flag Mirror** (reads `+0x00CE`, NOT Smart Uniformity) |
| **`0xEF`** | **239** | **R-** | 🟢 SAFE | Constant (`0x0049064A`) | **`cur=0, max=0x55CC`** | **KTC Firmware Signature Ping** — Always returns `max=0x55CC` (`21964`), `cur=0` |
| **`0xF0`** | **240** | **R/W** | 🟢 SAFE | **`+0x02C9`** | **`Not supported (1.0.1)`** | **USB Sleep Power (NEW in `EUR-1.0.2`!)** — `0..2`, gates standby USB power GPIO `0x0420/0x0422` bit 7 (`0x00447E57`) |
| `0xF1` | 241 | R/W | 🟢 SAFE | `+0x010B[port]` | `cur=1, max=2` | **Professional Color Space** (`0=Native, 1=sRGB, 2=DCI-P3`, etc.) |
| `0xF2` | 242 | R/W | 🟢 SAFE | Port color range | `cur=0, max=0` | **Color Range** (`0=Auto, 1=Full, 2=Limited`) |
| `0xF3` | 243 | R/W | 🟢 SAFE | `+0x00D1` | `cur=0, max=1` | **DCR (Dynamic Contrast Ratio)** (`0=Off, 1=On`) |
| `0xF4` | 244 | R/W | 🟢 SAFE | `+0x02BE` | `cur=0, max=5` | **Local Dimming** (`0=Off, 1=Auto, 2=Standard, 3=High, 4=Low`; FW swaps `2 ↔ 4` at `0x00492A0F`!) |
| `0xF5` | 245 | -W | 🟢 SAFE | Stub | — *(W-only)* | **No-Op Write Stub** |
| **`0xF8`** | **248** | **R/W** | 🟢 SAFE | **`+0x014F` / `+0x0210`** | **`Not supported (1.0.1)`** | **AI Crosshair (NEW in `EUR-1.0.2`!)** — `0..2` (`USER_PREF_AICROSS`), Player 1–3 copy at `+0x0210`; cleared when `0xD8=0` |
| `0xFB` | 251 | R/W | 🟢 SAFE | `+0x020E` / mode | `cur=0, max=100` | **Low Blue Light** (`0..100`, stepped by `25`) |
| `0xFD` | 253 | R- | 🟢 SAFE | Constant (`0x00491E2F`) | `cur=116 (0x74), max=65535` | **MStar Firmware/Model ID** (`0x0074` = `116`) |
| `0xFF` | 255 | R- | 🟢 SAFE | Constant (`0x00491E2F`) | `cur=116 (0x74), max=65535` | **MStar Firmware/Model ID (Mirror)** (`0x0074` = `116`) |

### Confirmed Truly OSD-Only Features (Zero VCP Handlers)
- **OSD Rotation** (`+0x02CB`) · **Halo Control** · **Smart Uniformity** · **Joystick Hotkey Assignments** (`+0x02A3..+0x02A5`) · **Backlight Temperature (`BlakLightTemp`)** · **SAR Voltage Rails**

---

## 6. Hidden Protocol #1: `zycolor V5.0.1` Calibration (`VCP 0x81` / `0x82`)

Entrypoint: **`0x00498511`** (called from `AlignControl` on `VCP 0x81` and `VCP 0x82`; sets flag `0x005D02C4 = 1`).
- `r3 == 0x81` → **`0x004964A1`** (**`🟢 SAFE` Read-Only GET**, 38 subcommands, zero calls to `SaveMonitorSetting` or flash write).
- `r3 == 0x82` and `DDCBuffer[3] == 0xFF` → **`0x004960C8`** (**`🔴 DANGER` Extended Flash/LUT SET**, 11 subcommands on `DDCBuffer[4]`).
- `r3 == 0x82` and `DDCBuffer[3] != 0xFF` → **`0x00496F15`** (**`🔴 DANGER` Calibration SET**, 59 subcommands on `DDCBuffer[3]`, 63 calls including `SaveMonitorSetting`, 3D/1D LUT flash writes, and factory white balance overwrites).
- **Packet Framing:** Multi-byte raw DDC/CI payload in `DDCBuffer` (`0x0069EF28`); subcommand is `DDCBuffer[3]`, arguments start at `DDCBuffer[4..]`. Every `0x81` reply appends a checksum byte computed by `0x0037E0B9`.
- **Internal Worker Engine (`0x00493569 – 0x004960C8`):** Uses 10 chained jump tables (`0x0058832C..0x00588434`, 73 slots total) implementing getters/setters for Color Temp, Gamma, Contrast, Brightness, 6-Axis Hue (`+0x02DD..+0x02E2`), 6-Axis Saturation (`+0x02E3..+0x02E8`), and **6-Axis Luminance (`+0x02E9..+0x02EE` — exclusive to `zycolor`!)**.

### 6.1 All 38 `VCP 0x81` GET Subcommands (`0x004964A1` — `🟢 SAFE`, Read-Only)

| `b3` Hex | Dec | Handler VA | Reply Size | `UserPref` / Key Calls | Observed Role |
|---|---|---|---|---|---|
| `0x00` | 0 | `0x004966D9` | 3 B | `0x0037E0B9` | Ping / calibration ready status |
| **`0x01`** | **1** | `0x0049665F` | **12 B** | `"zycolor"`, `0x0037E0B9` | **Protocol Signature (`"zycolor"`)** |
| `0x02` | 2 | `0x00496704` | 5 B | `R:+0x0100` | Read Brightness |
| `0x03` | 3 | `0x0049673C` | 3 B | `0x00494F47(b4)` | Read 6-Axis Hue (axis `b4` = `0..5`) |
| `0x04` | 4 | `0x00496771` | 3 B | `0x00494E35(b4)` | Read 6-Axis Saturation (axis `b4` = `0..5`) |
| `0x05` | 5 | `0x004968DB` | 3 B | `0x00495058(b4)` | **Read 6-Axis Luminance** (axis `b4` = `0..5`) |
| `0x07` | 7 | `0x004968F0` | 3 B | `R:+0x00E3,+0x010B,+0x02DA` | Read Gamma for active port & color mode |
| `0x08` | 8 | `0x00496786` | 3 B | `0x0037E0B9` | Calibration status flag |
| `0x0D` | 13 | `0x00496930` | 5 B | `R:+0x02D6`, `0x0047C5C9/BD72` | Read active ColorTemp RGB Gain block |
| `0x2F` | 47 | `0x00496A70` | 4+ B | `R:+0x00E3,+0x010B,+0x02D6` | Read ColorTemp slot (`b5/b6` selector) |
| `0x31` | 49 | `0x0049679D` | 3 B | `R:+0x00E3,+0x010B` | Read active Color Space (`+0x010B`) |
| `0x38` | 56 | `0x00496B39` | 3 B | `0x0037E0B9` | Feature capability query (shared with `0x68`) |
| `0x39` | 57 | `0x00496A56` | 3 B | `R:+0x0155` | Read Picture Preset Mode |
| `0x3E` | 62 | `0x004967CA` | 13 B | `R:+0x02D6`, `0x00494F47/E35/058` | Batch read ColorTemp + 6-Axis calibration telemetry (`b4` mode) |
| `0x3F` | 63 | `0x00496A3F` | 3 B | `0x0037E0B9` | Calibration state flag |
| **`0x41`** | **65** | `0x00496990` | **11 B** | `0x00494F47`, `4E35`, `5058` | **Batch Read All 6-Axis Hue / Saturation / Luminance** (`b4` selector) |
| `0x43` | 67 | `0x00496B55` | 10 B | `0x0037E0B9` | Supported calibration capabilities bitmask |
| `0x49` | 73 | `0x00496B90` | 4 B | `R:+0x0155` | Read Picture Preset / mode metadata |
| `0x51` | 81 | `0x00496BB6` | 8 B | `0x0037E0B9` | 3D/1D LUT slot status |
| `0x55` | 85 | `0x00496BF2` | 6 B | `0x0037E0B9` | Color calibration header/flags |
| `0x57` | 87 | `0x00496C1B` | 10 B | `0x0037E0B9` | Panel gamut / calibration table info |
| `0x58` | 88 | `0x00496C58` | 10 B | `R:+0x0155`, `0x004951F0` | Active preset calibration parameters |
| `0x59` | 89 | `0x00496CDF` | 8 B | Static/RAM table | Supported Color Space / LUT metadata block 1 |
| `0x5A` | 90 | `0x00496D0D` | 8 B | Static/RAM table | Supported Color Space / LUT metadata block 2 |
| `0x5B` | 91 | `0x00496D3A` | 8 B | Static/RAM table | Supported Color Space / LUT metadata block 3 |
| `0x5E` | 94 | `0x00496D5F` | 3 B | `0x0037E0B9` | Query status byte |
| `0x60` | 96 | `0x00496D7C` | 14 B | `0x0037E0B9` | Extended 12-byte calibration status block |
| `0x62` | 98 | `0x00496E8D` | 3 B | `0x0049AFE9`, `0x0049AF20` | Query HDR / Local Dimming calibration state |
| `0x64` | 100 | `0x00496EBC` | 3 B | `0x0037E0B9` | Query status byte (`0x00`) |
| `0x67` | 103 | `0x00496ED6` | 8 B | `0x0037E0B9` | Query calibration capabilities / version flags |
| `0x68` | 104 | `0x00496B39` | 3 B | `0x0037E0B9` | Alias of `0x38` |
| **`0x69`** | **105** | `0x00496E1F` | **19 B** | **`"V5.0.1"`**, `0x0037E0B9` | **Protocol Version String (`"V5.0.1"`)** |
| `0x6B` | 107 | `0x00496F03` | 2 B | — | Short query |
| `0x6C–0x6E` | 108–110 | `0x00496DB7` | 9 B | Shared with `0x6F` | Extended preset/mode query |
| `0x6F` | 111 | `0x00496DBA` | 9 B | `R:+0x0155`, `0x004951F0` | Extended preset calibration state |
| `0x7D` | 125 | `0x004966C5` | var | — | Extended status query |

### 6.2 All 59 `VCP 0x82` SET Subcommands (`0x00496F15` — `🔴 DANGER`)

| `b3` Hex | Handler VA | Key `UserPref` / Calls | Function & Risk |
|---|---|---|---|
| `0x02` | `0x0049720A` | `W:+0x0100`, `0x00433862`, `0x0047AEA4` | Set Brightness + direct PWM + save NVRAM |
| `0x03` / `0x04` / `0x05` | `0x00497279/A2/67` | `0x00495DC0`, `5C18`, `5F44` | Set 6-Axis **Hue** / **Saturation** / **Luminance** (`b4`=axis, `b5`=val) |
| `0x07` | `0x004972B4` | `W:+0x02DA`, `0x0049C965` | Set Gamma + apply LUT |
| `0x0A` / `0x0B` / `0x0C` | `0x0049730A/50F/5E9` | `W:+0x02D6..+0x02D8`, `0x004951F0` | Set ColorTemp R / G / B Gain (`b4`) + apply |
| `0x0D` | `0x00497452` | `0x004335C3(b4,b5,b6)` | Direct Hardware RGB Gain write |
| `0x15, 0x16, 0x18` | `0x004976DE/F7/710` | `0x00432AD9/BFA/C27` | Enable/Disable/Configure Color Matrix, DeGamma, Post-Gamma blocks |
| `0x19, 0x1A` | `0x004976C3` | `0x0037A1A2` | Hardware LUT / Color-Engine mode control |
| `0x1B, 0x1C, 0x1D` | `0x004977CD/81B/848` | `0x00373C78`, `0x0037031B`, `0x0036F60B`, `0x004335C3` | **Direct 3D LUT / 1D Gamma / Color Matrix hardware register upload** |
| **`0x1E..0x22, 0x25..0x26`** | `0x00497477..0x004979F3` | `W:+0x02A6..+0x02BA`, `0x00445393/4EFD/4CAA/7A7C`, `0x0036FC9A` | **🔴 SPI FLASH WRITE: Uploads & commits 3D LUT / 1D Gamma / Color Matrix calibration tables into SPI flash!** |
| `0x27` | `0x00497A3B` | `0x00489C2D` | Calibration Reset / Apply |
| `0x29, 0x3F, 0x45, 0x46, 0x69` | `0x00497248` | ACK reply | Handshake / ACK / No-op stub |
| `0x2F, 0x30, 0x31` | `0x00497A42/74/C8` | `W:+0x010B,+0x02D6`, `0x00495B31`, `0x00489666` | Set ColorTemp / Color Space + load LUTs |
| `0x32` | `0x00497B0C` | `W:+0x02D2`, `0x0043351D` | Set Contrast |
| `0x33, 0x35, 0x37, 0x38` | `0x00497865..0x00497C4C` | `0x00438FA0`, `0x0036E795`, `0x004329D3/972` | Direct PQ / Color Engine / Gamut register toggles |
| `0x39, 0x3A, 0x3B, 0x3E` | `0x00497BF7..0x00497DC5` | `W:+0x0155`, `0x00495405`, `0x00444EFD/5393` | Switch Picture Preset & commit calibration slot to flash |
| `0x3C` | `0x00497C59` | `0x00432A5F/305A/2941` | Direct 6-axis Hue/Sat/Luma hardware write (`b4,b5,b6`) |
| `0x3D` | `0x00497B97` | `0x00495C18` × 6 (or Hue/Luma) | **Batch-write all 6 axes** (`b4` = `0` Hue / `1` Luma / `2` Sat, `b5..b10` = 6 values) |
| `0x42, 0x47, 0x48, 0x49` | `0x00497D86..0x004984C5` | `W:+0x02BE`, `W:+0x0155`, `0x0047E03A`, `0x00487770` | Set Local Dimming (`0x47`), Picture Mode (`0x49`), HDR/LD preset calibration |
| `0x4A, 0x4B, 0x4C, 0x4D` | `0x00498453..0x004984B8` | `W:+0x08AE`, `0x00374B15`, `0x0049B02A/B693` | HDR / PQ / Mini-LED calibration parameters |
| **`0x52, 0x53, 0x54`** | `0x004982FF..0x0049840E` | `W:+0x02A6..+0x02BA`, `0x00447A7C`, `0x0049C31C` | **🔴 SPI Flash HDR/3D LUT Write & Commit** |
| `0x5F, 0x61` | `0x00498171..0x004981B0` | `0x00432C2B/BFA/AD9`, `0x00373C78` | Calibration test-pattern / bypass mode (`b4 = 1..7`) |
| **`0x65, 0x66`** | `0x00497FEA..0x0049816B` | **`W:+0x0016..+0x0018`, `W:+0x001B..+0x001D`** | **🔴 Overwrites Factory Native / 6500K / 7500K White-Balance RGB Gains directly!** |

### 6.3 All 11 `VCP 0x82 [b3 == 0xFF]` Extended Flash/HDR Commands (`0x004960C8` — `🔴 DANGER`)

Dispatched on `DDCBuffer[4]` (`b5` selects sub-action):
- `b4 = 0x01` / `0x02`: Calibration table verification / debug dump (`"%d, "`, `0x00495405`, `0x004956FE`).
- `b4 = 0x07`: HDR LUT calibration trigger (`0x0049B60F`).
- `b4 = 0x08`: 3D LUT / HDR bypass & flash write (`0x0049C51E`, `0x00441F5B`, `0x0037528A`).
- `b4 = 0x09`: DeGamma / PostGamma LUT upload (`0x00373EEB`, `0x00373BBE`).
- `b4 = 0x0D`: HDR / PQ LUT flash commit (`0x00379068`, `0x0049C162`, `0x0049BFF9`).
- `b4 = 0x0F`: Color Matrix + LUT flash commit (`0x00432AD9/B62`, `0x00373EEB/BBE`).
- `b4 = 0x11` / `0x12` / `0x13` / `0xFF`: Calibration finalize / commit (`0x0049C0FE`, `0x0049CD09`).

---

## 7. Hidden Protocol #2: `VCP 0x7B` KTC Factory Line Command Tunnel

Located at **`0x0048C6E8`** (main loop `b4 = 0x13..0x36`) + **`0x0048BC80`** (extended factory line commands `b4 = 0x34..0x48`). Invoked by `AlignControl` (`0x00490B90`) on `SET VCP 0x7B`.

### Lock Gate & Framing
- **Gate Global:** `0x005CCB1C` (`0` = locked, `1` = unlocked).
- **Unlock Packet:** `DDCBuffer[3] = 0x35`, `DDCBuffer[4] = 0x1F`, `DDCBuffer[5] != 0` (`0x0048CA29`).
  - Sets **`UserPref+0x59 |= 0x02` (`FactoryModeFlag`)**, sets `0x005CCB1C = 1`, sets `MenuPageIndex = 6`, and replies **`[0x84, 0x00, 0x4F]` (`'O'` = OK)**.
  - Rejected / invalid commands reply **`[0x84, 0x03, 0x58]` (`'X'` = Fail)**.

### Complete `VCP 0x7B` Subcommand Table (`🔴 DANGER` — requires unlock)

| `b3` | `b4` | `b5` / Args | Handler VA | Type | Exact Behavior / Reply |
|---|---|---|---|---|---|
| `0x35` | `0x1F` | `!= 0` | `0x0048CA29` | WRITE | **Unlock Factory Tunnel** (`FactoryModeFlag \|= 0x02`, `0x005CCB1C = 1` → `'O'`) |
| `0x39` | `0x13` | — | `0x0048CA94` | READ/CTRL | Query active ColorTemp (`+0x02D6`) |
| `0x39` | `0x14` | `1..6` | `0x0048CB7C` | WRITE | Select ColorTemp calibration slot (`+0x010B`, `+0x02D6`) |
| `0x32` | `0x15/16/17` | — | `0x0048CCEB..D7D` | READ | Read ColorTemp R / G / B gain for active slot (`+0x02D6`) |
| `0x39` | `0x15/16/17` | `val` | `0x0048CABA..E3E` | WRITE | Write ColorTemp R / G / B gain for active slot |
| `0x39` | `0x18` | `val` | `0x0048CE97` | WRITE | Save ColorTemp & Brightness (`+0x0100`, calls `0x0047AED3`, `0x004483E3` NVRAM commit!) |
| `0x39` | `0x19` | `val` | `0x0048CFA6` | WRITE | Set Brightness (`+0x0100`, PWM `0x00433862`) & Contrast (`+0x02D2`) |
| `0x32` | `0x1A / 0x1B` | — | `0x0048D03F/CDC6` | READ | Read Brightness (`+0x0100`) / Contrast (`+0x02D2`) |
| `0x39` | `0x1A / 0x1B` | `val` | `0x0048D06F/0ED` | WRITE | Direct RGB gain/offset write (`0x004335C3`) |
| `0x39` | `0x1C` | `val` | `0x0048D16B` | WRITE | Set OSD Language (`+0x1124`) & User Red (`+0x02D7`) |
| `0x39` | `0x1D` | `val` | `0x0048D230` | WRITE | Set Color Space (`+0x010B`) |
| `0x35` | `0x1F` | `0` | `0x0048D256` | WRITE | Set User Green (`+0x02D8`) / Lock exit path |
| `0x39` | `0x21` | `val` | `0x0048D298/F6` | WRITE | Set User Green (`+0x02D8`) / Factory Reset (`0x00489C2D`) |
| `0x39` | `0x23` | `val` | `0x0048D3B1/FA` | WRITE | Set User Blue (`+0x02D9`) & Brightness (`+0x0100`) |
| `0x39` | `0x30 / 0x31` | — | `0x0048D43D/7C` | CTRL | Factory test mode control |
| `0x39` | `0x32` | `val` | `0x0048D4F5` | WRITE | Set Contrast (`+0x02D2`) |
| `0x39` | `0x33` | — | `0x0048D59A` | READ/LOG | Print/Query Serial Number (`"gaowei-------SN-------"`) |
| `0x39` | `0x34` | 14 B SN | `0x0048BC9A` | WRITE | **Write 14-byte Serial Number (`+0x02AB..+0x02BC`) & set `+0x02BD = 1`** |
| `0x39` | `0x35 / 0x36` | `val` | `0x0048D68E/928` | WRITE | Write extended calibration block (`+0x08EE`, saves via `0x004482A3`) |
| `0x39` | `0x37` | `0 / 2 / 3` | `0x0048BD74` | WRITE | Factory LED / Backlight GPIO test (`0x00438CC9` × 4) → `'O'` |
| `0x39` | **`0x38`** | — | `0x0048BDDB` | READ | Returns 16 B PCB ID: **`"K270WD-U41400S9"`** |
| `0x39` | **`0x39`** | — | `0x0048BE20` | READ | Returns 19 B SoC ID: **`"MT9802QDQT/BG KM4E"`** |
| `0x39` | **`0x3A`** | — | `0x0048BEE4` | READ | Returns 14 B Build ID: **`"SDA2611070015"`** |
| `0x39` | **`0x3B`** | — | `0x0048BF59` | READ | Returns 10 B FW Tag: **`"EUR-1.0.2"`** |
| `0x39` | **`0x3C`** | — | `0x0048BFB6` | READ | Returns 5 B ASCII Hex Firmware Checksum (from `+0x02A8..+0x02A9`) |
| `0x39` | **`0x3D`** | — | `0x0048BE4A` | READ | Reads stored Serial Number (`SN`) |
| `0x39` | **`0x3E`** | ASCII SN | `0x0048BE78` | WRITE | Writes Serial Number & commits Factory block (`0x0047AECA`) → `'O'` |
| `0x39` | **`0x3F`** | `0` or `1` | `0x0048C03E` | READ | `b5=1` → **`"M27P6S"`** (7 B); `b5=0` → **`"27AE"`** (4 B EDID PID) |
| `0x39` | **`0x40`** | — | `0x0048C073` | **🔴 WRITE** | **Zeroes Panel Usage Time (`+0x00FB..+0x00FE = 0`), clears `FactoryModeFlag`, saves EEPROM (`0x0047AEA4`)!** |
| `0x39` | `0x41` | `0x23 / 0x24` | `0x0048C0E0` | WRITE | Factory production flag write (`0x10`) & verify → `'O'`/`'X'` |
| `0x39` | `0x42` | `0xAA / 0xBB` | `0x0048C11E` | READ | Query panel/aging string |
| `0x39` | **`0x43`** | `0xAA / 0xBB` | `0x0048C164` | **🔴 WRITE** | **Enter/Exit Burn-In Mode** (`MenuPageIndex = 0x80` or `6`, timer `60`) |
| `0x39` | **`0x45`** | — | `0x0048C1F3` | READ | Query active input port (returns `0x0F`=DP, `0x10`=Type-C, `0x11`=HDMI1, `0x12`=HDMI2) |
| `0x39` | **`0x48`** | `0xA0..0xA5` | `0x0048C561` | WRITE | **Force Color Space** (`0xA0→0`, `0xA1→1`, `0xA2→2`, `0xA3→3`, `0xA5→4` in `+0x010B`) → `'O'` |

---

## 8. Hidden Protocol #3: Top-Level `DDC_CMD 0xCC` / `0xF0` / `0xF1` (MStar Factory / ISP)

Beyond standard MCCS top-level commands (`0x01` Get VCP, `0x03` Set VCP, `0x07` Timing, `0x0C` Save, `0xC6/0xC8` VCP Page Get/Set, `0xF3` Capabilities), `AlignControl()` routes top-level DDC/CI commands **`0xCC`**, **`0xF0`**, and **`0xF1`** directly to `0x0036D374 → 0x0036C2CA` (jump table **`0x004F95F8`**, base `0x29`, **45 active subcommands** + secondary helper dispatch table **`0x004F9E0C`** with 47 active slots).

> **Transport:** Cannot be invoked via Win32 `dxva2.dll` (`GetVCPFeature`/`SetVCPFeature`); requires raw I2C/DDC framing (GPU I2C API or Linux `/dev/i2c-*`).
> **Confirmed Negative:** `0xCC` does **NOT** expose `BlakLightTemp`, `Halo Control`, or `OSD Rotation`.

### All 45 `DDC_CMD 0xCC` Subcommands (16 Read/Query vs 29 Action/Write)

| Subcmd | Dec | Type | Safety | Reply Len | Exact Decoded Behavior / Calls |
|---|---|---|---|---|---|
| `0x29` | 41 | WRITE | 🔴 DANGER | — | Scaler/HW register write (`0x003D92DE`, `0x00438AD1`) |
| `0x2E` | 46 | WRITE | 🔴 DANGER | 0 | Color/PQ table write (`0x0036F541`) |
| `0x2F` | 47 | WRITE | 🔴 DANGER | 0 | Color/PQ table write (`0x0036EF09`, `0x0059A00D`) |
| `0x30` | 48 | WRITE | 🔴 DANGER | 0 | PQ/Color/LUT write (`0x0043186B/175F/297A`, `0x0036FC9A`) |
| `0x31` | 49 | WRITE | 🔴 DANGER | 1 | 3D/1D LUT write (`0x00373C78`, `0x0036FC9A`, updates `0x0059A010`) |
| `0x34` / `0x35` | 52 / 53 | WRITE | 🔴 DANGER | 0 | LUT / Gamut block write (`0x0037031B`) |
| `0x36` | 54 | QUERY | 🟡 CAUTION | var | Returns SDK leftover panel string **`"MST9U6_PanelCMIM236HGJ_L21"`** (`0x0058AE28`) |
| `0x37` | 55 | WRITE | 🔴 DANGER | 0 | Backlight/PWM driver write (`0x0043383C`) |
| `0x38` | 56 | WRITE | 🔴 DANGER | 0 | Internal state flag write |
| **`0x3A`** | **58** | **READ** | 🟢 SAFE | **6 B** | **Returns hardcoded ASCII `"1.2.3\0"`** (`31 2E 32 2E 33 00`, MStar debug protocol ver) |
| `0x3B` | 59 | WRITE | 🔴 DANGER | — | Flash/HW register write (`0x004BA422`, `0x00438F76/87ED`, `0x003D761C`) |
| `0x3C` | 60 | WRITE | 🔴 DANGER | 0 | Color Matrix / LUT upload (`0x0036C000`, `0x0036F60B`) |
| `0x3E` | 62 | WRITE | 🔴 DANGER | 0 | **Direct Backlight PWM Override** (`0x00433862`) |
| `0x3F` | 63 | WRITE | 🔴 DANGER | — | Internal buffer write (`0x006946C7..C8`) |
| `0x43` | 67 | WRITE | 🔴 DANGER | 0 | Video/PQ register write (`0x004332B4`) |
| `0x81` | 129 | WRITE | 🔴 DANGER | 1 | Scaler/EDID/port write (`0x0036EE7D`, `0x003D78E5`, `0x0037021A`, `0x0045C9A7`) |
| **`0x89`** | **137** | **READ** | 🟢 SAFE | **1 B** | Returns status byte from `0x005CCB06` (if `b3 != 0`) |
| **`0x8C`** | **140** | **READ** | 🟢 SAFE | **1 B** | Returns active input port capability flag (`0x00438F5B`, `+0x0061`, table `0x00299C94`) |
| **`0x8D`** | **141** | **READ** | 🟢 SAFE | **8 B** | Reads 8-byte info block from `0x0059A44F..0x0059A456` |
| `0x8E` | 142 | WRITE | 🔴 DANGER | — | Internal write |
| **`0x8F`** | **143** | **READ** | 🟢 SAFE | **2 B** | Reads 16-bit status from `0x0059A017` |
| `0x90` | 144 | WRITE | 🔴 DANGER | 0 | PQ/Color calibration write (`0x00431C7F/63/47`, `0x004309BB`, `0x0036E802`) |
| **`0xA7`** | **167** | **WRITE** | **🔴 DANGER** | 0 | **Arbitrary 32-bit RIU/Memory 1-Byte Write** (`0x0036C09A(addr32, val)`)! |
| **`0xA8`** | **168** | **READ** | 🟢 SAFE | **1 B** | **Arbitrary 32-bit RIU/Memory 1-Byte Read** (`b3..b6` = big-endian 32-bit addr → `0x0036C050(addr)`)! |
| **`0xA9`** | **169** | **READ** | 🟢 SAFE | **1 B** | Returns status byte from `0x005CCB05` |
| **`0xAC`** | **172** | **READ** | 🟢 SAFE | **6 B** | Reads 6-byte status/timing block from `0x0059A010..0x0059A015` |
| `0xD0` | 208 | WRITE | 🔴 DANGER | 0 | Gamma/Color write (`0x004317DF/DB`) |
| `0xD1` | 209 | WRITE | 🔴 DANGER | 0 | PQ/Color write (`0x00438AD1/8FA0`, `0x004317D7`, `0x004332B4`, `0x0037FDA7`) |
| `0xD2` | 210 | WRITE | 🔴 DANGER | 1 | Color register write (`0x00431C9F`, `0x004317C3`) |
| **`0xF0`** | **240** | **READ** | 🟢 SAFE | **4 B** | Reads 32-bit MStar ISP/Calibration capability word at `0x00203002` (top byte `& 0x7F`) |
| **`0xF1`** | **241** | **READ** | 🟢 SAFE | **4 B** | **MStar Handshake Magic:** always returns **`EF CD AB 89`** |
| `0xF2` | 242 | WRITE | 🔴 DANGER | — | Flash/ISP buffer write (`0x0049F40B`, `0x00203000/3028`) |
| **`0xF3`** | **243** | **READ** | 🟢 SAFE | **7 B** | Reads 7-byte ISP header (`0x0059A45E` 32-bit, `0x0059A465..66` flags, `0x00203029`) |
| `0xF4` | 244 | WRITE | 🔴 DANGER | 0 | ISP staging buffer write (`0x00203000`) |
| **`0xF5`** | **245** | **READ** | 🟢 SAFE | **6 B** | Reads 6-byte info (`0x0059A019` 16-bit + `0x0059A45A` 32-bit) |
| `0xF6` | 246 | WRITE | 🔴 DANGER | 0 | Buffer/LUT write |
| **`0xF7`** | **247** | **WRITE** | **🔴 DANGER** | 1 | **SPI Flash / ISP Commit** (`0x004A7816`, `0x00446381`, `0x00203028`) |
| **`0xF8`** | **248** | **READ** | 🟢 SAFE | **1 B** | Reads ISP/Flash status byte at `0x00203028` |
| **`0xF9`** | **249** | **READ** | 🟢 SAFE | **1 B** | Ping / ready check (always returns `0x00`) |
| `0xFA` | 250 | WRITE | 🔴 DANGER | 0 | Direct XDATA/ISP register sequence (`0x0036C20C/1DF/1AD/29F`) |
| **`0xFB`** | **251** | **WRITE** | **🔴 DANGER** | 0 | **Hardware Watchdog Reboot** (`0x0036C144` writes `0x1BB7` to WDT reg `0x2C08`!) |
| **`0xFD`** | **253** | **READ** | 🟢 SAFE | **2 B** | ACK / status (returns `[0x00, 0x00]`) |
| **`0xFE`** | **254** | **READ** | 🟢 SAFE | **2 B** | **Echo Checksum Test:** returns `[0x02, (DDCBuffer[3] + DDCBuffer[4]) & 0xFF]` |
| `0xFF` | 255 | WRITE | 🔴 DANGER | 0 | ISP / Factory mode finalize |

---

## 9. Display Pipeline, Mini-LED, Overdrive, HDR/PQ/CFD, HDMI FRL, DSC, Type-C & Audio

### 9.1 Mini-LED Local Dimming Engine (`mdrv_mfc_spi.c`)
- **Hardware Driver:** `monitor_ap/DRIVER/MST9U6/LD/mdrv_mfc_spi.c` drives the Mini-LED LED-driver IC chain over hardware MSPI-DMA (`MDrv_SPI_Init`, `[LDM-DMA]Spi command len is too long`, `[MSPI]Wait done timeout!`).
- **Zone Geometry:** Contains zone mapping table `SKG_LD_2304_64_32_CENTER_INDEX` (up to 2304 logical zone index slots mapped to physical backlight LED driver blocks, `0-8 PHY_blocks data before apl`).
- **APL / ABL Luminance Stabilization & Peak Window Boost:** Continuously computes white Average Picture Level (`apl_bri`, `max_bri`, `Evulate white APL / target Lumi / fake cv / fake APL / Org Lumi`), supports a small-window peak boost (`[MinWin3] enable`), smooths backlight ramps (`u8BacklightPrev` → `u8BacklightNow`), and drives hardware PWM channels (`u16PWM=%x`).
- **RGB Ambient Light Controller:** Dedicated `SetColor` / `CloseColor` packet driver for the rear ambient LED strip (`VCP 0xD1`, modes `0..9`).
- **VCP `0xF4` Swap Quirk (`0x00492A0F`):** Firmware explicitly swaps values `2 ↔ 4` between DDC/CI wire values and internal `UserPref+0x02BE` (`0=Off, 1=Auto, 2=Standard, 3=High, 4=Low`).

### 9.2 Dual-Mode `FHD @ 320 Hz` Scaling, Overdrive LUTs, Dynamic OD & Aspect Scaling

#### How `FHD @ 320 Hz` (`DualMode = 1`) Scaling Works Internally
Disassembly of the Dual-Mode panel table (`0x00299AB8`, copied at `0x003CCC64`) and display-window geometry handler (`0x00475A62 – 0x00475BC0`) proves that **`FHD @ 320 Hz` outputs a hybrid `3840 × 1080 @ 320 Hz` signal** to the open cell panel (`OC:M270QAN07.SXO`):

1. **Panel Timing Table (`0x00299AB8`, 4 entries × 56 bytes):**
   - **Entry 0 (`4K 160 Hz`, `0x00299AB8`):** `Hactive=3840`, `Htotal=4000` (`4200..5440`), **`Vactive=2160`**, `Vtotal=2197..2200`, `Vfreq=120.0–160.0 Hz`, `PClk=470..1110..1424`.
   - **Entry 1 (`FHD 320 Hz`, `0x00299AF0`):** `Hactive=3840`, `Htotal=4000` (`4200..5440`), **`Vactive=1080`**, `Vtotal=1105..1120`, `Vfreq=240.0–322.0 Hz`, `PClk=470..1130..1424`.
   - **Entries 2–3 (`0x00299B28`, `0x00299B60`):** 4K timing copies used for `24.5"` crop / fallback.
2. **Vertical Axis (Y) — True Hardware Integer 2× (Zero Interpolation Blur):**
   - For a `1920 × 1080` input, vertical scaling is `1080 → 1080` (**1:1 bypass**, no vertical filter interpolation).
   - The scaler transmits exactly `1080` active lines (`Vtotal = 1105..1120`) at ~2× vertical scan rate (`320 Hz`) using the same pixel clock envelope (`~1424 MHz`), while the `M270QAN07.SXO` T-Con / gate drivers switch into hardware **2-line simultaneous driving (line-doubling)** — each transmitted line drives two adjacent physical pixel rows simultaneously.
3. **Horizontal Axis (X) — Hardware `HSP` 2× Bilinear Scaling (`1920 → 3840`):**
   - At `0x00475B2C`, the aspect-ratio calculator halves horizontal panel width (`3840 >> 1 = 1920`) for aspect math, then at **`0x00475A90 → 0x00475B9D`** (when `UserPref+0x0149 == 1`) explicitly shifts output `width` and `x` left by 1 (`<< 1`, i.e., `×2`), setting the scaler output window `dispWin` to **`3840 × 1080`**.
   - Because input width (`1920`) != output width (`3840`), `MDrv_PQ_Check_PointToPoint_Condition` (`1:1`) does not trigger; the scaler invokes its horizontal scaler **`HSP`** (`PQ_LoadScalingTable` @ `0x00454428`).
   - Parsing `PQ_MAIN` (`0x00524B88`, 198 IPs), `XRule_2`/`XRule_3` (`0x005419C3` / `0x00541A0E`), and live read-only RIU verification (`0xCC 0xA8`) proves `MT9802` splits `3840 × 1080` across **two parallel scaler pipes** — **`SC0` (`0x0014xxxx`, left half `x = 0..1919`)** and **`SC1` (`0x0015xxxx`, right half `x = 1920..3839`)**:
     - **`SC0`/`SC1` `SC_BK23_0E..11` (`0x0014230E..11` & `0x0015230E..11`) = `0x01080000`** (`HSP_EN = 1`, exact horizontal ratio `0x080000 = 0.5000` → `2.0×` upscale on both halves).
     - **`SC0` `SC_BK23_12..15` (`0x00142312..15`) = `0x00000000`** (`VSP_EN = 0`, vertical 1:1 bypass).
     - **`SC0`/`SC1` `SC_BK23_16` (`0x00142316` & `0x00152316`, `HSP` Filter Mode) = `0x03`** (`HSP_Y = Bilinear` + `HSP_C = Bilinear`), while `SC_BK23_17` (`0x00142317`/`0x00152317`, `VSP` Filter Mode) = `0x00` (Bypass). All 22 scaled rows (`0..21`) in `XRule` hardcode `Bilinear` (`0x03`); only 1:1 rows (`22..23`) write `0x00`.
   - **`SC_BK23_16` (`HSP`) / `SC_BK23_17` (`VSP`) Bit Layout (from `IP[64..65]` & `IP[73..74]`):**
     - `Y` (mask `0xC1`): `0x00` = Bypass (filter off) · `0x01` = Bilinear (2-tap) · `0x40` = SRAM1 (`BK23_26` = 6-tap, `BK23_27` = 8-tap) · `0xC0` = SRAM2.
     - `C` (mask `0x3E`): `0x00` = Bypass · `0x02` = Bilinear (2-tap) · `0x04/0x06/0x08/0x0A` = C_SRAM1..4 · `0x10/0x30` = SRAM1/2.
   - This explains the visually observable asymmetry in stock `1920 × 1080 @ 320 Hz`: **horizontal 1 px lines are razor-sharp** (exact 2 physical rows on/off from T-Con line-doubling), while **vertical 1 px lines and fine text suffer 2-tap bilinear horizontal softness** (50% blended transition columns, zero ringing).
4. **Mode-Switch Side Effects (`0x004812B5`, `0x00491688`):** Reprograms VBO/T-Con timing (`0x00431737(3840, 1080)`), swaps active EDID (`0x053BE0` DSC On / `0x0544E0` DSC Off), triggers HPD re-train, and loads the dedicated `USR DUALMODE_tOverDrive` LUT.

> **Hardware Observation:** With `SC0`/`SC1` `SC_BK23_0E..11 = 0x01080000` (`HSP_EN = 1`, `2.0×`) active, overriding volatile `SC_BK23_16` on **both** pipes (`0x00142316` left half + `0x00152316` right half) from `0x03` to **`0x00`** (via `0xCC 0xA7`) disables the bilinear filter across the full screen and performs hardware nearest-neighbor `2×1` horizontal pixel duplication (verified live; resets on mode change or power cycle). Feeding a native `3840 × 1080` wire timing (`0x00299AF0`) triggers 1:1 `HSP` bypass automatically. High-contrast integer-speed patterns (e.g. TestUFO Ghosting sync track) trigger temporary IPS inversion image retention on `M270QAN07.SXO` in `320 Hz` Dual-Mode even on stock `0x03`. For host-side workarounds, timings, and GPU I2C backends, see [DUALMODE_INTEGER_SCALING_GUIDE.md](DUALMODE_INTEGER_SCALING_GUIDE.md).

#### Overdrive LUTs, Exact Strength Table & Dynamic Overdrive (`0x004840D7..0x00484436`)
- **Dual Overdrive LUTs (`0x00437B54`):** Automatically switches between `USR tOverDrive` (`4K 160 Hz`) and `USR DUALMODE_tOverDrive` (`FHD 320 Hz`) based on `UserPref+0x0149`.
- **Exact Overdrive Strength Table (`0x0032EE7C..0x0032EE85`):** `7C 81 85 8A 8F 94 99 80 8F 9F` (`0x80` = neutral base gain). Disassembly at `0x004842BC` reveals separate strength bytes per Dual-Mode state:

| Overdrive Mode (`+0x00CB`) | 4K `160 Hz` (`DualMode = 0`) | FHD `320 Hz` (`DualMode = 1`) | Notes |
|---|---|---|---|
| `1` — Standard (`RT_LOW`) | `0x80` (`0x0032EE83`) | `0x8A` (`0x0032EE7F`) | Neutral base in 4K; mildly boosted in 320 Hz |
| `2` — Advanced (`RT_MEDIUM`) | `0x8F` (`0x0032EE84`) | `0x8F` (`0x0032EE80`) | Balanced optimal setting across both modes |
| `3` — Ultra Fast (`RT_HIGH`) | `0x9F` (`0x0032EE85`) | `0x94` (`0x0032EE81`) | Intentionally toned down in 320 Hz (`0x94 < 0x9F`) to limit overshoot |
| `4` — **Dynamic Overdrive** | `0x99` / `0x80` / `0x8F` (`EE82..EE84`) | `0x85` / `0x8A` / `0x8F` (`EE7E..EE80`) | Live VRR/Hz tracking (`0x004840D7`): reads real-time refresh rate (`0x003D337B` + H/V timing math, threshold `144 Hz` = `0x90`) and scales `ucStrength` dynamically with frame rate! |

- **All 5 Aspect Ratio Modes (`0x00593F09..0x00593F71`):**
  - `Z_eASPECT_FULL` · `Z_eASPECT_16_9` · `Z_eASPECT_4_3` · **`Z_eASPECT_24_5`** (`0x00475B41`: crops active panel window to **`3520×1960`** = `0x0DC0×0x07A8`, centered horizontally with `+100 px` vertical offset, paired with dedicated EDID `0x053760`!) · **`Z_eASPECT_NATIVE`** (1:1 pixel mapping).

### 9.3 HDR, PQ & Color Format Detection (CFD) Engine
- **HDR Tone Mapping (`0x0059689E..0x005974D3`):**
  - Supports **4 TMO Modes:** `Auto Mode`, `Hard Clip Mode` (by `Max Luminance`), `Knee Ratio Mode`, and `Custom TMO` (512-entry `512E TM Table`).
  - Configurable features: `TMOClipByMaxCLL`, `Default MaxCLL`, `Dark Level Clamp`, `Dark Enhance`, `SDR Bypass Control`, `Packet Debounce`, `HLG System Gamma`, `DePQ Bypass Tbl`, and **`HDR10Plus_Game`** + demo modes (`HDR 10`, `HDR HLG`, `HDR UHDA`).
  - Full color pipeline: `DeGamma` → `3×3 Color Matrix` → `512E TMO` → `Panel Gamma` → `3D LUT AutoLoad` → `Panel Color Temp RGB Gain`.
  - Supports full AVI InfoFrame & forced override (`RGB/422/444/420`, `Default/Limited/Full` range, `BT.601/709/sYCC601/Adobe601/AdobeRGB/BT.2020 CL/NCL`, `EBU3213`).
- **PQ Video Engine (`0x00592847..0x00593495`):**
  - Point-to-point check (`MDrv_PQ_Check_PointToPoint_Condition`), 4:4:4 10-bit & 8-bit memory formats (`PQ_IP_MemFormat_444_10BIT`), 4:2:2 Main, dynamic HSD/VSD scaling tables, NR/MPEGNR, Film mode, 2DDI/3DDI deinterlacing.
- **Easter Egg — Developer Debug Logs (`0x00594776..0x00594960`):**
  - During `EUR-1.0.2` development, a KTC engineer left verbose printf logs while debugging an HDR/SDR Color Temp (`S_Temp`, `U_Temp`, `H_Temp`, `P_Temp`) state-machine bug, including `"let's see , S_Temp: %d , U_Temp: %d"`, `"HELL , S_Temp: %d , U_Temp: %d"`, `"AFTER_HELL"`, and `"YOU KIDDING ME , S_Temp: %d , U_Temp: %d"`.

### 9.4 HDMI 2.1 FRL, DisplayPort 1.4, DSC 1.2a, Type-C, KVM & Audio
- **HDMI 2.1 FRL + TMDS (`KHal_HDMIRx_*`):** Full SCDC configuration (`KHal_HDMIRx_ConfigSCDCField`), FRL decoder software reset (`_KHal_HDMIRx_Sw_Rst_frldecoder`), Link Training failure HPD-toggle recovery patch (`[HDMI]LT failed!!!! toggle HPD low` → `LT Patch, toggle HPD DONE`), and separate FRL/TMDS audio N/CTS clock recovery.
- **DSC 1.2a Decoder (`[DSC%d]` @ `0x0058B79B..0x0058C1D2`):** Supports 4:4:4 (`8`), Simple 4:2:2 (`9`), Native 4:2:2 (`10`), 4:2:0 (`11`), VBR, Block Prediction, MST mode, DP 1.4 FEC TU budgeting (`100xTU (With FEC)` vs `No FEC / DP2.x`), strict PPS validation (`SliceWidth`, `SliceHeight`, `HDE`, `BPC`), automatic DSC+FreeSync vertical back-porch validation (`Vbp_end - dsc_dly < Vsync_end`), and automatic Short HPD + DSC reset on error.
- **USB-C / KVM / USB Hub:** Tracks Type-C DPRx port flag (`[DPRx] bIsTypeCPort`), supports `"Type-C reboot"` + `ResetHPD`, detects internal USB Hub (`Find USB Hub!`), supports auto or forced upstream switching (`set USB port auto switch` / `Force to set USB port switch`), and controls standby hub power via `USB_CON` / `USB_CTL_OFF` (gated by `VCP 0xF0` `+0x02C9` in `EUR-1.0.2`).
- **Audio Pipeline:** Multi-port routing (`Set Audio Port : %d`, `KHal_HDMIRx_GetActiveAudioPort`), PCM vs HBR detection (`kmhal_tmds_IsAudioFmtPCM`, `HBR_PKT`, `AUI_PKT`), and ARC / eARC mute/unmute control (`Set EARC/ARC mute/unmute`).

### 9.5 Low-Latency (`FBL`), AI Crosshair & Hardware Histogram Internals
- **Low Input Lag & Frame-Buffer-Less (`FBL`) Mode (`0x00436D71 → 0x0059A1A1`):** Toggling Low Input Lag (`+0x00E1`) controls the scaler's memory-balance / frame-buffer bypass path (`msDrvScSetMemBalance : bFBL = %d`, `PQ ModeInfo ... FBL=%u`, `[PQ] MADI: ENABLE/DISABLE RFBL`). When input and output timings match, `FBL` streams directly through line buffers instead of buffering a full frame in DRAM.
- **AI Crosshair Hardware Sampler (`0x00482059`, `VCP 0xF8`):** Uses **no neural network** — configures two hardware RGB pixel-measurement windows (`0x00378618` / `0x00378187`) centered under the crosshair, reads two 11-bit (`0..0x7FF`) RGB averages, combines them (`(c0 + c1) / 2`), normalizes to `0..255`, and dynamically updates the OSD crosshair palette for maximum contrast against the live game background.
- **Hardware YHSL Histogram & Multi-Window Reporting:** Exposes `_YHSLHistogramEn`, `[msDrvScSetHistogramRange]`, and `msDrvSetMultiWinReportEnable` for real-time scene statistics (DCR / HDR / Local Dimming).
- **VRR Signal Detection Guard (`0x0058FBB7..0x0058FD39`):** Explicitly rejects interlaced modes under VRR (`VRR supports P mode only`) and tracks per-frame `VTTDiff` / `VSBDiff` changes without triggering a full mode re-sync.
- **First-Boot Setup Guide & Boot Logo:** Contains `USER_PREF_OpenBootGuideMode` (`HJS BootInstruction`) and `Draw Logo Frame` splash renderer (`0x00593DCB`).

---

## 10. Complete Parse of All 5 Embedded `SKG27AE` (`U27LGSUQ`) EDIDs

All 5 EDIDs live consecutively in `MERGE.bin 0x0531E0 – 0x0547E0` (each 384 bytes = Base 128 B + CEA-861 128 B + DisplayID v1.2 128 B).

### Shared Panel & Interface Properties (Identical Across All 5 EDIDs)
- **Manufacturer / Product / Build:** `SKG` / `0x27AE` (`SKG27AE`), Monitor Name `U27LGSUQ`, Manufactured `2025 week 49`.
- **Physical Size & Gamma:** `60 × 33 cm` (`27.0"` diagonal), Gamma `2.20`.
- **CIE 1931 Panel Chromaticity Primaries (Wide-Gamut Mini-LED):**
  - **Red:** `(0.6816, 0.3105)` · **Green:** `(0.2363, 0.6787)` · **Blue:** `(0.1406, 0.0605)` · **White (D65):** `(0.3135, 0.3291)`.
- **CEA Audio SAD:** `09 07 07` (2-channel LPCM, 32 / 44.1 / 48 kHz, 16 / 20 / 24-bit).
- **CEA VSDBs:** HDMI 1.4 (`00-0C-03`), HDMI 2.1 Forum (`C4-5D-D8`, VRR/FRL), and AMD FreeSync (`00-00-1A`, VRR `48–160 Hz` in 4K / `48–240/320 Hz` in FHD).

### Profile-by-Profile Breakdown

| Flash Offset | Profile / Trigger | Range Limits (V / H / MaxPClk) | Base & CEA DTDs | DisplayID v1.2 Type I Timings | HDR Static Metadata & Quirks |
|---|---|---|---|---|---|
| **`0x0531E0`** | **4K DSC On** (`DualMode = 0`, `DSC = 1`) | `48–160 Hz` · `30–510 kHz` · `1480 MHz` | `3840×2160 @ 60`, `1920×1080 @ 60`, `2560×1440 @ 60 / 120` | **`3840×2160 @ 144.00 Hz`** (`1267.2 MHz`), **`3840×2160 @ 160.00 Hz`** (`1414.4 MHz`) | `EOTF=0x05` (SDR+PQ), `Max=157` (**~1499 nits**), `FALL=157`, `Min=3`, Colorimetry `C3 01` (BT.2020) |
| **`0x053760`** | **Hidden 24.5" Crop (`DualMode = 2`)** | `48–160 Hz` · `30–510 kHz` · `1480 MHz` | **`3520×1960 @ 59.98 Hz`** (`445 MHz`), `1920×1080 @ 60`, `2560×1440 @ 60 / 120` | `3520×1960 @ 49.99 Hz` (`369.25 MHz`) | `EOTF=0x05`, `Max=157` (**~1499 nits**), `Min=3`, Colorimetry `C3 01`. Paired with `Z_eASPECT_24_5` (`+100 px` V-offset)! |
| **`0x053BE0`** | **FHD 320Hz DSC On** (`DualMode = 1`, `DSC = 1`) | `48–320 Hz` · `30–510 kHz` · `1450 MHz` | `1920×1080 @ 60 / 120 / 144 / 165` | **`1920×1080 @ 320.00 Hz`** (`792.0 MHz`), **`1920×1080 @ 240.00 Hz`** (`594.0 MHz`) | `EOTF=0x0F` (SDR+PQ+HLG), **`Max=0, FALL=0, Min=0`** ⚠️ **Firmware EDID Bug:** peak luminance is zeroed out (Windows HDR calibration needs manual profile)! |
| **`0x054060`** | **4K DSC Off** (`DualMode = 0`, `DSC = 0`) | `48–144 Hz` · `30–510 kHz` · `1480 MHz` | `3840×2160 @ 60`, `1920×1080 @ 60`, `2560×1440 @ 60 / 120` | **`3840×2160 @ 144.00 Hz`** (`1267.2 MHz`), **`2560×1440 @ 159.94 Hz`** (`676.5 MHz`) | `EOTF=0x05`, `Max=157` (~1499 nits), `Min=3`. Active when `VCP 0xDA = 0`. |
| **`0x0544E0`** | **FHD DSC Off** (`DualMode = 1`, `DSC = 0`) | `48–495 Hz` · `30–510 kHz` · `1450 MHz` | `1920×1080 @ 60 / 120 / 144 / 165` | **`1680×1050 @ 319.93 Hz`** (`725.25 MHz`), **`1920×1080 @ 240.00 Hz`** (`594.0 MHz`) | `EOTF=0x0F`, **`Max=0, FALL=0, Min=0`**. Enables `1680×1050 @ 320 Hz` without DSC! |

---

## 11. OSD Engine, 5-Way Joystick Hardware, Hotkeys & Factory Service Menu

### 11.1 Exact 5-Way Joystick Bitmask (PM51 Mailbox `0x5F80` → `Key_ScanKeypad` @ `0x0047B7D0`)

Proven via OSD dispatch table `0x00587B3C`:

| Physical Direction (at `0°` Rotation) | PM51 Raw Bit (`0x5F80`) | `KeypadButton` (`0x005CF826`) | Rotated by OSD Rotation (`+0x02CB`)? | Default Action (Menu Closed) |
|---|---|---|---|---|
| **UP** | `0x04` | `0` | Yes (`90° → RIGHT`) | Quick Menu Up (`osd_quick_menu_default_UpKey`, `+0x02A3` default `4`) |
| **DOWN** | `0x08` | `1` | Yes (`90° → LEFT`) | Quick Menu Down (`+0x02A4` default `5`) |
| **LEFT** | `0x02` | `2` | Yes (`90° → UP`) | Quick Menu Left (`+0x02A5` default `13`) |
| **RIGHT** | `0x10` | `3` | Yes (`90° → DOWN`) | Quick Menu Right (default Quick Menu / Input) |
| **CENTER (Press In)** | `0x01` | `4` | **No (invariant)** | Open Main OSD (`QQ osd_enter_mainmenu`) / Exit Quick Menu |

### 11.2 All Physical Key Combinations

| Action | Physical Combo (at `OSD Rotation = 0°`) | Firmware Evidence | Safety & Notes |
|---|---|---|---|
| **Power Off** | Hold **CENTER** (`0x01`) for **2 seconds** | `0x0047BC36` (`0x005CCB3D = 2`) → `PowerOffSystem` (`0x0047878D`) | 🟢 SAFE |
| **Enter Factory Mode + Arm Burn-In (Power-On)** | Plug AC / power on while **holding DOWN (`0x08`)** | `CheckFactoryKeyStatus` (`0x0047B71A..0x0047B79C`) | 🟡 CAUTION: Sets BOTH `FactoryModeFlag` (`+0x59 \|= 0x02`) AND `BurninModeFlag` (`+0x59 \|= 0x04`). Rotated if OSD Rotation != 0° (`UP`/`RIGHT`). |
| **Open Factory Service Menu (`Page 0x81`)** | While `FactoryModeFlag = 1`, open OSD or **hold DOWN (`0x08`) for 2 seconds** | `0x0047B95A`, `0x00462A70`, `0x00473489` | 🟡 CAUTION: **Always set `BurnIn = Off` before exiting!** Never touch `Auto Color`, `Gain/Offset`, `Bank/Addr/Value`, `EDIDWP`, `SSC`, or `MCU Upgrade`. |
| **10-Second Hold (RIGHT)** | Hold **RIGHT (`0x10`)** for **10 seconds** with active video signal | `0x0047BB1A..0x0047BB6E` (`0x005CCB3D = 10`, `bit 17`) | 🟡 CAUTION (Long-hold special toggle / OSD Lock state) |
| **2-Second Hold (`UP + LEFT`, `0x06`)** | Hold `UP + LEFT` (`0x04 \| 0x02`) for **2 seconds** in `MENU_ROOT` | `0x0047BBDA..0x0047BC84` (`bit 16`) | 🟡 Service test-jig combo (impossible on single 5-way stick) |
| **Factory Flag Shortcut (`DOWN + UP + CENTER`, `0x0D`)** | Simultaneous `0x08 \| 0x04 \| 0x01` | `0x0047BB97..0x0047BBD7` (sets `FactoryModeFlag \|= 0x02`, calls `0x00494DD8`) | 🟡 Engineering test-jig only |
| **Burn-In Mode (`Page 0x80`)** | Automatic when `BurninModeFlag = 1` and **no video signal** | `0x00474584..0x00474636` (`"enter burnin mode 11!!!"`, 100% backlight + RGBW patterns) | 🟡 Disable via Factory Menu (`BurnIn = Off`) or `FactoryReset` |

### 11.3 OSD Menu Engine & 13 Customizable Hotkey Slots (`0x00470417..0x00470860`)
- **Menu Descriptor Table:** `tblMenus` at `0x002D5380` (28-byte `0x1C` structs per menu page; `0x005CF679` = `g_u8MenuPageIndex`, `0x005CF67A` = `ItemIndex`). Uses proportional bitmap fonts (`[MenuPropFont] Load Main Menu Prop Font!`).
- **Quick Menu (`Page 0x53`, `0x005CF678` = item index):** 3 joystick directions (`+0x02A3`, `+0x02A4`, `+0x02A5`, factory defaults `4, 5, 13`) map to **13 selectable hotkey slots (`1..13`)**, each gated by conflicting display states:
  - Slot `0` (default fallback): Brightness/Contrast (blocked if DCR `+0x00D1` or MPRT `+0x0154` active).
  - Slots `1, 4, 5, 7`: Picture/Color/Brightness/Contrast quick controls (check MPRT `+0x0154`, HDR `+0x00CF`, ColorSpace `+0x010B`, Preset `+0x0155`; Slot `5` uses `Page 0x54`).
  - Slot `2`: HDR/Local Dimming quick control (checks `+0x00CF`).
  - Slot `3`: Picture Preset quick switcher (checks `+0x0155`).
  - Slot `6` & `10`: Dual Mode / Refresh quick switchers (check `+0x0149` DualMode & `+0x00CF` HDR).
  - Slots `8, 9`: Unconditional quick controls (Input Source / Volume / Crosshair / Game Assist).
  - Slot `11`: Adaptive-Sync / Gaming control (checks `+0x00CE`).
  - Slot `12`: Refresh-rate / Overdrive control (calls live Hz getter `0x003D337B`, checks `+0x00CF`/`+0x00D1`).
  - Slot `13`: Aspect Ratio quick adjuster (`exec_quickmenu_AspectRatio_ADJ`, checks `+0x00AF`).

### 11.4 Complete Factory Service Menu Breakdown (`0x00311EA0 – 0x00311FD5`)

| Menu Item / Telemetry | Safety | Description |
|---|---|---|
| `FW:EUR-1.0.2`, `20261120`, `SDA2611070015`, `K270WD-U41400S9`, `MT9802QDQT/BG KM4E`, `OC:M270QAN07.SXO`, `Panel: / Size: 270`, `Checksum:`, `SN:` | 🟢 SAFE (View) | Exact build version, date, PCB, SoC, open cell panel, computed 16-bit flash checksum (`+0x02A8..+0x02A9`), and 14-byte serial number (`+0x02AB`) |
| **`BlakLightTemp`** *(sic)* | 🟢 SAFE (View) | Live Mini-LED backlight thermistor readout (label getter `0x0047481B`, descriptor `0x00310324`; NOT exposed via DDC/CI) |
| **`[SAR] V-Sensor 0..3`** | 🟢 SAFE (View) | Live 4-channel SAR ADC voltage rail readings (`%d.%03d v`, `0x0059267D..0x005926F2`) |
| `Panel Time: Hour / Min` + **`Reset`** | 🟢 View / 🟡 Reset | Total panel operating hours (`+0x00FB..+0x00FE`); `Reset` zeroes counter |
| `Key Test` | 🟢 SAFE | 5-way joystick switch diagnostic |
| `BurnIn` (`On / Off`) | 🟡 CAUTION | Aging test (forces 100% backlight + full-screen RGBW cycling when signal is lost) |
| `FactoryReset` | 🟡 CAUTION | Resets user NVRAM and clears `FactoryModeFlag` + `BurninModeFlag` |
| `Auto Color` (`Pass / Fail`) | 🔴 DANGER | Runs auto white-balance/ADC calibration — **overwrites factory calibration** |
| `ColorTemp` (`6500K / 7500K / 9300K / PREST / USER` — `Gain` & `Offset`) | 🔴 DANGER | Direct editor for isolated Factory Calibration block (`+0x0000..+0x0058`) |
| `Panel SSC Freq / Perm` & `DDR SSC Freq / Perm` | 🔴 DANGER | Spread-Spectrum Clocking modulation — wrong values cause signal dropouts or boot hang |
| **`Bank / Scaler / ADC / Tcon / Addr / Value`** | 🔴 DANGER | Live raw hardware register hex editor for Scaler, ADC, and T-Con |
| `EDIDWP` | 🔴 DANGER | Disables/enables EDID write-protection |
| `MCU Version` / **`MCU Upgrade`** | 🟢 View / 🔴 Flash | Displays MCU version / triggers USB firmware flashing |

---

## 12. Hardware GPIO Pinout, SAR ADC Voltage Sensors & Thermal Telemetry

### 12.1 GPIO / MMIO Register Map (All 51 Unique Registers Written via `0x00438CC9`)

Static cross-referencing of all callers to `GPIO_WriteMask(reg, val, mask)` (`0x00438CC9`) reveals the hardware control groups on PCB `K270WD-U41400S9`:

| Register Range | Call Count | Confirmed / Observed Subsystem Role |
|---|---|---|
| **`0x0420` / `0x0422`** (bit 7 = `0x80`, bits 4–6) | 24 / 29 | **USB Hub / Downstream Port Power & USB Sleep Power** (`0x00447E57`, gated by `VCP 0xF0` `+0x02C9`; also toggled before USB OTA `0xDD`) |
| **`0x0426` / `0x0428`** (bits 0, 6) | 27 / 24 | **Panel / Backlight / Power Rail Enable GPIOs** |
| **`0x042C` / `0x042E`** (bits 0, 1, 5) | 44 / 39 | **LED / Status / KVM / Port Mux Control GPIOs** (most frequently written pair) |
| **`0x0434` / `0x0436`** & **`0x043A` / `0x043B`** | 2 / 4 / 3 / 4 | **Audio Amp / Earphone Mute & Auxiliary Power GPIOs** (`0x00480DA1..0x00480E2F`) |
| **`0x0440` / `0x0442`** (bits 1–6) | 9 / 12 | **USB / Type-C / PD Control GPIOs** |
| **`0x044E` / `0x044F` / `0x0450` / `0x0451`** | 3 / 52 / 7 / 44 | **HDMI / DP HPD & Input Mux Control GPIOs** (`0x0043F44F..0x0043F50E`, `0x0037B6B4..0x0037C209`) |
| **`0x0454` / `0x0455`** (bits 0, 1, 2, 6) | 33 / 4 | **Power Sequence / Standby Control GPIOs** (`0x00447E23`, `0x00447FF0`) |
| **`0x0480..0x048D`** (`80/81`, `84/85`, `88/89`, `8C/8D`) | 78 total | **DDC / EDID / I2C Switch & Power-Off Sequencing** (`0x0048ADE4` = `PowerOffSystem`) |
| **`0x0490` / `0x0491`** (bit 5 = `0x20`) | 8 / 8 | **DisplayPort / Type-C HPD / Reset Pulse** (`0x003AC426`, `0x0043A2F2`) |
| **`0x0408`, `0x0418..0x041C`, `0x0580..0x0581`** | 19 total | **SPI / Flash WP / Pad Initialization GPIOs** (`0x00431495..0x004356C3`) |
| **`0x3A68`, `0x3A69`, `0x3A6C`, `0x3A80`, `0x3C06`** | 11 total | **PM / Type-C / Standby Domain Control Registers** |
| **`0x0352`, `0x038A`, `0x3304`** | 4 total | **System / ISP / Clock Control** (`0x038A` used by `0xCC` ISP helper `0x0036C186`) |

### 12.2 SAR ADC Voltage Sensors & Thermal Monitoring
- **4-Channel SAR ADC (`0x0059267D..0x005926F2`):** `[SAR] V-Sensor 0 (0x%03X) : %d.%03d v` through `V-Sensor 3` — 10-bit/12-bit SAR ADC channels monitoring internal DC-DC rails (and/or backlight thermistor voltage).
- **`BlakLightTemp`:** Live temperature readout displayed inside the Factory Service Menu (not exposed via any standard VCP, `zycolor`, `0x7B`, or `0xCC` command).
