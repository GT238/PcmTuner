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

        /// <summary>The catalogue's index.json that the person has chosen to trust. Empty until they add one: the Tuner ships with no catalogue address, so it is never responsible for what a catalogue holds. Only https (or a loopback address) is accepted.</summary>
        public string CatalogueUrl { get; set; } = "";

        /// <summary>The folder of the Tuning Files segment library that the "Build a BIN from a Segment Library" window last used (a copy on disk; nothing is downloaded).</summary>
        public string SegmentLibraryFolder { get; set; } = "";

        // Earlier versions saved this address as a built-in default. It was never the person's own choice, so it is cleared.
        private const string FormerDefaultCatalogueUrl = "https://gt238.github.io/Tuning-Files/catalog/index.json";

        private static string FilePath =>
            Path.Combine(AppPaths.DataFolder, "settings.json");

        public static AppSettings Load() => LoadFrom(FilePath);

        /// <summary>Reads the settings from a given file (the tests use it); a missing or unreadable file gives the defaults.</summary>
        public static AppSettings LoadFrom(string filePath)
        {
            try
            {
                if (File.Exists(filePath))
                {
                    var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(filePath)) ?? new AppSettings();
                    if (string.Equals(loaded.CatalogueUrl, FormerDefaultCatalogueUrl, StringComparison.OrdinalIgnoreCase))
                    {
                        loaded.CatalogueUrl = "";
                        loaded.UseCatalogue = false;
                    }

                    return loaded;
                }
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
