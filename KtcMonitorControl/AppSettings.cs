using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace KtcMonitorControl
{
    public class UserPreset
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "New Preset";

        // Nullable: null means "do not change this setting"
        public uint? DualMode { get; set; }
        public uint? Brightness { get; set; }
        public uint? Contrast { get; set; }
        public uint? Overdrive { get; set; }
        public uint? Dac { get; set; }
        public uint? LocalDimming { get; set; }
        public uint? AdaptiveSync { get; set; }
        public uint? LowInputLag { get; set; }
        public uint? Hdr { get; set; }
        public uint? ProfMode { get; set; }
        public uint? ColorTemp { get; set; }
        public uint? LowBlue { get; set; }

        public string BuildSummary()
        {
            var parts = new List<string>();
            if (DualMode.HasValue) parts.Add(DualMode.Value == 1 ? "FHD 320Hz" : "4K 160Hz");
            if (Brightness.HasValue) parts.Add($"Br {Brightness.Value}%");
            if (Contrast.HasValue) parts.Add($"Con {Contrast.Value}%");
            if (Dac.HasValue) parts.Add(Dac.Value switch { 0 => "DAC Off", 1 => "DAC+", 2 => "DAC Pro", _ => $"DAC {Dac.Value}" });
            if (Overdrive.HasValue) parts.Add(Overdrive.Value switch { 0 => "OD Off", 1 => "OD Std", 2 => "OD Adv", 3 => "OD Ultra", 4 => "OD Dyn", _ => $"OD {Overdrive.Value}" });
            if (LocalDimming.HasValue) parts.Add(LocalDimming.Value switch { 0 => "LD Off", 1 => "LD Auto", 4 => "LD Low", 2 => "LD Std", 3 => "LD High", _ => $"LD {LocalDimming.Value}" });
            if (AdaptiveSync.HasValue) parts.Add(AdaptiveSync.Value == 1 ? "Sync On" : "Sync Off");
            if (LowInputLag.HasValue) parts.Add(LowInputLag.Value == 1 ? "LowLag On" : "LowLag Off");
            if (Hdr.HasValue) parts.Add(Hdr.Value switch { 0 => "HDR Off", 1 => "Display HDR", 2 => "HDR Game", 3 => "HDR Cinema", 4 => "HDR 600", _ => $"HDR {Hdr.Value}" });
            if (ProfMode.HasValue) parts.Add(ProfMode.Value switch { 0 => "Native", 1 => "sRGB", 2 => "DCI-P3", 3 => "AdobeRGB", 4 => "BT.2020", _ => $"Prof {ProfMode.Value}" });
            if (ColorTemp.HasValue) parts.Add(ColorTemp.Value switch { 0 => "CT Preset", 1 => "CT Normal", 2 => "CT Warm", 3 => "CT Cool", 4 => "CT User", _ => $"CT {ColorTemp.Value}" });
            if (LowBlue.HasValue) parts.Add($"LowBlue {LowBlue.Value}%");
            return parts.Count > 0 ? string.Join(" · ", parts) : "No settings configured";
        }
    }

    public class AppSettings
    {
        public string DefaultTab { get; set; } = "favorites";
        public bool LockControlsWhileLoading { get; set; } = true;
        public bool LazyLoadCategories { get; set; } = true;
        public bool ShowPresetsInFavorites { get; set; } = true;
        public bool HideWindowsModeInHeader { get; set; } = false;
        public bool EnableDiagnosticLogging { get; set; } = false;
        public string? SelectedMonitorId { get; set; } = null;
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
                DualMode = 1,
                Dac = 1,
                Overdrive = 2,
                Brightness = 75,
                LowInputLag = 1
            },
            new UserPreset
            {
                Id = "preset_desktop_4k",
                Name = "Desktop 4K",
                DualMode = 0,
                Dac = 0,
                Brightness = 30,
                LocalDimming = 0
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
                        loaded.CustomSliderValues ??= new Dictionary<string, List<uint>>(StringComparer.OrdinalIgnoreCase);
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
