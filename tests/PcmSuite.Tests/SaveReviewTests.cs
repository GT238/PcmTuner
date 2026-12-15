using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;
using PcmSuite.Tuning;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>The checks made when a BIN is saved: what must stop a file being flashed, and what a person has to look at.</summary>
[Collection("ScratchEnvironment")]
public class SaveReviewTests
{
    private static TableDefinition T(string name, uint address, int rows = 4, int cols = 1, int bits = 16) =>
        new() { Name = name, Address = address, Rows = rows, Columns = cols, ElementBits = bits };

    private static ChecksumReport Valid => new(true, false, "All checksums are valid.", string.Empty);

    private static SaveReviewResult Run(byte[] opened, byte[] edited, TableDefinition[] tables, ChecksumReport? sums = null, DefinitionCheckResult? def = null) =>
        SaveReview.Run(opened, edited, tables, sums ?? Valid, null, def);

    private static byte[] Stock() => SyntheticPcm.Stock(SyntheticPcm.P59Size, 12345678, 1);

    [Fact]
    public void Nothing_changed_is_clean()
    {
        byte[] a = Stock();
        SaveReviewResult r = Run(a, (byte[])a.Clone(), new[] { T("Spark", 0x8000) });
        Assert.Equal(ReviewLevel.Info, r.Level);
        Assert.Equal(0, r.ChangedBytes);
    }

    [Fact]
    public void An_edit_inside_a_table_with_nothing_to_check_it_against_asks_for_review()
    {
        byte[] a = Stock();
        byte[] b = (byte[])a.Clone();
        b[0x8001] ^= 0x01;
        SaveReviewResult r = Run(a, b, new[] { T("Spark", 0x8000) });
        Assert.Equal(ReviewLevel.Review, r.Level);
        Assert.Contains("Spark", r.ChangedTables);
        Assert.Contains(r.Findings, f => f.Text.Contains("No signature library"));
        Assert.False(r.Blocked);
    }

    [Fact]
    public void A_changed_operating_system_stops_the_file()
    {
        byte[] a = Stock();
        byte[] b = (byte[])a.Clone();
        b[0x100] ^= 0xFF;
        SaveReviewResult r = Run(a, b, new[] { T("Spark", 0x8000) });
        Assert.True(r.Blocked);
        Assert.Contains(r.Findings, f => f.Level == ReviewLevel.Stop && f.Text.Contains("operating system"));
    }

    [Fact]
    public void Invalid_checksums_stop_the_file()
    {
        byte[] a = Stock();
        byte[] b = (byte[])a.Clone();
        b[0x8001] ^= 1;
        SaveReviewResult r = Run(a, b, new[] { T("Spark", 0x8000) }, new ChecksumReport(false, false, "Checksums are NOT valid.", string.Empty));
        Assert.True(r.Blocked);
    }

    [Fact]
    public void Bytes_outside_every_table_ask_for_review()
    {
        byte[] a = Stock();
        byte[] b = (byte[])a.Clone();
        b[0x9000] ^= 1;
        SaveReviewResult r = Run(a, b, new[] { T("Spark", 0x8000) });
        Assert.Contains(r.Findings, f => f.Level == ReviewLevel.Review && f.Text.Contains("not part of any table"));
    }

    [Fact]
    public void Changing_the_identity_block_asks_for_review()
    {
        byte[] a = Stock();
        byte[] b = (byte[])a.Clone();
        b[0x4100] ^= 1;
        SaveReviewResult r = Run(a, b, Array.Empty<TableDefinition>());
        Assert.Contains(r.Findings, f => f.Level == ReviewLevel.Review && f.Text.Contains("identity block"));
    }

    [Fact]
    public void A_table_the_code_reads_elsewhere_stops_the_file()
    {
        byte[] a = Stock();
        byte[] b = (byte[])a.Clone();
        b[0x8001] ^= 1;
        TableDefinition spark = T("Spark", 0x8000);
        DefinitionCheckResult def = new() { Moved = new[] { new MovedTable(spark, 0x9000, "sig") }, Total = 1 };
        SaveReviewResult r = Run(a, b, new[] { spark }, def: def);
        Assert.True(r.Blocked);
        Assert.Contains(r.Findings, f => f.Level == ReviewLevel.Stop && f.Text.Contains("wrong place"));
    }

    [Fact]
    public void Edited_tables_the_code_confirms_are_reported_as_checked()
    {
        byte[] a = Stock();
        byte[] b = (byte[])a.Clone();
        b[0x8001] ^= 1;
        TableDefinition spark = T("Spark", 0x8000);
        DefinitionCheckResult def = new() { Confirmed = new[] { spark }, Total = 1 };
        SaveReviewResult r = Run(a, b, new[] { spark }, def: def);
        Assert.False(r.Blocked);
        Assert.Contains(r.Findings, f => f.Text.StartsWith("All 1 edited table"));
    }

    [Fact]
    public void A_table_with_a_much_larger_maximum_asks_for_review()
    {
        byte[] a = Stock();
        a[0x8000] = 0; a[0x8001] = 10;
        byte[] b = (byte[])a.Clone();
        b[0x8001] = 100;
        TableDefinition spark = T("Spark", 0x8000, rows: 1, cols: 1);
        DefinitionCheckResult def = new() { Confirmed = new[] { spark }, Total = 1 };
        SaveReviewResult r = Run(a, b, new[] { spark }, def: def);
        Assert.Contains(r.Findings, f => f.Level == ReviewLevel.Review && f.Text.Contains("times as much"));
    }

    [Fact]
    public async Task A_stopped_save_writes_the_file_but_is_not_offered_for_flashing()
    {
        string scratch = Path.Combine(Path.GetTempPath(), "pcmsuite-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        string? oldData = Environment.GetEnvironmentVariable("PCMSUITE_DATA");
        string? oldDocs = Environment.GetEnvironmentVariable("PCMSUITE_DOCS");
        Environment.SetEnvironmentVariable("PCMSUITE_DATA", scratch);
        Environment.SetEnvironmentVariable("PCMSUITE_DOCS", scratch);
        try
        {
            string bin = Path.Combine(scratch, "in.bin");
            await File.WriteAllBytesAsync(bin, Stock());
            TuneViewModel tune = new();
            await tune.OpenBinAsync(bin);
            tune.BinData![0x100] ^= 0xFF;          // the operating system code

            SaveReviewResult? review = await tune.ReviewBeforeSaveAsync();
            Assert.NotNull(review);
            Assert.True(review!.Blocked);

            string saved = Path.Combine(scratch, "out.bin");
            await tune.SaveAsAsync(saved, review);
            Assert.True(File.Exists(saved));
            Assert.Null(tune.ReadyToFlashPath);
            Assert.Contains("DO NOT FLASH", tune.Status);
            Assert.False(tune.ShowSendToFlash);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PCMSUITE_DATA", oldData);
            Environment.SetEnvironmentVariable("PCMSUITE_DOCS", oldDocs);
            try { Directory.Delete(scratch, true); } catch { }
        }
    }
}
