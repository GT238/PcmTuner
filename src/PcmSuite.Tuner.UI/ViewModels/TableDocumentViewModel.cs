using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PcmSuite.Tuner.UI.Models;

namespace PcmSuite.Tuner.UI.ViewModels;

public sealed record CellSelectionInfo(int Row, int Column, double Value, string? RowAxis, string? ColumnAxis);
public sealed record ChangeHistoryEntry(DateTime Timestamp, string Table, int Row, int Column,
    double OldValue, double NewValue, string? RowAxis, string? ColumnAxis, string? Message = null);

public partial class TableDocumentViewModel : ViewModelBase
{
    private sealed record CellChange(int Row, int Column, double OldValue, double NewValue);
    private sealed record AxisLabelChange(bool IsRowAxis, int Index, string OldLabel, string NewLabel);
    private sealed record EditBatch(string Label, IReadOnlyList<CellChange> Changes,
        IReadOnlyList<AxisLabelChange>? AxisChanges = null);

    private readonly double[,] _originalValues;
    private double[,]? _compareValues;
    private readonly Stack<EditBatch> _undoStack = new();
    private readonly Stack<EditBatch> _redoStack = new();

    public TableDocumentViewModel(TableData table, TableData? compareTable = null, XdfItem? item = null)
    {
        Table = table;
        Item = item;
        Title = table.Name;
        _units = table.Units;
        _originalValues = (double[,])table.Values.Clone();
        if (compareTable != null && compareTable.RowCount == table.RowCount
            && compareTable.ColumnCount == table.ColumnCount)
            _compareValues = (double[,])compareTable.Values.Clone();
        (ValueMin, ValueMax) = HeatPalette.GetRange(table.Values);

        var decimals = Math.Clamp(item?.DecimalPlaces ?? 2, 0, 6);
        ValueFormat = decimals == 0 ? "0" : "0." + new string('#', decimals);

        Rows = BuildRows(table, _originalValues, _compareValues, ValueMin, ValueMax, ValueFormat);
        if (_compareValues != null)
            CompareSummary = $"Compare loaded: {CountCompareDifferences()} differing cell(s).";
        XAxisLabels = new ObservableCollection<string>(table.ColumnAxis);
        YAxisLabels = new ObservableCollection<string>(table.RowAxis);
        ColumnHeaders = new ObservableCollection<ColumnHeaderViewModel>(
            XAxisLabels.Select((label, index) => new ColumnHeaderViewModel(this, index, label)));
        SelectedView = "Grid";
    }

    public TableData Table { get; }
    public XdfItem? Item { get; }
    public string Title { get; }

    // Shared with PanelTab so a table and a panel can sit in one tab list.
    public bool IsTable => true;
    public bool IsLog => false;
    public bool IsHistory => false;
    public bool IsCompare => false;
    public string? Description => Table.Description;

    /// <summary>Your own note on this table (kept per BIN, outside the BIN and the XDF).</summary>
    [ObservableProperty] private string _note = "";
    public event Action<string>? NoteEdited;
    partial void OnNoteChanged(string value) => NoteEdited?.Invoke(value);
    public string ValueFormat { get; }
    public double ValueMin { get; }
    public double ValueMax { get; }
    public string ValueMinText => ValueMin.ToString(ValueFormat, CultureInfo.InvariantCulture);
    public string ValueMaxText => ValueMax.ToString(ValueFormat, CultureInfo.InvariantCulture);
    public ObservableCollection<string> XAxisLabels { get; }
    public ObservableCollection<string> YAxisLabels { get; }
    public ObservableCollection<ColumnHeaderViewModel> ColumnHeaders { get; }
    public string? RowAxisUnits => Item?.RowAxisUnits;
    public string? ColumnAxisUnits => Item?.ColumnAxisUnits;
    public bool HasCompare => _compareValues != null;
    public double[,]? CompareValues => _compareValues;

    public string ChartSummary =>
        $"{Table.RowCount} rows × {Table.ColumnCount} cols"
        + (string.IsNullOrWhiteSpace(Units) ? "" : $" • {Units}");

    partial void OnUnitsChanged(string? value) => OnPropertyChanged(nameof(ChartSummary));

    public ObservableCollection<TableRowViewModel> Rows { get; }
    public ObservableCollection<ChangeHistoryEntry> History { get; } = new();

    [ObservableProperty]
    private TableRowViewModel? _selectedRow;

    [ObservableProperty]
    private string? _units;

    [ObservableProperty]
    private string _selectedView;

    [ObservableProperty]
    private CellSelectionInfo? _selectedCell;

    [ObservableProperty]
    private bool _isDirty;

    [ObservableProperty]
    private string _statusText = "Ready";

    [ObservableProperty]
    private string _compareSummary = "No compare file loaded.";

    public string[] ViewModes { get; } = ["Grid", "2D Chart", "3D Surface", "Compare"];

    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;
    public string UndoLabel => CanUndo ? _undoStack.Peek().Label : "";
    public string RedoLabel => CanRedo ? _redoStack.Peek().Label : "";

