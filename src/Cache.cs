using System;
using System.IO;
using System.Text.Json;

namespace SysSpecs
{
    /// <summary>
    /// Portable storage: ".cache" folder next to SysSpecs.exe.
    /// Falls back to %LOCALAPPDATA%\SysSpecs\.cache when the exe folder is read-only.
    /// </summary>
    public static class AppCache
    {
        static string _dir;
        static readonly JsonSerializerOptions Json = new JsonSerializerOptions { WriteIndented = true };

        public static string Dir
        {
            get
            {
                if (_dir != null) return _dir;
                string exeDir = Path.GetDirectoryName(Environment.ProcessPath ?? AppContext.BaseDirectory);
                string local = Path.Combine(exeDir, ".cache");
                try
                {
                    Directory.CreateDirectory(local);
                    string probe = Path.Combine(local, ".write-test");
                    File.WriteAllText(probe, "");
                    File.Delete(probe);
                    _dir = local;
                }
                catch
                {
                    _dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SysSpecs", ".cache");
                    try { Directory.CreateDirectory(_dir); } catch { }
                }
                return _dir;
            }
        }

        static string Path_(string name) => Path.Combine(Dir, name);

        public static CacheFile LoadHardware()
        {
            try
            {
                string p = Path_("hardware.json");
                return File.Exists(p) ? JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(p)) : null;
            }
            catch { return null; }
        }

        public static void SaveHardware(CacheFile data)
        {
            try { File.WriteAllText(Path_("hardware.json"), JsonSerializer.Serialize(data, Json)); }
            catch { }
        }

        public static Settings LoadSettings()
        {
            try
            {
                string p = Path_("settings.json");
                return File.Exists(p) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(p)) ?? new Settings() : new Settings();
            }
            catch { return new Settings(); }
        }

        public static void SaveSettings(Settings s)
        {
            try { File.WriteAllText(Path_("settings.json"), JsonSerializer.Serialize(s, Json)); }
            catch { }
        }
    }
}
