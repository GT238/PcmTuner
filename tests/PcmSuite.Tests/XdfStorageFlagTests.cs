using PcmSuite.Tuning.Core.Models;
using PcmSuite.Tuning.Core.Parsers;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>
/// How the XDF says a value is stored: signed or not (mmedtypeflags bit 0x01) and whether a table is stored column by column
/// (mmedtypeflags bit 0x04). Reading these wrongly shows wrong numbers and writes edits into the wrong cells.
/// </summary>
public class XdfStorageFlagTests
{
    private const string Xdf = """
        <XDFFORMAT version="1.70">
          <XDFHEADER><CATEGORY index="0x0" name="Test"/></XDFHEADER>
          <XDFCONSTANT uniqueid="0x1">
            <title>Signed by flag only</title>
            <CATEGORYMEM index="0" category="1"/>
            <EMBEDDEDDATA mmedtypeflags="0x01" mmedaddress="0x10" mmedelementsizebits="16" mmedmajorstridebits="0" mmedminorstridebits="0"/>
            <datatype>0</datatype>
            <MATH equation="X"><VAR id="X"/></MATH>
          </XDFCONSTANT>
          <XDFCONSTANT uniqueid="0x2">
            <title>Unsigned</title>
            <CATEGORYMEM index="0" category="1"/>
            <EMBEDDEDDATA mmedaddress="0x12" mmedelementsizebits="16"/>
            <datatype>0</datatype>
            <MATH equation="X"><VAR id="X"/></MATH>
          </XDFCONSTANT>
          <XDFCONSTANT uniqueid="0x3">
            <title>Little endian by flag</title>
            <CATEGORYMEM index="0" category="1"/>
            <EMBEDDEDDATA mmedtypeflags="0x10" mmedaddress="0x14" mmedelementsizebits="16"/>
            <MATH equation="X"><VAR id="X"/></MATH>
          </XDFCONSTANT>
          <XDFTABLE uniqueid="0x4">
            <title>Column by column</title>
            <CATEGORYMEM index="0" category="1"/>
            <XDFAXIS id="z">
              <EMBEDDEDDATA mmedtypeflags="0x04" mmedaddress="0x20" mmedelementsizebits="8" mmedrowcount="3" mmedcolcount="2" mmedmajorstridebits="0" mmedminorstridebits="0"/>
              <MATH equation="X"><VAR id="X"/></MATH>
            </XDFAXIS>
          </XDFTABLE>
          <XDFTABLE uniqueid="0x5">
            <title>Row by row</title>
            <CATEGORYMEM index="0" category="1"/>
            <XDFAXIS id="z">
              <EMBEDDEDDATA mmedaddress="0x20" mmedelementsizebits="8" mmedrowcount="3" mmedcolcount="2"/>
              <MATH equation="X"><VAR id="X"/></MATH>
            </XDFAXIS>
          </XDFTABLE>
        </XDFFORMAT>
        """;

    private static List<TableDefinition> Parse(string xml)
    {
        string path = Path.Combine(Path.GetTempPath(), "pcmsuite-flags-" + Guid.NewGuid().ToString("N") + ".xdf");
        try
        {
            File.WriteAllText(path, xml);
            return XdfParser.Parse(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] Bin()
    {
        byte[] bin = new byte[0x40];
        bin[0x10] = 0xFC; bin[0x11] = 0x00;     // -1024 signed, 64512 unsigned
        bin[0x12] = 0xFC; bin[0x13] = 0x00;
        bin[0x14] = 0x34; bin[0x15] = 0x12;     // 0x1234 little endian
        for (int i = 0; i < 6; i++) bin[0x20 + i] = (byte)(i + 1);   // 1..6 in memory order
        return bin;
    }

    [Fact]
    public void A_constant_marked_signed_by_its_type_flags_reads_negative()
    {
        TableDefinition t = Parse(Xdf).Single(x => x.Name == "Signed by flag only");
        Assert.True(t.IsSigned);
        Assert.Equal(-1024, t.GetRawValue(Bin(), 0, 0));
    }

    [Fact]
    public void An_unflagged_constant_stays_unsigned()
    {
        TableDefinition t = Parse(Xdf).Single(x => x.Name == "Unsigned");
        Assert.False(t.IsSigned);
        Assert.Equal(64512, t.GetRawValue(Bin(), 0, 0));
    }

    [Fact]
    public void A_constant_honours_the_little_endian_flag()
    {
        TableDefinition t = Parse(Xdf).Single(x => x.Name == "Little endian by flag");
        Assert.False(t.IsBigEndian);
        Assert.Equal(0x1234, t.GetRawValue(Bin(), 0, 0));
    }

    [Fact]
    public void A_table_stored_column_by_column_reads_down_each_column_first()
    {
        // 3 rows x 2 columns, memory order 1..6: column 0 is 1,2,3 and column 1 is 4,5,6.
        TableDefinition t = Parse(Xdf).Single(x => x.Name == "Column by column");
        Assert.True(t.ColumnMajor);
        byte[] bin = Bin();
        Assert.Equal(new double[] { 1, 4, 2, 5, 3, 6 },
            new[] { (0, 0), (0, 1), (1, 0), (1, 1), (2, 0), (2, 1) }.Select(rc => t.GetRawValue(bin, rc.Item1, rc.Item2)).ToArray());
    }

    [Fact]
    public void A_table_without_the_flag_reads_along_each_row_first()
    {
        TableDefinition t = Parse(Xdf).Single(x => x.Name == "Row by row");
        Assert.False(t.ColumnMajor);
        byte[] bin = Bin();
        Assert.Equal(new double[] { 1, 2, 3, 4, 5, 6 },
            new[] { (0, 0), (0, 1), (1, 0), (1, 1), (2, 0), (2, 1) }.Select(rc => t.GetRawValue(bin, rc.Item1, rc.Item2)).ToArray());
    }

    [Fact]
    public void Writing_a_cell_of_a_column_by_column_table_changes_the_byte_it_reads_from()
    {
        TableDefinition t = Parse(Xdf).Single(x => x.Name == "Column by column");
        byte[] bin = Bin();
        t.SetRawValue(bin, 2, 0, 99);                  // row 2, column 0 is the third byte in memory
        Assert.Equal(99, bin[0x22]);
        Assert.Equal(new byte[] { 1, 2, 99, 4, 5, 6 }, bin[0x20..0x26]);
    }

    [Fact]
    public void A_column_by_column_table_keeps_its_layout_when_saved_and_read_back()
    {
        TableDefinition t = Parse(Xdf).Single(x => x.Name == "Column by column");
        string path = Path.Combine(Path.GetTempPath(), "pcmsuite-flags-" + Guid.NewGuid().ToString("N") + ".xdf");
        try
        {
            XdfWriter.Write(path, new[] { t }, "OS1 test", "", 0x1000);
            TableDefinition back = XdfParser.Parse(path).Single();
            Assert.True(back.ColumnMajor);
            Assert.Equal(t.GetRawValue(Bin(), 1, 0), back.GetRawValue(Bin(), 1, 0));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_signed_constant_keeps_its_sign_when_saved_and_read_back()
    {
        TableDefinition t = Parse(Xdf).Single(x => x.Name == "Signed by flag only");
        string path = Path.Combine(Path.GetTempPath(), "pcmsuite-flags-" + Guid.NewGuid().ToString("N") + ".xdf");
        try
        {
            XdfWriter.Write(path, new[] { t }, "OS1 test", "", 0x1000);
            Assert.True(XdfParser.Parse(path).Single().IsSigned);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
