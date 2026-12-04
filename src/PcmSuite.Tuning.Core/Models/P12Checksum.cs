using System;
using System.Collections.Generic;
using System.Linq;

namespace PcmSuite.Tuning.Core.Models
{
    /// <summary>
    /// Corrects the eight checksums of a P12 (1 MiB) or P12b (2 MiB) image in place. Mirrors PCM Hammer's FileValidator.ValidateRangeP12,
    /// so a corrected file is one that validator accepts. The P12b shares the P12's records; only its flash is bigger.
    /// <list type="bullet">
    /// <item>Each checksum has a record: a 32-bit pointer to where its sum is kept (plus a fixed offset: 0x900 for the boot block, 0 for the
    /// rest), and a table of two blocks, each a 32-bit start and end.</item>
    /// <item>The sum is the two's complement of the 16-bit sum of the words of both blocks, ends included. The blocks leave out the sum.</item>
    /// </list>
    /// The caller has already identified the image as a P12 or P12b (PCM Hammer's FileValidator does that).
    /// </summary>
    public static class P12Checksum
    {
        /// <summary>The records PCM Hammer checks, in its order: where the sum's pointer is, the offset added to it, where the block table is.</summary>
        private static readonly (int Pointer, int Offset, int Blocks, string Name)[] Records =
        {
            (0x922, 0x900, 0x94A, "Boot Block"),
            (0x8022, 0, 0x804A, "Operating System"),
            (0x80C4, 0, 0x80E4, "Engine Calibration"),
            (0x80F7, 0, 0x8117, "Engine Diagnostics"),
            (0x812A, 0, 0x814A, "Transmission Calibration"),
            (0x815D, 0, 0x817D, "Transmission Diagnostics"),
            (0x805E, 0, 0x807E, "Speedometer"),
            (0x8091, 0, 0x80B1, "System"),
        };

        private const int BlocksPerRecord = 2;

        /// <summary>One checksum: where its sum is kept, and the blocks (inclusive) it covers.</summary>
        public sealed record Checksum(string Name, int SumAddress, IReadOnlyList<(int Start, int End)> Blocks);

        /// <summary>
        /// Corrects every checksum in place and returns one status line per checksum. A checksum that is already right is not touched, so an
        /// unedited file comes out byte-identical. When the records cannot be read, nothing is changed and the one line says "not corrected".
        /// </summary>
        public static CorrectionResult Correct(byte[] image)
        {
            if (!TryReadChecksums(image, out List<Checksum> checksums, out string problem))
            {
                return CorrectionResult.Of(new CorrectionLine(
                    $"Checksum records: not corrected, {problem}.",
                    CorrectionOutcome.Failed));
            }

            byte[] before = (byte[])image.Clone();

            // One checksum's sum may lie inside another's blocks (not so in the P12 and P12b images seen so far): then the inner one must be
            // right before the outer one is summed. Passes until nothing changes settle any such order; eight records need at most eight.
            for (int pass = 0; pass < checksums.Count; pass++)
            {
                bool changed = false;
                foreach (Checksum checksum in checksums)
                {
                    ushort needed = Needed(image, checksum);
                    if (ReadUInt16BE(image, checksum.SumAddress) != needed)
                    {
                        WriteUInt16BE(image, checksum.SumAddress, needed);
                        changed = true;
                    }
                }

                if (!changed)
                {
                    break;
                }
            }

            Checksum? wrong = checksums.FirstOrDefault(c => ReadUInt16BE(image, c.SumAddress) != Needed(image, c));
            if (wrong != null)
            {
                Array.Copy(before, image, image.Length);
                return CorrectionResult.Of(new CorrectionLine(
                    $"Checksum records: not corrected, the {wrong.Name} sum cannot be made right with the others.",
                    CorrectionOutcome.Failed));
            }

            return new CorrectionResult(checksums.Select(c =>
            {
                ushort old = ReadUInt16BE(before, c.SumAddress);
                ushort now = ReadUInt16BE(image, c.SumAddress);
                bool changed = old != now;
                string text = changed
                    ? $"{c.Name} @ 0x{c.SumAddress:X6}: fixed 0x{old:X4} → 0x{now:X4}"
                    : $"{c.Name} @ 0x{c.SumAddress:X6}: OK (unchanged)";
                return new CorrectionLine(text, changed ? CorrectionOutcome.Fixed : CorrectionOutcome.Unchanged);
            }).ToList());
        }

        /// <summary>
        /// The eight checksums from their records, checked before they are trusted: everything inside the image, words on even addresses, and
        /// no sum inside its own blocks (it could not then be solved for).
        /// </summary>
        public static bool TryReadChecksums(byte[] image, out List<Checksum> checksums, out string problem)
        {
            checksums = new List<Checksum>();
            problem = "";
            if (image.Length != 1024 * 1024 && image.Length != 2048 * 1024)
            {
                problem = $"a P12 image is 1 or 2 MiB and this is {image.Length} bytes";
                return false;
            }

            foreach ((int pointer, int offset, int blockTable, string name) in Records)
            {
                long sumAddress = (long)ReadUInt32BE(image, pointer) + offset;
                if (sumAddress + 1 >= image.Length || (sumAddress & 1) != 0)
                {
                    problem = $"the {name} sum is outside the image or on an odd address";
                    return false;
                }

                List<(int Start, int End)> blocks = new();
                for (int b = 0; b < BlocksPerRecord; b++)
                {
                    long start = ReadUInt32BE(image, blockTable + b * 8);
                    long end = ReadUInt32BE(image, blockTable + b * 8 + 4);
                    if (end >= image.Length || start > end || (start & 1) != 0 || (end & 1) == 0)
                    {
                        problem = $"the {name} blocks are outside the image or not word-aligned";
                        return false;
                    }

                    if (sumAddress >= start && sumAddress <= end)
                    {
                        problem = $"the {name} sum lies inside its own blocks";
                        return false;
                    }

                    blocks.Add(((int)start, (int)end));
                }

                checksums.Add(new Checksum(name, (int)sumAddress, blocks));
            }

            return true;
        }

        /// <summary>The sum a checksum needs: the two's complement of the 16-bit sum of the words of its blocks.</summary>
        public static ushort Needed(byte[] image, Checksum checksum)
        {
            ushort total = 0;
            foreach ((int start, int end) in checksum.Blocks)
            {
                for (int at = start; at <= end; at += 2)
                {
                    unchecked { total += ReadUInt16BE(image, at); }
                }
            }

            return unchecked((ushort)(0 - total));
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
