namespace PcmSuite.Tuning.Core.Models
{
    /// <summary>
    /// Where a file the Tuner writes must never go: into a clone of the Tuning Files archive (or the Tuner's own cache of it). The archive holds
    /// known-good files only; a tune saved there by accident would be published with the next update. A file picker lets a person go anywhere,
    /// so this is checked on the chosen path, not only by choosing a better starting folder.
    /// </summary>
    public static class SaveLocation
    {
        /// <summary>Where Save As starts outside a project: a folder of its own, created when needed.</summary>
        public static string DefaultFolder()
        {
            string folder = Path.Combine(AppPaths.DocumentsFolder, "PcmSuite Tuner Saves");
            try
            {
                Directory.CreateDirectory(folder);
            }
            catch (Exception)
            {
                // The picker then starts where the system puts it.
            }

            return folder;
        }

        /// <summary>The reason a file must not be written to this path, or null when it may be.</summary>
        public static string? WhyNot(string? path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            if (AppPaths.IsInside(path, Path.Combine(AppPaths.DataFolder, "catalogue")))
            {
                return "that folder is the Tuner's copy of the Tuning Files catalogue";
            }

            try
            {
                string? folder = Path.GetDirectoryName(Path.GetFullPath(path));
                while (!string.IsNullOrEmpty(folder))
                {
                    if (IsCatalogueRoot(folder))
                    {
                        return "that folder is inside a Tuning Files catalogue, which holds known-good files only";
                    }

                    folder = Path.GetDirectoryName(folder);
                }
            }
            catch (Exception)
            {
                // A path that cannot be examined is not blocked on a guess.
            }

            return null;
        }

        /// <summary>The top of the archive's repository: its generator and its metadata sit side by side with the files folder.</summary>
        private static bool IsCatalogueRoot(string folder) =>
            File.Exists(Path.Combine(folder, "build_catalog.py")) ||
            (File.Exists(Path.Combine(folder, "metadata.yaml")) && Directory.Exists(Path.Combine(folder, "files")));
    }
}
