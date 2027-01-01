using System.Security.Cryptography;
using System.Text;

namespace PcmSuite.Tuning.Core.Catalogue;

/// <summary>A segment library the wizard can read: its operating systems, their manifests, and the bytes of a segment.</summary>
public interface ISegmentLibrary : ISegmentSource
{
    IReadOnlyList<LibraryOsEntry> Oses { get; }

    SegmentLibraryManifest LoadManifest(LibraryOsEntry entry);

    /// <summary>True when the segment can be used: its file is here, or it can be fetched.</summary>
    bool Has(LibraryOption option);
}

/// <summary>A library whose segment files are fetched when they are needed.</summary>
public interface IPreparesSegments
{
    Task PrepareAsync(IEnumerable<LibraryOption> options, CancellationToken cancel = default);
}

/// <summary>The result of opening the online library: the library (from the network or the last good copy) or why not.</summary>
public sealed record OnlineLibraryLoad(OnlineSegmentLibrary? Library, bool FromCache, string? Problem);

/// <summary>
/// The segment library published beside the catalogue's index (<c>library/</c> under the same address). Only ever contacted after the person
/// has switched the online catalogue on, and it sends nothing but the address of a public file. The index and manifests are copied into a
/// cache folder (so the last good copy works offline); a segment's bytes are fetched only when a build needs them, and are used only when
/// their sha256 is the id the manifest lists. Every address is resolved under the library's own address and never followed elsewhere.
/// </summary>
public sealed class OnlineSegmentLibrary : ISegmentLibrary, IPreparesSegments
{
    private readonly CatalogueClient client;
    private readonly Uri baseUri;
    private readonly SegmentLibraryFolder cache;

    private OnlineSegmentLibrary(CatalogueClient client, Uri baseUri, SegmentLibraryFolder cache)
    {
        this.client = client;
        this.baseUri = baseUri;
        this.cache = cache;
    }

    public IReadOnlyList<LibraryOsEntry> Oses => this.cache.Oses;

    /// <summary>The library's address for a catalogue index address: <c>library/</c> beside it.</summary>
    public static Uri LibraryBase(Uri catalogueIndex) => new(catalogueIndex, "library/");

    /// <summary>
    /// Fetches the library's index and the manifest of each operating system into <paramref name="cacheFolder"/>. If that fails, the last copy
    /// that was read in full is used (<see cref="OnlineLibraryLoad.FromCache"/>), or there is none and the reason is given.
    /// </summary>
    public static async Task<OnlineLibraryLoad> OpenAsync(CatalogueClient client, Uri catalogueIndex, string cacheFolder, CancellationToken cancel = default)
    {
        Uri baseUri = LibraryBase(catalogueIndex);
        string? problem;
        try
        {
            string indexText = Encoding.UTF8.GetString(await client.GetFileAsync(new Uri(baseUri, "index.json"), cancel).ConfigureAwait(false));
            IReadOnlyList<LibraryOsEntry> entries = SegmentLibraryFolder.ParseIndex(indexText);

            // Everything is read and checked before anything is written, so a bad answer never replaces a good copy.
            List<(string Path, byte[] Bytes)> files = new() { ("index.json", Encoding.UTF8.GetBytes(indexText)) };
            foreach (LibraryOsEntry entry in entries)
            {
                Uri uri = Under(baseUri, entry.Manifest);
                byte[] bytes = await client.GetFileAsync(uri, cancel).ConfigureAwait(false);
                _ = SegmentLibraryManifest.Parse(Encoding.UTF8.GetString(bytes));
                files.Add((entry.Manifest, bytes));
            }

            foreach ((string path, byte[] bytes) in files)
            {
                string? target = Place(cacheFolder, path);
                if (target == null)
                {
                    throw new InvalidDataException("The library named a file outside itself.");
                }

                WriteAtomically(target, bytes);
            }

            return new OnlineLibraryLoad(new OnlineSegmentLibrary(client, baseUri, SegmentLibraryFolder.Open(cacheFolder)), false, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidDataException or IOException or SegmentLibraryFormatException)
        {
            problem = ex is TaskCanceledException && !cancel.IsCancellationRequested
                ? "The catalogue did not answer in time"
                : ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound }
                    ? "The catalogue has no segment library yet"
                    : ex.Message.TrimEnd('.', ' ');
            if (cancel.IsCancellationRequested)
            {
                return new OnlineLibraryLoad(null, false, "Cancelled");
            }
        }

        try
        {
            if (File.Exists(Path.Combine(cacheFolder, "index.json")))
            {
                return new OnlineLibraryLoad(new OnlineSegmentLibrary(client, baseUri, SegmentLibraryFolder.Open(cacheFolder)), true, problem);
            }
        }
        catch (Exception ex) when (ex is IOException or SegmentLibraryFormatException)
        {
        }

        return new OnlineLibraryLoad(null, false, problem);
    }

    public SegmentLibraryManifest LoadManifest(LibraryOsEntry entry) => this.cache.LoadManifest(entry);

    /// <summary>A segment can be used when its file is already here, or the manifest says it is published.</summary>
    public bool Has(LibraryOption option) => option.Available || this.cache.Has(option);

    /// <summary>The bytes of a segment already fetched, or null. Use <see cref="PrepareAsync"/> first.</summary>
    public byte[]? Get(LibraryOption option) => this.cache.Get(option);

    /// <summary>Fetches the segments that are not here yet. A file whose sha256 is not the id in the manifest is refused and not kept.</summary>
    public async Task PrepareAsync(IEnumerable<LibraryOption> options, CancellationToken cancel = default)
    {
        foreach (LibraryOption option in options)
        {
            if (this.cache.Has(option))
            {
                continue;
            }

            if (!option.Available)
            {
                throw new InvalidDataException($"The segment {option.PartNumber} is not published in the library.");
            }

            string? target = this.cache.Resolve(option.File);
            if (target == null)
            {
                throw new InvalidDataException("The library named a file outside itself.");
            }

            byte[] data = await this.client.GetFileAsync(Under(this.baseUri, option.File), cancel).ConfigureAwait(false);
            if (data.Length != option.Length || !Convert.ToHexString(SHA256.HashData(data)).Equals(option.Id, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"The downloaded segment {option.PartNumber} does not match the library's checksum. It was not used.");
            }

            WriteAtomically(target, data);
        }
    }

    /// <summary>An address the library names, resolved under the library's own address. One that leads anywhere else is refused.</summary>
    private static Uri Under(Uri baseUri, string relative)
    {
        Uri uri = new(baseUri, relative);
        if (!string.Equals(uri.Scheme, baseUri.Scheme, StringComparison.Ordinal) || !string.Equals(uri.Authority, baseUri.Authority, StringComparison.OrdinalIgnoreCase)
            || !uri.AbsolutePath.StartsWith(baseUri.AbsolutePath, StringComparison.Ordinal))
        {
            throw new InvalidDataException("The library named a file at another address. It was not fetched.");
        }

        return uri;
    }

    private static string? Place(string folder, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative))
        {
            return null;
        }

        string root = Path.GetFullPath(folder);
        string full = Path.GetFullPath(Path.Combine(root, relative));
        return full.StartsWith(root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    private static void WriteAtomically(string path, byte[] data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(temp, data);
        File.Move(temp, path, overwrite: true);
    }
}
