using System.Globalization;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tune;

/// <summary>
/// Builds definitions from a delimited text file (CSV, tab-separated and so on), one table or value per line, as TunerPro's
/// "Import XDF from delimited text" does. Which column holds what is given as a list of field names, or read from a header row.
/// </summary>
public static class DelimitedDefinitionImport
{
    /// <summary>The fields a column can hold, with the other spellings that are accepted for each.</summary>
    public static IReadOnlyDictionary<string, string[]> Fields { get; } = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["Name"] = new[] { "title" },
        ["Description"] = new[] { "desc", "notes" },
        ["Address"] = new[] { "offset", "addr", "offsethex", "zoffsethex" },
        ["Bits"] = new[] { "sizeinbits", "size", "zsizeinbits", "elementbits" },
        ["Rows"] = new[] { "rowcount" },
        ["Columns"] = new[] { "cols", "colcount", "columncount" },
        ["Signed"] = new[] { "zsigned" },
        ["LowByteFirst"] = new[] { "lsbfirst", "zlsbfirst", "littleendian" },
        ["Units"] = new[] { "zunits" },
        ["Equation"] = new[] { "math", "zequation" },
        ["Decimals"] = new[] { "precision", "zprecision", "decimalplaces" },
        ["BitMask"] = new[] { "mask" },
        ["Category"] = new[] { "group" },
        ["XUnits"] = new string[0],
        ["YUnits"] = new string[0],
    };

    /// <summary>The field a column heading or name stands for, or null if it is not one.</summary>
    public static string? FieldNamed(string text)
    {
        string t = text.Trim().Replace(" ", string.Empty).Replace("_", string.Empty);
        foreach ((string field, string[] aliases) in Fields)
        {
            if (field.Equals(t, StringComparison.OrdinalIgnoreCase) || aliases.Any(a => a.Equals(t, StringComparison.OrdinalIgnoreCase)))
            {
                return field;
            }
        }

        return null;
    }

    /// <summary>
    /// Read the text into definitions. <paramref name="columnOrder"/> names the field in each column; when
    /// <paramref name="headerRow"/> is true the first line names them instead and the list is ignored.
    /// Lines that cannot be used are skipped and each is reported in <paramref name="problems"/>; a file whose columns cannot be
    /// worked out (no Name or no Address column) throws <see cref="FormatException"/>.
    /// </summary>
    public static List<TableDefinition> Parse(string text, char delimiter, IReadOnlyList<string>? columnOrder, bool headerRow,
        long imageLength, out List<string> problems)
    {
        problems = new List<string>();
        List<List<string>> lines = Split(text, delimiter);
        int first = 0;
        string?[] columns;
        if (headerRow)
        {
            if (lines.Count == 0)
            {
                throw new FormatException("The file is empty.");
            }

            columns = lines[0].Select(FieldNamed).ToArray();
            first = 1;
        }
        else
        {
            columns = (columnOrder ?? Array.Empty<string>()).Select(c => FieldNamed(c)).ToArray();
            for (int i = 0; i < columns.Length; i++)
            {
                if (columns[i] == null && columnOrder![i].Trim().Length > 0)
                {
                    throw new FormatException($"\"{columnOrder[i].Trim()}\" is not a field name. The fields are: {string.Join(", ", Fields.Keys)}.");
                }
            }
        }

        if (!columns.Contains("Name", StringComparer.OrdinalIgnoreCase) || !columns.Contains("Address", StringComparer.OrdinalIgnoreCase))
        {
            throw new FormatException("The columns must include Name and Address" +
                                      (headerRow ? " (the first line should name the columns)." : "."));
        }

        List<TableDefinition> result = new();
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        for (int i = first; i < lines.Count; i++)
        {
            List<string> cells = lines[i];
            if (cells.All(c => c.Trim().Length == 0))
            {
                continue;
            }

            int lineNumber = i + 1;
            string? Get(string field)
            {
                int at = Array.FindIndex(columns, c => string.Equals(c, field, StringComparison.OrdinalIgnoreCase));
                return at >= 0 && at < cells.Count && cells[at].Trim().Length > 0 ? cells[at].Trim() : null;
            }

            string? name = Get("Name");
            if (name == null)
            {
                problems.Add($"Line {lineNumber}: no name.");
                continue;
            }

            if (!seen.Add(name))
            {
                problems.Add($"Line {lineNumber}: \"{name}\" appears twice in the file; the later one was skipped.");
                continue;
            }

            if (!TryNumber(Get("Address"), out long address) || address < 0)
            {
                problems.Add($"Line {lineNumber}: \"{name}\" has no usable address.");
                continue;
            }

            int bits = 16;
            if (Get("Bits") is { } b && (!int.TryParse(b, NumberStyles.None, CultureInfo.InvariantCulture, out bits) || bits is not (8 or 16 or 32)))
            {
                problems.Add($"Line {lineNumber}: \"{name}\" has size {b}; it must be 8, 16 or 32 bits.");
                continue;
            }

            int rows = 1, cols = 1;
            if ((Get("Rows") is { } r && (!int.TryParse(r, NumberStyles.None, CultureInfo.InvariantCulture, out rows) || rows < 1)) ||
                (Get("Columns") is { } c2 && (!int.TryParse(c2, NumberStyles.None, CultureInfo.InvariantCulture, out cols) || cols < 1)))
            {
                problems.Add($"Line {lineNumber}: \"{name}\" has a row or column count that is not a whole number of at least 1.");
                continue;
            }

            long end = address + (long)rows * cols * (bits / 8);
            if (imageLength > 0 && end > imageLength)
            {
                problems.Add($"Line {lineNumber}: \"{name}\" would end at 0x{end:X}, past the end of the BIN (0x{imageLength:X}).");
                continue;
            }

            string equation = Get("Equation") ?? "X";
            if (!TableDefinition.CheckEquation(equation, out string error))
            {
                problems.Add($"Line {lineNumber}: \"{name}\" has an equation that does not work: {error}");
                continue;
            }

            uint mask = 0;
            if (Get("BitMask") is { } m)
            {
                if (!TryNumber(m, out long maskValue) || maskValue <= 0 || maskValue > uint.MaxValue)
                {
                    problems.Add($"Line {lineNumber}: \"{name}\" has a bit mask that is not a number.");
                    continue;
                }

                mask = (uint)maskValue;
            }

            int decimals = 2;
            if (Get("Decimals") is { } d && !int.TryParse(d, NumberStyles.None, CultureInfo.InvariantCulture, out decimals))
            {
                problems.Add($"Line {lineNumber}: \"{name}\" has decimals that are not a whole number.");
                continue;
            }

            result.Add(new TableDefinition
            {
                Name = name,
                Description = Get("Description") ?? string.Empty,
                Category = Get("Category") ?? "Imported",
                Address = (uint)address,
                ElementBits = bits,
                Rows = rows,
                Columns = cols,
                IsSigned = IsYes(Get("Signed")),
                IsBigEndian = !IsYes(Get("LowByteFirst")),
                ZUnits = Get("Units") ?? string.Empty,
                XUnits = Get("XUnits") ?? string.Empty,
                YUnits = Get("YUnits") ?? string.Empty,
                ScalingEquation = equation,
                DecimalPlaces = decimals,
                Mask = mask,
            });
        }

        return result;
    }

    /// <summary>Whole numbers: decimal, or hexadecimal with a 0x or $ prefix, or hex when it contains A-F.</summary>
    public static bool TryNumber(string? text, out long value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string t = text.Trim();
        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return long.TryParse(t[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        }

        if (t.StartsWith('$'))
        {
            return long.TryParse(t[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        }

        return t.All(char.IsAsciiDigit)
            ? long.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out value)
            : long.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
    }

    private static bool IsYes(string? text) =>
        text != null && (text.Equals("1", StringComparison.Ordinal) || text.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                         text.Equals("yes", StringComparison.OrdinalIgnoreCase) || text.Equals("y", StringComparison.OrdinalIgnoreCase));

    /// <summary>Split text into lines of cells. Quotes protect a delimiter or a line break inside a cell; "" is a quote mark.</summary>
    public static List<List<string>> Split(string text, char delimiter)
    {
        List<List<string>> lines = new();
        List<string> row = new();
        System.Text.StringBuilder cell = new();
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else if (ch == '"')
                {
                    quoted = false;
                }
                else
                {
                    cell.Append(ch);
                }

                continue;
            }

            if (ch == '"' && cell.Length == 0)
            {
                quoted = true;
            }
            else if (ch == delimiter)
            {
                row.Add(cell.ToString());
                cell.Clear();
            }
            else if (ch == '\n' || ch == '\r')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                row.Add(cell.ToString());
                cell.Clear();
                lines.Add(row);
                row = new List<string>();
            }
            else
            {
                cell.Append(ch);
            }
        }

        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            lines.Add(row);
        }

        return lines;
    }
}
