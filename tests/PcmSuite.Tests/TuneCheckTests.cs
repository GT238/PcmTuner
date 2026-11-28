using PcmSuite.TuneCheck;
using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>Checking a tuned BIN: is it sound, is it for this OS, did it change only what a tune may change.</summary>
public class TuneCheckTests
{
    // ── The pieces, with made-up bytes ──

    [Fact]
    public void DifferenceRanges_FindsEachRunOfDifferingBytes()
    {
        byte[] a = new byte[20];
        byte[] b = new byte[20];
        b[2] = b[3] = b[4] = 1;
        b[10] = 1;
        b[19] = 1;

        List<ByteRange> ranges = TuneChecker.DifferenceRanges(a, b).ToList();

        Assert.Equal(new[] { new ByteRange(2, 4), new ByteRange(10, 10), new ByteRange(19, 19) }, ranges);
    }

    [Fact]
    public void ChangesOutsideTheCalibrationArea_KeepOnlyTheOsCodeParts()
    {
        const int length = 0x100000;
        List<ByteRange> changed = new()
        {
            new ByteRange(0x4000, 0x4010),     // inside the calibration area
            new ByteRange(0x1FFFF, 0x1FFFF),   // last byte of it
            new ByteRange(0x100, 0x103),       // OS code below it
            new ByteRange(0x3FF0, 0x4005),     // straddles the start
            new ByteRange(0x1FFF0, 0x20005),   // straddles the end
            new ByteRange(0xFFFFE, 0xFFFFF),   // the very end
        };

        List<ByteRange> outside = TuneChecker.ChangesOutsideCalibrationArea(changed, length).ToList();

        Assert.Equal(new[]
        {
            new ByteRange(0x100, 0x103),
            new ByteRange(0x3FF0, 0x3FFF),
            new ByteRange(0x20000, 0x20005),
            new ByteRange(0xFFFFE, 0xFFFFF),
        }, outside);
    }

    [Fact]
    public void ARangeThatEndsExactlyAtTheEdges_IsNotOutside()
    {
        Assert.Empty(TuneChecker.ChangesOutsideCalibrationArea(new[] { new ByteRange(0x4000, 0x1FFFF) }, 0x100000));
    }

    [Fact]
    public void FileThatIsNoPcmImage_Fails()
    {
        TuneReport r = TuneChecker.Check(new byte[1000], Array.Empty<StockRef>());

        Assert.Equal(Verdict.Fail, r.Verdict);
        Assert.Contains(r.Findings, f => f.Severity == Severity.Failure && f.Message.Contains("does not recognise"));
    }

    [Fact]
    public void AnEmptyImageOfTheRightSize_Fails()
    {
        TuneReport r = TuneChecker.Check(new byte[1024 * 1024], Array.Empty<StockRef>());

        Assert.Equal(Verdict.Fail, r.Verdict);
    }

    // ── With the real archive (only on the developer's machine) ──

    private static readonly string Archive = @"E:\Python Apps\Tuning FIles\files";

    /// <summary>The stock files of OS 12592618 (1 MiB P59), or null when the archive is not here.</summary>
    private static List<StockRef>? Stocks()
    {
        if (!Directory.Exists(Archive))
        {
            return null;
        }

        List<StockRef> list = Directory.GetFiles(Archive, "*12592618*.bin", SearchOption.AllDirectories)
            .Select(p => new StockRef(Path.GetFileName(p), File.ReadAllBytes(p)))
            .Where(s => s.Data.Length == 1024 * 1024)
            .ToList();
        return list.Count >= 5 ? list : null;
    }

    /// <summary>A copy of a stock file with a calibration edit, checksums corrected, as a tuner would save it. The stock file it came from stays among the references, as it would in the archive.</summary>
    private static (byte[] Tune, List<StockRef> Others) TuneFromStock(List<StockRef> stocks, Action<byte[]> edit, bool fixChecksums = true)
    {
        StockRef source = stocks[0];
        byte[] tune = (byte[])source.Data.Clone();
        edit(tune);
        if (fixChecksums)
        {
            ChecksumCalculator.CorrectSegmentTable(tune);
        }

        return (tune, stocks);
    }

    [Fact]
    public void RealFiles_AStockFile_AgainstOtherStockFiles_Passes()
    {
        List<StockRef>? stocks = Stocks();
        if (stocks == null)
        {
            return;
        }

        TuneReport r = TuneChecker.Check(stocks[0].Data, stocks.Skip(1).ToList());

        Assert.Equal(Verdict.Pass, r.Verdict);
        Assert.Equal("P59", r.PcmType);
        Assert.Equal(12592618u, r.OsId);
    }

