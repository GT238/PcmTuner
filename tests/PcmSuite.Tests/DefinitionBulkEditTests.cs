using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.Tests;

[Collection("ScratchEnvironment")]
public sealed class DefinitionBulkEditTests : IDisposable
{
    private readonly string scratch = Path.Combine(Path.GetTempPath(), "pcmsuite-bulk-" + Guid.NewGuid().ToString("N"));
    private readonly string? oldData = Environment.GetEnvironmentVariable("PCMTUNER_DATA");
    private readonly string? oldDocs = Environment.GetEnvironmentVariable("PCMTUNER_DOCS");

    public DefinitionBulkEditTests()
    {
        Directory.CreateDirectory(this.scratch);
        Environment.SetEnvironmentVariable("PCMTUNER_DATA", this.scratch);
        Environment.SetEnvironmentVariable("PCMTUNER_DOCS", this.scratch);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PCMTUNER_DATA", this.oldData);
        Environment.SetEnvironmentVariable("PCMTUNER_DOCS", this.oldDocs);
        try { Directory.Delete(this.scratch, true); } catch { }
    }

    private static TableDefinition Table(string name, uint address) => new()
    {
        Name = name, Address = address, Rows = 2, Columns = 2, ElementBits = 16,
        XAxis = new AxisSource { Address = address - 8, Count = 2 },
        YAxis = new AxisSource { Address = address - 4, Count = 2 },
        RowAddressOverrides = new Dictionary<int, uint> { [1] = address + 100 },
    };

    [Fact]
    public void A_shift_moves_the_table_its_axes_and_its_row_addresses()
    {
        TableDefinition t = Table("T", 0x1000);
        Assert.Equal(1, DefinitionBulkEdit.Apply(new[] { t }, new BulkEditOptions(ChangeAddress: true, AddressOffset: 0x10), 0x10000));
        Assert.Equal(0x1010u, t.Address);
        Assert.Equal(0x1008u, t.XAxis!.Address);
        Assert.Equal(0x100Cu, t.YAxis!.Address);
        Assert.Equal(0x1074u, t.RowAddressOverrides![1]);
    }

    [Fact]
    public void A_negative_shift_moves_addresses_down()
    {
        TableDefinition t = Table("T", 0x1000);
        DefinitionBulkEdit.Apply(new[] { t }, new BulkEditOptions(ChangeAddress: true, AddressOffset: -0x20), 0x10000);
        Assert.Equal(0xFE0u, t.Address);
    }

    [Fact]
    public void A_shift_that_leaves_the_image_changes_nothing_and_names_the_table()
    {
        TableDefinition ok = Table("Fine", 0x1000);
        TableDefinition low = Table("TooLow", 0x10);          // its X axis sits at 0x8; shifting by -0x20 goes below zero
        InvalidOperationException e = Assert.Throws<InvalidOperationException>(() =>
            DefinitionBulkEdit.Apply(new[] { ok, low }, new BulkEditOptions(ChangeAddress: true, AddressOffset: -0x20), 0x10000));
        Assert.Contains("TooLow", e.Message);
        Assert.Equal(0x1000u, ok.Address);
        Assert.Equal(0x10u, low.Address);
    }

    [Fact]
    public void Sign_and_byte_order_apply_to_values_and_byte_order_to_axes()
    {
        TableDefinition t = Table("T", 0x1000);
        DefinitionBulkEdit.Apply(new[] { t }, new BulkEditOptions(ChangeSign: true, Signed: true, ChangeByteOrder: true, LowByteFirst: true), 0x10000);
        Assert.True(t.IsSigned);
        Assert.False(t.IsBigEndian);
        Assert.False(t.XAxis!.IsBigEndian);
        Assert.False(t.YAxis!.IsBigEndian);

        DefinitionBulkEdit.Apply(new[] { t }, new BulkEditOptions(ChangeSign: true, Signed: false, ChangeByteOrder: true, LowByteFirst: false), 0x10000);
        Assert.False(t.IsSigned);
        Assert.True(t.IsBigEndian);
    }

    [Fact]
    public void Nothing_chosen_changes_nothing()
    {
        TableDefinition t = Table("T", 0x1000);
        Assert.Equal(0, DefinitionBulkEdit.Apply(new[] { t }, new BulkEditOptions(ChangeAddress: true, AddressOffset: 0), 0x10000));
        Assert.Equal(0x1000u, t.Address);
        Assert.True(new BulkEditOptions().IsEmpty);
    }

    [Theory]
    [InlineData("16", 16)]
    [InlineData("-16", -16)]
    [InlineData("+16", 16)]
    [InlineData("0x10", 16)]
    [InlineData("-0x10", -16)]
    [InlineData(" 7 ", 7)]
    public void Offsets_are_read_as_decimal_or_hex_whole_numbers(string text, int expected)
    {
        Assert.True(BulkEditPage.TryParseOffset(text, out int value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("--4")]
    public void Offsets_that_are_not_whole_numbers_are_refused(string text) => Assert.False(BulkEditPage.TryParseOffset(text, out _));

    [Fact]
    public async Task The_session_definition_is_shifted_and_one_undo_restores_it()
    {
        byte[] image = SyntheticPcm.Stock(SyntheticPcm.P01Size, 12212156, 4);
        string binPath = Path.Combine(this.scratch, "stock.bin");
        await File.WriteAllBytesAsync(binPath, image);
        TuneViewModel tune = new();
        await tune.OpenBinAsync(binPath);
        tune.ApplyDefinition(null, Table("Probe", 0x2000));
        Assert.Contains(tune.AllTables, t => t.Name == "Probe" && t.Address == 0x2000);

        Assert.True(tune.BulkEditDefinitions(new BulkEditOptions(ChangeAddress: true, AddressOffset: 0x100)), tune.Status);
        Assert.Equal(0x2100u, tune.AllTables.Single(t => t.Name == "Probe").Address);
        Assert.True(tune.CanUndoBulkEdit);

        tune.UndoBulkEdit();
        Assert.Equal(0x2000u, tune.AllTables.Single(t => t.Name == "Probe").Address);
        Assert.False(tune.CanUndoBulkEdit);
    }

    [Fact]
    public async Task A_shift_past_the_end_of_the_BIN_is_refused_with_the_reason()
    {
        byte[] image = SyntheticPcm.Stock(SyntheticPcm.P01Size, 12212156, 4);
        string binPath = Path.Combine(this.scratch, "stock.bin");
        await File.WriteAllBytesAsync(binPath, image);
        TuneViewModel tune = new();
        await tune.OpenBinAsync(binPath);
        tune.ApplyDefinition(null, Table("Probe", 0x2000));

        Assert.False(tune.BulkEditDefinitions(new BulkEditOptions(ChangeAddress: true, AddressOffset: image.Length)));
        Assert.Contains("Nothing was changed", tune.Status);
        Assert.Equal(0x2000u, tune.AllTables.Single(t => t.Name == "Probe").Address);
        Assert.False(tune.CanUndoBulkEdit);
    }
}
