using System.Text.Json;

namespace PcmSuite.Tuning.Core.Catalogue;

/// <summary>Raised when a library manifest is not one this Tuner can use: not a manifest at all, or a newer format than it knows.</summary>
public sealed class SegmentLibraryFormatException : Exception
{
    public SegmentLibraryFormatException(string message)
        : base(message)
    {
    }
}

/// <summary>One segment a person can pick for an OS. <see cref="Reads"/> is how many stock BINs of the OS held exactly these bytes.</summary>
public sealed record LibraryOption(
    string Id,
    string PartNumber,
    string PartNumberHex,
    string Cvn,
    string GmRecord,
    long Length,
    int Reads,
    string File,
    bool Available,
    string? Label);

/// <summary>One kind of segment (EngineCal, Fuel, ...) for an OS: where it sits in the image and the options the library holds.</summary>
public sealed record LibraryKind(string Kind, bool Choice, IReadOnlyList<(long Start, long End)> Ranges, IReadOnlyList<LibraryOption> Options);

/// <summary>One way the stock reads of an OS were put together: how many reads, and the segment id of each kind.</summary>
public sealed record LibraryComposition(int Reads, IReadOnlyDictionary<string, string> Segments);

/// <summary>
/// What <see cref="SegmentLibraryManifest.Propose"/> suggests for the kinds the person did not pick. <see cref="SeenTogether"/> is false when
/// no stock read held all the picks together, so the rest is a best guess from the closest read, not a combination that is known to exist.
/// <see cref="Unfilled"/> lists kinds the library has no suggestion for.
/// </summary>
public sealed record LibraryProposal(IReadOnlyDictionary<string, string> Segments, bool SeenTogether, IReadOnlyList<string> Unfilled);

/// <summary>
/// One OS of the Tuning Files segment library (spec/SEGMENTS.md section 10 in the catalogue): the segments a BIN of that OS can be built from.
/// It carries segment ids and part numbers only, never a VIN, a path or an author. The bytes outside the segments (the identity block and the
/// bytes around the segments) are not in the library: they come from the customer's own read.
/// </summary>
public sealed class SegmentLibraryManifest
{
    public const string FormatName = "tuning-files-segment-library";

    /// <summary>The newest format version this reader understands. A higher one is refused, not guessed at.</summary>
    public const int SupportedVersion = 1;

    private SegmentLibraryManifest(
        string osId, IReadOnlyList<string> families, long imageSize, string rating, bool offered, int stockReads, int donors,
        IReadOnlyDictionary<string, LibraryKind> kinds, IReadOnlyList<(long Start, long End)> outsideSegments,
        IReadOnlyList<LibraryComposition> compositions)
    {
        this.OsId = osId;
        this.Families = families;
        this.ImageSize = imageSize;
        this.Rating = rating;
        this.Offered = offered;
        this.StockReads = stockReads;
        this.Donors = donors;
        this.Kinds = kinds;
        this.OutsideSegments = outsideSegments;
        this.Compositions = compositions;
    }

    public string OsId { get; }

    public IReadOnlyList<string> Families { get; }

    public long ImageSize { get; }

    /// <summary>The library's seeding rating: "well seeded", "partly seeded", "thin" or "no segments (not a P01/P59)".</summary>
    public string Rating { get; }

    /// <summary>Whether the library recommends offering this OS. A tool may still show it with a warning.</summary>
    public bool Offered { get; }

    public int StockReads { get; }

    /// <summary>How many different people gave the stock reads. Several reads from one person are not independent evidence.</summary>
    public int Donors { get; }

    /// <summary>By kind name.</summary>
    public IReadOnlyDictionary<string, LibraryKind> Kinds { get; }

    /// <summary>Byte ranges (end inclusive) that no segment covers; they come from the customer's own read.</summary>
    public IReadOnlyList<(long Start, long End)> OutsideSegments { get; }

    public IReadOnlyList<LibraryComposition> Compositions { get; }

    /// <summary>Reads one OS manifest. Throws <see cref="SegmentLibraryFormatException"/> when it is not a manifest this Tuner can use.</summary>
    public static SegmentLibraryManifest Parse(string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new SegmentLibraryFormatException("The segment library file is not valid JSON: " + ex.Message);
        }

        using (doc)
        {
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Str(root, "format") != FormatName)
            {
                throw new SegmentLibraryFormatException("This is not a segment library file.");
            }

            long version = Long(root, "format_version");
            if (version < 1 || version > SupportedVersion)
            {
                throw new SegmentLibraryFormatException(
                    $"The segment library uses format version {version}; this PcmTuner understands up to {SupportedVersion}. Update PcmTuner.");
            }

            string osId = Str(root, "os_id") ?? throw new SegmentLibraryFormatException("The segment library file has no OS id.");

