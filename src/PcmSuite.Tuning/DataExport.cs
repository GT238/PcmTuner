using System.Globalization;
using System.Text;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tune;

/// <summary>
/// Writes every value of a BIN, as the definition reads it, to plain text: one SCALAR line for each single value and a
/// TABLE block (axis headings, then each row) for each table. The layout follows TunerPro's "Export Data To Text File", so
/// the two programs' exports of the same BIN and definition can be compared line by line.
/// </summary>
public static class DataExport
{
    public static string Build(IEnumerable<TableDefinition> tables, byte[] bin, Func<string, double>? crossRef,
        string binName, string definitionName)
    {
        StringBuilder text = new();
        text.AppendLine("------------------------");
        text.AppendLine("PCM Tuner Bin Data Export");
        text.AppendLine("------------------------");
        text.AppendLine("SOURCE FILE: " + binName);
        text.AppendLine("SOURCE DEFINITION: " + definitionName);
        text.AppendLine();

        foreach (TableDefinition table in tables)
        {
            ValueEditorViewModel values = new(table, bin, crossRef);
            if (values.IsSingleValue)
            {
                text.Append(values.IsFlag ? "FLAG: " : "SCALAR: ")
                    .Append(table.Name.Trim().PadRight(60))
                    .AppendLine(Cell(values, 0, 0));
                continue;
            }

            text.Append("TABLE: ").AppendLine(table.Name.Trim());
            text.AppendLine();

            // Read the whole grid first so the columns can be made wide enough for the longest label or value.
            string[] columnLabels = Enumerable.Range(0, values.Columns).Select(values.ColumnLabel).ToArray();
            string[] rowLabels = Enumerable.Range(0, values.Rows).Select(values.RowLabel).ToArray();
            string[,] cells = new string[values.Rows, values.Columns];
            int cellWidth = 10;
            for (int r = 0; r < values.Rows; r++)
            {
                for (int c = 0; c < values.Columns; c++)
                {
                    cells[r, c] = Cell(values, r, c);
                    cellWidth = Math.Max(cellWidth, cells[r, c].Length + 2);
                }
            }

            cellWidth = Math.Max(cellWidth, columnLabels.Max(l => l.Length + 2));
            int labelWidth = Math.Max(10, rowLabels.Max(l => l.Length + 2));

            text.AppendLine(string.Empty.PadLeft(labelWidth) + table.YUnits.Trim().PadRight(30) + " " + table.XUnits.Trim());
            text.Append(string.Empty.PadLeft(labelWidth));
            foreach (string label in columnLabels)
            {
                text.Append(label.PadLeft(cellWidth));
            }

            text.AppendLine();
            for (int r = 0; r < values.Rows; r++)
            {
                text.Append(rowLabels[r].PadLeft(labelWidth));
                for (int c = 0; c < values.Columns; c++)
                {
                    text.Append(cells[r, c].PadLeft(cellWidth));
                }

                text.AppendLine();
            }

            text.AppendLine();
            text.AppendLine();
        }

        return text.ToString();
    }

    private static string Cell(ValueEditorViewModel values, int row, int column)
    {
        try
        {
            return values.CellText(row, column);
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or FormatException)
        {
            return "?";
        }
    }
}
