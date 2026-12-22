using PcmSuite.Tune;

namespace PcmSuite.Tuner.UI.Services;

/// <summary>
/// Pins and tags (Done, Needs Work, WOT, Review, Skip) on tables, by table name, so they apply to every BIN.
/// Kept in this app's own tuning-meta.json (the Tuner data folder), separate from PcmTuner's.
/// </summary>
public static class TableMeta
{
    private static TuneNotesStore? _store;
    private static TuneNotesStore Store => _store ??= new TuneNotesStore(System.IO.Path.Combine(TunerPaths.DataFolder, "tuning-meta.json"));

    /// <summary>The tags that can be set; "(none)" clears one.</summary>
    public static IReadOnlyList<string> Tags { get; } = TuneNotesStore.AllTags;

    public static IReadOnlyList<string> FilterChoices { get; } =
        new[] { "All tags" }.Concat(TuneNotesStore.AllTags.Skip(1)).ToArray();

    public static bool IsPinned(string table)
    {
        try { return Store.IsPinned(table); } catch { return false; }
    }

    public static void SetPinned(string table, bool pinned)
    {
        try { Store.SetPinned(table, pinned); } catch { /* a file that cannot be written must not stop editing */ }
    }

    public static string GetTag(string table)
    {
        try { return Store.GetTag(table); } catch { return ""; }
    }

    public static void SetTag(string table, string tag)
    {
        try { Store.SetTag(table, tag); } catch { }
    }
}
