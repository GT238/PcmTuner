using System.Text.Json;

namespace PcmSuite.Tuning.Core.Catalogue;

/// <summary>One OS in the library's index.json: what to show in a list before its manifest is read.</summary>
public sealed record LibraryOsEntry(string OsId, IReadOnlyList<string> Families, string Rating, bool Offered, int StockReads, string Manifest);

/// <summary>
/// A copy of the Tuning Files segment library on disk: the folder that holds index.json, os/&lt;os id&gt;.json and segments/&lt;sha256&gt;.bin
/// (what the catalogue's library.py writes). It is also an <see cref="ISegmentSource"/>. A path in a manifest that leads out of the folder
/// is never followed.
/// </summary>
public sealed class SegmentLibraryFolder : ISegmentLibrary
{
    private readonly string root;

    private SegmentLibraryFolder(string root, IReadOnlyList<LibraryOsEntry> oses)
    {
        this.root = root;
        this.Oses = oses;
    }

    public IReadOnlyList<LibraryOsEntry> Oses { get; }

    /// <summary>The folder's full path.</summary>
    public string Root => this.root;

    /// <summary>Opens the folder. Throws <see cref="SegmentLibraryFormatException"/> when it holds no usable index.json.</summary>
    public static SegmentLibraryFolder Open(string folder)
    {
        string full = Path.GetFullPath(folder);
        string index = Path.Combine(full, "index.json");
        if (!File.Exists(index))
        {
            throw new SegmentLibraryFormatException("There is no index.json in this folder, so it is not a segment library.");
        }

        return new SegmentLibraryFolder(full, ParseIndex(File.ReadAllText(index)));
    }

    /// <summary>Reads a library's index.json. Throws <see cref="SegmentLibraryFormatException"/> when it is not one this Tuner can use.</summary>
    public static IReadOnlyList<LibraryOsEntry> ParseIndex(string indexJson)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(indexJson);
        }
        catch (JsonException ex)
        {
            throw new SegmentLibraryFormatException("The library's index.json is not valid JSON: " + ex.Message);
        }

        using (doc)
        {
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Str(root, "format") != SegmentLibraryManifest.FormatName)
            {
                throw new SegmentLibraryFormatException("This index.json is not a segment library index.");
            }

            long version = root.TryGetProperty("format_version", out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
            if (version < 1 || version > SegmentLibraryManifest.SupportedVersion)
            {
                throw new SegmentLibraryFormatException(
                    $"The segment library uses format version {version}; this PcmTuner understands up to {SegmentLibraryManifest.SupportedVersion}. Update PcmTuner.");
            }

            List<LibraryOsEntry> oses = new();
            if (root.TryGetProperty("os", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement e in list.EnumerateArray())
                {
                    string? id = Str(e, "os_id");
                    string? manifest = Str(e, "manifest");
                    if (id == null || manifest == null)
                    {
                        continue;
                    }

                    List<string> families = new();
                    if (e.TryGetProperty("families", out JsonElement fl) && fl.ValueKind == JsonValueKind.Array)
                    {
                        families.AddRange(fl.EnumerateArray().Where(f => f.ValueKind == JsonValueKind.String).Select(f => f.GetString()!));
                    }

                    oses.Add(new LibraryOsEntry(
                        id, families, Str(e, "rating") ?? "thin", e.TryGetProperty("offered", out JsonElement o) && o.ValueKind == JsonValueKind.True,
                        e.TryGetProperty("stock_reads", out JsonElement r) && r.ValueKind == JsonValueKind.Number ? r.GetInt32() : 0, manifest));
                }
            }

            return oses.OrderBy(o => o.OsId, StringComparer.Ordinal).ToList();
        }
    }

    public SegmentLibraryManifest LoadManifest(LibraryOsEntry entry)
    {
        string? path = this.Resolve(entry.Manifest);
        if (path == null || !File.Exists(path))
        {
            throw new SegmentLibraryFormatException($"The manifest for OS {entry.OsId} is missing from the library folder.");
        }

        return SegmentLibraryManifest.Parse(File.ReadAllText(path));
    }

    /// <summary>True when the segment's file is in the folder (a library can list segments whose files were not published).</summary>
    public bool Has(LibraryOption option)
    {
        string? path = this.Resolve(option.File);
        return path != null && File.Exists(path);
    }

    public byte[]? Get(LibraryOption option)
    {
        string? path = this.Resolve(option.File);
        return path != null && File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    /// <summary>The full path of a file the library names, or null when the name leads outside the library folder.</summary>
    public string? Resolve(string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative))
        {
            return null;
        }

        string full = Path.GetFullPath(Path.Combine(this.root, relative));
        string prefix = this.root.EndsWith(Path.DirectorySeparatorChar) ? this.root : this.root + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
