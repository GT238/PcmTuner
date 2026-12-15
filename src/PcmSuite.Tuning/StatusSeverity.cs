namespace PcmSuite.Tune;

/// <summary>How a line of the status bar should look: plain, something to look at, or something that went wrong.</summary>
public enum StatusKind
{
    Plain,
    Warning,
    Error,
}

/// <summary>
/// Works out from the wording of a status line whether it is a warning or an error, so those stand out from the plain progress messages.
/// The status text is free text written all over the Tuner, so this goes by the words, and anything it does not recognise is plain.
/// </summary>
public static class StatusSeverity
{
    private static readonly string[] ErrorWords =
    {
        "failed", "could not", "cannot", "can not", "not saved", "refused", "do not flash", "not valid", "no xdf found", "error",
    };

    private static readonly string[] WarningWords =
    {
        "warning", "review before", "not offered", "no signature library", "not stock", "unsaved", "not saved yet",
    };

    public static StatusKind Classify(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return StatusKind.Plain;
        }

        // "(not saved yet)" is only a reminder that an edit is pending, not a failure.
        string text = status.Replace("(not saved yet)", string.Empty, StringComparison.OrdinalIgnoreCase);
        if (ErrorWords.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase)))
        {
            return StatusKind.Error;
        }

        return WarningWords.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase)) && !status.StartsWith("Modified:", StringComparison.Ordinal)
            ? StatusKind.Warning
            : StatusKind.Plain;
    }
}
