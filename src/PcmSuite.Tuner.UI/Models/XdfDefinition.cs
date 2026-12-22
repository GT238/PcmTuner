using System.Globalization;
using Core = PcmSuite.Tuning.Core.Models;
using CoreParsers = PcmSuite.Tuning.Core.Parsers;

namespace PcmSuite.Tuner.UI.Models;

/// <summary>
/// One XDF table, scalar, or bit flag. The addressing, byte order, scaling and axis rules all come from
/// PcmTuner's definition engine (<see cref="Core.TableDefinition"/>); this class only shapes them for the screens.
/// </summary>
public sealed class XdfItem
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required Core.TableDefinition Def { get; init; }
    public string? Description { get; init; }
    public string? Units { get; init; }
    public string? Category { get; init; }
    public CalibrationItemKind Kind { get; init; }
    public int Address => (int)Def.Address;
    public int Rows => Def.Rows;
    public int Columns => Def.Columns;
    public int DecimalPlaces => Def.DecimalPlaces;
    public string? RowAxisUnits => string.IsNullOrWhiteSpace(Def.YUnits) ? null : Def.YUnits;
    public string? ColumnAxisUnits => string.IsNullOrWhiteSpace(Def.XUnits) ? null : Def.XUnits;

    public Core.AxisSource? RowSource => Def.YAxis;
    public Core.AxisSource? ColumnSource => Def.XAxis;

    public string AddressText => $"0x{Address:X6}";
}

public sealed class XdfDefinition
{
    public required string Title { get; init; }
    public string? Description { get; init; }
    public required IReadOnlyList<XdfItem> Items { get; init; }
    public IReadOnlyList<Core.TableDefinition> Tables => Items.Select(i => i.Def).ToList();
}

public static class XdfParser
{
    public static XdfDefinition Load(string path)
    {
        var tables = CoreParsers.XdfParser.Parse(path);
        var header = CoreParsers.XdfParser.ReadHeader(path);
        return FromTables(System.IO.Path.GetFileNameWithoutExtension(path), header.Description, tables);
    }

    /// <summary>Shapes a list of table definitions into the items the screens show (also used after a definition is edited).</summary>
    public static XdfDefinition FromTables(string title, string? description, IReadOnlyList<Core.TableDefinition> tables)
    {
        var items = new List<XdfItem>(tables.Count);
        var n = 0;
        foreach (var t in tables)
        {
            var kind = t.Mask != 0 ? CalibrationItemKind.Flag
                : t.SourceKind == "XDFCONSTANT" || (t.Rows == 1 && t.Columns == 1 && t.SourceKind != "XDFTABLE")
                    ? CalibrationItemKind.Scalar
                    : CalibrationItemKind.Table;
            items.Add(new XdfItem
            {
                Id = t.SourceKind.Length > 0 ? $"{t.SourceKind}:{t.SourceIndex}" : $"item:{n}",
                Name = t.Name,
                Def = t,
                Description = string.IsNullOrWhiteSpace(t.Description) ? null : t.Description,
                Units = kind == CalibrationItemKind.Flag ? "on/off" : t.ZUnits,
                Category = string.IsNullOrWhiteSpace(t.Category) ? null : t.Category,
                Kind = kind
            });
            n++;
        }

        return new XdfDefinition
        {
            Title = title,
            Description = description,
            Items = items
        };
    }
}
