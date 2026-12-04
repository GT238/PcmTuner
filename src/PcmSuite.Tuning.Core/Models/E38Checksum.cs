using System;
using System.Collections.Generic;
using System.Linq;

namespace PcmSuite.Tuning.Core.Models
{
    /// <summary>
    /// Corrects the six segment checksums and CVNs of an E38 image (2 MiB) in place. Mirrors PCM Hammer's FileValidator.ValidateSumAndCvn,
    /// so a corrected file is one that validator accepts:
    /// <list type="bullet">
    /// <item>A table at 0x10000 gives each segment's start and end (operating system, engine operations, engine diagnostics, fuel system,
    /// system, speedometer).</item>
    /// <item>Each segment stores a 16-bit two's-complement word sum at its start, over start+2 to its end. That range includes the CVN.</item>
    /// <item>Each segment stores its CVN at start+0x1E: GM's CRC-16 (reflected, polynomial 0xA001, starting at 0) over start+2 to start+0x1D
    /// and start+0x20 to its end, byte-swapped. It leaves out the sum and the CVN itself.</item>
    /// </list>
    /// PCM Hammer refuses a file with a bad sum and only warns about a bad CVN. Here a CVN that no longer matches its segment is recomputed,
    /// then the sum, so the stored CVN always describes what the segment holds. A segment whose sum and CVN are both right is not touched.
    /// The caller has already identified the image as an E38 (PCM Hammer's FileValidator does that).
    /// </summary>
    public static class E38Checksum
    {
        public const int ImageSize = 0x200000;

        private const int TableAddress = 0x10000;

        private static readonly (int StartAt, int EndAt, string Name)[] Layout =
        {
            (0x24, 0x28, "Operating System"),
            (0x48, 0x4C, "Engine Operations"),
            (0x6B, 0x6F, "Engine Diagnostics"),
            (0x8E, 0x92, "Fuel System"),
            (0xB1, 0xB5, "System"),
            (0xD4, 0xD8, "Speedometer"),
        };

        /// <summary>One segment from the table at 0x10000: its sum is at Start, its CVN at Start + 0x1E, and it ends at End (inclusive).</summary>
        public readonly record struct Segment(string Name, int Start, int End);

        /// <summary>
        /// Corrects every segment's CVN and sum in place and returns one status line per segment. When the table cannot be read, nothing is
        /// changed and the one line says "not corrected".
        /// </summary>
        public static CorrectionResult Correct(byte[] image)
        {
            if (!TryReadSegments(image, out List<Segment> segments, out string problem))
            {
                return CorrectionResult.Of(new CorrectionLine(
                    $"Segment table: not corrected, {problem}.",
                    CorrectionOutcome.Failed));
            }

            byte[] before = (byte[])image.Clone();
            Dictionary<Segment, CorrectionLine> lines = new();

            // A segment inside another must be finished before the one around it is summed: the smaller first. (In the E38s seen so far the
            // segments sit side by side, so the order makes no difference there.)
            foreach (Segment segment in segments.OrderBy(s => s.End - s.Start))
            {
                ushort oldCvn = ReadUInt16BE(image, segment.Start + 0x1E);
                ushort oldSum = ReadUInt16BE(image, segment.Start);

                ushort cvn = Cvn(image, segment);
                WriteUInt16BE(image, segment.Start + 0x1E, cvn);    // first: the sum covers the CVN
                ushort sum = Sum(image, segment);
                WriteUInt16BE(image, segment.Start, sum);

                List<string> changes = new();
                if (sum != oldSum)
                {
                    changes.Add($"sum 0x{oldSum:X4} → 0x{sum:X4}");
                }

                if (cvn != oldCvn)
                {
                    changes.Add($"CVN 0x{oldCvn:X4} → 0x{cvn:X4}");
                }

                lines[segment] = changes.Count == 0
                    ? new CorrectionLine($"{segment.Name} @ 0x{segment.Start:X6}: OK (unchanged)", CorrectionOutcome.Unchanged)
                    : new CorrectionLine($"{segment.Name} @ 0x{segment.Start:X6}: fixed {string.Join(", ", changes)}", CorrectionOutcome.Fixed);
            }

            // Every segment must now hold: a layout where one segment's sum or CVN falls inside another's in a way the order above cannot
            // satisfy would leave one wrong. Undo rather than save a wrong file.
            Segment? stillWrong = segments.Cast<Segment?>().FirstOrDefault(s =>
                ReadUInt16BE(image, s!.Value.Start + 0x1E) != Cvn(image, s.Value) || ReadUInt16BE(image, s.Value.Start) != Sum(image, s.Value));
            if (stillWrong is Segment wrong)
            {
                Array.Copy(before, image, image.Length);
                return CorrectionResult.Of(new CorrectionLine(
                    $"Segment table: not corrected, the {wrong.Name} segment overlaps another so that both cannot be right.",
                    CorrectionOutcome.Failed));
            }

            return new CorrectionResult(segments.Select(s => lines[s]).ToList());
        }

        /// <summary>The six segments from the table at 0x10000, checked the way PCM Hammer checks them before it trusts them.</summary>
        public static bool TryReadSegments(byte[] image, out List<Segment> segments, out string problem)
        {
            segments = new List<Segment>();
            problem = "";
            if (image.Length != ImageSize)
            {
                problem = $"an E38 image is 2 MiB and this is {image.Length} bytes";
                return false;
            }

            for (int i = 0; i < Layout.Length; i++)
            {
                long start = ReadUInt32BE(image, TableAddress + Layout[i].StartAt);
                long end = ReadUInt32BE(image, TableAddress + Layout[i].EndAt);
                string name = Layout[i].Name;

                problem =
                    start >= image.Length || end >= image.Length ? $"the {name} segment lies outside the image" :
                    (start & 1) != 0 || (end & 1) == 0 ? $"the {name} segment is not word-aligned" :
                    end <= start || end - start < 0x24 ? $"the {name} segment's range is invalid" :
                    "";
                if (problem.Length > 0)
                {
                    return false;
                }

                segments.Add(new Segment(name, (int)start, (int)end));
            }

            return true;
        }

        /// <summary>The sum a segment needs: the two's complement of the 16-bit sum of its words from start+2 to its end.</summary>
        public static ushort Sum(byte[] image, Segment segment)
        {
            ushort total = 0;
            for (int at = segment.Start + 2; at <= segment.End; at += 2)
            {
                unchecked { total += ReadUInt16BE(image, at); }
            }

            return unchecked((ushort)(0 - total));
        }

        /// <summary>The CVN a segment needs: GM's CRC-16 over the segment without its sum and CVN, high and low bytes swapped.</summary>
        public static ushort Cvn(byte[] image, Segment segment)
        {
            ushort crc = Crc16Gm(image, 0, segment.Start + 2, segment.Start + 0x1D);
            crc = Crc16Gm(image, crc, segment.Start + 0x20, segment.End);
            return (ushort)((crc << 8) | (crc >> 8));
        }

        /// <summary>GM's CRC-16: reflected, polynomial 0xA001, over [start, end] inclusive.</summary>
        private static ushort Crc16Gm(byte[] image, ushort crc, int start, int end)
        {
            for (int at = start; at <= end; at++)
            {
                crc ^= image[at];
                for (int bit = 0; bit < 8; bit++)
                {
                    crc = (crc & 1) != 0 ? (ushort)((crc >> 1) ^ 0xA001) : (ushort)(crc >> 1);
                }
            }

            return crc;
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
