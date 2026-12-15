using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PcmSuite.Tuning.Core.Models;

/// <summary>
/// One calibration segment lifted out of a BIN: the bytes exactly as they sit in the image (its checksum word included),
/// where they came from, and the sidecar that records the facts needed to put them back.
/// </summary>
public sealed record SegmentFragment(
    SegmentInfo Segment,
    long SourceOffset,
    byte[] Bytes,
    string FileName,
    string SidecarFileName,
    string SidecarJson);

/// <summary>The sidecar of a saved segment, read back before the fragment is put into a BIN.</summary>
public sealed record FragmentSidecar(
    int FormatVersion,
    string SourceFile,
    string? SourceOs,
    int SegmentIndex,
    string SegmentName,
    long SourceOffset,
    long Length,
    string StartAddress,
    string EndAddress);

/// <summary>
/// Saves a P01/P59 calibration segment as its own file, with a JSON sidecar, and reads one back.
/// A fragment is not a flashable BIN: it is one segment, and the sidecar says which one.
/// </summary>
public static class SegmentFiles
{
    public const string FragmentSuffix = ".segment.bin";
    public const string SidecarSuffix = ".segment.json";
    public const string Format = "PcmTuner segment fragment";

    /// <summary>The name earlier builds wrote; still accepted when reading.</summary>
    private const string OldFormat = "PcmSuite segment fragment";
    public const int FormatVersion = 1;

    private const int MaxStemLength = 48;
    private const int MaxSlugLength = 40;

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// True for the table's whole-image entry (segment 0). Exporting it would just copy the BIN under a
    /// segment name, so it is not offered; Save As already writes the whole file.
    /// </summary>
    public static bool IsWholeImage(SegmentInfo segment, long imageLength) =>
        segment.Index == 0 ||
        (segment.StartAddress == 0 && segment.EndAddress + 3 >= imageLength);

    /// <summary>
    /// The first byte a fragment contains. Segments 1-7 keep their checksum word in their first two bytes,
    /// so the fragment starts there; the whole-image entry is never exported.
    /// </summary>
    public static long SourceOffset(SegmentInfo segment) => segment.Index == 0 ? 0 : segment.ChecksumAddress;

    /// <summary>True when this segment can be saved as a fragment of <paramref name="image"/>.</summary>
    public static bool CanExport(SegmentInfo segment, byte[] image)
    {
        if (IsWholeImage(segment, image.Length))
        {
            return false;
        }

        long offset = SourceOffset(segment);
        long end = segment.EndAddress;
        return offset >= 0 && end >= offset && end < image.Length;
    }

    /// <summary>Lift one segment out of the image. Throws when it is the whole-image entry or lies outside the image.</summary>
    public static SegmentFragment Build(byte[] image, SegmentInfo segment, string sourceName, string? osId, SegmentCvn? cvn)
    {
        if (!CanExport(segment, image))
        {
            throw new ArgumentException("The whole-image entry, or a segment outside the image, cannot be saved as a fragment.", nameof(segment));
        }

        long offset = SourceOffset(segment);
        int length = checked((int)(segment.EndAddress - offset + 1));
        byte[] bytes = image.AsSpan((int)offset, length).ToArray();

        string fileName = $"{FileStem(sourceName)}.seg{segment.Index}-{Slug(segment.Name)}{FragmentSuffix}";
        string sidecarName = Path.ChangeExtension(fileName, ".json");
        string sidecar = SidecarJson(sourceName, osId, segment, image, offset, bytes.Length, cvn);

        return new SegmentFragment(segment, offset, bytes, fileName, sidecarName, sidecar);
    }

    /// <summary>
    /// Read a saved fragment's sidecar and check it against the open BIN's own segment table. Returns false with a
    /// reason a person can act on; a fragment without a sidecar is never guessed at.
    /// </summary>
    public static bool TryReadSidecar(string fragmentPath, byte[] fragment, byte[] target, out FragmentSidecar? sidecar, out string problem)
    {
        sidecar = null;

        string jsonPath = Path.ChangeExtension(fragmentPath, ".json");
        if (!File.Exists(jsonPath))
        {
            problem = $"its sidecar ({Path.GetFileName(jsonPath)}) is missing. Save the segment again with this version of the Tuner.";
            return false;
        }

        SidecarDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<SidecarDto>(File.ReadAllText(jsonPath), ReadOptions);
        }
        catch (Exception ex)
        {
            problem = $"its sidecar could not be read: {ex.Message}";
            return false;
        }

        if (dto == null || (dto.Format != Format && dto.Format != OldFormat) || dto.FormatVersion != FormatVersion)
        {
            problem = "its sidecar is not a segment sidecar this version of the Tuner understands.";
            return false;
        }

        if (dto.Length != fragment.Length)
        {
            problem = $"the file is {fragment.Length:N0} bytes but its sidecar says {dto.Length:N0}. The file and sidecar do not belong together.";
            return false;
        }

        if (dto.SegmentIndex == 0)
        {
            problem = "its sidecar describes the whole-image entry, not a calibration segment.";
            return false;
        }

        if (dto.SourceOffset < 0 || dto.Length <= 0 || dto.SourceOffset + dto.Length > target.Length)
        {
            problem = "the segment does not fit inside the open BIN (it came from a different size of file).";
            return false;
        }

        IReadOnlyList<SegmentInfo> segments = ChecksumCalculator.ReadSegments(target, requireP01Signature: false);
        SegmentInfo? segment = segments.FirstOrDefault(s => s.Index == dto.SegmentIndex);
        if (segment == null)
        {
            problem = $"the open BIN has no segment {dto.SegmentIndex}. Its layout is not the one this fragment came from.";
            return false;
        }

