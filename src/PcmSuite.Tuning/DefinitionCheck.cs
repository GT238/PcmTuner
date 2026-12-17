using PcmSuite.Tuning.Core.Models;
using PcmSuite.Tuning.Core.Seeker;

namespace PcmSuite.Tune;

/// <summary>A table whose address the BIN's code disagrees with: the definition says <see cref="Table"/>.Address, the code points at <see cref="CodeAddress"/>.</summary>
public sealed record MovedTable(TableDefinition Table, uint CodeAddress, string Signature, TableDefinition? Found = null)
{
    public long Delta => (long)this.CodeAddress - this.Table.Address;

    /// <summary>The data is where the code says, but an axis stored in the BIN is not.</summary>
    public bool AxesOnly => this.Delta == 0;
}

/// <summary>The outcome of <see cref="DefinitionCheck.Run"/>.</summary>
public sealed class DefinitionCheckResult
{
    /// <summary>Tables whose address the code of the BIN confirms.</summary>
    public IReadOnlyList<TableDefinition> Confirmed { get; init; } = Array.Empty<TableDefinition>();

    /// <summary>Tables the code puts somewhere else, with the same name and shape. These are the ones a correction could fix.</summary>
    public IReadOnlyList<MovedTable> Moved { get; init; } = Array.Empty<MovedTable>();

    /// <summary>Places the code points to that the definition has nothing at, or has a table of another shape at: shown, never changed.</summary>
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();

    /// <summary>How many tables of the definition no signature speaks about, so the check says nothing about them.</summary>
    public int Unchecked { get; init; }

    public int Total { get; init; }

    /// <summary>The distance most moved tables share, and how many do (0 when none moved). Many tables off by one distance is the sign of a variant OS.</summary>
    public (long Delta, int Count) CommonShift { get; init; }
}

/// <summary>
/// Checks a definition against the BIN it is used with. The code of a PCM loads each table's address, and a signature library says how to find
/// that code (see the seeker), so the address the code holds is evidence of where the table really is. Each table of the definition is compared
/// with what the code says: it is confirmed, or it is somewhere else.
/// </summary>
public static class DefinitionCheck
{
    public static DefinitionCheckResult Run(IReadOnlyList<TableDefinition> tables, SeekResult seek)
    {
        // A name that two tables share cannot be matched to one, so only unique names are matched by name.
        Dictionary<string, List<TableDefinition>> byKey = new();
        foreach (TableDefinition t in tables)
        {
            string key = NameKey(t.Name);
            if (!byKey.TryGetValue(key, out List<TableDefinition>? list))
            {
                byKey[key] = list = new List<TableDefinition>();
            }

            list.Add(t);
        }

        HashSet<TableDefinition> spoken = new();
        List<TableDefinition> confirmed = new();
        List<MovedTable> moved = new();
        List<string> notes = new();
        foreach (SeekHit hit in seek.Hits)
        {
            TableDefinition found = hit.Table;
            TableDefinition? match = null;
            if (byKey.TryGetValue(NameKey(found.Name), out List<TableDefinition>? candidates))
            {
                match = candidates.FirstOrDefault(c => c.Address == found.Address) ?? (candidates.Count == 1 ? candidates[0] : null);
            }

            match ??= tables.FirstOrDefault(c => c.Address == found.Address && SameShape(c, found));
            if (match == null)
            {
                bool covered = tables.Any(c => c.RowAddressOverrides == null && Overlaps(c, found));
                notes.Add(covered
                    ? $"The code points at 0x{found.Address:X} for \"{found.Name}\", where the definition has a table of another kind."
                    : $"The code points at 0x{found.Address:X} for \"{found.Name}\", which the definition does not have.");
                continue;
            }

            if (!spoken.Add(match))
            {
                continue;
            }

            bool axesDiffer = SameShape(match, found) && match.RowAddressOverrides == null &&
                              (AxisAt(match.XAxis, found.XAxis) || AxisAt(match.YAxis, found.YAxis));
            if (match.Address == found.Address && !axesDiffer)
            {
                confirmed.Add(match);
            }
            else if (SameShape(match, found) && match.RowAddressOverrides == null)
            {
                moved.Add(new MovedTable(match, found.Address, hit.Signature.Pattern, found));
            }
            else
            {
                notes.Add($"\"{match.Name}\" is at 0x{match.Address:X}; the code points at 0x{found.Address:X} for a table of another size, so it was left alone.");
            }
        }

        (long, int) common = moved.Where(m => !m.AxesOnly).GroupBy(m => m.Delta).OrderByDescending(g => g.Count()).Select(g => (g.Key, g.Count())).FirstOrDefault();
        return new DefinitionCheckResult
        {
            Confirmed = confirmed,
            Moved = moved,
            Notes = notes,
            Unchecked = tables.Count - spoken.Count,
            Total = tables.Count,
            CommonShift = common,
        };
    }

