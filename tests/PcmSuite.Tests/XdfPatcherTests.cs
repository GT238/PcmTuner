using System.Text;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;
using PcmSuite.Tuning.Core.Parsers;
using Xunit;

namespace PcmSuite.Tests;

[Collection("ScratchEnvironment")]
public class XdfPatcherTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "xdfpatch-" + Guid.NewGuid().ToString("N"));

    public XdfPatcherTests() => Directory.CreateDirectory(this.dir);

    public void Dispose() { try { Directory.Delete(this.dir, true); } catch { } }

    // Odd spacing, entity-encoded line breaks and a non-ASCII byte, which a rewrite of the file would not keep as they are.
    private const string Xdf = "<!-- Written 03/24/2022 -->\r\n<XDFFORMAT version=\"1.70\">\r\n  <XDFHEADER><CATEGORY index=\"0x0\" name=\"Fuel\" /></XDFHEADER>\r\n" +
        "  <XDFTABLE uniqueid=\"0x1\" flags=\"0x0\">\r\n    <title>Spark Table</title>\r\n    <description>Line one.&#013;&#010;Line two \u00E9.</description>\r\n    <CATEGORYMEM index=\"0\" category=\"1\" />\r\n" +
        "    <XDFAXIS id=\"x\" uniqueid=\"0x0\">\r\n      <EMBEDDEDDATA mmedaddress=\"0x2100\" mmedelementsizebits=\"16\" mmedcolcount=\"3\" />\r\n      <indexcount>3</indexcount>\r\n      <MATH equation=\"X\"><VAR id=\"X\" /></MATH>\r\n    </XDFAXIS>\r\n" +
        "    <XDFAXIS id=\"y\" uniqueid=\"0x0\">\r\n      <indexcount>2</indexcount>\r\n      <LABEL index=\"0\" value=\"1\" /><LABEL index=\"1\" value=\"2\" />\r\n      <MATH equation=\"X\"><VAR id=\"X\" /></MATH>\r\n    </XDFAXIS>\r\n" +
        "    <XDFAXIS id=\"z\">\r\n      <EMBEDDEDDATA mmedtypeflags=\"0x00\" mmedaddress=\"0x2000\" mmedelementsizebits=\"16\" mmedrowcount=\"2\" mmedcolcount=\"3\" />\r\n      <decimalpl>1</decimalpl>\r\n      <MATH equation=\"X/10\"><VAR id=\"X\" /></MATH>\r\n    </XDFAXIS>\r\n  </XDFTABLE>\r\n" +
        "  <XDFCONSTANT uniqueid=\"0x2\" flags=\"0x0\">\r\n    <title>Idle Speed</title>\r\n    <EMBEDDEDDATA mmedaddress=\"0x3000\" mmedelementsizebits=\"16\" />\r\n    <units>RPM</units>\r\n    <MATH equation=\"X\"><VAR id=\"X\" /></MATH>\r\n  </XDFCONSTANT>\r\n" +
        "</XDFFORMAT>\r\n";

    private (string Path, List<TableDefinition> Original) Write()
    {
        string path = Path.Combine(this.dir, "test.xdf");
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes(Xdf));
        return (path, XdfParser.Parse(path));
    }

    [Fact]
    public void A_shifted_definition_is_written_back_and_reads_the_same()
    {
        var (path, original) = this.Write();
        var edited = original.Select(t => t.Clone()).ToList();
        DefinitionBulkEdit.Apply(edited, new BulkEditOptions(ChangeAddress: true, AddressOffset: 0x10), 0x10000);

        string outPath = Path.Combine(this.dir, "out.xdf");
        XdfPatchResult r = XdfPatcher.Apply(path, original, edited, outPath);

        Assert.Equal(2, r.Changed);
        Assert.Empty(r.Unsupported);
        var back = XdfParser.Parse(outPath);
        Assert.Equal(0x2010u, back.Single(t => t.Name == "Spark Table").Address);
        Assert.Equal(0x2110u, back.Single(t => t.Name == "Spark Table").XAxis!.Address);
        Assert.Equal(0x3010u, back.Single(t => t.Name == "Idle Speed").Address);
    }

    [Fact]
    public void Only_the_changed_text_differs_from_the_original_file()
    {
        var (path, original) = this.Write();
        var edited = original.Select(t => t.Clone()).ToList();
        edited.Single(t => t.Name == "Idle Speed").Address = 0x3004;
        string outPath = Path.Combine(this.dir, "out.xdf");
        XdfPatcher.Apply(path, original, edited, outPath);

        string a = Encoding.Latin1.GetString(File.ReadAllBytes(path));
        string b = Encoding.Latin1.GetString(File.ReadAllBytes(outPath));
        Assert.Equal(a.Replace("mmedaddress=\"0x3000\"", "mmedaddress=\"0x3004\""), b);
    }

    [Fact]
    public void Sign_and_byte_order_are_written_to_the_type_flags()
    {
        var (path, original) = this.Write();
        var edited = original.Select(t => t.Clone()).ToList();
        var t = edited.Single(x => x.Name == "Spark Table");
        t.IsSigned = true;
        t.IsBigEndian = false;
        string outPath = Path.Combine(this.dir, "out.xdf");
        XdfPatcher.Apply(path, original, edited, outPath);

        var back = XdfParser.Parse(outPath).Single(x => x.Name == "Spark Table");
        Assert.True(back.IsSigned);
        Assert.False(back.IsBigEndian);
        Assert.Contains("mmedtypeflags=\"0x3\"", Encoding.Latin1.GetString(File.ReadAllBytes(outPath)));
    }

    [Fact]
    public void A_missing_type_flags_attribute_is_added()
    {
        var (path, original) = this.Write();
        var edited = original.Select(t => t.Clone()).ToList();
        edited.Single(x => x.Name == "Idle Speed").IsSigned = true;
        string outPath = Path.Combine(this.dir, "out.xdf");
        XdfPatcher.Apply(path, original, edited, outPath);
        Assert.True(XdfParser.Parse(outPath).Single(x => x.Name == "Idle Speed").IsSigned);
    }

    [Fact]
    public void Changes_it_cannot_write_are_reported_not_hidden()
    {
        var (path, original) = this.Write();
        var edited = original.Select(t => t.Clone()).ToList();
        edited[0].RowAddressOverrides = new Dictionary<int, uint> { [0] = 0x2000 };
        edited.Add(new TableDefinition { Name = "Brand new", Address = 0x4000 });
        string outPath = Path.Combine(this.dir, "out.xdf");
        XdfPatchResult r = XdfPatcher.Apply(path, original, edited, outPath);
        Assert.Equal(0, r.Changed);
        Assert.Equal(2, r.Unsupported.Count);
        Assert.Contains("which rows", r.Unsupported[0]);
    }

    [Fact]
    public void Replacing_a_file_keeps_the_old_one_as_a_backup()
    {
        var (path, original) = this.Write();
        var edited = original.Select(t => t.Clone()).ToList();
        edited[0].Address = 0x2002;
        byte[] before = File.ReadAllBytes(path);
        XdfPatchResult r = XdfPatcher.Apply(path, original, edited, path);
        Assert.NotNull(r.BackupPath);
        Assert.Equal(before, File.ReadAllBytes(r.BackupPath!));
        Assert.Equal(0x2002u, XdfParser.Parse(path)[0].Address);
    }

    [Fact]
    public void A_duplicate_stub_at_the_old_address_moves_with_its_table()
    {
        string stub = "  <XDFCONSTANT uniqueid=\"0x9\" flags=\"0x0\">\r\n    <title>Idle Speed</title>\r\n    <EMBEDDEDDATA mmedaddress=\"0x3000\" mmedelementsizebits=\"16\" />\r\n    <MATH equation=\"X\"><VAR id=\"X\" /></MATH>\r\n  </XDFCONSTANT>\r\n";
        string path = Path.Combine(this.dir, "stub.xdf");
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes(Xdf.Replace("</XDFFORMAT>", stub + "</XDFFORMAT>")));
        var original = XdfParser.Parse(path);
        var edited = original.Select(t => t.Clone()).ToList();
        edited.Single(x => x.Name == "Idle Speed").Address = 0x3008;
        string outPath = Path.Combine(this.dir, "out.xdf");
        XdfPatcher.Apply(path, original, edited, outPath);
        string text = Encoding.Latin1.GetString(File.ReadAllBytes(outPath));
        Assert.DoesNotContain("0x3000", text);
    }

    [Fact]
    public void Per_row_addresses_move_with_the_table()
    {
        string rows = "  <XDFTABLE uniqueid=\"0x7\" flags=\"0x0\">\r\n    <title>Row Table</title>\r\n    <XDFAXIS id=\"z\">\r\n      <EMBEDDEDDATA mmedaddress=\"0x5000\" mmedelementsizebits=\"16\" mmedrowcount=\"2\" mmedcolcount=\"1\" />\r\n" +
            "      <MATH row=\"1\"><VAR type=\"address\" address=\"0x5000\" sizeinbits=\"16\" /></MATH>\r\n      <MATH row=\"2\"><VAR type=\"address\" address=\"0x5100\" sizeinbits=\"16\" /></MATH>\r\n" +
            "      <MATH equation=\"X\"><VAR id=\"X\" /></MATH>\r\n    </XDFAXIS>\r\n  </XDFTABLE>\r\n";
        string path = Path.Combine(this.dir, "rows.xdf");
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes(Xdf.Replace("</XDFFORMAT>", rows + "</XDFFORMAT>")));
        var original = XdfParser.Parse(path);
        var edited = original.Select(t => t.Clone()).ToList();
        DefinitionBulkEdit.Apply(edited, new BulkEditOptions(ChangeAddress: true, AddressOffset: 0x10), 0x10000);
        string outPath = Path.Combine(this.dir, "out.xdf");
        XdfPatcher.Apply(path, original, edited, outPath);
        var back = XdfParser.Parse(outPath).Single(t => t.Name == "Row Table");
        Assert.Equal(0x5010u, back.RowAddressOverrides![0]);
        Assert.Equal(0x5110u, back.RowAddressOverrides[1]);
    }

    [Fact]
    public void Name_description_units_decimals_and_equations_are_written()
    {
        var (path, original) = this.Write();
        var edited = original.Select(t => t.Clone()).ToList();
        var t = edited.Single(x => x.Name == "Spark Table");
        t.Name = "Spark Advance <Main> & more";
        t.Description = "New text\nsecond line \u00E9";
        t.ZUnits = "deg";
        t.DecimalPlaces = 3;
        t.ScalingEquation = "X*0.25-64";
        t.XUnits = "RPM";
        var c = edited.Single(x => x.Name == "Idle Speed");
        c.ZUnits = "";                 // removing units
        c.DecimalPlaces = 0;           // adding a decimalpl element the file did not have
        string outPath = Path.Combine(this.dir, "out.xdf");
        XdfPatchResult r = XdfPatcher.Apply(path, original, edited, outPath);

        Assert.Equal(2, r.Changed);
        Assert.Empty(r.Unsupported);
        var back = XdfParser.Parse(outPath);
        var s = back.Single(x => x.Name == "Spark Advance <Main> & more");
        Assert.Equal("New text\nsecond line \u00E9", s.Description.Replace("\r\n", "\n"));
        Assert.Equal("deg", s.ZUnits);
        Assert.Equal(3, s.DecimalPlaces);
        Assert.Equal("X*0.25-64", s.ScalingEquation);
        Assert.Equal("RPM", s.XUnits);
        var i = back.Single(x => x.Name == "Idle Speed");
        Assert.Equal("", i.ZUnits);
        Assert.Equal(0, i.DecimalPlaces);
    }

    [Fact]
    public void An_equation_that_points_at_another_table_is_reported_and_left_as_it_is()
    {
        string link = "  <XDFTABLE uniqueid=\"0x8\" flags=\"0x0\">\r\n    <title>Linked</title>\r\n    <XDFAXIS id=\"z\">\r\n      <EMBEDDEDDATA mmedaddress=\"0x6000\" mmedelementsizebits=\"16\" mmedrowcount=\"1\" mmedcolcount=\"1\" />\r\n" +
            "      <MATH equation=\"X*Y\"><VAR id=\"X\" /><VAR id=\"Y\" type=\"link\" linkid=\"0x2\" /></MATH>\r\n    </XDFAXIS>\r\n  </XDFTABLE>\r\n";
        string path = Path.Combine(this.dir, "link.xdf");
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes(Xdf.Replace("</XDFFORMAT>", link + "</XDFFORMAT>")));
        var original = XdfParser.Parse(path);
        var edited = original.Select(t => t.Clone()).ToList();
        var t = edited.Single(x => x.Name == "Linked");
        Assert.Contains("ref:", t.ScalingEquation);
        t.ScalingEquation = "X*2";
        t.Address = 0x6004;
        string outPath = Path.Combine(this.dir, "out.xdf");
        XdfPatchResult r = XdfPatcher.Apply(path, original, edited, outPath);
        Assert.Single(r.Unsupported);
        var back = XdfParser.Parse(outPath).Single(x => x.Name == "Linked");
        Assert.Equal(0x6004u, back.Address);
        Assert.Contains("ref:", back.ScalingEquation);
    }

    private const string DataBacked = "  <XDFTABLE uniqueid=\"0xA\" flags=\"0x0\">\r\n    <title>Data Axes</title>\r\n" +
        "    <XDFAXIS id=\"x\" uniqueid=\"0x0\">\r\n      <EMBEDDEDDATA mmedaddress=\"0x7100\" mmedelementsizebits=\"16\" mmedcolcount=\"3\" />\r\n      <indexcount>3</indexcount>\r\n      <MATH equation=\"X\"><VAR id=\"X\" /></MATH>\r\n    </XDFAXIS>\r\n" +
        "    <XDFAXIS id=\"y\" uniqueid=\"0x0\">\r\n      <EMBEDDEDDATA mmedaddress=\"0x7200\" mmedelementsizebits=\"16\" mmedrowcount=\"2\" />\r\n      <indexcount>2</indexcount>\r\n      <MATH equation=\"X\"><VAR id=\"X\" /></MATH>\r\n    </XDFAXIS>\r\n" +
        "    <XDFAXIS id=\"z\">\r\n      <EMBEDDEDDATA mmedaddress=\"0x7000\" mmedelementsizebits=\"16\" mmedrowcount=\"2\" mmedcolcount=\"3\" />\r\n      <MATH equation=\"X\"><VAR id=\"X\" /></MATH>\r\n    </XDFAXIS>\r\n  </XDFTABLE>\r\n";

    [Fact]
    public void Rows_columns_and_size_are_written_for_a_table_whose_headings_are_in_the_BIN()
    {
        string path = Path.Combine(this.dir, "size.xdf");
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes(Xdf.Replace("</XDFFORMAT>", DataBacked + "</XDFFORMAT>")));
        var original = XdfParser.Parse(path);
        var edited = original.Select(t => t.Clone()).ToList();
        var t = edited.Single(x => x.Name == "Data Axes");
        t.Rows = 4; t.Columns = 5; t.ElementBits = 8;
        string outPath = Path.Combine(this.dir, "out.xdf");
        XdfPatchResult r = XdfPatcher.Apply(path, original, edited, outPath);
        Assert.Empty(r.Unsupported);
        var back = XdfParser.Parse(outPath).Single(x => x.Name == "Data Axes");
        Assert.Equal(4, back.Rows);
        Assert.Equal(5, back.Columns);
        Assert.Equal(8, back.ElementBits);
        string text = Encoding.Latin1.GetString(File.ReadAllBytes(outPath));
        Assert.Contains("<indexcount>5</indexcount>", text);
        Assert.Contains("<indexcount>4</indexcount>", text);
    }

    [Fact]
    public void Rows_of_a_table_with_label_headings_are_written_with_their_new_labels()
    {
        var (path, original) = this.Write();       // "Spark Table": its row headings are LABEL entries 1 and 2
        var edited = original.Select(t => t.Clone()).ToList();
        var t = edited.Single(x => x.Name == "Spark Table");
        t.Rows = 4;
        t.YLabels = new List<string> { "1", "2", "3", "4" };
        string outPath = Path.Combine(this.dir, "out.xdf");
        XdfPatchResult r = XdfPatcher.Apply(path, original, edited, outPath);
        Assert.Empty(r.Unsupported);
        var back = XdfParser.Parse(outPath).Single(x => x.Name == "Spark Table");
        Assert.Equal(4, back.Rows);
        Assert.Equal(new[] { "1", "2", "3", "4" }, back.YLabels);
        string text = Encoding.Latin1.GetString(File.ReadAllBytes(outPath));
        Assert.Contains("<LABEL index=\"0\" value=\"1\" />", text);   // untouched
        Assert.Contains("<LABEL index=\"3\" value=\"4\" />", text);
    }

    [Fact]
    public void Shrinking_and_renaming_labels_are_written()
    {
        var (path, original) = this.Write();
        var edited = original.Select(t => t.Clone()).ToList();
        var t = edited.Single(x => x.Name == "Spark Table");
        t.Rows = 1;
        t.YLabels = new List<string> { "Idle" };
        string outPath = Path.Combine(this.dir, "out.xdf");
        XdfPatcher.Apply(path, original, edited, outPath);
        var back = XdfParser.Parse(outPath).Single(x => x.Name == "Spark Table");
        Assert.Equal(1, back.Rows);
        Assert.Equal(new[] { "Idle" }, back.YLabels);
    }

    [Fact]
    public void Rows_without_matching_new_labels_are_reported_and_left_alone()
    {
        var (path, original) = this.Write();
        var edited = original.Select(t => t.Clone()).ToList();
        edited.Single(x => x.Name == "Spark Table").Rows = 5;     // labels not supplied
        string outPath = Path.Combine(this.dir, "out.xdf");
        XdfPatchResult r = XdfPatcher.Apply(path, original, edited, outPath);
        Assert.Contains(r.Unsupported, u => u.Contains("fixed labels"));
        Assert.Equal(2, XdfParser.Parse(outPath).Single(x => x.Name == "Spark Table").Rows);
    }

    [Fact]
    public void A_flags_bit_mask_is_written()
    {
        string flag = "  <XDFFLAG uniqueid=\"0xB\" flags=\"0x0\">\r\n    <title>A Flag</title>\r\n    <EMBEDDEDDATA mmedaddress=\"0x8000\" mmedelementsizebits=\"8\" />\r\n    <mask>0x01</mask>\r\n  </XDFFLAG>\r\n";
        string path = Path.Combine(this.dir, "flag.xdf");
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes(Xdf.Replace("</XDFFORMAT>", flag + "</XDFFORMAT>")));
        var original = XdfParser.Parse(path);
        var edited = original.Select(t => t.Clone()).ToList();
        edited.Single(x => x.Name == "A Flag").Mask = 0x40;
        string outPath = Path.Combine(this.dir, "out.xdf");
        XdfPatcher.Apply(path, original, edited, outPath);
        Assert.Equal(0x40u, XdfParser.Parse(outPath).Single(x => x.Name == "A Flag").Mask);
    }

    [Fact]
    public void A_constant_cannot_be_given_rows()
    {
        var (path, original) = this.Write();
        var edited = original.Select(t => t.Clone()).ToList();
        edited.Single(x => x.Name == "Idle Speed").Rows = 3;
        string outPath = Path.Combine(this.dir, "out.xdf");
        XdfPatchResult r = XdfPatcher.Apply(path, original, edited, outPath);
        Assert.Contains(r.Unsupported, u => u.Contains("single value"));
    }
}
