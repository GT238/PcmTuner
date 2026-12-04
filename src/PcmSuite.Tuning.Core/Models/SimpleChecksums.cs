using System;
using System.Collections.Generic;
using System.Linq;

namespace PcmSuite.Tuning.Core.Models
{
    /// <summary>
    /// Corrects the checksums of P10, P08, P11, E54, BlackBox and P05c images in place. Each is one or more 16-bit sums over fixed ranges
    /// or ranges from a segment table, and each mirrors what PCM Hammer's FileValidator checks for that type (ValidateRangeWordSum,
    /// ValidateRangeByteSum and the segment-table loop in ValidateChecksums), including the areas each type skips, so a corrected file is one
    /// that validator accepts. The caller has already identified the type (PCM Hammer's FileValidator does that).
    /// <para>
    /// A sum that is already right is not touched, so an unedited file comes out byte-identical. If one sum lies inside another's range, repeated
    /// passes settle the order. If a sum cannot be worked out (a range outside the image) or is still wrong afterwards, the file is put back
    /// as it was and the one line says "not corrected".
    /// </para>
    /// </summary>
    public static class SimpleChecksums
    {
        /// <summary>The areas a type's word sum jumps over, as PCM Hammer's ValidateRangeWordSum does for that type.</summary>
        private enum Skip
        {
            None,
            FactoryArea,    // P01, P59, P05c: 0x4000 jumps to 0x20000
            P10,            // 0x4000 jumps to 0x20000; reaching 0x7FFFA ends the range there
            P11,            // 0x4000 jumps to 0x8002; 0x18000 jumps to 0x20000
        }

        /// <summary>One stored checksum and how to work out the value it needs (null when it cannot be worked out).</summary>
        private sealed record Sum(string Name, int Storage, Func<byte[], ushort?> Needed);

        /// <summary>P10 (512 KiB): five segments from the table at 0x546; the whole-image entry keeps its sum at 0x52A.</summary>
        public static CorrectionResult CorrectP10(byte[] image) =>
            Correct(image, SegmentTable(image, 0x546, new[] { "Operating System", "Engine Calibration", "Transmission Calibration", "System", "Speedometer" },
                wholeImageSum: 0x52A, Skip.P10));

        /// <summary>BlackBox (512 KiB): seven segments from the table at 0x2000C, each with its sum in its first word.</summary>
        public static CorrectionResult CorrectBlackBox(byte[] image) =>
            Correct(image, SegmentTable(image, 0x2000C,
                new[] { "Operating System", "Engine Calibration", "Fuel System", "System", "Speedometer", "VIN", "Transmission Calibration" },
                wholeImageSum: null, Skip.None));

        /// <summary>P11 (512 KiB): one word sum over the file, kept at 0x8000.</summary>
        public static CorrectionResult CorrectP11(byte[] image) =>
            Correct(image, new[] { Word("Whole File", 0, 0x7FFFB, 0x8000, Skip.P11) });

        /// <summary>
        /// P08 (512 KiB): one byte sum over the file, kept at 0x8004. Unlike the word sums it is stored as the sum itself, not its two's
        /// complement; the area 0x4000-0x800F, where it is kept, is left out.
        /// </summary>
        public static CorrectionResult CorrectP08(byte[] image) =>
            Correct(image, new[] { new Sum("Whole File", 0x8004, img => ByteSumP08(img, 0, 0x7FFFB)) });

        /// <summary>E54 (512 KiB): six word sums over fixed ranges, each kept in the word before its range.</summary>
        public static CorrectionResult CorrectE54(byte[] image) =>
            Correct(image, new[]
            {
                Word("Operating System", 0x20002, 0x6FFFF, 0x20000, Skip.None),
                Word("Engine Calibration", 0x8002, 0x19FFF, 0x8000, Skip.None),
                Word("Engine Diagnostics", 0x1A002, 0x1C7FF, 0x1A000, Skip.None),
                Word("Fuel", 0x1C002, 0x1DFFF, 0x1C000, Skip.None),
                Word("System", 0x1E002, 0x1EFFF, 0x1E000, Skip.None),
                Word("Speedometer", 0x1F002, 0x1FFEF, 0x1F000, Skip.None),
            });

        /// <summary>
        /// P05c (1 MiB, marked by 00 01 23 80 at 0x20882): a word sum over the file kept at 0x20880 (leaving out 0x4000-0x1FFFF), and one over
        /// the engine calibration, 0x8002-0x1FFFF, kept at 0x8000.
        /// </summary>
        public static CorrectionResult CorrectP05c(byte[] image) =>
            Correct(image, new[]
            {
                Word("Operating System", 0, 0xFFFFF, 0x20880, Skip.FactoryArea),
                Word("Engine Calibration", 0x8002, 0x1FFFF, 0x8000, Skip.FactoryArea),
            });

        /// <summary>True for a P05-family image laid out as a P05c (PCM Hammer's test: 00 01 23 80 at 0x20882).</summary>
        public static bool IsP05cLayout(byte[] image) =>
            image.Length > 0x20885 && image[0x20882] == 0x00 && image[0x20883] == 0x01 && image[0x20884] == 0x23 && image[0x20885] == 0x80;

