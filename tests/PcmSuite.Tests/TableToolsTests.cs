using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>Set equal, Add, and interpolating across or down, on a 3 x 3 table of 8-bit values.</summary>
public class TableToolsTests
{
    private static ValueEditorViewModel Table()
    {
        TableDefinition table = new() { Name = "T", Address = 0, Rows = 3, Columns = 3, ElementBits = 8, ScalingEquation = "X" };
        byte[] bin = { 10, 0, 50, 20, 0, 60, 30, 0, 70, 0, 0, 0 };
        return new ValueEditorViewModel(table, bin, null);
    }

    [Fact]
    public void Set_equal_copies_the_first_selected_cell_to_the_rest()
    {
        ValueEditorViewModel e = Table();
        e.Select(0, 0);
        e.Select(1, 1, extend: true);
        Assert.True(e.SetEqual() > 0);
        Assert.All(new[] { (0, 0), (0, 1), (1, 0), (1, 1) }, p => Assert.Equal(10, e.Scaled(p.Item1, p.Item2)));
        Assert.Equal(50, e.Scaled(0, 2));
    }

    [Fact]
    public void Add_changes_only_the_selected_cell_and_the_whole_table_when_nothing_is_selected()
    {
        ValueEditorViewModel e = Table();
        e.Select(0, 0);
        Assert.Equal(1, e.Add(5));
        Assert.Equal(15, e.Scaled(0, 0));
        Assert.Equal(50, e.Scaled(0, 2));

        e.ClearSelection();
        Assert.Equal(9, e.Add(5));
        Assert.Equal(20, e.Scaled(0, 0));
        Assert.Equal(55, e.Scaled(0, 2));
        Assert.Equal(75, e.Scaled(2, 2));
    }

    [Fact]
    public void Across_blends_each_row_between_its_ends()
    {
        ValueEditorViewModel e = Table();
        e.SelectAll();
        e.InterpolateAcross();
        Assert.Equal(30, e.Scaled(0, 1));
        Assert.Equal(40, e.Scaled(1, 1));
        Assert.Equal(50, e.Scaled(2, 1));
        Assert.Equal(10, e.Scaled(0, 0));
        Assert.Equal(70, e.Scaled(2, 2));
    }

    [Fact]
    public void Down_blends_each_column_between_its_ends()
    {
        ValueEditorViewModel e = Table();
        e.SelectAll();
        e.InterpolateDown();
        Assert.Equal(20, e.Scaled(1, 0));
        Assert.Equal(60, e.Scaled(1, 2));
        Assert.Equal(10, e.Scaled(0, 0));
    }

    [Fact]
    public void Too_small_a_selection_changes_nothing()
    {
        ValueEditorViewModel e = Table();
        e.Select(0, 0);
        e.Select(0, 1, extend: true);
        Assert.Equal(0, e.InterpolateAcross());
        Assert.Equal(0, e.InterpolateDown());
    }
}