    public int SelectionStartRow { get; private set; }
    public int SelectionStartColumn { get; private set; }
    public int SelectionEndRow { get; private set; }
    public int SelectionEndColumn { get; private set; }
    public bool HasSelection => Table.RowCount > 0 && Table.ColumnCount > 0;
    public int SelectedCellCount =>
        HasSelection ? (SelectionEndRow - SelectionStartRow + 1) * (SelectionEndColumn - SelectionStartColumn + 1) : 0;

    /// <summary>True when the live cell can be shown on this table (RPM against manifold pressure).</summary>
    public bool LiveSupported => Services.LiveCell.Supports(this, out _);

    /// <summary>The tool tip on the LIVE button: what it does, or why it cannot work on this table.</summary>
    public string LiveHint => Services.LiveCell.Supports(this, out var why)
        ? "Outline the cell the engine is in while the logger is running or a log is playing. Needs engine speed and MAP in the log."
        : why;

    public int LiveRow { get; private set; } = -1;
    public int LiveColumn { get; private set; } = -1;

    /// <summary>Outlines the cell the engine is in right now (-1, -1 for none).</summary>
    public void SetLiveCell(int row, int column)
    {
        if (row == LiveRow && column == LiveColumn) return;
        if (LiveRow >= 0 && LiveRow < Rows.Count && LiveColumn >= 0 && LiveColumn < Rows[LiveRow].Values.Count)
            Rows[LiveRow].Values[LiveColumn].IsLive = false;
        LiveRow = row;
        LiveColumn = column;
        if (row >= 0 && row < Rows.Count && column >= 0 && column < Rows[row].Values.Count)
            Rows[row].Values[column].IsLive = true;
    }

    // The corner a selection was started from and the corner that moves when it is stretched (with the mouse or Shift + arrow keys).
    private int _anchorRow, _anchorColumn, _activeRow, _activeColumn;

    /// <summary>Stretches the selection from where it was started by the given number of rows and columns (what Shift + an arrow key does). Stops at the edges of the table.</summary>
    public void ExtendSelectionBy(int rowDelta, int columnDelta)
    {
        if (Table.RowCount == 0 || Table.ColumnCount == 0) return;
        // A selection made some other way (a click, a paste, an edit) starts from its own top-left corner.
        var known = _anchorRow >= SelectionStartRow && _anchorRow <= SelectionEndRow
                    && _anchorColumn >= SelectionStartColumn && _anchorColumn <= SelectionEndColumn
                    && _activeRow >= SelectionStartRow && _activeRow <= SelectionEndRow
                    && _activeColumn >= SelectionStartColumn && _activeColumn <= SelectionEndColumn;
        if (!known)
        {
            _anchorRow = _activeRow = SelectionStartRow;
            _anchorColumn = _activeColumn = SelectionStartColumn;
        }
        var row = (int)Math.Clamp((long)_activeRow + rowDelta, 0, Table.RowCount - 1);
        var column = (int)Math.Clamp((long)_activeColumn + columnDelta, 0, Table.ColumnCount - 1);
        SetSelection(_anchorRow, _anchorColumn, row, column);
    }

    /// <summary>The cell the stretched selection currently ends on (so the grid can scroll to it).</summary>
    public (int Row, int Column) SelectionActiveCell => (_activeRow, _activeColumn);

    public void SetSelection(int row1, int col1, int row2, int col2)
    {
        if (Table.RowCount == 0 || Table.ColumnCount == 0) return;
        _anchorRow = Math.Clamp(row1, 0, Table.RowCount - 1);
        _anchorColumn = Math.Clamp(col1, 0, Table.ColumnCount - 1);
        _activeRow = Math.Clamp(row2, 0, Table.RowCount - 1);
        _activeColumn = Math.Clamp(col2, 0, Table.ColumnCount - 1);
        var r1 = Math.Clamp(Math.Min(row1, row2), 0, Table.RowCount - 1);
        var r2 = Math.Clamp(Math.Max(row1, row2), 0, Table.RowCount - 1);
        var c1 = Math.Clamp(Math.Min(col1, col2), 0, Table.ColumnCount - 1);
        var c2 = Math.Clamp(Math.Max(col1, col2), 0, Table.ColumnCount - 1);
        if (r1 == SelectionStartRow && r2 == SelectionEndRow && c1 == SelectionStartColumn && c2 == SelectionEndColumn)
            return;
        SelectionStartRow = r1;
        SelectionEndRow = r2;
        SelectionStartColumn = c1;
        SelectionEndColumn = c2;
        OnPropertyChanged(nameof(SelectedCellCount));
        foreach (var row in Rows)
            for (var c = 0; c < row.Values.Count; c++)
                row.Values[c].IsSelected = row.RowIndex >= r1 && row.RowIndex <= r2 && c >= c1 && c <= c2;
    }

