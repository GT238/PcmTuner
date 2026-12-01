using PcmHacking;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;
using Xunit;
using static PcmSuite.Tests.SyntheticPcm;

namespace PcmSuite.Tests;

/// <summary>
/// E38 sum and CVN correction. The judge is PCM Hammer's own validator, asked for the strict verdict: every sum and every CVN good, not
/// just the sums it needs to accept a file for flashing. Made-up images, and PCM Hammer's own E38 test file.
/// </summary>
public class E38ChecksumTests
{
    private const string RealFile = "E38_2048KiB_12607218.bin";

    private static byte[] Real() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "PcmHammerTestData", RealFile));

    private static FileValidator.SumCvnVerdict Verdict(byte[] image) => new FileValidator(image, new NullLogger()).ValidateSumAndCvn();

    /// <summary>One image of each kind: made up and real.</summary>
    public static TheoryData<bool> Images => new() { false, true };

    private static byte[] Image(bool real) => real ? Real() : StockE38();

    /// <summary>A byte well inside each segment: past its sum (start) and CVN (start + 0x1E).</summary>
    public static TheoryData<bool, int> EditsInEachSegment
    {
        get
        {
            TheoryData<bool, int> data = new();
            foreach (bool real in new[] { false, true })
            {
                for (int s = 0; s < E38Segments.Length; s++)
                {
                    data.Add(real, s);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Images))]
    public void Image_IsAnE38_WithEverySumAndCvnGood(bool real)
    {
        byte[] image = Image(real);
        Assert.Equal(PcmType.E38, new FileValidator(image, new NullLogger()).GetFileType());
        Assert.Equal(FileValidator.SumCvnVerdict.Good, Verdict(image));
    }

    [Theory]
    [MemberData(nameof(Images))]
    public void UneditedImage_ComesOutByteIdentical(bool real)
    {
        byte[] image = Image(real);
        byte[] before = (byte[])image.Clone();

        ChecksumReport report = ChecksumService.CorrectAndValidate(image);

        Assert.True(report.Valid, report.Details);
        Assert.False(report.Corrected);
        Assert.Equal(before, image);
    }

    [Theory]
    [MemberData(nameof(EditsInEachSegment))]
    public void EditedSegment_GetsItsSumAndCvnCorrected_AndNothingElseChanges(bool real, int segmentIndex)
    {
        byte[] image = Image(real);
        int start = E38Segments[segmentIndex].Start;
        int edit = start + 0x40;
        image[edit] ^= 0x5A;
        byte[] edited = (byte[])image.Clone();
        Assert.Equal(FileValidator.SumCvnVerdict.SumError, Verdict(image));

        ChecksumReport report = ChecksumService.CorrectAndValidate(image);

        Assert.True(report.Valid, report.Details);
        Assert.True(report.Corrected);
        Assert.Equal(FileValidator.SumCvnVerdict.Good, Verdict(image));

        // Only this segment's sum and CVN moved.
        for (int i = 0; i < image.Length; i++)
        {
            bool sumOrCvn = (i >= start && i < start + 2) || (i >= start + 0x1E && i < start + 0x20);
            if (!sumOrCvn && edited[i] != image[i])
            {
                Assert.Fail($"Byte 0x{i:X6} changed, outside the sum and CVN of the segment at 0x{start:X6}.");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Images))]
    public void ChangeThatKeepsTheSum_StillGetsItsCvnRecomputed(bool real)
    {
        // Swapping two words leaves the word sum as it was, so PCM Hammer would accept the file and only warn about the CVN.
        byte[] image = Image(real);
        int at = E38Segments[1].Start + 0x40;
        while (image[at] == image[at + 2] && image[at + 1] == image[at + 3])
        {
            at += 2;    // two different words, or the swap changes nothing
        }

        (image[at], image[at + 1], image[at + 2], image[at + 3]) = (image[at + 2], image[at + 3], image[at], image[at + 1]);
        Assert.Equal(FileValidator.SumCvnVerdict.CvnWarning, Verdict(image));

        ChecksumReport report = ChecksumService.CorrectAndValidate(image);

        Assert.True(report.Corrected);
        Assert.Equal(FileValidator.SumCvnVerdict.Good, Verdict(image));
    }

    [Fact]
    public void SegmentInsideAnother_BothComeOutRight()
    {
        // Not a layout seen in a real E38, but nothing in the table forbids it: the speedometer segment inside the system segment.
        (int Start, int End)[] nested = (((int, int)[])E38Segments.Clone());
        nested[4] = (0x1C3A20, 0x1FFFFF);
        byte[] image = StockE38(nested);
        Assert.Equal(FileValidator.SumCvnVerdict.Good, Verdict(image));

        image[0x1D0000] ^= 0x5A;    // inside both
        ChecksumService.CorrectAndValidate(image);

        Assert.Equal(FileValidator.SumCvnVerdict.Good, Verdict(image));
    }

    [Fact]
    public void UnreadableTable_ChangesNothing_AndSaysSo()
    {
        byte[] image = StockE38();
        image[0x10000 + 0x24 + 3] |= 1;    // the operating system segment now starts on an odd address
        image[0x100000] ^= 0x5A;
        byte[] before = (byte[])image.Clone();

        IReadOnlyList<string> messages = E38Checksum.Correct(image);

        Assert.Contains("not corrected", Assert.Single(messages));
        Assert.Equal(before, image);
    }
}
