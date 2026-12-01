using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tests;

/// <summary>
/// Made-up P01 and P59 images that PCM Hammer's validator accepts, so tests of code that works on whole BINs need no real calibration data.
/// Files of one "operating system" share their code (everything outside the factory area 0x4000-0x1FFFF) and differ in their calibration,
/// as factory files of one OS do.
/// </summary>
public static class SyntheticPcm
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

    /// <summary>The layouts of P04 image PCM Hammer's validator tells apart.</summary>
    public enum P04Layout
    {
        /// <summary>256 KiB, a P04 early: no parameter block, ends OS id then A5 5A.</summary>
        Early256,

        /// <summary>512 KiB, 1997: no parameter block, so 0x4000-0x7FFF is ordinary data inside the sum.</summary>
        NoParamBlock512,

        /// <summary>512 KiB, 1998 and later: a parameter block at 0x4000 (the other half, 0x6000-0x7FFF, erased), left out of the sum.</summary>
        ParamBlock512,

        /// <summary>512 KiB 1998 image that ends A5 5A FF FF, with its OS id at 0x7FFF8.</summary>
        OsIdAt7FFF8,
    }

    /// <summary>Where the made-up P04 images keep their checksum.</summary>
    public const uint P04SumAddress = 0x2000;

    /// <summary>A made-up P04 image of the given layout that PCM Hammer's validator accepts.</summary>
    public static byte[] StockP04(P04Layout layout, uint osId = 9999001, int seed = 1)
    {
        int size = layout == P04Layout.Early256 ? 256 * 1024 : 512 * 1024;
        byte[] image = new byte[size];
        new Random(seed).NextBytes(image);

        // Not to be taken for an E54, BlackBox or P01 (those look for 4A FC at 0x1FFFE).
        image[0x1FFFE] = 0; image[0x1FFFF] = 0;

        // The code that reads the checksum, which PCM Hammer searches for to find where the checksum is.
        byte[] code = { 0x3C, 0x00, 0x00, 0xFF, 0xFF, 0xC0, 0x82, 0x94, 0x80, 0x20, 0x39, 0, 0, 0, 0, 0x2C, 0x00, 0xE0, 0x8E, 0xE0 };
        Array.Copy(code, 0, image, 0x1000, code.Length);
        Write32(image, 0x1000 + 11, P04SumAddress);

        if (layout is P04Layout.ParamBlock512 or P04Layout.OsIdAt7FFF8)
        {
            Array.Fill(image, (byte)0xFF, 0x6000, 0x2000);    // the unused half
            image[0x43F6] = 0xA5; image[0x43F7] = 0xA0;         // what PCM Hammer takes for a parameter block at 0x4000
        }

        if (layout == P04Layout.OsIdAt7FFF8)
        {
            Write32(image, 0x7FFF8, osId);
            image[0x7FFFC] = 0xA5; image[0x7FFFD] = 0x5A; image[0x7FFFE] = 0xFF; image[0x7FFFF] = 0xFF;
        }
        else
        {
            Write32(image, size - 6, osId);
            image[size - 2] = 0xA5; image[size - 1] = 0x5A;
        }

        P04Checksum.Correct(image);
        return image;
    }

    /// <summary>The E38 segments of a real image (OS 12607218): operating system, then five calibration segments side by side.</summary>
    public static readonly (int Start, int End)[] E38Segments =
    {
        (0x010000, 0x1BFFFF), (0x1C0000, 0x1C106F), (0x1C1070, 0x1C371F),
        (0x1C3720, 0x1C3A1F), (0x1C3A20, 0x1CCE4F), (0x1CCE50, 0x1FFFFF),
    };

    /// <summary>A made-up E38 image that PCM Hammer's validator accepts, sums and CVNs included, with the given segment table.</summary>
    public static byte[] StockE38((int Start, int End)[]? segments = null, int seed = 1)
    {
        segments ??= E38Segments;
        byte[] image = new byte[E38Checksum.ImageSize];
        new Random(seed).NextBytes(image);

        // The segment table at 0x10000: where each segment's start and end are kept.
        int[] startAt = { 0x24, 0x48, 0x6B, 0x8E, 0xB1, 0xD4 };
        for (int s = 0; s < segments.Length; s++)
        {
            Write32(image, 0x10000 + startAt[s], (uint)segments[s].Start);
            Write32(image, 0x10000 + startAt[s] + 4, (uint)segments[s].End);
        }

        E38Checksum.Correct(image);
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
