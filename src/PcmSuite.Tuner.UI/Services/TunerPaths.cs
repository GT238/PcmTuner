using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tuner.UI.Services;

/// <summary>
/// Where the Tuner screens keep their own files. The host (the standalone PcmTuner, the PcmSuite) may point these
/// somewhere else before the first window opens; otherwise the Tuner's usual folders are used (PCMTUNER_DATA and
/// PCMTUNER_DOCS still win for test runs when the host leaves them alone).
/// </summary>
public static class TunerPaths
{
    /// <summary>Settings, notes, tags and the recent-files list. Null means the usual folder. Kept in the Base UI (<see cref="PcmSuite.Base.UI.Services.AppFolders"/>), which the theme setting shares.</summary>
    public static string? DataFolderOverride
    {
        get => PcmSuite.Base.UI.Services.AppFolders.DataFolderOverride;
        set => PcmSuite.Base.UI.Services.AppFolders.DataFolderOverride = value;
    }

    /// <summary>Where live logs are saved. Null means "Live logs" inside the PcmTuner folder in Documents.</summary>
    public static string? LiveLogsFolderOverride { get; set; }

    public static string DataFolder => PcmSuite.Base.UI.Services.AppFolders.DataFolder;

    public static string LiveLogsFolder =>
        LiveLogsFolderOverride is { Length: > 0 } host ? host
        : System.IO.Path.Combine(AppPaths.DocumentsFolder, "PcmTuner", "Live logs");
}
