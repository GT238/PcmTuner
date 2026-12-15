using PcmSuite.Tuning.Core.Models;
using PcmSuite.Tuning.Core.Parsers;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>
/// Cases found by comparing the Tuner's values with TunerPro's own export of the same BIN and XDF
/// (12587603 Latest Release): the two disagreed on these until fixed.
/// </summary>
public class TunerProParityTests
{
    private static TableDefinition Constant(string equation, int bits = 16) => new()
    {
        Address = 0x10, Rows = 1, Columns = 1, ElementBits = bits, ScalingEquation = equation,
    };

    [Theory]
    [InlineData("X*(1000/256)", 24980, 97578.125)]   // H0101 Vehicle Speed Sensor Pulses per Mile
    [InlineData("X*(1/4)", 100, 25)]
    [InlineData("(X*100)/3", 3, 100)]
    [InlineData("X/256", 512, 2)]
    [InlineData("X*0.5+10", 4, 12)]
    public void Equations_divide_whole_numbers_as_ordinary_arithmetic(string equation, double x, double expected)
    {
        Assert.Equal(expected, Constant(equation).ApplyScaling(x), 6);
    }

    [Fact]
    public void An_equation_with_an_exponent_literal_is_not_rewritten()
    {
        Assert.Equal("1E5", TableDefinition.PromoteIntegerLiterals("1E5"));
        Assert.Equal("X*3.0/256.0", TableDefinition.PromoteIntegerLiterals("X*3/256"));
    }

    private static string Wrap(string flags) => $"""
        <XDFFORMAT version="1.70">
          <XDFHEADER><CATEGORY index="0x0" name="Test"/></XDFHEADER>
          <XDFCONSTANT uniqueid="0x1">
            <title>Seed</title>
            <CATEGORYMEM index="0" category="1"/>
            <EMBEDDEDDATA mmedtypeflags="{flags}" mmedaddress="0x10" mmedelementsizebits="16"/>
            <MATH equation="X"><VAR id="X"/></MATH>
          </XDFCONSTANT>
        </XDFFORMAT>
        """;

    private static TableDefinition ParseOne(string xml)
    {
        string path = Path.Combine(Path.GetTempPath(), "pcmsuite-parity-" + Guid.NewGuid().ToString("N") + ".xdf");
        try { File.WriteAllText(path, xml); return XdfParser.Parse(path).Single(); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Flag_0x02_means_the_value_is_stored_low_byte_first_as_TunerPro_reads_it()
    {
        byte[] bin = new byte[0x20];
        bin[0x10] = 0x6D; bin[0x11] = 0x12;   // "Seed 1" in the 12587603 BIN: TunerPro shows 126D
        TableDefinition t = ParseOne(Wrap("0x02"));
        Assert.False(t.IsBigEndian);
        Assert.Equal(0x126D, t.GetRawValue(bin, 0, 0));
    }

    [Fact]
    public void Flag_0x10_is_still_read_as_low_byte_first_and_no_flag_is_high_byte_first()
    {
        byte[] bin = new byte[0x20];
        bin[0x10] = 0x6D; bin[0x11] = 0x12;
        Assert.Equal(0x126D, ParseOne(Wrap("0x10")).GetRawValue(bin, 0, 0));
        Assert.Equal(0x6D12, ParseOne(Wrap("0x00")).GetRawValue(bin, 0, 0));
    }

    [Fact]
    public void A_low_byte_first_value_is_saved_so_TunerPro_reads_it_the_same_way()
    {
        TableDefinition t = ParseOne(Wrap("0x02"));
        string path = Path.Combine(Path.GetTempPath(), "pcmsuite-parity-" + Guid.NewGuid().ToString("N") + ".xdf");
        try
        {
            XdfWriter.Write(path, new[] { t }, "OS1 test", "", 0x1000);
            Assert.Contains("mmedtypeflags=\"0x2\"", File.ReadAllText(path));
            Assert.False(XdfParser.Parse(path).Single().IsBigEndian);
        }
        finally { File.Delete(path); }
    }
}
