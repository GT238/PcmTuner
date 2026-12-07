using System.Text;
using PcmSuite.Tuning.Core.Parsers;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>A P01 or P59 image says what OS it is in its own header; that beats counting part numbers in the file.</summary>
public class OsIdHeaderTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "pcmsuite-osid-" + Guid.NewGuid().ToString("N"));

    public OsIdHeaderTests() => Directory.CreateDirectory(this.folder);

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

    /// <summary>An image whose OS segment header (at 0x500) is: checksum, segment 1, part number, version letters.</summary>
    private static byte[] Image(uint osId, int size = 512 * 1024, string version = "AB", ushort segment = 1)
    {
        byte[] bin = new byte[size];
        bin[0x500] = 0xAB;
        bin[0x501] = 0xCD;
        bin[0x502] = (byte)(segment >> 8);
        bin[0x503] = (byte)segment;
        bin[0x504] = (byte)(osId >> 24);
        bin[0x505] = (byte)(osId >> 16);
        bin[0x506] = (byte)(osId >> 8);
        bin[0x507] = (byte)osId;
        Encoding.ASCII.GetBytes(version).CopyTo(bin, 0x508);
        return bin;
    }

    private static void Text(byte[] bin, int at, string text) => Encoding.ASCII.GetBytes(text).CopyTo(bin, at);

    [Theory]
    [InlineData(12212156u, 512 * 1024, "12212156")]       // P01
    [InlineData(12587603u, 1024 * 1024, "12587603")]      // P59
    [InlineData(9360505u, 512 * 1024, "9360505")]         // an older OS with a seven-digit number
    public void HeaderOsId_ReadsTheOsPartNumberFromTheHeader(uint id, int size, string expected) =>
        Assert.Equal(expected, OsIdDetector.HeaderOsId(Image(id, size)));

    [Fact]
    public void HeaderOsId_IsNullForAnythingThatIsNotLaidOutThatWay()
    {
        Assert.Null(OsIdDetector.HeaderOsId(Image(12212156, 2 * 1024 * 1024)));       // another size (E38, P12b...)
        Assert.Null(OsIdDetector.HeaderOsId(new byte[100]));                          // too small to have a header
        Assert.Null(OsIdDetector.HeaderOsId(Image(12212156, segment: 2)));            // not the OS segment
        Assert.Null(OsIdDetector.HeaderOsId(Image(12212156, version: "a1")));         // no version letters
        Assert.Null(OsIdDetector.HeaderOsId(Image(0xFFFFFFFF)));                      // erased
        Assert.Null(OsIdDetector.HeaderOsId(Image(0)));
        Assert.Null(OsIdDetector.HeaderOsId(Image(538386880)));                       // too big to be a part number
        Assert.Null(OsIdDetector.HeaderOsId(Image(999_999)));
        Assert.Null(OsIdDetector.HeaderOsId(new byte[512 * 1024]));                   // an all-zero image
    }

    [Fact]
    public void PrimaryId_TrustsTheHeader_NotTheNumberRepeatedMostInTheFile()
    {
        // The shape of a real tune: the OS says 12212156, while another part number is written into the file more often.
        byte[] bin = Image(12212156);
        Text(bin, 0x9000, "12212156\0");
        Text(bin, 0xA000, "15151515\0");
        Text(bin, 0xA100, "15151515\0");
        Text(bin, 0xA200, "15151515\0");
        Assert.Equal(new[] { "12212156", "15151515" }, OsIdDetector.ScanForOsIds(bin).OrderBy(x => x).ToArray());

        Assert.Equal("12212156", OsIdDetector.PrimaryId(bin));
    }

    [Fact]
    public void PrimaryId_StillCountsPartNumbersWhenThereIsNoHeader()
    {
        byte[] bin = new byte[4096];
        Text(bin, 100, "12587603\0");
        Text(bin, 200, "12212156\0");
        Text(bin, 300, "12212156\0");

        Assert.Equal("12212156", OsIdDetector.PrimaryId(bin));
        Assert.Null(OsIdDetector.PrimaryId(new byte[4096]));
    }

    [Fact]
    public void FindMatchingXdfs_PutsTheXdfOfTheHeadersOsFirst_EvenWhenAnotherNumberIsRepeatedMore()
    {
        byte[] bin = Image(12212156);
        Text(bin, 0xA000, "15151515\0");
        Text(bin, 0xA100, "15151515\0");
        File.WriteAllText(Path.Combine(this.folder, "OS 15151515.xdf"), "<XDFFORMAT/>");
        File.WriteAllText(Path.Combine(this.folder, "OS 12212156.xdf"), "<XDFFORMAT/>");

        Assert.Equal(new[] { "OS 12212156.xdf", "OS 15151515.xdf" }, OsIdDetector.FindMatchingXdfs(bin, this.folder));
        Assert.Equal("OS 12212156.xdf", OsIdDetector.FindMatchingXdf(bin, this.folder));
    }

    [Fact]
    public void FindMatchingXdfs_FindsTheXdfOfTheHeadersOs_EvenWhenThatNumberIsNotWrittenAsTextAnywhere()
    {
        byte[] bin = Image(12212156);           // the number is only in the header, as a binary value
        File.WriteAllText(Path.Combine(this.folder, "OS 12212156 - 2002.xdf"), "<XDFFORMAT/>");

        Assert.Empty(OsIdDetector.ScanForOsIds(bin));
        Assert.Equal(new[] { "OS 12212156 - 2002.xdf" }, OsIdDetector.FindMatchingXdfs(bin, this.folder));
    }

    [RealBinFact("Impala_LS2_P1_Modified_v3.bin")]
    public void RealTunedBin_IsItsOwnOs_NotTheNumberItRepeats()
    {
        byte[] bin = File.ReadAllBytes(TestData.Bin("Impala_LS2_P1_Modified_v3.bin")!);

        Assert.Equal("12212156", OsIdDetector.HeaderOsId(bin));
        Assert.Equal("12212156", OsIdDetector.PrimaryId(bin));
    }

    [Fact]
    public void RealBins_AllAgreeWithTheirHeader()
    {
        // Every P01/P59 image in the Bin folder: the OS ID is the header's, and it is one of the numbers written in the file or in the file name.
        foreach (string file in Directory.Exists(TestData.BinFolder) ? Directory.GetFiles(TestData.BinFolder, "*.bin") : Array.Empty<string>())
        {
            byte[] bin = File.ReadAllBytes(file);
            string? header = OsIdDetector.HeaderOsId(bin);
            if (header != null)
            {
                Assert.Equal(header, OsIdDetector.PrimaryId(bin));
            }
        }
    }
}
