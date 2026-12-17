using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.Tests;

[Collection("ScratchEnvironment")]
public sealed class DelimitedImportTests : IDisposable
{
    private readonly string scratch = Path.Combine(Path.GetTempPath(), "pcmsuite-csv-" + Guid.NewGuid().ToString("N"));
    private readonly string? oldData = Environment.GetEnvironmentVariable("PCMTUNER_DATA");
    private readonly string? oldDocs = Environment.GetEnvironmentVariable("PCMTUNER_DOCS");

    public DelimitedImportTests()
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

    private const string WithHeader =
        "Name,Address,Bits,Rows,Columns,Units,Scale,Equation,Signed,Decimals\n" +
        "Idle RPM Target,0x8000,16,1,1,RPM,,X*0.25,no,0\n" +
        "Fuel Trim,33024,8,4,4,%,,X*0.1953,yes,2\n";

    [Fact]
    public void A_header_row_names_the_columns_and_each_line_becomes_a_definition()
    {
        List<TableDefinition> tables = DelimitedDefinitionImport.Parse(WithHeader, ',', null, true, 0x10000, out List<string> problems);
        Assert.Empty(problems);
        Assert.Equal(2, tables.Count);
        TableDefinition idle = tables[0];
        Assert.Equal(("Idle RPM Target", 0x8000u, 16, 1, 1), (idle.Name, idle.Address, idle.ElementBits, idle.Rows, idle.Columns));
        Assert.Equal("RPM", idle.ZUnits);
        Assert.Equal("X*0.25", idle.ScalingEquation);
        Assert.False(idle.IsSigned);
        TableDefinition trim = tables[1];
        Assert.Equal(33024u, trim.Address);
        Assert.Equal(16, trim.Rows * trim.Columns);
        Assert.True(trim.IsSigned);
        Assert.Equal("Imported", trim.Category);
    }

    [Fact]
    public void Without_a_header_the_given_column_order_is_used_and_tabs_work_too()
    {
        string tsv = "Idle\t0x8000\t8\nSpark\t0x8010\t16\n";
        List<TableDefinition> t = DelimitedDefinitionImport.Parse(tsv, '\t', new[] { "Name", "Address", "Bits" }, false, 0x10000, out _);
        Assert.Equal(new[] { 8, 16 }, t.Select(x => x.ElementBits).ToArray());
        Assert.Equal(0x8010u, t[1].Address);
    }

    [Fact]
    public void Other_spellings_of_a_field_name_are_accepted()
    {
        string csv = "Title,Offset,SizeInBits,RowCount,ColCount,LSBFirst\nT,0x10,16,2,2,true\n";
        TableDefinition t = DelimitedDefinitionImport.Parse(csv, ',', null, true, 0x1000, out _).Single();
        Assert.Equal((2, 2, false), (t.Rows, t.Columns, t.IsBigEndian));
    }

    [Fact]
    public void Quotes_protect_a_delimiter_inside_a_cell()
    {
        string csv = "Name,Address,Description\n\"Idle, target\",0x10,\"He said \"\"hi\"\"\"\n";
        TableDefinition t = DelimitedDefinitionImport.Parse(csv, ',', null, true, 0x1000, out _).Single();
        Assert.Equal("Idle, target", t.Name);
        Assert.Equal("He said \"hi\"", t.Description);
    }

    [Fact]
    public void Lines_that_cannot_be_used_are_skipped_and_each_one_is_explained()
    {
        string csv = "Name,Address,Bits,Equation\n" +
                     "Good,0x10,16,X\n" +
                     "NoAddress,,16,X\n" +
                     "BadBits,0x20,12,X\n" +
                     "PastEnd,0xFFFF,16,X\n" +
                     "BadEquation,0x30,16,X*(\n" +
                     "Good,0x40,16,X\n";
        List<TableDefinition> t = DelimitedDefinitionImport.Parse(csv, ',', null, true, 0x10000, out List<string> problems);
        Assert.Equal(new[] { "Good" }, t.Select(x => x.Name).ToArray());
        Assert.Equal(5, problems.Count);
        Assert.Contains(problems, p => p.StartsWith("Line 3") && p.Contains("address"));
        Assert.Contains(problems, p => p.StartsWith("Line 4") && p.Contains("8, 16 or 32"));
        Assert.Contains(problems, p => p.StartsWith("Line 5") && p.Contains("past the end"));
        Assert.Contains(problems, p => p.StartsWith("Line 7") && p.Contains("twice"));
    }

