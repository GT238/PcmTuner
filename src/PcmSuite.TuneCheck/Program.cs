using System.Text.Json;
using PcmSuite.TuneCheck;
using PcmSuite.Tuning.Core.Models;
using PcmSuite.Tuning.Core.Parsers;

// tunecheck <candidate.bin> [--stock <folder or file>]... [--xdf <file> | --xdf-dir <folder>] [--json <file>]
//
// Exit code: 0 = pass, 1 = needs a person to review, 2 = fail, 3 = the command line or a file could not be used.

if (args.Length == 0 || args.Contains("--help") || args.Contains("-h"))
{
    Console.WriteLine("""
        tunecheck: check a tuned BIN before it is shared or flashed.

          tunecheck <candidate.bin> [options]

          --stock <folder|file>   unmodified factory BINs of the same OS to compare with (repeat for more; folders are searched)
          --xdf <file>            definition to name the changed tables with
          --xdf-dir <folder>      folder of definitions; the one that matches the BIN's OS id is used
          --json <file>           also write the report as JSON
          --expect-os <number>    the OS id the BIN is filed under; a BIN whose own OS id differs fails

        Exit code: 0 pass, 1 needs review, 2 fail, 3 bad command line or unreadable file.
        """);
    return args.Length == 0 ? 3 : 0;
}

string? candidatePath = null;
List<string> stockPaths = new();
string? xdfFile = null;
string? xdfDir = null;
string? jsonPath = null;
uint? expectedOs = null;

for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--stock" when i + 1 < args.Length:
            stockPaths.Add(args[++i]);
            break;
        case "--xdf" when i + 1 < args.Length:
            xdfFile = args[++i];
            break;
        case "--xdf-dir" when i + 1 < args.Length:
            xdfDir = args[++i];
            break;
        case "--json" when i + 1 < args.Length:
            jsonPath = args[++i];
            break;
        case "--expect-os" when i + 1 < args.Length:
            if (!uint.TryParse(args[++i], out uint parsed))
            {
                Console.Error.WriteLine("--expect-os needs a number: " + args[i]);
                return 3;
            }

            expectedOs = parsed;
            break;
        default:
            if (args[i].StartsWith("--") || candidatePath != null)
            {
                Console.Error.WriteLine("Unknown or incomplete option: " + args[i]);
                return 3;
            }

            candidatePath = args[i];
            break;
    }
}

if (candidatePath == null || !File.Exists(candidatePath))
{
    Console.Error.WriteLine("The BIN to check was not found: " + candidatePath);
    return 3;
}

byte[] candidate = File.ReadAllBytes(candidatePath);

// Stock files: same size only, and never the candidate itself.
List<StockRef> stocks = new();
string candidateFull = Path.GetFullPath(candidatePath);
foreach (string p in stockPaths)
{
    IEnumerable<string> found = Directory.Exists(p)
        ? Directory.EnumerateFiles(p, "*.bin", SearchOption.AllDirectories)
        : File.Exists(p) ? new[] { p } : Array.Empty<string>();
    foreach (string f in found)
    {
        if (string.Equals(Path.GetFullPath(f), candidateFull, StringComparison.OrdinalIgnoreCase) || new FileInfo(f).Length != candidate.Length)
        {
            continue;
        }

        stocks.Add(new StockRef(Path.GetFileName(f), File.ReadAllBytes(f)));
    }
}

// Definition: the one named, or the readable one that matches the BIN's OS id. Protected XDFs cannot be read and are skipped.
List<TableDefinition>? tables = null;
IEnumerable<string> xdfs = xdfFile != null
    ? new[] { xdfFile }
    : xdfDir != null && Directory.Exists(xdfDir)
        ? OsIdDetector.FindMatchingXdfs(candidate, xdfDir).Select(n => Path.Combine(xdfDir, n))
        : Array.Empty<string>();
foreach (string x in xdfs)
{
    try
    {
        List<TableDefinition> parsed = XdfParser.Parse(x);
        if (parsed.Count > 0)
        {
            tables = parsed;
            break;
        }
    }
    catch (Exception)
    {
        // Not readable: the next one.
    }
}

TuneReport report = TuneChecker.Check(candidate, stocks, tables, expectedOs);
Console.Write(TuneChecker.ToText(report, Path.GetFileName(candidatePath)));

if (jsonPath != null)
{
    File.WriteAllText(jsonPath, JsonSerializer.Serialize(new
    {
        file = Path.GetFileName(candidatePath),
        verdict = report.Verdict.ToString(),
        report.PcmType,
        report.OsId,
        report.Size,
        report.Reference,
        report.ReferenceCount,
        report.ChangedBytes,
        changedRanges = report.ChangedRanges.Select(r => r.ToString()),
        changedTables = report.ChangedTables,
        findings = report.Findings.Select(f => new { severity = f.Severity.ToString(), f.Message }),
    }, new JsonSerializerOptions { WriteIndented = true }));
}

return report.Verdict switch { Verdict.Pass => 0, Verdict.Review => 1, _ => 2 };
