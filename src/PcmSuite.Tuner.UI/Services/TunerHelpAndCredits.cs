using PCMLoggerAvalonia.Controls;
using PcmSuite.Base.UI.Services;

namespace PcmSuite.Tuner.UI.Services;

/// <summary>
/// Adds the Tuner's part of the Help and Credits windows to the Base's catalogues: the Tuner's own manual and credits, the Logger's
/// manual (the Tuner hosts the Logger), and PCM Hammer's credits (read from PCM Hammer's own page). Safe to call more than once.
/// </summary>
public static class TunerHelpAndCredits
{
    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        _registered = true;

        HelpCatalog.Add(new HelpPart("The Tuner", () => Read("Assets/tuner-help.md")));
        HelpCatalog.Add(new HelpPart("The Logger", HelpView.ReadManual));
        CreditsCatalog.Add(new CreditsPart("PCM Hammer and PCM Logger", () => Read("Credits/PcmHammer-credits.html")));
        CreditsCatalog.Add(new CreditsPart("PcmTuner", () => Read("Credits/PcmTuner-credits.html")));
    }

    private static string Read(string path)
    {
        using var stream = Avalonia.Platform.AssetLoader.Open(new Uri($"avares://PcmSuite.Tuner.UI/{path}"));
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