    /// <summary>Sets many cells to the values given (display values) as one undoable edit. Returns how many changed.</summary>
    public int ApplyScaled(IEnumerable<(int Row, int Column, double Value)> cells, string label)
    {
        var changes = new List<CellChange>();
        foreach (var (row, col, value) in cells)
        {
            if (row < 0 || row >= Table.RowCount || col < 0 || col >= Table.ColumnCount) continue;
            var next = Math.Round(value, 4);
            if (Math.Abs(Table.Values[row, col] - next) < 0.000001) continue;
            changes.Add(new CellChange(row, col, Table.Values[row, col], next));
        }
        ApplyChanges(label, changes, summarizeHistory: true);
        return changes.Count;
    }

    public void OnCellEdited(int rowIndex, int colIndex, double newValue)
    {
        if (rowIndex < 0 || rowIndex >= Table.RowCount || colIndex < 0 || colIndex >= Table.ColumnCount)
            return;

        var oldValue = Table.Values[rowIndex, colIndex];
        if (Math.Abs(oldValue - newValue) < 0.000001)
            return;

        ApplyChanges("Cell edit", [new CellChange(rowIndex, colIndex, oldValue, newValue)]);
        SetSelection(rowIndex, colIndex, rowIndex, colIndex);
    }

    public event Action<ChangeHistoryEntry>? HistoryChanged;

    /// <summary>Edits a row-axis label (undoable; marks the table dirty when the axis is BIN-backed).</summary>
    public void SetRowLabel(int rowIndex, string? label)
    {
        var next = (label ?? string.Empty).Trim();
        if (rowIndex < 0 || rowIndex >= YAxisLabels.Count || next == YAxisLabels[rowIndex]) return;

        var old = YAxisLabels[rowIndex];
        YAxisLabels[rowIndex] = next;
        if (rowIndex < Rows.Count) Rows[rowIndex].RowLabel = next;

        var change = new AxisLabelChange(true, rowIndex, old, next);
        _undoStack.Push(new EditBatch($"Row axis '{old}' → '{next}'", [], [change]));
        _redoStack.Clear();
        RecordAxisEdit(change);
        if (Item?.RowSource != null) IsDirty = true;
    }

    /// <summary>Edits a column-axis label (undoable; marks the table dirty when the axis is BIN-backed).</summary>
    public void SetColumnLabel(int columnIndex, string? label)
    {
        var next = (label ?? string.Empty).Trim();
        if (columnIndex < 0 || columnIndex >= XAxisLabels.Count || next == XAxisLabels[columnIndex]) return;

        var old = XAxisLabels[columnIndex];
        XAxisLabels[columnIndex] = next;
        SyncColumnHeader(columnIndex, next);

        var change = new AxisLabelChange(false, columnIndex, old, next);
        _undoStack.Push(new EditBatch($"Column axis '{old}' → '{next}'", [], [change]));
        _redoStack.Clear();
        RecordAxisEdit(change);
        if (Item?.ColumnSource != null) IsDirty = true;
    }

    internal void SyncColumnHeader(int columnIndex, string label)
    {
        if (columnIndex >= 0 && columnIndex < ColumnHeaders.Count)
            ColumnHeaders[columnIndex].SetLabelFromDocument(label);
    }

    private void RecordAxisEdit(AxisLabelChange change)
    {
        var entry = new ChangeHistoryEntry(DateTime.Now, Title, -1, -1, 0, 0,
            change.OldLabel, change.NewLabel,
            $"{(change.IsRowAxis ? "Row" : "Column")} axis {change.Index}: '{change.OldLabel}' → '{change.NewLabel}'");
        History.Insert(0, entry);
        HistoryChanged?.Invoke(entry);
        StatusText = entry.Message!;
        NotifyHistoryState();
        OnPropertyChanged(change.IsRowAxis ? nameof(YAxisLabels) : nameof(XAxisLabels));
    }

    private void ApplyAxisChanges(EditBatch batch, bool undo)
    {
        foreach (var change in batch.AxisChanges ?? [])
        {
            var labels = change.IsRowAxis ? YAxisLabels : XAxisLabels;
            if (change.Index < 0 || change.Index >= labels.Count) continue;
            var value = undo ? change.OldLabel : change.NewLabel;
            labels[change.Index] = value;
            if (change.IsRowAxis && change.Index < Rows.Count) Rows[change.Index].RowLabel = value;
            if (!change.IsRowAxis) SyncColumnHeader(change.Index, value);
            var entry = new ChangeHistoryEntry(DateTime.Now, Title, -1, -1, 0, 0,
                undo ? change.NewLabel : change.OldLabel, value,
                $"{(undo ? "Undo" : "Redo")} {(change.IsRowAxis ? "row" : "column")} axis {change.Index}: '{value}'");
            History.Insert(0, entry);
            HistoryChanged?.Invoke(entry);
            OnPropertyChanged(change.IsRowAxis ? nameof(YAxisLabels) : nameof(XAxisLabels));
        }
        StatusText = (undo ? "Undo: " : "Redo: ") + batch.Label;
        NotifyHistoryState();
    }

