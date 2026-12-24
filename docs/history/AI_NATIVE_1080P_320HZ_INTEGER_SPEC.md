# Implementation Spec: Native `1920 × 1080 @ 320 Hz` Crisp `2×2` Integer Scaling (KTC M27P6S / `MT9802`)

> **[HISTORICAL SPEC & ERRATA — 2026-12-24]:** Kept intact as cumulative research history. **Implemented** in `KTC-M27P6S-Control-Center-GitHub` (commits `f644007`, `49a9916`). Authoritative reference: [`../FIRMWARE_RE_EUR_1.0.2.md`](../FIRMWARE_RE_EUR_1.0.2.md).
> - **Errata (Section 5, item 2):** Dual-Mode is **`VCP 0xE5`**, **NOT** `VCP 0xF2` (`0xF2` is Color Range).
> - **Errata (Section 2.1):** NVIDIA-only `NvAPI_GPU_GetActiveOutputs` wording is superseded by the multi-GPU `IRawDdcTransport` flow in Section 4.2 (`NVAPI` → `AMD ADL2` → `Intel IGCL`).

> **Target App:** `KTC-M27P6S-Control-Center-Unslop` (C# / .NET / WPF GUI + `KtcQuickControl` CLI)
> **Hardware Status:** **ALL 3 GPU VENDORS VERIFIED LIVE on KTC M27P6S (`SKG27AE`)** — NVIDIA (`nvapi64.dll`), AMD (`atiadlxx.dll`), and Intel (`ControlLib.dll`)!
> **Safety Profile:** **Volatile Scaler RAM ONLY** — zero SPI flash writes, zero EEPROM/NVRAM writes, zero calibration changes. Any mode switch (`4K ↔ FHD`) or power cycle automatically resets the register to factory `0x03`.

---

## 1. Why This Works (Hardware Summary)

In Dual-Mode `FHD @ 320 Hz` (`1920 × 1080`), the `MT9802` (`MST9U6`) scaler drives the `M270QAN07.SXO` panel at **`3840 × 1080 @ 320 Hz`**:
- **Vertical (Y):** `1080 → 1080` 1:1 bypass (`SC_BK23_12..15 = 0x00000000`, `SC_BK23_17 = 0x00`) + T-Con hardware 2-line simultaneous driving (already pixel-exact `2×`).
- **Horizontal (X):** `1920 → 3840` (`SC_BK23_0E..11 = 0x01080000` → `HSP_EN = 1`, exact ratio `0x080000 = 0.5000` = `2.0×`). Firmware `XRule` hardcodes **`SC_BK23_16 = 0x03`** (`HSP_Y = Bilinear`, `HSP_C = Bilinear`), causing horizontal softness.
- **The Fix:** Writing **`SC_BK23_16 = 0x00`** (`HSP_Y = Bypass`, `HSP_C = Bypass`) over raw DDC/CI (`0xCC 0xA7`) disables the 2-tap bilinear filter while keeping `HSP_EN = 1` (`2.0×`) active — turning `HSP` into **hardware nearest-neighbor `2×1` pixel duplication**. Result: **true native `1920 × 1080 @ 320 Hz` `2×2` integer scaling** across the entire desktop and all games, 0 ms added lag, full `320 Hz`, G-Sync, and HDR.

> **Important:** Win32 `dxva2.dll` (`GetVCPFeature`/`SetVCPFeature`) **cannot** send top-level DDC/CI command `0xCC`. This feature **requires raw I2C** via the GPU vendor's display driver:
> - **NVIDIA (`nvapi64.dll`):** `NvAPI_I2CWrite` / `NvAPI_I2CRead` — **hardware-verified live**.
> - **AMD (`atiadlxx.dll`, ADL2):** `ADL2_Display_DDCBlockAccess_Get` — **hardware-verified live** (Ryzen 7800X3D Radeon iGPU).
> - **Intel (`ControlLib.dll`, IGCL):** `ctlI2CAccess` — **hardware-verified live** (Intel Iris Xe over HDMI; requires **Admin** elevation for `OpType = Write`, otherwise returns `0x40000006`!).
> - **Multi-GPU / Hybrid Rule:** Always probe **ALL** installed vendor transports (`NVAPI` → `AMD ADL2` → `Intel IGCL`) until one actually owns the active **`SKG27AE`** EDID! Do **not** stop at the first loaded DLL (otherwise hybrid systems like RTX dGPU + Ryzen/Intel iGPU will fail if the monitor is plugged into the iGPU). If no backend owns `SKG27AE`, hide/disable the control cleanly with a tooltip.

---

## 2. Hard Safety Rules (MUST ENFORCE IN CODE)

1. **Strict EDID Lock (`SKG27AE` ONLY):**
   - Never assume display index `0` or primary monitor!
   - Enumerate every active GPU output via `NvAPI_GPU_GetActiveOutputs` + `NvAPI_GPU_GetEDID` (`NV_EDID_V3`).
   - Decode bytes `8..11` (3-letter PnP ID + little-endian 16-bit Product ID) and lock **strictly** to **`"SKG27AE"`** (`4D 67 AE 27`). Abort immediately if not found.
2. **Strict Register & Value Whitelist:**
   - Hardcode ONLY these RIU addresses as `private const uint`:
     - `REG_HSP_RATIO_0..3`: `0x0014230E..0x00142311` (**READ-ONLY**)
     - `REG_VSP_RATIO_0..3`: `0x00142312..0x00142315` (**READ-ONLY**)
     - `REG_HSP_FILTER`: `0x00142316` (**READ + WRITE**, **ONLY** values **`0x00`** or **`0x03`** allowed!)
   - **NEVER** expose arbitrary `0xCC 0xA7` address/value writing via CLI args, config files, or UI.
3. **Mandatory Handshake + Active 2× Dual-Mode Pre-Check Before Enabling (`0x00`):**
   - Before writing `0x00`:
     1. Verify MStar `0xCC` protocol via read-only handshake `0xCC 0xF1` → must return `EF CD AB 89` (or `0xCC 0x3A` → `"1.2.3\0"`).
     2. Read `0x0014230E..0x00142311` (4 bytes LE) → **MUST equal `0x01080000`** (`HSP_EN = 1`, exact `2.0×` horizontal scale).
     3. Read `0x00142312..0x00142315` (4 bytes LE) → **MUST equal `0x00000000`** (`VSP_EN = 0`, 1:1 vertical).
     4. If `HSP_RATIO != 0x01080000` (e.g., monitor is in `4K @ 160 Hz` where `SC_BK23_16` is already `0x00` and `HSP_EN = 0`), **do NOT write** — return `HspResult.NotInDualModeFhd` and inform the user ("Available only in FHD 320 Hz Dual-Mode").
4. **NEVER Block Restore (`0x03`) on a Failed Preliminary Read:**
   - **Root cause of the prototype bug (`0xFFFFFFFD` / `-3`):** In the initial script, `-Mode off` aborted without writing `0x03` whenever the preliminary `BEFORE` read returned a stale I2C frame (`rx[0] != 0x6E || rx[1] != 0x81`).
   - **Mandatory fix:** `DisableIntegerScaling()` (`Restore 0x03`) MUST proceed directly to `SetAndVerify(0x00142316, 0x03)` even if `BEFORE` read failed (still checking EDID lock + `HSP_RATIO == 0x01080000` only if readable, or unconditionally writing `0x03` when user explicitly requests restore in Dual-Mode).

---

## 3. Bulletproof I2C / DDC/CI Transport Layer

### 3.1 Prevent DDC Bus Collisions (CRITICAL FOR GUI APP)
A GUI app that polls `dxva2.dll` (`GetVCPFeature`) on a background timer **WILL collide** on the I2C bus with `NvAPI_I2CWrite`/`NvAPI_I2CRead`, producing shifted/stale `rx` buffers (`rx[0] != 0x6E`, error `-3`).
- **Required Fix:** Put ALL `dxva2.dll` VCP calls AND ALL raw `NvAPI_I2C*` calls behind ONE shared **`SemaphoreSlim` / `lock` (`MonitorDdcBusLock`)** with a minimum **`60 ms` inter-command guard** after releasing the lock.

### 3.2 Exact Wire Protocol (`0xCC`)
- **I2C 7-bit address:** `0x37` → NVAPI 8-bit shifted **`0x6E`** (write) / **`0x6F`** (read).
- **Write packet:** `regAddr = [0x51]` (`regAddrSize = 1`), `data = [0x80 | payload.Length, payload..., checksum]`
  - `checksum = (byte)(0x6E ^ 0x51 ^ lenByte ^ payload[0] ^ ... ^ payload[n-1])`
- **Read reply format:** `regAddrSize = 0`, `i2cDevAddress = 0x6F`, read `readLen` bytes:
  - `rx[0]` MUST be `0x6E` (source address)
  - `rx[1]` MUST be `0x80 | expectedPayloadLen` (`0x81` for 1-byte `0xA8` read, `0x84` for `0xF1` handshake)
  - `rx[2 .. 2+len-1]` = reply payload bytes
  - `rx[2+len]` = XOR checksum: **`0x50 ^ rx[0] ^ rx[1] ^ rx[2] ^ ... ^ rx[2+len-1]`** (note: `0x50` = host virtual address in DDC/CI reply checksum!)

| Operation | `payload` (Write to `0x6E`, reg `0x51`) | Expected Reply (`0x6F`) |
|---|---|---|
| Handshake (`0xF1`) | `CC F1` (`len=2`, `0x82`) | `6E 84 EF CD AB 89 BA` |
| Proto Ver (`0x3A`) | `CC 3A` (`len=2`, `0x82`) | `6E 86 31 2E 32 2E 33 00 88` |
| RIU Read (`0xA8`) | `CC A8 A3 A2 A1 A0` (`len=6`, `0x86`, big-endian 32-bit addr) | `6E 81 <val> <chk>` |
| RIU Write (`0xA7`) | `CC A7 A3 A2 A1 A0 <val>` (`len=7`, `0x87`, no reply) | None (`Sleep(80)` then verify with `0xA8`) |

### 3.3 Retry & Readback Verification Rules (Eliminates `-3` / Flaky Toggles)
1. **`ReadRiuByte(addr)`:**
   - Loop up to **5 attempts**.
   - On attempt > 0: `Thread.Sleep(120)` before retrying.
   - `DdcWrite` → `Thread.Sleep(80)` → `DdcRead(8)`.
   - Validate `rx[0] == 0x6E`, `rx[1] == 0x81`, and `rx[3] == (byte)(0x50 ^ rx[0] ^ rx[1] ^ rx[2])`.
   - If invalid, retry; only fail after all 5 attempts fail (returning diagnostic error + raw hex bytes for logs).
2. **`SetAndVerifyRiuByte(addr, targetVal)`:**
   - Loop up to **3 attempts**:
     - Send `0xCC 0xA7` write → `Thread.Sleep(80)` → `ReadRiuByte(addr)`.
     - Return `Success` **ONLY IF** `readback == targetVal`.
     - Otherwise `Thread.Sleep(120)` and retry.
3. **Never Trust Fire-and-Forget Writes:** Always update UI toggle state from the verified `readback` value, never optimistically.

---

## 4. Production C# Blueprint (`NvApiHspService.cs`)

Use exact `Pack = 8` structs on x64 (`nvapi64.dll`):

```csharp
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace KtcControlCenter.Hardware;

public enum HspModeStatus
{
    UnsupportedGpuOrNoNvApi,
    MonitorNotFound,
    ProtocolMismatch,
    NotInDualModeFhd,      // e.g. 4K 160 Hz (HSP_EN == 0)
    BilinearStock,         // SC_BK23_16 == 0x03 in FHD 320 Hz
    IntegerNearestActive,  // SC_BK23_16 == 0x00 in FHD 320 Hz
    IoError
}

public sealed record HspOperationResult(
    bool Success,
    HspModeStatus Status,
    int? RawFilterByte = null,
    uint? HspRatioReg = null,
    string? Message = null);

public sealed class NvApiHspService
{
    // Whitelisted volatile RIU registers ONLY (never expose arbitrary writes)
    private const uint REG_HSP_RATIO_BASE = 0x0014230E; // 4 bytes LE: 0x01080000 in 1920->3840
    private const uint REG_VSP_RATIO_BASE = 0x00142312; // 4 bytes LE: 0x00000000 in 1080->1080
    private const uint REG_HSP_FILTER     = 0x00142316; // 0x03 = Bilinear (stock), 0x00 = Bypass/Nearest

    private const uint EXPECTED_HSP_2X_RATIO = 0x01080000;
    private const uint EXPECTED_VSP_BYPASS   = 0x00000000;
    private const byte VAL_INTEGER_NEAREST   = 0x00;
    private const byte VAL_BILINEAR_STOCK    = 0x03;

    // Shared lock: MUST ALSO wrap all dxva2.dll VCP calls in DdcciHelper!
    public static readonly SemaphoreSlim SharedDdcBusLock = new(1, 1);

    [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr NvAPI_QueryInterface(uint id);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvAPI_Initialize_t();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvAPI_EnumPhysicalGPUs_t([Out] IntPtr[] handles, out uint count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvAPI_GPU_GetActiveOutputs_t(IntPtr gpuHandle, out uint pOutputsMask);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvAPI_GPU_GetEDID_t(IntPtr gpuHandle, uint displayOutputId, ref NV_EDID_V3 pEDID);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvAPI_I2CWrite_t(IntPtr gpuHandle, ref NV_I2C_INFO_V3 pI2cInfo);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvAPI_I2CRead_t(IntPtr gpuHandle, ref NV_I2C_INFO_V3 pI2cInfo);

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct NV_EDID_V3
    {
        public uint version; // Marshal.SizeOf<NV_EDID_V3>() | (3 << 16) == 0x00030110
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
        public byte[] EDID_Data;
        public uint sizeofEDID;
        public uint edidId;
        public uint offset;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct NV_I2C_INFO_V3
    {
        public uint version; // Marshal.SizeOf<NV_I2C_INFO_V3>() | (3 << 16) == 0x00030040 on x64
        public uint displayMask;
        public byte bIsDDCPort;
        public byte i2cDevAddress;
        public IntPtr pbI2cRegAddress;
        public uint regAddrSize;
        public IntPtr pbData;
        public uint cbSize;
        public uint i2cSpeed;
        public uint i2cSpeedKhz;
        public byte portId;
        public uint bIsPortIdSet;
    }

    private NvAPI_Initialize_t? _init;
    private NvAPI_EnumPhysicalGPUs_t? _enumGpus;
    private NvAPI_GPU_GetActiveOutputs_t? _getActive;
    private NvAPI_GPU_GetEDID_t? _getEdid;
    private NvAPI_I2CWrite_t? _i2cWrite;
    private NvAPI_I2CRead_t? _i2cRead;
    private bool _initialized;

    public bool TryInitialize()
    {
        if (_initialized) return true;
        try
        {
            _init      = GetFunc<NvAPI_Initialize_t>(0x0150E828);
            _enumGpus  = GetFunc<NvAPI_EnumPhysicalGPUs_t>(0xE5AC921F);
            _getActive = GetFunc<NvAPI_GPU_GetActiveOutputs_t>(0xE3E89B6F);
            _getEdid   = GetFunc<NvAPI_GPU_GetEDID_t>(0x37D32E69);
            _i2cWrite  = GetFunc<NvAPI_I2CWrite_t>(0xE812EB07);
            _i2cRead   = GetFunc<NvAPI_I2CRead_t>(0x2FDE12C5);
            _initialized = _init() == 0;
            return _initialized;
        }
        catch { return false; }
    }

    private static T GetFunc<T>(uint id) where T : Delegate
    {
        IntPtr p = NvAPI_QueryInterface(id);
        if (p == IntPtr.Zero) throw new EntryPointNotFoundException($"NvAPI 0x{id:X8}");
        return Marshal.GetDelegateForFunctionPointer<T>(p);
    }

    private bool TryFindSkg27ae(out IntPtr gpu, out uint mask)
    {
        gpu = IntPtr.Zero; mask = 0;
        if (!TryInitialize()) return false;

        var gpus = new IntPtr[64];
        if (_enumGpus!(gpus, out uint count) != 0) return false;

        for (int g = 0; g < count; g++)
        {
            if (_getActive!(gpus[g], out uint active) != 0) continue;
            for (int bit = 0; bit < 32; bit++)
            {
                uint m = 1u << bit;
                if ((active & m) == 0) continue;
                var edid = new NV_EDID_V3
                {
                    version = (uint)(Marshal.SizeOf<NV_EDID_V3>() | (3 << 16)),
                    EDID_Data = new byte[256]
                };
                if (_getEdid!(gpus[g], m, ref edid) != 0 || edid.sizeofEDID < 128) continue;

                ushort mfg = (ushort)((edid.EDID_Data[8] << 8) | edid.EDID_Data[9]);
                ushort pid = (ushort)(edid.EDID_Data[10] | (edid.EDID_Data[11] << 8));
                string id = $"{(char)(((mfg >> 10) & 31) + 64)}{(char)(((mfg >> 5) & 31) + 64)}{(char)((mfg & 31) + 64)}{pid:X4}";
                if (id == "SKG27AE") { gpu = gpus[g]; mask = m; return true; }
            }
        }
        return false;
    }

    private int DdcWriteRaw(IntPtr gpu, uint mask, byte[] payload)
    {
        byte lenByte = (byte)(0x80 | payload.Length);
        var tx = new byte[payload.Length + 2];
        tx[0] = lenByte;
        Buffer.BlockCopy(payload, 0, tx, 1, payload.Length);
        byte chk = (byte)(0x6E ^ 0x51 ^ lenByte);
        for (int i = 0; i < payload.Length; i++) chk ^= payload[i];
        tx[^1] = chk;

        var reg = new byte[] { 0x51 };
        var hReg = GCHandle.Alloc(reg, GCHandleType.Pinned);
        var hTx  = GCHandle.Alloc(tx, GCHandleType.Pinned);
        try
        {
            var info = new NV_I2C_INFO_V3
            {
                version = (uint)(Marshal.SizeOf<NV_I2C_INFO_V3>() | (3 << 16)),
                displayMask = mask, bIsDDCPort = 1, i2cDevAddress = 0x6E,
                pbI2cRegAddress = hReg.AddrOfPinnedObject(), regAddrSize = 1,
                pbData = hTx.AddrOfPinnedObject(), cbSize = (uint)tx.Length,
                i2cSpeed = 0xFFFF, i2cSpeedKhz = 0
            };
            return _i2cWrite!(gpu, ref info);
        }
        finally { hReg.Free(); hTx.Free(); }
    }

    private bool DdcReadRaw(IntPtr gpu, uint mask, byte[] rx)
    {
        var hRx = GCHandle.Alloc(rx, GCHandleType.Pinned);
        try
        {
            var info = new NV_I2C_INFO_V3
            {
                version = (uint)(Marshal.SizeOf<NV_I2C_INFO_V3>() | (3 << 16)),
                displayMask = mask, bIsDDCPort = 1, i2cDevAddress = 0x6F,
                pbI2cRegAddress = IntPtr.Zero, regAddrSize = 0,
                pbData = hRx.AddrOfPinnedObject(), cbSize = (uint)rx.Length,
                i2cSpeed = 0xFFFF, i2cSpeedKhz = 0
            };
            return _i2cRead!(gpu, ref info) == 0;
        }
        finally { hRx.Free(); }
    }

    private bool VerifyMstarHandshake(IntPtr gpu, uint mask)
    {
        byte[] cmd = { 0xCC, 0xF1 };
        byte[] rx = new byte[10];
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (attempt > 0) Thread.Sleep(120);
            if (DdcWriteRaw(gpu, mask, cmd) != 0) continue;
            Thread.Sleep(80);
            if (!DdcReadRaw(gpu, mask, rx)) continue;
            if (rx[0] == 0x6E && rx[1] == 0x84 &&
                rx[2] == 0xEF && rx[3] == 0xCD && rx[4] == 0xAB && rx[5] == 0x89)
            {
                byte chk = (byte)(0x50 ^ rx[0] ^ rx[1] ^ rx[2] ^ rx[3] ^ rx[4] ^ rx[5]);
                if (rx[6] == chk) return true;
            }
        }
        return false;
    }

    private bool TryReadRiuByte(IntPtr gpu, uint mask, uint addr, out byte val)
    {
        val = 0;
        byte[] cmd = { 0xCC, 0xA8, (byte)(addr >> 24), (byte)(addr >> 16), (byte)(addr >> 8), (byte)addr };
        byte[] rx = new byte[8];
        for (int attempt = 0; attempt < 5; attempt++)
        {
            if (attempt > 0) Thread.Sleep(120);
            if (DdcWriteRaw(gpu, mask, cmd) != 0) continue;
            Thread.Sleep(80);
            if (!DdcReadRaw(gpu, mask, rx)) continue;
            if (rx[0] != 0x6E || rx[1] != 0x81) continue;
            byte expectChk = (byte)(0x50 ^ rx[0] ^ rx[1] ^ rx[2]);
            if (rx[3] != expectChk) continue;
            val = rx[2];
            return true;
        }
        return false;
    }

    private bool TryReadRiuUInt32LE(IntPtr gpu, uint mask, uint baseAddr, out uint value)
    {
        value = 0;
        for (uint i = 0; i < 4; i++)
        {
            if (!TryReadRiuByte(gpu, mask, baseAddr + i, out byte b)) return false;
            value |= (uint)b << (int)(i * 8);
        }
        return true;
    }

    private bool TryWriteAndVerifyFilter(IntPtr gpu, uint mask, byte targetVal, out byte actualVal)
    {
        actualVal = 0xFF;
        if (targetVal != VAL_INTEGER_NEAREST && targetVal != VAL_BILINEAR_STOCK)
            throw new ArgumentOutOfRangeException(nameof(targetVal));

        byte[] cmd = { 0xCC, 0xA7, 0x00, 0x14, 0x23, 0x16, targetVal };
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (attempt > 0) Thread.Sleep(120);
            if (DdcWriteRaw(gpu, mask, cmd) != 0) continue;
            Thread.Sleep(80);
            if (TryReadRiuByte(gpu, mask, REG_HSP_FILTER, out actualVal) && actualVal == targetVal)
                return true;
        }
        return false;
    }

    public HspOperationResult GetStatus()
    {
        SharedDdcBusLock.Wait();
        try
        {
            if (!TryInitialize()) return new(false, HspModeStatus.UnsupportedGpuOrNoNvApi, Message: "NVAPI unavailable");
            if (!TryFindSkg27ae(out var gpu, out var mask)) return new(false, HspModeStatus.MonitorNotFound, Message: "SKG27AE not found");
            if (!VerifyMstarHandshake(gpu, mask)) return new(false, HspModeStatus.ProtocolMismatch, Message: "0xCC handshake failed");

            if (!TryReadRiuUInt32LE(gpu, mask, REG_HSP_RATIO_BASE, out uint hspRatio) ||
                !TryReadRiuUInt32LE(gpu, mask, REG_VSP_RATIO_BASE, out uint vspRatio) ||
                !TryReadRiuByte(gpu, mask, REG_HSP_FILTER, out byte filter))
                return new(false, HspModeStatus.IoError, Message: "RIU read failed after retries");

            if (hspRatio != EXPECTED_HSP_2X_RATIO || vspRatio != EXPECTED_VSP_BYPASS)
                return new(true, HspModeStatus.NotInDualModeFhd, filter, hspRatio, "Monitor not in 1920x1080 Dual-Mode");

            return filter == VAL_INTEGER_NEAREST
                ? new(true, HspModeStatus.IntegerNearestActive, filter, hspRatio, "Native 2x2 Integer Scaling ACTIVE")
                : new(true, HspModeStatus.BilinearStock, filter, hspRatio, "Stock Bilinear (0x03) active");
        }
        finally
        {
            Thread.Sleep(60);
            SharedDdcBusLock.Release();
        }
    }

    public HspOperationResult SetIntegerScaling(bool enable)
    {
        SharedDdcBusLock.Wait();
        try
        {
            if (!TryInitialize()) return new(false, HspModeStatus.UnsupportedGpuOrNoNvApi, Message: "NVAPI unavailable");
            if (!TryFindSkg27ae(out var gpu, out var mask)) return new(false, HspModeStatus.MonitorNotFound, Message: "SKG27AE not found");
            if (!VerifyMstarHandshake(gpu, mask)) return new(false, HspModeStatus.ProtocolMismatch, Message: "0xCC handshake failed");

            if (enable)
            {
                // Strict pre-check BEFORE enabling 0x00
                if (!TryReadRiuUInt32LE(gpu, mask, REG_HSP_RATIO_BASE, out uint hspRatio) ||
                    !TryReadRiuUInt32LE(gpu, mask, REG_VSP_RATIO_BASE, out uint vspRatio))
                    return new(false, HspModeStatus.IoError, Message: "Failed to verify HSP/VSP ratio");

                if (hspRatio != EXPECTED_HSP_2X_RATIO || vspRatio != EXPECTED_VSP_BYPASS)
                    return new(false, HspModeStatus.NotInDualModeFhd, HspRatioReg: hspRatio,
                        Message: "Refused: switch monitor to 1920x1080 Dual-Mode first");
            }

            // NOTE: When disabling (enable == false), NEVER abort on a failed BEFORE read!
            byte target = enable ? VAL_INTEGER_NEAREST : VAL_BILINEAR_STOCK;
            bool ok = TryWriteAndVerifyFilter(gpu, mask, target, out byte actual);
            return new(ok,
                ok ? (enable ? HspModeStatus.IntegerNearestActive : HspModeStatus.BilinearStock) : HspModeStatus.IoError,
                actual,
                Message: ok ? $"Verified SC_BK23_16 = 0x{actual:X2}" : $"Write/verify failed (readback 0x{actual:X2})");
        }
        finally
        {
            Thread.Sleep(60);
            SharedDdcBusLock.Release();
        }
    }
}
```

---

## 4.2 Multi-GPU Transport Abstraction (`IRawDdcTransport`: NVIDIA / AMD / Intel)

Refactor raw I2C transport behind a single 3-method interface so `HspScalingService` contains **all** safety checks, retries, checksum validation, and `SharedDdcBusLock` in one place, while each GPU vendor only implements raw `Write` / `Read` / `FindSkg27ae`:

```csharp
public interface IRawDdcTransport : IDisposable
{
    string VendorName { get; }          // "NVIDIA NVAPI", "AMD ADL2", "Intel IGCL"
    bool RequiresAdminForWrite { get; } // false for NVAPI/ADL2, true for Intel IGCL
    bool TryBindSkg27ae();              // Must verify EDID bytes 8..11 == "SKG27AE"
    int DdcWriteRaw(byte[] payload);    // Sends 0x51, [0x80|len, payload..., chk] to 0x6E
    bool DdcReadRaw(byte[] rxBuffer);   // Reads rxBuffer.Length bytes from 0x6F
}
```

### Multi-GPU Resolution Order (`HspTransportFactory`)
Try in order: `[NvApiRawDdcTransport, Adl2RawDdcTransport, IgclRawDdcTransport]`. Return the **first** transport where `TryBindSkg27ae() == true` (NEVER stop just because a DLL loaded!).

### Backend B — AMD Radeon (`atiadlxx.dll` / ADL2 — Hardware-Verified Live!)
- **CRITICAL:** Use **`ADL2_Display_DDCBlockAccess_Get`**, NOT `ADL2_Display_WriteAndReadI2C`! (`DDCBlockAccess_Get` targets `(adapterIndex, displayLogicalIndex)` directly on both HDMI and DP with zero `iLine` guessing.)
- **Exports:**
  - `ADL2_Main_Control_Create(ADL_MAIN_MALLOC_CALLBACK callback, int iEnumConnectedAdapters, out IntPtr context)`
  - `ADL2_Adapter_NumberOfAdapters_Get(IntPtr context, out int numAdapters)`
  - `ADL2_Display_DisplayInfo_Get(IntPtr context, int adapterIndex, out int numDisplays, out IntPtr displayInfo, int forceDetect)`
  - `ADL2_Display_EdidData_Get(IntPtr context, int adapterIndex, int displayIndex, ref ADLDisplayEDIDData edidData)` → check EDID bytes `8..11 == "SKG27AE"` (`iEDIDSize >= 128`).
  - `ADL2_Display_DDCBlockAccess_Get(IntPtr context, int adapterIndex, int displayIndex, int iOption, int iCommandIndex, int iSendMsgLen, byte[] sendBuf, ref int recvMsgLen, byte[]? recvBuf)`
- **Exact Split Write + Sleep + Read Pattern (Verified Live on AMD Radeon):**
  - **NEVER** pass both `sendBuf` and `recvBuf` in one call — doing so reads immediately with 0 ms delay and returns a DDC/CI Null Message (`6E 80 BE`).
  - **Write (`DdcWriteRaw`):** `sendBuf = [0x6E, 0x51, 0x80|len, payload..., chk]`, `recvMsgLen = 0`, `recvBuf = null`, `iOption = 0`, `iCommandIndex = 0`.
  - **Delay:** `Thread.Sleep(80)` (handled by caller).
  - **Read (`DdcReadRaw`):** `sendBuf = [0x6F]`, `iSendMsgLen = 1`, `recvMsgLen = rx.Length`, `recvBuf = rx`, `iOption = 0`, `iCommandIndex = 0`. (Note: passing `sendLen = 0, sendBuf = null` returns `-3` `ADL_ERR_INVALID_PARAM`!)

### Backend C — Intel Arc / Xe iGPU (`ControlLib.dll` / IGCL — Hardware-Verified Live!)
- **Exports:**
  - `ctlInit(ref ctl_init_args_t initArgs, out IntPtr apiHandle)` (`AppVersion = 0x00010000`)
  - `ctlEnumerateDevices(IntPtr apiHandle, ref uint count, IntPtr[] devices)`
  - `ctlEnumerateDisplayOutputs(IntPtr device, ref uint count, IntPtr[] outputs)`
  - `ctlEdidManagement(IntPtr output, ref ctl_edid_management_args_t args)` — **IMPORTANT:** on some Intel Iris Xe drivers this returns unsupported; **MUST include direct I2C EDID fallback** (`ctlI2CAccess` reading 128 bytes from `Address = 0xA0` → 8-bit mode `0x6E`/`0x6F`, or `Address = 0x50` → 7-bit mode `0x37`/`0x37`)!
  - `ctlI2CAccess(IntPtr displayOutput, ref ctl_i2c_access_args_t args)`
- **Exact Verified `ctl_i2c_access_args_t` Struct (`Pack = 8` on x64, 168 bytes):**
  ```csharp
  [StructLayout(LayoutKind.Sequential, Pack = 8)]
  private struct ctl_i2c_access_args_t
  {
      public uint Size;       // (uint)Marshal.SizeOf<ctl_i2c_access_args_t>() == 168
      public byte Version;    // 0
      public uint DataSize;   // tx.Length (write) or rx.Length (read), max 128
      public uint Address;    // 0x6E (write) / 0x6F (read) in 8-bit mode, or 0x37 in 7-bit mode (auto-detected from EDID 0xA0 vs 0x50!)
      public uint OpType;     // 1 = READ, 2 = WRITE (Write requires Admin!)
      public uint Offset;     // 0x51 (write), 0x00 (read)
      public uint Flags;      // 2 = CTL_I2C_FLAG_1BYTE_INDEX (write), 0 (read)
      public ulong RAD;       // 0
      [MarshalAs(UnmanagedType.ByValArray, SizeConst = 128)] public byte[] Data; // INLINE 128-byte buffer (NOT a pointer!)
  }
  ```
- **Verified Live Behavior & Gotchas:**
  - **Admin Elevation Check:** Non-admin `ctlI2CAccess(OpType = WRITE)` returns exact code **`0x40000006`** (`CTL_RESULT_ERROR_INSUFFICIENT_PERMISSIONS`). Catch `0x40000006` explicitly in UI and display: *"Intel GPU raw DDC/CI requires running as Administrator."*
  - **HDMI vs DP Note:** `ctlI2CAccess` is verified live on Intel HDMI; for DisplayPort outputs on Intel Arc/Xe, IGCL uses `ctlAUXAccess` (`CTL_AUX_FLAG_I2C_AUX`) if `ctlI2CAccess` returns unsupported.
  - Reference working implementation for all 3 vendors: `ktc_hsp_integer.ps1`.

---

## 5. Auto-Reapply on Dual-Mode Switch (Recommended UX)

Because the monitor firmware re-runs `PQ_LoadScalingTable` (resetting `SC_BK23_16` back to `0x03`) every time the user switches into `1920 × 1080 @ 320 Hz` or wakes from standby:

1. **Settings Checkbox:** `"Auto-apply Crisp 2×2 Integer Scaling in FHD 320 Hz"` (persisted in user settings JSON, default `false`).
2. **Trigger Events:**
   - `Microsoft.Win32.SystemEvents.DisplaySettingsChanged`
   - `Microsoft.Win32.SystemEvents.PowerModeChanged` (`PowerModes.Resume`)
   - Right after the app itself triggers Dual-Mode via VCP `0xF2`.
3. **Debounce & Delay (CRITICAL):**
   - Debounce multiple `DisplaySettingsChanged` events (Windows fires 2–3 in a row during HPD re-train).
   - Wait **`1500 ms`** after the last event so `MT9802` finishes HPD + `PQ_LoadScalingTable`, then run `SetIntegerScaling(true)` on a background thread (`Task.Run`).
   - If monitor switched back to `4K 160 Hz`, `SetIntegerScaling(true)` safely returns `NotInDualModeFhd` and does **zero writes**.
4. **UI & CLI Surface:**
   - **GUI:** Toggle switch in Display/Dual-Mode section (`"Crisp 2×2 Integer (FHD 320 Hz)"`) + live badge (`Active (0x00)` / `Stock Bilinear (0x03)` / `Only in FHD 320 Hz`) + `"Auto-apply on 320 Hz"` checkbox. Disable cleanly with tooltip if `UnsupportedGpuOrNoNvApi`.
   - **CLI (`KtcQuickControl`):**
     - `--fhd-integer status`
     - `--fhd-integer on`
     - `--fhd-integer off`

---

## 6. Verification Checklist (Before Marking Done)

1. **4K Safety Test:** In `3840 × 2160 @ 160 Hz`, run `SetIntegerScaling(true)` → MUST return `NotInDualModeFhd` with **zero I2C writes**.
2. **Rapid Toggle Stress Test (10×):** In `1920 × 1080 @ 320 Hz`, run `on → off → on → off` 10 times back-to-back while GUI background VCP polling is running → **10/10 MUST succeed** with verified `0x00` / `0x03` readback (proves `SharedDdcBusLock` + retry loop fixed the `-3` bug permanently).
3. **Auto-Reapply Test:** Toggle Dual-Mode `4K → FHD 320 Hz` → after ~1.5 s, verify `GetStatus()` reports `IntegerNearestActive (0x00)`.
4. **Volatility Check:** Unplug/power-cycle monitor → verify `SC_BK23_16` automatically returns to stock `0x03`.
