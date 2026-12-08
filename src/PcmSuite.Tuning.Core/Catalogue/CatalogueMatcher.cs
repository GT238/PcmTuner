using System.Security.Cryptography;
using PcmSuite.Tuning.Core.Models;
using PcmSuite.Tuning.Core.Parsers;

namespace PcmSuite.Tuning.Core.Catalogue;

/// <summary>A catalogue segment that can be put into the open BIN, and how it relates to it.</summary>
/// <param name="SameOs">The open BIN's operating system is one the segment was read from. False: it fits the layout, but was never seen with this OS.</param>
/// <param name="IdenticalToOpen">The open BIN already holds exactly these bytes in that segment, so copying it changes nothing.</param>
public sealed record CatalogueCandidate(CatalogueSegment Segment, int TableIndex, bool SameOs, bool IdenticalToOpen);

/// <summary>
/// Which catalogue segments could go into a given BIN (spec/SEGMENTS.md, "Compatibility"). A segment is offered only when the BIN's own
/// segment table has a segment of the same kind at exactly the same place and length, in an image of the same size. The operating
/// system is not required to match, but it decides the group the segment is shown in.
/// </summary>
public static class CatalogueMatcher
{
    /// <summary>The segment table's names in table order; entry 0 is the OS, which is never offered (it spans the whole image).</summary>
    public static readonly string[] Kinds = { "OS", "EngineCal", "EngineDiag", "TransCal", "TransDiag", "Fuel", "System", "Speedometer" };

    public static IReadOnlyList<CatalogueCandidate> Find(
        CatalogueIndex index, byte[] open, bool includeModified = false, bool includeNeedsMetadata = false)
    {
        if (GmCvn.ReadP01P59Segments(open) == null)
        {
            return Array.Empty<CatalogueCandidate>();
        }

        string? openOs = OsIdDetector.HeaderOsId(open);
        IReadOnlyList<SegmentInfo> table = ChecksumCalculator.ReadSegments(open, requireP01Signature: false);
        List<CatalogueCandidate> found = new();
        foreach (SegmentInfo info in table.Where(t => t.Index > 0 && t.Index < Kinds.Length))
        {
            long start = info.ChecksumAddress;
            long end = info.EndAddress;
            if (end <= start || end >= open.Length)
            {
                continue;
            }

            string openId = Convert.ToHexString(SHA256.HashData(open.AsSpan((int)start, (int)(end - start + 1)))).ToLowerInvariant();
            foreach (CatalogueSegment s in index.Segments)
            {
                if (s.Kind != Kinds[info.Index] || s.ImageSize != open.Length || s.Ranges.Count != 1
                    || s.Ranges[0].Start != start || s.Ranges[0].End != end || s.Length != end - start + 1
                    || s.SeenIn.Count == 0 || !s.ChecksumOk)
                {
                    continue;
                }

                if ((s.Modified && !includeModified) || (s.NeedsMetadata && !includeNeedsMetadata))
                {
                    continue;
                }

                bool sameOs = openOs != null && s.SeenIn.Any(x => x.OsId == openOs);
                found.Add(new CatalogueCandidate(s, info.Index, sameOs, s.Id == openId));
            }
        }

        // Same operating system first, then by kind in table order, then the ones that would actually change something.
        return found
            .OrderByDescending(c => c.SameOs)
            .ThenBy(c => c.TableIndex)
            .ThenBy(c => c.IdenticalToOpen)
            .ThenBy(c => c.Segment.PartNumberDecimal, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// What the open BIN already carries, as far as the catalogue knows: for each table position whose bytes are exactly a catalogue segment,
    /// that segment (with its engine or transmission). A segment the catalogue has never seen is simply absent.
    /// </summary>
    public static IReadOnlyDictionary<int, CatalogueSegment> Identify(CatalogueIndex index, byte[] open)
    {
        Dictionary<int, CatalogueSegment> known = new();
        if (GmCvn.ReadP01P59Segments(open) == null)
        {
            return known;
        }

        Dictionary<string, CatalogueSegment> byId = new(StringComparer.Ordinal);
        foreach (CatalogueSegment s in index.Segments.Where(x => x.ImageSize == open.Length))
        {
            byId.TryAdd(s.Id, s);
        }

        foreach (SegmentInfo info in ChecksumCalculator.ReadSegments(open, requireP01Signature: false).Where(t => t.Index > 0 && t.Index < Kinds.Length))
        {
            long start = info.ChecksumAddress;
            long end = info.EndAddress;
            if (end <= start || end >= open.Length)
            {
                continue;
            }

            string id = Convert.ToHexString(SHA256.HashData(open.AsSpan((int)start, (int)(end - start + 1)))).ToLowerInvariant();
            if (byId.TryGetValue(id, out CatalogueSegment? seg))
            {
                known[info.Index] = seg;
            }
        }

        return known;
    }
}
