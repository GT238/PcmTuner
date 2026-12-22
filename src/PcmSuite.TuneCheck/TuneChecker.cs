using System.Security.Cryptography;
using System.Text;
using PcmHacking;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.TuneCheck;

/// <summary>How a check came out. Fail = do not publish or flash. Review = a person has to look. Pass = every check ran and was clean.</summary>
public enum Verdict
{
    Pass,
    Review,
    Fail,
}

public enum Severity
{
    Info,
    Warning,
    Failure,
}

public sealed record Finding(Severity Severity, string Message);

/// <summary>A BIN known to be an unmodified factory file, to compare a tune with.</summary>
public sealed record StockRef(string Name, byte[] Data);

/// <summary>A run of bytes, both ends included.</summary>
public sealed record ByteRange(int Start, int End)
{
    public int Length => this.End - this.Start + 1;

    public override string ToString() => this.Length == 1 ? $"0x{this.Start:X5}" : $"0x{this.Start:X5}-0x{this.End:X5}";
}

public sealed record ChangedTable(string Name, string Category, int ChangedBytes);

public sealed class TuneReport
{
    public Verdict Verdict { get; set; }

    public string PcmType { get; set; } = string.Empty;

    public uint OsId { get; set; }

    public int Size { get; set; }

    /// <summary>The stock file the tune was compared with (the closest one of that OS).</summary>
    public string? Reference { get; set; }

    public int ReferenceCount { get; set; }

    public int ChangedBytes { get; set; }

    public List<ByteRange> ChangedRanges { get; } = new();

    public List<ChangedTable> ChangedTables { get; } = new();

    public List<Finding> Findings { get; } = new();

    public void Add(Severity severity, string message) => this.Findings.Add(new Finding(severity, message));
}

/// <summary>
/// Checks a tuned BIN. The checks, in order:
/// 1. PCMHammer's validator recognises the image, reads its OS id and finds every checksum correct.
/// 2. Stock files of the same OS and size are found to compare with; the closest one is used.
/// 3. For P01 and P59: the OS code is unchanged. The OS code is what the OS checksum covers, that is everything except the factory
///    area 0x4000-0x1FFFF where the calibration lives; factory files of the same OS differ only inside that area (measured on 22 factory
///    1 MiB P59 files of four operating systems; see docs/TUNECHECK.md). A tune that changes the OS code is not a tune, and is the way to a
///    PCM that will not start.
/// 4. What changed is reported, and with an XDF, in terms of tables; changes that belong to no table are flagged.
/// Nothing here says a tune is a good one: values inside a valid file still need a person (and, ideally, a test on a car).
/// </summary>
public static class TuneChecker
{
    /// <summary>The factory area of a P01/P59 image: calibration data the OS checksum does not cover (see ChecksumCalculator).</summary>
    public const int CalibrationAreaStart = 0x4000;

    /// <summary>First byte past the factory area.</summary>
    public const int CalibrationAreaEnd = 0x20000;

    /// <summary>A changed table is flagged when its highest value is more than this many times the highest in any stock file.</summary>
    public const double LargeIncreaseFactor = 2.0;

    /// <summary>Values are only compared with stock when at least this many stock files of the OS are available.</summary>
    public const int MinReferencesForValueChecks = 3;

    /// <summary>Tables bigger than this are not compared value by value (nothing a tune edits is that large).</summary>
    private const int MaxCellsCompared = 4096;

