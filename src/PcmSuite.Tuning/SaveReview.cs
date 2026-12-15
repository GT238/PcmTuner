using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tune;

/// <summary>How serious a finding of the check before a BIN is saved is.</summary>
public enum ReviewLevel
{
    /// <summary>Said for information; nothing to do.</summary>
    Info,

    /// <summary>A person has to look before the file is used.</summary>
    Review,

    /// <summary>The file is saved, but it is not offered for flashing.</summary>
    Stop,
}

public sealed record ReviewFinding(ReviewLevel Level, string Text);

/// <summary>What the checks before saving found.</summary>
public sealed class SaveReviewResult
{
    public List<ReviewFinding> Findings { get; } = new();

    public int ChangedBytes { get; set; }

    public List<string> ChangedTables { get; } = new();

    public ReviewLevel Level => this.Findings.Count == 0 ? ReviewLevel.Info : this.Findings.Max(f => f.Level);

    /// <summary>True when the file must not be offered for flashing.</summary>
    public bool Blocked => this.Level == ReviewLevel.Stop;

    public void Add(ReviewLevel level, string text) => this.Findings.Add(new ReviewFinding(level, text));

    public string Headline => this.Level switch
    {
        ReviewLevel.Stop => "DO NOT FLASH this file: " + this.Findings.First(f => f.Level == ReviewLevel.Stop).Text,
        ReviewLevel.Review => $"Review before use: {this.Findings.Count(f => f.Level == ReviewLevel.Review)} thing(s) to look at.",
        _ => this.ChangedBytes == 0 ? "Nothing was changed from the BIN as opened." : "No problems found.",
    };

    /// <summary>The findings as plain text, for the change log and the details pane.</summary>
    public string Describe() => string.Join(Environment.NewLine, this.Findings.Select(f => (f.Level switch
    {
        ReviewLevel.Stop => "STOP   ",
        ReviewLevel.Review => "REVIEW ",
        _ => "info   ",
    }) + f.Text));
}

/// <summary>
/// The checks made when a BIN is saved, so a file that should not be used on a car is said to be so before it leaves the Tuner.
/// It compares the edited image with the BIN as it was opened. Everything runs on this machine, from the BIN and its definition alone.
/// </summary>
public static class SaveReview
{
    /// <summary>The calibration area of a P01/P59 image: a tune changes this and nothing else.</summary>
    public const int CalibrationAreaStart = 0x4000;
    public const int CalibrationAreaEnd = 0x20000;

    /// <summary>The identity block (VIN, seed and key, hardware number, serial, calibration id) of a P01/P59 image.</summary>
    private const int IdentityStart = 0x4000;
    private const int IdentityEnd = 0x8000;

    private const double LargeIncreaseFactor = 3.0;
    private const int MaxCellsCompared = 4096;
    private const int MaxListed = 10;

