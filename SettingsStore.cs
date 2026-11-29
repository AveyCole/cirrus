using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace Cirrus
{
    public class AppSettings
    {
        public bool UseFahrenheit { get; set; } = true;
        public bool AutoLocation { get; set; } = true;
        public GeoLocation SelectedLocation { get; set; }
        public List<GeoLocation> SavedLocations { get; set; } = new List<GeoLocation>();
        public bool MusicEnabled { get; set; } = true;
        public float MusicVolume { get; set; } = 0.55f;
        public int WindowWidth { get; set; } = 1120;
        public int WindowHeight { get; set; } = 740;
    }

    public static class SettingsStore
    {
        private static readonly string FolderPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "CirrusWeather");
        private static readonly string FilePath = Path.Combine(FolderPath, "settings.json");

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var json = File.ReadAllText(FilePath);
                    var serializer = new JavaScriptSerializer();
                    var loaded = serializer.Deserialize<AppSettings>(json);
                    if (loaded != null)
                    {
                        if (loaded.SavedLocations == null)
                            loaded.SavedLocations = new List<GeoLocation>();
                        if (loaded.MusicVolume < 0f || loaded.MusicVolume > 1f)
                            loaded.MusicVolume = 0.55f;
                        if (loaded.WindowWidth < 540 || loaded.WindowWidth > 3840)
                            loaded.WindowWidth = 1120;
                        if (loaded.WindowHeight < 620 || loaded.WindowHeight > 2160)
                            loaded.WindowHeight = 740;
                        return loaded;
                    }
                }
            }
            catch
            {
            }
            return new AppSettings();
        }

        public static void Save(AppSettings settings)
        {
            try
            {
                Directory.CreateDirectory(FolderPath);
                var serializer = new JavaScriptSerializer();
                var json = serializer.Serialize(settings);
                File.WriteAllText(FilePath, json);
            }
            catch
            {
            }
        }
    }
}
