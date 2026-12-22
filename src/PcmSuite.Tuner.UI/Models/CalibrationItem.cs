namespace PcmSuite.Tuner.UI.Models;

public enum CalibrationItemKind
{
    Category,
    Table,
    Scalar,
    Flag,
    Folder,
    Patch
}

public sealed class CalibrationItem
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public CalibrationItemKind Kind { get; init; }
    public string? Description { get; init; }
    public string? Units { get; init; }
    public string? Address { get; init; }
    public XdfItem? Xdf { get; init; }
    public PcmSuite.Tuning.Core.Models.PatchDefinition? Patch { get; init; }
    public List<CalibrationItem> Children { get; init; } = new();
}