    /// <param name="expectedOsId">When given (a file archive files a BIN under its OS id), a BIN whose own OS id differs fails.</param>
    public static TuneReport Check(byte[] candidate, IReadOnlyList<StockRef> stocks, IReadOnlyList<TableDefinition>? tables = null, uint? expectedOsId = null)
    {
        TuneReport report = new() { Size = candidate.Length };

        Capture log = new();
        FileValidator validator = new(candidate, log);
        PcmType type = validator.GetFileType();
        report.PcmType = type.ToString();

        if (type == PcmType.Undefined)
        {
            new FileValidator(candidate, log).IdentifyAndValidate();
            bool sizeProblem = log.Lines.Any(l => l.Contains("must be") || l.Contains("not supported"));
            report.Add(Severity.Failure, "PCMHammer does not recognise this image" + (sizeProblem ? " (unsupported size)" : string.Empty) +
                ". It is not a PCM flash image it knows how to check.");
            return Finish(report);
        }

        report.OsId = validator.GetOsidFromImage();
        if (expectedOsId.HasValue && expectedOsId.Value != report.OsId)
        {
            report.Add(Severity.Failure, $"The OS id inside the image is {report.OsId}, but it is filed under {expectedOsId.Value}.");
        }

        Capture checkLog = new();
        bool valid = new FileValidator(candidate, checkLog).IdentifyAndValidate();
        if (valid)
        {
            report.Add(Severity.Info, $"Recognised as {type}, OS {report.OsId}; all checksums are valid.");
        }
        else
        {
            report.Add(Severity.Failure, $"Checksums are not valid for this {type} image (OS {report.OsId}); PCMHammer would refuse it. {WhyInvalid(checkLog.Lines)}".Trim());
        }

        // Stock files of the same OS and size, without duplicates.
        Dictionary<string, StockRef> refs = new();
        foreach (StockRef stock in stocks)
        {
            if (stock.Data.Length != candidate.Length || OsIdOf(stock.Data) != report.OsId)
            {
                continue;
            }

            refs.TryAdd(Convert.ToHexString(SHA256.HashData(stock.Data)), stock);
        }

        report.ReferenceCount = refs.Count;
        if (refs.Count == 0)
        {
            report.Add(Severity.Warning, $"There is no unmodified file of OS {report.OsId} ({candidate.Length / 1024} KiB) to compare with, so what was changed " +
                                         "could not be checked, and neither could that the operating system code is untouched.");
            return Finish(report);
        }

        StockRef closest = refs.Values.OrderBy(s => CountDifferences(candidate, s.Data)).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).First();
        report.Reference = closest.Name;
        if (refs.Count < 3)
        {
            report.Add(Severity.Info, $"Only {refs.Count} stock file(s) of this OS were supplied to compare with.");
        }

        report.ChangedRanges.AddRange(DifferenceRanges(candidate, closest.Data));
        report.ChangedBytes = report.ChangedRanges.Sum(r => r.Length);
        if (report.ChangedBytes == 0)
        {
            report.Add(Severity.Info, $"Identical to the stock file '{closest.Name}'.");
            return Finish(report);
        }

        report.Add(Severity.Info, $"Compared with '{closest.Name}': {report.ChangedBytes} bytes in {report.ChangedRanges.Count} runs differ.");

        // The OS code must be untouched.
        bool p01p59 = type is PcmType.P01 or PcmType.P59;
        if (p01p59)
        {
            List<ByteRange> violations = ChangesOutsideCalibrationArea(report.ChangedRanges, candidate.Length).ToList();
            if (violations.Count > 0)
            {
                int bytes = violations.Sum(v => v.Length);
                report.Add(Severity.Failure, $"The OS code was changed: {bytes} byte(s) differ outside the calibration area " +
                                             $"(0x{CalibrationAreaStart:X}-0x{CalibrationAreaEnd - 1:X}), at {Describe(violations)}. " +
                                             "A tune changes calibration data only; this is a different or damaged operating system.");
            }
            else
            {
                report.Add(Severity.Info, "The OS code (everything outside 0x4000-0x1FFFF) is identical to stock.");
            }
        }
        else
        {
            report.Add(Severity.Warning, $"The OS-code check exists for P01 and P59 only; for {type} just the checksums and OS id were checked.");
        }

        // What changed, in terms of tables.
        if (tables != null && tables.Count > 0)
        {
            ReportTables(report, candidate, closest, refs.Values.ToList(), tables, p01p59);
        }
        else
        {
            report.Add(Severity.Info, "No XDF was supplied, so the changes are not mapped to tables.");
        }

