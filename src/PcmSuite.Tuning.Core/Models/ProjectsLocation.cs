using System;
using System.IO;

namespace PcmSuite.Tuning.Core.Models
{
    /// <summary>
    /// Where the projects live: one folder that holds a folder per vehicle project, the shared XDF library and the Reference BINs
    /// folder. By default "PcmSuite Projects" in Documents; the user can choose another one (PcmSuite's Setup page), and the Tuner,
    /// on its own or in PcmSuite, then uses that. The choice is kept in its own small file beside the settings, not in
    /// <see cref="AppSettings"/>: a TuneViewModel holds its AppSettings in memory and writes them back whole, which would undo a
    /// folder chosen meanwhile.
    /// </summary>
    public static class ProjectsLocation
    {
        private const string FileName = "projects-folder.txt";

        // The chosen folder as last read, and the settings folder it was read from (tests point the settings folder elsewhere).
        private static string? cachedFor;
        private static string? cachedChoice;

        /// <summary>The standard place: "PcmSuite Projects" in Documents (PCMSUITE_DOCS overrides Documents).</summary>
        public static string Standard => Path.Combine(AppPaths.DocumentsFolder, "PcmSuite Projects");

        /// <summary>The folder chosen by the user, or null for <see cref="Standard"/>.</summary>
        public static string? Chosen
        {
            get
            {
                string settingsFolder = AppPaths.DataFolder;
                if (!string.Equals(cachedFor, settingsFolder, StringComparison.OrdinalIgnoreCase))
                {
                    cachedChoice = Read(settingsFolder);
                    cachedFor = settingsFolder;
                }

                return cachedChoice;
            }
        }

        /// <summary>The projects folder in use: the chosen one, else the standard one.</summary>
        public static string Root => Chosen ?? Standard;

        /// <summary>
        /// Use <paramref name="folder"/> from now on (null or empty: back to the standard place). The folder is created if missing.
        /// Projects already made stay where they are: they can still be opened from their folder.
        /// </summary>
        public static void Choose(string? folder)
        {
            string settingsFolder = AppPaths.DataFolder;
            string file = Path.Combine(settingsFolder, FileName);
            string? choice = string.IsNullOrWhiteSpace(folder) ? null : Path.GetFullPath(folder.Trim());

            if (choice == null || string.Equals(choice, Standard, StringComparison.OrdinalIgnoreCase))
            {
                if (File.Exists(file))
                {
                    File.Delete(file);
                }

                choice = null;
            }
            else
            {
                Directory.CreateDirectory(choice);
                Directory.CreateDirectory(settingsFolder);
                File.WriteAllText(file, choice);
            }

            cachedChoice = choice;
            cachedFor = settingsFolder;
        }

        private static string? Read(string settingsFolder)
        {
            try
            {
                string file = Path.Combine(settingsFolder, FileName);
                string text = File.Exists(file) ? File.ReadAllText(file).Trim() : string.Empty;
                return text.Length > 0 ? text : null;
            }
            catch
            {
                return null;    // unreadable: the standard place
            }
        }
    }
}
