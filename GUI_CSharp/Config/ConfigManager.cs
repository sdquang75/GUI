using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using GUI.Engine;

namespace GUI.Config
{
    public class DesktopConfig
    {
        [JsonPropertyName("vibrance")]
        public int Vibrance { get; set; } = 50;
    }

    // Everything that decides how the picture looks. A GameProfile is the look of the whole game; its Maps hold
    // complete looks of their own (not differences), so changing the default never changes a map that was set up.
    public class ColorLook
    {
        [JsonPropertyName("vibrance_enabled")]
        public bool VibranceEnabled { get; set; } = true;

        [JsonPropertyName("vibrance")]
        public int Vibrance { get; set; } = 50;

        [JsonPropertyName("gamma_enabled")]
        public bool GammaEnabled { get; set; } = false;

        [JsonPropertyName("gamma")]
        public double Gamma { get; set; } = 1.80;

        [JsonPropertyName("boost_enabled")]
        public bool BoostEnabled { get; set; } = false;

        [JsonPropertyName("boost")]
        public int Boost { get; set; } = 0;

        // Color filter, -100..100 (fade 0..100), 0 = off (see Engine.ColorTone)
        [JsonPropertyName("temperature")]
        public int Temperature { get; set; } = 0;

        [JsonPropertyName("tint")]
        public int Tint { get; set; } = 0;

        [JsonPropertyName("picture_contrast")]
        public int PictureContrast { get; set; } = 0;

        [JsonPropertyName("split_tone")]
        public int SplitTone { get; set; } = 0;

        [JsonPropertyName("fade")]
        public int Fade { get; set; } = 0;

        [JsonPropertyName("highlights")]
        public int Highlights { get; set; } = 0;

        [JsonPropertyName("shadows")]
        public int Shadows { get; set; } = 0;

        // High / low key
        [JsonPropertyName("key")]
        public int Key { get; set; } = 0;

        [JsonIgnore]
        public ColorTone Tone =>
            ColorTone.Create(Temperature, Tint, PictureContrast, SplitTone, Fade, Highlights, Shadows, Key);

        // Whether the gamma ramp has anything to do for this look
        [JsonIgnore]
        public bool UsesRamp => GammaEnabled || BoostEnabled || !Tone.IsNeutral;

        public void CopyLookFrom(ColorLook other)
        {
            VibranceEnabled = other.VibranceEnabled;
            Vibrance = other.Vibrance;
            GammaEnabled = other.GammaEnabled;
            Gamma = other.Gamma;
            BoostEnabled = other.BoostEnabled;
            Boost = other.Boost;
            Temperature = other.Temperature;
            Tint = other.Tint;
            PictureContrast = other.PictureContrast;
            SplitTone = other.SplitTone;
            Fade = other.Fade;
            Highlights = other.Highlights;
            Shadows = other.Shadows;
            Key = other.Key;
        }

        public ColorLook CloneLook()
        {
            var copy = new ColorLook();
            copy.CopyLookFrom(this);
            return copy;
        }
    }

    public class GameProfile : ColorLook
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        [JsonPropertyName("path")]
        public string Path { get; set; } = "";

        [JsonPropertyName("cs2_antiflash_enabled")]
        public bool Cs2AntiFlashEnabled { get; set; } = true;

        [JsonPropertyName("cs2_antismoke_enabled")]
        public bool Cs2AntiSmokeEnabled { get; set; } = false;

        [JsonPropertyName("cs2_antiflash_max_dim")]
        public int Cs2AntiFlashMaxDim { get; set; } = 100;

        private Dictionary<string, ColorLook> _maps = new(StringComparer.OrdinalIgnoreCase);

        // CS2 only: looks of single maps, by GSI map name ("de_mirage"). A map that is not listed uses the profile itself.
        [JsonPropertyName("maps")]
        public Dictionary<string, ColorLook> Maps
        {
            get => _maps;
            set
            {
                var dict = new Dictionary<string, ColorLook>(StringComparer.OrdinalIgnoreCase);
                if (value != null)
                {
                    foreach (var kvp in value)
                    {
                        string? map = Cs2GsiListener.NormalizeMapName(kvp.Key);
                        if (map != null && kvp.Value != null) dict[map] = kvp.Value;
                    }
                }
                _maps = dict;
            }
        }

        // The look for `map` (null = menu / unknown): its own one when set up, else the profile's
        public ColorLook ResolveLook(string? map) =>
            map != null && _maps.TryGetValue(map, out var look) ? look : this;