    public void Undo()
    {
        if (!CanUndo) return;
        var batch = _undoStack.Pop();
        if (batch.AxisChanges is { Count: > 0 })
        {
            ApplyAxisChanges(batch, undo: true);
        }
        else
        {
            var reversed = batch.Changes
                .Select(c => c with { OldValue = c.NewValue, NewValue = c.OldValue })
                .ToList();
            ApplyChanges($"Undo: {batch.Label}", reversed, fromHistory: true,
                summarizeHistory: batch.Changes.Count > 1);
        }
        _redoStack.Push(batch);
        NotifyHistoryState();
        if (batch.AxisChanges is not { Count: > 0 })
            LogStatus($"Undid {batch.Label} ({batch.Changes.Count} cell(s)).");
    }

    public void Redo()
    {
        if (!CanRedo) return;
        var batch = _redoStack.Pop();
        if (batch.AxisChanges is { Count: > 0 })
        {
            ApplyAxisChanges(batch, undo: false);
        }
        else
        {
            ApplyChanges($"Redo: {batch.Label}", batch.Changes.ToList(), fromHistory: true,
                summarizeHistory: batch.Changes.Count > 1);
        }
        _undoStack.Push(batch);
        NotifyHistoryState();
        if (batch.AxisChanges is not { Count: > 0 })
            LogStatus($"Redid {batch.Label} ({batch.Changes.Count} cell(s)).");
    }

