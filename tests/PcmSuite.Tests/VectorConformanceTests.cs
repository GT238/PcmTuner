using System.Security.Cryptography;
using System.Text.Json;
using PcmSuite.Tuning.Core.Models;
using PcmSuite.Tuning.Core.Parsers;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>
/// The golden vectors of the Tuning Files archive (spec/SEGMENTS.md there): the correct answer, for each of its real P01/P59 BINs, to
/// "which segments, what part numbers, what CVNs, are the checksums right, what does GM's record say". The Tuner's code must give exactly
/// those answers, so the Tuner, the archive and PcmForge cannot drift apart. A vector holds no bytes: it names a BIN by sha256, and
/// the BIN is looked for in the archive checkout next to this repository, or in the folders of PCMSUITE_VECTOR_BINS.
/// </summary>
public class VectorConformanceTests
{
    private static readonly string[] CalibrationNames =
    {
        "OS", "EngineCal", "EngineDiag", "TransCal", "TransDiag", "Fuel", "System", "Speedometer",
    };

    /// <summary>The vectors folder: PCMSUITE_VECTORS, else the archive checkout next to this repository.</summary>
    private static string VectorFolder =>
        Environment.GetEnvironmentVariable("PCMSUITE_VECTORS")
        ?? Path.GetFullPath(Path.Combine(TestData.Root, "..", "Tuning FIles", "spec", "vectors"));

    private static IEnumerable<string> BinFolders()
    {
        string? extra = Environment.GetEnvironmentVariable("PCMSUITE_VECTOR_BINS");
        if (!string.IsNullOrEmpty(extra))
        {
            foreach (string folder in extra.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                yield return folder;
            }
        }

        yield return Path.GetFullPath(Path.Combine(TestData.Root, "..", "Tuning FIles", "files"));
    }

    /// <summary>Every BIN under the search folders, by sha256. Hashing a few dozen files takes a moment, so it is done once.</summary>
    private static readonly Lazy<Dictionary<string, string>> BinsBySha = new(() =>
    {
        Dictionary<string, string> found = new(StringComparer.OrdinalIgnoreCase);
        foreach (string folder in BinFolders().Where(Directory.Exists))
        {
            foreach (string path in Directory.EnumerateFiles(folder, "*.bin", SearchOption.AllDirectories))
            {
                found[Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))] = path;
            }
        }

