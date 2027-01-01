using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PcmSuite.Tuning.Core.Catalogue;

/// <summary>The result of asking for the catalogue's index: the index (from the network or, failing that, the last good copy) or why not.</summary>
public sealed record CatalogueLoad(CatalogueIndex? Index, bool FromCache, string? Problem, DateTime? CachedAt = null);

/// <summary>
/// Reads the Tuning Files archive: its index.json and the BINs its segments come from. Apart from an XDF download the person starts
/// themselves (<see cref="XdfDownloader"/>), this is the only thing in the Tuner that contacts the internet, and it only runs after the person has switched it on. It sends nothing but the address of a public file: no
/// BIN, no name, no setting. Every download is checked against the sha256 the index lists before it is used or kept.
/// </summary>
public sealed class CatalogueClient
{

    /// <summary>Larger than any P01/P59 BIN (1 MiB) and the index; a bigger response is not what this expects.</summary>
    private const long MaxBytes = 8 * 1024 * 1024;

    private readonly HttpClient http;
    private readonly string cacheFolder;

    public CatalogueClient(HttpClient http, string cacheFolder)
    {
        this.http = http;
        this.cacheFolder = cacheFolder;
    }

    private string IndexCache => Path.Combine(this.cacheFolder, "index.json");

    private string BinCache(string sha256) => Path.Combine(this.cacheFolder, "bins", sha256.ToLowerInvariant() + ".bin");

    /// <summary>A normal HTTP client for the Tuner: short timeout, a generic user agent that says nothing about the person or the machine.</summary>
    public static HttpClient CreateHttpClient()
    {
        HttpClient client = new() { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("PcmTuner");
        return client;
    }

    /// <summary>Only https is used, except for a loopback address (a local copy of the archive).</summary>
    public static bool IsAllowed(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback);

    public async Task<CatalogueLoad> LoadIndexAsync(string indexUrl, CancellationToken cancel = default)
    {
        string? problem;
        try
        {
            if (!Uri.TryCreate(indexUrl, UriKind.Absolute, out Uri? uri) || !IsAllowed(uri))
            {
                return new CatalogueLoad(null, false, "The catalogue address is not an https address.");
            }

            string text = Encoding.UTF8.GetString(await this.GetBytesAsync(uri, cancel).ConfigureAwait(false));
            CatalogueIndex index = CatalogueIndex.Parse(text);
            WriteAtomically(this.IndexCache, Encoding.UTF8.GetBytes(text));
            return new CatalogueLoad(index, false, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidDataException or IOException)
        {
            problem = ex is TaskCanceledException
                ? "The catalogue did not answer in time"
                : ex.Message.TrimEnd('.', ' ') + (ex.InnerException != null ? " (" + ex.InnerException.Message.TrimEnd('.', ' ') + ")" : string.Empty);
        }

        // Offline, or the site is down: the last copy that was read in full is better than nothing.
        try
        {
            if (File.Exists(this.IndexCache))
            {
                return new CatalogueLoad(
                    CatalogueIndex.Parse(File.ReadAllText(this.IndexCache, Encoding.UTF8)), true, problem, File.GetLastWriteTime(this.IndexCache));
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
        }

        return new CatalogueLoad(null, false, problem);
    }

    /// <summary>A BIN of the archive, from the cache if it is there, else downloaded. Either way it is checked against its sha256.</summary>
    public async Task<byte[]> GetBinAsync(CatalogueFile file, Uri indexUri, CancellationToken cancel = default)
    {
        string cached = this.BinCache(file.Sha256);
        if (File.Exists(cached))
        {
            byte[] have = await File.ReadAllBytesAsync(cached, cancel).ConfigureAwait(false);
            if (Sha(have) == file.Sha256.ToLowerInvariant())
            {
                return have;
            }
        }

        Uri uri = new(indexUri, file.DownloadUrl);
        if (!IsAllowed(uri))
        {
            throw new InvalidDataException("The catalogue pointed at a download that is not an https address.");
        }

        byte[] data = await this.GetBytesAsync(uri, cancel).ConfigureAwait(false);
        if (Sha(data) != file.Sha256.ToLowerInvariant())
        {
            throw new InvalidDataException($"The downloaded file does not match the catalogue's checksum for {file.Name}. It was not used.");
        }

        WriteAtomically(cached, data);
        return data;
    }

    /// <summary>One public file of the catalogue's site (the segment library's index, manifests and segment files). Only https, or a loopback address; never larger than <see cref="MaxBytes"/>.</summary>
    public Task<byte[]> GetFileAsync(Uri uri, CancellationToken cancel = default)
    {
        if (!IsAllowed(uri))
        {
            throw new InvalidDataException("The catalogue pointed at a file that is not an https address.");
        }

        return this.GetBytesAsync(uri, cancel);
    }

    /// <summary>
    /// One more try when the connection itself fails (a dropped or refused connection, a failed TLS handshake: the kind of hiccup that is gone a
    /// second later). An answer from the server, even an error, is final.
    /// </summary>
    private async Task<byte[]> GetBytesAsync(Uri uri, CancellationToken cancel)
    {
        try
        {
            return await this.GetBytesOnceAsync(uri, cancel).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == null)
        {
            await Task.Delay(this.RetryDelay, cancel).ConfigureAwait(false);
            return await this.GetBytesOnceAsync(uri, cancel).ConfigureAwait(false);
        }
    }

    /// <summary>The pause before the second try; short in a test.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromMilliseconds(800);

    private async Task<byte[]> GetBytesOnceAsync(Uri uri, CancellationToken cancel)
    {
        using HttpResponseMessage response = await this.http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is > MaxBytes)
        {
            throw new InvalidDataException("The response is larger than the Tuner expects.");
        }

        await using Stream body = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        using MemoryStream buffer = new();
        byte[] chunk = new byte[64 * 1024];
        int n;
        while ((n = await body.ReadAsync(chunk, cancel).ConfigureAwait(false)) > 0)
        {
            buffer.Write(chunk, 0, n);
            if (buffer.Length > MaxBytes)
            {
                throw new InvalidDataException("The response is larger than the Tuner expects.");
            }
        }

        return buffer.ToArray();
    }

    private static string Sha(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    /// <summary>Written beside the target and moved into place, so a crash never leaves half a file that later reads as good.</summary>
    private static void WriteAtomically(string path, byte[] data)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(temp, data);
            File.Move(temp, path, overwrite: true);
        }
        catch (IOException)
        {
            // A cache that cannot be written is not an error: the data was still read.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
