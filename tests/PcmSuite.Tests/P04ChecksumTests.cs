using PcmHacking;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;
using Xunit;
using static PcmSuite.Tests.SyntheticPcm;

namespace PcmSuite.Tests;

/// <summary>
/// P04 and P04 early checksum correction. The judge is PCM Hammer's own validator: a corrected file must be one it accepts at flash time.
/// Made-up images cover each layout the validator tells apart; PCM Hammer's own P04 test files check it on real code and calibration.
/// </summary>
public class P04ChecksumTests
{
    /// <summary>A byte in the calibration, away from the checksum, the OS id and the parameter block.</summary>
    private const int CalibrationByte = 0x10000;

    public static TheoryData<P04Layout> Layouts => new()
    {
        P04Layout.Early256, P04Layout.NoParamBlock512, P04Layout.ParamBlock512, P04Layout.OsIdAt7FFF8,
    };

    /// <summary>PCM Hammer's real P04 images (copied next to the tests from the PCM Hammer sources).</summary>
    public static TheoryData<string> RealFiles => new()
    {
        "P04_Early_256KiB_16238457.bin", "P04_Early_512KiB_16248316.bin", "P04_512KiB_9389346.bin",
    };

    private static byte[] Real(string name) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "PcmHammerTestData", name));

    private static PcmType TypeOf(byte[] image) => new FileValidator(image, new NullLogger()).GetFileType();

    [Theory]
    [MemberData(nameof(Layouts))]
    public void MadeUpImage_IsAValidP04(P04Layout layout)
    {
        byte[] image = StockP04(layout);
        Assert.Equal(layout == P04Layout.Early256 ? PcmType.P04_Early : PcmType.P04, TypeOf(image));
        Assert.True(ChecksumService.Validate(image).Valid);
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void UneditedImage_ComesOutByteIdentical(P04Layout layout)
    {
        byte[] image = StockP04(layout);
        byte[] before = (byte[])image.Clone();

        ChecksumReport report = ChecksumService.CorrectAndValidate(image);

        Assert.True(report.Valid);
        Assert.False(report.Corrected);
        Assert.Equal(before, image);
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void EditedCalibration_IsCorrected_AndPcmHammerAcceptsIt(P04Layout layout)
    {
        byte[] image = StockP04(layout);
        image[CalibrationByte] ^= 0x5A;
        byte[] edited = (byte[])image.Clone();
        Assert.False(ChecksumService.Validate(image).Valid);

        ChecksumReport report = ChecksumService.CorrectAndValidate(image);

        Assert.True(report.Valid, report.Details);
        Assert.True(report.Corrected);
        AssertOnlyTheSumChanged(edited, image, P04SumAddress);
    }

    [Fact]
    public void ParamBlockImage_LeavesTheParamBlockOutOfTheSum()
    {
        // The parameter block changes in the PCM, so a 1998 and later sum does not cover it: a change there needs no correction.
        byte[] image = StockP04(P04Layout.ParamBlock512);
        image[0x4100] ^= 0xFF;
        Assert.True(ChecksumService.Validate(image).Valid);
    }

    [Fact]
    public void NoParamBlockImage_KeepsItsSumOverTheWholeFile()
    {
        // A 1997 image has no parameter block: 0x4000-0x7FFF is ordinary data and stays inside the sum after a correction.
        byte[] image = StockP04(P04Layout.NoParamBlock512);
        image[CalibrationByte] ^= 0x5A;
        ChecksumService.CorrectAndValidate(image);

        Assert.True(P04Checksum.TryFindSumAddress(image, out uint sumAddress));
        uint wholeFile = WordSum(image, sumAddress, skipFrom: 0, skipTo: 0);
        Assert.Equal(wholeFile, ReadUInt32(image, sumAddress));
    }

    [Theory]
    [MemberData(nameof(RealFiles))]
    public void RealImage_IsValid_AndComesOutByteIdentical(string name)
    {
        byte[] image = Real(name);
        byte[] before = (byte[])image.Clone();
        Assert.True(TypeOf(image) is PcmType.P04 or PcmType.P04_Early);

        ChecksumReport report = ChecksumService.CorrectAndValidate(image);

        Assert.True(report.Valid, report.Details);
        Assert.False(report.Corrected);
        Assert.Equal(before, image);
    }

    [Theory]
    [MemberData(nameof(RealFiles))]
    public void RealImage_EditedCalibration_IsCorrected_AndPcmHammerAcceptsIt(string name)
    {
        byte[] image = Real(name);
        Assert.True(P04Checksum.TryFindSumAddress(image, out uint sumAddress));
        Assert.False(CalibrationByte >= sumAddress && CalibrationByte < sumAddress + 4);

        image[CalibrationByte] ^= 0x5A;
        byte[] edited = (byte[])image.Clone();
        Assert.False(ChecksumService.Validate(image).Valid);

        ChecksumReport report = ChecksumService.CorrectAndValidate(image);

        Assert.True(report.Valid, report.Details);
        Assert.True(report.Corrected);
        AssertOnlyTheSumChanged(edited, image, sumAddress);
    }

    [Fact]
    public void NoChecksumPointer_ChangesNothing_AndSaysSo()
    {
        byte[] image = StockP04(P04Layout.NoParamBlock512);
        image[0x1000] = 0x00;    // break the code PCM Hammer searches for
        image[CalibrationByte] ^= 0x5A;
        byte[] before = (byte[])image.Clone();

        IReadOnlyList<string> messages = P04Checksum.Correct(image);

        Assert.Contains("not corrected", Assert.Single(messages));
        Assert.Equal(before, image);
        Assert.StartsWith("Could not correct", ChecksumService.CorrectAndValidate(image).Summary);
    }

    private static void AssertOnlyTheSumChanged(byte[] before, byte[] after, uint sumAddress)
    {
        for (int i = 0; i < before.Length; i++)
        {
            if (i < sumAddress || i >= sumAddress + 4)
            {
                Assert.True(before[i] == after[i], $"Byte 0x{i:X5} changed, outside the checksum at 0x{sumAddress:X5}.");
            }
        }
    }

    /// <summary>A plain word sum over the file, leaving out the sum, the OS id (6 bytes from the end) and [skipFrom, skipTo).</summary>
    private static uint WordSum(byte[] image, uint sumAddress, int skipFrom, int skipTo)
    {
        uint sum = 0;
        for (int a = 0; a < image.Length; a += 2)
        {
            bool skipped = (a >= sumAddress && a < sumAddress + 4) || (a >= image.Length - 6 && a < image.Length - 2) || (a >= skipFrom && a < skipTo);
            if (!skipped)
            {
                unchecked { sum += (uint)((image[a] << 8) | image[a + 1]); }
            }
        }

        return sum;
    }

    private static uint ReadUInt32(byte[] image, uint at) =>
        (uint)((image[at] << 24) | (image[at + 1] << 16) | (image[at + 2] << 8) | image[at + 3]);

    private sealed class NullLogger : ILogger
    {
        public void AddUserMessage(string message) { }
        public void AddDebugMessage(string message) { }
        public void StatusUpdateActivity(string activity) { }
        public void StatusUpdateTimeRemaining(string remaining) { }
        public void StatusUpdatePercentDone(string percent) { }
        public void StatusUpdateRetryCount(string retries) { }
        public void StatusUpdateProgressBar(double completed, bool visible) { }
        public void StatusUpdateKbps(string kbps) { }
        public void StatusUpdateReset() { }
        public void StatusUpdateReset(string unused) { }
    }
}
