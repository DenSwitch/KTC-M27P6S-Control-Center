# VCP `0x60` (Input Source) Audit & App Instructions — KTC M27P6S (`EUR-1.0.1` / `EUR-1.0.2`)

> **[HISTORICAL NOTE — 2026-12-24]:** Kept intact as cumulative research history. Verified **100% consistent** with [`../FIRMWARE_RE_EUR_1.0.2.md`](../FIRMWARE_RE_EUR_1.0.2.md) and **implemented** in `KTC-M27P6S-Control-Center-GitHub` (commit `761c0c9`).

> **Verdict:** **Keep Input Source (`VCP 0x60`) STRICTLY READ-ONLY** in both GUI and CLI (`KtcQuickControl`). Reliable software input switching is **not possible** without firmware bugs on `EUR-1.0.1` / `EUR-1.0.2`.

---

## 1. Exact `VCP 0x60` Value Table (from `MERGE.bin` `0x00490C3F..0x00490CA9` & Capabilities `60( 11 12 0F 10)`)

| Input Port | `VCP 0x60` Hex | `VCP 0x60` Dec | Internal Port (`VCP 0x60` SET) | Notes |
|---|---|---|---|---|
| **DisplayPort** | `0x0F` | **`15`** | `0` | Verified live (`GET` returns `15`) |
| **USB-C (Type-C)** | `0x10` | **`16`** | `1` | **NOT `27` (`0x1B`)!** |
| **HDMI 1** | `0x11` | **`17`** | `2` | — |
| **HDMI 2** | `0x12` | **`18`** | `3` *(⚠️ mismatch)* | Read path (`0x0048C229`) maps internal port **`4`** → `18`, while SET passes **`3`** |
| **Auto (`0`)** | — | ❌ **INVALID** | *(none)* | **No branch exists for `0` in firmware!** |

---

## 2. Why Writing `VCP 0x60` Crashes / Hangs the Monitor (3 Firmware Bugs in `0x00490C27`)

Disassembly of `VCP 0x60` SET (`0x00490C27`) vs the physical OSD input switcher (`0x004852F0..0x00485407`) confirms the firmware handler itself is defective (even in `EUR-1.0.2`):

1. **Unconditional 16-Port Reset Before Validation (`0x00490C2B`):**
   - `VCP 0x60` SET calls `0x00437487()` (runs `0x003D6A80(0..15)` across all 16 port slots) **before** checking if the value is valid.
   - Sending `0` (`Auto`) or `27` (`0x1B`) resets the active ports and then matches **none** of the 4 branches (`15/16/17/18`), leaving the scaler hung/crashed.
2. **Missing OSD Pre-Switch Teardown & State Updates:**
   - The real physical OSD (`0x004853AF..0x00485407`) calls **`0x0047CB46()`** + **`0x0037B577()`** (clean audio / Mini-LED / HDR teardown) before `SwitchInputPort` (`0x0043AEC4`), updates `UserPref+0x0061`, and sets main-loop re-init flags `0x005CF821 |= 0x011C`.
   - `VCP 0x60` SET **skips all of those steps** and calls `0x0043AEC4` raw right after `0x00437487()`, which crashes/reboots the scaler under active DP/HDMI/Mini-LED/HDR states.
3. **HDMI 2 Port Index Mismatch:**
   - `VCP 0x7B 0x45` (`0x0048C229`) maps internal port index **`4`** → `0x12` (`HDMI 2`), whereas `VCP 0x60` SET (`0x00490C6D`) passes **`3`** for `0x12`.

### Confirmed Negative (No Alternative DDC/CI Input Switch)
Exhaustive audit of all 106 VCPs, `zycolor 0x82` (59+11 commands), `VCP 0x7B`, and `DDC_CMD 0xCC` (45 commands) confirms **no other clean DDC/CI input-switching command exists** in firmware.

---

## 3. Required Code Changes in `KTC-M27P6S-Control-Center-Unslop`

1. **GUI (`MainWindow`):** Keep Input Source **Read-Only** (OSD Only). Ensure display label mapping uses exact firmware codes:
   - `15` → `"DisplayPort"`
   - `16` → `"USB-C"` *(remove `27`)*
   - `17` → `"HDMI 1"`
   - `18` → `"HDMI 2"`
   - *(remove `0 => "Auto"`)*
2. **CLI (`KtcQuickControl/Program.cs`):**
   - **Remove or disable `--input` SET (`Program.cs:619-629`)** — at minimum, NEVER allow `0` (`auto`) or `27` to be written to `VCP 0x60`. Recommended: print `"Input switching via DDC/CI is disabled (known M27P6S firmware bug in VCP 0x60 SET; use physical OSD)"` and keep `0x60` strictly in `--status` read-only output.
   - Update read-only label mapping at `Program.cs:1278` to `15 => "DisplayPort", 16 => "USB-C", 17 => "HDMI 1", 18 => "HDMI 2"`.
3. **Docs (`AGENT_DOCUMENTATION.md:117`):** Update the `0x60` row to list exact valid read codes (`15=DP, 16=Type-C, 17=HDMI 1, 18=HDMI 2`; remove `0=Auto` and `27`) and note the confirmed `0x00490C27` firmware bug.