        // Every field, so callers never drop a setting by copying field by field. The map looks are copied too:
        // sharing them would let an edit that is cancelled change the saved profile.
        public GameProfile Clone()
        {
            var copy = (GameProfile)MemberwiseClone();
            copy._maps = new Dictionary<string, ColorLook>(StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in _maps) copy._maps[kvp.Key] = kvp.Value.CloneLook();
            return copy;
        }
    }

    public class AppConfig
    {
        [JsonPropertyName("desktop")]
        public DesktopConfig Desktop { get; set; } = new();

        [JsonPropertyName("autostart")]
        public bool Autostart { get; set; } = false;

        // Like vibranceGUI's option: game vibrance, gamma / boost and black flash change only the monitor the game
        // window is on, every other screen keeps the desktop look. Off = every monitor (1.1.3 behavior).
        [JsonPropertyName("affect_game_monitor_only")]
        public bool AffectGameMonitorOnly { get; set; } = false;

        [JsonPropertyName("cs2_gsi_port")]
        public int Cs2GsiPort { get; set; } = 23456;

        private Dictionary<string, GameProfile> _games = new(StringComparer.OrdinalIgnoreCase);

        [JsonPropertyName("games")]
        public Dictionary<string, GameProfile> Games
        {
            get => _games;
            set
            {
                var dict = new Dictionary<string, GameProfile>(StringComparer.OrdinalIgnoreCase);
                if (value != null)
                {
                    foreach (var kvp in value)
                    {
                        if (kvp.Value != null) dict[kvp.Key.ToLowerInvariant()] = kvp.Value;
                    }
                }
                _games = dict;
            }
        }

        private Dictionary<string, ColorLook> _colorPresets = new(StringComparer.OrdinalIgnoreCase);

        // The user's own presets by name. Only vibrance and the color filter are used, like the built-in ones.
        [JsonPropertyName("color_presets")]
        public Dictionary<string, ColorLook> ColorPresets
        {
            get => _colorPresets;
            set
            {
                var dict = new Dictionary<string, ColorLook>(StringComparer.OrdinalIgnoreCase);
                if (value != null)
                {
                    foreach (var kvp in value)
                    {
                        if (kvp.Value != null) dict[kvp.Key] = kvp.Value;
                    }
                }
                _colorPresets = dict;
            }
        }
    }

    public static class ConfigManager
    {
        public static string GetConfigPath()
        {
            // 1. Check AppData first (clean single-exe mode like vibranceGUI)
            string appDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GUI");
            string appDataFile = Path.Combine(appDataDir, "config.json");
            if (File.Exists(appDataFile)) return appDataFile;

            // 2. Check local directory (portable mode)
            string localPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");
            if (File.Exists(localPath) && IsOwnConfig(localPath)) return localPath;

            // 3. Default to AppData
            if (!Directory.Exists(appDataDir)) Directory.CreateDirectory(appDataDir);
            return appDataFile;
        }

        // Any program can have a config.json in the folder GUI.exe was put in: do not adopt and overwrite that one
        private static bool IsOwnConfig(string path)
        {
            try
            {
                string text = File.ReadAllText(path);
                return text.Contains("\"games\"", StringComparison.OrdinalIgnoreCase) && text.Contains("\"desktop\"", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return true; // locked for a moment: Load tries again
            }
        }

        // Set when the existing config could not be read: a copy kept for the user (null if none could be made)
        public static string? RecoveredBackupPath { get; private set; }
        // Unreadable config that could not be backed up either: Save must not overwrite the only copy of it
        public static bool IsSaveBlocked { get; private set; }

        public static AppConfig Load()
        {
            string path = GetConfigPath();
            if (File.Exists(path))
            {
                Exception? error = null;
                // A config that is momentarily locked (antivirus, cloud sync) is retried before giving up on it
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    try
                    {
                        string json = File.ReadAllText(path);
                        var cfg = JsonSerializer.Deserialize<AppConfig>(json, new JsonSerializerOptions
                        {
                            PropertyNameCaseInsensitive = true,
                            ReadCommentHandling = JsonCommentHandling.Skip
                        });
                        if (cfg == null) throw new JsonException("Config file contains null.");

                        cfg.Desktop ??= new DesktopConfig();
                        cfg.Games = cfg.Games;
                        return cfg;
                    }
                    catch (IOException ex)
                    {
                        error = ex;
                        System.Threading.Thread.Sleep(150);
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                        break;
                    }
                }

                // Starting from defaults is fine, but the next Save would silently replace every game profile:
                // keep a copy of the unreadable file first, and refuse to save over it if no copy could be made.
                Program.Log($"ConfigManager: cannot read '{path}': {error?.Message}");
                try
                {
                    string backup = $"{path}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.bak";
                    File.Copy(path, backup, overwrite: true);
                    RecoveredBackupPath = backup;
                    Program.Log($"ConfigManager: unreadable config backed up to '{backup}', starting from defaults.");
                }
                catch (Exception ex)
                {
                    IsSaveBlocked = true;
                    Program.Log($"ConfigManager: backup failed ({ex.Message}) -> saving disabled for this session to keep the original file.");
                }
            }

            var defaultCfg = new AppConfig();
            defaultCfg.Desktop.Vibrance = 50;
            defaultCfg.Autostart = false;
            return defaultCfg;
        }

        // False = nothing was written
        public static bool Save(AppConfig cfg)
        {
            if (IsSaveBlocked)
            {
                Program.Log("ConfigManager: save skipped (original config could not be read or backed up).");
                return false;
            }

            try
            {
                string path = GetConfigPath();
                string dir = Path.GetDirectoryName(path)!;
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                var opts = new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                };
                string json = JsonSerializer.Serialize(cfg, opts);
                string tmpPath = path + ".tmp";
                File.WriteAllText(tmpPath, json);
                for (int attempt = 1; ; attempt++)
                {
                    try
                    {
                        File.Move(tmpPath, path, overwrite: true);
                        return true;
                    }
                    catch (Exception) when (attempt < 3)
                    {
                        // Antivirus or a backup tool may hold the file for a moment
                        Thread.Sleep(50);
                    }
                }
            }
            catch (Exception ex)
            {
                Program.Log($"Failed to save config: {ex.Message}");
                System.Diagnostics.Debug.WriteLine($"Failed to save config: {ex.Message}");
                return false;
            }
        }
    }
}
