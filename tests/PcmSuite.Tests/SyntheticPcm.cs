using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tests;

/// <summary>
/// Made-up P01 and P59 images that PCM Hammer's validator accepts, so tests of code that works on whole BINs need no real calibration data.
/// Files of one "operating system" share their code (everything outside the factory area 0x4000-0x1FFFF) and differ in their calibration,
/// as factory files of one OS do.
/// </summary>
internal static class SyntheticPcm
{
    public const int P01Size = 512 * 1024;
    public const int P59Size = 1024 * 1024;

    /// <summary>An unmodified file of the OS: its code is fixed by <paramref name="osId"/>, its calibration by <paramref name="calibrationSeed"/>.</summary>
    public static byte[] Stock(int size, uint osId, int calibrationSeed)
    {
        byte[] image = new byte[size];
        new Random((int)osId).NextBytes(image);                       // the operating system code: the same in every file of this OS

        byte[] calibration = new byte[0x20000 - 0x4000];
        new Random(calibrationSeed).NextBytes(calibration);           // the factory area: what differs from vehicle to vehicle
        Array.Copy(calibration, 0, image, 0x4000, calibration.Length);

        // What PCM Hammer looks for to take it for a P01 (512 KiB) or a P59 (1 MiB).
        image[0x1FFFE] = 0x4A; image[0x1FFFF] = 0xFC;
        int last = size == P01Size ? 0x7FFFE : 0xFFFFE;
        image[last] = 0x4A; image[last + 1] = 0xFC;

        Write32(image, 0x504, osId);

        // Segment 0 is the whole image (its checksum is at 0x500); the others are calibration inside the factory area.
        (uint Start, uint End)[] segments =
        {
            (0, (uint)size - 1), (0x8000, 0xFFFF), (0x10000, 0x13FFF), (0x14000, 0x17FFF),
            (0x18000, 0x19FFF), (0x1A000, 0x1BFFF), (0x1C000, 0x1DFFF), (0x1E000, 0x1FFDF),
        };
        for (int s = 0; s < segments.Length; s++)
        {
            Write32(image, 0x50C + s * 8, segments[s].Start);
            Write32(image, 0x50C + s * 8 + 4, segments[s].End);
        }

        ChecksumCalculator.CorrectSegmentTable(image);
        return image;
    }

    private static void Write32(byte[] image, int at, uint value)
    {
        image[at] = (byte)(value >> 24);
        image[at + 1] = (byte)(value >> 16);
        image[at + 2] = (byte)(value >> 8);
        image[at + 3] = (byte)value;
    }
}
