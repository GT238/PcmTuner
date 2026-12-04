using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>
/// Callers used to decide whether a correction worked by searching its text for "fixed" and "not corrected".
/// These pin the structured outcomes that replaced that.
/// </summary>
public class CorrectionResultTests
{
    [Fact]
    public void FixedLines_AreCounted_AndNoFailure()
    {
        byte[] image = SyntheticPcm.Stock(512 * 1024, 12212156, 1);
        ChecksumCalculator.CorrectSegmentTable(image);                 // settle the image first

        CorrectionResult unchanged = ChecksumCalculator.CorrectSegmentTable(image);
        Assert.Equal(0, unchanged.FixedCount);
        Assert.Null(unchanged.Failure);
        Assert.All(unchanged.Lines, line => Assert.Equal(CorrectionOutcome.Unchanged, line.Outcome));

        image[ChecksumCalculator.ReadSegments(image)[1].StartAddress + 100] ^= 0x5A;
        CorrectionResult fixedResult = ChecksumCalculator.CorrectSegmentTable(image);

        Assert.Equal(1, fixedResult.FixedCount);
        Assert.True(fixedResult.Corrected);
        Assert.Null(fixedResult.Failure);
        Assert.Single(fixedResult.Lines, line => line.Outcome == CorrectionOutcome.Fixed);
    }

    [Fact]
    public void FailedCorrection_ExposesTheFailure_AndDoesNotCountAsCorrected()
    {
        CorrectionResult result = P04Checksum.Correct(new byte[100]);

        Assert.Equal(0, result.FixedCount);
        Assert.False(result.Corrected);
        Assert.NotNull(result.Failure);
        Assert.Contains("not corrected", result.Failure);
        Assert.Single(result.Lines);
        Assert.Equal(CorrectionOutcome.Failed, result.Lines[0].Outcome);
    }

    [Fact]
    public void SkippedSegments_AreNotCountedAsFailures()
    {
        byte[] erased = new byte[0x1000];
        Array.Fill(erased, (byte)0xFF);

        CorrectionResult result = ChecksumCalculator.CorrectSegmentTable(erased);

        Assert.Equal(8, result.Count);
        Assert.Equal(0, result.FixedCount);
        Assert.Null(result.Failure);
        Assert.All(result.Lines, line => Assert.Equal(CorrectionOutcome.Skipped, line.Outcome));
    }
}
