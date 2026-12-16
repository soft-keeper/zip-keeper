using System;
using System.IO;
using System.Text;
using System.Text.Json;

namespace ZipKeeper.Services
{
    public sealed class AppSettings
    {
        public bool OpenFolderAfterExtract { get; set; }
        public bool ConfirmBeforeDelete { get; set; } = true;
        public bool RestoreLastLocation { get; set; } = true;
        public bool RecursiveSearch { get; set; }
        public bool CaseSensitiveSearch { get; set; }
        public string? LastArchivePath { get; set; }
    }

    public static class SettingsService
    {
        private static readonly object Gate = new object();
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
        };

        public static string SettingsDirectory =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ZipKeeper");

        public static string SettingsPath => Path.Combine(SettingsDirectory, "settings.json");

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var json = File.ReadAllText(SettingsPath, Encoding.UTF8);
                    var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                    if (settings != null) return settings;
                }
            }
            catch
            {
                // Corrupt or inaccessible settings should never block the application.
            }
            return new AppSettings();
        }

        public static void Save(AppSettings settings)
        {
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(SettingsDirectory);
                    var json = JsonSerializer.Serialize(settings, JsonOptions);
                    File.WriteAllText(SettingsPath, json, new UTF8Encoding(false));
                }
            }
            catch
            {
                // Saving preferences is best-effort.
            }
        }
    }
}
