using PcmSuite.Tuning.Core.Parsers;
using Xunit;

namespace PcmSuite.Tests;

public class IntelHexFileTests
{
    // The example from the Intel HEX format description: 16 bytes at 0x0100 and the end-of-file line.
    private const string Sample =
        ":10010000214601360121470136007EFE09D2190140\n" +
        ":00000001FF\n";

    [Fact]
    public void A_standard_example_reads_its_address_and_data()
    {
        SRecordFile file = SRecordFile.Parse(Sample);   // detected by its leading ':'
        Assert.Single(file.Records);
        Assert.Equal(0x100u, file.Records[0].Address);
        Assert.Equal(16, file.Records[0].Bytes.Length);
        Assert.Equal(0x21, file.Records[0].Bytes[0]);
    }

    [Fact]
    public void Extended_linear_addresses_reach_past_64_KiB()
    {
        byte[] data = Enumerable.Range(0, 100).Select(i => (byte)i).ToArray();
        string text = IntelHexFile.Format(0x0F_FFF0, data);     // crosses a 64 KiB boundary
        SRecordFile file = IntelHexFile.Parse(text);
        var ranges = file.Ranges();
        Assert.Single(ranges);
        Assert.Equal(0x0F_FFF0u, ranges[0].Address);
        Assert.Equal(data, ranges[0].Bytes);
    }

    [Fact]
    public void Extended_segment_addresses_are_shifted_left_four()
    {
        string text = ":020000021000EC\n:0100000055AA\n:00000001FF\n";
        Assert.Equal(0x10000u, IntelHexFile.Parse(text).Records[0].Address);
    }

    [Fact]
    public void A_bad_checksum_refuses_the_whole_file_and_names_the_line()
    {
        string text = Sample.Replace("0140\n", "0141\n");
        var ex = Assert.Throws<FormatException>(() => SRecordFile.Parse(text));
        Assert.Contains("Line 1", ex.Message);
        Assert.Contains("checksum", ex.Message);
    }

    [Fact]
    public void Data_after_the_end_of_file_line_is_refused()
    {
        Assert.Throws<FormatException>(() => IntelHexFile.Parse(Sample + ":0100000055AA\n"));
    }

    [Fact]
    public void An_image_is_built_the_same_as_from_an_S_record()
    {
        byte[] data = { 1, 2, 3, 4, 5 };
        byte[] fromHex = SRecordFile.Parse(IntelHexFile.Format(0x20, data)).ToImage(0x40000);
        byte[] fromS = SRecordFile.Parse(SRecordFile.Format(0x20, data)).ToImage(0x40000);
        Assert.Equal(fromS, fromHex);
    }
}
