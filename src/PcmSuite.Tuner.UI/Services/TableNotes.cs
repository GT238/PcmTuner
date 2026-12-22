using PcmSuite.Tune;

namespace PcmSuite.Tuner.UI.Services;

/// <summary>
/// Your own notes on a table, kept per BIN file name in the Tuner data folder\table-notes.json.
/// Nothing here goes into the BIN or the XDF. (PcmTuner's notes store, in its own file.)
/// </summary>
public static class TableNotes
{
    private static TuneNotesStore? _store;

    private static TuneNotesStore? _projectStore;

    /// <summary>The notes in use: the open project's own notes file, otherwise the app-wide one.</summary>
    private static TuneNotesStore Active => _projectStore ?? Store;

    /// <summary>
    /// Keeps notes in the open project's own notes.json (so they travel with the project), or back in the app-wide file when no project is open.
    /// Once per project, notes already written for its BINs in the app-wide file are copied in; nothing is removed from there.
    /// </summary>
    public static void UseProject(PcmSuite.Tuning.Core.Models.ProjectInfo? project)
    {
        try
        {
            _projectStore = project is null ? null : new TuneNotesStore(project.NotesFile, keyByFileName: true);
            if (project is null || project.NotesImported || _projectStore is null) return;
            var names = new HashSet<string>(
                System.IO.Directory.GetFiles(project.ProjectFolder, "*.bin", System.IO.SearchOption.AllDirectories).Select(System.IO.Path.GetFileName)!,
                StringComparer.OrdinalIgnoreCase);
            _projectStore.AddNotesIfMissing(Store.AllNotes().Where(n => names.Contains(n.Bin)));
            project.NotesImported = true;
            project.Save();
        }
        catch { /* notes are a convenience; a folder that cannot be read must not stop the project opening */ }
    }

    /// <summary>Notes follow a BIN that is saved under a new name.</summary>
    public static void Copy(string fromPath, string toPath)
    {
        try { Active.CopyNotes(fromPath, toPath); } catch { }
    }

    private static TuneNotesStore Store => _store ??= new TuneNotesStore(
        System.IO.Path.Combine(TunerPaths.DataFolder, "table-notes.json"),
        keyByFileName: true);

    public static string Get(string? binPath, string table)
    {
        try { return Active.GetNote(binPath, table); } catch { return ""; }
    }

    /// <summary>Every note kept for a BIN: table name and text.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> For(string? binPath)
    {
        try { return Active.NotesFor(binPath); } catch { return Array.Empty<KeyValuePair<string, string>>(); }
    }

    public static void Set(string? binPath, string table, string text)
    {
        try { Active.SetNote(binPath, table, text); } catch { /* a notes file that cannot be written must not stop editing */ }
    }
}
