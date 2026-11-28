namespace PcmSuite.TuneCheck;

/// <summary>Loads the stock BINs a tune is compared with.</summary>
public static class StockRefs
{
    /// <summary>
    /// The BINs among <paramref name="pathsOrFolders"/> (a folder is searched, subfolders too) that are exactly <paramref name="size"/> bytes long.
    /// A file that cannot be read is skipped. <paramref name="exclude"/> is left out (the BIN being checked, when it is itself a file there).
    /// </summary>
    public static List<StockRef> Load(IEnumerable<string> pathsOrFolders, int size, string? exclude = null)
    {
        List<StockRef> found = new();
        string? skip = exclude == null ? null : Path.GetFullPath(exclude);
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (string p in pathsOrFolders)
        {
            IEnumerable<string> files;
            try
            {
                files = Directory.Exists(p)
                    ? Directory.EnumerateFiles(p, "*.bin", SearchOption.AllDirectories).ToList()
                    : File.Exists(p) ? new[] { p } : Array.Empty<string>();
            }
            catch (Exception)
            {
                continue;   // an unreadable folder: whatever else was given still counts
            }

            foreach (string f in files)
            {
                try
                {
                    string full = Path.GetFullPath(f);
                    if (!seen.Add(full) || (skip != null && string.Equals(full, skip, StringComparison.OrdinalIgnoreCase)) || new FileInfo(full).Length != size)
                    {
                        continue;
                    }

                    found.Add(new StockRef(Path.GetFileName(full), File.ReadAllBytes(full)));
                }
                catch (Exception)
                {
                    // Unreadable: skipped.
                }
            }
        }

        return found;
    }
}
