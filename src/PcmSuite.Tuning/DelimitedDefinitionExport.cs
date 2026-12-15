using System.Globalization;
using System.Text;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tune;

/// <summary>
/// Writes definitions as comma-separated text, one table or value per line under a header row, in the layout
/// <see cref="DelimitedDefinitionImport"/> reads back, so a definition can be edited in a spreadsheet and imported again.
/// </summary>
public static class DelimitedDefinitionExport
{
    public static readonly string[] Columns =
    {
        "Name", "Address", "Bits", "Rows", "Columns", "Signed", "LowByteFirst", "Units", "Equation",
        "Decimals", "BitMask", "Category", "XUnits", "YUnits", "Description",
    };

    public static string Build(IEnumerable<TableDefinition> tables, char delimiter = ',')
    {
        StringBuilder text = new();
        text.Append(string.Join(delimiter, Columns)).Append("\r\n");
        foreach (TableDefinition t in tables)
        {
            string[] cells =
            {
                t.Name, "0x" + t.Address.ToString("X", CultureInfo.InvariantCulture),
                t.ElementBits.ToString(CultureInfo.InvariantCulture), t.Rows.ToString(CultureInfo.InvariantCulture),
                t.Columns.ToString(CultureInfo.InvariantCulture), t.IsSigned ? "1" : "0", t.IsBigEndian ? "0" : "1",
                t.ZUnits, t.ScalingEquation, t.DecimalPlaces.ToString(CultureInfo.InvariantCulture),
                t.Mask == 0 ? string.Empty : "0x" + t.Mask.ToString("X", CultureInfo.InvariantCulture),
                t.Category, t.XUnits, t.YUnits, t.Description,
            };
            text.Append(string.Join(delimiter, cells.Select(c => Quote(c, delimiter)))).Append("\r\n");
        }

        return text.ToString();
    }

    private static string Quote(string cell, char delimiter) =>
        cell.IndexOfAny(new[] { delimiter, '"', '\r', '\n' }) >= 0 ? "\"" + cell.Replace("\"", "\"\"") + "\"" : cell;
}