    [Fact]
    public void A_file_without_Name_and_Address_columns_is_refused()
    {
        Assert.Throws<FormatException>(() => DelimitedDefinitionImport.Parse("Units,Bits\nRPM,16\n", ',', null, true, 0, out _));
        Assert.Throws<FormatException>(() => DelimitedDefinitionImport.Parse("a,b\n", ',', new[] { "Name", "Nonsense" }, false, 0, out _));
    }

    [Fact]
    public void A_bit_mask_makes_a_flag_and_numbers_accept_hex_forms()
    {
        string csv = "Name,Address,Bits,BitMask\nFlag,$20,8,0x01\nOther,1F,8,\n";
        List<TableDefinition> t = DelimitedDefinitionImport.Parse(csv, ',', null, true, 0x1000, out _);
        Assert.Equal((0x20u, 1u), (t[0].Address, t[0].Mask));
        Assert.Equal(0x1Fu, t[1].Address);
    }

    [Fact]
    public async Task Importing_adds_to_the_session_skips_names_already_there_and_one_undo_removes_them()
    {
        byte[] image = SyntheticPcm.Stock(SyntheticPcm.P01Size, 12212156, 4);
        string binPath = Path.Combine(this.scratch, "stock.bin");
        await File.WriteAllBytesAsync(binPath, image);
        string csvPath = Path.Combine(this.scratch, "defs.csv");
        await File.WriteAllTextAsync(csvPath, "Name,Address,Bits\nBrand New,0x3000,16\nAlready There,0x3010,16\n");
        TuneViewModel tune = new();
        await tune.OpenBinAsync(binPath);
        tune.ApplyDefinition(null, new TableDefinition { Name = "Already There", Address = 0x2000 });
        int before = tune.AllTables.Count;

        Assert.Equal(1, tune.ImportDefinitions(csvPath, ',', null, true));
        Assert.Equal(before + 1, tune.AllTables.Count);
        Assert.Contains(tune.AllTables, t => t.Name == "Brand New" && t.Address == 0x3000);
        Assert.Equal(0x2000u, tune.AllTables.Single(t => t.Name == "Already There").Address);   // not overwritten
        Assert.True(tune.CanUndoBulkEdit);

        tune.UndoBulkEdit();
        Assert.Equal(before, tune.AllTables.Count);
        Assert.DoesNotContain(tune.AllTables, t => t.Name == "Brand New");
    }

    [Fact]
    public async Task A_name_indented_with_spaces_is_not_imported_a_second_time()
    {
        byte[] image = SyntheticPcm.Stock(SyntheticPcm.P01Size, 12212156, 4);
        string binPath = Path.Combine(this.scratch, "stock.bin");
        await File.WriteAllBytesAsync(binPath, image);
        string csvPath = Path.Combine(this.scratch, "defs.csv");
        await File.WriteAllTextAsync(csvPath, "Name,Address,Bits\n   Indented Table,0x2000,16\n");
        TuneViewModel tune = new();
        await tune.OpenBinAsync(binPath);
        tune.ApplyDefinition(null, new TableDefinition { Name = "   Indented Table", Address = 0x2000 });
        int before = tune.AllTables.Count;

        Assert.Equal(0, tune.ImportDefinitions(csvPath, ',', null, true));
        Assert.Equal(before, tune.AllTables.Count);
    }

    [Fact]
    public async Task A_file_that_cannot_be_used_adds_nothing_and_says_why()
    {
        byte[] image = SyntheticPcm.Stock(SyntheticPcm.P01Size, 12212156, 4);
        string binPath = Path.Combine(this.scratch, "stock.bin");
        await File.WriteAllBytesAsync(binPath, image);
        string csvPath = Path.Combine(this.scratch, "bad.csv");
        await File.WriteAllTextAsync(csvPath, "Units,Bits\nRPM,16\n");
        TuneViewModel tune = new();
        await tune.OpenBinAsync(binPath);
        int before = tune.AllTables.Count;

        Assert.Equal(-1, tune.ImportDefinitions(csvPath, ',', null, true));
        Assert.Equal(before, tune.AllTables.Count);
        Assert.Contains("Name and Address", tune.Status);
    }
}