            Dictionary<string, LibraryKind> kinds = new(StringComparer.Ordinal);
            if (root.TryGetProperty("kinds", out JsonElement kl) && kl.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty k in kl.EnumerateObject())
                {
                    kinds[k.Name] = ParseKind(k.Name, k.Value);
                }
            }

            List<LibraryComposition> comps = new();
            if (root.TryGetProperty("stock_compositions", out JsonElement cl) && cl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement c in cl.EnumerateArray())
                {
                    Dictionary<string, string> segs = new(StringComparer.Ordinal);
                    if (c.TryGetProperty("segments", out JsonElement sg) && sg.ValueKind == JsonValueKind.Object)
                    {
                        foreach (JsonProperty p in sg.EnumerateObject())
                        {
                            if (p.Value.ValueKind == JsonValueKind.String)
                            {
                                segs[p.Name] = p.Value.GetString()!.ToLowerInvariant();
                            }
                        }
                    }

                    comps.Add(new LibraryComposition((int)Long(c, "reads"), segs));
                }
            }

            List<string> families = new();
            if (root.TryGetProperty("families", out JsonElement fl) && fl.ValueKind == JsonValueKind.Array)
            {
                families.AddRange(fl.EnumerateArray().Where(f => f.ValueKind == JsonValueKind.String).Select(f => f.GetString()!));
            }

            return new SegmentLibraryManifest(
                osId, families, Long(root, "image_size"), Str(root, "rating") ?? "thin", Bool(root, "offered"),
                (int)Long(root, "stock_reads"), (int)Long(root, "donors"), kinds,
                root.TryGetProperty("outside_segments", out JsonElement os) ? Ranges(os) : new List<(long, long)>(), comps);
        }
    }

    /// <summary>
    /// Suggests the segments for the kinds the person did not pick, from how real stock reads were put together. <paramref name="picked"/> maps
    /// kind to segment id (normally EngineCal and TransCal). Reads that hold every pick are used; if none does, each pick narrows the reads only
    /// while some read still matches, in the order given, and <see cref="LibraryProposal.SeenTogether"/> is false. For each remaining kind the
    /// segment seen most often in those reads is suggested.
    /// </summary>
    public LibraryProposal Propose(IReadOnlyDictionary<string, string> picked)
    {
        Dictionary<string, string> want = picked.ToDictionary(p => p.Key, p => p.Value.ToLowerInvariant(), StringComparer.Ordinal);
        List<LibraryComposition> pool = this.Compositions.Where(c => want.All(w => c.Segments.TryGetValue(w.Key, out string? id) && id == w.Value)).ToList();
        bool together = pool.Count > 0;
        if (!together)
        {
            pool = this.Compositions.ToList();
            foreach (KeyValuePair<string, string> w in want)
            {
                List<LibraryComposition> narrower = pool.Where(c => c.Segments.TryGetValue(w.Key, out string? id) && id == w.Value).ToList();
                if (narrower.Count > 0)
                {
                    pool = narrower;
                }
            }
        }

        Dictionary<string, string> result = new(want, StringComparer.Ordinal);
        List<string> unfilled = new();
        foreach (string kind in this.Kinds.Keys)
        {
            if (want.ContainsKey(kind))
            {
                continue;
            }

            string? best = pool
                .Where(c => c.Segments.ContainsKey(kind))
                .GroupBy(c => c.Segments[kind])
                .OrderByDescending(g => g.Sum(c => c.Reads))
                .ThenBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => g.Key)
                .FirstOrDefault();
            if (best == null)
            {
                unfilled.Add(kind);
            }
            else
            {
                result[kind] = best;
            }
        }

        return new LibraryProposal(result, together, unfilled);
    }

    private static LibraryKind ParseKind(string name, JsonElement k)
    {
        List<LibraryOption> options = new();
        if (k.TryGetProperty("options", out JsonElement ol) && ol.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement o in ol.EnumerateArray())
            {
                string? id = Str(o, "id");
                if (id == null)
                {
                    continue;
                }

                options.Add(new LibraryOption(
                    id.ToLowerInvariant(), Str(o, "part_number") ?? string.Empty, Str(o, "part_number_hex") ?? string.Empty,
                    Str(o, "cvn") ?? string.Empty, Str(o, "gm_record") ?? "unknown", Long(o, "length"), (int)Long(o, "reads"),
                    Str(o, "file") ?? string.Empty, Bool(o, "available"), Str(o, "label")));
            }
        }

        return new LibraryKind(name, Bool(k, "choice"), k.TryGetProperty("ranges", out JsonElement r) ? Ranges(r) : new List<(long, long)>(), options);
    }

    private static List<(long Start, long End)> Ranges(JsonElement e)
    {
        List<(long, long)> ranges = new();
        if (e.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement pair in e.EnumerateArray())
            {
                if (pair.ValueKind == JsonValueKind.Array && pair.GetArrayLength() == 2)
                {
                    ranges.Add((pair[0].GetInt64(), pair[1].GetInt64()));
                }
            }
        }

        return ranges;
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.True;
}
