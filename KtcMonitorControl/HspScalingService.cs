using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace KtcMonitorControl
{
    public enum HspModeStatus
    {
        UnsupportedGpuOrNoTransport,
        MonitorNotFound,
        AdminRequired,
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
        string? VendorName = null,
        string? Message = null);

    public sealed record FactoryCalibrationTelemetry(
        bool Success,
        bool AdminRequired = false,
        string? VendorName = null,
        string? Protocol = null,
        string? Version = null,
        byte[]? FactoryWbRgbGain = null,
        byte[]? ActiveLutSlot = null,
        byte[]? CalibrationHeader = null,
        byte[]? Capabilities = null,
        byte[]? GamutMeta = null,
        byte[]? PresetLutMeta = null,
        byte[]? HdrLdState = null,
        byte[]? SixAxisLuma = null,
        string? Message = null);

    public interface IRawDdcTransport : IDisposable
    {
        string VendorName { get; }
        bool RequiresAdminForWrite { get; }
        bool LastErrorWasAdminRequired { get; }
        bool TryBindSkg27ae();
        int DdcWriteRaw(byte[] payload);
        bool DdcReadRaw(byte[] rx);
    }

    internal static class RawDdcPacket
    {
        public static byte[] BuildWritePayload(byte[] payload)
        {
            byte lenByte = (byte)(0x80 | payload.Length);
            byte[] tx = new byte[payload.Length + 2];
            tx[0] = lenByte;
            Buffer.BlockCopy(payload, 0, tx, 1, payload.Length);
            byte chk = (byte)(0x6E ^ 0x51 ^ lenByte);
            for (int i = 0; i < payload.Length; i++) chk ^= payload[i];
            tx[^1] = chk;
            return tx;
        }

        public static string ParseEdidId(byte[]? edid)
        {
            if (edid == null || edid.Length < 12) return "";
            ushort mfg = (ushort)((edid[8] << 8) | edid[9]);
            ushort pid = (ushort)(edid[10] | (edid[11] << 8));
            return $"{(char)(((mfg >> 10) & 31) + 64)}{(char)(((mfg >> 5) & 31) + 64)}{(char)((mfg & 31) + 64)}{pid:X4}";
        }
    }

    // ==================== 1. NVIDIA NVAPI (nvapi64.dll) ====================
    internal sealed class NvApiRawDdcTransport : IRawDdcTransport
    {
        public string VendorName => "NVIDIA NVAPI";
        public bool RequiresAdminForWrite => false;
        public bool LastErrorWasAdminRequired => false;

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
            public uint version;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public byte[] EDID_Data;
            public uint sizeofEDID;
            public uint edidId;
            public uint offset;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 8)]
        private struct NV_I2C_INFO_V3
        {
            public uint version;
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

        private NvAPI_I2CWrite_t? _write;
        private NvAPI_I2CRead_t? _read;
        private IntPtr _gpu = IntPtr.Zero;
        private uint _mask = 0;

        private static T? GetFunc<T>(uint id) where T : Delegate
        {
            IntPtr p = NvAPI_QueryInterface(id);
            return p == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<T>(p);
        }

        public bool TryBindSkg27ae()
        {
            try
            {
                var init = GetFunc<NvAPI_Initialize_t>(0x0150E828);
                var enumGpus = GetFunc<NvAPI_EnumPhysicalGPUs_t>(0xE5AC921F);
                var getActive = GetFunc<NvAPI_GPU_GetActiveOutputs_t>(0xE3E89B6F);
                var getEdid = GetFunc<NvAPI_GPU_GetEDID_t>(0x37D32E69);
                _write = GetFunc<NvAPI_I2CWrite_t>(0xE812EB07);
                _read = GetFunc<NvAPI_I2CRead_t>(0x2FDE12C5);

                if (init == null || enumGpus == null || getActive == null || getEdid == null || _write == null || _read == null)
                    return false;
                if (init() != 0) return false;

                var gpus = new IntPtr[64];
                if (enumGpus(gpus, out uint count) != 0) return false;

                for (int g = 0; g < count; g++)
                {
                    if (getActive(gpus[g], out uint active) != 0) continue;
                    for (int bit = 0; bit < 32; bit++)
                    {
                        uint m = 1u << bit;
                        if ((active & m) == 0) continue;
                        var edid = new NV_EDID_V3
                        {
                            version = (uint)(Marshal.SizeOf<NV_EDID_V3>() | (3 << 16)),
                            EDID_Data = new byte[256]
                        };
                        if (getEdid(gpus[g], m, ref edid) == 0 && edid.sizeofEDID >= 128)
                        {
                            if (RawDdcPacket.ParseEdidId(edid.EDID_Data) == "SKG27AE")
                            {
                                _gpu = gpus[g];
                                _mask = m;
                                return true;
                            }
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        public int DdcWriteRaw(byte[] payload)
        {
            if (_write == null || _gpu == IntPtr.Zero) return -1;
            byte[] tx = RawDdcPacket.BuildWritePayload(payload);
            byte[] reg = { 0x51 };
            var hReg = GCHandle.Alloc(reg, GCHandleType.Pinned);
            var hTx = GCHandle.Alloc(tx, GCHandleType.Pinned);
            try
            {
                var info = new NV_I2C_INFO_V3
                {
                    version = (uint)(Marshal.SizeOf<NV_I2C_INFO_V3>() | (3 << 16)),
                    displayMask = _mask,
                    bIsDDCPort = 1,
                    i2cDevAddress = 0x6E,
                    pbI2cRegAddress = hReg.AddrOfPinnedObject(),
                    regAddrSize = 1,
                    pbData = hTx.AddrOfPinnedObject(),
                    cbSize = (uint)tx.Length,
                    i2cSpeed = 0xFFFF,
                    i2cSpeedKhz = 0
                };
                return _write(_gpu, ref info);
            }
            finally { hReg.Free(); hTx.Free(); }
        }

        public bool DdcReadRaw(byte[] rx)
        {
            if (_read == null || _gpu == IntPtr.Zero) return false;
            var hRx = GCHandle.Alloc(rx, GCHandleType.Pinned);
            try
            {
                var info = new NV_I2C_INFO_V3
                {
                    version = (uint)(Marshal.SizeOf<NV_I2C_INFO_V3>() | (3 << 16)),
                    displayMask = _mask,
                    bIsDDCPort = 1,
                    i2cDevAddress = 0x6F,
                    pbI2cRegAddress = IntPtr.Zero,
                    regAddrSize = 0,
                    pbData = hRx.AddrOfPinnedObject(),
                    cbSize = (uint)rx.Length,
                    i2cSpeed = 0xFFFF,
                    i2cSpeedKhz = 0
                };
                return _read(_gpu, ref info) == 0;
            }
            finally { hRx.Free(); }
        }

        public void Dispose() { }
    }

    // ==================== 2. AMD ADL2 (atiadlxx.dll) ====================
    internal sealed class Adl2RawDdcTransport : IRawDdcTransport
    {
        public string VendorName => "AMD ADL2";
        public bool RequiresAdminForWrite => false;
        public bool LastErrorWasAdminRequired => false;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr ADL_Main_Memory_Alloc_t(int size);

        [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int ADL2_Main_Control_Create(ADL_Main_Memory_Alloc_t callback, int iEnumConnectedAdapters, out IntPtr context);
        [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int ADL2_Main_Control_Destroy(IntPtr context);
        [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int ADL2_Adapter_NumberOfAdapters_Get(IntPtr context, out int numAdapters);
        [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int ADL2_Display_DisplayInfo_Get(IntPtr context, int adapterIndex, out int numDisplays, out IntPtr lpInfo, int forceDetect);
        [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int ADL2_Display_EdidData_Get(IntPtr context, int adapterIndex, int displayIndex, ref ADLDisplayEDIDData edidData);
        [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int ADL2_Display_DDCBlockAccess_Get(IntPtr context, int adapterIndex, int displayIndex, int iOption, int iCommandIndex,
            int iSendMsgLen, byte[] lpucSendMsgBuf, ref int lpulRecvMsgLen, byte[]? lpucRecvMsgBuf);

        [StructLayout(LayoutKind.Sequential)]
        private struct ADLDisplayID
        {
            public int iDisplayLogicalIndex;
            public int iDisplayPhysicalIndex;
            public int iDisplayLogicalAdapterIndex;
            public int iDisplayPhysicalAdapterIndex;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        private struct ADLDisplayInfo
        {
            public ADLDisplayID displayID;
            public int iDisplayControllerIndex;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strDisplayManufacturerName;
            public int iDisplayType;
            public int iDisplayOutputType;
            public int iDisplayConnector;
            public int iDisplayInfoMask;
            public int iDisplayInfoValue;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ADLDisplayEDIDData
        {
            public int iSize;
            public int iFlag;
            public int iEDIDSize;
            public int iBlockIndex;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public byte[] cEDIDData;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)] public int[] iReserved;
        }

        private IntPtr _ctx = IntPtr.Zero;
        private int _adapterIdx = -1;
        private int _displayIdx = -1;
        private readonly List<IntPtr> _allocs = new();
        private ADL_Main_Memory_Alloc_t? _allocCb;

        private IntPtr AllocMem(int size)
        {
            IntPtr p = Marshal.AllocHGlobal(size);
            _allocs.Add(p);
            return p;
        }

        public bool TryBindSkg27ae()
        {
            try
            {
                _allocCb = AllocMem;
                if (ADL2_Main_Control_Create(_allocCb, 1, out _ctx) != 0 || _ctx == IntPtr.Zero) return false;
                if (ADL2_Adapter_NumberOfAdapters_Get(_ctx, out int numAdapters) != 0 || numAdapters <= 0) return false;

                for (int a = 0; a < numAdapters; a++)
                {
                    if (ADL2_Display_DisplayInfo_Get(_ctx, a, out int numDisp, out IntPtr pDisp, 0) != 0 || pDisp == IntPtr.Zero)
                        continue;

                    int stride = Marshal.SizeOf<ADLDisplayInfo>();
                    for (int d = 0; d < numDisp; d++)
                    {
                        var info = Marshal.PtrToStructure<ADLDisplayInfo>(IntPtr.Add(pDisp, d * stride));
                        if ((info.iDisplayInfoValue & 1) == 0) continue; // not connected

                        var edid = new ADLDisplayEDIDData
                        {
                            iSize = Marshal.SizeOf<ADLDisplayEDIDData>(),
                            iFlag = 0,
                            iBlockIndex = 0,
                            cEDIDData = new byte[256],
                            iReserved = new int[4]
                        };
                        int dispIdx = info.displayID.iDisplayLogicalIndex;
                        if (ADL2_Display_EdidData_Get(_ctx, a, dispIdx, ref edid) == 0 && edid.iEDIDSize >= 128)
                        {
                            if (RawDdcPacket.ParseEdidId(edid.cEDIDData) == "SKG27AE")
                            {
                                _adapterIdx = a;
                                _displayIdx = dispIdx;
                                return true;
                            }
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        public int DdcWriteRaw(byte[] payload)
        {
            if (_ctx == IntPtr.Zero || _adapterIdx < 0) return -1;
            byte[] body = RawDdcPacket.BuildWritePayload(payload);
            byte[] pkt = new byte[body.Length + 2];
            pkt[0] = 0x6E;
            pkt[1] = 0x51;
            Buffer.BlockCopy(body, 0, pkt, 2, body.Length);
            int recvLen = 0;
            return ADL2_Display_DDCBlockAccess_Get(_ctx, _adapterIdx, _displayIdx, 0, 0, pkt.Length, pkt, ref recvLen, null);
        }

        public bool DdcReadRaw(byte[] rx)
        {
            if (_ctx == IntPtr.Zero || _adapterIdx < 0) return false;
            byte[] readAddr = { 0x6F };
            int recvLen = rx.Length;
            return ADL2_Display_DDCBlockAccess_Get(_ctx, _adapterIdx, _displayIdx, 0, 0, 1, readAddr, ref recvLen, rx) == 0;
        }

        public void Dispose()
        {
            if (_ctx != IntPtr.Zero)
            {
                try { ADL2_Main_Control_Destroy(_ctx); } catch { }
                _ctx = IntPtr.Zero;
            }
            foreach (IntPtr p in _allocs)
            {
                try { Marshal.FreeHGlobal(p); } catch { }
            }
            _allocs.Clear();
        }
    }

    // ==================== 3. INTEL IGCL (ControlLib.dll) ====================
    internal sealed class IgclRawDdcTransport : IRawDdcTransport
    {
        public string VendorName => "Intel IGCL";
        public bool RequiresAdminForWrite => true;
        public bool LastErrorWasAdminRequired { get; private set; }

        private const uint CTL_RESULT_ERROR_INSUFFICIENT_PERMISSIONS = 0x40000006;

        [DllImport("ControlLib.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern uint ctlInit(ref ctl_init_args_t pInitDesc, out IntPtr phAPIHandle);
        [DllImport("ControlLib.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern uint ctlClose(IntPtr hAPIHandle);
        [DllImport("ControlLib.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern uint ctlEnumerateDevices(IntPtr hAPIHandle, ref uint pCount, [Out] IntPtr[]? phDevices);
        [DllImport("ControlLib.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern uint ctlEnumerateDisplayOutputs(IntPtr hDeviceAdapter, ref uint pCount, [Out] IntPtr[]? phDisplayOutputs);
        [DllImport("ControlLib.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern uint ctlEdidManagement(IntPtr hDisplayOutput, ref ctl_edid_management_args_t pEdidManagement);
        [DllImport("ControlLib.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern uint ctlI2CAccess(IntPtr hDisplayOutput, ref ctl_i2c_access_args_t pI2cAccessArgs);

        [StructLayout(LayoutKind.Sequential, Pack = 8)]
        private struct ctl_init_args_t
        {
            public uint Size;
            public byte Version;
            public uint AppVersion;
            public uint flags;
            public uint SupportedVersion;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] ApplicationUID;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 8)]
        private struct ctl_edid_management_args_t
        {
            public uint Size;
            public byte Version;
            public uint OpType;   // 1 = READ_EDID
            public uint EdidType; // 1 = CURRENT
            public uint EdidSize;
            public IntPtr pEdidBuf;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 8)]
        private struct ctl_i2c_access_args_t
        {
            public uint Size;
            public byte Version;
            public uint DataSize;
            public uint Address;
            public uint OpType;   // 1 = READ, 2 = WRITE (Write requires Admin!)
            public uint Offset;
            public uint Flags;
            public ulong RAD;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 128)] public byte[] Data;
        }

        private IntPtr _api = IntPtr.Zero;
        private IntPtr _disp = IntPtr.Zero;
        private uint _i2cAddrW = 0x6E;
        private uint _i2cAddrR = 0x6F;

        private bool TryReadEdidViaI2c(IntPtr disp, uint addr, out byte[] edid)
        {
            edid = new byte[128];
            var args = new ctl_i2c_access_args_t
            {
                Size = (uint)Marshal.SizeOf<ctl_i2c_access_args_t>(),
                Version = 0,
                DataSize = 128,
                Address = addr,
                OpType = 1,
                Offset = 0,
                Flags = 0,
                RAD = 0,
                Data = new byte[128]
            };
            if (ctlI2CAccess(disp, ref args) == 0 && args.Data[0] == 0x00 && args.Data[1] == 0xFF)
            {
                Buffer.BlockCopy(args.Data, 0, edid, 0, 128);
                return true;
            }
            return false;
        }

        public bool TryBindSkg27ae()
        {
            try
            {
                var initArgs = new ctl_init_args_t
                {
                    Size = (uint)Marshal.SizeOf<ctl_init_args_t>(),
                    Version = 0,
                    AppVersion = 0x00010000,
                    flags = 0,
                    ApplicationUID = new byte[16]
                };
                if (ctlInit(ref initArgs, out _api) != 0 || _api == IntPtr.Zero) return false;

                uint devCount = 0;
                if (ctlEnumerateDevices(_api, ref devCount, null) != 0 || devCount == 0) return false;
                var devs = new IntPtr[devCount];
                if (ctlEnumerateDevices(_api, ref devCount, devs) != 0) return false;

                for (uint i = 0; i < devCount; i++)
                {
                    uint outCount = 0;
                    if (ctlEnumerateDisplayOutputs(devs[i], ref outCount, null) != 0 || outCount == 0) continue;
                    var outs = new IntPtr[outCount];
                    if (ctlEnumerateDisplayOutputs(devs[i], ref outCount, outs) != 0) continue;

                    for (uint d = 0; d < outCount; d++)
                    {
                        byte[]? edidBuf = null;
                        foreach (uint et in new uint[] { 1u, 2u, 0u })
                        {
                            var edidArgs = new ctl_edid_management_args_t
                            {
                                Size = (uint)Marshal.SizeOf<ctl_edid_management_args_t>(),
                                Version = 0,
                                OpType = 1,
                                EdidType = et,
                                EdidSize = 0,
                                pEdidBuf = IntPtr.Zero
                            };
                            if (ctlEdidManagement(outs[d], ref edidArgs) == 0 && edidArgs.EdidSize >= 128)
                            {
                                byte[] buf = new byte[edidArgs.EdidSize];
                                var hBuf = GCHandle.Alloc(buf, GCHandleType.Pinned);
                                try
                                {
                                    edidArgs.pEdidBuf = hBuf.AddrOfPinnedObject();
                                    if (ctlEdidManagement(outs[d], ref edidArgs) == 0) { edidBuf = buf; break; }
                                }
                                finally { hBuf.Free(); }
                            }
                        }

                        if (edidBuf == null)
                        {
                            if (TryReadEdidViaI2c(outs[d], 0xA0, out byte[] b8))
                            {
                                edidBuf = b8;
                                _i2cAddrW = 0x6E;
                                _i2cAddrR = 0x6F;
                            }
                            else if (TryReadEdidViaI2c(outs[d], 0x50, out byte[] b7))
                            {
                                edidBuf = b7;
                                _i2cAddrW = 0x37;
                                _i2cAddrR = 0x37;
                            }
                        }

                        if (edidBuf != null && RawDdcPacket.ParseEdidId(edidBuf) == "SKG27AE")
                        {
                            _disp = outs[d];
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        public int DdcWriteRaw(byte[] payload)
        {
            if (_disp == IntPtr.Zero) return -1;
            LastErrorWasAdminRequired = false;
            byte[] tx = RawDdcPacket.BuildWritePayload(payload);
            byte[] data = new byte[128];
            Buffer.BlockCopy(tx, 0, data, 0, Math.Min(tx.Length, 128));
            var args = new ctl_i2c_access_args_t
            {
                Size = (uint)Marshal.SizeOf<ctl_i2c_access_args_t>(),
                Version = 0,
                DataSize = (uint)tx.Length,
                Address = _i2cAddrW,
                OpType = 2,
                Offset = 0x51,
                Flags = 2,
                RAD = 0,
                Data = data
            };
            uint res = ctlI2CAccess(_disp, ref args);
            if (res == CTL_RESULT_ERROR_INSUFFICIENT_PERMISSIONS)
                LastErrorWasAdminRequired = true;
            return (int)res;
        }

        public bool DdcReadRaw(byte[] rx)
        {
            if (_disp == IntPtr.Zero) return false;
            var args = new ctl_i2c_access_args_t
            {
                Size = (uint)Marshal.SizeOf<ctl_i2c_access_args_t>(),
                Version = 0,
                DataSize = (uint)Math.Min(rx.Length, 128),
                Address = _i2cAddrR,
                OpType = 1,
                Offset = 0x00,
                Flags = 0,
                RAD = 0,
                Data = new byte[128]
            };
            if (ctlI2CAccess(_disp, ref args) != 0) return false;
            Buffer.BlockCopy(args.Data, 0, rx, 0, Math.Min(rx.Length, 128));
            return true;
        }

        public void Dispose()
        {
            if (_api != IntPtr.Zero)
            {
                try { ctlClose(_api); } catch { }
                _api = IntPtr.Zero;
            }
        }
    }

    // ==================== MAIN HSP INTEGER SCALING SERVICE ====================
    public sealed class HspScalingService
    {
        // Whitelisted volatile RIU registers ONLY (never expose arbitrary writes)
        // MT9802 drives Dual-Mode 3840x1080 via 2 parallel split-screen scaler pipes:
        //   SC0 (0x0014xxxx) = Left half  (x = 0..1919)
        //   SC1 (0x0015xxxx) = Right half (x = 1920..3839)
        private const uint REG_SC0_HSP_RATIO_BASE = 0x0014230E; // 4 bytes LE: 0x01080000 in 1920->3840
        private const uint REG_SC0_VSP_RATIO_BASE = 0x00142312; // 4 bytes LE: 0x00000000 in 1080->1080
        private const uint REG_SC0_HSP_FILTER = 0x00142316;     // Left half:  0x03 = Bilinear, 0x00 = Bypass/Nearest
        private const uint REG_SC1_HSP_RATIO_BASE = 0x0015230E; // 4 bytes LE: 0x01080000 in 1920->3840
        private const uint REG_SC1_HSP_FILTER = 0x00152316;     // Right half: 0x03 = Bilinear, 0x00 = Bypass/Nearest

        private const uint EXPECTED_HSP_2X_RATIO = 0x01080000;
        private const uint EXPECTED_VSP_BYPASS = 0x00000000;
        private const byte VAL_INTEGER_NEAREST = 0x00;
        private const byte VAL_BILINEAR_STOCK = 0x03;

        private const string SharedI2cMutexName = @"Local\KtcMonitorDdcciMutex";
        private readonly Action<string>? _log;

        public HspScalingService(Action<string>? logger = null)
        {
            _log = logger;
        }

        private static IRawDdcTransport? CreateBoundTransport()
        {
            IRawDdcTransport[] candidates =
            {
                new NvApiRawDdcTransport(),
                new Adl2RawDdcTransport(),
                new IgclRawDdcTransport()
            };

            foreach (var c in candidates)
            {
                if (c.TryBindSkg27ae())
                {
                    foreach (var other in candidates)
                    {
                        if (!ReferenceEquals(other, c)) other.Dispose();
                    }
                    return c;
                }
                c.Dispose();
            }
            return null;
        }

        private static bool VerifyMstarHandshake(IRawDdcTransport t)
        {
            byte[] cmd = { 0xCC, 0xF1 };
            byte[] rx = new byte[10];
            for (int attempt = 0; attempt < 4; attempt++)
            {
                if (attempt > 0) Thread.Sleep(120);
                if (t.DdcWriteRaw(cmd) != 0)
                {
                    if (t.LastErrorWasAdminRequired) return false;
                    continue;
                }
                Thread.Sleep(80);
                if (!t.DdcReadRaw(rx)) continue;
                if (rx[0] == 0x6E && rx[1] == 0x84 &&
                    rx[2] == 0xEF && rx[3] == 0xCD && rx[4] == 0xAB && rx[5] == 0x89)
                {
                    byte chk = (byte)(0x50 ^ rx[0] ^ rx[1] ^ rx[2] ^ rx[3] ^ rx[4] ^ rx[5]);
                    if (rx[6] == chk) return true;
                }
            }
            return false;
        }

        private static bool TryReadRiuByte(IRawDdcTransport t, uint addr, out byte val)
        {
            val = 0;
            byte[] cmd = { 0xCC, 0xA8, (byte)(addr >> 24), (byte)(addr >> 16), (byte)(addr >> 8), (byte)addr };
            byte[] rx = new byte[8];
            for (int attempt = 0; attempt < 5; attempt++)
            {
                if (attempt > 0) Thread.Sleep(120);
                if (t.DdcWriteRaw(cmd) != 0)
                {
                    if (t.LastErrorWasAdminRequired) return false;
                    continue;
                }
                Thread.Sleep(80);
                if (!t.DdcReadRaw(rx)) continue;
                if (rx[0] != 0x6E || rx[1] != 0x81) continue;
                byte expectChk = (byte)(0x50 ^ rx[0] ^ rx[1] ^ rx[2]);
                if (rx[3] != expectChk) continue;
                val = rx[2];
                return true;
            }
            return false;
        }

        private static bool TryReadRiuUInt32LE(IRawDdcTransport t, uint baseAddr, out uint value)
        {
            value = 0;
            for (uint i = 0; i < 4; i++)
            {
                if (!TryReadRiuByte(t, baseAddr + i, out byte b)) return false;
                value |= (uint)b << (int)(i * 8);
            }
            return true;
        }

        private static bool TryWriteAndVerifyFilter(IRawDdcTransport t, uint regAddr, byte targetVal, out byte actualVal)
        {
            actualVal = 0xFF;
            if (regAddr != REG_SC0_HSP_FILTER && regAddr != REG_SC1_HSP_FILTER)
                throw new ArgumentOutOfRangeException(nameof(regAddr));
            if (targetVal != VAL_INTEGER_NEAREST && targetVal != VAL_BILINEAR_STOCK)
                throw new ArgumentOutOfRangeException(nameof(targetVal));

            byte[] cmd =
            {
                0xCC, 0xA7,
                (byte)(regAddr >> 24), (byte)(regAddr >> 16), (byte)(regAddr >> 8), (byte)(regAddr & 0xFF),
                targetVal
            };
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (attempt > 0) Thread.Sleep(120);
                if (t.DdcWriteRaw(cmd) != 0)
                {
                    if (t.LastErrorWasAdminRequired) return false;
                    continue;
                }
                Thread.Sleep(80);
                if (TryReadRiuByte(t, regAddr, out actualVal) && actualVal == targetVal)
                    return true;
            }
            return false;
        }

        private T ExecuteWithBusLock<T>(Func<T> action, T timeoutFallback)
        {
            using var mutex = new Mutex(false, SharedI2cMutexName);
            bool acquired = false;
            try
            {
                try { acquired = mutex.WaitOne(5000); }
                catch (AbandonedMutexException) { acquired = true; }
                if (!acquired) return timeoutFallback;
                return action();
            }
            finally
            {
                if (acquired)
                {
                    Thread.Sleep(60); // mandatory post-raw-I2C guard before any dxva2 VCP call
                    try { mutex.ReleaseMutex(); } catch { }
                }
            }
        }

        public HspOperationResult GetStatus()
        {
            return ExecuteWithBusLock(() =>
            {
                using var transport = CreateBoundTransport();
                if (transport == null)
                    return new HspOperationResult(false, HspModeStatus.MonitorNotFound, Message: "SKG27AE not found on NVIDIA NVAPI, AMD ADL2, or Intel IGCL");

                if (!VerifyMstarHandshake(transport))
                {
                    if (transport.LastErrorWasAdminRequired)
                        return new HspOperationResult(false, HspModeStatus.AdminRequired, VendorName: transport.VendorName, Message: "Intel GPU raw DDC/CI requires running as Administrator.");
                    return new HspOperationResult(false, HspModeStatus.ProtocolMismatch, VendorName: transport.VendorName, Message: "MStar 0xCC handshake failed");
                }

                if (!TryReadRiuUInt32LE(transport, REG_SC0_HSP_RATIO_BASE, out uint hsp0) ||
                    !TryReadRiuUInt32LE(transport, REG_SC0_VSP_RATIO_BASE, out uint vsp0) ||
                    !TryReadRiuUInt32LE(transport, REG_SC1_HSP_RATIO_BASE, out uint hsp1) ||
                    !TryReadRiuByte(transport, REG_SC0_HSP_FILTER, out byte f0) ||
                    !TryReadRiuByte(transport, REG_SC1_HSP_FILTER, out byte f1))
                {
                    if (transport.LastErrorWasAdminRequired)
                        return new HspOperationResult(false, HspModeStatus.AdminRequired, VendorName: transport.VendorName, Message: "Intel GPU raw DDC/CI requires running as Administrator.");
                    return new HspOperationResult(false, HspModeStatus.IoError, VendorName: transport.VendorName, Message: "RIU read failed after retries");
                }

                _log?.Invoke($"HspStatus ({transport.VendorName}): SC0(L) HSP=0x{hsp0:X8} VSP=0x{vsp0:X8} F=0x{f0:X2}; SC1(R) HSP=0x{hsp1:X8} F=0x{f1:X2}");

                if (hsp0 != EXPECTED_HSP_2X_RATIO || vsp0 != EXPECTED_VSP_BYPASS || hsp1 != EXPECTED_HSP_2X_RATIO)
                    return new HspOperationResult(true, HspModeStatus.NotInDualModeFhd, f0, hsp0, transport.VendorName, "Available only in FHD 320Hz Dual-Mode");

                return (f0 == VAL_INTEGER_NEAREST && f1 == VAL_INTEGER_NEAREST)
                    ? new HspOperationResult(true, HspModeStatus.IntegerNearestActive, f0, hsp0, transport.VendorName, "Native 2×2 Integer Scaling active (SC0+SC1=0x00)")
                    : new HspOperationResult(true, HspModeStatus.BilinearStock, f0, hsp0, transport.VendorName, $"Stock/Mixed Bilinear active (SC0=0x{f0:X2}, SC1=0x{f1:X2})");
            }, new HspOperationResult(false, HspModeStatus.IoError, Message: "DDC bus busy (timeout)"));
        }

        public HspOperationResult SetIntegerScaling(bool enable)
        {
            return ExecuteWithBusLock(() =>
            {
                using var transport = CreateBoundTransport();
                if (transport == null)
                    return new HspOperationResult(false, HspModeStatus.MonitorNotFound, Message: "SKG27AE not found on NVIDIA NVAPI, AMD ADL2, or Intel IGCL");

                if (!VerifyMstarHandshake(transport))
                {
                    if (transport.LastErrorWasAdminRequired)
                        return new HspOperationResult(false, HspModeStatus.AdminRequired, VendorName: transport.VendorName, Message: "Intel GPU raw DDC/CI requires running as Administrator.");
                    return new HspOperationResult(false, HspModeStatus.ProtocolMismatch, VendorName: transport.VendorName, Message: "MStar 0xCC handshake failed");
                }

                if (enable)
                {
                    // Strict pre-check on BOTH SC0 (left) and SC1 (right) BEFORE enabling 0x00
                    if (!TryReadRiuUInt32LE(transport, REG_SC0_HSP_RATIO_BASE, out uint hsp0) ||
                        !TryReadRiuUInt32LE(transport, REG_SC0_VSP_RATIO_BASE, out uint vsp0) ||
                        !TryReadRiuUInt32LE(transport, REG_SC1_HSP_RATIO_BASE, out uint hsp1))
                    {
                        if (transport.LastErrorWasAdminRequired)
                            return new HspOperationResult(false, HspModeStatus.AdminRequired, VendorName: transport.VendorName, Message: "Intel GPU raw DDC/CI requires running as Administrator.");
                        return new HspOperationResult(false, HspModeStatus.IoError, VendorName: transport.VendorName, Message: "Failed to verify SC0/SC1 HSP/VSP scaling ratio");
                    }

                    if (hsp0 != EXPECTED_HSP_2X_RATIO || vsp0 != EXPECTED_VSP_BYPASS || hsp1 != EXPECTED_HSP_2X_RATIO)
                        return new HspOperationResult(false, HspModeStatus.NotInDualModeFhd, HspRatioReg: hsp0, VendorName: transport.VendorName,
                            Message: "Refused: switch monitor to 1920×1080 320Hz Dual-Mode first");
                }

                // NOTE: When disabling (enable == false), NEVER abort on a failed BEFORE read!
                byte target = enable ? VAL_INTEGER_NEAREST : VAL_BILINEAR_STOCK;
                bool ok0 = TryWriteAndVerifyFilter(transport, REG_SC0_HSP_FILTER, target, out byte a0);
                if (!ok0 && transport.LastErrorWasAdminRequired)
                    return new HspOperationResult(false, HspModeStatus.AdminRequired, VendorName: transport.VendorName, Message: "Intel GPU raw DDC/CI requires running as Administrator.");

                bool ok1 = TryWriteAndVerifyFilter(transport, REG_SC1_HSP_FILTER, target, out byte a1);
                if (!ok1 && transport.LastErrorWasAdminRequired)
                    return new HspOperationResult(false, HspModeStatus.AdminRequired, VendorName: transport.VendorName, Message: "Intel GPU raw DDC/CI requires running as Administrator.");

                bool ok = ok0 && ok1;
                _log?.Invoke($"HspSet({enable}) ({transport.VendorName}): target=0x{target:X2}, SC0=0x{a0:X2}, SC1=0x{a1:X2}, ok={ok}");

                return new HspOperationResult(
                    ok,
                    ok ? (enable ? HspModeStatus.IntegerNearestActive : HspModeStatus.BilinearStock) : HspModeStatus.IoError,
                    a0,
                    VendorName: transport.VendorName,
                    Message: ok
                        ? (enable ? "Crisp 2×2 Integer Scaling enabled (SC0+SC1=0x00)" : "Restored Stock Bilinear (SC0+SC1=0x03)")
                        : $"Write/verify failed (SC0=0x{a0:X2}, SC1=0x{a1:X2})");
            }, new HspOperationResult(false, HspModeStatus.IoError, Message: "DDC bus busy (timeout)"));
        }

        // ==================== READ-ONLY ZYCOLOR VCP 0x81 TELEMETRY ====================
        // Strictly read-only (0x81 ONLY; NEVER transmit 0x82 which overwrites factory calibration/LUTs!)
        private static bool TryQueryZycolor81(IRawDdcTransport t, byte subcmd, byte? arg, int minLen, out byte[] payload)
        {
            payload = Array.Empty<byte>();
            byte[] cmd = arg.HasValue
                ? new byte[] { 0x01, 0x81, subcmd, arg.Value }
                : new byte[] { 0x01, 0x81, subcmd };
            byte[] rx = new byte[24];

            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (attempt > 0) Thread.Sleep(130);
                if (t.DdcWriteRaw(cmd) != 0)
                {
                    if (t.LastErrorWasAdminRequired) return false;
                    continue;
                }
                Thread.Sleep(120); // 90-120 ms per verified zycolor 0x81 spec
                if (!t.DdcReadRaw(rx)) continue;
                Thread.Sleep(40); // prevent late/shifted replies between back-to-back queries

                // Non-MCCS framing: [0x6E, 0x6F, <len>, <payload[0..len-1]>, <chk>]
                if (rx[0] != 0x6E || rx[1] != 0x6F) continue;
                int len = rx[2];
                if (len < minLen || len > rx.Length - 4) continue;

                payload = new byte[len];
                Buffer.BlockCopy(rx, 3, payload, 0, len);
                return true;
            }
            return false;
        }

        private static string DecodeAsciiTrimmed(byte[] bytes)
        {
            int end = Array.IndexOf(bytes, (byte)0);
            if (end < 0) end = bytes.Length;
            return System.Text.Encoding.ASCII.GetString(bytes, 0, end).Trim();
        }

        public FactoryCalibrationTelemetry ReadFactoryCalibrationTelemetry()
        {
            return ExecuteWithBusLock(() =>
            {
                using var transport = CreateBoundTransport();
                if (transport == null)
                    return new FactoryCalibrationTelemetry(false, Message: "SKG27AE not found on NVIDIA NVAPI, AMD ADL2, or Intel IGCL");

                if (!TryQueryZycolor81(transport, 0x01, null, minLen: 7, out byte[] sigBytes))
                {
                    if (transport.LastErrorWasAdminRequired)
                        return new FactoryCalibrationTelemetry(false, AdminRequired: true, VendorName: transport.VendorName,
                            Message: "Intel GPU raw DDC/CI requires running as Administrator.");
                    return new FactoryCalibrationTelemetry(false, VendorName: transport.VendorName,
                        Message: "zycolor VCP 0x81 protocol did not respond");
                }

                string proto = DecodeAsciiTrimmed(sigBytes);
                string version = TryQueryZycolor81(transport, 0x69, null, minLen: 4, out byte[] verBytes)
                    ? DecodeAsciiTrimmed(verBytes)
                    : "";

                byte[]? wbRgb = TryQueryZycolor81(transport, 0x0D, null, minLen: 3, out byte[] wb) ? wb : null;
                byte[]? lutSlot = TryQueryZycolor81(transport, 0x51, null, minLen: 3, out byte[] lut) ? lut : null;
                byte[]? calHeader = TryQueryZycolor81(transport, 0x55, null, minLen: 4, out byte[] hdr) ? hdr : null;
                byte[]? caps = TryQueryZycolor81(transport, 0x43, null, minLen: 4, out byte[] cap) ? cap : null;
                byte[]? gamut = TryQueryZycolor81(transport, 0x57, null, minLen: 4, out byte[] gam) ? gam : null;
                byte[]? presetMeta = TryQueryZycolor81(transport, 0x58, null, minLen: 4, out byte[] pre) ? pre : null;
                byte[]? hdrLd = TryQueryZycolor81(transport, 0x62, null, minLen: 1, out byte[] hld) ? hld : null;

                // Read 6-Axis Luminance (0x05, axes 0..5: R, Y, G, C, B, M; 0..100)
                byte[] lumaBuf = new byte[6];
                bool lumaOk = true;
                for (byte axis = 0; axis < 6; axis++)
                {
                    if (TryQueryZycolor81(transport, 0x05, axis, minLen: 1, out byte[] ax) && ax[0] <= 100)
                        lumaBuf[axis] = ax[0];
                    else
                    {
                        lumaOk = false;
                        break;
                    }
                }
                byte[]? luma6 = lumaOk ? lumaBuf : null;

                _log?.Invoke($"Zycolor81 ({transport.VendorName}): proto='{proto}' ver='{version}' wb={FormatHex(wbRgb)} lut={FormatHex(lutSlot)} hdr={FormatHex(calHeader)}");

                return new FactoryCalibrationTelemetry(
                    Success: true,
                    VendorName: transport.VendorName,
                    Protocol: proto,
                    Version: version,
                    FactoryWbRgbGain: wbRgb,
                    ActiveLutSlot: lutSlot,
                    CalibrationHeader: calHeader,
                    Capabilities: caps,
                    GamutMeta: gamut,
                    PresetLutMeta: presetMeta,
                    HdrLdState: hdrLd,
                    SixAxisLuma: luma6,
                    Message: $"{proto} {version}".Trim());
            }, new FactoryCalibrationTelemetry(false, Message: "DDC bus busy (timeout)"));
        }

        public static string FormatHex(byte[]? bytes) =>
            bytes == null || bytes.Length == 0 ? "—" : BitConverter.ToString(bytes).Replace('-', ' ');
    }
}
