using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KtcMonitorControl
{
    public sealed record PresetOption(uint Value, string Label, string ShortLabel);

    public sealed class PresetSettingDef
    {
        public string Key { get; init; } = "";
        public string Category { get; init; } = "";
        public string Name { get; init; } = "";
        public string ShortPrefix { get; init; } = "";
        public byte? VcpCode { get; init; }
        public int ApplyOrder { get; init; } = 50;
        public int SettleMs { get; init; } = 60;
        public bool IsNumeric { get; init; }
        public bool RequiresEur102 { get; init; }
        public uint Min { get; init; }
        public uint Max { get; init; } = 100;
        public uint DefaultValue { get; init; }
        public string UnitSuffix { get; init; } = "";
        public PresetOption[] Options { get; init; } = Array.Empty<PresetOption>();

        public string FormatShort(uint value)
        {
            if (IsNumeric)
            {
                if (Key == "sharpness") return $"{ShortPrefix} {value * 10}%";
                return $"{ShortPrefix} {value}{UnitSuffix}";
            }
            var opt = Options.FirstOrDefault(o => o.Value == value);
            if (opt != null) return opt.ShortLabel;
            if (Key == "colortemp" && value == 0) return "CT Preset";
            return $"{ShortPrefix} {value}";
        }
    }

    public static class PresetSettingCatalog
    {
        public static readonly PresetSettingDef[] All =
        {
            // Display
            new()
            {
                Key = "brightness", Category = "Display", Name = "Brightness", ShortPrefix = "Br",
                VcpCode = DdcciHelper.VCP_BRIGHTNESS, ApplyOrder = 80, IsNumeric = true, Min = 0, Max = 100, DefaultValue = 50, UnitSuffix = "%"
            },
            new()
            {
                Key = "contrast", Category = "Display", Name = "Contrast", ShortPrefix = "Con",
                VcpCode = DdcciHelper.VCP_CONTRAST, ApplyOrder = 81, IsNumeric = true, Min = 0, Max = 100, DefaultValue = 50, UnitSuffix = "%"
            },
            new()
            {
                Key = "blackeq", Category = "Display", Name = "Black Equalize", ShortPrefix = "BlkEq",
                VcpCode = DdcciHelper.VCP_BLACK_EQUALIZE, ApplyOrder = 82, IsNumeric = true, Min = 0, Max = 100, DefaultValue = 50
            },
            new()
            {
                Key = "sharpness", Category = "Display", Name = "Sharpness (0–10)", ShortPrefix = "Sharp",
                VcpCode = DdcciHelper.VCP_SHARPNESS, ApplyOrder = 83, IsNumeric = true, Min = 0, Max = 10, DefaultValue = 5
            },
            new()
            {
                Key = "preset", Category = "Display", Name = "Preset Mode", ShortPrefix = "Mode",
                VcpCode = DdcciHelper.VCP_PRESET, ApplyOrder = 15, SettleMs = 100, DefaultValue = 1,
                Options = new[]
                {
                    new PresetOption(1, "Standard", "Standard"),
                    new PresetOption(2, "Movie", "Movie"),
                    new PresetOption(3, "Reader", "Reader"),
                    new PresetOption(4, "RTS", "RTS"),
                    new PresetOption(5, "FPS 1", "FPS 1"),
                    new PresetOption(6, "FPS 2", "FPS 2"),
                    new PresetOption(7, "Player 1", "Player 1"),
                    new PresetOption(8, "Player 2", "Player 2"),
                    new PresetOption(9, "Player 3", "Player 3")
                }
            },
            new()
            {
                Key = "aspect", Category = "Display", Name = "Aspect Ratio", ShortPrefix = "Asp",
                VcpCode = DdcciHelper.VCP_ASPECT_RATIO, ApplyOrder = 16, DefaultValue = 0,
                Options = new[]
                {
                    new PresetOption(0, "Full", "Asp Full"),
                    new PresetOption(1, "16:9", "Asp 16:9"),
                    new PresetOption(2, "4:3", "Asp 4:3")
                }
            },
            new()
            {
                Key = "profmode", Category = "Display", Name = "Professional Mode", ShortPrefix = "Prof",
                VcpCode = DdcciHelper.VCP_PROFESSIONAL_MODE, ApplyOrder = 14, SettleMs = 80, DefaultValue = 0,
                Options = new[]
                {
                    new PresetOption(0, "Native", "Native"),
                    new PresetOption(1, "sRGB", "sRGB"),
                    new PresetOption(2, "DCI-P3", "DCI-P3"),
                    new PresetOption(3, "Adobe RGB", "AdobeRGB"),
                    new PresetOption(4, "BT.2020", "BT.2020")
                }
            },

            // Color
            new()
            {
                Key = "colortemp", Category = "Color", Name = "Color Temperature", ShortPrefix = "CT",
                VcpCode = DdcciHelper.VCP_COLOR_TEMP, ApplyOrder = 45, DefaultValue = 5,
                Options = new[]
                {
                    new PresetOption(5, "Preset", "CT Preset"),
                    new PresetOption(1, "Normal", "CT Normal"),
                    new PresetOption(2, "Warm", "CT Warm"),
                    new PresetOption(3, "Cool", "CT Cool"),
                    new PresetOption(4, "User", "CT User")
                }
            },
            new()
            {
                Key = "userred", Category = "Color", Name = "User RGB — Red", ShortPrefix = "UserR",
                VcpCode = DdcciHelper.VCP_COLOR_TEMP_RED, ApplyOrder = 46, IsNumeric = true, Min = 0, Max = 100, DefaultValue = 50
            },
            new()
            {
                Key = "usergreen", Category = "Color", Name = "User RGB — Green", ShortPrefix = "UserG",
                VcpCode = DdcciHelper.VCP_COLOR_TEMP_GREEN, ApplyOrder = 46, IsNumeric = true, Min = 0, Max = 100, DefaultValue = 50
            },
            new()
            {
                Key = "userblue", Category = "Color", Name = "User RGB — Blue", ShortPrefix = "UserB",
                VcpCode = DdcciHelper.VCP_COLOR_TEMP_BLUE, ApplyOrder = 46, IsNumeric = true, Min = 0, Max = 100, DefaultValue = 50
            },
            new()
            {
                Key = "gamma", Category = "Color", Name = "Gamma", ShortPrefix = "Gamma",
                VcpCode = DdcciHelper.VCP_GAMMA, ApplyOrder = 47, DefaultValue = 3,
                Options = new[]
                {
                    new PresetOption(0, "Off", "Gamma Off"),
                    new PresetOption(1, "1.8", "Gamma 1.8"),
                    new PresetOption(2, "2.0", "Gamma 2.0"),
                    new PresetOption(3, "2.2", "Gamma 2.2"),
                    new PresetOption(4, "2.4", "Gamma 2.4")
                }
            },
            new()
            {
                Key = "huered", Category = "Color", Name = "6-Axis Hue — Red", ShortPrefix = "HueR",
                VcpCode = DdcciHelper.VCP_HUE_RED, ApplyOrder = 48, IsNumeric = true, Min = 0, Max = 100, DefaultValue = 50
            },
            new()
            {
                Key = "huegreen", Category = "Color", Name = "6-Axis Hue — Green", ShortPrefix = "HueG",
                VcpCode = DdcciHelper.VCP_HUE_GREEN, ApplyOrder = 48, IsNumeric = true, Min = 0, Max = 100, DefaultValue = 50
            },
            new()
            {
                Key = "hueblue", Category = "Color", Name = "6-Axis Hue — Blue", ShortPrefix = "HueB",
                VcpCode = DdcciHelper.VCP_HUE_BLUE, ApplyOrder = 48, IsNumeric = true, Min = 0, Max = 100, DefaultValue = 50
            },
            new()
            {
                Key = "huecyan", Category = "Color", Name = "6-Axis Hue — Cyan", ShortPrefix = "HueC",
                VcpCode = DdcciHelper.VCP_HUE_CYAN, ApplyOrder = 48, IsNumeric = true, Min = 0, Max = 100, DefaultValue = 50
            },
            new()
            {
                Key = "huemagenta", Category = "Color", Name = "6-Axis Hue — Magenta", ShortPrefix = "HueM",
                VcpCode = DdcciHelper.VCP_HUE_MAGENTA, ApplyOrder = 48, IsNumeric = true, Min = 0, Max = 100, DefaultValue = 50
            },
            new()
            {
                Key = "hueyellow", Category = "Color", Name = "6-Axis Hue — Yellow", ShortPrefix = "HueY",
                VcpCode = DdcciHelper.VCP_HUE_YELLOW, ApplyOrder = 48, IsNumeric = true, Min = 0, Max = 100, DefaultValue = 50
            },
            new()
            {
                Key = "satred", Category = "Color", Name = "6-Axis Saturation — Red", ShortPrefix = "SatR",
                VcpCode = DdcciHelper.VCP_SAT_RED, ApplyOrder = 49, IsNumeric = true, Min = 0, Max = 100, DefaultValue = 50
            },
            new()
            {
                Key = "satgreen", Category = "Color", Name = "6-Axis Saturation — Green", ShortPrefix = "SatG",
                VcpCode = DdcciHelper.VCP_SAT_GREEN, ApplyOrder = 49, IsNumeric = true, Min = 0, Max = 100, DefaultValue = 50
            },
            new()
            {
                Key = "satblue", Category = "Color", Name = "6-Axis Saturation — Blue", ShortPrefix = "SatB",
                VcpCode = DdcciHelper.VCP_SAT_BLUE, ApplyOrder = 49, IsNumeric = true, Min = 0, Max = 100, DefaultValue = 50
            },
            new()
            {
                Key = "satcyan", Category = "Color", Name = "6-Axis Saturation — Cyan", ShortPrefix = "SatC",
                VcpCode = DdcciHelper.VCP_SAT_CYAN, ApplyOrder = 49, IsNumeric = true, Min = 0, Max = 100, DefaultValue = 50
            },
            new()
            {
                Key = "satmagenta", Category = "Color", Name = "6-Axis Saturation — Magenta", ShortPrefix = "SatM",
                VcpCode = DdcciHelper.VCP_SAT_MAGENTA, ApplyOrder = 49, IsNumeric = true, Min = 0, Max = 100, DefaultValue = 50
            },
            new()
            {
                Key = "satyellow", Category = "Color", Name = "6-Axis Saturation — Yellow", ShortPrefix = "SatY",
                VcpCode = DdcciHelper.VCP_SAT_YELLOW, ApplyOrder = 49, IsNumeric = true, Min = 0, Max = 100, DefaultValue = 50
            },
            new()
            {
                Key = "lowblue", Category = "Color", Name = "Low Blue Light", ShortPrefix = "LowBlue",
                VcpCode = DdcciHelper.VCP_LOW_BLUE_LIGHT, ApplyOrder = 47, DefaultValue = 0,
                Options = new[]
                {
                    new PresetOption(0, "Off (0%)", "LowBlue 0%"),
                    new PresetOption(25, "25%", "LowBlue 25%"),
                    new PresetOption(50, "50%", "LowBlue 50%"),
                    new PresetOption(75, "75%", "LowBlue 75%"),
                    new PresetOption(100, "100%", "LowBlue 100%")
                }
            },
            new()
            {
                Key = "colorrange", Category = "Color", Name = "Color Range", ShortPrefix = "Range",
                VcpCode = DdcciHelper.VCP_COLOR_RANGE, ApplyOrder = 48, DefaultValue = 0,
                Options = new[]
                {
                    new PresetOption(0, "Auto", "Range Auto"),
                    new PresetOption(1, "Full Range", "Range Full"),
                    new PresetOption(2, "Limited Range", "Range Ltd")
                }
            },

            // Gaming Setup
            new()
            {
                Key = "sync", Category = "Gaming", Name = "Adaptive-Sync", ShortPrefix = "Sync",
                VcpCode = DdcciHelper.VCP_ADAPTIVE_SYNC, ApplyOrder = 10, SettleMs = 80, DefaultValue = 1,
                Options = new[]
                {
                    new PresetOption(0, "Off", "Sync Off"),
                    new PresetOption(1, "On", "Sync On")
                }
            },
            new()
            {
                Key = "overdrive", Category = "Gaming", Name = "Overdrive", ShortPrefix = "OD",
                VcpCode = DdcciHelper.VCP_OVERDRIVE, ApplyOrder = 25, DefaultValue = 2,
                Options = new[]
                {
                    new PresetOption(0, "Off", "OD Off"),
                    new PresetOption(1, "Standard", "OD Std"),
                    new PresetOption(2, "Advanced", "OD Adv"),
                    new PresetOption(3, "Ultra Fast", "OD Ultra"),
                    new PresetOption(4, "Dynamic Overdrive", "OD Dyn")
                }
            },
            new()
            {
                Key = "lag", Category = "Gaming", Name = "Low Input Lag", ShortPrefix = "Lag",
                VcpCode = DdcciHelper.VCP_LOW_INPUT_LAG, ApplyOrder = 20, DefaultValue = 1,
                Options = new[]
                {
                    new PresetOption(0, "Off", "LowLag Off"),
                    new PresetOption(1, "On", "LowLag On")
                }
            },
            new()
            {
                Key = "dac", Category = "Gaming", Name = "Dynamic Clarity (DAC)", ShortPrefix = "DAC",
                VcpCode = DdcciHelper.VCP_DAC_MPRT, ApplyOrder = 35, SettleMs = 180, DefaultValue = 0,
                Options = new[]
                {
                    new PresetOption(0, "Off", "DAC Off"),
                    new PresetOption(1, "DAC+", "DAC+"),
                    new PresetOption(2, "DAC Pro", "DAC Pro")
                }
            },
            new()
            {
                Key = "timer", Category = "Gaming", Name = "Game Timer", ShortPrefix = "Timer",
                VcpCode = DdcciHelper.VCP_TIMER, ApplyOrder = 50, DefaultValue = 0,
                Options = new[]
                {
                    new PresetOption(0, "Off", "Timer Off"),
                    new PresetOption(1, "15:00", "Timer 15m"),
                    new PresetOption(2, "30:00", "Timer 30m"),
                    new PresetOption(3, "45:00", "Timer 45m"),
                    new PresetOption(4, "60:00", "Timer 60m"),
                    new PresetOption(5, "90:00", "Timer 90m")
                }
            },
            new()
            {
                Key = "crosshair", Category = "Gaming", Name = "Crosshair", ShortPrefix = "Cross",
                VcpCode = DdcciHelper.VCP_CROSSHAIR, ApplyOrder = 51, DefaultValue = 0,
                Options = new[]
                {
                    new PresetOption(0, "Off", "Cross Off"),
                    new PresetOption(1, "Red Dot", "Cross 1"),
                    new PresetOption(2, "Red Cross", "Cross 2"),
                    new PresetOption(3, "Yellow Dot", "Cross 3"),
                    new PresetOption(4, "Yellow Cross", "Cross 4"),
                    new PresetOption(5, "Cyan Dot", "Cross 5"),
                    new PresetOption(6, "Cyan Cross", "Cross 6"),
                    new PresetOption(7, "Green Dot", "Cross 7"),
                    new PresetOption(8, "Green Cross", "Cross 8"),
                    new PresetOption(9, "Purple Dot", "Cross 9"),
                    new PresetOption(10, "Purple Cross", "Cross 10")
                }
            },
            new()
            {
                Key = "aicrosshair", Category = "Gaming", Name = "AI Crosshair (EUR-1.0.2, Untested)", ShortPrefix = "AICross",
                VcpCode = DdcciHelper.VCP_AI_CROSSHAIR, ApplyOrder = 52, RequiresEur102 = true, DefaultValue = 0,
                Options = new[]
                {
                    new PresetOption(0, "Off", "AICross Off"),
                    new PresetOption(1, "Mode 1", "AICross 1"),
                    new PresetOption(2, "Mode 2", "AICross 2")
                }
            },
            new()
            {
                Key = "fps", Category = "Gaming", Name = "FPS Counter", ShortPrefix = "FPS",
                VcpCode = DdcciHelper.VCP_FPS_DISPLAY, ApplyOrder = 52, DefaultValue = 0,
                Options = new[]
                {
                    new PresetOption(0, "Off", "FPS Off"),
                    new PresetOption(1, "On", "FPS On")
                }
            },

            // Advanced Settings (exact OSD order: HDR -> RGB -> Local Dimming -> KVM -> USB Sleep -> Dual-Mode -> FHD Integer -> DCR)
            new()
            {
                Key = "hdr", Category = "Advanced", Name = "HDR", ShortPrefix = "HDR",
                VcpCode = DdcciHelper.VCP_HDR, ApplyOrder = 12, SettleMs = 120, DefaultValue = 0,
                Options = new[]
                {
                    new PresetOption(0, "Off", "HDR Off"),
                    new PresetOption(1, "Display HDR", "Display HDR"),
                    new PresetOption(2, "HDR Game", "HDR Game"),
                    new PresetOption(3, "HDR Cinema", "HDR Cinema"),
                    new PresetOption(4, "HDR 600", "HDR 600")
                }
            },
            new()
            {
                Key = "rgb", Category = "Advanced", Name = "RGB Light", ShortPrefix = "RGB",
                VcpCode = DdcciHelper.VCP_RGB_LIGHT, ApplyOrder = 55, DefaultValue = 0,
                Options = new[]
                {
                    new PresetOption(0, "Off", "RGB Off"),
                    new PresetOption(1, "Breathing", "RGB Breath"),
                    new PresetOption(2, "Red", "RGB Red"),
                    new PresetOption(3, "Green", "RGB Green"),
                    new PresetOption(4, "Blue", "RGB Blue"),
                    new PresetOption(5, "Yellow", "RGB Yellow"),
                    new PresetOption(6, "Magenta", "RGB Magenta"),
                    new PresetOption(7, "Cyan", "RGB Cyan"),
                    new PresetOption(8, "White", "RGB White"),
                    new PresetOption(9, "Mode 9 (EUR-1.0.2, Untested)", "RGB Mode 9")
                }
            },
            new()
            {
                Key = "localdimming", Category = "Advanced", Name = "Local Dimming", ShortPrefix = "LD",
                VcpCode = DdcciHelper.VCP_LOCAL_DIMMING, ApplyOrder = 30, SettleMs = 100, DefaultValue = 0,
                Options = new[]
                {
                    new PresetOption(0, "Off", "LD Off"),
                    new PresetOption(1, "Auto", "LD Auto"),
                    new PresetOption(4, "Low", "LD Low"),
                    new PresetOption(2, "Standard", "LD Std"),
                    new PresetOption(3, "High", "LD High")
                }
            },
            new()
            {
                Key = "kvm", Category = "Advanced", Name = "KVM", ShortPrefix = "KVM",
                VcpCode = DdcciHelper.VCP_KVM, ApplyOrder = 56, DefaultValue = 1,
                Options = new[]
                {
                    new PresetOption(0, "Off", "KVM Off"),
                    new PresetOption(1, "Auto", "KVM Auto"),
                    new PresetOption(2, "USB UP", "KVM USB UP"),
                    new PresetOption(3, "Type-C USB 2.0", "KVM Type-C")
                }
            },
            new()
            {
                Key = "usbsleep", Category = "Advanced", Name = "USB Sleep Power (EUR-1.0.2, Untested)", ShortPrefix = "USBSleep",
                VcpCode = DdcciHelper.VCP_USB_SLEEP, ApplyOrder = 57, RequiresEur102 = true, DefaultValue = 0,
                Options = new[]
                {
                    new PresetOption(0, "Off", "USBSleep Off"),
                    new PresetOption(1, "Mode 1", "USBSleep 1"),
                    new PresetOption(2, "Mode 2", "USBSleep 2")
                }
            },
            new()
            {
                Key = "dualmode", Category = "Advanced", Name = "Dual-Mode", ShortPrefix = "DM",
                VcpCode = DdcciHelper.VCP_DUAL_MODE, ApplyOrder = 0, DefaultValue = 1,
                Options = new[]
                {
                    new PresetOption(0, "Off (4K @ 160Hz)", "4K 160Hz"),
                    new PresetOption(1, "On (FHD @ 320Hz)", "FHD 320Hz")
                }
            },
            new()
            {
                Key = "fhdinteger", Category = "Advanced", Name = "Crisp 2×2 Integer Scaling (FHD 320Hz)", ShortPrefix = "Int",
                VcpCode = null, ApplyOrder = 100, DefaultValue = 1,
                Options = new[]
                {
                    new PresetOption(0, "Stock Bilinear (0x03)", "Bilinear"),
                    new PresetOption(1, "Crisp 2×2 Integer (0x00)", "2×2 Integer")
                }
            },
            new()
            {
                Key = "dcr", Category = "Advanced", Name = "DCR (Dynamic Contrast)", ShortPrefix = "DCR",
                VcpCode = DdcciHelper.VCP_DCR, ApplyOrder = 18, DefaultValue = 0,
                Options = new[]
                {
                    new PresetOption(0, "Off", "DCR Off"),
                    new PresetOption(1, "On", "DCR On")
                }
            },

            // System Set
            new()
            {
                Key = "language", Category = "System", Name = "OSD Language", ShortPrefix = "Lang",
                VcpCode = DdcciHelper.VCP_OSD_LANGUAGE_WRITE, ApplyOrder = 59, DefaultValue = 2,
                Options = new[]
                {
                    new PresetOption(2, "English", "Lang EN"),
                    new PresetOption(1, "简体中文", "Lang ZH"),
                    new PresetOption(13, "Português", "Lang PT")
                }
            },
            new()
            {
                Key = "osdhpos", Category = "System", Name = "OSD H Position", ShortPrefix = "OSD-H",
                VcpCode = DdcciHelper.VCP_OSD_H_POS, ApplyOrder = 63, IsNumeric = true, Min = 0, Max = 100, DefaultValue = 50
            },
            new()
            {
                Key = "osdvpos", Category = "System", Name = "OSD V Position", ShortPrefix = "OSD-V",
                VcpCode = DdcciHelper.VCP_OSD_V_POS, ApplyOrder = 63, IsNumeric = true, Min = 0, Max = 100, DefaultValue = 50
            },
            new()
            {
                Key = "led", Category = "System", Name = "LED Indicator", ShortPrefix = "LED",
                VcpCode = DdcciHelper.VCP_LED_INDICATOR, ApplyOrder = 60, DefaultValue = 1,
                Options = new[]
                {
                    new PresetOption(0, "Off", "LED Off"),
                    new PresetOption(1, "On", "LED On")
                }
            },
            new()
            {
                Key = "mute", Category = "System", Name = "Audio Mute", ShortPrefix = "Mute",
                VcpCode = DdcciHelper.VCP_AUDIO_MUTE, ApplyOrder = 61, DefaultValue = 0,
                Options = new[]
                {
                    new PresetOption(0, "Unmuted", "Unmuted"),
                    new PresetOption(1, "Muted", "Muted")
                }
            },
            new()
            {
                Key = "volume", Category = "System", Name = "Audio Volume", ShortPrefix = "Vol",
                VcpCode = DdcciHelper.VCP_VOLUME, ApplyOrder = 62, IsNumeric = true, Min = 0, Max = 100, DefaultValue = 50, UnitSuffix = "%"
            },
            new()
            {
                Key = "osdtimeout", Category = "System", Name = "OSD Timeout", ShortPrefix = "OSD",
                VcpCode = DdcciHelper.VCP_OSD_TIMEOUT, ApplyOrder = 63, DefaultValue = 15,
                Options = new[]
                {
                    new PresetOption(15, "15s", "OSD 15s"),
                    new PresetOption(30, "30s", "OSD 30s"),
                    new PresetOption(45, "45s", "OSD 45s"),
                    new PresetOption(60, "60s", "OSD 60s")
                }
            },
            new()
            {
                Key = "osdtransp", Category = "System", Name = "OSD Transparency", ShortPrefix = "Transp",
                VcpCode = DdcciHelper.VCP_OSD_TRANSPARENCY, ApplyOrder = 64, DefaultValue = 0,
                Options = new[]
                {
                    new PresetOption(0, "0%", "Transp 0%"),
                    new PresetOption(1, "20%", "Transp 20%"),
                    new PresetOption(2, "40%", "Transp 40%"),
                    new PresetOption(3, "60%", "Transp 60%"),
                    new PresetOption(4, "80%", "Transp 80%"),
                    new PresetOption(5, "100%", "Transp 100%")
                }
            },
            new()
            {
                Key = "osdstyle", Category = "System", Name = "OSD Style", ShortPrefix = "Style",
                VcpCode = DdcciHelper.VCP_OSD_STYLE, ApplyOrder = 65, DefaultValue = 2,
                Options = new[]
                {
                    new PresetOption(0, "Glow orange", "Glow orange"),
                    new PresetOption(1, "Crystal blue", "Crystal blue"),
                    new PresetOption(2, "Begonia Red", "Begonia Red"),
                    new PresetOption(3, "Cypress green", "Cypress green")
                }
            }
        };

        public static readonly Dictionary<string, PresetSettingDef> ByKey =
            All.ToDictionary(d => d.Key, StringComparer.OrdinalIgnoreCase);

        public static PresetSettingDef? Find(string key) =>
            ByKey.TryGetValue(key, out var def) ? def : null;
    }

    public class UserPreset
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "New Preset";

        // Dynamic map of setting key -> value (e.g. "dualmode" -> 1, "fhdinteger" -> 1, "brightness" -> 50)
        public Dictionary<string, uint> Settings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        // Legacy fields kept only for seamless backward-compatible deserialization of older settings.json
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public uint? DualMode { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public uint? Brightness { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public uint? Contrast { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public uint? Overdrive { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public uint? Dac { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public uint? LocalDimming { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public uint? AdaptiveSync { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public uint? LowInputLag { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public uint? Hdr { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public uint? ProfMode { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public uint? ColorTemp { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public uint? LowBlue { get; set; }

        public void MigrateLegacyFields()
        {
            Settings ??= new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
            void Import(string key, uint? val)
            {
                if (val.HasValue && !Settings.ContainsKey(key)) Settings[key] = val.Value;
            }
            Import("dualmode", DualMode); DualMode = null;
            Import("brightness", Brightness); Brightness = null;
            Import("contrast", Contrast); Contrast = null;
            Import("overdrive", Overdrive); Overdrive = null;
            Import("dac", Dac); Dac = null;
            Import("localdimming", LocalDimming); LocalDimming = null;
            Import("sync", AdaptiveSync); AdaptiveSync = null;
            Import("lag", LowInputLag); LowInputLag = null;
            Import("hdr", Hdr); Hdr = null;
            Import("profmode", ProfMode); ProfMode = null;
            Import("colortemp", ColorTemp); ColorTemp = null;
            Import("lowblue", LowBlue); LowBlue = null;
        }

        public string BuildSummary()
        {
            MigrateLegacyFields();
            if (Settings.Count == 0) return "No settings configured";
            var parts = new List<string>();
            foreach (var def in PresetSettingCatalog.All)
            {
                if (Settings.TryGetValue(def.Key, out uint val))
                    parts.Add(def.FormatShort(val));
            }
            return parts.Count > 0 ? string.Join(" · ", parts) : "No settings configured";
        }
    }

    public class SavedTheme
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "Custom Theme";
        public string ThemeMode { get; set; } = "dark";
        public string SurfaceMode { get; set; } = "neutral";
        public int SurfaceTintStrength { get; set; } = 35;
        public string CustomBackgroundColor { get; set; } = "#141415";
        public string AccentColor { get; set; } = "#5B9CF6";
        public bool ShowCardBorders { get; set; } = true;
        public bool ShowControlBorders { get; set; } = true;
        public bool ShowSectionDividers { get; set; } = true;
        public bool ShowSidebarDivider { get; set; } = false;
        public bool UseSeamlessTitleBar { get; set; } = true;
        public bool ShowWindowBorder { get; set; } = false;
        public bool ShowSidebarIcon { get; set; } = true;
    }

    public class AppSettings
    {
        public string DefaultTab { get; set; } = "favorites";
        public bool LockControlsWhileLoading { get; set; } = true;
        public bool LazyLoadCategories { get; set; } = true;
        public bool ShowPresetsInFavorites { get; set; } = true;
        public bool HideWindowsModeInHeader { get; set; } = false;
        public bool EnableDiagnosticLogging { get; set; } = false;
        public bool AutoApplyFhdIntegerScaling { get; set; } = false;
        public bool RememberWindowSize { get; set; } = true;
        public double? WindowWidth { get; set; } = null;
        public double? WindowHeight { get; set; } = null;
        public string? SelectedMonitorId { get; set; } = null;
        public string AccentColor { get; set; } = "#5B9CF6";
        public List<string> CustomAccentColors { get; set; } = new();
        public string ThemeMode { get; set; } = "dark";          // "dark" | "light"
        public string SurfaceMode { get; set; } = "neutral";     // "neutral" | "accent" | "custom"
        public int SurfaceTintStrength { get; set; } = 35;       // 0..100
        public string CustomBackgroundColor { get; set; } = "#141415";
        public bool ShowCardBorders { get; set; } = true;
        public bool ShowControlBorders { get; set; } = true;
        public bool ShowSectionDividers { get; set; } = true;
        public bool ShowSidebarDivider { get; set; } = false;
        public bool UseSeamlessTitleBar { get; set; } = true;
        public bool ShowWindowBorder { get; set; } = false;
        public bool ShowSidebarIcon { get; set; } = true;
        public List<SavedTheme> SavedThemes { get; set; } = new();
        public List<string> FavoriteIds { get; set; } = new()
        {
            "brightness",
            "dualmode",
            "dac",
            "overdrive",
            "localdimming"
        };

        public List<UserPreset> Presets { get; set; } = CreateDefaultPresets();

        // Custom saved quick values per slider key: "brightness", "contrast", "blackeq", "sharpness", "volume"
        public Dictionary<string, List<uint>> CustomSliderValues { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        private static string SettingsPath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.json");

        public static List<UserPreset> CreateDefaultPresets() => new()
        {
            new UserPreset
            {
                Id = "preset_gaming_320",
                Name = "Gaming 320Hz",
                Settings = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase)
                {
                    ["dualmode"] = 1,
                    ["fhdinteger"] = 1,
                    ["dac"] = 1,
                    ["overdrive"] = 2,
                    ["brightness"] = 75,
                    ["lag"] = 1
                }
            },
            new UserPreset
            {
                Id = "preset_desktop_4k",
                Name = "Desktop 4K",
                Settings = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase)
                {
                    ["dualmode"] = 0,
                    ["dac"] = 0,
                    ["brightness"] = 30,
                    ["localdimming"] = 0
                }
            }
        };

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    string json = File.ReadAllText(SettingsPath);
                    var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                    if (loaded != null)
                    {
                        loaded.FavoriteIds ??= new List<string>();
                        loaded.Presets ??= CreateDefaultPresets();
                        foreach (var p in loaded.Presets) p.MigrateLegacyFields();
                        loaded.CustomSliderValues ??= new Dictionary<string, List<uint>>(StringComparer.OrdinalIgnoreCase);
                        loaded.CustomAccentColors ??= new List<string>();
                        loaded.SavedThemes ??= new List<SavedTheme>();
                        loaded.SurfaceTintStrength = Math.Clamp(loaded.SurfaceTintStrength, 0, 100);
                        if (string.IsNullOrWhiteSpace(loaded.AccentColor)) loaded.AccentColor = "#5B9CF6";
                        if (string.IsNullOrWhiteSpace(loaded.ThemeMode)) loaded.ThemeMode = "dark";
                        if (string.IsNullOrWhiteSpace(loaded.SurfaceMode)) loaded.SurfaceMode = "neutral";
                        if (string.IsNullOrWhiteSpace(loaded.CustomBackgroundColor)) loaded.CustomBackgroundColor = "#141415";
                        if (string.IsNullOrWhiteSpace(loaded.DefaultTab)) loaded.DefaultTab = "favorites";
                        return loaded;
                    }
                }
            }
            catch { }
            return new AppSettings();
        }

        public void Save()
        {
            try
            {
                var opts = new JsonSerializerOptions { WriteIndented = true };
                File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, opts));
            }
            catch { }
        }
    }
}
