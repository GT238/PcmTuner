using System;
using System.IO;

namespace PcmSuite.Tuning.Core.Models
{
    /// <summary>
    /// Earlier builds kept their files in folders named "PcmSuite ...". The Tuner now uses "PcmTuner ..." names. The first time it starts
    /// it moves the old folders to the new names (only when the new one does not exist yet, so nothing is ever merged or overwritten)
    /// and rewrites the folder paths kept in the settings so the recent files and the last project still open.
    /// A folder set by <c>PCMTUNER_DATA</c> or <c>PCMTUNER_DOCS</c> (test programs) is left alone.
    /// </summary>
    public static class LegacyFolders
    {
        private const string OldData = "PcmSuite";
        private const string NewData = "PcmTuner";

        /// <summary>Move the old folders to the new names. Never throws: a folder that cannot be moved is simply left where it is.</summary>
        public static void Migrate()
        {
            try
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                Migrate(appData, docs,
                    Environment.GetEnvironmentVariable("PCMTUNER_DATA") is { Length: > 0 },
                    Environment.GetEnvironmentVariable("PCMTUNER_DOCS") is { Length: > 0 });
            }
            catch (Exception)
            {
                // Starting the program matters more than tidying its folders.
            }
        }

        /// <summary>The same, with the two parent folders given (for tests).</summary>
        public static void Migrate(string appData, string docs, bool dataOverridden = false, bool docsOverridden = false)
        {
            var moved = new System.Collections.Generic.List<(string From, string To)>();

            if (!dataOverridden)
            {
                Move(Path.Combine(appData, OldData), Path.Combine(appData, NewData), moved);
            }

            if (!docsOverridden)
            {
                Move(Path.Combine(docs, "PcmSuite Projects"), Path.Combine(docs, "PcmTuner Projects"), moved);
                Move(Path.Combine(docs, "PcmSuite Tuner Saves"), Path.Combine(docs, "PcmTuner Saves"), moved);
                Move(Path.Combine(docs, OldData, "Profiles"), Path.Combine(docs, NewData, "Profiles"), moved);
            }

            if (moved.Count > 0 && !dataOverridden)
            {
                string data = Path.Combine(appData, NewData);
                Rewrite(Path.Combine(data, "settings.json"), moved);
                Rewrite(Path.Combine(data, "projects-folder.txt"), moved);
            }
        }

        private static void Move(string from, string to, System.Collections.Generic.List<(string From, string To)> moved)
        {
            try
            {
                if (!Directory.Exists(from) || Directory.Exists(to) || File.Exists(to))
                {
                    return;
                }

                string? parent = Path.GetDirectoryName(to);
                if (parent != null)
                {
                    Directory.CreateDirectory(parent);
                }

                Directory.Move(from, to);
                moved.Add((from, to));
            }
            catch (Exception)
            {
                // Left where it was (in use, or no permission); the program carries on with the new, empty folder.
            }
        }

        // Folder paths are stored as text (JSON escapes each backslash), so replace the old prefix in both spellings.
        private static void Rewrite(string file, System.Collections.Generic.List<(string From, string To)> moved)
        {
            try
            {
                if (!File.Exists(file))
                {
                    return;
                }

                string text = File.ReadAllText(file);
                string original = text;
                foreach ((string from, string to) in moved)
                {
                    text = text.Replace(from, to, StringComparison.OrdinalIgnoreCase);
                    text = text.Replace(from.Replace("\\", "\\\\"), to.Replace("\\", "\\\\"), StringComparison.OrdinalIgnoreCase);
                }

                if (text != original)
                {
                    File.WriteAllText(file, text);
                }
            }
            catch (Exception)
            {
            }
        }
    }
}
