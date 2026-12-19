using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tuning.Core.Parsers;

/// <summary>What one of the two XDFs holds.</summary>
public sealed record XdfSide(string FileName, long Bytes, int Tables, int Constants, int Flags, int DistinctAddresses, string Header, int Checksums)
{
    public int Total => this.Tables + this.Constants + this.Flags;
}

/// <summary>One definition that is in only one of the two files, or that the files disagree about.</summary>
public sealed record XdfDifference(uint Address, string Name, string Detail);

/// <summary>The result of comparing two XDFs: what each holds, what they share, and where they disagree.</summary>
public sealed class XdfComparison
{
    public XdfSide A { get; init; } = null!;
    public XdfSide B { get; init; } = null!;

    /// <summary>Definitions at the same address (and bit mask) in both files.</summary>
    public int Shared { get; init; }

    /// <summary>Shared definitions whose element sizes differ.</summary>
    public int SizeMismatches { get; init; }

    public List<XdfDifference> OnlyInA { get; init; } = new();
    public List<XdfDifference> OnlyInB { get; init; } = new();

    /// <summary>Shared definitions with a different equation that is more than rounding.</summary>
    public List<XdfDifference> ScalingDifferent { get; init; } = new();

    /// <summary>Shared definitions whose equations differ only by a small amount in a number (327.68 against 327.67).</summary>
    public int ScalingRounding { get; init; }

    /// <summary>Shared tables with different rows and columns, other than being turned on their side.</summary>
    public List<XdfDifference> ShapeDifferent { get; init; } = new();

    /// <summary>Shared tables that are the same table with rows and columns swapped (only how it is shown).</summary>
    public int ShapeSwapped { get; init; }

    public bool HasValues { get; init; }

    public string ToText(int maxPerList = 40)
    {
        StringBuilder t = new();
        string a = this.A.FileName, b = this.B.FileName;
        t.AppendLine("A = " + a);
        t.AppendLine("B = " + b);
        t.AppendLine();
        t.AppendLine($"{string.Empty,-20}{"A",12}{"B",12}");
        void Row(string label, string x, string y) => t.AppendLine($"{label,-20}{x,12}{y,12}");
        Row("Tables", this.A.Tables.ToString("N0"), this.B.Tables.ToString("N0"));
        Row("Constants", this.A.Constants.ToString("N0"), this.B.Constants.ToString("N0"));
        Row("Flags", this.A.Flags.ToString("N0"), this.B.Flags.ToString("N0"));
        Row("Distinct addresses", this.A.DistinctAddresses.ToString("N0"), this.B.DistinctAddresses.ToString("N0"));
        Row("Size", Size(this.A.Bytes), Size(this.B.Bytes));
        Row("Checksums defined", this.A.Checksums.ToString("N0"), this.B.Checksums.ToString("N0"));
        t.AppendLine();
        t.AppendLine($"Overlap: {this.Shared:N0} definitions sit at the same address in both" +
                     (this.SizeMismatches == 0 ? ", and their element sizes all match." : $"; {this.SizeMismatches:N0} of them have a different element size."));
        t.AppendLine($"Only in A: {this.OnlyInA.Count:N0}.  Only in B: {this.OnlyInB.Count:N0}.");

        Section(t, $"Only in A ({this.OnlyInA.Count:N0})", this.OnlyInA, maxPerList);
        Section(t, $"Only in B ({this.OnlyInB.Count:N0})", this.OnlyInB, maxPerList);

        t.AppendLine();
        t.AppendLine("Where they disagree");
        t.AppendLine($"  Scaling: {this.ScalingDifferent.Count + this.ScalingRounding:N0} of the {this.Shared:N0} shared items use a different equation; " +
                     $"{this.ScalingRounding:N0} of those are only a rounding difference in a number" +
                     (this.HasValues ? " (values below are read from the open BIN)." : "."));
        Section(t, $"  Scaling that differs by more than rounding ({this.ScalingDifferent.Count:N0})", this.ScalingDifferent, maxPerList);
        t.AppendLine();
        t.AppendLine($"  Table shape: {this.ShapeDifferent.Count + this.ShapeSwapped:N0} shared tables have different dimensions; " +
                     $"{this.ShapeSwapped:N0} are the same table with rows and columns swapped, which only changes how it is shown.");
        Section(t, $"  Dimensions that really differ ({this.ShapeDifferent.Count:N0})", this.ShapeDifferent, maxPerList);

        t.AppendLine();
        t.AppendLine("Where each came from (the file's own header)");
        t.AppendLine("  A: " + (this.A.Header.Length > 0 ? this.A.Header : "no description"));
        t.AppendLine("  B: " + (this.B.Header.Length > 0 ? this.B.Header : "no description"));
        if (this.A.Checksums == 0 || this.B.Checksums == 0)
        {
            t.AppendLine("  A file with no checksum definition cannot correct a checksum for you.");
        }

        t.AppendLine();
        t.AppendLine("This compares what the files say, not which is right. Check a scaling that differs against a BIN or a log before trusting either file.");
        return t.ToString();
    }

