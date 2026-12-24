using System;
using System.IO;
using PCMLoggerAvalonia.Controls;
using PcmSuite.Base.UI.Services;

namespace PCMLoggerAvalonia.Services;

/// <summary>
/// Adds the Logger's part of the Help and Credits windows to the Base's catalogues: the Logger's manual and PCM Hammer's credits page
/// (read from PCM Hammer's own sources, not copied). Every program that hosts the Logger calls this once. Safe to call more than once.
/// </summary>
public static class LoggerHelpAndCredits
{
    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        _registered = true;

        HelpCatalog.Add(new HelpPart("The Logger", HelpView.ReadManual));
        CreditsCatalog.Add(new CreditsPart("PCM Hammer and PCM Logger", ReadHammerCredits));
    }

    private static string ReadHammerCredits()
    {
        using var stream = Avalonia.Platform.AssetLoader.Open(new Uri("avares://PcmSuite.Tuning.Logger/Credits/PcmHammer-credits.html"));
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
