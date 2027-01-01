using System.Security.Cryptography;

namespace PcmSuite.Tuning.Core.Catalogue;

/// <summary>Raised when a BIN cannot be assembled: something does not fit, or a segment is not the one the library said it was.</summary>
public sealed class SegmentAssemblyException : Exception
{
    public SegmentAssemblyException(string message)
        : base(message)
    {
    }
}

/// <summary>Where the bytes of a library segment come from (the catalogue's site, a folder, a test). Returns null when the file is not there.</summary>
public interface ISegmentSource
{
    byte[]? Get(LibraryOption option);
}

/// <summary>What <see cref="SegmentAssembler.Assemble"/> did: the new image, and which kinds came from the library and which stayed as they were.</summary>
public sealed record AssemblyResult(byte[] Image, IReadOnlyList<string> Placed, IReadOnlyList<string> Kept);

/// <summary>
/// Puts library segments into a base image, the customer's own read of their PCM. Only the byte ranges of the chosen kinds change: everything
/// else (the identity block, the VIN and the bytes around the segments) stays exactly as the base has it. Each segment's bytes are checked
/// against the sha256 the library names before they are used, so a wrong or damaged file is refused, never written.
/// This only places bytes. Whether the result is a valid image (checksums, CVNs, the right operating system) is for the caller to check.
/// </summary>
public static class SegmentAssembler
{
    /// <param name="manifest">The library manifest of the OS being built.</param>
    /// <param name="baseImage">The customer's own read. It is not changed; the result is a copy.</param>
    /// <param name="chosen">Kind to segment id. Kinds not listed keep the base's own bytes.</param>
    /// <param name="source">Where the segment bytes are read from.</param>
    public static AssemblyResult Assemble(
        SegmentLibraryManifest manifest, byte[] baseImage, IReadOnlyDictionary<string, string> chosen, ISegmentSource source)
    {
        if (baseImage.Length != manifest.ImageSize)
        {
            throw new SegmentAssemblyException(
                $"The base image is {baseImage.Length} bytes; OS {manifest.OsId} images are {manifest.ImageSize} bytes.");
        }

        // Look everything up and check everything before the first byte is written, so a failure leaves nothing half done.
        List<(string Kind, LibraryKind Layout, byte[] Bytes)> plan = new();
        foreach (KeyValuePair<string, string> pick in chosen)
        {
            if (!manifest.Kinds.TryGetValue(pick.Key, out LibraryKind? kind))
            {
                throw new SegmentAssemblyException($"OS {manifest.OsId} has no {pick.Key} segment in the library.");
            }

            string id = pick.Value.ToLowerInvariant();
            LibraryOption? option = kind.Options.FirstOrDefault(o => o.Id == id);
            if (option == null)
            {
                throw new SegmentAssemblyException($"The library has no such {pick.Key} segment for OS {manifest.OsId}.");
            }

            long room = kind.Ranges.Sum(r => r.End - r.Start + 1);
            if (option.Length != room)
            {
                throw new SegmentAssemblyException(
                    $"The {pick.Key} segment is {option.Length} bytes but OS {manifest.OsId} has room for {room}.");
            }

            byte[]? bytes = source.Get(option);
            if (bytes == null)
            {
                throw new SegmentAssemblyException($"The {pick.Key} segment {option.PartNumber} is not available ({option.File}).");
            }

            if (bytes.Length != option.Length || !Convert.ToHexString(SHA256.HashData(bytes)).Equals(option.Id, StringComparison.OrdinalIgnoreCase))
            {
                throw new SegmentAssemblyException($"The {pick.Key} segment {option.PartNumber} is not the file the library lists (its checksum differs).");
            }

            foreach ((long start, long end) in kind.Ranges)
            {
                if (start < 0 || end < start || end >= baseImage.Length)
                {
                    throw new SegmentAssemblyException($"The library's {pick.Key} range {start}-{end} does not fit the image.");
                }
            }

            plan.Add((pick.Key, kind, bytes));
        }

        byte[] image = (byte[])baseImage.Clone();
        foreach ((string _, LibraryKind layout, byte[] bytes) in plan)
        {
            int at = 0;
            foreach ((long start, long end) in layout.Ranges)
            {
                int length = (int)(end - start + 1);
                Buffer.BlockCopy(bytes, at, image, (int)start, length);
                at += length;
            }
        }

        List<string> placed = plan.Select(p => p.Kind).ToList();
        List<string> kept = manifest.Kinds.Keys.Where(k => !chosen.ContainsKey(k)).ToList();
        return new AssemblyResult(image, placed, kept);
    }
}
