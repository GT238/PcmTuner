using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace PcmSuite.Tuning.Core.Models
{
    /// <summary>What GM's records say about one segment, or about a whole BIN.</summary>
    public enum CvnResult
    {
        /// <summary>The segment is byte for byte what GM released under its part number.</summary>
        MatchesGm,

        /// <summary>The segment differs from what GM released under its part number (a tune, a corrupt file, or a "stock" file that is not).</summary>
        Modified,

        /// <summary>GM's records have no CVN for this part number, so nothing can be said.</summary>
        NoRecord,
    }

    /// <summary>
    /// One segment: its GM part number, the CVN worked out from its bytes, and what GM's records say. <paramref name="RecordByteSwapped"/>:
    /// it matched GM's record only with the record's two bytes the other way round (see <see cref="GmCvn.Check"/>).
    /// </summary>
    public sealed record SegmentCvn(string Name, uint PartNumber, string Cvn, CvnResult Result, IReadOnlyList<string> GmCvns, bool RecordByteSwapped = false);

    /// <summary>The CVN check of a whole BIN, segment by segment.</summary>
    public sealed record CvnReport(CvnResult Overall, IReadOnlyList<SegmentCvn> Segments)
    {
        /// <summary>One line for the screen: "Matches GM", "Not stock: Engine Calibration modified", ...</summary>
        public string Summary
        {
            get
            {
                List<string> modified = this.Segments.Where(s => s.Result == CvnResult.Modified).Select(s => s.Name).ToList();
                List<string> noRecord = this.Segments.Where(s => s.Result == CvnResult.NoRecord).Select(s => s.Name).ToList();
                return this.Overall switch
                {
                    CvnResult.Modified => $"Not stock: {string.Join(", ", modified)} differ{(modified.Count == 1 ? "s" : "")} from GM's release",
                    CvnResult.MatchesGm when noRecord.Count == 0 => "Matches GM: every segment is as GM released it",
                    CvnResult.MatchesGm => $"Matches GM where GM's records go (no record for {string.Join(", ", noRecord)})",
                    _ => "No GM record for these part numbers",
                };
            }
        }

        /// <summary>The segment table, as plain text for the details pane.</summary>
        public string Describe()
        {
            StringBuilder text = new();
            text.AppendLine("GM calibration check (CVN): " + this.Summary + ".");
            text.AppendLine();
            foreach (SegmentCvn s in this.Segments)
            {
                string result = s.Result switch
                {
                    CvnResult.MatchesGm when s.RecordByteSwapped => "matches GM (GM's list has the bytes the other way round: " + string.Join(", ", s.GmCvns) + ")",
                    CvnResult.MatchesGm => "matches GM",
                    CvnResult.Modified => "modified (GM: " + string.Join(", ", s.GmCvns) + ")",
                    _ => "no record",
                };
                text.AppendLine($"{s.Name,-26} part {s.PartNumber,-9} CVN {s.Cvn}  {result}");
            }

            text.AppendLine();
            text.Append("A match means the segment is what GM released under that part number. It does not mean the segments were shipped " +
                        "together: a whole segment copied in from another genuine calibration matches too.");
            return text.ToString();
        }
    }

    /// <summary>
    /// GM's CVN for each segment part number (the Calibration Verification Number), read from gm-cvn-reference.csv: columns part_number,
    /// cvn (hex) and source. A part number can have more than one CVN.
    /// </summary>
    public sealed class GmCvnReference
    {
        /// <summary>The file's name; the Tuner ships it in its Data folder.</summary>
        public const string FileName = "gm-cvn-reference.csv";

        private static readonly Lazy<GmCvnReference> Shipped = new(() =>
            Load(Path.Combine(AppContext.BaseDirectory, "Data", FileName)));

        private readonly Dictionary<uint, HashSet<string>> cvns;

        private GmCvnReference(Dictionary<uint, HashSet<string>> cvns) => this.cvns = cvns;

        /// <summary>The list that ships with the Tuner (empty if the file is missing).</summary>
        public static GmCvnReference Default => Shipped.Value;

        /// <summary>How many part numbers it has a CVN for.</summary>
        public int Count => this.cvns.Count;

        /// <summary>Read a reference file; a missing file gives an empty list, and rows that do not parse are skipped.</summary>
        public static GmCvnReference Load(string path)
        {
            Dictionary<uint, HashSet<string>> cvns = new();
            if (!File.Exists(path))
            {
                return new GmCvnReference(cvns);
            }

            using StreamReader reader = new(path, Encoding.UTF8);
            string? header = reader.ReadLine();
            string[] columns = (header ?? "").Split(',').Select(c => c.Trim()).ToArray();
            int partColumn = Array.IndexOf(columns, "part_number");
            int cvnColumn = Array.IndexOf(columns, "cvn");
            int sourceColumn = Array.IndexOf(columns, "source");
            if (partColumn < 0 || cvnColumn < 0)
            {
                return new GmCvnReference(cvns);
            }

            for (string? line = reader.ReadLine(); line != null; line = reader.ReadLine())
            {
                string[] fields = line.Split(',');
                if (fields.Length <= Math.Max(partColumn, cvnColumn) || !uint.TryParse(fields[partColumn].Trim(), out uint partNumber))
                {
                    continue;
                }

                // Rows whose source starts "candidate-" are CVNs seen in files believed to be stock, not confirmed by GM or a car
                // (data/README.md in the Tuning Files archive). They must never make a file look genuine, or a changed one look wrong.
                if (sourceColumn >= 0 && fields.Length > sourceColumn
                    && fields[sourceColumn].Trim().StartsWith("candidate-", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string cvn = Normalise(fields[cvnColumn]);
                if (cvn.Length > 0)
                {
                    if (!cvns.TryGetValue(partNumber, out HashSet<string>? set))
                    {
                        cvns[partNumber] = set = new HashSet<string>();
                    }

                    set.Add(cvn);
                }
            }

            return new GmCvnReference(cvns);
        }

        /// <summary>GM's CVNs for a part number, or an empty list when there is no record.</summary>
        public IReadOnlyList<string> Lookup(uint partNumber) =>
            this.cvns.TryGetValue(partNumber, out HashSet<string>? set) ? set.OrderBy(c => c, StringComparer.Ordinal).ToList() : Array.Empty<string>();

        /// <summary>Upper case, leading zeros dropped, at least four digits: how the list stores CVNs, so "0ABC" and "ABC" agree.</summary>
        public static string Normalise(string cvn)
        {
            string trimmed = cvn.Trim().ToUpperInvariant().TrimStart('0');
            return trimmed.Length == 0 && cvn.Trim().Length > 0 ? "0000" : trimmed.PadLeft(4, '0');
        }
    }

    /// <summary>
    /// Works out each segment's CVN and compares it with GM's records. The CVN is GM's CRC-16 (CRC-16/ARC: polynomial 0x8005 reflected,
    /// 0xA001; initial value 0), written high byte first. For P01 and P59 images it covers the whole segment; E38, E92 and E39 segments
    /// keep a CVN of their own and it covers the segment without its sum and CVN (the blocks PCM Hammer's validator checks it over). The
    /// CVN is always worked out from the segment's bytes, never read from where the segment stores it, so a stale or copied CVN cannot
    /// pass for GM's. The segment layouts and the CVN method follow what Universal Patcher (github.com/joukoy/UniversalPatcher) and PCM
    /// Hammer describe for these PCMs.
    /// </summary>
    public static class GmCvn
    {
        private static readonly string[] CalibrationNames =
        {
            "Engine Calibration", "Engine Diagnostics", "Transmission Calibration", "Transmission Diagnostics", "Fuel System", "System",
            "Speedometer",
        };

        private static readonly ushort[] CrcTable = BuildCrcTable();

        /// <summary>
        /// The CVN check of a BIN against <paramref name="reference"/>, or null when its layout is not one this knows (P01, P59, E38, E92,
        /// E39/E39a).
        /// </summary>
        public static CvnReport? Check(byte[] image, GmCvnReference reference)
        {
            IReadOnlyList<(string Name, uint PartNumber, string Cvn)>? segments =
                ReadP01P59Segments(image) ?? ReadE38Segments(image) ?? ReadE92Segments(image) ?? ReadE39Segments(image);
            if (segments == null)
            {
                return null;
            }

            List<SegmentCvn> results = segments.Select(s =>
            {
                IReadOnlyList<string> gm = reference.Lookup(s.PartNumber);
                if (gm.Count == 0)
                {
                    return new SegmentCvn(s.Name, s.PartNumber, s.Cvn, CvnResult.NoRecord, gm);
                }

                if (gm.Contains(s.Cvn))
                {
                    return new SegmentCvn(s.Name, s.PartNumber, s.Cvn, CvnResult.MatchesGm, gm);
                }

                // For some older P01 part numbers (1999-2000 calibrations such as 9358673) the list holds the CVN with its two bytes the other
                // way round: a stock file then misses on every segment by exactly a byte swap. Count that as a match and say so; the chance
                // of a changed segment matching that way by accident is 1 in 65,536.
                bool swapped = gm.Contains(GmCvnReference.Normalise(s.Cvn.Substring(2) + s.Cvn.Substring(0, 2)));
                return new SegmentCvn(s.Name, s.PartNumber, s.Cvn, swapped ? CvnResult.MatchesGm : CvnResult.Modified, gm, swapped);
            }).ToList();

            CvnResult overall =
                results.Any(s => s.Result == CvnResult.Modified) ? CvnResult.Modified :
                results.Any(s => s.Result == CvnResult.MatchesGm) ? CvnResult.MatchesGm :
                CvnResult.NoRecord;
            return new CvnReport(overall, results);
        }

        /// <summary>
        /// The segments of a P01 (512 KiB) or P59 (1 MiB) image as name, part number and CVN, or null if the image is not laid out like
        /// one. The image starts with a table: the OS part number at 0x504, the end of the OS at 0x510, then a start and end address per
        /// calibration segment from 0x514. Each calibration segment has its part number 4 bytes in. The OS CVN covers 0-0x3FFF and 0x20000
        /// to the end of the OS (the factory area between is left out).
        /// </summary>
        public static IReadOnlyList<(string Name, uint PartNumber, string Cvn)>? ReadP01P59Segments(byte[] image)
        {
            if (image.Length != 0x80000 && image.Length != 0x100000)
            {
                return null;
            }

            uint osEnd = ReadUInt32BE(image, 0x510);
            if (osEnd <= 0x20000 || osEnd >= image.Length)
            {
                return null;
            }

            ushort osCrc = Crc16Arc(image, 0, 0x3FFF, 0);
            osCrc = Crc16Arc(image, 0x20000, (int)osEnd, osCrc);
            List<(string, uint, string)> segments = new() { ("Operating System", ReadUInt32BE(image, 0x504), Format(osCrc)) };

            for (int i = 0; i < CalibrationNames.Length; i++)
            {
                int entry = 0x514 + 8 * i;
                uint start = ReadUInt32BE(image, entry);
                uint end = ReadUInt32BE(image, entry + 4);
                if (start == 0 || start >= end || end >= image.Length || start + 8 > image.Length)
                {
                    return null;
                }

                segments.Add((CalibrationNames[i], ReadUInt32BE(image, (int)start + 4), Format(Crc16Arc(image, (int)start, (int)end, 0))));
            }

            // Not plausible GM part numbers: some other layout that happens to fit the table.
            if (segments.Any(s => s.Item2 < 1_000_000 || s.Item2 > 99_999_999))
            {
                return null;
            }

            return segments;
        }

        /// <summary>
        /// The six segments of an E38 (2 MiB), from its table at 0x10000 (the one its checksums use). Each segment starts with a header:
        /// the sum, then the GM part number as a big-endian 32-bit number at +5 (and in ASCII at +0xE), and the CVN at +0x1E.
        /// </summary>
        public static IReadOnlyList<(string Name, uint PartNumber, string Cvn)>? ReadE38Segments(byte[] image)
        {
            if (!E38Checksum.TryReadSegments(image, out List<E38Checksum.Segment> segments, out _))
            {
                return null;
            }

            return Plausible(segments
                .Select(s => (s.Name, ReadUInt32BE(image, s.Start + 5), E38Checksum.Cvn(image, s).ToString("X4")))
                .ToList());
        }

        // E92 (4 MiB): a pointer table in the OS gives each segment's start and the blocks its CVN covers. The OS header (sum, part number)
        // is 0x100 into the OS segment; a calibration segment's header is at its start.
        private static readonly (string Name, int StartPointer, int HeaderOffset, int CvnBlocks, int CvnBlockCount)[] E92Layout =
        {
            ("Operating System", 0xC0126, 0x100, 0xC0136, 3),
            ("System", 0xC0162, 0, 0xC016A, 2),
            ("Fuel System", 0xC0186, 0, 0xC018E, 2),
            ("Speedometer", 0xC01AA, 0, 0xC01B2, 2),
            ("Engine Diagnostics", 0xC01CE, 0, 0xC01D6, 2),
            ("Engine Calibration", 0xC01F2, 0, 0xC01FA, 2),
        };

        /// <summary>The six segments of an E92 (4 MiB). The part number is a big-endian 32-bit number 5 bytes into each segment's header.</summary>
        public static IReadOnlyList<(string Name, uint PartNumber, string Cvn)>? ReadE92Segments(byte[] image)
        {
            if (image.Length != 0x400000)
            {
                return null;
            }

            List<(string, uint, string)> segments = new();
            foreach ((string name, int startPointer, int headerOffset, int cvnBlocks, int count) in E92Layout)
            {
                long header = (long)ReadUInt32BE(image, startPointer) + headerOffset;
                string? cvn = CvnOverBlocks(image, cvnBlocks, count);
                if (header + 9 > image.Length || cvn == null)
                {
                    return null;
                }

                segments.Add((name, ReadUInt32BE(image, (int)header + 5), cvn));
            }

            return Plausible(segments);
        }

        // E39/E39a (3 MiB): the OS record heads the checksum table at 0xCB000; each calibration segment's start is read from a pointer in
        // that table, and its header is at its start.
        private static readonly (string Name, int StartPointer, int CvnBlocks)[] E39Calibration =
        {
            ("System", 0xCB05A, 0xCB062),
            ("Fuel System", 0xCB07E, 0xCB086),
            ("Speedometer", 0xCB0A2, 0xCB0AA),
            ("Engine Diagnostics", 0xCB0C6, 0xCB0CE),
            ("Engine Calibration", 0xCB0EA, 0xCB0F2),
        };

        /// <summary>The six segments of an E39 or E39a (3 MiB). The part number is a big-endian 32-bit number 5 bytes into each header.</summary>
        public static IReadOnlyList<(string Name, uint PartNumber, string Cvn)>? ReadE39Segments(byte[] image)
        {
            if (image.Length != 0x300000)
            {
                return null;
            }

            string? osCvn = CvnOverBlocks(image, 0xCB02E, 3);
            if (osCvn == null)
            {
                return null;
            }

            List<(string, uint, string)> segments = new() { ("Operating System", ReadUInt32BE(image, 0xCB005), osCvn) };
            foreach ((string name, int startPointer, int cvnBlocks) in E39Calibration)
            {
                uint header = ReadUInt32BE(image, startPointer);
                string? cvn = CvnOverBlocks(image, cvnBlocks, 2);
                if ((long)header + 9 > image.Length || cvn == null)
                {
                    return null;
                }

                segments.Add((name, ReadUInt32BE(image, (int)header + 5), cvn));
            }

            return Plausible(segments);
        }

        /// <summary>
        /// GM's CRC-16 over the blocks listed at <paramref name="table"/> (big-endian start and end pairs), high byte first; null if a block
        /// is not inside the image.
        /// </summary>
        private static string? CvnOverBlocks(byte[] image, int table, int count)
        {
            ushort crc = 0;
            for (int i = 0; i < count; i++)
            {
                uint start = ReadUInt32BE(image, table + 8 * i);
                uint end = ReadUInt32BE(image, table + 8 * i + 4);
                if (start > end || end >= image.Length)
                {
                    return null;
                }

                crc = Crc16Arc(image, (int)start, (int)end, crc);
            }

            return Format(crc);
        }

        /// <summary>The segments, or null when their part numbers do not look like GM's (some other layout that happens to fit).</summary>
        private static IReadOnlyList<(string Name, uint PartNumber, string Cvn)>? Plausible(List<(string Name, uint PartNumber, string Cvn)> segments) =>
            segments.All(s => s.PartNumber >= 1_000_000 && s.PartNumber <= 99_999_999) ? segments : null;

        /// <summary>CRC-16/ARC over [start, end] inclusive, continuing from <paramref name="crc"/>.</summary>
        public static ushort Crc16Arc(byte[] data, int start, int end, ushort crc)
        {
            for (int i = start; i <= end; i++)
            {
                crc = (ushort)((crc >> 8) ^ CrcTable[(crc ^ data[i]) & 0xFF]);
            }

            return crc;
        }

        /// <summary>GM writes the CRC high byte first: swap the bytes, four hex digits.</summary>
        private static string Format(ushort crc) => (((crc & 0xFF) << 8) | (crc >> 8)).ToString("X4");

        private static ushort[] BuildCrcTable()
        {
            ushort[] table = new ushort[256];
            for (int i = 0; i < 256; i++)
            {
                int v = i;
                for (int bit = 0; bit < 8; bit++)
                {
                    v = (v & 1) != 0 ? (v >> 1) ^ 0xA001 : v >> 1;
                }

                table[i] = (ushort)v;
            }

            return table;
        }

        private static uint ReadUInt32BE(byte[] image, int at) =>
            (uint)((image[at] << 24) | (image[at + 1] << 16) | (image[at + 2] << 8) | image[at + 3]);
    }
}
