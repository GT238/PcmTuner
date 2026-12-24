using PcmSuite.Base.UI.Services;

namespace PcmSuite.Tuner.UI.Services;

/// <summary>
/// Adds the Tuner's part of the Help and Credits windows to the Base's catalogues: the Tuner's own manual and credits, the Logger's
/// part (the Tuner hosts the Logger, so it asks the Logger library to register it). Safe to call more than once.
/// </summary>
public static class TunerHelpAndCredits
{
    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        _registered = true;

        HelpCatalog.Add(new HelpPart("The Tuner", () => Read("Assets/tuner-help.md")));
        PCMLoggerAvalonia.Services.LoggerHelpAndCredits.Register();   // the Logger's manual and PCM Hammer's credits
        CreditsCatalog.Add(new CreditsPart("PcmTuner", () => Read("Credits/PcmTuner-credits.html")));
    }

    private static string Read(string path)
    {
        using var stream = Avalonia.Platform.AssetLoader.Open(new Uri($"avares://PcmSuite.Tuner.UI/{path}"));
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
