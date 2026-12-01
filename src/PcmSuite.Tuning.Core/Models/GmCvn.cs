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
    /// Works out each segment's CVN and compares it with GM's records. For P01 and P59 images the CVN is the CRC-16/ARC of the segment
    /// (polynomial 0x8005 reflected, 0xA001; initial value 0), written high byte first. The segment layout and the CVN method follow what
    /// Universal Patcher (github.com/joukoy/UniversalPatcher) describes for these PCMs.
    /// </summary>
    public static class GmCvn
    {
        private static readonly string[] CalibrationNames =
        {
            "Engine Calibration", "Engine Diagnostics", "Transmission Calibration", "Transmission Diagnostics", "Fuel System", "System",
            "Speedometer",
        };

        private static readonly ushort[] CrcTable = BuildCrcTable();

        /// <summary>The CVN check of a BIN against <paramref name="reference"/>, or null when its layout is not one this knows (P01, P59).</summary>
        public static CvnReport? Check(byte[] image, GmCvnReference reference)
        {
            IReadOnlyList<(string Name, uint PartNumber, string Cvn)>? segments = ReadP01P59Segments(image);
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