        return Finish(report);
    }

    // One row of the validator's segment table: "Start End Stored Needed Verdict Name".
    private static readonly System.Text.RegularExpressions.Regex SegmentRow =
        new(@"^\s*([0-9A-F]{6})\s+([0-9A-F]{6})\s+([0-9A-F]+)\s+([0-9A-F]+)\s+(\w+)\s+(.+?)\s*$");

    /// <summary>What the validator found wrong, in a sentence: the segments whose checksum is wrong, or its own words when it has no table.</summary>
    private static string WhyInvalid(IReadOnlyList<string> lines)
    {
        List<string> segments = new();
        foreach (string line in lines)
        {
            System.Text.RegularExpressions.Match m = SegmentRow.Match(line);
            if (m.Success && !m.Groups[5].Value.Equals("Good", StringComparison.OrdinalIgnoreCase))
            {
                segments.Add($"'{m.Groups[6].Value}' (0x{m.Groups[1].Value}-0x{m.Groups[2].Value}) has checksum {m.Groups[3].Value} but should have {m.Groups[4].Value}");
            }
        }

        if (segments.Count > 0)
        {
            return "Segment " + string.Join("; ", segments.Take(3)) + (segments.Count > 3 ? $"; and {segments.Count - 3} more." : ".");
        }

        return string.Join(" ", lines.Where(l => !SegmentRow.IsMatch(l) &&
                                                  (l.Contains("bad", StringComparison.OrdinalIgnoreCase) || l.Contains("corrupt", StringComparison.OrdinalIgnoreCase))).Take(2));
    }

    /// <summary>Changed runs, cut down to the parts outside the factory (calibration) area 0x4000-0x1FFFF.</summary>
    public static IEnumerable<ByteRange> ChangesOutsideCalibrationArea(IEnumerable<ByteRange> changed, int length)
    {
        foreach (ByteRange r in changed)
        {
            if (r.Start < CalibrationAreaStart)
            {
                yield return new ByteRange(r.Start, Math.Min(r.End, CalibrationAreaStart - 1));
            }

            if (r.End >= CalibrationAreaEnd)
            {
                yield return new ByteRange(Math.Max(r.Start, CalibrationAreaEnd), Math.Min(r.End, length - 1));
            }
        }
    }

    /// <summary>The runs of bytes that differ between two images of the same size.</summary>
    public static IEnumerable<ByteRange> DifferenceRanges(byte[] a, byte[] b)
    {
        int n = Math.Min(a.Length, b.Length);
        int start = -1;
        for (int i = 0; i <= n; i++)
        {
            bool different = i < n && a[i] != b[i];
            if (different && start < 0)
            {
                start = i;
            }
            else if (!different && start >= 0)
            {
                yield return new ByteRange(start, i - 1);
                start = -1;
            }
        }
    }

    private static void ReportTables(TuneReport report, byte[] candidate, StockRef closest, List<StockRef> refs, IReadOnlyList<TableDefinition> tables, bool p01p59)
    {
        bool[] changed = new bool[candidate.Length];
        foreach (ByteRange r in report.ChangedRanges)
        {
            for (int i = r.Start; i <= r.End; i++)
            {
                changed[i] = true;
            }
        }

        // The stored checksums change whenever anything does; they are not edits.
        if (p01p59)
        {
            foreach (SegmentInfo segment in ChecksumCalculator.ReadSegments(candidate, requireP01Signature: false))
            {
                for (uint k = 0; k < 2; k++)
                {
                    uint at = segment.ChecksumAddress + k;
                    if (at < changed.Length)
                    {
                        changed[at] = false;
                    }
                }
            }
        }

        bool[] covered = new bool[candidate.Length];
        List<(TableDefinition Table, int Bytes)> touched = new();
        foreach (TableDefinition t in tables)
        {
            (int start, int end) = t.Extent();
            if (start < 0 || end > candidate.Length || end <= start)
            {
                continue;
            }

            int count = 0;
            for (int i = start; i < end; i++)
            {
                covered[i] = true;
                if (changed[i])
                {
                    count++;
                }
            }

            if (count > 0)
            {
                touched.Add((t, count));
            }
        }

        foreach ((TableDefinition table, int bytes) in touched.OrderBy(x => x.Table.Category).ThenBy(x => x.Table.Name))
        {
            report.ChangedTables.Add(new ChangedTable(table.Name, table.Category ?? string.Empty, bytes));
        }

        List<ByteRange> unmapped = new();
        int run = -1;
        for (int i = 0; i <= changed.Length; i++)
        {
            bool loose = i < changed.Length && changed[i] && !covered[i];
            if (loose && run < 0)
            {
                run = i;
            }
            else if (!loose && run >= 0)
            {
                unmapped.Add(new ByteRange(run, i - 1));
                run = -1;
            }
        }

        report.Add(Severity.Info, $"{report.ChangedTables.Count} table(s) of the XDF changed.");
        if (unmapped.Count > 0)
        {
            report.Add(Severity.Warning, $"{unmapped.Sum(u => u.Length)} changed byte(s) are not part of any table in the XDF, at {Describe(unmapped)}. " +
                                         "Something outside the documented tables was edited.");
        }

        // Values against what the factory ships (informational, but a large jump needs a person to look).
        // Two stock files say too little about what a normal range is (different vehicles differ a lot), so this needs a few of them.
        int flagged = 0;
        if (refs.Count < MinReferencesForValueChecks)
        {
            report.Add(Severity.Info, $"Table values were not compared with stock: that needs at least {MinReferencesForValueChecks} stock files of this OS.");
        }

        foreach ((TableDefinition table, int _) in touched)
        {
            if (refs.Count < MinReferencesForValueChecks || flagged >= 10 || table.Rows * table.Columns > MaxCellsCompared || table.RowAddressOverrides != null)
            {
                continue;
            }

            if (!TryRange(table, candidate, out double candMin, out double candMax))
            {
                continue;
            }

            double stockMax = double.NegativeInfinity;
            double stockMin = double.PositiveInfinity;
            foreach (StockRef s in refs)
            {
                if (TryRange(table, s.Data, out double lo, out double hi))
                {
                    stockMin = Math.Min(stockMin, lo);
                    stockMax = Math.Max(stockMax, hi);
                }
            }

            if (double.IsInfinity(stockMax))
            {
                continue;
            }

            if (stockMax > 0 && candMax > stockMax * LargeIncreaseFactor)
            {
                report.Add(Severity.Warning, $"'{table.Name}': highest value {Format(candMax)} is more than {LargeIncreaseFactor:0.#}x the highest in the stock files ({Format(stockMax)}).");
                flagged++;
            }
            else if (stockMin >= 0 && candMin < 0)
            {
                report.Add(Severity.Warning, $"'{table.Name}': goes negative ({Format(candMin)}); the stock files never do.");
                flagged++;
            }
        }
    }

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

    private static string Format(double v) => Math.Abs(v) >= 100 ? v.ToString("0") : v.ToString("0.##");

    private static string Describe(IReadOnlyList<ByteRange> ranges)
    {
        string shown = string.Join(", ", ranges.Take(5));
        return ranges.Count > 5 ? $"{shown} and {ranges.Count - 5} more" : shown;
    }

    private static int CountDifferences(byte[] a, byte[] b)
    {
        int n = Math.Min(a.Length, b.Length);
        int count = 0;
        for (int i = 0; i < n; i++)
        {
            if (a[i] != b[i])
            {
                count++;
            }
        }

        return count;
    }

    private static uint OsIdOf(byte[] data)
    {
        try
        {
            FileValidator v = new(data, new Capture());
            return v.GetFileType() == PcmType.Undefined ? 0 : v.GetOsidFromImage();
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private static TuneReport Finish(TuneReport report)
    {
        report.Verdict = report.Findings.Any(f => f.Severity == Severity.Failure)
            ? Verdict.Fail
            : report.Findings.Any(f => f.Severity == Severity.Warning) ? Verdict.Review : Verdict.Pass;
        return report;
    }

    /// <summary>The report as plain text.</summary>
    /// <param name="reviewLabel">What to call the middle result. The command line says REVIEW (a maintainer looks); the Tuner words it for the person tuning.</param>
    public static string ToText(TuneReport r, string? name = null, string reviewLabel = "REVIEW")
    {
        StringBuilder sb = new();
        string verdict = r.Verdict == Verdict.Review ? reviewLabel : r.Verdict.ToString().ToUpperInvariant();
        sb.AppendLine($"{(name != null ? name + ": " : string.Empty)}{verdict}");
        sb.AppendLine($"  type {r.PcmType}, OS {(r.OsId == 0 ? "-" : r.OsId.ToString())}, {r.Size / 1024} KiB" +
                      (r.Reference != null ? $", compared with '{r.Reference}' ({r.ReferenceCount} stock file(s) of this OS)" : string.Empty));
        foreach (Finding f in r.Findings.OrderByDescending(f => f.Severity))
        {
            string tag = f.Severity switch { Severity.Failure => "FAIL", Severity.Warning => "WARN", _ => "info" };
            sb.AppendLine($"  [{tag}] {f.Message}");
        }

        if (r.ChangedTables.Count > 0)
        {
            sb.AppendLine("  Changed tables:");
            foreach (ChangedTable t in r.ChangedTables)
            {
                sb.AppendLine($"    {t.Category} / {t.Name} ({t.ChangedBytes} bytes)");
            }
        }

        return sb.ToString();
    }

    private sealed class Capture : ILogger
    {
        public List<string> Lines { get; } = new();

        public void AddUserMessage(string message) => this.Lines.Add(message);

        public void AddDebugMessage(string message)
        {
        }

        public void StatusUpdateActivity(string activity)
        {
        }

        public void StatusUpdateTimeRemaining(string remaining)
        {
        }

        public void StatusUpdatePercentDone(string percent)
        {
        }

        public void StatusUpdateRetryCount(string retries)
        {
        }

        public void StatusUpdateProgressBar(double completed, bool visible)
        {
        }

        public void StatusUpdateKbps(string kbps)
        {
        }

        public void StatusUpdateTransferRate(double? kbps)
        {
        }

        public void StatusUpdateReset()
        {
        }
    }
}