    public string GetSelectionAsTsv()
    {
        var sb = new StringBuilder();
        for (var r = SelectionStartRow; r <= SelectionEndRow; r++)
        {
            for (var c = SelectionStartColumn; c <= SelectionEndColumn; c++)
            {
                if (c > SelectionStartColumn) sb.Append('\t');
                sb.Append(Rows[r].Values[c].Value.ToString("0.####", CultureInfo.InvariantCulture));
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    public void PasteValues(double[,] values, double scale)
    {
        var changes = new List<CellChange>();
        for (var r = 0; r < values.GetLength(0); r++)
        for (var c = 0; c < values.GetLength(1); c++)
        {
            var row = SelectionStartRow + r;
            var col = SelectionStartColumn + c;
            if (row >= Table.RowCount || col >= Table.ColumnCount) continue;
            var next = Math.Round(values[r, c] * scale, 4);
            if (Math.Abs(Table.Values[row, col] - next) < 0.000001) continue;
            changes.Add(new CellChange(row, col, Table.Values[row, col], next));
        }
        ApplyChanges(scale == 1 ? "Paste" : $"Paste ×{scale:0%}", changes);
    }

    public void AdjustSelection(double delta)
    {
        var changes = BuildSelectionChanges(v => Math.Round(v + delta, 4));
        ApplyChanges(delta >= 0 ? "Increment" : "Decrement", changes, summarizeHistory: changes.Count > 1);
    }

    public void AddAmountToSelection(double amount)
    {
        var changes = BuildSelectionChanges(v => Math.Round(v + amount, 4));
        ApplyChanges($"Add {amount:+0.####;-0.####}", changes, summarizeHistory: changes.Count > 1);
    }

    public void ScaleSelection(double factor)
    {
        var changes = BuildSelectionChanges(v => Math.Round(v * factor, 4));
        ApplyChanges($"Scale ×{factor:0%}", changes, summarizeHistory: changes.Count > 1);
    }

    public void ClearSelection()
    {
        var changes = BuildSelectionChanges(_ => 0);
        ApplyChanges("Clear", changes, summarizeHistory: changes.Count > 1);
    }

    public string BuildDiffReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{PcmSuite.Base.UI.Services.AppIdentity.NameUpper} - DIFFERENCE REPORT");
        sb.AppendLine($"Table      : {Title}");
        sb.AppendLine($"Units      : {Units}");
        sb.AppendLine($"Generated  : {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        if (_compareValues is null)
        {
            sb.AppendLine();
            sb.AppendLine("No compare data loaded for this table.");
            return sb.ToString();
        }

        var higher = 0;
        var lower = 0;
        for (var r = 0; r < Table.RowCount; r++)
        for (var c = 0; c < Table.ColumnCount; c++)
        {
            var current = Table.Values[r, c];
            var compare = _compareValues[r, c];
            if (Math.Abs(current - compare) <= 0.000001) continue;
            if (current > compare) higher++; else lower++;
        }

        sb.AppendLine($"Deltas     : {higher + lower} ({higher} higher, {lower} lower)");
        sb.AppendLine();
        sb.AppendLine("  Row axis x Column axis       Current   Compare     Delta");
        for (var r = 0; r < Table.RowCount; r++)
        for (var c = 0; c < Table.ColumnCount; c++)
        {
            var current = Table.Values[r, c];
            var compare = _compareValues[r, c];
            if (Math.Abs(current - compare) <= 0.000001) continue;
            var rowAxis = r < YAxisLabels.Count ? YAxisLabels[r] : r.ToString();
            var colAxis = c < XAxisLabels.Count ? XAxisLabels[c] : c.ToString();
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  {0,8} x {1,-8}       {2,8:0.##} {3,9:0.##} {4,9:+0.##;-0.##;0.##}",
                rowAxis, colAxis, current, compare, current - compare));
        }
        return sb.ToString();
    }

    /// <summary>Averages each selected cell with its neighbours inside the selection; the four corners stay as they are.</summary>
    [RelayCommand]
    private void SmoothSelection()
    {
        if (!HasSelection || SelectionEndRow <= SelectionStartRow || SelectionEndColumn <= SelectionStartColumn)
        {
            LogStatus("Smooth: select a block at least two rows tall and two columns wide.");
            return;
        }
        var snapshot = (double[,])Table.Values.Clone();
        var changes = new List<CellChange>();
        for (var r = SelectionStartRow; r <= SelectionEndRow; r++)
        for (var c = SelectionStartColumn; c <= SelectionEndColumn; c++)
        {
            if ((r == SelectionStartRow || r == SelectionEndRow) && (c == SelectionStartColumn || c == SelectionEndColumn)) continue;
            var sum = snapshot[r, c];
            var count = 1;
            if (r > SelectionStartRow) { sum += snapshot[r - 1, c]; count++; }
            if (r < SelectionEndRow) { sum += snapshot[r + 1, c]; count++; }
            if (c > SelectionStartColumn) { sum += snapshot[r, c - 1]; count++; }
            if (c < SelectionEndColumn) { sum += snapshot[r, c + 1]; count++; }
            var smoothed = Math.Round(sum / count, 4);
            if (Math.Abs(smoothed - snapshot[r, c]) > 0.000001)
                changes.Add(new CellChange(r, c, snapshot[r, c], smoothed));
        }
        ApplyChanges("Smooth", changes, summarizeHistory: true);
    }

    /// <summary>Fills the selected block by blending between its four corners; the corners stay as they are.</summary>
    [RelayCommand]
    private void InterpolateSelection()
    {
        if (!HasSelection || SelectedCellCount < 2)
        {
            LogStatus("Interpolate: select a block of cells first.");
            return;
        }
        double v00 = Table.Values[SelectionStartRow, SelectionStartColumn];
        double v01 = Table.Values[SelectionStartRow, SelectionEndColumn];
        double v10 = Table.Values[SelectionEndRow, SelectionStartColumn];
        double v11 = Table.Values[SelectionEndRow, SelectionEndColumn];
        var changes = new List<CellChange>();
        for (var r = SelectionStartRow; r <= SelectionEndRow; r++)
        {
            var tr = SelectionEndRow > SelectionStartRow ? (double)(r - SelectionStartRow) / (SelectionEndRow - SelectionStartRow) : 0.0;
            for (var c = SelectionStartColumn; c <= SelectionEndColumn; c++)
            {
                if ((r == SelectionStartRow || r == SelectionEndRow) && (c == SelectionStartColumn || c == SelectionEndColumn)) continue;
                var tc = SelectionEndColumn > SelectionStartColumn ? (double)(c - SelectionStartColumn) / (SelectionEndColumn - SelectionStartColumn) : 0.0;
                var v = Math.Round((1 - tr) * ((1 - tc) * v00 + tc * v01) + tr * ((1 - tc) * v10 + tc * v11), 4);
                if (Math.Abs(v - Table.Values[r, c]) > 0.000001)
                    changes.Add(new CellChange(r, c, Table.Values[r, c], v));
            }
        }
        ApplyChanges("Interpolate", changes, summarizeHistory: true);
    }

    /// <summary>Makes every selected cell equal to the first (top-left) one.</summary>
    [RelayCommand]
    private void SetEqualSelection()
    {
        if (!HasSelection) { LogStatus("Set equal: select the cells first."); return; }
        var value = Table.Values[SelectionStartRow, SelectionStartColumn];
        ApplyChanges("Set equal", BuildSelectionChanges(_ => value), summarizeHistory: true);
    }

    /// <summary>Blends each selected row between its first and last selected cell.</summary>
    [RelayCommand]
    private void InterpolateAcrossSelection()
    {
        if (!HasSelection || SelectionEndColumn <= SelectionStartColumn) { LogStatus("Across: select a block at least two columns wide."); return; }
        var changes = new List<CellChange>();
        var span = SelectionEndColumn - SelectionStartColumn;
        for (var r = SelectionStartRow; r <= SelectionEndRow; r++)
        {
            var left = Table.Values[r, SelectionStartColumn];
            var right = Table.Values[r, SelectionEndColumn];
            for (var c = SelectionStartColumn + 1; c < SelectionEndColumn; c++)
            {
                var v = Math.Round(left + (right - left) * (c - SelectionStartColumn) / span, 4);
                if (Math.Abs(v - Table.Values[r, c]) > 0.000001) changes.Add(new CellChange(r, c, Table.Values[r, c], v));
            }
        }
        ApplyChanges("Interpolate across", changes, summarizeHistory: true);
    }

    /// <summary>Blends each selected column between its first and last selected cell.</summary>
    [RelayCommand]
    private void InterpolateDownSelection()
    {
        if (!HasSelection || SelectionEndRow <= SelectionStartRow) { LogStatus("Down: select a block at least two rows tall."); return; }
        var changes = new List<CellChange>();
        var span = SelectionEndRow - SelectionStartRow;
        for (var c = SelectionStartColumn; c <= SelectionEndColumn; c++)
        {
            var top = Table.Values[SelectionStartRow, c];
            var bottom = Table.Values[SelectionEndRow, c];
            for (var r = SelectionStartRow + 1; r < SelectionEndRow; r++)
            {
                var v = Math.Round(top + (bottom - top) * (r - SelectionStartRow) / span, 4);
                if (Math.Abs(v - Table.Values[r, c]) > 0.000001) changes.Add(new CellChange(r, c, Table.Values[r, c], v));
            }
        }
        ApplyChanges("Interpolate down", changes, summarizeHistory: true);
    }

    [RelayCommand]
    private void RevertToOriginal()
    {
        var changes = new List<CellChange>();
        for (int r = 0; r < Table.RowCount; r++)
        for (int c = 0; c < Table.ColumnCount; c++)
        {
            if (Math.Abs(Table.Values[r, c] - _originalValues[r, c]) < 0.000001) continue;
            changes.Add(new CellChange(r, c, Table.Values[r, c], _originalValues[r, c]));
        }
        ApplyChanges("Revert", changes, summarizeHistory: changes.Count > 1);
    }

    private List<CellChange> BuildSelectionChanges(Func<double, double> transform)
    {
        var changes = new List<CellChange>();
        for (var r = SelectionStartRow; r <= SelectionEndRow; r++)
        for (var c = SelectionStartColumn; c <= SelectionEndColumn; c++)
        {
            var next = transform(Table.Values[r, c]);
            if (Math.Abs(next - Table.Values[r, c]) < 0.000001) continue;
            changes.Add(new CellChange(r, c, Table.Values[r, c], next));
        }
        return changes;
    }

    private void ApplyChanges(string label, List<CellChange> changes, bool fromHistory = false,
        bool summarizeHistory = false)
    {
        if (changes.Count == 0)
        {
            LogStatus($"{label}: nothing to change.");
            return;
        }

        foreach (var change in changes)
        {
            Table.Values[change.Row, change.Column] = change.NewValue;
            Rows[change.Row].SetValue(change.Column, change.NewValue);
            Rows[change.Row].RefreshDelta(change.Column,
                _originalValues[change.Row, change.Column], _compareValues?[change.Row, change.Column]);

            if (!summarizeHistory)
            {
                var entry = new ChangeHistoryEntry(
                    DateTime.Now, Title, change.Row, change.Column, change.OldValue, change.NewValue,
                    change.Row < YAxisLabels.Count ? YAxisLabels[change.Row] : null,
                    change.Column < XAxisLabels.Count ? XAxisLabels[change.Column] : null);
                History.Insert(0, entry);
                HistoryChanged?.Invoke(entry);
            }
        }

        if (summarizeHistory)
        {
            var entry = new ChangeHistoryEntry(DateTime.Now, Title, -1, -1, 0, 0, label, $"{changes.Count} cells");
            History.Insert(0, entry);
            HistoryChanged?.Invoke(entry);
        }

        if (!fromHistory)
        {
            _undoStack.Push(new EditBatch(label, changes));
            _redoStack.Clear();
        }

        IsDirty = !ValuesEqual(Table.Values, _originalValues);

        var last = changes[^1];
        SelectedCell = new CellSelectionInfo(last.Row, last.Column, last.NewValue,
            last.Row < YAxisLabels.Count ? YAxisLabels[last.Row] : null,
            last.Column < XAxisLabels.Count ? XAxisLabels[last.Column] : null);

        StatusText = $"{label} - {changes.Count} cell(s)";
        NotifyHistoryState();
    }

    /// <summary>The BIN's bytes changed under this table (a copy from the compare BIN, or its undo): show the fresh values.</summary>
    public void ReloadValues(TableData fresh)
    {
        for (var r = 0; r < Table.RowCount && r < fresh.RowCount; r++)
        for (var c = 0; c < Table.ColumnCount && c < fresh.ColumnCount; c++)
        {
            Table.Values[r, c] = fresh.Values[r, c];
            _originalValues[r, c] = fresh.Values[r, c];
            Rows[r].SetValue(c, fresh.Values[r, c]);
            Rows[r].RefreshDelta(c, _originalValues[r, c], _compareValues?[r, c]);
        }
        IsDirty = false;
    }

    public void MarkSaved()
    {
        for (var r = 0; r < Table.RowCount; r++)
        for (var c = 0; c < Table.ColumnCount; c++)
        {
            _originalValues[r, c] = Table.Values[r, c];
            Rows[r].RefreshDelta(c, _originalValues[r, c], _compareValues?[r, c]);
        }
        IsDirty = false;
        StatusText = "Saved";
    }

    private void NotifyHistoryState()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(UndoLabel));
        OnPropertyChanged(nameof(RedoLabel));
    }

