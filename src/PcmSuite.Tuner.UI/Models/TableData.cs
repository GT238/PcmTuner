namespace PcmSuite.Tuner.UI.Models;

public sealed class TableData
{
    public required string Name { get; init; }
    public string? Description { get; init; }
    public string? Units { get; init; }
    public IReadOnlyList<string> RowAxis { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ColumnAxis { get; init; } = Array.Empty<string>();
    /// <summary>Row-major values [row, col].</summary>
    public required double[,] Values { get; init; }

    public int RowCount => Values.GetLength(0);
    public int ColumnCount => Values.GetLength(1);
}
