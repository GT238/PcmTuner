using CommunityToolkit.Mvvm.ComponentModel;
using Core = PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tuner.UI.Models;

/// <summary>One table that holds different values in the open BIN and the compare BIN.</summary>
public sealed partial class CompareDiffItem : ObservableObject
{
    public required XdfItem Item { get; init; }
    public Core.TableDefinition Def => Item.Def;
    public required int CellsChanged { get; init; }
    public required int CellsTotal { get; init; }

    public string Title => $"{Item.Name}   ({CellsChanged} of {CellsTotal} cell{(CellsTotal == 1 ? "" : "s")})";
    public string Category => Item.Category ?? "";

    [ObservableProperty]
    private bool _isChecked;
}
