using System;
using System.IO;
using System.Text.Json;

namespace PcmSuite.Tuning.Core.Models
{
    public class AppSettings
    {
        public string DefaultPort      { get; set; } = "COM3";
        public string DefaultBinFolder { get; set; } = "";

        /// <summary>The BIN files opened most recently, newest first.</summary>
        public System.Collections.Generic.List<string> RecentBins { get; set; } = new();

        /// <summary>The project folder that was open when the app last closed (opened again at the next start).</summary>
        public string LastProject { get; set; } = "";

        /// <summary>Let the Tuner learn how to find tables from the BINs it opens with a working XDF (kept in its own library, see docs/SEEKER.md).</summary>
        public bool LearnFromBins { get; set; } = true;

        /// <summary>
        /// Allow the Tuner to read the Tuning Files archive over the internet (the segment swap's "From the catalogue"). Off until the person
        /// switches it on; nothing else, except an XDF download the person starts, contacts the internet, and what is sent is only the address of a public file.
        /// </summary>
        public bool UseCatalogue { get; set; } = false;

        /// <summary>The archive's index.json. Only https (or a loopback address) is accepted.</summary>
        public string CatalogueUrl { get; set; } = "https://gt238.github.io/Tuning-Files/catalog/index.json";

        private static string FilePath =>
            Path.Combine(AppPaths.DataFolder, "settings.json");

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath))
                           ?? new AppSettings();
            }
            catch { }
            return new AppSettings();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.WriteAllText(FilePath,
                    JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }
    }
}
