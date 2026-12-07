using PcmSuite.Tuning.Core.Models;
using PcmSuite.Tuning.Core.Parsers;
using PcmSuite.Tuning.Core.Seeker;

namespace PcmSuite.SeekTool;

internal static class Program
{
    private const string Usage = """
        seektool learn --platform NAME --out FILE.json [--sizes 524288,1048576] [--min-support N] --sample BIN XDF [--sample BIN XDF ...]
                       (--sample BIN none: a BIN with no definition, used only to check the signatures hold in another OS)
        seektool scan BIN --library FILE.json [--xdf OUT.xdf] [--csv OUT.csv]
        seektool score BIN XDF --library FILE.json     (how many of the XDF's tables the library finds, and at the right address)
        """;

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 0)
            {
                Console.Error.WriteLine(Usage);
                return 2;
            }

            return args[0] switch
            {
                "learn" => Learn(args[1..]),
                "scan" => Scan(args[1..]),
                "score" => Score(args[1..]),
                "inventory" => Inventory(args[1..]),
                _ => Fail(Usage),
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static int Fail(string text)
    {
        Console.Error.WriteLine(text);
        return 2;
    }

    private static string? Option(string[] a, string name)
    {
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    private static int Learn(string[] a)
    {
        string platform = Option(a, "--platform") ?? "";
        string? outPath = Option(a, "--out");
        if (outPath == null)
        {
            return Fail(Usage);
        }

        List<LearnSample> samples = new();
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i] == "--sample" && i + 2 < a.Length)
            {
                List<TableDefinition> tables = a[i + 2] == "none" ? new() : XdfParser.Parse(a[i + 2]);
                byte[] bin = File.ReadAllBytes(a[i + 1]);
                string label = OsIdDetector.PrimaryId(bin) ?? Path.GetFileNameWithoutExtension(a[i + 1]);
                Console.WriteLine($"{Path.GetFileName(a[i + 1])}: OS {label}, {tables.Count} entries from {Path.GetFileName(a[i + 2])}");
                samples.Add(new LearnSample(label, bin, tables));
            }
        }

        if (samples.Count == 0)
        {
            return Fail(Usage);
        }

        LearnResult r = SignatureLearner.Learn(samples, progress: Console.WriteLine);
        r.Library.Platform = platform;
        int min = int.Parse(Option(a, "--min-support") ?? "1");
        r.Library.Signatures.RemoveAll(sig => sig.Support < min);
        string? sizes = Option(a, "--sizes");
        r.Library.BinSizes = sizes == null ? samples.Select(s => s.Bin.Length).Distinct().ToList() : sizes.Split(',').Select(int.Parse).ToList();
        r.Library.Save(outPath);
        Console.WriteLine($"{r.Library.Signatures.Count} signatures from {r.Tried} tables tried -> {outPath}");
        Console.WriteLine($"support: " + string.Join(", ", r.Library.Signatures.GroupBy(s => s.Support).OrderBy(g => g.Key).Select(g => $"{g.Count()} seen in {g.Key} OS")));
        return 0;
    }

    private static int Scan(string[] a)
    {
        byte[] bin = File.ReadAllBytes(a[0]);
        SignatureLibrary lib = SignatureLibrary.Load(Option(a, "--library") ?? throw new ArgumentException(Usage));
        SeekResult r = SignatureScanner.Scan(bin, lib);
        Console.WriteLine($"{r.Hits.Count} of {lib.Signatures.Count} placed ({r.Coverage:P0}); not found {r.Count(SeekMiss.NotFound)}, ambiguous {r.Count(SeekMiss.Ambiguous)}, out of range {r.Count(SeekMiss.OutOfRange)}");
        string? csv = Option(a, "--csv");
        if (csv != null)
        {
            File.WriteAllLines(csv, r.Hits.Select(h => $"{h.Table.Address},{h.Table.Rows},{h.Table.Columns},{h.Table.ElementBits},{h.Table.Name.Replace(',', ';')}"));
        }

        string? xdf = Option(a, "--xdf");
        if (xdf != null)
        {
            XdfWriter.Write(xdf, r.Hits.Select(h => h.Table).ToList(), "Found by PCM Tuner", "Tables found by signature.", bin.Length);
            Console.WriteLine("wrote " + xdf);
        }

        return 0;
    }

    private static int Inventory(string[] folders)
    {
        foreach (string folder in folders)
        {
            foreach (string file in Directory.EnumerateFiles(folder, "*.bin", SearchOption.AllDirectories))
            {
                long size = new FileInfo(file).Length;
                if (size is not (524288 or 1048576 or 2097152))
                {
                    continue;
                }

                string id = OsIdDetector.PrimaryId(File.ReadAllBytes(file)) ?? "?";
                Console.WriteLine($"{size / 1024,5} KiB  {id,-9} {file}");
            }
        }

        return 0;
    }

    private static int Score(string[] a)
    {
        byte[] bin = File.ReadAllBytes(a[0]);
        List<TableDefinition> truth = XdfParser.Parse(a[1]);
        SignatureLibrary lib = SignatureLibrary.Load(Option(a, "--library") ?? throw new ArgumentException(Usage));
        SeekResult r = SignatureScanner.Scan(bin, lib);
        Dictionary<string, TableDefinition> byKey = new();
        foreach (TableDefinition t in truth)
        {
            byKey.TryAdd(SignatureLearner.Key(t.Name), t);
        }

        // Names differ between definitions, so a table is also right when the definition has a table of the same shape at that address.
        HashSet<(uint, int, int, int)> shapes = truth.Select(t => (t.Address, t.Rows, t.Columns, t.ElementBits)).ToHashSet();
        HashSet<uint> addresses = truth.Select(t => t.Address).ToHashSet();
        List<(int Start, int End)> extents = truth.Where(t => t.RowAddressOverrides == null).Select(t => t.Extent()).ToList();
        int rightByName = 0, rightByShape = 0, sameAddressOtherShape = 0, wrong = 0, unlisted = 0;
        foreach (SeekHit h in r.Hits)
        {
            TableDefinition f = h.Table;
            if (byKey.TryGetValue(SignatureLearner.Key(f.Name), out TableDefinition? t) && t.Address == f.Address)
            {
                rightByName++;
            }
            else if (shapes.Contains((f.Address, f.Rows, f.Columns, f.ElementBits)))
            {
                rightByShape++;
            }
            else if (addresses.Contains(f.Address))
            {
                sameAddressOtherShape++;
            }
            else if (!extents.Any(e => f.Extent().Start < e.End && e.Start < f.Extent().End))
            {
                unlisted++;   // in a place the definition leaves empty: not shown to be wrong
            }
            else
            {
                wrong++;
                Console.WriteLine($"OVERLAPS ANOTHER TABLE {f.Name} {f.Rows}x{f.Columns}x{f.ElementBits} at 0x{f.Address:X}  [{h.Signature.Pattern}]");
            }
        }

        Console.WriteLine($"placed {r.Hits.Count} of {lib.Signatures.Count} signatures (definition has {truth.Count}): {rightByName} right by name, {rightByShape} right by address and shape, " +
                          $"{sameAddressOtherShape} at a known address but another shape, {unlisted} in a gap the definition leaves empty, {wrong} overlapping a different table (wrong)");
        return wrong == 0 ? 0 : 3;
    }
}
