using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;

namespace KtcCli
{
    internal class Program
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int left, top, right, bottom; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct PHYSICAL_MONITOR
        {
            public IntPtr hPhysicalMonitor;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szPhysicalMonitorDescription;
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
            DISPLAYCONFIG_DEVICE_INFO_GET_HEADER_NAME = 1,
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

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            public uint value; // bitfield: advancedColorSupported(1), advancedColorEnabled(2), etc.
            public uint colorEncoding;
            public int bitsPerColorChannel;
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

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string viewGdiDeviceName;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAYCONFIG_TARGET_DEVICE_NAME
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            public uint flags;
            public uint outputTechnology;
            public ushort edidManufactureId;
            public ushort edidProductCodeId;
            public uint connectorInstance;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
            public string monitorFriendlyDeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string monitorDevicePath;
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

        [DllImport("user32.dll")]
        private static extern bool EnumDisplaySettings(string? lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME requestPacket);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_TARGET_DEVICE_NAME requestPacket);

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

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint pdwNumberOfPhysicalMonitors);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool DestroyPhysicalMonitor(IntPtr hMonitor);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, [In] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr hMonitor, byte bVCPCode, out uint pvct, out uint pdwCurrentValue, out uint pdwMaximumValue);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool SetVCPFeature(IntPtr hMonitor, byte bVCPCode, uint dwNewValue);

        // VCP Codes
        private const byte VCP_BRIGHTNESS = 0x10;
        private const byte VCP_CONTRAST = 0x12;
        private const byte VCP_COLOR_TEMP = 0x14;
        private const byte VCP_COLOR_TEMP_RED = 0x16;
        private const byte VCP_COLOR_TEMP_GREEN = 0x18;
        private const byte VCP_COLOR_TEMP_BLUE = 0x1A;
        private const byte VCP_COLOR_RANGE = 0xF2;
        private const byte VCP_BLACK_EQUALIZE = 0x2E;
        private const byte VCP_INPUT_SOURCE = 0x60;
        private const byte VCP_VOLUME = 0x63;
        private const byte VCP_GAMMA = 0x72;
        private const byte VCP_SHARPNESS = 0x87;
        private const byte VCP_SATURATION = 0x8A;
        private const byte VCP_AUDIO_MUTE = 0x8D;
        private const byte VCP_DEVICE_ID = 0xBD;
        private const byte VCP_PROFESSIONAL_MODE = 0xF1;
        private const byte VCP_ADAPTIVE_SYNC = 0xCF;
        private const byte VCP_TIMER = 175; // 0xAF: 0=Off, 1=15m, 2=30m, 3=45m, 4=60m, 5=90m, 6=00:00
        private const byte VCP_CROSSHAIR = 216; // 0xD8: 0=Off, 1..10
        private const byte VCP_AI_CROSSHAIR = 0xF8; // 0=Off, 1, 2 (EUR-1.0.2+)
        private const byte VCP_FPS_DISPLAY = 228; // 0xE4: 0=Off, 1=On
        private const byte VCP_GAME_ASSIST = 216; // Compatibility alias
        private const byte VCP_KVM = 0xD9;
        private const byte VCP_DSC = 0xDA;
        private const byte VCP_ASPECT_RATIO = 0xDB;
        private const byte VCP_PRESET = 0xDC;
        private const byte VCP_HDR = 0xE9;
        private const byte VCP_OVERDRIVE = 0xE0;
        private const byte VCP_DAC_MPRT = 0xE1;
        private const byte VCP_LOW_INPUT_LAG = 0xE2;
        private const byte VCP_RGB_LIGHT = 0xD1;
        private const byte VCP_DUAL_MODE = 0xE5;
        private const byte VCP_LED_INDICATOR = 0xEA;
        private const byte VCP_DCR = 0xF3;       // 0=Off, 1=On (Dynamic Contrast Ratio)
        private const byte VCP_USB_SLEEP = 0xF0; // 0..2 (USB Sleep Power, EUR-1.0.2+)
        private const byte VCP_LOCAL_DIMMING = 0xF4;
        private const byte VCP_LOW_BLUE_LIGHT = 0xFB;

        // 1-Shot Color Calibration Resets (write 1 -> resets all channels to 50)
        private const byte VCP_RESET_USER_RGB = 0x0A;
        private const byte VCP_RESET_HUE = 0xEC;
        private const byte VCP_RESET_SAT = 0xCE;

        // 6-Axis Hue
        private const byte VCP_HUE_RED = 155; // 0x9B
        private const byte VCP_HUE_GREEN = 157; // 0x9D
        private const byte VCP_HUE_BLUE = 159; // 0x9F
        private const byte VCP_HUE_CYAN = 158; // 0x9E
        private const byte VCP_HUE_MAGENTA = 160; // 0xA0
        private const byte VCP_HUE_YELLOW = 156; // 0x9C

        // 6-Axis Saturation
        private const byte VCP_SAT_RED = 89; // 0x59
        private const byte VCP_SAT_GREEN = 91; // 0x5B
        private const byte VCP_SAT_BLUE = 93; // 0x5D
        private const byte VCP_SAT_CYAN = 92; // 0x5C
        private const byte VCP_SAT_MAGENTA = 94; // 0x5E
        private const byte VCP_SAT_YELLOW = 90; // 0x5A

        static void Main(string[] args)
        {
            if (args.Length == 0 || args.Any(a => a is "-h" or "--help" or "/?"))
            {
                PrintHelp();
                return;
            }

            // Launch GUI if requested
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--gui" || args[i] == "-g")
                {
                    LaunchGui();
                    return;
                }
            }

            // Standalone read-only Factory Calibration & LUT telemetry (zycolor V5.0.1, VCP 0x81)
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].Equals("--calibration-info", StringComparison.OrdinalIgnoreCase) ||
                    args[i].Equals("--calibration", StringComparison.OrdinalIgnoreCase))
                {
                    bool wantJson = args.Any(a => a.Equals("--json", StringComparison.OrdinalIgnoreCase) || a.Equals("-j", StringComparison.OrdinalIgnoreCase));
                    string? outFile = null;
                    for (int k = 0; k < args.Length - 1; k++)
                    {
                        if (args[k].Equals("--out", StringComparison.OrdinalIgnoreCase))
                        {
                            outFile = args[k + 1];
                            break;
                        }
                    }

                    var hsp = new KtcMonitorControl.HspScalingService();
                    var cal = hsp.ReadFactoryCalibrationTelemetry();
                    if (wantJson)
                    {
                        var payload = new Dictionary<string, object?>
                        {
                            ["success"] = cal.Success,
                            ["adminRequired"] = cal.AdminRequired,
                            ["vendor"] = cal.VendorName,
                            ["protocol"] = cal.Protocol,
                            ["version"] = cal.Version,
                            ["factoryWbRgbGain"] = cal.FactoryWbRgbGain?.Select(b => (int)b).ToArray(),
                            ["activeLutSlotHex"] = KtcMonitorControl.HspScalingService.FormatHex(cal.ActiveLutSlot),
                            ["calibrationHeaderHex"] = KtcMonitorControl.HspScalingService.FormatHex(cal.CalibrationHeader),
                            ["capabilitiesHex"] = KtcMonitorControl.HspScalingService.FormatHex(cal.Capabilities),
                            ["gamutMetaHex"] = KtcMonitorControl.HspScalingService.FormatHex(cal.GamutMeta),
                            ["presetLutMetaHex"] = KtcMonitorControl.HspScalingService.FormatHex(cal.PresetLutMeta),
                            ["hdrLdStateHex"] = KtcMonitorControl.HspScalingService.FormatHex(cal.HdrLdState),
                            ["sixAxisLuminance"] = cal.SixAxisLuma?.Select(b => (int)b).ToArray(),
                            ["message"] = cal.Message
                        };
                        string jsonOut = JsonSerializer.Serialize(payload);
                        if (!string.IsNullOrWhiteSpace(outFile))
                            File.WriteAllText(outFile, jsonOut);
                        else
                            Console.WriteLine(jsonOut);
                    }
                    else if (!cal.Success)
                    {
                        Console.WriteLine($"Factory Calibration Telemetry (VCP 0x81): FAILED — {cal.Message}");
                    }
                    else
                    {
                        Console.WriteLine($"\n[Factory Calibration & LUT Telemetry — {cal.Protocol} {cal.Version} ({cal.VendorName})]");
                        if (cal.FactoryWbRgbGain is { Length: >= 3 } wb)
                            Console.WriteLine($"  Factory WB RGB Gain (0x0D): R={wb[0]} G={wb[1]} B={wb[2]}  [{KtcMonitorControl.HspScalingService.FormatHex(wb)}]");
                        Console.WriteLine($"  Active LUT Slot     (0x51): {KtcMonitorControl.HspScalingService.FormatHex(cal.ActiveLutSlot)}");
                        Console.WriteLine($"  Calibration Header  (0x55): {KtcMonitorControl.HspScalingService.FormatHex(cal.CalibrationHeader)}");
                        Console.WriteLine($"  Capabilities        (0x43): {KtcMonitorControl.HspScalingService.FormatHex(cal.Capabilities)}");
                        Console.WriteLine($"  Gamut Metadata      (0x57): {KtcMonitorControl.HspScalingService.FormatHex(cal.GamutMeta)}");
                        Console.WriteLine($"  Preset LUT Metadata (0x58): {KtcMonitorControl.HspScalingService.FormatHex(cal.PresetLutMeta)}");
                        Console.WriteLine($"  HDR/LD Cal State    (0x62): {KtcMonitorControl.HspScalingService.FormatHex(cal.HdrLdState)}");
                        if (cal.SixAxisLuma is { Length: >= 6 } luma)
                            Console.WriteLine($"  6-Axis Luminance    (0x05): R={luma[0]} Y={luma[1]} G={luma[2]} C={luma[3]} B={luma[4]} M={luma[5]}");
                        else
                            Console.WriteLine($"  6-Axis Luminance    (0x05): {KtcMonitorControl.HspScalingService.FormatHex(cal.SixAxisLuma)}");
                        Console.WriteLine();
                    }
                    Environment.ExitCode = cal.Success ? 0 : 1;
                    return;
                }
            }

            // Standalone raw-I2C FHD 320Hz 2x2 Integer Scaling command (uses its own shared mutex lock)
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].Equals("--fhd-integer", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    string mode = args[i + 1].ToLowerInvariant();
                    var hsp = new KtcMonitorControl.HspScalingService();
                    var res = mode switch
                    {
                        "on" or "1" or "enable" => hsp.SetIntegerScaling(true),
                        "off" or "0" or "disable" => hsp.SetIntegerScaling(false),
                        _ => hsp.GetStatus()
                    };
                    string vendor = string.IsNullOrEmpty(res.VendorName) ? "" : $" [{res.VendorName}]";
                    Console.WriteLine($"FHD 320Hz 2x2 Integer Scaling{vendor}: {res.Status} — {res.Message}");
                    Environment.ExitCode = res.Success ? 0 : 1;
                    return;
                }
            }

            bool jsonRequested = false;
            bool listRequested = false;
            string? monitorFilter = null;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].ToLowerInvariant();
                if (a == "--json" || a == "-j")
                {
                    jsonRequested = true;
                }
                else if (a == "--list" || a == "--list-monitors")
                {
                    listRequested = true;
                }
                else if ((a == "--monitor" || a == "-m") && i + 1 < args.Length)
                {
                    monitorFilter = args[++i];
                }
            }

            if (listRequested)
            {
                PrintMonitorList(jsonRequested);
                return;
            }

            using var i2cMutex = new Mutex(false, @"Local\KtcMonitorDdcciMutex");
            bool mutexOwned = false;
            try
            {
                try { mutexOwned = i2cMutex.WaitOne(10000); }
                catch (AbandonedMutexException) { mutexOwned = true; }

                var found = FindKtcMonitor(monitorFilter);
                if (!found.HasValue)
                {
                    string errMsg = string.IsNullOrWhiteSpace(monitorFilter)
                        ? "Monitor not found or DDC/CI disabled in OSD"
                        : $"Compatible KTC monitor matching '{monitorFilter}' not found (use --list to view monitors)";
                    if (jsonRequested)
                    {
                        Console.WriteLine(JsonSerializer.Serialize(new { connected = false, error = errMsg }));
                    }
                    else
                    {
                        Console.WriteLine($"Error: {errMsg}.");
                    }
                    return;
                }

                var physMon = found.Value.phys;
                bool hasPhysMon = true;
                var hMon = physMon.hPhysicalMonitor;
                string? deviceName = found.Value.deviceName;
                string monName = found.Value.friendlyName;

                try
                {
                    for (int i = 0; i < args.Length; i++)
                    {
                        string arg = args[i].ToLowerInvariant();
                        switch (arg)
                        {
                            case "--monitor":
                            case "-m":
                                if (i + 1 < args.Length) i++;
                                break;

                            case "--status":
                            case "-s":
                                if (jsonRequested)
                                {
                                    PrintStatusJson(hMon, monName, deviceName);
                                }
                                else
                                {
                                    PrintStatusText(hMon, monName, deviceName);
                                }
                                break;

                        case "--brightness":
                        case "-b":
                            if (i + 1 < args.Length && uint.TryParse(args[++i], out uint bVal))
                            {
                                bVal = Math.Clamp(bVal, 0, 100);
                                bool ok = SetVcpSafe(hMon, VCP_BRIGHTNESS, bVal);
                                if (!jsonRequested) Console.WriteLine($"Brightness: {bVal}% {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--contrast":
                        case "-c":
                            if (i + 1 < args.Length && uint.TryParse(args[++i], out uint cVal))
                            {
                                cVal = Math.Clamp(cVal, 0, 100);
                                bool ok = SetVcpSafe(hMon, VCP_CONTRAST, cVal);
                                if (!jsonRequested) Console.WriteLine($"Contrast: {cVal}% {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--blackeq":
                            if (i + 1 < args.Length && uint.TryParse(args[++i], out uint beqVal))
                            {
                                beqVal = Math.Clamp(beqVal, 0, 100);
                                bool ok = SetVcpSafe(hMon, VCP_BLACK_EQUALIZE, beqVal);
                                if (!jsonRequested) Console.WriteLine($"Black Equalize: {beqVal} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--sharpness":
                            if (i + 1 < args.Length && uint.TryParse(args[++i], out uint sharpVal))
                            {
                                sharpVal = Math.Clamp(sharpVal, 0, 10);
                                bool ok = SetVcpSafe(hMon, VCP_SHARPNESS, sharpVal);
                                if (!jsonRequested) Console.WriteLine($"Sharpness: {sharpVal * 10}% {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--overdrive":
                        case "-od":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint odVal = v switch
                                {
                                    "off" or "0" => 0,
                                    "standard" or "std" or "1" => 1,
                                    "advanced" or "adv" or "2" => 2,
                                    "ultrafast" or "ultra" or "3" => 3,
                                    "dynamic" or "auto" or "4" => 4,
                                    _ => 2
                                };
                                bool ok = SetVcpSafe(hMon, VCP_OVERDRIVE, odVal);
                                string name = odVal switch { 0 => "Off", 1 => "Standard", 2 => "Advanced", 3 => "Ultra Fast", 4 => "Dynamic Overdrive", _ => $"{odVal}" };
                                if (!jsonRequested) Console.WriteLine($"Overdrive: {name} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--dac":
                        case "--mprt":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint dacVal = 0;
                                if (v == "toggle")
                                {
                                    GetVcpSafe(hMon, VCP_DAC_MPRT, out uint cur);
                                    dacVal = (cur + 1) % 3;
                                }
                                else
                                {
                                    dacVal = v switch
                                    {
                                        "off" or "0" => 0,
                                        "dac+" or "dac" or "1" => 1,
                                        "dacpro" or "pro" or "2" => 2,
                                        _ => 0
                                    };
                                }
                                bool ok = SetVcpSafe(hMon, VCP_DAC_MPRT, dacVal);
                                string name = dacVal switch { 0 => "Off", 1 => "DAC+", 2 => "DAC Pro", _ => $"{dacVal}" };
                                if (!jsonRequested) Console.WriteLine($"Dynamic Clarity (DAC): {name} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--sync":
                        case "--adaptivesync":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint syncVal = (v == "1" || v == "on" || v == "enable") ? 1u : 0u;
                                bool ok = SetVcpSafe(hMon, VCP_ADAPTIVE_SYNC, syncVal);
                                if (!jsonRequested) Console.WriteLine($"Adaptive-Sync: {(syncVal == 1 ? "On" : "Off")} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--lag":
                        case "--lowinputlag":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint lagVal = (v == "1" || v == "on" || v == "enable") ? 1u : 0u;
                                bool ok = SetVcpSafe(hMon, VCP_LOW_INPUT_LAG, lagVal);
                                if (!jsonRequested) Console.WriteLine($"Low Input Lag: {(lagVal == 1 ? "On" : "Off")} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--dualmode":
                        case "-dm":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint dmVal = 0;
                                if (v == "toggle")
                                {
                                    GetVcpSafe(hMon, VCP_DUAL_MODE, out uint cur);
                                    dmVal = cur == 0 ? 1u : 0u;
                                }
                                else
                                {
                                    dmVal = v switch
                                    {
                                        "fhd" or "320" or "1" => 1u,
                                        "24.5" or "crop" or "2" => 2u,
                                        _ => 0u
                                    };
                                }
                                if (dmVal == 2 &&
                                    !GetVcpSafe(hMon, VCP_USB_SLEEP, out _, attempts: 1) &&
                                    !GetVcpSafe(hMon, VCP_AI_CROSSHAIR, out _, attempts: 1))
                                {
                                    if (!jsonRequested) Console.WriteLine("Dual-Mode 24.5\" Crop (0xE5=2): Blocked on this firmware (requires FW EUR-1.0.2; causes black screen on EUR-1.0.1).");
                                    break;
                                }
                                string modeName = dmVal switch { 1 => "FHD @ 320Hz", 2 => "24.5\" Crop (EUR-1.0.2, untested)", _ => "4K @ 160Hz" };
                                if (!jsonRequested) Console.WriteLine($"Switching Dual-Mode to {modeName} (monitor reinitializing ~4-5s)...");
                                bool ok = SetVcpSafe(hMon, VCP_DUAL_MODE, dmVal);
                                if (!jsonRequested) Console.WriteLine($"Dual-Mode: {modeName} {(ok ? "[OK]" : "[FAILED]")}");

                                // Only wait and re-acquire handle if more commands follow in this CLI invocation
                                if (ok && i + 1 < args.Length)
                                {
                                    DestroyPhysicalMonitors(1, new[] { physMon });
                                    hasPhysMon = false;
                                    Thread.Sleep(2500);
                                    for (int waitAttempt = 0; waitAttempt < 15; waitAttempt++)
                                    {
                                        var reFound = FindKtcMonitor(maxEnumAttempts: 1);
                                        if (reFound.HasValue)
                                        {
                                            physMon = reFound.Value.phys;
                                            hasPhysMon = true;
                                            hMon = physMon.hPhysicalMonitor;
                                            deviceName = reFound.Value.deviceName;
                                            break;
                                        }
                                        Thread.Sleep(400);
                                    }
                                }
                            }
                            break;

                        case "--localdimming":
                        case "-ld":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint ldVal = v switch
                                {
                                    "off" or "0" => 0,
                                    "auto" or "1" => 1,
                                    "low" or "4" => 4,
                                    "standard" or "std" or "2" => 2,
                                    "high" or "3" => 3,
                                    _ => 0
                                };
                                bool ok = SetVcpSafe(hMon, VCP_LOCAL_DIMMING, ldVal);
                                string name = ldVal switch { 0 => "Off", 1 => "Auto", 4 => "Low", 2 => "Standard", 3 => "High", _ => $"{ldVal}" };
                                if (!jsonRequested) Console.WriteLine($"Local Dimming: {name} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--dcr":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint dcrVal = (v == "1" || v == "on" || v == "enable") ? 1u : 0u;
                                bool ok = SetVcpSafe(hMon, VCP_DCR, dcrVal);
                                if (!jsonRequested) Console.WriteLine($"DCR: {(dcrVal == 1 ? "On" : "Off")} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--aicrosshair":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint aiVal = v switch
                                {
                                    "off" or "0" => 0,
                                    "1" or "mode1" or "on" => 1,
                                    "2" or "mode2" => 2,
                                    _ => uint.TryParse(v, out uint p) ? Math.Clamp(p, 0u, 2u) : 0u
                                };
                                if (!GetVcpSafe(hMon, VCP_AI_CROSSHAIR, out _, attempts: 1))
                                {
                                    if (!jsonRequested) Console.WriteLine("AI Crosshair (0xF8): Unsupported on this firmware (requires FW EUR-1.0.2, untested).");
                                }
                                else
                                {
                                    bool ok = SetVcpSafe(hMon, VCP_AI_CROSSHAIR, aiVal);
                                    string name = aiVal == 0 ? "Off" : $"Mode {aiVal}";
                                    if (!jsonRequested) Console.WriteLine($"AI Crosshair: {name} {(ok ? "[OK]" : "[FAILED]")}");
                                }
                            }
                            break;

                        case "--reset-rgb":
                            {
                                bool ok = ResetUserRgbWithFallback(hMon);
                                if (!jsonRequested) Console.WriteLine($"Reset User RGB (50): {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--reset-hue":
                            {
                                bool ok = ResetHueWithFallback(hMon);
                                if (!jsonRequested) Console.WriteLine($"Reset 6-Axis Hue (50): {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--reset-sat":
                            {
                                bool ok = ResetSatWithFallback(hMon);
                                if (!jsonRequested) Console.WriteLine($"Reset 6-Axis Saturation (50): {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--reset-color-all":
                            {
                                bool okRgb = ResetUserRgbWithFallback(hMon);
                                bool okHue = ResetHueWithFallback(hMon);
                                bool okSat = ResetSatWithFallback(hMon);
                                bool okAll = okRgb && okHue && okSat;
                                if (!jsonRequested) Console.WriteLine($"Reset All Color Calibration (RGB/Hue/Sat -> 50): {(okAll ? "[OK]" : "[PARTIAL/FAILED]")}");
                            }
                            break;

                        case "--dsc":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint dscVal = (v == "1" || v == "on" || v == "enable") ? 1u : 0u;
                                bool ok = SetVcpSafe(hMon, VCP_DSC, dscVal);
                                if (!jsonRequested) Console.WriteLine($"DSC: {(dscVal == 1 ? "On" : "Off")} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--hdr":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint hdrVal = v switch
                                {
                                    "off" or "0" => 0,
                                    "on" or "display" or "displayhdr" or "1" => 1,
                                    "game" or "hdrgame" or "2" => 2,
                                    "cinema" or "movie" or "hdrcinema" or "3" => 3,
                                    "600" or "hdr600" or "4" => 4,
                                    _ => uint.TryParse(v, out uint p) ? p : 0
                                };
                                bool ok = SetVcpSafe(hMon, VCP_HDR, hdrVal);
                                string name = hdrVal switch { 0 => "Off", 1 => "Display HDR", 2 => "HDR Game", 3 => "HDR Cinema", 4 => "HDR 600", _ => $"{hdrVal}" };
                                if (!jsonRequested) Console.WriteLine($"HDR: {name} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--kvm":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint kvmVal = v switch
                                {
                                    "off" or "0" => 0,
                                    "auto" or "1" => 1,
                                    "usbup" or "usbb" or "b" or "2" => 2,
                                    "typec" or "usbc" or "c" or "3" => 3,
                                    _ => 1
                                };
                                bool ok = SetVcpSafe(hMon, VCP_KVM, kvmVal);
                                string name = kvmVal switch { 0 => "Off", 1 => "Auto", 2 => "USB UP", 3 => "Type-C USB 2.0", _ => $"{kvmVal}" };
                                if (!jsonRequested) Console.WriteLine($"KVM: {name} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--rgb":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint rgbVal = v switch
                                {
                                    "off" or "0" => 0,
                                    "breathing" or "breath" or "on" or "1" => 1,
                                    "red" or "2" => 2,
                                    "green" or "3" => 3,
                                    "blue" or "4" => 4,
                                    "yellow" or "5" => 5,
                                    "magenta" or "6" => 6,
                                    "cyan" or "7" => 7,
                                    "white" or "8" => 8,
                                    "mode9" or "9" => 9,
                                    _ => uint.TryParse(v, out uint p) ? p : 0
                                };
                                bool ok = SetVcpSafe(hMon, VCP_RGB_LIGHT, rgbVal);
                                string name = rgbVal switch { 0 => "Off", 1 => "Breathing", 2 => "Red", 3 => "Green", 4 => "Blue", 5 => "Yellow", 6 => "Magenta", 7 => "Cyan", 8 => "White", 9 => "Mode 9 (EUR-1.0.2, untested)", _ => $"{rgbVal}" };
                                if (!jsonRequested) Console.WriteLine($"RGB Light: {name} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--usbsleep":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint sleepVal = v switch
                                {
                                    "off" or "0" => 0,
                                    "1" or "on" or "mode1" => 1,
                                    "2" or "mode2" => 2,
                                    _ => uint.TryParse(v, out uint p) ? Math.Clamp(p, 0u, 2u) : 0u
                                };
                                if (!GetVcpSafe(hMon, VCP_USB_SLEEP, out _, attempts: 1))
                                {
                                    if (!jsonRequested) Console.WriteLine("USB Sleep Power (0xF0): Unsupported on this firmware (requires FW EUR-1.0.2, untested).");
                                }
                                else
                                {
                                    bool ok = SetVcpSafe(hMon, VCP_USB_SLEEP, sleepVal);
                                    string name = sleepVal == 0 ? "Off" : $"Mode {sleepVal}";
                                    if (!jsonRequested) Console.WriteLine($"USB Sleep Power: {name} {(ok ? "[OK]" : "[FAILED]")}");
                                }
                            }
                            break;

                        case "--input":
                            if (i + 1 < args.Length) i++;
                            if (!jsonRequested) Console.WriteLine("Input switching via DDC/CI is disabled (known M27P6S firmware bug in VCP 0x60 SET; use physical OSD).");
                            Environment.ExitCode = 1;
                            break;

                        case "--led":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint ledVal = (v == "1" || v == "on" || v == "enable") ? 1u : 0u;
                                bool ok = SetVcpSafe(hMon, VCP_LED_INDICATOR, ledVal);
                                if (!jsonRequested) Console.WriteLine($"LED Indicator: {(ledVal == 1 ? "On" : "Off")} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--volume":
                            if (i + 1 < args.Length && uint.TryParse(args[++i], out uint volVal))
                            {
                                volVal = Math.Clamp(volVal, 0, 100);
                                bool ok = SetVcpSafe(hMon, VCP_VOLUME, volVal);
                                if (!jsonRequested) Console.WriteLine($"Volume: {volVal}% {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--mute":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint muteVal = 0;
                                if (v == "toggle")
                                {
                                    GetVcpSafe(hMon, VCP_AUDIO_MUTE, out uint cur);
                                    muteVal = cur == 0 ? 1u : 0u;
                                }
                                else
                                {
                                    muteVal = (v == "1" || v == "on" || v == "mute") ? 1u : 0u;
                                }
                                bool ok = SetVcpSafe(hMon, VCP_AUDIO_MUTE, muteVal);
                                if (!jsonRequested) Console.WriteLine($"Audio Mute: {(muteVal == 1 ? "Muted" : "Unmuted")} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--assist":
                        case "--crosshair":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint crossVal = v switch
                                {
                                    "off" or "0" => 0,
                                    _ => uint.TryParse(v, out uint p) ? Math.Clamp(p, 0, 10) : 0
                                };
                                bool ok = SetVcpSafe(hMon, VCP_CROSSHAIR, crossVal);
                                if (!jsonRequested) Console.WriteLine($"Crosshair: {(crossVal == 0 ? "Off" : $"{crossVal}")} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--timer":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint tVal = v switch
                                {
                                    "off" or "0" => 0,
                                    "15" or "15:00" or "1" => 1,
                                    "30" or "30:00" or "2" => 2,
                                    "45" or "45:00" or "3" => 3,
                                    "60" or "60:00" or "4" => 4,
                                    "90" or "90:00" or "5" => 5,
                                    "00:00" or "stopwatch" or "countup" or "6" => 6,
                                    _ => uint.TryParse(v, out uint p) ? Math.Clamp(p, 0, 6) : 0
                                };
                                bool ok = SetVcpSafe(hMon, VCP_TIMER, tVal);
                                string name = tVal switch { 0 => "Off", 1 => "15:00", 2 => "30:00", 3 => "45:00", 4 => "60:00", 5 => "90:00", 6 => "00:00", _ => $"{tVal}" };
                                if (!jsonRequested) Console.WriteLine($"Timer: {name} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--fps":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint fpsVal = (v == "on" || v == "1" || v == "true") ? 1u : 0u;
                                bool ok = SetVcpSafe(hMon, VCP_FPS_DISPLAY, fpsVal);
                                if (!jsonRequested) Console.WriteLine($"FPS Counter: {(fpsVal == 1 ? "On" : "Off")} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--preset":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint pVal = v switch
                                {
                                    "standard" or "std" or "1" => 1,
                                    "movie" or "cinema" or "2" => 2,
                                    "reader" or "text" or "3" => 3,
                                    "rts" or "4" => 4,
                                    "fps" or "fps1" or "5" => 5,
                                    "fps2" or "6" => 6,
                                    "player1" or "p1" or "7" => 7,
                                    "player2" or "p2" or "8" => 8,
                                    "player3" or "p3" or "9" => 9,
                                    _ => uint.TryParse(v, out uint parsed) ? parsed : 1
                                };
                                bool ok = SetVcpSafe(hMon, VCP_PRESET, pVal);
                                string name = pVal switch
                                {
                                    1 => "Standard",
                                    2 => "Movie",
                                    3 => "Reader",
                                    4 => "RTS",
                                    5 => "FPS 1",
                                    6 => "FPS 2",
                                    7 => "Player 1",
                                    8 => "Player 2",
                                    9 => "Player 3",
                                    _ => $"{pVal}"
                                };
                                if (!jsonRequested) Console.WriteLine($"Preset: {name} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--aspect":
                            if (i + 1 < args.Length && uint.TryParse(args[++i], out uint aspVal))
                            {
                                bool ok = SetVcpSafe(hMon, VCP_ASPECT_RATIO, aspVal);
                                if (!jsonRequested) Console.WriteLine($"Aspect Ratio: {aspVal} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--prof":
                        case "--colorspace":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint profVal = v switch
                                {
                                    "native" or "0" => 0,
                                    "srgb" or "1" => 1,
                                    "dcip3" or "p3" or "dci-p3" or "2" => 2,
                                    "adobergb" or "adobe" or "3" => 3,
                                    "bt2020" or "bt.2020" or "2020" or "4" => 4,
                                    _ => uint.TryParse(v, out uint parsed) ? parsed : 0
                                };
                                bool ok = SetVcpSafe(hMon, VCP_PROFESSIONAL_MODE, profVal);
                                string name = profVal switch
                                {
                                    0 => "Native",
                                    1 => "sRGB",
                                    2 => "DCI-P3",
                                    3 => "Adobe RGB",
                                    4 => "BT.2020",
                                    _ => $"{profVal}"
                                };
                                if (!jsonRequested) Console.WriteLine($"Professional Mode: {name} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--colortemp":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint ctVal = v switch
                                {
                                    "preset" or "5" or "0" => 5,
                                    "normal" or "1" => 1,
                                    "warm" or "2" => 2,
                                    "cool" or "cold" or "3" => 3,
                                    "user" or "4" => 4,
                                    _ => uint.TryParse(v, out uint parsed) ? parsed : 1
                                };
                                bool ok = SetVcpSafe(hMon, VCP_COLOR_TEMP, ctVal);
                                string name = ctVal switch { 0 or 5 => "Preset", 1 => "Normal", 2 => "Warm", 3 => "Cool", 4 => "User", _ => $"{ctVal}" };
                                if (!jsonRequested) Console.WriteLine($"Color Temperature: {name} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--userred":
                            if (i + 1 < args.Length && uint.TryParse(args[++i], out uint urVal))
                            {
                                urVal = Math.Clamp(urVal, 0, 100);
                                bool ok = SetVcpSafe(hMon, VCP_COLOR_TEMP_RED, urVal);
                                if (!jsonRequested) Console.WriteLine($"User Red: {urVal} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--usergreen":
                            if (i + 1 < args.Length && uint.TryParse(args[++i], out uint ugVal))
                            {
                                ugVal = Math.Clamp(ugVal, 0, 100);
                                bool ok = SetVcpSafe(hMon, VCP_COLOR_TEMP_GREEN, ugVal);
                                if (!jsonRequested) Console.WriteLine($"User Green: {ugVal} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--userblue":
                            if (i + 1 < args.Length && uint.TryParse(args[++i], out uint ubVal))
                            {
                                ubVal = Math.Clamp(ubVal, 0, 100);
                                bool ok = SetVcpSafe(hMon, VCP_COLOR_TEMP_BLUE, ubVal);
                                if (!jsonRequested) Console.WriteLine($"User Blue: {ubVal} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--gamma":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint gVal = v switch
                                {
                                    "off" or "0" => 0,
                                    "1.8" or "1" => 1,
                                    "2.0" or "2" => 2,
                                    "2.2" or "3" => 3,
                                    "2.4" or "4" => 4,
                                    _ => uint.TryParse(v, out uint parsed) ? parsed : 3
                                };
                                bool ok = SetVcpSafe(hMon, VCP_GAMMA, gVal);
                                string name = gVal switch { 0 => "Off", 1 => "1.8", 2 => "2.0", 3 => "2.2", 4 => "2.4", _ => $"{gVal}" };
                                if (!jsonRequested) Console.WriteLine($"Gamma: {name} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--hue":
                            if (i + 2 < args.Length)
                            {
                                string channel = args[++i].ToLowerInvariant();
                                if (uint.TryParse(args[++i], out uint hVal))
                                {
                                    hVal = Math.Clamp(hVal, 0, 100);
                                    byte? vcpCode = channel switch
                                    {
                                        "red" or "r" => VCP_HUE_RED,
                                        "green" or "g" => VCP_HUE_GREEN,
                                        "blue" or "b" => VCP_HUE_BLUE,
                                        "cyan" or "c" => VCP_HUE_CYAN,
                                        "magenta" or "m" => VCP_HUE_MAGENTA,
                                        "yellow" or "y" => VCP_HUE_YELLOW,
                                        _ => null
                                    };
                                    if (vcpCode.HasValue)
                                    {
                                        bool ok = SetVcpSafe(hMon, vcpCode.Value, hVal);
                                        if (!jsonRequested) Console.WriteLine($"Hue ({channel}): {hVal} {(ok ? "[OK]" : "[FAILED]")}");
                                    }
                                }
                            }
                            break;

                        case "--sat":
                        case "--saturation":
                            if (i + 2 < args.Length)
                            {
                                string channel = args[++i].ToLowerInvariant();
                                if (uint.TryParse(args[++i], out uint sVal))
                                {
                                    sVal = Math.Clamp(sVal, 0, 100);
                                    byte? vcpCode = channel switch
                                    {
                                        "red" or "r" => VCP_SAT_RED,
                                        "green" or "g" => VCP_SAT_GREEN,
                                        "blue" or "b" => VCP_SAT_BLUE,
                                        "cyan" or "c" => VCP_SAT_CYAN,
                                        "magenta" or "m" => VCP_SAT_MAGENTA,
                                        "yellow" or "y" => VCP_SAT_YELLOW,
                                        _ => null
                                    };
                                    if (vcpCode.HasValue)
                                    {
                                        bool ok = SetVcpSafe(hMon, vcpCode.Value, sVal);
                                        if (!jsonRequested) Console.WriteLine($"Saturation ({channel}): {sVal} {(ok ? "[OK]" : "[FAILED]")}");
                                    }
                                }
                            }
                            break;

                        case "--colorrange":
                            if (i + 1 < args.Length)
                            {
                                string v = args[++i].ToLowerInvariant();
                                uint crVal = v switch
                                {
                                    "auto" or "0" => 0,
                                    "full" or "1" => 1,
                                    "limited" or "limit" or "2" => 2,
                                    _ => uint.TryParse(v, out uint parsed) ? parsed : 0
                                };
                                bool ok = SetVcpSafe(hMon, VCP_COLOR_RANGE, crVal);
                                string name = crVal switch { 0 => "Auto", 1 => "Full Range", 2 => "Limited Range", _ => $"{crVal}" };
                                if (!jsonRequested) Console.WriteLine($"Color Range: {name} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;

                        case "--lowblue":
                            if (i + 1 < args.Length && uint.TryParse(args[++i], out uint lbVal))
                            {
                                lbVal = Math.Clamp(lbVal, 0, 100);
                                bool ok = SetVcpSafe(hMon, VCP_LOW_BLUE_LIGHT, lbVal);
                                if (!jsonRequested) Console.WriteLine($"Low Blue Light: {lbVal} {(ok ? "[OK]" : "[FAILED]")}");
                            }
                            break;
                    }
                }
            }
                finally
                {
                    if (hasPhysMon)
                    {
                        DestroyPhysicalMonitors(1, new[] { physMon });
                    }
                }
            }
            finally
            {
                if (mutexOwned)
                {
                    try { i2cMutex.ReleaseMutex(); } catch { }
                }
            }
        }

        private static bool IsWindowsHdrEnabled(string? targetDeviceName)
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
                        srcName.header.type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_HEADER_NAME;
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
                        bool enabled = (colorInfo.value & 0x2) != 0;
                        if (enabled) return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static (int width, int height, int freq) GetDisplayMode(string? deviceName)
        {
            var dm = new DEVMODE();
            dm.dmSize = (short)Marshal.SizeOf(dm);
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

        private static void PrintStatusJson(IntPtr hMon, string name, string? deviceName)
        {
            var mode = GetDisplayMode(deviceName);
            bool winHdr = IsWindowsHdrEnabled(deviceName);

            // 1. Display
            uint br = 30, contrast = 50, beq = 50, sharp = 5, preset = 1, aspect = 0, prof = 0;
            if (GetVcpSafe(hMon, VCP_BRIGHTNESS, out uint brVal) && brVal > 0) br = brVal;
            if (GetVcpSafe(hMon, VCP_CONTRAST, out uint cVal) && cVal > 0) contrast = cVal;
            if (GetVcpSafe(hMon, VCP_BLACK_EQUALIZE, out uint beqVal)) beq = beqVal;
            if (GetVcpSafe(hMon, VCP_SHARPNESS, out uint sharpVal)) sharp = sharpVal;
            if (GetVcpSafe(hMon, VCP_PRESET, out uint pVal)) preset = pVal;
            if (GetVcpSafe(hMon, VCP_ASPECT_RATIO, out uint aVal)) aspect = aVal;
            if (GetVcpSafe(hMon, VCP_PROFESSIONAL_MODE, out uint prVal)) prof = prVal;

            // 2. Color (Defaults: Normal=1, Gamma 2.2=3, LowBlue=0, ColorRange=Auto=0)
            uint colTemp = 1, gamma = 3, lowBlue = 0, colRange = 0;
            if (GetVcpSafe(hMon, VCP_COLOR_TEMP, out uint ctVal)) colTemp = ctVal;
            if (GetVcpSafe(hMon, VCP_GAMMA, out uint gVal)) gamma = gVal;
            if (GetVcpSafe(hMon, VCP_LOW_BLUE_LIGHT, out uint lbVal)) lowBlue = lbVal;
            if (GetVcpSafe(hMon, VCP_COLOR_RANGE, out uint crVal)) colRange = crVal;

            uint userRed = 50, userGreen = 50, userBlue = 50;
            if (GetVcpSafe(hMon, VCP_COLOR_TEMP_RED, out uint ur)) userRed = ur;
            if (GetVcpSafe(hMon, VCP_COLOR_TEMP_GREEN, out uint ug)) userGreen = ug;
            if (GetVcpSafe(hMon, VCP_COLOR_TEMP_BLUE, out uint ub)) userBlue = ub;

            // 6-Axis Hue
            uint hueR = 50, hueG = 50, hueB = 50, hueC = 50, hueM = 50, hueY = 50;
            if (GetVcpSafe(hMon, VCP_HUE_RED, out uint hr)) hueR = hr;
            if (GetVcpSafe(hMon, VCP_HUE_GREEN, out uint hg)) hueG = hg;
            if (GetVcpSafe(hMon, VCP_HUE_BLUE, out uint hb)) hueB = hb;
            if (GetVcpSafe(hMon, VCP_HUE_CYAN, out uint hc)) hueC = hc;
            if (GetVcpSafe(hMon, VCP_HUE_MAGENTA, out uint hm)) hueM = hm;
            if (GetVcpSafe(hMon, VCP_HUE_YELLOW, out uint hy)) hueY = hy;

            // 6-Axis Saturation
            uint satR = 50, satG = 50, satB = 50, satC = 50, satM = 50, satY = 50;
            if (GetVcpSafe(hMon, VCP_SAT_RED, out uint sr)) satR = sr;
            if (GetVcpSafe(hMon, VCP_SAT_GREEN, out uint sg)) satG = sg;
            if (GetVcpSafe(hMon, VCP_SAT_BLUE, out uint sb)) satB = sb;
            if (GetVcpSafe(hMon, VCP_SAT_CYAN, out uint sc)) satC = sc;
            if (GetVcpSafe(hMon, VCP_SAT_MAGENTA, out uint sm)) satM = sm;
            if (GetVcpSafe(hMon, VCP_SAT_YELLOW, out uint sy)) satY = sy;

            // 3. Gaming Setup
            uint sync = 0, od = 0, timer = 0, crosshair = 0, fps = 0, lag = 0, dac = 0;
            uint? aiCrosshair = null;
            if (GetVcpSafe(hMon, VCP_ADAPTIVE_SYNC, out uint syncVal)) sync = syncVal;
            if (GetVcpSafe(hMon, VCP_OVERDRIVE, out uint odVal)) od = odVal;
            if (GetVcpSafe(hMon, VCP_TIMER, out uint timerVal)) timer = timerVal;
            if (GetVcpSafe(hMon, VCP_CROSSHAIR, out uint crossVal)) crosshair = crossVal;
            if (GetVcpSafe(hMon, VCP_AI_CROSSHAIR, out uint aiCrossVal, attempts: 1)) aiCrosshair = aiCrossVal;
            if (GetVcpSafe(hMon, VCP_FPS_DISPLAY, out uint fpsVal)) fps = fpsVal;
            if (GetVcpSafe(hMon, VCP_LOW_INPUT_LAG, out uint lagVal)) lag = lagVal;
            if (GetVcpSafe(hMon, VCP_DAC_MPRT, out uint dacVal)) dac = dacVal;

            // 4. Advanced Settings
            GetVcpSafe(hMon, VCP_HDR, out uint hdr);
            GetVcpSafe(hMon, VCP_RGB_LIGHT, out uint rgb);
            GetVcpSafe(hMon, VCP_LOCAL_DIMMING, out uint ld);
            GetVcpSafe(hMon, VCP_KVM, out uint kvm);
            GetVcpSafe(hMon, VCP_DCR, out uint dcr);
            uint? usbSleep = GetVcpSafe(hMon, VCP_USB_SLEEP, out uint sleepVal, attempts: 1) ? sleepVal : null;
            GetVcpSafe(hMon, VCP_DUAL_MODE, out uint dm);
            GetVcpSafe(hMon, VCP_DSC, out uint dsc);

            // 5. Input & 6. System
            GetVcpSafe(hMon, VCP_INPUT_SOURCE, out uint inp);
            GetVcpSafe(hMon, VCP_LED_INDICATOR, out uint led);
            GetVcpSafe(hMon, VCP_VOLUME, out uint vol);
            GetVcpSafe(hMon, VCP_AUDIO_MUTE, out uint mute);

            var dict = new Dictionary<string, object?>
            {
                ["connected"] = true,
                ["monitorName"] = name,
                ["width"] = mode.width,
                ["height"] = mode.height,
                ["refreshRate"] = mode.freq,
                ["displayModeStr"] = $"{mode.width}x{mode.height} @ {mode.freq}Hz",
                ["windowsHdr"] = winHdr,

                // Display
                ["brightness"] = br,
                ["contrast"] = contrast,
                ["blackEq"] = beq,
                ["sharpness"] = sharp,
                ["preset"] = preset,
                ["aspectRatio"] = aspect,
                ["profMode"] = prof,

                // Color
                ["colorTemp"] = colTemp,
                ["userRed"] = userRed,
                ["userGreen"] = userGreen,
                ["userBlue"] = userBlue,
                ["gamma"] = gamma,
                ["lowBlue"] = lowBlue,
                ["colorRange"] = colRange,

                // 6-Axis Hue
                ["hueRed"] = hueR,
                ["hueGreen"] = hueG,
                ["hueBlue"] = hueB,
                ["hueCyan"] = hueC,
                ["hueMagenta"] = hueM,
                ["hueYellow"] = hueY,

                // 6-Axis Saturation
                ["satRed"] = satR,
                ["satGreen"] = satG,
                ["satBlue"] = satB,
                ["satCyan"] = satC,
                ["satMagenta"] = satM,
                ["satYellow"] = satY,

                // Gaming
                ["adaptiveSync"] = sync,
                ["overdrive"] = od,
                ["timer"] = timer,
                ["crosshair"] = crosshair,
                ["aiCrosshair"] = aiCrosshair,
                ["fpsCounter"] = fps,
                ["gameAssist"] = crosshair,
                ["lowInputLag"] = lag,
                ["dac"] = dac,

                // Advanced
                ["hdr"] = hdr,
                ["rgbLight"] = rgb,
                ["localDimming"] = ld,
                ["kvm"] = kvm,
                ["dcr"] = dcr,
                ["usbSleep"] = usbSleep,
                ["dualMode"] = dm,
                ["dsc"] = dsc,

                // Input & System
                ["inputSource"] = inp,
                ["ledIndicator"] = led,
                ["volume"] = vol,
                ["mute"] = mute
            };

            Console.WriteLine(JsonSerializer.Serialize(dict));
        }

        private static void PrintStatusText(IntPtr hMon, string name, string? deviceName)
        {
            var mode = GetDisplayMode(deviceName);
            Console.WriteLine($"\n[Monitor: {name}]");
            Console.WriteLine($"  Live Display Mode   : {mode.width}x{mode.height} @ {mode.freq}Hz");

            // Gaming Setup
            Console.WriteLine("\n--- Gaming Setup ---");
            if (GetVcpSafe(hMon, VCP_OVERDRIVE, out uint od))
            {
                string odStr = od switch { 0 => "Off", 1 => "Standard", 2 => "Advanced", 3 => "Ultra Fast", 4 => "Dynamic Overdrive", _ => $"{od}" };
                Console.WriteLine($"  Overdrive           (0xE0): {od} ({odStr})");
            }
            if (GetVcpSafe(hMon, VCP_DAC_MPRT, out uint dac))
            {
                string dacStr = dac switch { 0 => "Off", 1 => "DAC+", 2 => "DAC Pro", _ => $"{dac}" };
                Console.WriteLine($"  Dynamic Clarity     (0xE1): {dac} ({dacStr})");
            }
            if (GetVcpSafe(hMon, VCP_ADAPTIVE_SYNC, out uint sync))
            {
                Console.WriteLine($"  Adaptive-Sync       (0xCF): {sync} ({(sync == 1 ? "On" : "Off")})");
            }
            if (GetVcpSafe(hMon, VCP_TIMER, out uint timer))
            {
                string tStr = timer switch { 0 => "Off", 1 => "15:00", 2 => "30:00", 3 => "45:00", 4 => "60:00", 5 => "90:00", 6 => "00:00", _ => $"{timer}" };
                Console.WriteLine($"  Game Timer          (0xAF): {timer} ({tStr})");
            }
            if (GetVcpSafe(hMon, VCP_CROSSHAIR, out uint cross))
            {
                Console.WriteLine($"  Crosshair           (0xD8): {cross} ({(cross == 0 ? "Off" : $"Reticle {cross}")})");
            }
            if (GetVcpSafe(hMon, VCP_AI_CROSSHAIR, out uint aiCross, attempts: 1))
            {
                Console.WriteLine($"  AI Crosshair        (0xF8): {aiCross} ({(aiCross == 0 ? "Off" : $"Mode {aiCross}")})");
            }
            else
            {
                Console.WriteLine("  AI Crosshair        (0xF8): Unsupported (requires FW EUR-1.0.2, untested)");
            }
            if (GetVcpSafe(hMon, VCP_FPS_DISPLAY, out uint fps))
            {
                Console.WriteLine($"  FPS Counter         (0xE4): {fps} ({(fps == 1 ? "On" : "Off")})");
            }
            if (GetVcpSafe(hMon, VCP_LOW_INPUT_LAG, out uint lag))
            {
                Console.WriteLine($"  Low Input Lag       (0xE2): {lag} ({(lag == 1 ? "On" : "Off")})");
            }

            // Advanced Settings
            Console.WriteLine("\n--- Advanced Settings ---");
            if (GetVcpSafe(hMon, VCP_DUAL_MODE, out uint dm))
            {
                string dmStr = dm switch { 0 => "4K @ 160Hz", 1 => "FHD @ 320Hz", 2 => "24.5\" Crop (EUR-1.0.2, untested)", _ => $"{dm}" };
                Console.WriteLine($"  Dual-Mode           (0xE5): {dm} ({dmStr})");
            }
            if (GetVcpSafe(hMon, VCP_LOCAL_DIMMING, out uint ld))
            {
                string ldStr = ld switch { 0 => "Off", 1 => "Auto", 4 => "Low", 2 => "Standard", 3 => "High", _ => $"{ld}" };
                Console.WriteLine($"  Local Dimming       (0xF4): {ld} ({ldStr})");
            }
            if (GetVcpSafe(hMon, VCP_DSC, out uint dsc))
            {
                Console.WriteLine($"  DSC Compression     (0xDA): {dsc} ({(dsc == 1 ? "On" : "Off")})");
            }
            if (GetVcpSafe(hMon, VCP_HDR, out uint hdr))
            {
                string hdrStr = hdr switch { 0 => "Off", 1 => "Display HDR", 2 => "HDR Game", 3 => "HDR Cinema", 4 => "HDR 600", _ => $"{hdr}" };
                Console.WriteLine($"  HDR                 (0xE9): {hdr} ({hdrStr})");
            }
            if (GetVcpSafe(hMon, VCP_KVM, out uint kvm))
            {
                string kvmStr = kvm switch { 0 => "Off", 1 => "Auto", 2 => "USB UP", 3 => "Type-C USB 2.0", _ => $"{kvm}" };
                Console.WriteLine($"  KVM                 (0xD9): {kvm} ({kvmStr})");
            }
            if (GetVcpSafe(hMon, VCP_RGB_LIGHT, out uint rgb))
            {
                string rgbStr = rgb switch { 0 => "Off", 1 => "Breathing", 2 => "Red", 3 => "Green", 4 => "Blue", 5 => "Yellow", 6 => "Magenta", 7 => "Cyan", 8 => "White", 9 => "Rainbow (EUR-1.0.2, untested)", _ => $"{rgb}" };
                Console.WriteLine($"  RGB Light           (0xD1): {rgb} ({rgbStr})");
            }
            if (GetVcpSafe(hMon, VCP_DCR, out uint dcr))
            {
                Console.WriteLine($"  DCR                 (0xF3): {dcr} ({(dcr == 1 ? "On" : "Off")})");
            }
            if (GetVcpSafe(hMon, VCP_USB_SLEEP, out uint sleep, attempts: 1))
            {
                Console.WriteLine($"  USB Sleep Power     (0xF0): {sleep} ({(sleep == 0 ? "Off" : $"Mode {sleep}")})");
            }
            else
            {
                Console.WriteLine("  USB Sleep Power     (0xF0): Unsupported (requires FW EUR-1.0.2, untested)");
            }

            // Display & System
            Console.WriteLine("\n--- Display & System ---");
            if (GetVcpSafe(hMon, VCP_BRIGHTNESS, out uint br))
                Console.WriteLine($"  Brightness          (0x10): {br}%");
            if (GetVcpSafe(hMon, VCP_CONTRAST, out uint contrast))
                Console.WriteLine($"  Contrast            (0x12): {contrast}%");
            if (GetVcpSafe(hMon, VCP_BLACK_EQUALIZE, out uint beq))
                Console.WriteLine($"  Black Equalize      (0x2E): {beq}");
            if (GetVcpSafe(hMon, VCP_SHARPNESS, out uint sharp))
                Console.WriteLine($"  Sharpness           (0x87): {sharp * 10}%");

            // Color Settings
            Console.WriteLine("\n--- Color ---");
            if (GetVcpSafe(hMon, VCP_COLOR_TEMP, out uint colTemp))
            {
                string ctStr = colTemp switch { 0 or 5 => "Preset", 1 => "Normal", 2 => "Warm", 3 => "Cool", 4 => "User", _ => $"{colTemp}" };
                Console.WriteLine($"  Color Temperature   (0x14): {colTemp} ({ctStr})");
            }
            if (GetVcpSafe(hMon, VCP_COLOR_TEMP_RED, out uint ur))
                Console.WriteLine($"  User Red            (0x16): {ur}");
            if (GetVcpSafe(hMon, VCP_COLOR_TEMP_GREEN, out uint ug))
                Console.WriteLine($"  User Green          (0x18): {ug}");
            if (GetVcpSafe(hMon, VCP_COLOR_TEMP_BLUE, out uint ub))
                Console.WriteLine($"  User Blue           (0x1A): {ub}");
            if (GetVcpSafe(hMon, VCP_GAMMA, out uint gamma))
            {
                string gStr = gamma switch { 0 => "Off", 1 => "1.8", 2 => "2.0", 3 => "2.2", 4 => "2.4", _ => $"{gamma}" };
                Console.WriteLine($"  Gamma               (0x72): {gamma} ({gStr})");
            }
            if (GetVcpSafe(hMon, VCP_LOW_BLUE_LIGHT, out uint lowBlue))
                Console.WriteLine($"  Low Blue Light      (0xFB): {lowBlue}%");
            if (GetVcpSafe(hMon, VCP_COLOR_RANGE, out uint cr))
            {
                string crStr = cr switch { 0 => "Auto", 1 => "Full Range", 2 => "Limited Range", _ => $"{cr}" };
                Console.WriteLine($"  Color Range         (0xF2): {cr} ({crStr})");
            }

            if (GetVcpSafe(hMon, VCP_INPUT_SOURCE, out uint inp))
            {
                string inpStr = inp switch { 15 => "DisplayPort", 16 => "USB-C", 17 => "HDMI 1", 18 => "HDMI 2", _ => $"{inp}" };
                Console.WriteLine($"\n--- Input & System ---\n  Input Source        (0x60): {inp} ({inpStr}, read-only)");
            }
            if (GetVcpSafe(hMon, VCP_LED_INDICATOR, out uint led))
                Console.WriteLine($"  LED Indicator       (0xEA): {led} ({(led == 1 ? "On" : "Off")})");
            if (GetVcpSafe(hMon, VCP_VOLUME, out uint vol))
                Console.WriteLine($"  Audio Volume        (0x63): {vol}%");
            if (GetVcpSafe(hMon, VCP_AUDIO_MUTE, out uint mute))
                Console.WriteLine($"  Audio Mute          (0x8D): {mute} ({(mute == 1 ? "Muted" : "Unmuted")})");

            Console.WriteLine();
        }

        private static void PrintHelp()
        {
            Console.WriteLine("==================================================");
            Console.WriteLine(" KTC M27P6S Monitor Control CLI (ktc.exe)");
            Console.WriteLine("==================================================");
            Console.WriteLine("Usage: ktc.exe [options]\n");
            Console.WriteLine("Gaming Setup:");
            Console.WriteLine("  -od, --overdrive <mode>      Set Overdrive: off|0, std|1, adv|2, ultra|3, dynamic|4");
            Console.WriteLine("  --dac, --mprt <mode>         Set Dynamic Clarity: off|0, dac+|1, dacpro|2, toggle");
            Console.WriteLine("  --sync, --adaptivesync <val> Set Adaptive-Sync: on|1, off|0");
            Console.WriteLine("  --timer <mode>               Set Game Timer: off|0, 15|1, 30|2, 45|3, 60|4, 90|5, 00:00|6");
            Console.WriteLine("  --crosshair <mode>           Set Crosshair: off|0, 1..10");
            Console.WriteLine("  --assist <mode>              Legacy alias for --crosshair (deprecated)");
            Console.WriteLine("  --aicrosshair <mode>         Set AI Crosshair (EUR-1.0.2, untested): off|0, 1, 2");
            Console.WriteLine("  --fps <val>                  Set FPS Counter: on|1, off|0");
            Console.WriteLine("  --lag, --lowinputlag <val>   Set Low Input Lag: on|1, off|0");
            Console.WriteLine("\nAdvanced Settings:");
            Console.WriteLine("  -dm, --dualmode <mode>       Set Dual-Mode: 4k|0, fhd|1, 24.5|2 (EUR-1.0.2, untested), toggle");
            Console.WriteLine("  --fhd-integer <mode>         Crisp 2x2 Integer Scaling in FHD 320Hz (NVAPI/ADL2/IGCL): status|on|off");
            Console.WriteLine("  -ld, --localdimming <mode>   Set Local Dimming: off|0, auto|1, low|4, std|2, high|3");
            Console.WriteLine("  --dsc <val>                  Set DSC: on|1, off|0");
            Console.WriteLine("  --hdr <val>                  Set HDR: off|0, display|1, game|2, cinema|3, 600|4");
            Console.WriteLine("  --kvm <mode>                 Set KVM: off|0, auto|1, usbup|2, typec|3");
            Console.WriteLine("  --rgb <val>                  Set RGB Light: off|0, breathing|1, red|2..white|8, mode9|9 (EUR-1.0.2, untested)");
            Console.WriteLine("  --dcr <val>                  Set DCR (Dynamic Contrast): on|1, off|0");
            Console.WriteLine("  --usbsleep <val>             Set USB Sleep Power (EUR-1.0.2, untested): off|0, 1, 2");
            Console.WriteLine("\nColor Settings:");
            Console.WriteLine("  --colortemp <mode>           Set Color Temp: preset|5, normal|1, warm|2, cool|3, user|4");
            Console.WriteLine("  --userred <0-100>            Set User Color Temp Red channel (0-100)");
            Console.WriteLine("  --usergreen <0-100>          Set User Color Temp Green channel (0-100)");
            Console.WriteLine("  --userblue <0-100>           Set User Color Temp Blue channel (0-100)");
            Console.WriteLine("  --gamma <mode>               Set Gamma: off|0, 1.8|1, 2.0|2, 2.2|3, 2.4|4");
            Console.WriteLine("  --hue <channel> <0-100>      Set 6-Axis Hue (red, green, blue, cyan, magenta, yellow)");
            Console.WriteLine("  --sat <channel> <0-100>      Set 6-Axis Saturation (red, green, blue, cyan, magenta, yellow)");
            Console.WriteLine("  --reset-rgb                  Reset User RGB channels to 50 (1-shot 0x0A + fallback)");
            Console.WriteLine("  --reset-hue                  Reset 6-Axis Hue channels to 50 (1-shot 0xEC + fallback)");
            Console.WriteLine("  --reset-sat                  Reset 6-Axis Saturation channels to 50 (1-shot 0xCE + fallback)");
            Console.WriteLine("  --reset-color-all            Reset User RGB, 6-Axis Hue, and 6-Axis Saturation to 50");
            Console.WriteLine("  --lowblue <0-100>            Set Low Blue Light percentage (0, 25, 50, 75, 100)");
            Console.WriteLine("  --colorrange <mode>          Set Color Range: auto|0, full|1, limited|2");
            Console.WriteLine("\nDisplay & System:");
            Console.WriteLine("  -b, --brightness <0-100>     Set brightness percentage");
            Console.WriteLine("  -c, --contrast <0-100>       Set contrast percentage");
            Console.WriteLine("  --blackeq <0-100>            Set Black Equalize");
            Console.WriteLine("  --sharpness <0-10>           Set Sharpness (0=0%, 5=50%, 10=100%)");
            Console.WriteLine("  --preset <mode>              Set Preset Mode: standard|1, movie|2, reader|3, rts|4, fps1|5, fps2|6, player1|7, player2|8, player3|9");
            Console.WriteLine("  --aspect <mode>              Set Aspect Ratio: full|0, 16:9|1, 4:3|2");
            Console.WriteLine("  --prof, --colorspace <mode>  Set Professional Mode: native|0, srgb|1, dcip3|2, adobergb|3, bt2020|4");
            Console.WriteLine("  --input <source>             Disabled (read-only in -s; VCP 0x60 SET crashes M27P6S firmware)");
            Console.WriteLine("  --led <val>                  Set LED Indicator: on|1, off|0");
            Console.WriteLine("  --volume <0-100>             Set audio volume");
            Console.WriteLine("  --mute <on|off|toggle>       Set audio mute");
            Console.WriteLine("  -s, --status                 Print all current monitor settings");
            Console.WriteLine("  -j, --json                   Output status as JSON (for automation / GUI integration)");
            Console.WriteLine("  --calibration-info [--json]  Read-only factory WB gain & LUT telemetry (zycolor VCP 0x81, raw GPU I2C)");
            Console.WriteLine("  --list, --list-monitors      List all connected displays and compatibility status");
            Console.WriteLine("  -m, --monitor <idx|name>     Target a specific KTC monitor (1-based index, DISPLAYn, or name)");
            Console.WriteLine("  -g, --gui                    Launch Graphical User Interface");
            Console.WriteLine("  -h, --help                   Show this help message");
            Console.WriteLine("\nExamples:");
            Console.WriteLine("  ktc.exe -s");
            Console.WriteLine("  ktc.exe -s --json");
            Console.WriteLine("  ktc.exe -od adv -ld high");
            Console.WriteLine("  ktc.exe -dm fhd");
            Console.WriteLine("  ktc.exe --reset-color-all");
            Console.WriteLine("  ktc.exe -b 40 -c 50");
        }

        private static void LaunchGui()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            string guiPath = Path.Combine(dir, "KtcMonitorControl.exe");
            if (File.Exists(guiPath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = guiPath,
                    UseShellExecute = true
                });
            }
            else
            {
                Console.WriteLine($"Error: {guiPath} not found.");
            }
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

        private static Dictionary<string, (string friendlyName, string devicePath)> GetDisplayConfigTargetMap()
        {
            var map = new Dictionary<string, (string friendlyName, string devicePath)>(StringComparer.OrdinalIgnoreCase);
            try
            {
                const uint QDC_ONLY_ACTIVE_PATHS = 2;
                uint numPaths = 64, numModes = 256;
                var paths = new DISPLAYCONFIG_PATH_INFO[numPaths];
                var modes = new DISPLAYCONFIG_MODE_INFO[numModes];
                if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref numPaths, paths, ref numModes, modes, IntPtr.Zero) != 0)
                    return map;

                for (int i = 0; i < numPaths; i++)
                {
                    var srcName = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
                    srcName.header.type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_HEADER_NAME;
                    srcName.header.size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>();
                    srcName.header.adapterId = paths[i].sourceInfo.adapterId;
                    srcName.header.id = paths[i].sourceInfo.id;

                    if (DisplayConfigGetDeviceInfo(ref srcName) != 0 || string.IsNullOrWhiteSpace(srcName.viewGdiDeviceName))
                        continue;

                    var targetName = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
                    targetName.header.type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
                    targetName.header.size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>();
                    targetName.header.adapterId = paths[i].targetInfo.adapterId;
                    targetName.header.id = paths[i].targetInfo.id;

                    if (DisplayConfigGetDeviceInfo(ref targetName) == 0)
                    {
                        map[srcName.viewGdiDeviceName] = (
                            (targetName.monitorFriendlyDeviceName ?? "").Trim(),
                            (targetName.monitorDevicePath ?? "").Trim());
                    }
                }
            }
            catch { }
            return map;
        }

        private static string ResolveFriendlyName(string dcFriendly, string physDesc, string pnpId, bool isKtc)
        {
            if (!string.IsNullOrWhiteSpace(dcFriendly)) return dcFriendly;
            if (!string.IsNullOrWhiteSpace(physDesc) &&
                !physDesc.Equals("Generic PnP Monitor", StringComparison.OrdinalIgnoreCase) &&
                !physDesc.Equals("Generic Monitor", StringComparison.OrdinalIgnoreCase))
            {
                return physDesc;
            }
            return isKtc ? "KTC Monitor" : (string.IsNullOrWhiteSpace(pnpId) ? "Display" : pnpId);
        }

        private static void PrintMonitorList(bool asJson)
        {
            var targetMap = GetDisplayConfigTargetMap();
            var list = new List<object>();
            var lines = new List<string>();
            int idx = 0;

            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdc, ref RECT rc, IntPtr data) =>
            {
                string devName = "";
                bool isPrimary = false;
                var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
                if (GetMonitorInfo(hMon, ref mi))
                {
                    devName = mi.szDevice ?? "";
                    isPrimary = (mi.dwFlags & 1) != 0;
                }
                string pnpId = GetMonitorPnpId(devName);
                bool isKtc = IsKtcPnpId(pnpId);
                targetMap.TryGetValue(devName, out var dcInfo);

                int w = 0, h = 0, hz = 0;
                if (!string.IsNullOrEmpty(devName))
                {
                    var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
                    if (EnumDisplaySettings(devName, -1, ref dm))
                    {
                        w = dm.dmPelsWidth;
                        h = dm.dmPelsHeight;
                        hz = dm.dmDisplayFrequency;
                    }
                }

                string desc = "";
                if (GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) && count > 0)
                {
                    var phys = new PHYSICAL_MONITOR[count];
                    if (GetPhysicalMonitorsFromHMONITOR(hMon, count, phys))
                    {
                        desc = phys[0].szPhysicalMonitorDescription ?? "";
                        DestroyPhysicalMonitors(count, phys);
                    }
                }

                idx++;
                string friendly = ResolveFriendlyName(dcInfo.friendlyName ?? "", desc, pnpId, isKtc);
                string shortDev = devName.StartsWith(@"\\.\") ? devName.Substring(4) : devName;

                list.Add(new
                {
                    index = idx,
                    name = friendly,
                    device = shortDev,
                    primary = isPrimary,
                    resolution = $"{w}x{h}@{hz}Hz",
                    compatible = isKtc,
                    pnpId,
                    devicePath = dcInfo.devicePath ?? ""
                });
                string suffix = isKtc ? "" : " [Unsupported]";
                lines.Add($"  [{idx}] {friendly} ({shortDev}{(isPrimary ? ", Primary" : "")}) — {w}x{h}@{hz}Hz{suffix}");
                return true;
            }, IntPtr.Zero);

            if (asJson)
            {
                Console.WriteLine(JsonSerializer.Serialize(list));
            }
            else
            {
                Console.WriteLine("Connected Monitors:");
                foreach (var line in lines) Console.WriteLine(line);
                if (lines.Count == 0) Console.WriteLine("  (none)");
            }
        }

        private static (PHYSICAL_MONITOR phys, string? deviceName, string friendlyName)? FindKtcMonitor(string? monitorFilter = null, int maxEnumAttempts = 3)
        {
            var targetMap = GetDisplayConfigTargetMap();
            var candidates = new List<(PHYSICAL_MONITOR phys, string? deviceName, string pnpId, string friendlyName, string devicePath, bool isKtc)>();
            for (int attempt = 0; attempt < maxEnumAttempts; attempt++)
            {
                if (attempt > 0) Thread.Sleep(120);
                EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdc, ref RECT rc, IntPtr data) =>
                {
                    string? devName = null;
                    var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
                    if (GetMonitorInfo(hMon, ref mi))
                    {
                        devName = mi.szDevice;
                    }
                    string pnpId = GetMonitorPnpId(devName);
                    bool isKtc = IsKtcPnpId(pnpId);
                    targetMap.TryGetValue(devName ?? "", out var dcInfo);

                    if (GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) && count > 0)
                    {
                        var phys = new PHYSICAL_MONITOR[count];
                        if (GetPhysicalMonitorsFromHMONITOR(hMon, count, phys))
                        {
                            foreach (var p in phys)
                            {
                                string friendly = ResolveFriendlyName(dcInfo.friendlyName ?? "", p.szPhysicalMonitorDescription ?? "", pnpId, isKtc);
                                candidates.Add((p, devName, pnpId, friendly, dcInfo.devicePath ?? "", isKtc));
                            }
                        }
                    }
                    return true;
                }, IntPtr.Zero);

                if (candidates.Count > 0) break;
            }

            if (candidates.Count == 0) return null;

            int matchedIndex = -1;

            if (!string.IsNullOrWhiteSpace(monitorFilter))
            {
                string f = monitorFilter.Trim();
                if (int.TryParse(f, out int oneBased) && oneBased >= 1 && oneBased <= candidates.Count)
                {
                    int idx = oneBased - 1;
                    if (candidates[idx].isKtc &&
                        (GetVcpSafe(candidates[idx].phys.hPhysicalMonitor, VCP_DEVICE_ID, out _, attempts: 2) ||
                         GetVcpSafe(candidates[idx].phys.hPhysicalMonitor, VCP_BRIGHTNESS, out _, attempts: 2)))
                    {
                        matchedIndex = idx;
                    }
                }
                else
                {
                    for (int i = 0; i < candidates.Count; i++)
                    {
                        var c = candidates[i];
                        if (!c.isKtc) continue;
                        bool nameMatch = c.friendlyName.Contains(f, StringComparison.OrdinalIgnoreCase)
                            || (c.deviceName?.Contains(f, StringComparison.OrdinalIgnoreCase) ?? false)
                            || c.pnpId.Contains(f, StringComparison.OrdinalIgnoreCase)
                            || c.devicePath.Contains(f, StringComparison.OrdinalIgnoreCase);
                        if (nameMatch &&
                            (GetVcpSafe(c.phys.hPhysicalMonitor, VCP_DEVICE_ID, out _, attempts: 2) ||
                             GetVcpSafe(c.phys.hPhysicalMonitor, VCP_BRIGHTNESS, out _, attempts: 2)))
                        {
                            matchedIndex = i;
                            break;
                        }
                    }
                }
            }
            else
            {
                // Pass 1: Instant match by KTC EDID PNP ID (SKG27AE / SKG / KTC) without probing non-KTC displays
                for (int i = 0; i < candidates.Count; i++)
                {
                    if (candidates[i].isKtc &&
                        (GetVcpSafe(candidates[i].phys.hPhysicalMonitor, VCP_DEVICE_ID, out _, attempts: 2) ||
                         GetVcpSafe(candidates[i].phys.hPhysicalMonitor, VCP_BRIGHTNESS, out _, attempts: 2)))
                    {
                        matchedIndex = i;
                        break;
                    }
                }

                // Pass 2: Strict KTC-only fallback (VCP 0xBD == 100 only — never fall back to secondary non-KTC monitors)
                if (matchedIndex < 0)
                {
                    for (int i = 0; i < candidates.Count; i++)
                    {
                        if (candidates[i].isKtc) continue;
                        if (GetVcpSafe(candidates[i].phys.hPhysicalMonitor, VCP_DEVICE_ID, out uint cur, attempts: 1) && cur == 100)
                        {
                            matchedIndex = i;
                            break;
                        }
                    }
                }
            }

            // Properly release all non-selected physical monitor handles individually
            for (int i = 0; i < candidates.Count; i++)
            {
                if (i != matchedIndex) DestroyPhysicalMonitor(candidates[i].phys.hPhysicalMonitor);
            }

            return matchedIndex >= 0
                ? (candidates[matchedIndex].phys, candidates[matchedIndex].deviceName, candidates[matchedIndex].friendlyName)
                : null;
        }

        private static bool GetVcpSafe(IntPtr hMon, byte code, out uint cur, int attempts = 3)
        {
            cur = 0;
            for (int attempt = 0; attempt < attempts; attempt++)
            {
                if (GetVCPFeatureAndVCPFeatureReply(hMon, code, out _, out cur, out _))
                {
                    Thread.Sleep(20);
                    return true;
                }
                if (attempt + 1 < attempts) Thread.Sleep(35);
            }
            return false;
        }

        private static bool ResetUserRgbWithFallback(IntPtr hMon)
        {
            if (SetVcpSafe(hMon, VCP_RESET_USER_RGB, 1)) return true;
            bool ok = true;
            ok &= SetVcpSafe(hMon, VCP_COLOR_TEMP_RED, 50);
            ok &= SetVcpSafe(hMon, VCP_COLOR_TEMP_GREEN, 50);
            ok &= SetVcpSafe(hMon, VCP_COLOR_TEMP_BLUE, 50);
            return ok;
        }

        private static bool ResetHueWithFallback(IntPtr hMon)
        {
            if (SetVcpSafe(hMon, VCP_RESET_HUE, 1)) return true;
            bool ok = true;
            ok &= SetVcpSafe(hMon, VCP_HUE_RED, 50);
            ok &= SetVcpSafe(hMon, VCP_HUE_GREEN, 50);
            ok &= SetVcpSafe(hMon, VCP_HUE_BLUE, 50);
            ok &= SetVcpSafe(hMon, VCP_HUE_CYAN, 50);
            ok &= SetVcpSafe(hMon, VCP_HUE_MAGENTA, 50);
            ok &= SetVcpSafe(hMon, VCP_HUE_YELLOW, 50);
            return ok;
        }

        private static bool ResetSatWithFallback(IntPtr hMon)
        {
            if (SetVcpSafe(hMon, VCP_RESET_SAT, 1)) return true;
            bool ok = true;
            ok &= SetVcpSafe(hMon, VCP_SAT_RED, 50);
            ok &= SetVcpSafe(hMon, VCP_SAT_GREEN, 50);
            ok &= SetVcpSafe(hMon, VCP_SAT_BLUE, 50);
            ok &= SetVcpSafe(hMon, VCP_SAT_CYAN, 50);
            ok &= SetVcpSafe(hMon, VCP_SAT_MAGENTA, 50);
            ok &= SetVcpSafe(hMon, VCP_SAT_YELLOW, 50);
            return ok;
        }

        private static bool SetVcpSafe(IntPtr hMon, byte code, uint val)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (SetVCPFeature(hMon, code, val))
                {
                    Thread.Sleep(35);
                    return true;
                }
                Thread.Sleep(45);
            }
            return false;
        }
    }
}