    private void LogStatus(string message)
    {
        StatusText = message;
        HistoryChanged?.Invoke(new ChangeHistoryEntry(DateTime.Now, Title, -1, -1, 0, 0, null, null, message));
    }

    public void SetCompare(TableData compareTable)
    {
        if (compareTable.RowCount != Table.RowCount || compareTable.ColumnCount != Table.ColumnCount)
        {
            CompareSummary = "Compare file dimensions do not match this table.";
            StatusText = CompareSummary;
            return;
        }

        _compareValues = (double[,])compareTable.Values.Clone();
        for (int r = 0; r < Table.RowCount; r++)
        for (int c = 0; c < Table.ColumnCount; c++)
            Rows[r].RefreshDelta(c, _originalValues[r, c], _compareValues[r, c]);

        var diffCount = CountCompareDifferences();
        CompareSummary = $"Compare loaded: {diffCount} differing cell(s).";
        StatusText = CompareSummary;
        OnPropertyChanged(nameof(HasCompare));
    }

    public void ClearCompare()
    {
        _compareValues = null;
        for (int r = 0; r < Table.RowCount; r++)
        for (int c = 0; c < Table.ColumnCount; c++)
            Rows[r].RefreshDelta(c, _originalValues[r, c], null);

        CompareSummary = "No compare file loaded.";
        StatusText = CompareSummary;
        OnPropertyChanged(nameof(HasCompare));
    }