    /// <summary>
    /// The name without what the Tuner adds to tell tables of one title apart, " (0x8AEC)" or " (MPH)", so those tables meet the signature
    /// that was learned under the plain title; the one at the address the code holds is then the match.
    /// </summary>
    private static string NameKey(string name) =>
        SignatureLearner.Key(System.Text.RegularExpressions.Regex.Replace(name, @"\s*\((0x[0-9A-Fa-f]+|[^()]{1,12})\)(\s*#\d+)?\s*$", string.Empty));

    /// <summary>Both have an axis stored in the BIN and the code puts it somewhere else.</summary>
    private static bool AxisAt(AxisSource? mine, AxisSource? code) => mine != null && code != null && mine.Address != code.Address;

    private static bool SameShape(TableDefinition a, TableDefinition b) =>
        a.Rows == b.Rows && a.Columns == b.Columns && a.ElementBits == b.ElementBits;

    private static bool Overlaps(TableDefinition a, TableDefinition b)
    {
        (int s1, int e1) = a.Extent();
        (int s2, int e2) = b.Extent();
        return s1 < e2 && s2 < e1;
    }

    /// <summary>The definitions with each given table's address set to what the code says. Everything else is copied as it is.</summary>
    public static List<TableDefinition> Correct(IReadOnlyList<TableDefinition> tables, IEnumerable<MovedTable> fixes)
    {
        Dictionary<TableDefinition, MovedTable> to = fixes.ToDictionary(f => f.Table);
        List<TableDefinition> result = new(tables.Count);
        foreach (TableDefinition t in tables)
        {
            TableDefinition copy = t.Clone();
            if (to.TryGetValue(t, out MovedTable? fix))
            {
                copy.Address = fix.CodeAddress;
                // An axis stored in the BIN goes where the code says it is, when the code says; otherwise it stays.
                if (fix.Found != null)
                {
                    if (copy.XAxis != null && fix.Found.XAxis != null)
                    {
                        copy.XAxis.Address = fix.Found.XAxis.Address;
                    }

                    if (copy.YAxis != null && fix.Found.YAxis != null)
                    {
                        copy.YAxis.Address = fix.Found.YAxis.Address;
                    }
                }
            }

            result.Add(copy);
        }

        return result;
    }

    /// <summary>A short text of the result for the status line and the report.</summary>
    public static string Summary(DefinitionCheckResult r)
    {
        string text = $"{r.Confirmed.Count:N0} of {r.Total:N0} tables are confirmed by the code of this BIN, {r.Moved.Count:N0} {(r.Moved.Count == 1 ? "is" : "are")} somewhere else, " +
                      $"and {r.Unchecked:N0} have no signature to check them against.";
        if (r.CommonShift.Count >= 3)
        {
            text += $" {r.CommonShift.Count:N0} of the moved tables are {r.CommonShift.Delta:+#;-#;0} bytes away ({(r.CommonShift.Delta >= 0 ? "+" : "-")}0x{Math.Abs(r.CommonShift.Delta):X}), which is what a variant OS looks like.";
        }

        return text;
    }
}