    /// <param name="opened">The BIN as it was opened.</param>
    /// <param name="edited">The BIN with the user's edits, before any checksum was corrected.</param>
    /// <param name="checksums">The result of correcting and validating a copy of <paramref name="edited"/>.</param>
    /// <param name="gm">GM's CVN check of that corrected copy, or null.</param>
    /// <param name="definition">The definition checked against the BIN's code, or null when no signature library applies to this BIN.</param>
    public static SaveReviewResult Run(
        byte[] opened,
        byte[] edited,
        IReadOnlyList<TableDefinition> tables,
        ChecksumReport checksums,
        CvnReport? gm,
        DefinitionCheckResult? definition)
    {
        SaveReviewResult result = new();

        if (opened.Length != edited.Length)
        {
            result.Add(ReviewLevel.Stop, $"The size changed from {opened.Length:N0} to {edited.Length:N0} bytes.");
            return result;
        }

        bool[] changed = new bool[edited.Length];
        for (int i = 0; i < changed.Length; i++)
        {
            changed[i] = opened[i] != edited[i];
        }

        bool p01p59 = ChecksumService.IsP01P59(edited);
        result.ChangedBytes = changed.Count(c => c);

        if (!checksums.Valid)
        {
            result.Add(ReviewLevel.Stop, "The checksums are not valid, so PCMHammer would refuse this file. " + checksums.Summary);
        }

        if (result.ChangedBytes == 0)
        {
            result.Add(ReviewLevel.Info, "Nothing was changed from the BIN as opened.");
            AddGm(result, gm);
            return result;
        }

        // The OS code must be untouched.
        if (p01p59)
        {
            List<(int Start, int End)> outside = Runs(changed, i => i < CalibrationAreaStart || i >= CalibrationAreaEnd);
            if (outside.Count > 0)
            {
                result.Add(ReviewLevel.Stop, $"The operating system code was changed: {outside.Sum(r => r.End - r.Start + 1):N0} byte(s) outside the calibration area " +
                                             $"(0x{CalibrationAreaStart:X}-0x{CalibrationAreaEnd - 1:X}), at {Describe(outside)}. A tune changes calibration data only.");
            }

            List<(int Start, int End)> identity = Runs(changed, i => i >= IdentityStart && i < IdentityEnd);
            if (identity.Count > 0)
            {
                result.Add(ReviewLevel.Review, $"The identity block (VIN, serial, calibration id) was changed, at {Describe(identity)}. " +
                                               "A tune keeps these; changing them makes the file say it belongs to a different car.");
            }
        }

        // Which tables the edits are in, and whether the code of the BIN agrees with where the definition puts them.
        bool[] covered = new bool[edited.Length];
        List<TableDefinition> touched = new();
        foreach (TableDefinition t in tables)
        {
            (int start, int end) = t.Extent();
            if (start < 0 || end > edited.Length || end <= start)
            {
                continue;
            }

            bool any = false;
            for (int i = start; i < end; i++)
            {
                covered[i] = true;
                any |= changed[i];
            }

            if (any)
            {
                touched.Add(t);
                result.ChangedTables.Add(t.Name);
            }
        }

        List<(int Start, int End)> loose = Runs(changed, i => !covered[i]);
        if (loose.Count > 0)
        {
            result.Add(ReviewLevel.Review, $"{loose.Sum(r => r.End - r.Start + 1):N0} changed byte(s) are not part of any table in the definition, at {Describe(loose)}. " +
                                           "Something outside the documented tables was edited.");
        }

        result.Add(ReviewLevel.Info, $"{touched.Count:N0} table(s) changed, {result.ChangedBytes:N0} byte(s) in all.");

        if (touched.Count > 0)
        {
            AddPlacement(result, touched, definition);
            AddValueJumps(result, touched, opened, edited);
        }

        AddGm(result, gm);
        return result;
    }

    private static void AddPlacement(SaveReviewResult result, List<TableDefinition> touched, DefinitionCheckResult? definition)
    {
        if (definition == null)
        {
            result.Add(ReviewLevel.Review, "No signature library applies to a BIN of this size, so it could not be checked that the edited tables are where the code of this BIN uses them. " +
                                           "Do not trust the addresses of a definition made for another OS.");
            return;
        }

        HashSet<string> confirmed = new(definition.Confirmed.Select(Key));
        Dictionary<string, MovedTable> moved = definition.Moved.GroupBy(m => Key(m.Table)).ToDictionary(g => g.Key, g => g.First());

        List<string> wrong = new();
        List<string> axes = new();
        int unverified = 0;
        foreach (TableDefinition t in touched)
        {
            string key = Key(t);
            if (moved.TryGetValue(key, out MovedTable? m))
            {
                if (m.AxesOnly)
                {
                    axes.Add(t.Name);
                }
                else
                {
                    wrong.Add($"{t.Name} (definition 0x{t.Address:X}, code 0x{m.CodeAddress:X})");
                }
            }
            else if (!confirmed.Contains(key))
            {
                unverified++;
            }
        }

        if (wrong.Count > 0)
        {
            result.Add(ReviewLevel.Stop, $"{wrong.Count} edited table(s) are not where the code of this BIN reads them: {List(wrong)}. The edits are in the wrong place.");
        }

        if (axes.Count > 0)
        {
            result.Add(ReviewLevel.Review, $"An axis of {axes.Count} edited table(s) is somewhere else than the definition says: {List(axes)}.");
        }

        int ok = touched.Count - wrong.Count - axes.Count - unverified;
        if (unverified > 0)
        {
            result.Add(ReviewLevel.Review, $"{unverified} of {touched.Count} edited table(s) could not be checked against the code of this BIN ({ok} confirmed). Check those by another means.");
        }
        else if (wrong.Count == 0 && axes.Count == 0)
        {
            result.Add(ReviewLevel.Info, $"All {touched.Count} edited table(s) are where the code of this BIN reads them.");
        }
    }

