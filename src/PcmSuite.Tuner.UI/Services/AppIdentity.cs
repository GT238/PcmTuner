namespace PcmSuite.Tuner.UI.Services;

/// <summary>What the program calls itself in its window title, its header and the About box. The host sets it before the first window opens ("PcmTuner" on its own, "PcmSuite" in the suite).</summary>
public static class AppIdentity
{
    public static string Name { get; set; } = "PcmTuner";

    public static string NameUpper => Name.ToUpperInvariant();
}