    private int CountCompareDifferences()
    {
        if (_compareValues is null) return 0;
        var count = 0;
        for (var r = 0; r < Table.RowCount; r++)
        for (var c = 0; c < Table.ColumnCount; c++)
            if (Math.Abs(Table.Values[r, c] - _compareValues[r, c]) > 0.000001) count++;
        return count;
    }

    private static ObservableCollection<TableRowViewModel> BuildRows(
        TableData table, double[,] original, double[,]? compare, double min, double max, string valueFormat)
    {
        var rows = new ObservableCollection<TableRowViewModel>();
        for (int r = 0; r < table.RowCount; r++)
        {
            var rowLabel = r < table.RowAxis.Count ? table.RowAxis[r] : r.ToString();
            var cells = new List<CellValueViewModel>(table.ColumnCount);
            for (int c = 0; c < table.ColumnCount; c++)
            {
                cells.Add(new CellValueViewModel(c, table.Values[r, c], original[r, c],
                    compare?[r, c], min, max, valueFormat));
            }
            rows.Add(new TableRowViewModel(r, rowLabel, cells));
        }
        return rows;
    }

    private static bool ValuesEqual(double[,] a, double[,] b)
    {
        if (a.GetLength(0) != b.GetLength(0) || a.GetLength(1) != b.GetLength(1))
            return false;
        for (int r = 0; r < a.GetLength(0); r++)
            for (int c = 0; c < a.GetLength(1); c++)
                if (Math.Abs(a[r, c] - b[r, c]) > 0.000001)
                    return false;
        return true;
    }
}

public partial class TableRowViewModel : ViewModelBase
{
    public TableRowViewModel(int rowIndex, string rowLabel, IList<CellValueViewModel> cells)
    {
        RowIndex = rowIndex;
        _rowLabel = rowLabel;
        Values = new ObservableCollection<CellValueViewModel>(cells);
    }

    public int RowIndex { get; }

    [ObservableProperty]
    private string _rowLabel;

    public ObservableCollection<CellValueViewModel> Values { get; }

    public void SetValue(int colIndex, double value)
    {
        if (colIndex >= 0 && colIndex < Values.Count)
            Values[colIndex].Value = value;
    }

    public void RefreshDelta(int colIndex, double original, double? compare)
    {
        if (colIndex >= 0 && colIndex < Values.Count)
            Values[colIndex].RefreshDelta(original, compare);
    }
}

public partial class CellValueViewModel : ViewModelBase
{
    private readonly double _min;
    private readonly double _max;
    private readonly string _format;

    public CellValueViewModel(int columnIndex, double value, double original, double? compare,
        double min, double max, string format)
    {
        ColumnIndex = columnIndex;
        _min = min;
        _max = max;
        _format = format;
        _value = value;
        _original = original;
        _compare = compare;
        UpdateDerived();
    }

    public int ColumnIndex { get; }

    [ObservableProperty]
    private double _value;

    [ObservableProperty]
    private double _original;

    [ObservableProperty]
    private double? _compare;