    private static void AddValueJumps(SaveReviewResult result, List<TableDefinition> touched, byte[] opened, byte[] edited)
    {
        int flagged = 0;
        foreach (TableDefinition t in touched)
        {
            if (flagged >= MaxListed || t.Rows * t.Columns > MaxCellsCompared || t.RowAddressOverrides != null)
            {
                continue;
            }

            if (!TryRange(t, opened, out double oldMin, out double oldMax) || !TryRange(t, edited, out double newMin, out double newMax))
            {
                continue;
            }

            if (oldMax > 0 && newMax > oldMax * LargeIncreaseFactor)
            {
                result.Add(ReviewLevel.Review, $"'{t.Name}': highest value went from {Format(oldMax)} to {Format(newMax)}, more than {LargeIncreaseFactor:0.#} times as much.");
                flagged++;
            }
            else if (oldMin >= 0 && newMin < 0)
            {
                result.Add(ReviewLevel.Review, $"'{t.Name}': now goes negative ({Format(newMin)}); it did not before.");
                flagged++;
            }
        }
    }

    private static void AddGm(SaveReviewResult result, CvnReport? gm)
    {
        if (gm == null)
        {
            return;
        }

        List<SegmentCvn> os = gm.Segments.Where(s => s.Result == CvnResult.Modified && IsOperatingSystem(s.Name)).ToList();
        if (os.Count > 0)
        {
            result.Add(ReviewLevel.Review, "The operating system segment differs from what GM released under its part number. Calibration segments of a tune are expected to differ; this one is not.");
        }

        result.Add(ReviewLevel.Info, "GM check: " + gm.Summary + ".");
    }

    private static bool IsOperatingSystem(string name) =>
        name.Contains("operating", StringComparison.OrdinalIgnoreCase) || name.Equals("OS", StringComparison.OrdinalIgnoreCase);

    private static string Key(TableDefinition t) => t.Name + "@" + t.Address;

    private static string List(List<string> names) =>
        string.Join(", ", names.Take(5)) + (names.Count > 5 ? $" and {names.Count - 5} more" : string.Empty);

    /// <summary>Runs of changed bytes that satisfy the test, both ends included. Stored checksums are never counted as edits.</summary>
    private static List<(int Start, int End)> Runs(bool[] changed, Func<int, bool> test)
    {
        List<(int, int)> runs = new();
        int start = -1;
        for (int i = 0; i <= changed.Length; i++)
        {
            bool hit = i < changed.Length && changed[i] && test(i);
            if (hit && start < 0)
            {
                start = i;
            }
            else if (!hit && start >= 0)
            {
                runs.Add((start, i - 1));
                start = -1;
            }
        }

        return runs;
    }

    private static string Describe(List<(int Start, int End)> runs) =>
        string.Join(", ", runs.Take(4).Select(r => r.Start == r.End ? $"0x{r.Start:X5}" : $"0x{r.Start:X5}-0x{r.End:X5}")) +
        (runs.Count > 4 ? $" and {runs.Count - 4} more" : string.Empty);

    private static bool TryRange(TableDefinition table, byte[] bin, out double min, out double max)
    {
        min = double.PositiveInfinity;
        max = double.NegativeInfinity;
        try
        {
            for (int r = 0; r < table.Rows; r++)
            {
                for (int c = 0; c < table.Columns; c++)
                {
                    double v = table.GetScaledValue(bin, r, c);
                    if (double.IsNaN(v) || double.IsInfinity(v))
                    {
                        continue;
                    }

                    min = Math.Min(min, v);
                    max = Math.Max(max, v);
                }
            }
        }
        catch (Exception)
        {
            return false;
        }

        return !double.IsInfinity(min);
    }

    private static string Format(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
}
