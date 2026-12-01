using PcmHacking;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>
/// Checksum correction for P05, P05b, P05c, P08, P10, P11, E54 and BlackBox, on PCM Hammer's own real images of each type. The judge is
/// PCM Hammer's validator: single-byte edits spread over the whole image must each come out as a file it accepts, with only a checksum
/// changed; an edit no checksum covers must change nothing.
/// </summary>
public class SimpleChecksumTests
{
    public static TheoryData<string, PcmType> Files => new()
    {
        { "P05_1024KiB_12603291.bin", PcmType.P05 },
        { "P05b_1024KiB_12599697.bin", PcmType.P05b },
        { "P05c_1024KiB_12616867.bin", PcmType.P05c },
        { "P08_512KiB_12221087.bin", PcmType.P08 },
        { "P10_512KiB_12597031.bin", PcmType.P10 },
        { "P11_512KiB_12586586.bin", PcmType.P11 },
        { "P11_512KiB_12593510.bin", PcmType.P11 },
        { "E54_512KiB_15166853.bin", PcmType.E54 },
        { "BlackBox_512KiB_16263425.bin", PcmType.BlackBox },
    };

    private static byte[] Real(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "PcmHammerTestData", name));

    private static PcmType TypeOf(byte[] image) => new FileValidator(image, new NullLogger()).GetFileType();

    [Theory]
    [MemberData(nameof(Files))]
    public void RealImage_IsRecognised_Valid_AndComesOutByteIdentical(string file, PcmType type)
    {
        byte[] image = Real(file);
        byte[] before = (byte[])image.Clone();
        Assert.Equal(type, TypeOf(image));

        ChecksumReport report = ChecksumService.CorrectAndValidate(image);

        Assert.True(report.Valid, report.Details);
        Assert.False(report.Corrected);
        Assert.DoesNotContain("No automatic correction", report.Summary);
        Assert.Equal(before, image);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void EditsAcrossTheImage_AreCorrected_AndOnlyAChecksumChanges(string file, PcmType type)
    {
        byte[] stock = Real(file);
        int corrected = 0;

        // One edit every 0x8000 bytes (offset a little so as not to land on a segment start), over the whole image.
        for (int at = 0x123; at < stock.Length; at += 0x8000)
        {
            byte[] image = (byte[])stock.Clone();
            image[at] ^= 0x5A;
            if (TypeOf(image) != type)
            {
                continue;    // the edit hit what identifies the image: not a tune
            }

            byte[] edited = (byte[])image.Clone();
            bool covered = !ChecksumService.Validate(image).Valid;
            ChecksumReport report = ChecksumService.CorrectAndValidate(image);

            Assert.True(report.Valid, $"Edit at 0x{at:X5}: {report.Summary}\n{report.Details}");
            int changed = Enumerable.Range(0, image.Length).Count(i => image[i] != edited[i]);
            if (covered)
            {
                Assert.True(report.Corrected, $"Edit at 0x{at:X5} was not corrected.");
                Assert.InRange(changed, 1, 4);    // one checksum: a 16-bit sum, or a P04-style 32-bit one
                corrected++;
            }
            else
            {
                Assert.Equal(0, changed);         // an area no checksum covers: nothing to correct
            }
        }

        Assert.True(corrected >= 5, $"Only {corrected} edits landed under a checksum.");
    }

    [Fact]
    public void P05c_IsCorrectedWithItsOwnSums_NotTheP04Routine()
    {
        byte[] image = Real("P05c_1024KiB_12616867.bin");
        Assert.True(SimpleChecksums.IsP05cLayout(image));
        Assert.False(SimpleChecksums.IsP05cLayout(Real("P05_1024KiB_12603291.bin")));

        image[0x10123] ^= 0x5A;    // in the engine calibration, 0x8002-0x1FFFF, whose sum is at 0x8000
        IReadOnlyList<string> messages = SimpleChecksums.CorrectP05c(image);

        Assert.Contains(messages, m => m.StartsWith("Engine Calibration @ 0x08000: fixed"));
        Assert.Contains(messages, m => m.StartsWith("Operating System @ 0x20880: OK"));
    }

    [Fact]
    public void TableOutsideTheImage_ChangesNothing_AndSaysSo()
    {
        byte[] image = Real("BlackBox_512KiB_16263425.bin");
        image[0x2000C] = 0xFF;    // the first segment now starts far past the end
        image[0x10123] ^= 0x5A;
        byte[] before = (byte[])image.Clone();

        IReadOnlyList<string> messages = SimpleChecksums.CorrectBlackBox(image);

        Assert.Contains("not corrected", Assert.Single(messages));
        Assert.Equal(before, image);
    }
}