    [Fact]
    public void RealFiles_ACalibrationEdit_WithCorrectChecksums_Passes()
    {
        List<StockRef>? stocks = Stocks();
        if (stocks == null)
        {
            return;
        }

        (byte[] tune, List<StockRef> others) = TuneFromStock(stocks, t => { t[0x9000] ^= 0x10; t[0x9001] ^= 0x10; });

        TuneReport r = TuneChecker.Check(tune, others);

        Assert.Equal(Verdict.Pass, r.Verdict);
        Assert.Contains(r.Findings, f => f.Message.Contains("OS code") && f.Severity == Severity.Info);
    }

    [Fact]
    public void RealFiles_ACalibrationEdit_WithoutFixingTheChecksums_Fails()
    {
        List<StockRef>? stocks = Stocks();
        if (stocks == null)
        {
            return;
        }

        (byte[] tune, List<StockRef> others) = TuneFromStock(stocks, t => t[0x9000] ^= 0x10, fixChecksums: false);

        TuneReport r = TuneChecker.Check(tune, others);

        Assert.Equal(Verdict.Fail, r.Verdict);
        Assert.Contains(r.Findings, f => f.Severity == Severity.Failure && f.Message.Contains("Checksums are not valid"));
    }

    [Fact]
    public void RealFiles_ChangingTheOsCode_EvenWithCorrectChecksums_Fails()
    {
        List<StockRef>? stocks = Stocks();
        if (stocks == null)
        {
            return;
        }

        // Valid-looking in every way PCMHammer checks, but it is no longer the factory OS.
        (byte[] tune, List<StockRef> others) = TuneFromStock(stocks, t => { t[0x30000] ^= 0xFF; t[0x30001] ^= 0xFF; });

        TuneReport r = TuneChecker.Check(tune, others);

        Assert.Equal(Verdict.Fail, r.Verdict);
        Assert.Contains(r.Findings, f => f.Severity == Severity.Failure && f.Message.Contains("OS code was changed") && f.Message.Contains("0x30000"));
    }

    [Fact]
    public void RealFiles_AFileFiledUnderTheWrongOsId_Fails_AndUnderTheRightOneDoesNot()
    {
        List<StockRef>? stocks = Stocks();
        if (stocks == null)
        {
            return;
        }

        TuneReport wrong = TuneChecker.Check(stocks[0].Data, stocks.Skip(1).ToList(), expectedOsId: 12592617);
        TuneReport right = TuneChecker.Check(stocks[0].Data, stocks.Skip(1).ToList(), expectedOsId: 12592618);

        Assert.Equal(Verdict.Fail, wrong.Verdict);
        Assert.Contains(wrong.Findings, f => f.Severity == Severity.Failure && f.Message.Contains("filed under 12592617"));
        Assert.Equal(Verdict.Pass, right.Verdict);
    }

    [Fact]
    public void RealFiles_WithNoStockFileToCompareWith_NeedsReview()
    {
        List<StockRef>? stocks = Stocks();
        if (stocks == null)
        {
            return;
        }

        TuneReport r = TuneChecker.Check(stocks[0].Data, Array.Empty<StockRef>());

        Assert.Equal(Verdict.Review, r.Verdict);
    }

    [Fact]
    public void RealFiles_ChangesAreNamedByTable_AndEditsOutsideAnyTableAreFlagged()
    {
        List<StockRef>? stocks = Stocks();
        if (stocks == null)
        {
            return;
        }

        List<TableDefinition> tables = new()
        {
            new TableDefinition { Name = "Edited table", Category = "Airflow", Address = 0x9000, Rows = 1, Columns = 4, ElementBits = 8 },
        };

        // One edit inside the table, one in a place no table covers.
        (byte[] tune, List<StockRef> others) = TuneFromStock(stocks, t => { t[0x9001] ^= 0x10; t[0x9500] ^= 0x10; });
        TuneReport r = TuneChecker.Check(tune, others, tables);

        Assert.Equal(Verdict.Review, r.Verdict);
        ChangedTable changed = Assert.Single(r.ChangedTables);
        Assert.Equal("Edited table", changed.Name);
        Assert.Contains(r.Findings, f => f.Severity == Severity.Warning && f.Message.Contains("not part of any table") && f.Message.Contains("0x09500"));
    }
}