        private static CorrectionResult Correct(byte[] image, IReadOnlyList<Sum>? sums)
        {
            if (sums == null)
            {
                return CorrectionResult.Of(new CorrectionLine(
                    "Checksum table: not corrected, it points outside the image.",
                    CorrectionOutcome.Failed));
            }

            if (sums.Any(s => s.Storage < 0 || s.Storage + 1 >= image.Length))
            {
                return CorrectionResult.Of(new CorrectionLine(
                    "Checksum table: not corrected, a checksum is stored outside the image.",
                    CorrectionOutcome.Failed));
            }

            byte[] before = (byte[])image.Clone();

            for (int pass = 0; pass <= sums.Count; pass++)
            {
                bool changed = false;
                foreach (Sum sum in sums)
                {
                    ushort? needed = sum.Needed(image);
                    if (needed == null)
                    {
                        Array.Copy(before, image, image.Length);
                        return CorrectionResult.Of(new CorrectionLine(
                            $"{sum.Name}: not corrected, its range runs outside the image.",
                            CorrectionOutcome.Failed));
                    }

                    if (ReadUInt16BE(image, sum.Storage) != needed)
                    {
                        WriteUInt16BE(image, sum.Storage, needed.Value);
                        changed = true;
                    }
                }

                if (!changed)
                {
                    break;
                }
            }

            Sum? wrong = sums.FirstOrDefault(s => ReadUInt16BE(image, s.Storage) != s.Needed(image));
            if (wrong != null)
            {
                Array.Copy(before, image, image.Length);
                return CorrectionResult.Of(new CorrectionLine(
                    $"{wrong.Name}: not corrected, its sum cannot be made right with the others.",
                    CorrectionOutcome.Failed));
            }

            return new CorrectionResult(sums.Select(s =>
            {
                ushort old = ReadUInt16BE(before, s.Storage);
                ushort now = ReadUInt16BE(image, s.Storage);
                bool changed = old != now;
                string text = changed
                    ? $"{s.Name} @ 0x{s.Storage:X5}: fixed 0x{old:X4} → 0x{now:X4}"
                    : $"{s.Name} @ 0x{s.Storage:X5}: OK (unchanged)";
                return new CorrectionLine(text, changed ? CorrectionOutcome.Fixed : CorrectionOutcome.Unchanged);
            }).ToList());
        }

        /// <summary>
        /// The segments of a table of start and end pairs, as PCM Hammer's segment-table loop reads them: a segment's sum is its first word
        /// and its data starts after it, except a segment that starts at 0 (the whole image), whose sum is kept at <paramref name="wholeImageSum"/>.
        /// Null if the table points outside the image.
        /// </summary>
        private static IReadOnlyList<Sum>? SegmentTable(byte[] image, int table, string[] names, int? wholeImageSum, Skip skip)
        {
            List<Sum> sums = new();
            for (int i = 0; i < names.Length; i++)
            {
                if (table + 8 * i + 8 > image.Length)
                {
                    return null;
                }

                uint start = ReadUInt32BE(image, table + 8 * i);
                uint end = ReadUInt32BE(image, table + 8 * i + 4);
                uint storage = start == 0 && wholeImageSum.HasValue ? (uint)wholeImageSum.Value : start;
                if (start != 0)
                {
                    start += 2;
                }

                if (start >= image.Length || end >= image.Length || storage >= image.Length)
                {
                    return null;
                }

                sums.Add(Word(names[i], (int)start, (int)end, (int)storage, skip));
            }

            return sums;
        }

        private static Sum Word(string name, int start, int end, int storage, Skip skip) =>
            new(name, storage, image => WordSum(image, start, end, storage, skip));

        /// <summary>
        /// The two's complement of the 16-bit sum of the words from <paramref name="start"/> to <paramref name="end"/>, leaving out the stored
        /// sum and the type's skipped areas. Step for step PCM Hammer's ValidateRangeWordSum loop, so odd layouts come out the same.
        /// Null if a word read would fall outside the image (where PCM Hammer would fail, and the file is invalid either way).
        /// </summary>
        private static ushort? WordSum(byte[] image, int start, int end, int storage, Skip skip)
        {
            ushort sum = 0;
            for (int address = start; address <= end; address += 2)
            {
                if (address == storage)
                {
                    address += 2;
                }

                switch (skip)
                {
                    case Skip.FactoryArea when address == 0x4000:
                        address = 0x20000;
                        break;
                    case Skip.P10 when address == 0x4000:
                        address = 0x20000;
                        break;
                    case Skip.P10 when address == 0x7FFFA:
                        end = 0x7FFFA;    // short circuit to the end
                        break;
                    case Skip.P11 when address == 0x4000:
                        address = 0x8002;
                        break;
                    case Skip.P11 when address == 0x18000:
                        address = 0x20000;
                        break;
                }

                if (address + 1 >= image.Length)
                {
                    return null;
                }

                unchecked { sum += (ushort)((image[address] << 8) | image[address + 1]); }
            }

            return unchecked((ushort)(0 - sum));
        }

        /// <summary>The P08's 16-bit sum of the bytes from start to end, jumping from 0x4000 to 0x8010: PCM Hammer's ValidateRangeByteSum.</summary>
        private static ushort? ByteSumP08(byte[] image, int start, int end)
        {
            ushort sum = 0;
            for (int address = start; address <= end; address++)
            {
                if (address == 0x4000)
                {
                    address = 0x8010;
                }

                if (address >= image.Length)
                {
                    return null;
                }

                unchecked { sum += image[address]; }
            }

            return sum;
        }

        private static ushort ReadUInt16BE(byte[] image, int at) => (ushort)((image[at] << 8) | image[at + 1]);

        private static uint ReadUInt32BE(byte[] image, int at) =>
            (uint)((image[at] << 24) | (image[at + 1] << 16) | (image[at + 2] << 8) | image[at + 3]);

        private static void WriteUInt16BE(byte[] image, int at, ushort value)
        {
            image[at] = (byte)(value >> 8);
            image[at + 1] = (byte)value;
        }
    }
}
