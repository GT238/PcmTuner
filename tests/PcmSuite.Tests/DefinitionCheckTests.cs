using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;
using PcmSuite.Tuning.Core.Seeker;
using Xunit;

namespace PcmSuite.Tests;

public class DefinitionCheckTests
{
    private static TableDefinition T(string name, uint address, int rows = 4, int cols = 1, int bits = 16) =>
        new() { Name = name, Address = address, Rows = rows, Columns = cols, ElementBits = bits };

    private static SeekResult Seek(params TableDefinition[] found) =>
        new(new SignatureLibrary(), found.Select(f => new SeekHit(f, new TableSignature { Pattern = "24 7C @@ @@ @@ @@" }, 0)).ToList(), Array.Empty<SeekMissed>());

    [Fact]
    public void A_table_at_the_address_the_code_holds_is_confirmed()
    {
        var r = DefinitionCheck.Run(new[] { T("Spark Table", 0x1000) }, Seek(T("Spark Table", 0x1000)));
        Assert.Single(r.Confirmed);
        Assert.Empty(r.Moved);
    }

    [Fact]
    public void A_table_the_code_puts_elsewhere_is_reported_with_the_distance()
    {
        var r = DefinitionCheck.Run(new[] { T("Spark Table", 0x1000) }, Seek(T("Spark Table", 0x1010)));
        MovedTable m = Assert.Single(r.Moved);
        Assert.Equal(0x1010u, m.CodeAddress);
        Assert.Equal(0x10, m.Delta);
        Assert.Empty(r.Confirmed);
    }

    [Fact]
    public void Names_are_matched_without_their_ids_or_punctuation()
    {
        var r = DefinitionCheck.Run(new[] { T("B3601 - Spark Table", 0x1000) }, Seek(T("Spark table", 0x1004)));
        Assert.Single(r.Moved);
    }

    [Fact]
    public void A_table_of_another_size_is_noted_and_never_moved()
    {
        var r = DefinitionCheck.Run(new[] { T("Spark Table", 0x1000, rows: 4) }, Seek(T("Spark Table", 0x2000, rows: 8)));
        Assert.Empty(r.Moved);
        Assert.Single(r.Notes);
    }

    [Fact]
    public void Many_tables_off_by_one_distance_are_called_a_variant_shift()
    {
        var defs = Enumerable.Range(0, 5).Select(i => T("Table " + i, (uint)(0x1000 + i * 0x100))).ToArray();
        var found = Enumerable.Range(0, 5).Select(i => T("Table " + i, (uint)(0x1000 + i * 0x100 + 0x40))).ToArray();
        var r = DefinitionCheck.Run(defs, Seek(found));
        Assert.Equal((0x40L, 5), r.CommonShift);
        Assert.Contains("variant", DefinitionCheck.Summary(r));
    }

    [Fact]
    public void Tables_no_signature_speaks_about_are_counted_as_unchecked()
    {
        var r = DefinitionCheck.Run(new[] { T("A", 0x1000), T("B", 0x2000) }, Seek(T("A", 0x1000)));
        Assert.Equal(1, r.Unchecked);
    }

    [Fact]
    public void Correcting_moves_only_the_given_tables_and_leaves_the_originals_alone()
    {
        var a = T("A", 0x1000); var b = T("B", 0x2000);
        var r = DefinitionCheck.Run(new[] { a, b }, Seek(T("A", 0x1010), T("B", 0x2000)));
        var fixedList = DefinitionCheck.Correct(new[] { a, b }, r.Moved);
        Assert.Equal(0x1010u, fixedList[0].Address);
        Assert.Equal(0x2000u, fixedList[1].Address);
        Assert.Equal(0x1000u, a.Address);
    }

    [Fact]
    public void Two_tables_with_one_name_are_not_guessed_between()
    {
        var r = DefinitionCheck.Run(new[] { T("Same", 0x1000), T("Same", 0x2000) }, Seek(T("Same", 0x3000)));
        Assert.Empty(r.Moved);
    }

    [Fact]
    public void Tables_the_Tuner_renamed_by_address_meet_the_signature_of_their_plain_title()
    {
        // Two tables share a title; the Tuner names the earlier "Ratio (0x8AEC)". The code holds the earlier one's address.
        var r = DefinitionCheck.Run(new[] { T("Ratio (0x8AEC)", 0x8AEC), T("Ratio", 0x1961C) }, Seek(T("Ratio", 0x8AEC)));
        Assert.Empty(r.Moved);
        Assert.Single(r.Confirmed);
    }

    private static TableDefinition WithAxes(TableDefinition t, uint x, uint y)
    {
        t.XAxis = new AxisSource { Address = x, Count = t.Columns };
        t.YAxis = new AxisSource { Address = y, Count = t.Rows };
        return t;
    }

    [Fact]
    public void A_moved_table_takes_its_axes_to_the_addresses_the_code_gives()
    {
        var mine = WithAxes(T("Spark", 0x1000, 4, 3), 0x0F00, 0x0F20);
        var code = WithAxes(T("Spark", 0x1100, 4, 3), 0x1000, 0x1030);
        var r = DefinitionCheck.Run(new[] { mine }, Seek(code));
        var fixedList = DefinitionCheck.Correct(new[] { mine }, r.Moved);
        Assert.Equal(0x1100u, fixedList[0].Address);
        Assert.Equal(0x1000u, fixedList[0].XAxis!.Address);
        Assert.Equal(0x1030u, fixedList[0].YAxis!.Address);
        Assert.Equal(0x0F00u, mine.XAxis!.Address);
    }

    [Fact]
    public void A_table_whose_data_is_right_but_axis_is_elsewhere_is_reported_as_axes_only()
    {
        var mine = WithAxes(T("Spark", 0x1000, 4, 3), 0x0F00, 0x0F20);
        var code = WithAxes(T("Spark", 0x1000, 4, 3), 0x0F10, 0x0F20);
        var r = DefinitionCheck.Run(new[] { mine }, Seek(code));
        MovedTable m = Assert.Single(r.Moved);
        Assert.True(m.AxesOnly);
        Assert.Empty(r.Confirmed);
        Assert.Equal(0x1000u, DefinitionCheck.Correct(new[] { mine }, r.Moved)[0].Address);
        Assert.Equal(0x0F10u, DefinitionCheck.Correct(new[] { mine }, r.Moved)[0].XAxis!.Address);
        Assert.Equal(0, r.CommonShift.Count);
    }

    [Fact]
    public void An_axis_the_code_says_nothing_about_stays_where_it_is()
    {
        var mine = WithAxes(T("Spark", 0x1000, 4, 3), 0x0F00, 0x0F20);
        var code = T("Spark", 0x1100, 4, 3);
        var r = DefinitionCheck.Run(new[] { mine }, Seek(code));
        var fixedList = DefinitionCheck.Correct(new[] { mine }, r.Moved);
        Assert.Equal(0x1100u, fixedList[0].Address);
        Assert.Equal(0x0F00u, fixedList[0].XAxis!.Address);
    }
}
