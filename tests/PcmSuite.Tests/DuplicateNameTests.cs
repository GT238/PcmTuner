using PcmSuite.Tuning.Core.Parsers;
using Xunit;

namespace PcmSuite.Tests;

public class DuplicateNameTests
{
    private static string Constant(string title, string address) => $"""
          <XDFCONSTANT uniqueid="0x{address.GetHashCode() & 0xFFFF:X}">
            <title>{title}</title>
            <CATEGORYMEM index="0" category="1"/>
            <EMBEDDEDDATA mmedaddress="{address}" mmedelementsizebits="16"/>
            <MATH equation="X"><VAR id="X"/></MATH>
          </XDFCONSTANT>
        """;

    private static List<PcmSuite.Tuning.Core.Models.TableDefinition> Parse(params string[] items)
    {
        string xml = "<XDFFORMAT version=\"1.70\"><XDFHEADER><CATEGORY index=\"0x0\" name=\"Test\"/></XDFHEADER>" + string.Concat(items) + "</XDFFORMAT>";
        string path = Path.Combine(Path.GetTempPath(), "pcmsuite-dup-" + Guid.NewGuid().ToString("N") + ".xdf");
        try { File.WriteAllText(path, xml); return XdfParser.Parse(path); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Two_tables_with_one_title_at_different_addresses_are_both_kept_with_the_last_keeping_the_name()
    {
        var tables = Parse(Constant("Transfer Case Ratio", "0x1961C"), Constant("Transfer Case Ratio", "0x8AEC"));
        Assert.Equal(2, tables.Count);
        Assert.Equal(0x8AECu, tables.Single(t => t.Name == "Transfer Case Ratio").Address);
        Assert.Equal(0x1961Cu, tables.Single(t => t.Name == "Transfer Case Ratio (0x1961C)").Address);
        Assert.Equal(2, tables.Select(t => t.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void The_same_title_at_the_same_address_is_still_one_table()
    {
        var tables = Parse(Constant("Idle", "0x10"), Constant("Idle", "0x10"));
        Assert.Single(tables);
        Assert.Equal("Idle", tables[0].Name);
    }

    [Fact]
    public void Three_with_one_title_all_get_different_names()
    {
        var tables = Parse(Constant("X", "0x10"), Constant("X", "0x20"), Constant("x", "0x30"));
        Assert.Equal(3, tables.Select(t => t.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Titles_that_are_already_different_are_left_alone()
    {
        var tables = Parse(Constant("A", "0x10"), Constant("B", "0x20"));
        Assert.Equal(new[] { "A", "B" }, tables.Select(t => t.Name).ToArray());
    }

    [Fact]
    public void A_metric_and_imperial_copy_of_one_item_are_both_kept_and_named_by_units()
    {
        string Twin(int level, string units, string equation) => $"""
          <XDFCONSTANT uniqueid="0x{level}" vislevel="{level}">
            <title>Speed Limit</title>
            <EMBEDDEDDATA mmedaddress="0x1EEC6" mmedelementsizebits="16"/>
            <units>{units}</units>
            <MATH equation="{equation}"><VAR id="X"/></MATH>
          </XDFCONSTANT>
        """;
        var tables = Parse(Twin(2, "MPH", "X/128"), Twin(1, "km/h", "X/128*1.609344"));
        Assert.Equal(2, tables.Count);
        Assert.Equal("km/h", tables.Single(t => t.Name == "Speed Limit").ZUnits);
        Assert.Equal("MPH", tables.Single(t => t.Name == "Speed Limit (MPH)").ZUnits);
    }
}
