namespace PcmSuite.Tuner.UI.Services;

/// <summary>What the program calls itself in its window title, its header and the About box. The host sets it before the first window opens ("PcmTuner" on its own, "PcmSuite" in the suite).</summary>
public static class AppIdentity
{
    public static string Name { get; set; } = "PcmTuner";

    public static string NameUpper => Name.ToUpperInvariant();

    /// <summary>True once the host can read or write a PCM's flash. Neither host can yet, so those buttons and menu items are greyed out.</summary>
    public static bool CanFlash { get; set; }

    /// <summary>The tool tip on the greyed-out read and write commands.</summary>
    public static string FlashHint => Name == "PcmSuite"
        ? "Reading and writing the PCM is not built into PcmSuite yet. Use PCM Hammer for now."
        : "Reading and writing the PCM is available only in the standalone PCM Hammer or in PcmSuite.";
}
