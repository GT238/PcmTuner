using System.Text;
using System.Text.RegularExpressions;

namespace PcmSuite.Tuning.Core.Catalogue;

/// <summary>
/// Downloads one XDF from an https address the person chose, into their XDF folder. It runs only when the person asks. It sends
/// nothing but the request for the file. The reply must look like an XDF (not a web page), and a file it replaces is kept as .bak.
/// </summary>
public static class XdfDownloader
{
    private const long MaxBytes = 32L * 1024 * 1024;

    /// <summary>A GitHub page address for a file (…/blob/…) is turned into the address of the file itself.</summary>
    public static Uri Normalize(Uri uri)
    {
        if (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            Match m = Regex.Match(uri.AbsolutePath, @"^/([^/]+)/([^/]+)/blob/(.+)$");
            if (m.Success)
            {
                return new Uri($"https://raw.githubusercontent.com/{m.Groups[1].Value}/{m.Groups[2].Value}/{m.Groups[3].Value}");
            }
        }

        return uri;
    }

    /// <summary>The file name to save under: the last part of the address, made safe, ending in .xdf.</summary>
    public static string FileNameFor(Uri uri)
    {
        string name = Uri.UnescapeDataString(Path.GetFileName(uri.AbsolutePath));
        foreach (char c in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(c, '_');
        }

        name = name.Trim();
        if (name.Length == 0 || name == ".xdf")
        {
            name = "downloaded.xdf";
        }

        return name.EndsWith(".xdf", StringComparison.OrdinalIgnoreCase) ? name : name + ".xdf";
    }

    /// <summary>True when the bytes are an XDF: XML that carries an XDFFORMAT element near its start.</summary>
    public static bool LooksLikeXdf(byte[] data)
    {
        string head = Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, 8192));
        return head.Contains("<XDFFORMAT", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Downloads <paramref name="address"/> into <paramref name="folder"/> and returns the saved path.</summary>
    public static async Task<string> DownloadAsync(HttpClient http, string address, string folder, CancellationToken cancel = default)
    {
        if (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out Uri? parsed) || !CatalogueClient.IsAllowed(parsed))
        {
            throw new InvalidDataException("Only https:// addresses are used.");
        }

        Uri uri = Normalize(parsed);
        byte[] data;
        try
        {
            using HttpResponseMessage response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is > MaxBytes)
            {
                throw new InvalidDataException("The file is larger than an XDF should be.");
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
                    throw new InvalidDataException("The file is larger than an XDF should be.");
                }
            }

            data = buffer.ToArray();
        }
        catch (TaskCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new IOException("The site did not answer in time.");
        }

        if (!LooksLikeXdf(data))
        {
            throw new InvalidDataException("That address did not give an XDF file (it may be a web page; use the link to the raw file).");
        }

        Directory.CreateDirectory(folder);
        string target = Path.Combine(folder, FileNameFor(uri));
        if (File.Exists(target) && !File.ReadAllBytes(target).AsSpan().SequenceEqual(data))
        {
            File.Copy(target, target + ".bak", overwrite: true);
        }

        string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await File.WriteAllBytesAsync(temp, data, cancel).ConfigureAwait(false);
        File.Move(temp, target, overwrite: true);
        return target;
    }
}
