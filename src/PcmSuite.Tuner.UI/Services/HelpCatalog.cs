using PCMLoggerAvalonia.Controls;

namespace PcmSuite.Tuner.UI.Services;

/// <summary>One part of the manual: a module's own chapter, kept with that module.</summary>
public sealed record HelpPart(string Title, Func<string> ReadMarkdown);

/// <summary>
/// The parts of the manual the Help window shows, one tab each. The Tuner brings its own part and the Logger's. A host that
/// carries more modules (the PcmSuite, with the flasher) adds that module's part before the window opens, so each module's
/// text lives in one place and a host only chooses which parts to show.
/// </summary>
public static class HelpCatalog
{
    private static readonly List<HelpPart> Parts = new()
    {
        new HelpPart("The Tuner", ReadTunerManual),
        new HelpPart("The Logger", HelpView.ReadManual),
    };

    public static IReadOnlyList<HelpPart> All => Parts;

    /// <summary>Adds a part for another module. <paramref name="index"/> 0 puts it first.</summary>
    public static void Add(HelpPart part, int? index = null)
    {
        if (index is { } i) Parts.Insert(Math.Clamp(i, 0, Parts.Count), part);
        else Parts.Add(part);
    }

    private static string ReadTunerManual()
    {
        using var stream = Avalonia.Platform.AssetLoader.Open(new Uri("avares://PcmSuite.Tuner.UI/Assets/tuner-help.md"));
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
