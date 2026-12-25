using PcmSuite.Base.UI.Services;

namespace PcmSuite.Connection;

/// <summary>
/// PCM Hammer's credits page (read from PCM Hammer's own sources, not copied) as a section of the Credits window. Both the Logger and the flasher come from PCM Hammer,
/// so whichever of them a program hosts calls this; calling it more than once adds the section once.
/// </summary>
public static class PcmHammerCredits
{
    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        CreditsCatalog.Add(new CreditsPart("PCM Hammer and PCM Logger", Read));
    }

    private static string Read()
    {
        using var stream = Avalonia.Platform.AssetLoader.Open(new Uri("avares://PcmSuite.Connection/Credits/PcmHammer-credits.html"));
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
