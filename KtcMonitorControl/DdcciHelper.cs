using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace KtcMonitorControl
{
    public class MonitorStateSnapshot
    {
        public bool Connected { get; set; }
        public string MonitorName { get; set; } = "";
        public int Width { get; set; }
        public int Height { get; set; }
        public int RefreshRate { get; set; }
        public string DisplayModeStr { get; set; } = "";
        public bool WindowsHdr { get; set; }

        // Display
        public uint Brightness { get; set; } = 30;
        public uint Contrast { get; set; } = 50;
        public uint BlackEq { get; set; } = 50;
        public uint Sharpness { get; set; } = 5;
        public uint Preset { get; set; } = 1;
        public uint AspectRatio { get; set; } = 0;
        public uint ProfMode { get; set; } = 0;

        // Color
        public uint ColorTemp { get; set; } = 1;
        public uint UserRed { get; set; } = 50;
        public uint UserGreen { get; set; } = 50;
        public uint UserBlue { get; set; } = 50;
        public uint Gamma { get; set; } = 3;
        public uint LowBlue { get; set; } = 0;
        public uint ColorRange { get; set; } = 0;

        // 6-Axis Hue
        public uint HueRed { get; set; } = 50;
        public uint HueGreen { get; set; } = 50;
        public uint HueBlue { get; set; } = 50;
        public uint HueCyan { get; set; } = 50;
        public uint HueMagenta { get; set; } = 50;
        public uint HueYellow { get; set; } = 50;

        // 6-Axis Saturation
        public uint SatRed { get; set; } = 50;
        public uint SatGreen { get; set; } = 50;
        public uint SatBlue { get; set; } = 50;
        public uint SatCyan { get; set; } = 50;
        public uint SatMagenta { get; set; } = 50;
        public uint SatYellow { get; set; } = 50;

        // Gaming
        public uint AdaptiveSync { get; set; }
        public uint Overdrive { get; set; }
        public uint Timer { get; set; }
        public uint Crosshair { get; set; }
        public uint FpsCounter { get; set; }
        public uint LowInputLag { get; set; }
        public uint Dac { get; set; }

        // Advanced
        public uint Hdr { get; set; }
        public uint RgbLight { get; set; }
        public uint LocalDimming { get; set; }
        public uint Kvm { get; set; }
        public uint UsbSleep { get; set; }
        public uint DualMode { get; set; }
        public uint SmartUniformity { get; set; }
        public uint Dsc { get; set; }

        // Input & System
        public uint InputSource { get; set; }
        public uint OsdLanguage { get; set; } = 1;
        public uint OsdHPos { get; set; } = 50;
        public uint OsdVPos { get; set; } = 50;
        public uint OsdTimeout { get; set; } = 15;
        public uint OsdTransparency { get; set; } = 0;
        public uint OsdRotation { get; set; } = 1;
        public uint OsdStyle { get; set; } = 2;
        public uint LedIndicator { get; set; }
        public uint Volume { get; set; }
        public uint Mute { get; set; }
        public uint OsdLock { get; set; }

        // Hardware Telemetry (Read-Only)
        public uint UsageHours { get; set; }
        public uint HwResWidth { get; set; }
        public uint HwResHeight { get; set; }
        public uint VerticalFreqX100 { get; set; }
        public uint HorizontalFreqX100 { get; set; }

        public bool SecondaryColorLoaded { get; set; }
    }

    public class DdcciHelper : IDisposable
    {
        public const string SharedI2cMutexName = @"Local\KtcMonitorDdcciMutex";

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int left, top, right, bottom; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct PHYSICAL_MONITOR
        {
            public IntPtr hPhysicalMonitor;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szPhysicalMonitorDescription;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MONITORINFOEX
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szDevice;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LUID { public uint LowPart; public int HighPart; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_RATIONAL { public uint Numerator; public uint Denominator; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_SOURCE_INFO { public LUID adapterId; public uint id; public uint modeInfoIdx; public uint statusFlags; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_TARGET_INFO
        {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint outputTechnology;
            public uint rotation;
            public uint scaling;
            public DISPLAYCONFIG_RATIONAL refreshRate;
            public uint scanLineOrdering;
            public bool targetAvailable;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_INFO
        {
            public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
            public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
            public uint flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_MODE_INFO
        {
            public uint infoType;
            public uint id;
            public LUID adapterId;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)]
            public byte[] modeInfo;
        }

        private enum DISPLAYCONFIG_DEVICE_INFO_TYPE : uint
        {
            DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME = 1,
            DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME = 2,
            DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO = 9,
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_DEVICE_INFO_HEADER
        {
            public DISPLAYCONFIG_DEVICE_INFO_TYPE type;
            public uint size;
            public LUID adapterId;
            public uint id;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string viewGdiDeviceName;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            public uint value;
            public uint colorEncoding;
            public int bitsPerColorChannel;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceString;
            public uint StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceKey;
        }

        private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

        [DllImport("user32.dll")]
        private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool EnumDisplayDevices(string? lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Ansi)]
        private static extern bool EnumDisplaySettings(string? lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode);

        [DllImport("user32.dll")]
        private static extern int QueryDisplayConfig(
            uint flags,
            ref uint numPathArrayElements,
            [Out] DISPLAYCONFIG_PATH_INFO[]? pathArray,
            ref uint numModeInfoArrayElements,
            [Out] DISPLAYCONFIG_MODE_INFO[]? modeInfoArray,
            IntPtr currentTopologyId);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO requestPacket);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME requestPacket);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint pdwNumberOfPhysicalMonitors);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, [In] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr hMonitor, byte bVCPCode, out uint pvct, out uint pdwCurrentValue, out uint pdwMaximumValue);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool SetVCPFeature(IntPtr hMonitor, byte bVCPCode, uint dwNewValue);

        // VCP Codes: Gaming Setup
        public const byte VCP_ADAPTIVE_SYNC = 0xCF;
        public const byte VCP_OVERDRIVE = 0xE0;
        public const byte VCP_TIMER = 0xAF;
        public const byte VCP_CROSSHAIR = 0xD8;
        public const byte VCP_FPS_DISPLAY = 0xE4;
        public const byte VCP_LOW_INPUT_LAG = 0xE2;
        public const byte VCP_DAC_MPRT = 0xE1;

        // VCP Codes: Advanced Settings
        public const byte VCP_DUAL_MODE = 0xE5;
        public const byte VCP_LOCAL_DIMMING = 0xF4;
        public const byte VCP_HDR = 0xE9;          // 0=Off, 1=Display HDR, 2=HDR Game, 3=HDR Cinema, 4=HDR 600
        public const byte VCP_RGB_LIGHT = 0xD1;    // 0=Off, 1=Breathing, 2=Red, 3=Green, 4=Blue, 5=Yellow, 6=Magenta, 7=Cyan, 8=White
        public const byte VCP_KVM = 0xD9;          // 0=Off, 1=Auto, 2=USB UP, 3=Type-C USB 2.0
        public const byte VCP_USB_SLEEP = 0xF3;
        public const byte VCP_SMART_UNIFORMITY = 0xED;
        public const byte VCP_DSC = 0xDA;
        public const byte VCP_DDCCI_STATUS = 0xDF;

        // VCP Codes: Display
        public const byte VCP_BRIGHTNESS = 0x10;
        public const byte VCP_CONTRAST = 0x12;
        public const byte VCP_BLACK_EQUALIZE = 0x2E;
        public const byte VCP_SHARPNESS = 0x87;
        public const byte VCP_PRESET = 0xDC;
        public const byte VCP_ASPECT_RATIO = 0xDB;
        public const byte VCP_PROFESSIONAL_MODE = 0xF1;

        // VCP Codes: Color
        public const byte VCP_COLOR_TEMP = 0x14;
        public const byte VCP_COLOR_TEMP_RED = 0x16;
        public const byte VCP_COLOR_TEMP_GREEN = 0x18;
        public const byte VCP_COLOR_TEMP_BLUE = 0x1A;
        public const byte VCP_GAMMA = 0x72;
        public const byte VCP_LOW_BLUE_LIGHT = 0xFB;
        public const byte VCP_COLOR_RANGE = 0xF2;  // 0=Auto, 1=Full Range, 2=Limited Range

        // 6-Axis Hue
        public const byte VCP_HUE_RED = 155;     // 0x9B
        public const byte VCP_HUE_YELLOW = 156;  // 0x9C
        public const byte VCP_HUE_GREEN = 157;   // 0x9D
        public const byte VCP_HUE_CYAN = 158;    // 0x9E
        public const byte VCP_HUE_BLUE = 159;    // 0x9F
        public const byte VCP_HUE_MAGENTA = 160; // 0xA0

        // 6-Axis Saturation
        public const byte VCP_SAT_RED = 89;      // 0x59
        public const byte VCP_SAT_YELLOW = 90;   // 0x5A
        public const byte VCP_SAT_GREEN = 91;    // 0x5B
        public const byte VCP_SAT_CYAN = 92;     // 0x5C
        public const byte VCP_SAT_BLUE = 93;     // 0x5D
        public const byte VCP_SAT_MAGENTA = 94;  // 0x5E

        // VCP Codes: Input & System
        public const byte VCP_INPUT_SOURCE = 0x60;
        public const byte VCP_OSD_LANGUAGE = 0xCB;
        public const byte VCP_OSD_LANGUAGE_WRITE = 0x68; // 2=English, 1=Chinese, 13=Portuguese
        public const byte VCP_OSD_H_POS = 0x90;
        public const byte VCP_OSD_V_POS = 0xAD;
        public const byte VCP_OSD_TIMEOUT = 0x3F;
        public const byte VCP_OSD_TRANSPARENCY = 0xA7;
        public const byte VCP_OSD_ROTATION = 0xAA;
        public const byte VCP_OSD_STYLE = 0xBE;
        public const byte VCP_LED_INDICATOR = 0xEA;
        public const byte VCP_VOLUME = 0x63;
        public const byte VCP_AUDIO_MUTE = 0x8D;
        public const byte VCP_OSD_LOCK = 0xCA;             // 0=Unlocked, 1=Locked
        public const byte VCP_POWER_MODE = 0xD6;           // 1=On, 4=Standby, 5=Off
        public const byte VCP_FACTORY_RESET = 0x04;        // Write 1
        public const byte VCP_RESET_BRIGHT_CONTRAST = 0x05;// Write 1
        public const byte VCP_RESET_COLOR = 0x08;          // Write 1
        public const byte VCP_USAGE_TIME = 0xC0;           // Hours (read-only)
        public const byte VCP_HW_RES_WIDTH = 0x22;         // Read-only
        public const byte VCP_HW_RES_HEIGHT = 0x32;        // Read-only
        public const byte VCP_H_FREQ = 0xAC;               // Hz/100 (kHz * 100)
        public const byte VCP_V_FREQ = 0xAE;               // Hz * 100
        public const byte VCP_DEVICE_ID = 0xBD;

        private readonly object _i2cLock = new();
        private readonly Mutex _crossProcessMutex = new(false, SharedI2cMutexName);
        private readonly Action<string>? _log;
        private PHYSICAL_MONITOR? _targetPhysicalMonitor;
        private string? _targetDeviceName;
        private string _targetDescription = "";
        private bool _hasMatchedKtcPnp;
        private bool _disposed;

        // NOTE: On Windows dxva2.dll, valid physical monitor handles are 0-based indices, so IntPtr.Zero (0) IS a valid handle!
        public bool IsConnected => _targetPhysicalMonitor.HasValue;
        public string MonitorName => _targetDescription;

        public DdcciHelper(bool autoInit = false, Action<string>? logger = null)
        {
            _log = logger;
            if (autoInit)
            {
                RefreshMonitors(CancellationToken.None);
            }
        }

        private bool AcquireCrossProcessLock(int timeoutMs, CancellationToken ct)
        {
            int waited = 0;
            while (waited < timeoutMs)
            {
                if (ct.IsCancellationRequested) return false;
                try
                {
                    if (_crossProcessMutex.WaitOne(100))
                        return true;
                }
                catch (AbandonedMutexException)
                {
                    return true;
                }
                waited += 100;
            }
            return false;
        }

        private void ReleaseCrossProcessLock()
        {
            try { _crossProcessMutex.ReleaseMutex(); } catch { }
        }

        private static string GetMonitorPnpId(string? gdiDeviceName)
        {
            if (string.IsNullOrEmpty(gdiDeviceName)) return "";
            var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            if (EnumDisplayDevices(gdiDeviceName, 0, ref dd, 0))
            {
                return dd.DeviceID ?? "";
            }
            return "";
        }

        private static bool IsKtcPnpId(string pnpId)
        {
            if (string.IsNullOrEmpty(pnpId)) return false;
            return pnpId.Contains("SKG27AE", StringComparison.OrdinalIgnoreCase)
                || pnpId.Contains("MONITOR\\SKG", StringComparison.OrdinalIgnoreCase)
                || pnpId.Contains("MONITOR\\KTC", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Enumerates physical monitors and strictly binds ONLY to the KTC M27P6S
        /// (EDID PNP ID SKG27AE/SKG/KTC or KTC VCP Device ID 0xBD == 100).
        /// Never falls back to other monitors (e.g. secondary displays during Dual-Mode switch).
        /// </summary>
        public bool RefreshMonitors(CancellationToken ct = default, int maxEnumAttempts = 3)
        {
            lock (_i2cLock)
            {
                if (_disposed || ct.IsCancellationRequested) return false;
                if (!AcquireCrossProcessLock(5000, ct)) return false;

                try
                {
                    CleanupInternal();

                    var candidates = new List<(PHYSICAL_MONITOR phys, string? deviceName, string pnpId)>();

                    for (int attempt = 0; attempt < maxEnumAttempts; attempt++)
                    {
                        if (ct.IsCancellationRequested) break;
                        if (attempt > 0) SleepCancellable(150, ct);

                        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdc, ref RECT rc, IntPtr data) =>
                        {
                            string? devName = null;
                            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
                            if (GetMonitorInfo(hMon, ref mi))
                            {
                                devName = mi.szDevice;
                            }
                            string pnpId = GetMonitorPnpId(devName);

                            if (GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) && count > 0)
                            {
                                var phys = new PHYSICAL_MONITOR[count];
                                if (GetPhysicalMonitorsFromHMONITOR(hMon, count, phys))
                                {
                                    foreach (var p in phys)
                                    {
                                        candidates.Add((p, devName, pnpId));
                                    }
                                }
                            }
                            return true;
                        }, IntPtr.Zero);

                        if (candidates.Count > 0) break;
                    }

                    if (candidates.Count == 0 || ct.IsCancellationRequested)
                    {
                        _log?.Invoke($"RefreshMonitors: no candidates found (cancelled={ct.IsCancellationRequested}).");
                        ReleaseCandidates(candidates, -1);
                        return false;
                    }

                    for (int i = 0; i < candidates.Count; i++)
                    {
                        _log?.Invoke($"RefreshMonitors: candidate[{i}] dev='{candidates[i].deviceName}' pnp='{candidates[i].pnpId}' desc='{candidates[i].phys.szPhysicalMonitorDescription}'");
                    }

                    int matchedIndex = -1;
                    string matchedDesc = "";

                    // Pass 1 (Instant, zero I2C on non-KTC displays): Match any KTC monitor by EDID PNP ID (SKG27AE / SKG / KTC)
                    for (int i = 0; i < candidates.Count; i++)
                    {
                        if (ct.IsCancellationRequested) break;
                        if (IsKtcPnpId(candidates[i].pnpId))
                        {
                            // Verify DDC/CI is responsive on this KTC monitor (0xBD or 0x10 so all KTC models like M27P6 / M27P6S work)
                            bool bdOk = GetVcpInternal(candidates[i].phys.hPhysicalMonitor, VCP_DEVICE_ID, out uint cur, out _, attempts: 2, ct);
                            bool brOk = bdOk || GetVcpInternal(candidates[i].phys.hPhysicalMonitor, VCP_BRIGHTNESS, out _, out _, attempts: 2, ct);
                            _log?.Invoke($"RefreshMonitors: Pass1 KTC[{i}] bdOk={bdOk}(val={cur}) brOk={brOk}");
                            if (bdOk || brOk)
                            {
                                matchedIndex = i;
                                matchedDesc = "KTC M27P6S";
                                _hasMatchedKtcPnp = true;
                                break;
                            }
                        }
                    }

                    // Pass 2 (Strict KTC-only fallback for unknown KTC EDID revisions): ONLY accept VCP 0xBD == 100.
                    // Skip Pass 2 completely if we already know the KTC monitor uses an SKG/KTC PNP ID (avoids probing Samsung during Dual-Mode reboot).
                    if (matchedIndex < 0 && !_hasMatchedKtcPnp && !ct.IsCancellationRequested)
                    {
                        for (int i = 0; i < candidates.Count; i++)
                        {
                            if (ct.IsCancellationRequested) break;
                            if (IsKtcPnpId(candidates[i].pnpId)) continue;
                            bool bdOk = GetVcpInternal(candidates[i].phys.hPhysicalMonitor, VCP_DEVICE_ID, out uint cur, out _, attempts: 2, ct);
                            _log?.Invoke($"RefreshMonitors: Pass2 candidate[{i}] bdOk={bdOk}(val={cur})");
                            if (bdOk && cur == 100)
                            {
                                matchedIndex = i;
                                matchedDesc = "KTC M27P6S";
                                break;
                            }
                        }
                    }

                    if (matchedIndex >= 0)
                    {
                        _targetPhysicalMonitor = candidates[matchedIndex].phys;
                        _targetDeviceName = candidates[matchedIndex].deviceName;
                        _targetDescription = matchedDesc;
                        _log?.Invoke($"RefreshMonitors: bound to candidate[{matchedIndex}] ({_targetDeviceName}, {candidates[matchedIndex].pnpId}).");
                    }
                    else
                    {
                        _log?.Invoke("RefreshMonitors: no KTC monitor matched.");
                    }

                    ReleaseCandidates(candidates, matchedIndex);
                    return matchedIndex >= 0;
                }
                finally
                {
                    ReleaseCrossProcessLock();
                }
            }
        }

        private static void ReleaseCandidates(List<(PHYSICAL_MONITOR phys, string? deviceName, string pnpId)> candidates, int keepIndex)
        {
            var toDestroy = new List<PHYSICAL_MONITOR>();
            for (int i = 0; i < candidates.Count; i++)
            {
                if (i != keepIndex) toDestroy.Add(candidates[i].phys);
            }
            if (toDestroy.Count > 0)
            {
                DestroyPhysicalMonitors((uint)toDestroy.Count, toDestroy.ToArray());
            }
        }

        /// <summary>
        /// Lightweight probe to check if the KTC monitor is online and responding to DDC/CI.
        /// Optionally verifies that hardware VCP Dual-Mode (0xE5) reports the expected value (resolution-agnostic).
        /// </summary>
        public bool ProbeReady(CancellationToken ct = default, uint? expectedDualMode = null)
        {
            if (!RefreshMonitors(ct, maxEnumAttempts: 1)) return false;

            lock (_i2cLock)
            {
                if (!IsConnected || ct.IsCancellationRequested) return false;

                if (!AcquireCrossProcessLock(3000, ct)) return false;
                try
                {
                    IntPtr hMon = _targetPhysicalMonitor!.Value.hPhysicalMonitor;
                    if (!GetVcpInternal(hMon, VCP_DUAL_MODE, out uint dmCur, out _, attempts: 1, ct))
                    {
                        return false;
                    }

                    if (expectedDualMode.HasValue && dmCur != expectedDualMode.Value)
                    {
                        _log?.Invoke($"ProbeReady: VCP 0xE5 Dual-Mode={dmCur}, waiting for {expectedDualMode.Value}...");
                        return false;
                    }

                    return true;
                }
                finally
                {
                    ReleaseCrossProcessLock();
                }
            }
        }

        public bool SetVcp(byte code, uint value, CancellationToken ct = default)
        {
            lock (_i2cLock)
            {
                if (_disposed || ct.IsCancellationRequested) return false;

                if (!IsConnected)
                {
                    if (!RefreshMonitors(ct, maxEnumAttempts: 2)) return false;
                }

                if (!AcquireCrossProcessLock(5000, ct)) return false;
                try
                {
                    IntPtr hMon = _targetPhysicalMonitor!.Value.hPhysicalMonitor;
                    if (SetVcpInternal(hMon, code, value, ct)) return true;
                }
                finally
                {
                    ReleaseCrossProcessLock();
                }

                // Handle may have gone stale after a display change — re-acquire once and retry
                if (ct.IsCancellationRequested) return false;
                if (!RefreshMonitors(ct, maxEnumAttempts: 2)) return false;

                if (!AcquireCrossProcessLock(5000, ct)) return false;
                try
                {
                    IntPtr hMon = _targetPhysicalMonitor!.Value.hPhysicalMonitor;
                    return SetVcpInternal(hMon, code, value, ct);
                }
                finally
                {
                    ReleaseCrossProcessLock();
                }
            }
        }

        public bool SetMultipleVcp((byte code, uint value)[] commands, CancellationToken ct = default)
        {
            bool allOk = true;
            foreach (var (code, value) in commands)
            {
                if (ct.IsCancellationRequested) return false;
                if (!SetVcp(code, value, ct)) allOk = false;
            }
            return allOk;
        }

        public bool GetVcp(byte code, out uint current, CancellationToken ct = default)
        {
            current = 0;
            lock (_i2cLock)
            {
                if (_disposed || !IsConnected || ct.IsCancellationRequested) return false;
                if (!AcquireCrossProcessLock(5000, ct)) return false;
                try
                {
                    return GetVcpInternal(_targetPhysicalMonitor!.Value.hPhysicalMonitor, code, out current, out _, attempts: 3, ct);
                }
                finally
                {
                    ReleaseCrossProcessLock();
                }
            }
        }

        /// <summary>
        /// Reads ONLY the requested feature keys (e.g. for Favorites or a single category tab).
        /// Fast, cancellable, and fails fast if 3 consecutive I2C reads fail.
        /// </summary>
        public MonitorStateSnapshot? ReadFeatureKeys(ISet<string> featureKeys, MonitorStateSnapshot? existing, CancellationToken ct)
        {
            if (ct.IsCancellationRequested) return null;

            if (!IsConnected && !RefreshMonitors(ct, maxEnumAttempts: 2))
            {
                return new MonitorStateSnapshot { Connected = false };
            }

            var state = existing ?? new MonitorStateSnapshot();
            state.Connected = true;
            state.MonitorName = _targetDescription;

            var mode = GetDisplayMode(_targetDeviceName);
            state.Width = mode.width;
            state.Height = mode.height;
            state.RefreshRate = mode.freq;
            state.DisplayModeStr = $"{mode.width}x{mode.height} @ {mode.freq}Hz";
            state.WindowsHdr = IsWindowsHdrEnabled(_targetDeviceName);

            int consecutiveFailures = 0;
            bool ReadReg(byte code, out uint val)
            {
                val = 0;
                if (ct.IsCancellationRequested) return false;
                if (GetVcp(code, out val, ct))
                {
                    consecutiveFailures = 0;
                    return true;
                }
                consecutiveFailures++;
                return false;
            }

            // Always read live scaler resolution & exact vertical refresh for the header badge (~60ms)
            if (ReadReg(VCP_HW_RES_WIDTH, out uint hdrW)) state.HwResWidth = hdrW;
            if (ReadReg(VCP_HW_RES_HEIGHT, out uint hdrH)) state.HwResHeight = hdrH;
            if (ReadReg(VCP_V_FREQ, out uint hdrVf)) state.VerticalFreqX100 = hdrVf;
            if (consecutiveFailures >= 3 || ct.IsCancellationRequested) return HandlePollAbort(ct);

            bool Need(string key) => featureKeys.Contains(key);

            // Display
            if (Need("brightness") && ReadReg(VCP_BRIGHTNESS, out uint br) && br > 0) state.Brightness = br;
            if (Need("contrast") && ReadReg(VCP_CONTRAST, out uint contrast) && contrast > 0) state.Contrast = contrast;
            if (Need("blackeq") && ReadReg(VCP_BLACK_EQUALIZE, out uint beq)) state.BlackEq = beq;
            if (consecutiveFailures >= 3 || ct.IsCancellationRequested) return HandlePollAbort(ct);

            if (Need("sharpness") && ReadReg(VCP_SHARPNESS, out uint sharp)) state.Sharpness = sharp;
            if (Need("preset") && ReadReg(VCP_PRESET, out uint preset)) state.Preset = preset;
            if (Need("aspect") && ReadReg(VCP_ASPECT_RATIO, out uint aspect)) state.AspectRatio = aspect;
            // Read profmode also when color calibration features are requested so Native lockout is accurate
            if ((Need("profmode") || Need("gamma") || Need("hue") || Need("sat") || Need("lowblue")) &&
                ReadReg(VCP_PROFESSIONAL_MODE, out uint prof))
            {
                state.ProfMode = prof;
            }
            if (consecutiveFailures >= 3 || ct.IsCancellationRequested) return HandlePollAbort(ct);

            // Gaming Setup
            if (Need("sync") && ReadReg(VCP_ADAPTIVE_SYNC, out uint sync)) state.AdaptiveSync = sync;
            if (Need("overdrive") && ReadReg(VCP_OVERDRIVE, out uint od)) state.Overdrive = od;
            if (Need("gameassist"))
            {
                if (ReadReg(VCP_TIMER, out uint timer)) state.Timer = timer;
                if (ReadReg(VCP_CROSSHAIR, out uint cross)) state.Crosshair = cross;
                if (ReadReg(VCP_FPS_DISPLAY, out uint fps)) state.FpsCounter = fps;
            }
            if (Need("lag") && ReadReg(VCP_LOW_INPUT_LAG, out uint lag)) state.LowInputLag = lag;
            if (Need("dac") && ReadReg(VCP_DAC_MPRT, out uint dac)) state.Dac = dac;
            if (consecutiveFailures >= 3 || ct.IsCancellationRequested) return HandlePollAbort(ct);

            // Advanced Settings
            if (Need("hdr") && ReadReg(VCP_HDR, out uint hdr)) state.Hdr = hdr;
            if (Need("rgb") && ReadReg(VCP_RGB_LIGHT, out uint rgb)) state.RgbLight = rgb;
            if (Need("localdimming") && ReadReg(VCP_LOCAL_DIMMING, out uint ld)) state.LocalDimming = ld;
            if (Need("kvm") && ReadReg(VCP_KVM, out uint kvm)) state.Kvm = kvm;
            if ((Need("usbsleep") || Need("dcr")) && ReadReg(VCP_USB_SLEEP, out uint sleep)) state.UsbSleep = sleep;
            if (Need("dualmode") && ReadReg(VCP_DUAL_MODE, out uint dm)) state.DualMode = dm;
            if (Need("uniformity") && ReadReg(VCP_SMART_UNIFORMITY, out uint uni)) state.SmartUniformity = uni;
            if (Need("dsc") && ReadReg(VCP_DSC, out uint dsc)) state.Dsc = dsc;
            if (consecutiveFailures >= 3 || ct.IsCancellationRequested) return HandlePollAbort(ct);

            // Input & System
            if (Need("input") && ReadReg(VCP_INPUT_SOURCE, out uint inp)) state.InputSource = inp;
            if (Need("language") && ReadReg(VCP_OSD_LANGUAGE, out uint lang)) state.OsdLanguage = lang;
            if (Need("osdsetup"))
            {
                if (ReadReg(VCP_OSD_H_POS, out uint hPos)) state.OsdHPos = hPos;
                if (ReadReg(VCP_OSD_V_POS, out uint vPos)) state.OsdVPos = vPos;
                if (ReadReg(VCP_OSD_TIMEOUT, out uint timeout)) state.OsdTimeout = timeout;
                if (ReadReg(VCP_OSD_TRANSPARENCY, out uint transp)) state.OsdTransparency = transp;
                if (ReadReg(VCP_OSD_STYLE, out uint style)) state.OsdStyle = style;
            }
            if (Need("led") && ReadReg(VCP_LED_INDICATOR, out uint led)) state.LedIndicator = led;
            if (Need("audio"))
            {
                if (ReadReg(VCP_VOLUME, out uint vol)) state.Volume = vol;
                if (ReadReg(VCP_AUDIO_MUTE, out uint mute)) state.Mute = mute;
            }
            if (Need("monitorinfo"))
            {
                if (ReadReg(VCP_USAGE_TIME, out uint hrs)) state.UsageHours = hrs;
                if (ReadReg(VCP_H_FREQ, out uint hf)) state.HorizontalFreqX100 = hf;
            }
            if (consecutiveFailures >= 3 || ct.IsCancellationRequested) return HandlePollAbort(ct);

            // Color
            if (Need("colortemp"))
            {
                if (ReadReg(VCP_COLOR_TEMP, out uint ctVal)) state.ColorTemp = ctVal;
                if (state.ColorTemp == 4)
                {
                    if (ReadReg(VCP_COLOR_TEMP_RED, out uint ur)) state.UserRed = ur;
                    if (ReadReg(VCP_COLOR_TEMP_GREEN, out uint ug)) state.UserGreen = ug;
                    if (ReadReg(VCP_COLOR_TEMP_BLUE, out uint ub)) state.UserBlue = ub;
                }
            }
            if (Need("gamma") && ReadReg(VCP_GAMMA, out uint gamma)) state.Gamma = gamma;
            if (Need("lowblue") && ReadReg(VCP_LOW_BLUE_LIGHT, out uint lowBlue)) state.LowBlue = lowBlue;
            if (Need("colorrange") && ReadReg(VCP_COLOR_RANGE, out uint colRange)) state.ColorRange = colRange;
            if (consecutiveFailures >= 3 || ct.IsCancellationRequested) return HandlePollAbort(ct);

            if (Need("hue") && state.ProfMode == 0)
            {
                if (ReadReg(VCP_HUE_RED, out uint hr)) state.HueRed = hr;
                if (ReadReg(VCP_HUE_GREEN, out uint hg)) state.HueGreen = hg;
                if (ReadReg(VCP_HUE_BLUE, out uint hb)) state.HueBlue = hb;
                if (ReadReg(VCP_HUE_CYAN, out uint hc)) state.HueCyan = hc;
                if (ReadReg(VCP_HUE_MAGENTA, out uint hm)) state.HueMagenta = hm;
                if (ReadReg(VCP_HUE_YELLOW, out uint hy)) state.HueYellow = hy;
                if (consecutiveFailures >= 3 || ct.IsCancellationRequested) return HandlePollAbort(ct);
            }

            if (Need("sat") && state.ProfMode == 0)
            {
                if (ReadReg(VCP_SAT_RED, out uint sr)) state.SatRed = sr;
                if (ReadReg(VCP_SAT_GREEN, out uint sg)) state.SatGreen = sg;
                if (ReadReg(VCP_SAT_BLUE, out uint sb)) state.SatBlue = sb;
                if (ReadReg(VCP_SAT_CYAN, out uint sc)) state.SatCyan = sc;
                if (ReadReg(VCP_SAT_MAGENTA, out uint sm)) state.SatMagenta = sm;
                if (ReadReg(VCP_SAT_YELLOW, out uint sy)) state.SatYellow = sy;
                if (consecutiveFailures >= 3 || ct.IsCancellationRequested) return HandlePollAbort(ct);
            }

            return ct.IsCancellationRequested ? null : state;
        }

        /// <summary>
        /// Phase 1: Reads essential monitor settings (Display, Core Color, Gaming, Advanced, Input, System).
        /// Releases lock between reads so user commands can preempt if cancelled, and aborts early if the handle goes dead.
        /// </summary>
        public MonitorStateSnapshot? ReadEssentialState(CancellationToken ct)
        {
            if (ct.IsCancellationRequested) return null;

            if (!IsConnected && !RefreshMonitors(ct, maxEnumAttempts: 2))
            {
                return new MonitorStateSnapshot { Connected = false };
            }

            var state = new MonitorStateSnapshot
            {
                Connected = true,
                MonitorName = _targetDescription
            };

            var mode = GetDisplayMode(_targetDeviceName);
            state.Width = mode.width;
            state.Height = mode.height;
            state.RefreshRate = mode.freq;
            state.DisplayModeStr = $"{mode.width}x{mode.height} @ {mode.freq}Hz";
            state.WindowsHdr = IsWindowsHdrEnabled(_targetDeviceName);

            int consecutiveFailures = 0;
            bool ReadReg(byte code, out uint val)
            {
                val = 0;
                if (ct.IsCancellationRequested) return false;
                if (GetVcp(code, out val, ct))
                {
                    consecutiveFailures = 0;
                    return true;
                }
                consecutiveFailures++;
                return false;
            }

            // Always read live scaler resolution & exact vertical refresh for the header badge (~60ms)
            if (ReadReg(VCP_HW_RES_WIDTH, out uint hdrW)) state.HwResWidth = hdrW;
            if (ReadReg(VCP_HW_RES_HEIGHT, out uint hdrH)) state.HwResHeight = hdrH;
            if (ReadReg(VCP_V_FREQ, out uint hdrVf)) state.VerticalFreqX100 = hdrVf;
            if (consecutiveFailures >= 3 || ct.IsCancellationRequested) return HandlePollAbort(ct);

            // Display
            if (ReadReg(VCP_BRIGHTNESS, out uint br) && br > 0) state.Brightness = br;
            if (ReadReg(VCP_CONTRAST, out uint contrast) && contrast > 0) state.Contrast = contrast;
            if (ReadReg(VCP_BLACK_EQUALIZE, out uint beq)) state.BlackEq = beq;
            if (consecutiveFailures >= 3 || ct.IsCancellationRequested) return HandlePollAbort(ct);

            if (ReadReg(VCP_SHARPNESS, out uint sharp)) state.Sharpness = sharp;
            if (ReadReg(VCP_PRESET, out uint preset)) state.Preset = preset;
            if (ReadReg(VCP_ASPECT_RATIO, out uint aspect)) state.AspectRatio = aspect;
            if (ReadReg(VCP_PROFESSIONAL_MODE, out uint prof)) state.ProfMode = prof;
            if (consecutiveFailures >= 3 || ct.IsCancellationRequested) return HandlePollAbort(ct);

            // Core Color
            if (ReadReg(VCP_COLOR_TEMP, out uint ctVal)) state.ColorTemp = ctVal;
            if (ReadReg(VCP_GAMMA, out uint gamma)) state.Gamma = gamma;
            if (ReadReg(VCP_LOW_BLUE_LIGHT, out uint lowBlue)) state.LowBlue = lowBlue;
            if (ReadReg(VCP_COLOR_RANGE, out uint colRange)) state.ColorRange = colRange;
            if (consecutiveFailures >= 3 || ct.IsCancellationRequested) return HandlePollAbort(ct);

            // Gaming Setup
            if (ReadReg(VCP_ADAPTIVE_SYNC, out uint sync)) state.AdaptiveSync = sync;
            if (ReadReg(VCP_OVERDRIVE, out uint od)) state.Overdrive = od;
            if (ReadReg(VCP_TIMER, out uint timer)) state.Timer = timer;
            if (ReadReg(VCP_CROSSHAIR, out uint cross)) state.Crosshair = cross;
            if (ReadReg(VCP_FPS_DISPLAY, out uint fps)) state.FpsCounter = fps;
            if (ReadReg(VCP_LOW_INPUT_LAG, out uint lag)) state.LowInputLag = lag;
            if (ReadReg(VCP_DAC_MPRT, out uint dac)) state.Dac = dac;
            if (consecutiveFailures >= 3 || ct.IsCancellationRequested) return HandlePollAbort(ct);

            // Advanced Settings
            if (ReadReg(VCP_HDR, out uint hdr)) state.Hdr = hdr;
            if (ReadReg(VCP_RGB_LIGHT, out uint rgb)) state.RgbLight = rgb;
            if (ReadReg(VCP_LOCAL_DIMMING, out uint ld)) state.LocalDimming = ld;
            if (ReadReg(VCP_KVM, out uint kvm)) state.Kvm = kvm;
            if (ReadReg(VCP_USB_SLEEP, out uint sleep)) state.UsbSleep = sleep;
            if (ReadReg(VCP_DUAL_MODE, out uint dm)) state.DualMode = dm;
            if (ReadReg(VCP_SMART_UNIFORMITY, out uint uni)) state.SmartUniformity = uni;
            if (ReadReg(VCP_DSC, out uint dsc)) state.Dsc = dsc;
            if (consecutiveFailures >= 3 || ct.IsCancellationRequested) return HandlePollAbort(ct);

            // Input & System
            if (ReadReg(VCP_INPUT_SOURCE, out uint inp)) state.InputSource = inp;
            if (ReadReg(VCP_LED_INDICATOR, out uint led)) state.LedIndicator = led;
            if (ReadReg(VCP_VOLUME, out uint vol)) state.Volume = vol;
            if (ReadReg(VCP_AUDIO_MUTE, out uint mute)) state.Mute = mute;
            if (ct.IsCancellationRequested) return null;

            // User RGB only needs immediate read if Color Temp is User (4)
            if (state.ColorTemp == 4)
            {
                if (ReadReg(VCP_COLOR_TEMP_RED, out uint ur)) state.UserRed = ur;
                if (ReadReg(VCP_COLOR_TEMP_GREEN, out uint ug)) state.UserGreen = ug;
                if (ReadReg(VCP_COLOR_TEMP_BLUE, out uint ub)) state.UserBlue = ub;
            }

            return ct.IsCancellationRequested ? null : state;
        }

        /// <summary>
        /// Phase 2: Reads secondary Color calibration registers (User RGB if not read, 6-Axis Hue & Saturation).
        /// Fully cancellable so user interaction is never delayed.
        /// </summary>
        public bool ReadSecondaryColorState(MonitorStateSnapshot state, CancellationToken ct)
        {
            if (ct.IsCancellationRequested || !IsConnected) return false;

            int consecutiveFailures = 0;
            bool ReadReg(byte code, out uint val)
            {
                val = 0;
                if (ct.IsCancellationRequested) return false;
                if (GetVcp(code, out val, ct))
                {
                    consecutiveFailures = 0;
                    return true;
                }
                consecutiveFailures++;
                return false;
            }

            if (state.ColorTemp != 4)
            {
                if (ReadReg(VCP_COLOR_TEMP_RED, out uint ur)) state.UserRed = ur;
                if (ReadReg(VCP_COLOR_TEMP_GREEN, out uint ug)) state.UserGreen = ug;
                if (ReadReg(VCP_COLOR_TEMP_BLUE, out uint ub)) state.UserBlue = ub;
                if (consecutiveFailures >= 3 || ct.IsCancellationRequested) return false;
            }

            // 6-Axis Hue & Saturation are only active in Native mode (profMode == 0)
            if (state.ProfMode == 0)
            {
                if (ReadReg(VCP_HUE_RED, out uint hr)) state.HueRed = hr;
                if (ReadReg(VCP_HUE_GREEN, out uint hg)) state.HueGreen = hg;
                if (ReadReg(VCP_HUE_BLUE, out uint hb)) state.HueBlue = hb;
                if (ReadReg(VCP_HUE_CYAN, out uint hc)) state.HueCyan = hc;
                if (ReadReg(VCP_HUE_MAGENTA, out uint hm)) state.HueMagenta = hm;
                if (ReadReg(VCP_HUE_YELLOW, out uint hy)) state.HueYellow = hy;
                if (consecutiveFailures >= 3 || ct.IsCancellationRequested) return false;

                if (ReadReg(VCP_SAT_RED, out uint sr)) state.SatRed = sr;
                if (ReadReg(VCP_SAT_GREEN, out uint sg)) state.SatGreen = sg;
                if (ReadReg(VCP_SAT_BLUE, out uint sb)) state.SatBlue = sb;
                if (ReadReg(VCP_SAT_CYAN, out uint sc)) state.SatCyan = sc;
                if (ReadReg(VCP_SAT_MAGENTA, out uint sm)) state.SatMagenta = sm;
                if (ReadReg(VCP_SAT_YELLOW, out uint sy)) state.SatYellow = sy;
                if (consecutiveFailures >= 3 || ct.IsCancellationRequested) return false;
            }

            state.SecondaryColorLoaded = true;
            return !ct.IsCancellationRequested;
        }

        private MonitorStateSnapshot? HandlePollAbort(CancellationToken ct)
        {
            if (ct.IsCancellationRequested) return null;
            // Handle likely went stale — clear it so next refresh re-enumerates
            InvalidateHandle();
            return new MonitorStateSnapshot { Connected = false };
        }

        public void InvalidateHandle()
        {
            lock (_i2cLock)
            {
                CleanupInternal();
            }
        }

        public static (int width, int height, int freq) GetDisplayMode(string? deviceName)
        {
            var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
            if (!string.IsNullOrEmpty(deviceName) && EnumDisplaySettings(deviceName, -1, ref dm))
            {
                return (dm.dmPelsWidth, dm.dmPelsHeight, dm.dmDisplayFrequency);
            }
            if (EnumDisplaySettings(null, -1, ref dm))
            {
                return (dm.dmPelsWidth, dm.dmPelsHeight, dm.dmDisplayFrequency);
            }
            return (0, 0, 0);
        }

        public static bool IsWindowsHdrEnabled(string? targetDeviceName)
        {
            try
            {
                uint pathCount = 0;
                uint modeCount = 0;
                const uint QDC_ONLY_ACTIVE_PATHS = 0x00000002;
                int status = QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, null, ref modeCount, null, IntPtr.Zero);
                if (status != 0 || pathCount == 0) return false;

                var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
                var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
                status = QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                if (status != 0) return false;

                for (int i = 0; i < pathCount; i++)
                {
                    var p = paths[i];

                    if (!string.IsNullOrEmpty(targetDeviceName))
                    {
                        var srcName = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
                        srcName.header.type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
                        srcName.header.size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>();
                        srcName.header.adapterId = p.sourceInfo.adapterId;
                        srcName.header.id = p.sourceInfo.id;

                        if (DisplayConfigGetDeviceInfo(ref srcName) == 0 &&
                            !string.Equals(srcName.viewGdiDeviceName, targetDeviceName, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                    }

                    var colorInfo = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO();
                    colorInfo.header.type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO;
                    colorInfo.header.size = (uint)Marshal.SizeOf<DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO>();
                    colorInfo.header.adapterId = p.targetInfo.adapterId;
                    colorInfo.header.id = p.targetInfo.id;

                    if (DisplayConfigGetDeviceInfo(ref colorInfo) == 0)
                    {
                        if ((colorInfo.value & 0x2) != 0) return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool GetVcpInternal(IntPtr hMon, byte code, out uint current, out uint max, int attempts, CancellationToken ct)
        {
            current = 0;
            max = 0;

            for (int attempt = 0; attempt < attempts; attempt++)
            {
                if (ct.IsCancellationRequested) return false;
                if (GetVCPFeatureAndVCPFeatureReply(hMon, code, out _, out current, out max))
                {
                    SleepCancellable(20, ct);
                    return true;
                }
                if (attempt + 1 < attempts)
                {
                    SleepCancellable(35, ct);
                }
            }
            return false;
        }

        private static bool SetVcpInternal(IntPtr hMon, byte code, uint value, CancellationToken ct)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (ct.IsCancellationRequested) return false;
                if (SetVCPFeature(hMon, code, value))
                {
                    SleepCancellable(35, ct);
                    return true;
                }
                if (attempt + 1 < 3)
                {
                    SleepCancellable(45, ct);
                }
            }
            return false;
        }

        private static void SleepCancellable(int ms, CancellationToken ct)
        {
            if (ct.CanBeCanceled)
            {
                ct.WaitHandle.WaitOne(ms);
            }
            else
            {
                Thread.Sleep(ms);
            }
        }

        private void CleanupInternal()
        {
            if (_targetPhysicalMonitor.HasValue)
            {
                DestroyPhysicalMonitors(1, new[] { _targetPhysicalMonitor.Value });
                _targetPhysicalMonitor = null;
            }
            _targetDeviceName = null;
            _targetDescription = "";
        }

        public void Dispose()
        {
            lock (_i2cLock)
            {
                if (_disposed) return;
                _disposed = true;
                CleanupInternal();
            }
            _crossProcessMutex.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