        long expectedEnd = dto.SourceOffset + dto.Length - 1;
        if (segment.ChecksumAddress != dto.SourceOffset || segment.EndAddress != expectedEnd)
        {
            problem = $"the fragment covers 0x{dto.SourceOffset:X}-0x{expectedEnd:X}, but the open BIN's {segment.Name} covers " +
                      $"0x{segment.ChecksumAddress:X}-0x{segment.EndAddress:X}. Put it into a BIN of the same operating system.";
            return false;
        }

        sidecar = new FragmentSidecar(
            dto.FormatVersion,
            dto.SourceFile ?? string.Empty,
            dto.SourceOs,
            dto.SegmentIndex,
            dto.SegmentName ?? segment.Name,
            dto.SourceOffset,
            dto.Length,
            dto.StartAddress ?? $"0x{dto.SourceOffset:X}",
            dto.EndAddress ?? $"0x{expectedEnd:X}");
        problem = string.Empty;
        return true;
    }

    /// <summary>Put a fragment's bytes into an image at its own offset. The caller keeps the undo copy.</summary>
    public static void Place(byte[] image, FragmentSidecar sidecar, byte[] fragment)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(sidecar);
        ArgumentNullException.ThrowIfNull(fragment);

        if (sidecar.SourceOffset < 0 || sidecar.Length != fragment.Length || sidecar.SourceOffset + fragment.Length > image.Length)
        {
            throw new ArgumentException("The fragment does not fit the image.", nameof(fragment));
        }

        Array.Copy(fragment, 0, image, sidecar.SourceOffset, fragment.Length);
    }

    private static string SidecarJson(string sourceName, string? osId, SegmentInfo segment, byte[] image, long offset, int length, SegmentCvn? cvn)
    {
        ushort stored = 0;
        if (segment.ChecksumAddress + 1 < image.Length)
        {
            stored = (ushort)((image[segment.ChecksumAddress] << 8) | image[segment.ChecksumAddress + 1]);
        }

        string gmRecord = cvn == null
            ? "not checked"
            : cvn.Result switch
            {
                CvnResult.MatchesGm when cvn.RecordByteSwapped => "matches GM (GM's record has the two bytes the other way round)",
                CvnResult.MatchesGm => "matches GM",
                CvnResult.Modified => "modified from GM's release",
                _ => "no GM record for this part number",
            };

        SidecarDto dto = new(
            Format,
            FormatVersion,
            Flashable: false,
            Note: "One calibration segment, not a whole BIN. It cannot be flashed on its own. Put it back into a BIN of the same " +
                  "operating system, then Save As so the checksums are corrected.",
            SourceFile: Path.GetFileName(sourceName),
            SourceOs: osId,
            SegmentIndex: segment.Index,
            SegmentName: segment.Name,
            Description: segment.Description,
            SourceOffset: offset,
            StartAddress: $"0x{offset:X}",
            EndAddress: $"0x{segment.EndAddress:X}",
            Length: length,
            ChecksumAddress: $"0x{segment.ChecksumAddress:X}",
            StoredChecksum: $"0x{stored:X4}",
            PartNumber: cvn?.PartNumber,
            Cvn: cvn?.Cvn,
            GmCvns: cvn is { GmCvns.Count: > 0 } ? cvn.GmCvns : null,
            GmRecord: gmRecord);

        return JsonSerializer.Serialize(dto, WriteOptions);
    }

    /// <summary>A safe file stem: letters and digits from the BIN's name, runs of anything else as one dash.</summary>
    private static string FileStem(string sourceName)
    {
        string name = Path.GetFileNameWithoutExtension(sourceName);
        StringBuilder stem = new();
        foreach (char c in name)
        {
            if (char.IsLetterOrDigit(c))
            {
                stem.Append(char.ToLowerInvariant(c));
            }
            else if (stem.Length > 0 && stem[^1] != '-')
            {
                stem.Append('-');
            }
        }

        string text = stem.ToString().Trim('-');
        if (text.Length == 0)
        {
            text = "bin";
        }

        if (text.Length > MaxStemLength)
        {
            text = text[..MaxStemLength].Trim('-');
        }

        return text;
    }

    /// <summary>The segment name as part of a file name: lower case, words joined by dashes.</summary>
    private static string Slug(string name)
    {
        StringBuilder slug = new();
        foreach (char c in name)
        {
            if (char.IsLetterOrDigit(c))
            {
                slug.Append(char.ToLowerInvariant(c));
            }
            else if (slug.Length > 0 && slug[^1] != '-')
            {
                slug.Append('-');
            }
        }

        string text = slug.ToString().Trim('-');
        if (text.Length == 0)
        {
            text = "segment";
        }

        if (text.Length > MaxSlugLength)
        {
            text = text[..MaxSlugLength].Trim('-');
        }

        return text;
    }

    /// <summary>The sidecar as it is written. The names are camelCase in the file.</summary>
    private sealed record SidecarDto(
        string Format,
        int FormatVersion,
        bool Flashable,
        string Note,
        string SourceFile,
        string? SourceOs,
        int SegmentIndex,
        string SegmentName,
        string Description,
        long SourceOffset,
        string StartAddress,
        string EndAddress,
        long Length,
        string ChecksumAddress,
        string StoredChecksum,
        uint? PartNumber,
        string? Cvn,
        IReadOnlyList<string>? GmCvns,
        string GmRecord);
}
