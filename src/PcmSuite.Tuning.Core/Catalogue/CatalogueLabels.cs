using System.Text.RegularExpressions;

namespace PcmSuite.Tuning.Core.Catalogue;

/// <summary>
/// Engine and transmission labels in the archive are free text ("6.0L V8" and "LQ4 6.0L" are the same engine), so they are compared by what
/// they state: displacement, RPO code, transmission code. The rules match spec/labels.json in the Tuning Files archive, whose cases the
/// tests here run too.
/// </summary>
public static class CatalogueLabels
{
    private static readonly Regex Displacement = new(@"(?<![\d.])\d\.\d(?!\d)", RegexOptions.Compiled);
    private static readonly Regex EngineCode = new(@"\bL[A-Z]?\d{1,2}\b", RegexOptions.Compiled);
    private static readonly Regex TransmissionCode = new(@"\b\d[LR]\d{2}[A-Z]?\b", RegexOptions.Compiled);
    private static readonly Regex Manual = new(@"\bMANUAL\b|\bM[56]\b", RegexOptions.Compiled);

    public static IReadOnlySet<string> Tokens(string? label)
    {
        HashSet<string> tokens = new(StringComparer.Ordinal);
        string text = (label ?? string.Empty).ToUpperInvariant();
        foreach (Match m in Displacement.Matches(text))
        {
            tokens.Add("disp:" + m.Value);
        }

        foreach (Match m in EngineCode.Matches(text))
        {
            tokens.Add("code:" + m.Value);
        }

        foreach (Match m in TransmissionCode.Matches(text))
        {
            tokens.Add("trans:" + m.Value);
        }

        if (Manual.IsMatch(text))
        {
            tokens.Add("trans:MANUAL");
        }

        return tokens;
    }

    /// <summary>False only when both labels state something of the same kind and it differs.</summary>
    public static bool Agree(string? a, string? b)
    {
        IReadOnlySet<string> ta = Tokens(a);
        IReadOnlySet<string> tb = Tokens(b);
        foreach (string kind in new[] { "disp:", "code:", "trans:" })
        {
            string[] ka = ta.Where(t => t.StartsWith(kind, StringComparison.Ordinal)).ToArray();
            string[] kb = tb.Where(t => t.StartsWith(kind, StringComparison.Ordinal)).ToArray();
            if (ka.Length > 0 && kb.Length > 0 && !ka.Intersect(kb).Any())
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Agree, and also state at least one thing in common: "the same engine", not merely "not a different one".</summary>
    public static bool Same(string? a, string? b) => Agree(a, b) && Tokens(a).Overlaps(Tokens(b));
}