        return found;
    });

    private static List<JsonElement> Vectors()
    {
        List<JsonElement> list = new();
        if (!Directory.Exists(VectorFolder))
        {
            return list;
        }

        foreach (string file in Directory.GetFiles(VectorFolder, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            list.Add(JsonDocument.Parse(File.ReadAllText(file)).RootElement.Clone());
        }

        return list;
    }

    /// <summary>One vector the archive says is correct and this machine has the BIN for.</summary>
    [VectorFact]
    public void The_Tuners_code_gives_the_vectors_answers()
    {
        List<string> problems = new();
        int checkedCount = 0;
        foreach (JsonElement v in Vectors())
        {
            string sha = v.GetProperty("sha256").GetString()!;
            if (!BinsBySha.Value.TryGetValue(sha, out string? path))
            {
                continue;
            }

            checkedCount++;
            byte[] bin = File.ReadAllBytes(path);
            string label = Path.GetFileName(path);
            problems.AddRange(Compare(v, bin).Select(p => $"{label}: {p}"));
        }

        Assert.True(checkedCount > 0, "no vector had its BIN here");
        Assert.True(problems.Count == 0, $"{problems.Count} difference(s) from the vectors over {checkedCount} BIN(s):\n" + string.Join("\n", problems));
    }

    private static IEnumerable<string> Compare(JsonElement v, byte[] bin)
    {
        // OS id, from the image's own header.
        string? header = OsIdDetector.HeaderOsId(bin);
        if (header != v.GetProperty("os_id").GetInt64().ToString())
        {
            yield return $"OS id: vector {v.GetProperty("os_id").GetInt64()}, Tuner {header ?? "none"}";
        }

        JsonElement[] want = v.GetProperty("segments").EnumerateArray().ToArray();

        // Part numbers and CVNs.
        IReadOnlyList<(string Name, uint PartNumber, string Cvn)>? read = GmCvn.ReadP01P59Segments(bin);
        if (read == null || read.Count != want.Length)
        {
            yield return $"segments: vector has {want.Length}, Tuner read {read?.Count.ToString() ?? "none"}";
            yield break;
        }

        // GM's record.
        CvnReport? report = GmCvn.Check(bin, GmCvnReference.Default);

        // Boundaries and checksums.
        IReadOnlyList<SegmentInfo> table = ChecksumCalculator.ReadSegments(bin, requireP01Signature: false);
        byte[] fixedUp = (byte[])bin.Clone();
        ChecksumCalculator.CorrectSegmentTable(fixedUp);

        for (int i = 0; i < want.Length; i++)
        {
            JsonElement w = want[i];
            string name = w.GetProperty("name").GetString()!;
            if (name != CalibrationNames[i])
            {
                yield return $"{name}: not the expected table position {i}";
                continue;
            }

            string part = w.GetProperty("part_number").GetString()!;
            if (read[i].PartNumber.ToString("X8") != part)
            {
                yield return $"{name}: part number vector {part}, Tuner {read[i].PartNumber:X8}";
            }

            string cvn = w.GetProperty("cvn").GetString()!;
            if (read[i].Cvn != cvn)
            {
                yield return $"{name}: CVN vector {cvn}, Tuner {read[i].Cvn}";
            }

            string verdict = w.GetProperty("verdict").GetString()!;
            SegmentCvn? seg = report?.Segments[i];
            string got = seg == null ? "none" : seg.Result switch
            {
                CvnResult.MatchesGm => "match",
                CvnResult.Modified => "modified",
                _ => "unknown",
            };
            if (got != verdict)
            {
                yield return $"{name}: GM record vector '{verdict}', Tuner '{got}'";
            }

            if (seg != null && seg.RecordByteSwapped != w.GetProperty("verdict_swapped").GetBoolean())
            {
                yield return $"{name}: byte-swapped record vector {w.GetProperty("verdict_swapped").GetBoolean()}, Tuner {seg.RecordByteSwapped}";
            }

            // Ranges: the vector starts a segment at its checksum word; the Tuner starts a calibration segment 2 bytes later.
            JsonElement[] ranges = w.GetProperty("ranges").EnumerateArray().ToArray();
            long first = ranges[0][0].GetInt64();
            long last = ranges[^1][1].GetInt64();
            SegmentInfo? info = table.FirstOrDefault(s => s.Index == i);
            if (info == null)
            {
                yield return $"{name}: not in the Tuner's segment table";
                continue;
            }

            long expectChecksumAddress = i == 0 ? 0x500 : first;
            if (info.ChecksumAddress != expectChecksumAddress)
            {
                yield return $"{name}: checksum word vector 0x{expectChecksumAddress:X}, Tuner 0x{info.ChecksumAddress:X}";
            }

            if (i > 0 && info.StartAddress != first + 2)
            {
                yield return $"{name}: Tuner starts at 0x{info.StartAddress:X}, expected the vector's 0x{first:X} + 2";
            }

            if (info.EndAddress != last)
            {
                yield return $"{name}: end vector 0x{last:X}, Tuner 0x{info.EndAddress:X}";
            }

            // The bytes of the vector's ranges are the bytes of the segment id: the same slice in both tools.
            using MemoryStream joined = new();
            foreach (JsonElement r in ranges)
            {
                long s = r[0].GetInt64();
                long e = r[1].GetInt64();
                joined.Write(bin, (int)s, (int)(e - s + 1));
            }

            string id = Convert.ToHexString(SHA256.HashData(joined.ToArray())).ToLowerInvariant();
            if (id != w.GetProperty("id").GetString())
            {
                yield return $"{name}: segment id (sha256 of its bytes) differs";
            }

            // Checksum word: stored, and what the Tuner would write.
            int at = (int)info.ChecksumAddress;
            int stored = (bin[at] << 8) | bin[at + 1];
            int computed = (fixedUp[at] << 8) | fixedUp[at + 1];
            if (stored != w.GetProperty("stored_checksum").GetInt32())
            {
                yield return $"{name}: stored checksum vector {w.GetProperty("stored_checksum").GetInt32():X4}, Tuner {stored:X4}";
            }

            if (computed != w.GetProperty("computed_checksum").GetInt32())
            {
                yield return $"{name}: computed checksum vector {w.GetProperty("computed_checksum").GetInt32():X4}, Tuner {computed:X4}";
            }

            if ((stored == computed) != w.GetProperty("checksum_ok").GetBoolean())
            {
                yield return $"{name}: checksum_ok differs";
            }
        }
    }

    /// <summary>The negative vectors: images that are not P01/P59 must be refused, not guessed at. These need no files.</summary>
    [Fact]
    public void Images_that_are_not_P01_P59_are_refused()
    {
        Assert.Null(GmCvn.ReadP01P59Segments(new byte[0x80000]));
        Assert.Null(GmCvn.ReadP01P59Segments(Enumerable.Repeat((byte)0xFF, 0x100000).ToArray()));
        Assert.Null(GmCvn.ReadP01P59Segments(new byte[1000]));
        Assert.Null(GmCvn.ReadP01P59Segments(Enumerable.Repeat((byte)0xFF, 0x100000 - 1).ToArray()));
    }

    /// <summary>Skipped, and shown as skipped, when the archive checkout or its BINs are not on this machine.</summary>
    private sealed class VectorFactAttribute : FactAttribute
    {
        public VectorFactAttribute()
        {
            if (!Directory.Exists(VectorFolder))
            {
                this.Skip = $"No vectors folder at {VectorFolder} (set PCMSUITE_VECTORS, or check out the Tuning Files archive next to this repository)";
            }
            else if (!Vectors().Any(v => BinsBySha.Value.ContainsKey(v.GetProperty("sha256").GetString()!)))
            {
                this.Skip = "The vectors are here but none of their BINs are (set PCMSUITE_VECTOR_BINS)";
            }
        }
    }
}
