using PcmSuite.TuneCheck;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>The Tuner's "Check tune": the open BIN as it would be saved, compared with the stock files the Tuner knows of.</summary>
// These tests point the Tuner at a scratch folder through environment variables, shared by the whole process, so they must not run at the same time.
[Collection("ScratchEnvironment")]
public class TuneCheckTunerTests : IDisposable
{
    private static readonly string Archive = @"E:\Python Apps\Tuning FIles\files";

    private readonly string scratch = Path.Combine(Path.GetTempPath(), "pcmsuite-tunecheck-" + Guid.NewGuid().ToString("N"));
    private readonly string? oldData = Environment.GetEnvironmentVariable("PCMSUITE_DATA");
    private readonly string? oldDocs = Environment.GetEnvironmentVariable("PCMSUITE_DOCS");

    public TuneCheckTunerTests()
    {
        Directory.CreateDirectory(this.scratch);
        Environment.SetEnvironmentVariable("PCMSUITE_DATA", this.scratch);
        Environment.SetEnvironmentVariable("PCMSUITE_DOCS", this.scratch);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PCMSUITE_DATA", this.oldData);
        Environment.SetEnvironmentVariable("PCMSUITE_DOCS", this.oldDocs);
        try { Directory.Delete(this.scratch, true); } catch { }
    }

    /// <summary>Stock files of OS 12592618 from the real archive, or null when it is not here.</summary>
    private static List<string>? ArchiveStocks()
    {
        if (!Directory.Exists(Archive))
        {
            return null;
        }

        List<string> files = Directory.GetFiles(Archive, "*12592618*.bin", SearchOption.AllDirectories)
            .Where(f => new FileInfo(f).Length == 1024 * 1024)
            .ToList();
        return files.Count >= 5 ? files : null;
    }

    /// <summary>Put stock files in the Reference BINs folder and open one other stock file as the BIN being tuned.</summary>
    private async Task<TuneViewModel> OpenWithReferencesAsync(List<string> stocks)
    {
        Directory.CreateDirectory(StockBins.Folder);
        foreach (string f in stocks.Skip(1))
        {
            File.Copy(f, Path.Combine(StockBins.Folder, Path.GetFileName(f)), true);
        }

        string bin = Path.Combine(this.scratch, "tune.bin");
        File.Copy(stocks[0], bin, true);
        TuneViewModel tune = new();
        await tune.OpenBinAsync(bin);
        return tune;
    }

    [Fact]
    public async Task WithNothingOpen_SaysSo()
    {
        TuneViewModel tune = new();

        TuneCheckResult? result = await tune.CheckTuneAsync();

        Assert.Null(result);
        Assert.Contains("Open a BIN", tune.Status);
    }

    [Fact]
    public async Task ACalibrationEdit_IsCheckedAsItWouldBeSaved_AndTheOpenBinIsLeftAlone()
    {
        List<string>? stocks = ArchiveStocks();
        if (stocks == null)
        {
            return;
        }

        TuneViewModel tune = await this.OpenWithReferencesAsync(stocks);
        tune.BinData![0x9000] ^= 0x10;     // an edit in the calibration area; its checksums are now wrong in the open BIN
        byte[] before = (byte[])tune.BinData.Clone();

        TuneCheckResult? result = await tune.CheckTuneAsync();

        Assert.NotNull(result);
        Assert.Equal(Verdict.Pass, result!.Report.Verdict);                       // checked with its checksums corrected
        Assert.Contains(result.Notes, n => n.Contains("corrected on a copy"));
        Assert.True(tune.BinData.AsSpan().SequenceEqual(before));                  // the open BIN was not touched
        Assert.Equal("Tune check: pass.", tune.Status);
        Assert.Contains("PASS", result.Text);
    }

    [Fact]
    public async Task ChangingTheOsCode_Fails()
    {
        List<string>? stocks = ArchiveStocks();
        if (stocks == null)
        {
            return;
        }

        TuneViewModel tune = await this.OpenWithReferencesAsync(stocks);
        tune.BinData![0x30000] ^= 0xFF;

        TuneCheckResult? result = await tune.CheckTuneAsync();

        Assert.NotNull(result);
        Assert.Equal(Verdict.Fail, result!.Report.Verdict);
        Assert.Contains(result.Report.Findings, f => f.Severity == Severity.Failure && f.Message.Contains("OS code was changed"));
    }

    [Fact]
    public async Task WithNoReferenceFiles_NeedsReview_AndSaysSo()
    {
        List<string>? stocks = ArchiveStocks();
        if (stocks == null)
        {
            return;
        }

        string bin = Path.Combine(this.scratch, "alone.bin");
        File.Copy(stocks[0], bin, true);
        TuneViewModel tune = new();
        await tune.OpenBinAsync(bin);

        TuneCheckResult? result = await tune.CheckTuneAsync();

        Assert.NotNull(result);
        Assert.Equal(Verdict.Review, result!.Report.Verdict);
        Assert.True(result.NeedsReference);                                       // the page then says how to supply one
        Assert.Contains("CHECK WITH CARE", result.Text);                          // worded for the person tuning, not a maintainer
        Assert.DoesNotContain("person to review", result.Text);
        Assert.Contains("not everything could be confirmed", tune.Status);
    }

    // ── The loader the Tuner and the command line share ──

    [Fact]
    public void StockRefs_KeepsOnlyTheRightSize_SearchesFolders_AndLeavesOutTheExcludedFile()
    {
        string folder = Path.Combine(this.scratch, "refs");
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

    [Fact]
    public void StockRefs_ANameThatDoesNotExist_IsSkipped()
    {
        Assert.Empty(StockRefs.Load(new[] { Path.Combine(this.scratch, "nothing here") }, 100));
    }
}