    private static string Size(long bytes) => bytes >= 1024 * 1024 ? (bytes / 1048576.0).ToString("0.0", CultureInfo.CurrentCulture) + " MB"
        : (bytes / 1024.0).ToString("0.0", CultureInfo.CurrentCulture) + " KB";

    private static void Section(StringBuilder t, string title, List<XdfDifference> items, int max)
    {
        if (items.Count == 0)
        {
            return;
        }

        t.AppendLine();
        t.AppendLine(title);
        foreach (XdfDifference d in items.Take(max))
        {
            t.AppendLine($"    0x{d.Address:X}  {d.Name}" + (d.Detail.Length > 0 ? "  -  " + d.Detail : string.Empty));
        }

        if (items.Count > max)
        {
            t.AppendLine($"    ...and {items.Count - max:N0} more (Save report has them all)");
        }
    }
}

/// <summary>Compares two XDF files definition by definition, matching them by address.</summary>
public static class XdfComparer
{
    private static readonly Regex Number = new(@"\d+(?:\.\d+)?(?:[eE][-+]?\d+)?", RegexOptions.Compiled);

    /// <summary>How alike two equations are: 0 the same, 1 only a number rounded a little, 2 different.</summary>
    public static int EquationRank(string? a, string? b)
    {
        string x = Normalize(a), y = Normalize(b);
        if (x == y)
        {
            return 0;
        }

        string skeletonX = Number.Replace(x, "#"), skeletonY = Number.Replace(y, "#");
        if (skeletonX != skeletonY)
        {
            return 2;
        }

        MatchCollection nx = Number.Matches(x), ny = Number.Matches(y);
        for (int i = 0; i < nx.Count; i++)
        {
            double p = double.Parse(nx[i].Value, CultureInfo.InvariantCulture), q = double.Parse(ny[i].Value, CultureInfo.InvariantCulture);
            if (Math.Abs(p - q) > 0.001 * Math.Max(Math.Abs(p), Math.Abs(q)))
            {
                return 2;
            }
        }

        return 1;
    }

    private static string Normalize(string? equation)
    {
        string e = Regex.Replace(equation ?? string.Empty, @"\s+", string.Empty).ToUpperInvariant();
        return e.Length == 0 ? "X" : e;
    }

