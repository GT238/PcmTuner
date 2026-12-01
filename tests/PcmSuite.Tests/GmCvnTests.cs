using System.Text;
using PcmSuite.Tuning.Core.Models;
using Xunit;
using static PcmSuite.Tests.SyntheticPcm;

namespace PcmSuite.Tests;

/// <summary>
/// The GM calibration check: each P01/P59 segment's CVN compared with GM's record for its part number. The expected CVNs here are worked
/// out with a plain bit-by-bit CRC, independently of the code under test.
/// </summary>
public class GmCvnTests : IDisposable
{
    private const uint OsId = 12587603;

    // Plausible GM part numbers for the seven calibration segments, in table order.
    private static readonly uint[] CalibrationParts = { 12587601, 12587602, 12587604, 12587605, 12587606, 12587607, 12587608 };

    private readonly string folder = Path.Combine(Path.GetTempPath(), "PcmTunerCvnTests_" + Guid.NewGuid().ToString("N"));

    public GmCvnTests() => Directory.CreateDirectory(this.folder);

    public void Dispose()
    {
        try
        {
            Directory.Delete(this.folder, true);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>A made-up P01 (or P59) whose segments carry plausible part numbers, with valid checksums.</summary>
    private static byte[] Image(int size = P01Size)
    {
        byte[] image = Stock(size, OsId, 7);
        for (int i = 0; i < CalibrationParts.Length; i++)
        {
            int start = (int)ReadUInt32(image, 0x514 + 8 * i);
            WriteUInt32(image, start + 4, CalibrationParts[i]);
        }

        ChecksumCalculator.CorrectSegmentTable(image);
        return image;
    }

    /// <summary>Each segment's (part number, CVN), worked out with a bit-by-bit CRC-16/ARC, high byte first.</summary>
    private static List<(uint Part, string Cvn)> ExpectedCvns(byte[] image)
    {
        uint osEnd = ReadUInt32(image, 0x510);
        List<(uint, string)> result = new() { (OsId, Cvn(image.Take(0x4000).Concat(image.Skip(0x20000).Take((int)osEnd - 0x20000 + 1)))) };
        for (int i = 0; i < CalibrationParts.Length; i++)
        {
            int start = (int)ReadUInt32(image, 0x514 + 8 * i);
            int end = (int)ReadUInt32(image, 0x518 + 8 * i);
            result.Add((CalibrationParts[i], Cvn(image.Skip(start).Take(end - start + 1))));
        }

        return result;
    }

    private static string Cvn(IEnumerable<byte> bytes)
    {
        int crc = 0;
        foreach (byte b in bytes)
        {
            crc ^= b;
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xA001 : crc >> 1;
            }
        }

        return (((crc & 0xFF) << 8) | (crc >> 8)).ToString("X4");
    }

    /// <summary>A reference file in the shipped format, with the given rows.</summary>
    private GmCvnReference Reference(IEnumerable<(uint Part, string Cvn)> rows)
    {
        string path = Path.Combine(this.folder, "reference.csv");
        StringBuilder text = new("part_number,cvn,source\n");
        foreach ((uint part, string cvn) in rows)
        {
            text.Append($"{part},{cvn},test\n");
        }

        File.WriteAllText(path, text.ToString());
        return GmCvnReference.Load(path);
    }

    [Fact]
    public void Crc_IsCrc16Arc()
    {
        // The standard check value of CRC-16/ARC.
        Assert.Equal(0xBB3D, GmCvn.Crc16Arc(Encoding.ASCII.GetBytes("123456789"), 0, 8, 0));
    }

    [Theory]
    [InlineData(P01Size)]
    [InlineData(P59Size)]
    public void StockImage_MatchesGmOnEverySegment(int size)
    {
        byte[] image = Image(size);

        CvnReport? report = GmCvn.Check(image, this.Reference(ExpectedCvns(image)));

        Assert.NotNull(report);
        Assert.Equal(8, report.Segments.Count);
        Assert.All(report.Segments, s => Assert.Equal(CvnResult.MatchesGm, s.Result));
        Assert.Equal(CvnResult.MatchesGm, report.Overall);
        Assert.StartsWith("Matches GM: every segment", report.Summary);
    }

    [Fact]
    public void ChangedCalibrationSegment_IsModified_AndOnlyThatOne()
    {
        byte[] image = Image();
        GmCvnReference reference = this.Reference(ExpectedCvns(image));
        int engineCalStart = (int)ReadUInt32(image, 0x514);
        image[engineCalStart + 0x100] ^= 0x5A;
        ChecksumCalculator.CorrectSegmentTable(image);    // a tune: the checksums are right, the content is not GM's

        CvnReport report = GmCvn.Check(image, reference)!;

        Assert.Equal(CvnResult.Modified, report.Overall);
        Assert.Equal(new[] { "Engine Calibration" }, report.Segments.Where(s => s.Result == CvnResult.Modified).Select(s => s.Name));
        Assert.Contains("Not stock: Engine Calibration differs", report.Summary);
    }

    [Fact]
    public void ChangedOperatingSystem_IsModified_ButNotTheFactoryArea()
    {
        byte[] image = Image();
        GmCvnReference reference = this.Reference(ExpectedCvns(image));

        // The OS CVN leaves out the factory area 0x4000-0x1FFFF: a change there is not an OS change.
        byte[] factory = (byte[])image.Clone();
        factory[0x5000] ^= 0x5A;
        Assert.Equal(CvnResult.MatchesGm, GmCvn.Check(factory, reference)!.Segments[0].Result);

        image[0x30000] ^= 0x5A;
        Assert.Equal(CvnResult.Modified, GmCvn.Check(image, reference)!.Segments[0].Result);
    }

    [Fact]
    public void PartNumbersWithoutARecord_SayNoRecord()
    {
        byte[] image = Image();
        List<(uint Part, string Cvn)> some = ExpectedCvns(image).Take(3).ToList();

        CvnReport none = GmCvn.Check(image, this.Reference(Array.Empty<(uint, string)>()))!;
        CvnReport part = GmCvn.Check(image, this.Reference(some))!;

        Assert.Equal(CvnResult.NoRecord, none.Overall);
        Assert.Equal("No GM record for these part numbers", none.Summary);
        Assert.Equal(CvnResult.MatchesGm, part.Overall);
        Assert.Equal(5, part.Segments.Count(s => s.Result == CvnResult.NoRecord));
        Assert.Contains("no record for", part.Summary);
    }

    [Fact]
    public void RecordWithItsBytesTheOtherWayRound_StillMatches_AndSaysSo()
    {
        byte[] image = Image();
        List<(uint Part, string Cvn)> swapped = ExpectedCvns(image).Select(r => (r.Part, r.Cvn.Substring(2) + r.Cvn.Substring(0, 2))).ToList();

        CvnReport report = GmCvn.Check(image, this.Reference(swapped))!;

        Assert.Equal(CvnResult.MatchesGm, report.Overall);
        Assert.All(report.Segments, s => Assert.True(s.Result == CvnResult.MatchesGm && (s.RecordByteSwapped || s.Cvn[..2] == s.Cvn[2..])));
        Assert.Contains("other way round", report.Describe());
    }

    [Fact]
    public void Reference_AgreesOnLeadingZeros_AndKeepsEveryCvnOfAPart()
    {
        string path = Path.Combine(this.folder, "zeros.csv");
        File.WriteAllText(path, "part_number,cvn,source\n12345678,0abc,a\n12345678,1234,b\n23456789,0000,c\nnot a number,1234,d\n");

        GmCvnReference reference = GmCvnReference.Load(path);

        Assert.Equal(new[] { "0ABC", "1234" }, reference.Lookup(12345678));
        Assert.Equal(new[] { "0000" }, reference.Lookup(23456789));
        Assert.Empty(reference.Lookup(99999999));
        Assert.Equal(2, reference.Count);
        Assert.Equal(0, GmCvnReference.Load(Path.Combine(this.folder, "missing.csv")).Count);
    }

    [Fact]
    public void ShippedReference_IsThere()
    {
        // The list ships with the Tuner, so any program that hosts it (and these tests) has it next to the program.
        Assert.True(GmCvnReference.Default.Count > 25000, $"Only {GmCvnReference.Default.Count} part numbers in the shipped list.");
    }

    [Fact]
    public void OtherLayouts_AreNotChecked()
    {
        Assert.Null(GmCvn.Check(StockP04(P04Layout.NoParamBlock512), GmCvnReference.Default));
        Assert.Null(GmCvn.Check(StockE38(), GmCvnReference.Default));
        Assert.Null(GmCvn.Check(new byte[P01Size], GmCvnReference.Default));
    }

    [Fact]
    public void RealOlderP01_MatchesGmOnItsCalibration_WithTheListsBytesSwapped()
    {
        // PCM Hammer's own P01 test file (OS 12221588, 1999-2000 calibrations). GM's list has no CVN for this OS, and holds the CVNs of
        // its calibration segments with their bytes the other way round.
        byte[] image = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "PcmHammerTestData", "P01_512KiB_12221588.bin"));

        CvnReport report = GmCvn.Check(image, GmCvnReference.Default)!;

        Assert.Equal(CvnResult.MatchesGm, report.Overall);
        Assert.Equal(CvnResult.NoRecord, report.Segments[0].Result);
        Assert.All(report.Segments.Skip(1), s => Assert.True(s.Result == CvnResult.MatchesGm && s.RecordByteSwapped));
    }

    private static uint ReadUInt32(byte[] image, int at) =>
        (uint)((image[at] << 24) | (image[at + 1] << 16) | (image[at + 2] << 8) | image[at + 3]);

    private static void WriteUInt32(byte[] image, int at, uint value)
    {
        image[at] = (byte)(value >> 24);
        image[at + 1] = (byte)(value >> 16);
        image[at + 2] = (byte)(value >> 8);
        image[at + 3] = (byte)value;
    }
}
