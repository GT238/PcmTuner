namespace PcmSuite.Tuning.Core.Models;

/// <summary>
/// Where the person keeps their XDF files. By default the "XDFs" folder inside the projects folder; the person can point the Tuner at
/// any other folder (for example the one where all their XDFs already live). Auto-detect looks there, "Open XDF" starts there, a
/// downloaded XDF is saved there, and "Save as my definition" writes there. Like <see cref="ProjectsLocation"/> the choice is kept
/// in its own small file, not in <see cref="AppSettings"/>, which a view model writes back whole.
/// </summary>
public static class XdfLocation
{
    private const string FileName = "xdf-folder.txt";

    /// <summary>The standard place: "XDFs" inside the projects folder.</summary>
    public static string Standard => Path.Combine(ProjectsLocation.Root, "XDFs");

    /// <summary>The folder chosen by the person, or null for <see cref="Standard"/>.</summary>
    public static string? Chosen
    {
        get
        {
            try
            {
                string file = Path.Combine(AppPaths.DataFolder, FileName);
                string text = File.Exists(file) ? File.ReadAllText(file).Trim() : string.Empty;
                return text.Length > 0 ? text : null;
            }
            catch
            {
                return null;    // unreadable: the standard place
            }
        }
    }

    /// <summary>The XDF folder in use: the chosen one, else the standard one.</summary>
    public static string Folder => Chosen ?? Standard;

    /// <summary>Use <paramref name="folder"/> from now on (null or empty: back to the standard place). The folder is created if missing.</summary>
    public static void Choose(string? folder)
    {
        string file = Path.Combine(AppPaths.DataFolder, FileName);
        string? choice = string.IsNullOrWhiteSpace(folder) ? null : Path.GetFullPath(folder.Trim());

        if (choice == null || string.Equals(choice, Path.GetFullPath(Standard), StringComparison.OrdinalIgnoreCase))
        {
            if (File.Exists(file))
            {
                File.Delete(file);
            }

            return;
        }

        Directory.CreateDirectory(choice);
        Directory.CreateDirectory(AppPaths.DataFolder);
        File.WriteAllText(file, choice);
    }
}
