using PcmSuite.Base.UI.Services;

namespace PcmSuite.Hammer.UI.Services;

/// <summary>PCM Hammer's own help page (read from PCM Hammer's sources, not copied) as a part of the Help window. Called by <see cref="HammerHost"/>; adds the part once.</summary>
internal static class HammerHelp
{
    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        HelpCatalog.Add(new HelpPart("The Flasher", Read));
    }

    private static string Read()
    {
        using var stream = Avalonia.Platform.AssetLoader.Open(new Uri("avares://PCMHammerAvalonia/help.html"));
        using var reader = new StreamReader(stream);
        return SimpleHtml.ToMarkdown(reader.ReadToEnd());
    }
}
