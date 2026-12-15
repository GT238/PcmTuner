using Xunit;

namespace PcmSuite.Tests;

/// <summary>Where the real BIN and XDF files live, and a way to skip tests when they are not there.</summary>
internal static class TestData
{
    /// <summary>Opening a BIN in a test must not teach the Tuner anything in the developer's own Documents folder (the trainer's tests call it directly).</summary>
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void NoLearning() => Environment.SetEnvironmentVariable("PCMTUNER_NO_LEARN", "1");

    /// <summary>The repository root: the folder above "tests" that holds PcmTuner.sln.</summary>
    public static string Root { get; } = FindRoot();

    public static string BinFolder => Environment.GetEnvironmentVariable("PCMTUNER_TEST_BIN") ?? Path.Combine(Root, "Bin");

    public static string XdfFolder => Environment.GetEnvironmentVariable("PCMTUNER_TEST_XDF") ?? Path.Combine(Root, "XDF");

    /// <summary>The projects folder name on this machine: the new one, or the old one until the Tuner has moved it.</summary>
    public static string RealProjectsFolderName =>
        Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PcmSuite Projects"))
        && !Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PcmTuner Projects"))
            ? "PcmSuite Projects" : "PcmTuner Projects";

    /// <summary>The Tuner's own XDF library, where the readable (unprotected) XDFs usually are.</summary>
    public static string XdfLibrary => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), RealProjectsFolderName, "XDFs");

    /// <summary>The first file in the Bin folder whose name matches the pattern, or null.</summary>
    public static string? Bin(string pattern) => First(BinFolder, pattern);

    public static string? Xdf(string pattern) => First(XdfFolder, pattern) ?? First(XdfLibrary, pattern);

    private static string? First(string folder, string pattern) =>
        Directory.Exists(folder)
            ? Directory.GetFiles(folder, pattern).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault()
            : null;

    private static string FindRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "PcmTuner.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? AppContext.BaseDirectory;
    }
}

/// <summary>A test that needs a real file: it shows as skipped, not passed, when the file is missing.</summary>
public sealed class RealBinFactAttribute : FactAttribute
{
    public RealBinFactAttribute(string binPattern)
    {
        if (TestData.Bin(binPattern) == null)
        {
            this.Skip = $"No BIN matching '{binPattern}' in {TestData.BinFolder}";
        }
    }
}

public sealed class RealXdfFactAttribute : FactAttribute
{
    public RealXdfFactAttribute(string xdfPattern)
    {
        if (TestData.Xdf(xdfPattern) == null)
        {
            this.Skip = $"No XDF matching '{xdfPattern}' in {TestData.XdfFolder}";
        }
    }
}
