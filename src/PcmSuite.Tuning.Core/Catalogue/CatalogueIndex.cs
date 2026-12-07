using System.Text.Json;

namespace PcmSuite.Tuning.Core.Catalogue;

/// <summary>Where a catalogue segment was read from: a BIN in the archive, named by its path and sha256.</summary>
public sealed record SeenIn(string? OsId, string Path, string Sha256);

/// <summary>
/// One segment of the Tuning Files archive (spec/SEGMENTS.md there). Ranges are absolute offsets, end inclusive, and a segment starts at its
/// checksum word. The same bytes seen in several BINs are one entry with several <see cref="SeenIn"/>.
/// </summary>
public sealed record CatalogueSegment(
    string Id,
    string Kind,
    string PartNumber,
    string PartNumberDecimal,
    string Cvn,
    string GmRecord,
    bool GmRecordSwapped,
    IReadOnlyList<(long Start, long End)> Ranges,
    long Length,
    long ImageSize,
    string? Engine,
    string? Transmission,
    bool Modified,
    bool NeedsMetadata,
    bool ChecksumOk,
    IReadOnlyList<SeenIn> SeenIn);

/// <summary>A file of the archive: where to download it and the sha256 to check it against.</summary>
public sealed record CatalogueFile(string Path, string Name, string Sha256, long Size, string DownloadUrl);

/// <summary>The archive's index.json, reduced to what the Tuner uses: its segments and the files they were read from.</summary>
public sealed class CatalogueIndex
{
    public CatalogueIndex(string? generated, IReadOnlyList<CatalogueSegment> segments, IReadOnlyDictionary<string, CatalogueFile> files)
    {
        this.Generated = generated;
        this.Segments = segments;
        this.Files = files;
    }

    public string? Generated { get; }

    public IReadOnlyList<CatalogueSegment> Segments { get; }

    /// <summary>By path.</summary>
    public IReadOnlyDictionary<string, CatalogueFile> Files { get; }

    /// <summary>Reads an index.json. An index without a "segments" list (an older archive) is valid and has none.</summary>
    public static CatalogueIndex Parse(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        string? generated = Str(root, "generated");

        Dictionary<string, CatalogueFile> files = new(StringComparer.Ordinal);
        if (root.TryGetProperty("files", out JsonElement fl) && fl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement f in fl.EnumerateArray())
            {
                string? path = Str(f, "path");
                string? sha = Str(f, "sha256");
                string? url = Str(f, "download_url");
                if (path != null && sha != null && url != null)
                {
                    files[path] = new CatalogueFile(path, Str(f, "name") ?? path, sha, Long(f, "size"), url);
                }
            }
        }

        List<CatalogueSegment> segments = new();
        if (root.TryGetProperty("segments", out JsonElement sl) && sl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement s in sl.EnumerateArray())
            {
                CatalogueSegment? parsed = ParseSegment(s);
                if (parsed != null)
                {
                    segments.Add(parsed);
                }
            }
        }

        return new CatalogueIndex(generated, segments, files);
    }

    private static CatalogueSegment? ParseSegment(JsonElement s)
    {
        string? id = Str(s, "id");
        string? kind = Str(s, "kind");
        if (id == null || kind == null || !s.TryGetProperty("ranges", out JsonElement r) || r.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        List<(long, long)> ranges = new();
        foreach (JsonElement pair in r.EnumerateArray())
        {
            if (pair.ValueKind != JsonValueKind.Array || pair.GetArrayLength() != 2)
            {
                return null;
            }

            ranges.Add((pair[0].GetInt64(), pair[1].GetInt64()));
        }

        List<SeenIn> seen = new();
        if (s.TryGetProperty("seen_in", out JsonElement si) && si.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement x in si.EnumerateArray())
            {
                string? path = Str(x, "path");
                string? sha = Str(x, "sha256");
                if (path != null && sha != null)
                {
                    seen.Add(new SeenIn(Str(x, "os_id"), path, sha));
                }
            }
        }

        return new CatalogueSegment(
            id.ToLowerInvariant(), kind, Str(s, "part_number") ?? string.Empty, Str(s, "part_number_decimal") ?? string.Empty,
            Str(s, "cvn") ?? string.Empty, Str(s, "gm_record") ?? "unknown", Bool(s, "gm_record_swapped"), ranges,
            Long(s, "length"), Long(s, "image_size"), Str(s, "engine"), Str(s, "transmission"), Bool(s, "modified"),
            Bool(s, "needs_metadata"), !s.TryGetProperty("checksum_ok", out JsonElement ok) || ok.ValueKind != JsonValueKind.False, seen);
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.True;
}
