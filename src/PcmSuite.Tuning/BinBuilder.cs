using PcmSuite.Tuning.Core.Catalogue;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tune;

/// <summary>An image made from library segments, with what the Tuner's own checks say about it. Nothing has been written to disk.</summary>
public sealed record BuiltBin(
    byte[] Image,
    IReadOnlyList<string> Placed,
    IReadOnlyList<string> Kept,
    string BaseOsId,
    ChecksumReport Checksums,
    CvnReport? Cvn);

/// <summary>
/// Builds a BIN from library segments and the customer's own read, then checks it the way every other image in the Tuner is checked. The
/// library's list is for one operating system and its addresses are that system's, so a base that runs another (or whose system cannot be
/// identified) is refused, never built. Checksums are not corrected here: segments copied from a genuine calibration of the same system
/// already carry their own, so a failure is shown as a failure.
/// </summary>
public static class BinBuilder
{
    /// <exception cref="SegmentAssemblyException">The base is not an image this library list can be built into, or a segment is refused.</exception>
    public static BuiltBin Build(
        SegmentLibraryManifest manifest, byte[] baseImage, IReadOnlyDictionary<string, string> chosen, ISegmentSource source, GmCvnReference reference)
    {
        string? baseOs = SegmentSwapGuard.OperatingSystemId(baseImage);
        switch (SegmentSwapGuard.Compare(manifest.OsId, baseOs))
        {
            case OsMatch.Different:
                throw new SegmentAssemblyException(
                    $"The base image runs operating system {baseOs}, and this list is for {manifest.OsId}. " +
                    "Segments only fit the system they were made for, so nothing was built.");
            case OsMatch.Unknown:
                throw new SegmentAssemblyException(
                    "The operating system of the base image could not be identified, so there is no way to tell whether these segments fit. Nothing was built.");
        }

        AssemblyResult result = SegmentAssembler.Assemble(manifest, baseImage, chosen, source);
        return new BuiltBin(
            result.Image, result.Placed, result.Kept, baseOs!, ChecksumService.Validate(result.Image), GmCvn.Check(result.Image, reference));
    }
}