    public static XdfComparison Compare(string pathA, string pathB, byte[]? bin = null)
    {
        List<TableDefinition> a = XdfParser.Parse(pathA), b = XdfParser.Parse(pathB);
        Dictionary<(uint, uint), List<TableDefinition>> ka = Group(a), kb = Group(b);

        List<XdfDifference> onlyA = new(), onlyB = new(), scaling = new(), shape = new();
        int shared = 0, sizeMismatch = 0, rounding = 0, swapped = 0;

        foreach (((uint address, uint mask), List<TableDefinition> inA) in ka.OrderBy(k => k.Key.Item1))
        {
            if (!kb.TryGetValue((address, mask), out List<TableDefinition>? inB))
            {
                onlyA.Add(new XdfDifference(address, inA[0].Name, Kind(inA[0])));
                continue;
            }

            shared++;
            (TableDefinition x, TableDefinition y) = BestPair(inA, inB);
            if (x.ElementBits != y.ElementBits)
            {
                sizeMismatch++;
            }

            int rank = EquationRank(x.ScalingEquation, y.ScalingEquation);
            if (rank == 1)
            {
                rounding++;
            }
            else if (rank == 2)
            {
                scaling.Add(new XdfDifference(address, x.Name, ScalingDetail(x, y, bin)));
            }

            if (x.Rows != y.Rows || x.Columns != y.Columns)
            {
                if (x.Rows == y.Columns && x.Columns == y.Rows)
                {
                    swapped++;
                }
                else
                {
                    shape.Add(new XdfDifference(address, x.Name, $"{x.Rows}x{x.Columns} in A, {y.Rows}x{y.Columns} in B"));
                }
            }
        }

        foreach (((uint address, uint mask), List<TableDefinition> inB) in kb.OrderBy(k => k.Key.Item1))
        {
            if (!ka.ContainsKey((address, mask)))
            {
                onlyB.Add(new XdfDifference(address, inB[0].Name, Kind(inB[0])));
            }
        }

        return new XdfComparison
        {
            A = Side(pathA, a),
            B = Side(pathB, b),
            Shared = shared,
            SizeMismatches = sizeMismatch,
            OnlyInA = onlyA,
            OnlyInB = onlyB,
            ScalingDifferent = scaling,
            ScalingRounding = rounding,
            ShapeDifferent = shape,
            ShapeSwapped = swapped,
            HasValues = bin != null,
        };
    }

    private static string Kind(TableDefinition t) => t.SourceKind switch { "XDFCONSTANT" => "constant", "XDFFLAG" => "flag", _ => $"table {t.Rows}x{t.Columns}" };

    private static Dictionary<(uint, uint), List<TableDefinition>> Group(List<TableDefinition> items)
    {
        Dictionary<(uint, uint), List<TableDefinition>> map = new();
        foreach (TableDefinition t in items)
        {
            // A flag is told apart by its bit mask: several flags share one address.
            uint mask = t.SourceKind == "XDFFLAG" ? t.Mask : 0;
            if (!map.TryGetValue((t.Address, mask), out List<TableDefinition>? list))
            {
                map[(t.Address, mask)] = list = new List<TableDefinition>();
            }

            list.Add(t);
        }

        return map;
    }

    /// <summary>Of the definitions at one address, the pair that agrees best (an item may be in the file twice, in metric and in imperial units).</summary>
    private static (TableDefinition, TableDefinition) BestPair(List<TableDefinition> inA, List<TableDefinition> inB)
    {
        (TableDefinition, TableDefinition) best = (inA[0], inB[0]);
        int bestScore = int.MaxValue;
        foreach (TableDefinition x in inA)
        {
            foreach (TableDefinition y in inB)
            {
                int score = EquationRank(x.ScalingEquation, y.ScalingEquation) * 2 + (x.Rows == y.Rows && x.Columns == y.Columns ? 0 : 1);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = (x, y);
                }
            }
        }

        return best;
    }

    private static string ScalingDetail(TableDefinition x, TableDefinition y, byte[]? bin)
    {
        string text = $"A: {Shown(x.ScalingEquation)}   B: {Shown(y.ScalingEquation)}";
        if (bin != null && x.Address < bin.Length && x.Address + 2 <= bin.Length)
        {
            try
            {
                text += $"   (first value: A {x.GetScaledValue(bin, 0, 0):G6}, B {y.GetScaledValue(bin, 0, 0):G6})";
            }
            catch
            {
                // A value that cannot be read just has no figures beside it.
            }
        }

        return text;
    }

    private static string Shown(string equation) => string.IsNullOrWhiteSpace(equation) ? "X" : equation.Trim();

    private static XdfSide Side(string path, List<TableDefinition> items)
    {
        string header = string.Empty;
        int checksums = 0;
        try
        {
            (header, checksums) = XdfParser.ReadHeader(path);
        }
        catch
        {
            // The header is extra information; the comparison stands without it.
        }

        if (header.Length > 400)
        {
            header = header[..400] + "...";
        }

        return new XdfSide(
            Path.GetFileName(path),
            new FileInfo(path).Length,
            items.Count(t => t.SourceKind == "XDFTABLE"),
            items.Count(t => t.SourceKind == "XDFCONSTANT"),
            items.Count(t => t.SourceKind == "XDFFLAG"),
            items.Select(t => t.Address).Distinct().Count(),
            header,
            checksums);
    }
}
