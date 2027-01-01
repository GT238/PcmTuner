using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Catalogue;
using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>
/// The catalogue and the Tuner describe a P01/P59 image's segments independently (the catalogue in Python, the Tuner in C#). This checks they
/// put every calibration segment at the same addresses, on a real image: PCM Hammer's own P59 test file, OS 12592433. The manifest is a copy of
/// the catalogue's example for that OS (spec/examples/library-os-12592433.json there).
/// </summary>
public class SegmentLibraryConformanceTests
{
    private static readonly Dictionary<string, string> KindOfTunerName = new()
    {
        ["Engine Calibration"] = "EngineCal",
        ["Engine Diagnostics"] = "EngineDiag",
        ["Transmission Calibration"] = "TransCal",
        ["Transmission Diagnostics"] = "TransDiag",
        ["Fuel System"] = "Fuel",
        ["System"] = "System",
        ["Speedometer"] = "Speedometer",
    };

    private static byte[] Image() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "PcmHammerTestData", "P59_1024KiB_12592433.bin"));

    private static SegmentLibraryManifest Manifest() =>
        SegmentLibraryManifest.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "library-os-12592433.json")));

    [Fact]
    public void TheOsIdAndImageSizeAgree()
    {
        byte[] image = Image();
        SegmentLibraryManifest m = Manifest();

        Assert.Equal(m.OsId, SegmentSwapGuard.OperatingSystemId(image));
        Assert.Equal(image.Length, m.ImageSize);
    }

    [Fact]
    public void EveryCalibrationSegmentSitsWhereTheTunerFindsIt()
    {
        SegmentLibraryManifest m = Manifest();
        IReadOnlyList<SegmentInfo> found = ChecksumCalculator.ReadSegments(Image(), requireP01Signature: false);

        foreach (KeyValuePair<string, string> pair in KindOfTunerName)
        {
            SegmentInfo segment = found.Single(s => s.Name == pair.Key);

            // The catalogue starts a segment at its checksum word (spec/SEGMENTS.md section 2), end inclusive.
            Assert.Equal(new[] { ((long)segment.ChecksumAddress, (long)segment.EndAddress) }, m.Kinds[pair.Value].Ranges);
        }
    }

    [Fact]
    public void TheOsSegmentEndsWhereTheTunerSaysTheOsEnds()
    {
        SegmentLibraryManifest m = Manifest();
        SegmentInfo whole = ChecksumCalculator.ReadSegments(Image(), requireP01Signature: false).Single(s => s.Index == 0);

        Assert.Equal((long)whole.EndAddress, m.Kinds["OS"].Ranges[^1].End);
        Assert.Equal(0, m.Kinds["OS"].Ranges[0].Start);
    }

    [Fact]
    public void NoKindOverlapsAnotherAndTheOutsideRangesFillTheRest()
    {
        SegmentLibraryManifest m = Manifest();
        List<(long Start, long End)> all = m.Kinds.Values.SelectMany(k => k.Ranges).Concat(m.OutsideSegments).OrderBy(r => r.Start).ToList();

        Assert.Equal(0, all[0].Start);
        for (int i = 1; i < all.Count; i++)
        {
            Assert.Equal(all[i - 1].End + 1, all[i].Start);                   // no gap and no overlap
        }

        Assert.Equal(m.ImageSize - 1, all[^1].End);
    }
}
