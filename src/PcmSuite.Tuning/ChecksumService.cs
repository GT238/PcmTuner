using System.Text;
using PcmHacking;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tune;

/// <summary>What the checks said about an image.</summary>
public sealed record ChecksumReport(bool Valid, bool Corrected, string Summary, string Details);

/// <summary>
/// Checks and corrects the checksums of a BIN. PCMHammer's own FileValidator identifies the image and
/// does the checking, so this agrees with what PCMHammer will accept at flash time. The fixing is
/// ours, because PCMHammer only validates.
/// </summary>
public static class ChecksumService
{
    /// <summary>True when PCMHammer identifies the image as a P01 or P59.</summary>
    public static bool IsP01P59(byte[] image)
    {
        PcmType type = new FileValidator(image, new CaptureLogger()).GetFileType();
        return type is PcmType.P01 or PcmType.P59;
    }

    /// <summary>The family PCM Hammer identifies the image as ("P59", "P04 early"), or null when it does not recognise it.</summary>
    public static string? FamilyName(byte[] image)
    {
        PcmType type = new FileValidator(image, new CaptureLogger()).GetFileType();
        return type == PcmType.Undefined ? null : type.ToString().Replace("_Early", " early").Replace('_', ' ');
    }

    /// <summary>Check an image without changing it.</summary>
    public static ChecksumReport Validate(byte[] image)
    {
        CaptureLogger log = new();
        PcmType type = new FileValidator(image, new CaptureLogger()).GetFileType();
        bool valid = new FileValidator(image, log).IdentifyAndValidate();

        string summary = valid
            ? $"All checksums are valid ({type})."
            : type == PcmType.Undefined
                ? "PCMHammer does not recognise this image."
                : $"Checksums are NOT valid for this {type} image.";
        return new ChecksumReport(valid, false, summary, log.Text);
    }

    /// <summary>
    /// Correct what can be corrected in place (P01 and P59, any size; P04, P04 early and the P05 family; P08, P10, P11, E54, BlackBox;
    /// E38 sums and CVNs; P12 and P12b), then check with PCMHammer's validator. Not corrected yet: E92 and E39/E39a.
    /// </summary>
    public static ChecksumReport CorrectAndValidate(byte[] image)
    {
        PcmType type = new FileValidator(image, new CaptureLogger()).GetFileType();

        CorrectionResult? result = type switch
        {
            PcmType.P01 or PcmType.P59 => ChecksumCalculator.CorrectSegmentTable(image),

            // PCM Hammer checks all of these with its P04 routine, except an image marked as laid out like a P05c, whatever its type.
            PcmType.P04 or PcmType.P04_Early or PcmType.P05 or PcmType.P05b or PcmType.P05c =>
                SimpleChecksums.IsP05cLayout(image) ? SimpleChecksums.CorrectP05c(image) : P04Checksum.Correct(image),

            PcmType.P08 => SimpleChecksums.CorrectP08(image),
            PcmType.P10 => SimpleChecksums.CorrectP10(image),
            PcmType.P11 => SimpleChecksums.CorrectP11(image),
            PcmType.E54 => SimpleChecksums.CorrectE54(image),
            PcmType.BlackBox => SimpleChecksums.CorrectBlackBox(image),
            PcmType.E38 => E38Checksum.Correct(image),
            PcmType.P12 or PcmType.P12b => P12Checksum.Correct(image),
            _ => null,
        };

        int corrected = result?.FixedCount ?? 0;
        string? failure = result?.Failure;

        ChecksumReport check = Validate(image);
        string action = result == null
            ? $"No automatic correction exists here for {type}. "
            : failure != null
                ? $"Could not correct: {failure} "
                : corrected == 0 ? "No change needed. " : $"{corrected} checksum(s) corrected. ";
        return check with { Corrected = corrected > 0, Summary = action + check.Summary };
    }

    private sealed class CaptureLogger : ILogger
    {
        private readonly StringBuilder text = new();

        public string Text => this.text.ToString();

        public void AddUserMessage(string message) => this.text.AppendLine(message);

        public void AddDebugMessage(string message)
        {
        }

        public void StatusUpdateActivity(string activity)
        {
        }

        public void StatusUpdateTimeRemaining(string remaining)
        {
        }

        public void StatusUpdatePercentDone(string percent)
        {
        }

        public void StatusUpdateRetryCount(string retries)
        {
        }

        public void StatusUpdateProgressBar(double completed, bool visible)
        {
        }

        public void StatusUpdateKbps(string kbps)
        {
        }

        public void StatusUpdateTransferRate(double? kbps)
        {
        }

        public void StatusUpdateReset()
        {
        }

        public void StatusUpdateReset(string unused)
        {
        }
    }
}
