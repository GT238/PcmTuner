using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Parsers;
using Xunit;

namespace PcmSuite.Tests;

[Collection("ScratchEnvironment")]
public sealed class SRecordPatchTests : IDisposable
{
    private readonly string scratch = Path.Combine(Path.GetTempPath(), "pcmsuite-srec-" + Guid.NewGuid().ToString("N"));
    private readonly string? oldData = Environment.GetEnvironmentVariable("PCMSUITE_DATA");
    private readonly string? oldDocs = Environment.GetEnvironmentVariable("PCMSUITE_DOCS");

    public SRecordPatchTests()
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

    private async Task<(TuneViewModel Tune, byte[] Original)> OpenAsync()
    {
        byte[] image = SyntheticPcm.Stock(SyntheticPcm.P01Size, 12212156, 4);
        string binPath = Path.Combine(this.scratch, "stock.bin");
        await File.WriteAllBytesAsync(binPath, image);
        TuneViewModel tune = new();
        await tune.OpenBinAsync(binPath);
        Assert.NotNull(tune.BinData);
        return (tune, (byte[])tune.BinData!.Clone());
    }

    private string Write(string name, string text)
    {
        string path = Path.Combine(this.scratch, name);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public async Task A_patch_writes_its_ranges_and_one_undo_puts_them_all_back()
    {
        (TuneViewModel tune, byte[] original) = await this.OpenAsync();
        string path = this.Write("p.s19",
            SRecordFile.Format(0x1000, new byte[] { 0xAA, 0xBB, 0xCC }) + SRecordFile.Format(0x2000, new byte[] { 0xDD }));

        Assert.True(await tune.PatchFromSRecordAsync(path), tune.Status);
        Assert.Equal(new byte[] { 0xAA, 0xBB, 0xCC }, tune.BinData![0x1000..0x1003]);
        Assert.Equal(0xDD, tune.BinData[0x2000]);
        Assert.True(tune.IsDirty);
        Assert.True(tune.CanUndoSwap);

        await tune.UndoSwapAsync();
        Assert.Equal(original, tune.BinData);
    }

    [Fact]
    public async Task A_patch_that_does_not_fit_the_BIN_changes_nothing()
    {
        (TuneViewModel tune, byte[] original) = await this.OpenAsync();
        string path = this.Write("big.s19",
            SRecordFile.Format(0x1000, new byte[] { 1 }) + SRecordFile.Format((uint)original.Length, new byte[] { 2 }));

        Assert.False(await tune.PatchFromSRecordAsync(path));
        Assert.Equal(original, tune.BinData);
        Assert.False(tune.CanUndoSwap);
        Assert.Contains("Nothing was changed", tune.Status);
    }

    [Fact]
    public async Task A_file_with_a_bad_checksum_changes_nothing_and_says_which_line()
    {
        (TuneViewModel tune, byte[] original) = await this.OpenAsync();
        string text = SRecordFile.Format(0x1000, new byte[] { 1, 2, 3 });
        string[] lines = text.Replace("\r", "").Split('\n');
        lines[1] = lines[1][..^1] + (lines[1][^1] == '0' ? "1" : "0");
        string path = this.Write("bad.s19", string.Join("\n", lines));

        Assert.False(await tune.PatchFromSRecordAsync(path));
        Assert.Equal(original, tune.BinData);
        Assert.Contains("Line 2", tune.Status);
    }

    [Fact]
    public void Importing_an_S_record_writes_a_BIN_with_the_data_in_place_and_the_rest_erased()
    {
        TuneViewModel tune = new();
        string source = this.Write("i.s19", SRecordFile.Format(0x100, new byte[] { 9, 8, 7 }));
        string bin = Path.Combine(this.scratch, "i.bin");

        Assert.Equal(bin, tune.ConvertSRecordToBin(source, bin));
        byte[] image = File.ReadAllBytes(bin);
        Assert.Equal(0x40000, image.Length);
        Assert.Equal(new byte[] { 9, 8, 7 }, image[0x100..0x103]);
        Assert.Equal(0xFF, image[0]);
    }

    [Fact]
    public void Importing_a_file_that_is_not_an_S_record_says_so_and_writes_nothing()
    {
        TuneViewModel tune = new();
        string source = this.Write("x.txt", "hello");
        string bin = Path.Combine(this.scratch, "x.bin");

        Assert.Null(tune.ConvertSRecordToBin(source, bin));
        Assert.False(File.Exists(bin));
        Assert.Contains("Could not import", tune.Status);
    }
}
