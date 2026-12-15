using PcmSuite.Tuning.Core.Parsers;
using Xunit;

namespace PcmSuite.Tests;

public class SRecordFileTests
{
    // The example in the S-record format's description: "Hello world." at 0x38, with an S0 header, an S5 count and an S9 end.
    private const string Sample =
        "S00F000068656C6C6F202020202000003C\n" +
        "S11F00007C0802A6900100049421FFF07C6C1B787C8C23783C6000003863000026\n" +
        "S11F001C4BFFFFE5398000007D83637880010014382100107C0803A64E800020E9\n" +
        "S111003848656C6C6F20776F726C642E0A0042\n" +
        "S5030003F9\n" +
        "S9030000FC\n";

    [Fact]
    public void A_standard_example_reads_with_its_header_data_and_addresses()
    {
        SRecordFile file = SRecordFile.Parse(Sample);
        Assert.Equal("hello", file.Header);
        Assert.Equal(3, file.Records.Count);
        Assert.Equal(0x1Cu, file.Records[1].Address);
        Assert.Equal((uint)0, file.LowestAddress);
        Assert.Equal(0x38 + 14, file.EndAddress);
        Assert.Equal("Hello world.\n", System.Text.Encoding.ASCII.GetString(file.Records[2].Bytes, 0, 13));
    }

    [Fact]
    public void Lines_that_touch_become_one_range_and_gaps_split_them()
    {
        var touching = SRecordFile.Parse(Sample).Ranges();
        Assert.Single(touching);                              // 0x00-0x37 and then 0x38 onward run end to end
        Assert.Equal(0u, touching[0].Address);
        Assert.Equal(0x38 + 14, touching[0].Bytes.Length);

        string gap = SRecordFile.Format(0x100, new byte[] { 1, 2 }) + SRecordFile.Format(0x200, new byte[] { 3 });
        var split = SRecordFile.Parse(gap).Ranges();
        Assert.Equal(2, split.Count);
        Assert.Equal(0x200u, split[1].Address);
    }

    [Fact]
    public void A_bad_checksum_is_refused_and_names_the_line()
    {
        string bad = Sample.Replace("S111003848656C6C6F20776F726C642E0A0042", "S111003848656C6C6F20776F726C642E0A0043");
        FormatException e = Assert.Throws<FormatException>(() => SRecordFile.Parse(bad));
        Assert.Contains("Line 4", e.Message);
        Assert.Contains("checksum", e.Message);
    }

    [Fact]
    public void Text_that_is_not_an_S_record_file_is_refused()
    {
        Assert.Throws<FormatException>(() => SRecordFile.Parse("not hex at all"));
        Assert.Throws<FormatException>(() => SRecordFile.Parse("S9030000FC\n"));   // an end line and no data
    }

    [Fact]
    public void Data_formatted_as_S3_lines_reads_back_the_same_and_fills_a_whole_image()
    {
        byte[] data = Enumerable.Range(0, 100).Select(i => (byte)i).ToArray();
        SRecordFile file = SRecordFile.Parse(SRecordFile.Format(0x1000, data, "test"));
        Assert.Equal("test", file.Header);
        byte[] image = file.ToImage();
        Assert.Equal(0x40000, image.Length);
        Assert.Equal(data, image[0x1000..0x1064]);
        Assert.Equal(0xFF, image[0]);
        Assert.Equal(0xFF, image[0x1064]);
    }

    [Fact]
    public void A_later_line_wins_where_two_cover_the_same_address()
    {
        string text = SRecordFile.Format(0x10, new byte[] { 1, 2, 3, 4 }) +
                      SRecordFile.Format(0x12, new byte[] { 9, 9 });
        var ranges = SRecordFile.Parse(text).Ranges();
        Assert.Single(ranges);
        Assert.Equal(new byte[] { 1, 2, 9, 9 }, ranges[0].Bytes);
    }
}
