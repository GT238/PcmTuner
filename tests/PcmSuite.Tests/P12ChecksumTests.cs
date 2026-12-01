using PcmHacking;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;
using Xunit;
using static PcmSuite.Tests.SyntheticPcm;

namespace PcmSuite.Tests;

/// <summary>
/// P12 and P12b checksum correction. The judge is PCM Hammer's own validator. Made-up images with the records of real ones, and PCM
/// Hammer's own P12 and P12b test files.
/// </summary>
public class P12ChecksumTests
{
    /// <summary>Which image: a P12 or a P12b, made up or real.</summary>
    public enum Kind { MadeUpP12, MadeUpP12b, RealP12, RealP12b }

    public static TheoryData<Kind> Kinds => new() { Kind.MadeUpP12, Kind.MadeUpP12b, Kind.RealP12, Kind.RealP12b };

    /// <summary>Every kind of image with every one of its eight checksums.</summary>
    public static TheoryData<Kind, int> EditsInEachChecksum
    {
        get
        {
            TheoryData<Kind, int> data = new();
            foreach (Kind kind in Enum.GetValues<Kind>())
            {
                for (int r = 0; r < 8; r++)
                {
                    data.Add(kind, r);
                }
            }

            return data;
        }
    }

    private static byte[] Image(Kind kind) => kind switch
    {
        Kind.MadeUpP12 => StockP12(P12Layout),
        Kind.MadeUpP12b => StockP12(P12bLayout),
        Kind.RealP12 => Real("P12_1024KiB_12606400.bin"),
        _ => Real("P12b_2048KiB_12613422.bin"),
    };

    private static P12Record[] Layout(Kind kind) => kind is Kind.MadeUpP12 or Kind.RealP12 ? P12Layout : P12bLayout;

    private static PcmType Expected(Kind kind) => kind is Kind.MadeUpP12 or Kind.RealP12 ? PcmType.P12 : PcmType.P12b;

    private static byte[] Real(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "PcmHammerTestData", name));

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Image_IsRecognised_AndValid(Kind kind)
    {
        byte[] image = Image(kind);
        Assert.Equal(Expected(kind), new FileValidator(image, new NullLogger()).GetFileType());
        Assert.True(ChecksumService.Validate(image).Valid);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void UneditedImage_ComesOutByteIdentical(Kind kind)
    {
        byte[] image = Image(kind);
        byte[] before = (byte[])image.Clone();

        ChecksumReport report = ChecksumService.CorrectAndValidate(image);

        Assert.True(report.Valid, report.Details);
        Assert.False(report.Corrected);
        Assert.Equal(before, image);
    }

    [Theory]
    [MemberData(nameof(EditsInEachChecksum))]
    public void EditUnderOneChecksum_IsCorrected_AndOnlyThatSumChanges(Kind kind, int record)
    {
        byte[] image = Image(kind);
        P12Record checksum = Layout(kind)[record];
        image[checksum.Start2 + 0x10] ^= 0x5A;
        byte[] edited = (byte[])image.Clone();
        Assert.False(ChecksumService.Validate(image).Valid);

        ChecksumReport report = ChecksumService.CorrectAndValidate(image);

        Assert.True(report.Valid, report.Details);
        Assert.True(report.Corrected);
        for (int i = 0; i < image.Length; i++)
        {
            if ((i < checksum.SumAddress || i > checksum.SumAddress + 1) && edited[i] != image[i])
            {
                Assert.Fail($"Byte 0x{i:X6} changed, outside the sum at 0x{checksum.SumAddress:X6}.");
            }
        }
    }

    [Fact]
    public void SumInsideAnotherChecksumsBlocks_BothComeOutRight()
    {
        // Not a layout seen in a real P12: the speedometer's sum kept inside the engine calibration's blocks, so when the speedometer's sum
        // changes, so must the engine calibration's.
        P12Record[] layout = (P12Record[])P12Layout.Clone();
        layout[6] = layout[6] with { SumAddress = 0x021000 };
        byte[] image = StockP12(layout);
        Assert.True(ChecksumService.Validate(image).Valid);

        image[layout[6].Start2 + 0x10] ^= 0x5A;
        ChecksumReport report = ChecksumService.CorrectAndValidate(image);

        Assert.True(report.Valid, report.Details);
    }

    [Fact]
    public void UnreadableRecords_ChangeNothing_AndSaySo()
    {
        byte[] image = StockP12(P12Layout);
        image[0x80C4 + 3] |= 1;    // the engine calibration's sum now on an odd address
        image[0x30010] ^= 0x5A;
        byte[] before = (byte[])image.Clone();

        IReadOnlyList<string> messages = P12Checksum.Correct(image);

        Assert.Contains("not corrected", Assert.Single(messages));
        Assert.Equal(before, image);
    }
}
