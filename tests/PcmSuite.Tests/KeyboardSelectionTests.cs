using PcmSuite.Tuner.UI.Models;
using PcmSuite.Tuner.UI.ViewModels;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>Shift + arrow keys stretch the cell selection the same way dragging the mouse does, and the Selected Cells commands then act on it.</summary>
public class KeyboardSelectionTests
{
    private static TableDocumentViewModel Make(int rows, int columns)
    {
        var values = new double[rows, columns];
        for (var r = 0; r < rows; r++)
            for (var c = 0; c < columns; c++)
                values[r, c] = r * 10 + c;
        return new TableDocumentViewModel(new TableData { Name = "T", Values = values });
    }

    [Fact]
    public void ShiftDown_StretchesTheSelectionFromTheClickedCell()
    {
        var doc = Make(10, 3);
        doc.SetSelection(2, 1, 2, 1);
        doc.ExtendSelectionBy(1, 0);
        doc.ExtendSelectionBy(1, 0);
        Assert.Equal((2, 4), (doc.SelectionStartRow, doc.SelectionEndRow));
        Assert.Equal((1, 1), (doc.SelectionStartColumn, doc.SelectionEndColumn));
        Assert.Equal(3, doc.SelectedCellCount);
    }

    [Fact]
    public void StretchingBackPastTheStart_FlipsTheSelectionAndKeepsTheAnchor()
    {
        var doc = Make(10, 3);
        doc.SetSelection(5, 1, 5, 1);
        doc.ExtendSelectionBy(-2, 0);
        Assert.Equal((3, 5), (doc.SelectionStartRow, doc.SelectionEndRow));
        doc.ExtendSelectionBy(4, 0);
        Assert.Equal((5, 7), (doc.SelectionStartRow, doc.SelectionEndRow));
    }

    [Fact]
    public void TheSelectionStopsAtTheEdgesOfTheTable()
    {
        var doc = Make(4, 3);
        doc.SetSelection(1, 1, 1, 1);
        doc.ExtendSelectionBy(100, 100);
        Assert.Equal((1, 3), (doc.SelectionStartRow, doc.SelectionEndRow));
        Assert.Equal((1, 2), (doc.SelectionStartColumn, doc.SelectionEndColumn));
        doc.ExtendSelectionBy(-100000, -100000);
        Assert.Equal((0, 1), (doc.SelectionStartRow, doc.SelectionEndRow));
        Assert.Equal((0, 1), (doc.SelectionStartColumn, doc.SelectionEndColumn));
    }

    [Fact]
    public void ASelectionMadeWithTheMouse_CanBeStretchedFromItsStartingCorner()
    {
        var doc = Make(10, 5);
        doc.SetSelection(6, 3, 4, 1); // dragged up and to the left
        doc.ExtendSelectionBy(-1, 0);
        Assert.Equal((3, 6), (doc.SelectionStartRow, doc.SelectionEndRow));
        Assert.Equal((1, 3), (doc.SelectionStartColumn, doc.SelectionEndColumn));
    }

    [Fact]
    public void SetEqualToTheFirstCell_ActsOnAKeyboardSelection()
    {
        var doc = Make(6, 2);
        doc.SetSelection(1, 0, 1, 0);
        doc.ExtendSelectionBy(3, 0);
        doc.SetEqualSelectionCommand.Execute(null);
        for (var r = 1; r <= 4; r++)
            Assert.Equal(10, doc.Table.Values[r, 0]);
        Assert.Equal(50, doc.Table.Values[5, 0]);
    }
}
