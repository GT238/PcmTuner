using System.Text.RegularExpressions;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tuner.UI.Services;

/// <summary>
/// Vehicle projects, on PcmTuner's own <see cref="ProjectInfo"/> (a folder per vehicle with project.json, reads, edits, logs), so
/// a project made in either app opens in the other.
/// </summary>
public static class ProjectTools
{
    /// <summary>Makes the project's folder (named from its name, made unique if needed) and its project.json.</summary>
    public static ProjectInfo Create(ProjectInfo draft, string? startBin = null)
    {
        var baseName = ProjectInfo.SafeFolderName(draft.DisplayName);
        if (baseName.Length == 0) baseName = "Project";
        var folder = Path.Combine(ProjectInfo.DefaultProjectsRoot, baseName);
        for (var n = 2; Directory.Exists(folder); n++)
            folder = Path.Combine(ProjectInfo.DefaultProjectsRoot, baseName + "_" + n);

        draft.ProjectFolder = folder;
        draft.Created = DateTime.Now;
        draft.EnsureFolders();

        // A BIN to start from is copied into reads as the untouched base; the original stays where it was.
        if (startBin != null && File.Exists(startBin))
        {
            var copy = ProjectInfo.CopyIn(startBin, draft.ReadsFolder);
            draft.BaseBinName = Path.GetRelativePath(folder, copy);
            draft.LastBinName = draft.BaseBinName;
        }
        draft.Save();
        return draft;
    }

    /// <summary>Makes an existing folder into a project, leaving its files where they are.</summary>
    public static ProjectInfo Adopt(string folder)
    {
        var project = new ProjectInfo
        {
            Name = Path.GetFileName(folder.TrimEnd('\\', '/')).Replace('_', ' ').Trim(),
            ProjectFolder = folder,
        };
        project.EnsureFolders();
        project.Save();
        return project;
    }

    /// <summary>The file name Save As should suggest: the project's name and the next free version number.</summary>
    public static string SuggestedSaveName(ProjectInfo? project, string? currentBin)
    {
        var stem = Path.GetFileNameWithoutExtension(currentBin ?? "tune");
        stem = Regex.Replace(stem, @"(_v\d+|_edit)+$", "", RegexOptions.IgnoreCase);
        if (project is null) return stem + "_edit.bin";

        stem = ProjectInfo.SafeFolderName(project.DisplayName);
        var next = 1;
        try
        {
            foreach (var file in Directory.GetFiles(project.EditsFolder, "*.bin"))
            {
                var m = Regex.Match(Path.GetFileNameWithoutExtension(file), "^" + Regex.Escape(stem) + @"_v(\d+)$", RegexOptions.IgnoreCase);
                if (m.Success && int.TryParse(m.Groups[1].Value, out var v)) next = Math.Max(next, v + 1);
            }
        }
        catch { /* the first version name is still a fine suggestion */ }
        return $"{stem}_v{next}.bin";
    }
}
