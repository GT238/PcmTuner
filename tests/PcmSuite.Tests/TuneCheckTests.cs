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

    // ── Whole images: made-up P01 and P59 files that PCM Hammer's validator accepts (see SyntheticPcm) ──

    public static IEnumerable<object[]> Sizes() => new[] { new object[] { SyntheticPcm.P59Size }, new object[] { SyntheticPcm.P01Size } };

    private const uint OsId = 12592618;

    /// <summary>Five unmodified files of one OS and size: the same code, a different calibration each.</summary>
    private static List<StockRef> Stocks(int size) =>
        Enumerable.Range(1, 5).Select(i => new StockRef($"stock {i}.bin", SyntheticPcm.Stock(size, OsId, i))).ToList();

    /// <summary>A copy of a stock file with an edit, checksums corrected as a tuner's save would. The stock file it came from stays among the references, as it would in an archive.</summary>
    private static (byte[] Tune, List<StockRef> References) TuneFromStock(List<StockRef> stocks, Action<byte[]> edit, bool fixChecksums = true)
    {
        byte[] tune = (byte[])stocks[0].Data.Clone();
        edit(tune);
        if (fixChecksums)
        {
            ChecksumCalculator.CorrectSegmentTable(tune);
        }

        return (tune, stocks);
    }

    [Theory]
    [MemberData(nameof(Sizes))]
    public void AStockFile_AgainstOtherStockFiles_Passes(int size)
    {
        List<StockRef> stocks = Stocks(size);

        TuneReport r = TuneChecker.Check(stocks[0].Data, stocks.Skip(1).ToList());

        Assert.Equal(Verdict.Pass, r.Verdict);
        Assert.Equal(size == SyntheticPcm.P59Size ? "P59" : "P01", r.PcmType);
        Assert.Equal(OsId, r.OsId);
    }

    [Theory]
    [MemberData(nameof(Sizes))]
    public void ACalibrationEdit_WithCorrectChecksums_Passes(int size)
    {
        (byte[] tune, List<StockRef> references) = TuneFromStock(Stocks(size), t => { t[0x9000] ^= 0x10; t[0x9001] ^= 0x10; });

        TuneReport r = TuneChecker.Check(tune, references);

        Assert.Equal(Verdict.Pass, r.Verdict);
        Assert.Contains(r.Findings, f => f.Message.Contains("OS code") && f.Severity == Severity.Info);
    }

    [Theory]
    [MemberData(nameof(Sizes))]
    public void ACalibrationEdit_WithoutFixingTheChecksums_Fails(int size)
    {
        (byte[] tune, List<StockRef> references) = TuneFromStock(Stocks(size), t => t[0x9000] ^= 0x10, fixChecksums: false);

        TuneReport r = TuneChecker.Check(tune, references);

        Assert.Equal(Verdict.Fail, r.Verdict);
        Assert.Contains(r.Findings, f => f.Severity == Severity.Failure && f.Message.Contains("Checksums are not valid"));
    }

    [Theory]
    [MemberData(nameof(Sizes))]
    public void ChangingTheOsCode_EvenWithCorrectChecksums_Fails(int size)
    {
        // Valid-looking in every way PCM Hammer checks, but it is no longer the factory OS.
        (byte[] tune, List<StockRef> references) = TuneFromStock(Stocks(size), t => { t[0x30000] ^= 0xFF; t[0x30001] ^= 0xFF; });

        TuneReport r = TuneChecker.Check(tune, references);

        Assert.Equal(Verdict.Fail, r.Verdict);
        Assert.Contains(r.Findings, f => f.Severity == Severity.Failure && f.Message.Contains("OS code was changed") && f.Message.Contains("0x30000"));
    }

    [Fact]
    public void ChangingTheStartOfTheOsCode_BelowTheFactoryArea_AlsoFails()
    {
        (byte[] tune, List<StockRef> references) = TuneFromStock(Stocks(SyntheticPcm.P59Size), t => t[0x2000] ^= 0xFF);

        TuneReport r = TuneChecker.Check(tune, references);

        Assert.Equal(Verdict.Fail, r.Verdict);
        Assert.Contains(r.Findings, f => f.Severity == Severity.Failure && f.Message.Contains("OS code was changed") && f.Message.Contains("0x02000"));
    }

    [Fact]
    public void AFileFiledUnderTheWrongOsId_Fails_AndUnderTheRightOneDoesNot()
    {
        List<StockRef> stocks = Stocks(SyntheticPcm.P59Size);

        TuneReport wrong = TuneChecker.Check(stocks[0].Data, stocks.Skip(1).ToList(), expectedOsId: OsId - 1);
        TuneReport right = TuneChecker.Check(stocks[0].Data, stocks.Skip(1).ToList(), expectedOsId: OsId);

        Assert.Equal(Verdict.Fail, wrong.Verdict);
        Assert.Contains(wrong.Findings, f => f.Severity == Severity.Failure && f.Message.Contains($"filed under {OsId - 1}"));
        Assert.Equal(Verdict.Pass, right.Verdict);
    }

    [Fact]
    public void WithNoStockFileToCompareWith_NeedsReview()
    {
        TuneReport r = TuneChecker.Check(Stocks(SyntheticPcm.P59Size)[0].Data, Array.Empty<StockRef>());

        Assert.Equal(Verdict.Review, r.Verdict);
    }

    [Fact]
    public void StockFilesOfAnotherOs_AreNotUsedForTheComparison()
    {
        List<StockRef> other = Enumerable.Range(1, 3).Select(i => new StockRef($"other {i}.bin", SyntheticPcm.Stock(SyntheticPcm.P59Size, OsId + 1, i))).ToList();

        TuneReport r = TuneChecker.Check(Stocks(SyntheticPcm.P59Size)[0].Data, other);

        Assert.Equal(Verdict.Review, r.Verdict);
        Assert.Equal(0, r.ReferenceCount);
    }

    [Fact]
    public void ChangesAreNamedByTable_AndEditsOutsideAnyTableAreFlagged()
    {
        List<TableDefinition> tables = new()
        {
            new TableDefinition { Name = "Edited table", Category = "Airflow", Address = 0x9000, Rows = 1, Columns = 4, ElementBits = 8 },
        };

        // One edit inside the table, one in a place no table covers.
        (byte[] tune, List<StockRef> references) = TuneFromStock(Stocks(SyntheticPcm.P59Size), t => { t[0x9001] ^= 0x10; t[0x9500] ^= 0x10; });
        TuneReport r = TuneChecker.Check(tune, references, tables);

        Assert.Equal(Verdict.Review, r.Verdict);
        ChangedTable changed = Assert.Single(r.ChangedTables);
        Assert.Equal("Edited table", changed.Name);
        Assert.Contains(r.Findings, f => f.Severity == Severity.Warning && f.Message.Contains("not part of any table") && f.Message.Contains("0x09500"));
    }

    // ── Loading the stock files ──

    [Fact]
    public void StockRefs_KeepsOnlyTheRightSize_SearchesFolders_AndLeavesOutTheExcludedFile()
    {
        string folder = Path.Combine(Path.GetTempPath(), "pcmsuite-refs-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "deeper"));
            File.WriteAllBytes(Path.Combine(folder, "a.bin"), new byte[100]);
            File.WriteAllBytes(Path.Combine(folder, "deeper", "b.bin"), new byte[100]);
            File.WriteAllBytes(Path.Combine(folder, "other size.bin"), new byte[200]);
            File.WriteAllBytes(Path.Combine(folder, "notes.txt"), new byte[100]);

            List<StockRef> all = StockRefs.Load(new[] { folder, folder }, 100);          // the same folder twice counts once
            List<StockRef> withoutOne = StockRefs.Load(new[] { folder }, 100, exclude: Path.Combine(folder, "a.bin"));

            Assert.Equal(new[] { "a.bin", "b.bin" }, all.Select(s => s.Name).OrderBy(n => n).ToArray());
            Assert.Equal(new[] { "b.bin" }, withoutOne.Select(s => s.Name).ToArray());
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch { }
        }
    }

    [Fact]
    public void StockRefs_ANameThatDoesNotExist_IsSkipped()
    {
        Assert.Empty(StockRefs.Load(new[] { Path.Combine(Path.GetTempPath(), "pcmsuite-nothing-here-" + Guid.NewGuid().ToString("N")) }, 100));
    }
}