    [ObservableProperty]
    private double _delta;

    [ObservableProperty]
    private string _deltaText = "";

    [ObservableProperty]
    private string _valueText = "";

    [ObservableProperty]
    private bool _isChanged;

    /// <summary>True while the logger says the engine is in this cell.</summary>
    [ObservableProperty]
    private bool _isLive;

    /// <summary>True while the cell is inside the block the user selected (drawn with an outline).</summary>
    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isDifferentFromCompare;

    [ObservableProperty]
    private IBrush _heatBrush = Brushes.Transparent;

    [ObservableProperty]
    private IBrush _valueTextBrush = Brushes.White;

    [ObservableProperty]
    private IBrush _cellBorderBrush = Brushes.Transparent;

    partial void OnValueChanged(double value) => UpdateDerived();

    public void RefreshDelta(double original, double? compare)
    {
        Original = original;
        Compare = compare;
        UpdateDerived();
    }

    private void UpdateDerived()
    {
        Delta = Math.Round(Value - Original, 4);
        IsChanged = Math.Abs(Delta) > 0.000001;
        IsDifferentFromCompare = Compare.HasValue && Math.Abs(Value - Compare.Value) > 0.000001;
        DeltaText = IsChanged ? (Delta > 0 ? $"+{Delta:0.####}" : $"{Delta:0.####}") : "";
        ValueText = Value.ToString(_format, CultureInfo.InvariantCulture);

        var span = _max - _min;
        var normalized = span > 0.000001 ? Math.Clamp((Value - _min) / span, 0, 1) : 0.5;
        HeatBrush = HeatPalette.GetBrush(normalized);
        ValueTextBrush = IsChanged ? HeatPalette.ChangedTextBrush : HeatPalette.TextBrush;
        CellBorderBrush = IsDifferentFromCompare ? HeatPalette.CompareBrush : Brushes.Transparent;
    }
}

/// <summary>Header chip for an editable column-axis label; commits on focus loss or Enter.</summary>
public partial class ColumnHeaderViewModel : ViewModelBase
{
    private readonly TableDocumentViewModel _doc;

    public ColumnHeaderViewModel(TableDocumentViewModel doc, int index, string label)
    {
        _doc = doc;
        Index = index;
        _label = label;
    }

    public int Index { get; }

    [ObservableProperty]
    private string _label;

    /// <summary>Pushes a user-typed label into the document (records undo, history, dirty state).</summary>
    public void CommitLabelText(string? text) => _doc.SetColumnLabel(Index, text);

    /// <summary>Updates the displayed label without recording an edit (used by undo/redo).</summary>
    public void SetLabelFromDocument(string label) => Label = label;
}

/// <summary>Blue-to-red thermal ramp used to color tuning table values.</summary>
internal static class HeatPalette
{
    private static readonly (double Stop, Color Color)[] Stops =
    [
        (0.00, Color.FromRgb(18, 58, 90)),
        (0.35, Color.FromRgb(20, 126, 122)),
        (0.60, Color.FromRgb(201, 138, 22)),
        (0.80, Color.FromRgb(242, 106, 27)),
        (1.00, Color.FromRgb(226, 61, 46))
    ];

    // Quantize so brushes are shared instead of allocated per cell refresh.
    private const int Levels = 48;
    private static readonly SolidColorBrush[] Cache = Enumerable.Range(0, Levels + 1)
        .Select(i => new SolidColorBrush(SampleColor(i / (double)Levels)))
        .ToArray();

    public static IBrush TextBrush { get; } = new SolidColorBrush(Color.FromRgb(244, 248, 252));
    public static IBrush ChangedTextBrush { get; } = new SolidColorBrush(Color.FromRgb(255, 196, 120));
    public static IBrush CompareBrush { get; } = new SolidColorBrush(Color.FromRgb(53, 214, 232));

    public static (double Min, double Max) GetRange(double[,] values)
    {
        double min = double.MaxValue, max = double.MinValue;
        foreach (var v in values)
        {
            if (v < min) min = v;
            if (v > max) max = v;
        }
        return min <= max ? (min, max) : (0, 1);
    }

    public static IBrush GetBrush(double normalized) =>
        Cache[(int)Math.Round(Math.Clamp(normalized, 0, 1) * Levels)];

    private static Color SampleColor(double t)
    {
        for (int i = 1; i < Stops.Length; i++)
        {
            if (t > Stops[i].Stop) continue;

            var (loStop, lo) = Stops[i - 1];
            var (hiStop, hi) = Stops[i];
            var k = hiStop - loStop <= 0 ? 0 : (t - loStop) / (hiStop - loStop);
            return Color.FromRgb(
                Lerp(lo.R, hi.R, k),
                Lerp(lo.G, hi.G, k),
                Lerp(lo.B, hi.B, k));
        }
        return Stops[^1].Color;
    }

    private static byte Lerp(byte a, byte b, double k) =>
        (byte)Math.Round(a + (b - a) * k);
}
