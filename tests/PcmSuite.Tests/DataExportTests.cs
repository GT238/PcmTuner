using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.Tests;

public class DataExportTests
{
    private static string Export()
    {
        byte[] bin = new byte[0x40];
        bin[0x10] = 0x01; bin[0x11] = 0x00;                           // 256 raw
        for (int i = 0; i < 6; i++) bin[0x20 + i] = (byte)(i + 1);    // 1..6
        TableDefinition scalar = new() { Name = "Pulses", Address = 0x10, ElementBits = 16, ScalingEquation = "X/256", DecimalPlaces = 1 };
        TableDefinition table = new()
        {
            Name = "Grid", Address = 0x20, Rows = 3, Columns = 2, ElementBits = 8, DecimalPlaces = 0,
            XUnits = "kPa", YUnits = "RPM", XLabels = { "20", "40" }, YLabels = { "1000", "2000", "3000" },
        };
        return DataExport.Build(new[] { scalar, table }, bin, null, "test.bin", "test.xdf");
    }

    [Fact]
    public void A_single_value_is_one_SCALAR_line_with_its_scaled_value()
    {
        string line = Export().Replace("\r", "").Split('\n').Single(l => l.StartsWith("SCALAR: Pulses"));
        Assert.Equal("1.0", line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Last());
    }

    [Fact]
    public void A_table_lists_its_axis_headings_and_each_row_with_its_values()
    {
        string[] lines = Export().Replace("\r", "").Split('\n');
        Assert.Contains("TABLE: Grid", lines);
        Assert.Contains(lines, l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries).SequenceEqual(new[] { "20", "40" }));
        Assert.Contains(lines, l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries).SequenceEqual(new[] { "2000", "3", "4" }));
    }

    [Fact]
    public void The_header_names_the_BIN_and_the_definition()
    {
        string text = Export();
        Assert.Contains("SOURCE FILE: test.bin", text);
        Assert.Contains("SOURCE DEFINITION: test.xdf", text);
    }
}
