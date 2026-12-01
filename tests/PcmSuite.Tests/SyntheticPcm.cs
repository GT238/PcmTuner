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

    /// <summary>One P12 checksum record: where its sum is kept, and the two blocks it covers.</summary>
    public sealed record P12Record(int SumAddress, int Start1, int End1, int Start2, int End2);

    /// <summary>
    /// The checksum records of real images, in PCM Hammer's order: boot block, operating system, engine calibration and diagnostics,
    /// transmission calibration and diagnostics, speedometer, system. P12 (OS 12606400) and P12b (OS 12613422).
    /// </summary>
    public static readonly P12Record[] P12Layout =
    {
        new(0x000900, 0x000000, 0x0008FF, 0x000902, 0x003FFF), new(0x008000, 0x008002, 0x01FFFF, 0x040000, 0x0FFFFF),
        new(0x020A30, 0x020A32, 0x02FFFF, 0x030000, 0x03265F), new(0x032660, 0x032662, 0x034FFF, 0x035000, 0x03758F),
        new(0x037590, 0x037592, 0x03A2FF, 0x03A300, 0x03F4BF), new(0x03F4C0, 0x03F4C2, 0x03F7FF, 0x03F800, 0x03FFFB),
        new(0x020000, 0x020002, 0x02005F, 0x020060, 0x0200FF), new(0x020100, 0x020102, 0x0203FF, 0x020400, 0x020A2F),
    };

    /// <inheritdoc cref="P12Layout"/>
    public static readonly P12Record[] P12bLayout =
    {
        new(0x000900, 0x000000, 0x0008FF, 0x000902, 0x003FFF), new(0x008000, 0x008002, 0x03FFFF, 0x080000, 0x1FFFFF),
        new(0x05E8D0, 0x05E8D2, 0x067FFF, 0x068000, 0x07193F), new(0x071940, 0x071942, 0x074FFF, 0x075000, 0x076FFF),
        new(0x077000, 0x077002, 0x07BFFF, 0x07C000, 0x07F54F), new(0x07F550, 0x07F552, 0x07FAFF, 0x07FB00, 0x07FFFB),
        new(0x05DAE0, 0x05DAE2, 0x05DB4F, 0x05DB50, 0x05DB8F), new(0x05DB90, 0x05DB92, 0x05E3FF, 0x05E400, 0x05E8CF),
    };

    /// <summary>A made-up P12 (1 MiB) or P12b (2 MiB, chosen by the layout) image that PCM Hammer's validator accepts.</summary>
    public static byte[] StockP12(P12Record[] layout, int seed = 1)
    {
        int size = layout[1].End2 + 1 == 0x100000 ? 1024 * 1024 : 2048 * 1024;
        byte[] image = new byte[size];
        new Random(seed).NextBytes(image);

        // Not to be taken for a P59, P05 or P11, and marked the way PCM Hammer recognises a P12 (AA 55 at 0xFFFF8) or P12b (at 0x17FFF8).
        image[0x1FFFE] = 0; image[0x1FFFF] = 0; image[0xFFFFE] = 0; image[0xFFFFF] = 0;
        int marker = size == 1024 * 1024 ? 0xFFFF8 : 0x17FFF8;
        image[marker] = 0xAA; image[marker + 1] = 0x55;

        // The records, where PCM Hammer reads them: the boot block's sum pointer has 0x900 added to it.
        int[] pointers = { 0x922, 0x8022, 0x80C4, 0x80F7, 0x812A, 0x815D, 0x805E, 0x8091 };
        int[] tables = { 0x94A, 0x804A, 0x80E4, 0x8117, 0x814A, 0x817D, 0x807E, 0x80B1 };
        for (int r = 0; r < layout.Length; r++)
        {
            Write32(image, pointers[r], (uint)(layout[r].SumAddress - (r == 0 ? 0x900 : 0)));
            Write32(image, tables[r], (uint)layout[r].Start1);
            Write32(image, tables[r] + 4, (uint)layout[r].End1);
            Write32(image, tables[r] + 8, (uint)layout[r].Start2);
            Write32(image, tables[r] + 12, (uint)layout[r].End2);
        }

        P12Checksum.Correct(image);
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
