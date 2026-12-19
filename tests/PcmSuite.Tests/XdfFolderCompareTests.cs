using System.Net;
using PcmSuite.Tuning.Core.Catalogue;
using PcmSuite.Tuning.Core.Models;
using PcmSuite.Tuning.Core.Parsers;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>The person's own XDF folder, their saved download addresses, the XDF downloader, and the XDF comparison.</summary>
[Collection("ScratchEnvironment")]
public class XdfFolderCompareTests : IDisposable
{
    private readonly string scratch = Path.Combine(Path.GetTempPath(), "pcmsuite-xdf-" + Guid.NewGuid().ToString("N"));
    private readonly string? oldData = Environment.GetEnvironmentVariable("PCMTUNER_DATA");
    private readonly string? oldDocs = Environment.GetEnvironmentVariable("PCMTUNER_DOCS");

    public XdfFolderCompareTests()
    {
        Directory.CreateDirectory(this.scratch);
        Environment.SetEnvironmentVariable("PCMTUNER_DATA", Path.Combine(this.scratch, "data"));
        Environment.SetEnvironmentVariable("PCMTUNER_DOCS", Path.Combine(this.scratch, "docs"));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PCMTUNER_DATA", this.oldData);
        Environment.SetEnvironmentVariable("PCMTUNER_DOCS", this.oldDocs);
        try { Directory.Delete(this.scratch, true); } catch { }
    }

    [Fact]
    public void The_xdf_folder_is_the_standard_one_until_a_folder_is_chosen_and_can_be_put_back()
    {
        string standard = XdfLocation.Folder;
        Assert.Equal(standard, ProjectInfo.XdfLibraryFolder);
        Assert.EndsWith("XDFs", standard);

        string mine = Path.Combine(this.scratch, "my xdfs");
        XdfLocation.Choose(mine);
        Assert.Equal(Path.GetFullPath(mine), XdfLocation.Folder);
        Assert.Equal(XdfLocation.Folder, ProjectInfo.XdfLibraryFolder);
        Assert.True(Directory.Exists(mine));

        XdfLocation.Choose(null);
        Assert.Equal(standard, XdfLocation.Folder);
    }

    [Fact]
    public void Saved_addresses_are_kept_and_only_https_is_accepted()
    {
        Assert.Empty(XdfSources.Load());
        XdfSources.Save(new[] { new XdfSource { Name = "Mine", Url = "https://example.test/a.xdf" } });
        XdfSource only = Assert.Single(XdfSources.Load());
        Assert.Equal("Mine", only.Name);

        Assert.True(XdfSources.IsValidAddress("https://example.test/a.xdf", out _));
        Assert.False(XdfSources.IsValidAddress("http://example.test/a.xdf", out string problem));
        Assert.Contains("https", problem);
        Assert.False(XdfSources.IsValidAddress("not an address", out _));
    }

    [Fact]
    public void A_github_page_link_becomes_the_link_to_the_file_and_the_name_is_made_safe()
    {
        Uri raw = XdfDownloader.Normalize(new Uri("https://github.com/someone/repo/blob/main/xdfs/12212156.xdf"));
        Assert.Equal("https://raw.githubusercontent.com/someone/repo/main/xdfs/12212156.xdf", raw.ToString());
        Assert.Equal("12212156.xdf", XdfDownloader.FileNameFor(raw));
        Assert.Equal("report.xdf", XdfDownloader.FileNameFor(new Uri("https://example.test/dl/report")));
        Assert.Equal("downloaded.xdf", XdfDownloader.FileNameFor(new Uri("https://example.test/")));
    }

    private sealed class Stub(byte[] body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
    }

    [Fact]
    public async Task A_download_is_saved_in_the_folder_and_a_replaced_file_is_kept_as_bak()
    {
        string folder = Path.Combine(this.scratch, "dl");
        byte[] first = System.Text.Encoding.UTF8.GetBytes(Xdf(Constant("Idle", 0x10, "X")));
        byte[] second = System.Text.Encoding.UTF8.GetBytes(Xdf(Constant("Idle", 0x20, "X")));

        string path = await XdfDownloader.DownloadAsync(new HttpClient(new Stub(first)), "https://example.test/x/my.xdf", folder);
        Assert.Equal(Path.Combine(folder, "my.xdf"), path);
        Assert.Equal(first, File.ReadAllBytes(path));

        await XdfDownloader.DownloadAsync(new HttpClient(new Stub(second)), "https://example.test/x/my.xdf", folder);
        Assert.Equal(second, File.ReadAllBytes(path));
        Assert.Equal(first, File.ReadAllBytes(path + ".bak"));
    }

    [Fact]
    public async Task A_web_page_or_a_plain_http_address_is_refused_and_nothing_is_saved()
    {
        string folder = Path.Combine(this.scratch, "dl2");
        byte[] page = System.Text.Encoding.UTF8.GetBytes("<html><body>Sign in</body></html>");
        await Assert.ThrowsAsync<InvalidDataException>(() => XdfDownloader.DownloadAsync(new HttpClient(new Stub(page)), "https://example.test/a.xdf", folder));
        await Assert.ThrowsAsync<InvalidDataException>(() => XdfDownloader.DownloadAsync(new HttpClient(new Stub(page)), "http://example.test/a.xdf", folder));
        Assert.False(Directory.Exists(folder) && Directory.GetFiles(folder).Length > 0);
    }

    private static string Constant(string title, int address, string equation, int bits = 16) => $"""
          <XDFCONSTANT uniqueid="0x{address:X}">
            <title>{title}</title>
            <EMBEDDEDDATA mmedaddress="0x{address:X}" mmedelementsizebits="{bits}"/>
            <MATH equation="{equation}"><VAR id="X"/></MATH>
          </XDFCONSTANT>
        """;

    private static string Table(string title, int address, int rows, int cols, string equation = "X") => $"""
          <XDFTABLE uniqueid="0x{address:X}">
            <title>{title}</title>
            <XDFAXIS id="x"><EMBEDDEDDATA mmedelementsizebits="16" mmedmajorstridebits="0" mmedminorstridebits="0"/><indexcount>{cols}</indexcount><embedinfo type="1"/></XDFAXIS>
            <XDFAXIS id="y"><EMBEDDEDDATA mmedelementsizebits="16" mmedmajorstridebits="0" mmedminorstridebits="0"/><indexcount>{rows}</indexcount><embedinfo type="1"/></XDFAXIS>
            <XDFAXIS id="z"><EMBEDDEDDATA mmedaddress="0x{address:X}" mmedelementsizebits="16" mmedmajorstridebits="0" mmedminorstridebits="0" mmedrowcount="{rows}" mmedcolcount="{cols}"/><MATH equation="{equation}"><VAR id="X"/></MATH></XDFAXIS>
          </XDFTABLE>
        """;

    private static string Xdf(params string[] items) =>
        "<XDFFORMAT version=\"1.70\"><XDFHEADER><description>Built by hand</description></XDFHEADER>" + string.Concat(items) + "</XDFFORMAT>";

    private string Write(string name, params string[] items)
    {
        string path = Path.Combine(this.scratch, name);
        File.WriteAllText(path, Xdf(items));
        return path;
    }

    [Fact]
    public void Equations_that_differ_only_in_a_rounded_number_are_told_apart_from_different_ones()
    {
        Assert.Equal(0, XdfComparer.EquationRank("X/327.68", "x / 327.68"));
        Assert.Equal(0, XdfComparer.EquationRank("", "X"));
        Assert.Equal(1, XdfComparer.EquationRank("X/327.68", "X/327.67"));
        Assert.Equal(2, XdfComparer.EquationRank("4096/X", "X/4096"));
        Assert.Equal(2, XdfComparer.EquationRank("X*0.5", "X*0.6"));
    }

    [Fact]
    public void Comparing_two_xdfs_finds_what_only_one_has_and_where_they_disagree()
    {
        string a = this.Write("a.xdf",
            Constant("Same", 0x10, "X"),
            Constant("Ratio", 0x20, "4096/X"),
            Constant("Rounded", 0x30, "X/327.68"),
            Constant("Only A", 0x40, "X"),
            Table("Turned", 0x100, 3, 6),
            Table("Different shape", 0x200, 3, 6));
        string b = this.Write("b.xdf",
            Constant("Same", 0x10, "X"),
            Constant("Ratio", 0x20, "X/4096"),
            Constant("Rounded", 0x30, "X/327.67"),
            Constant("Only B", 0x50, "X"),
            Table("Turned", 0x100, 6, 3),
            Table("Different shape", 0x200, 1, 3));

        // Four bytes at 0x20 hold 4096 as a 16-bit value.
        byte[] bin = new byte[0x400];
        bin[0x20] = 0x10;
        bin[0x21] = 0x00;

        XdfComparison c = XdfComparer.Compare(a, b, bin);

        Assert.Equal(5, c.Shared);
        Assert.Equal(new[] { "Only A" }, c.OnlyInA.Select(d => d.Name).ToArray());
        Assert.Equal(new[] { "Only B" }, c.OnlyInB.Select(d => d.Name).ToArray());
        Assert.Equal(1, c.ScalingRounding);
        Assert.Equal("Ratio", Assert.Single(c.ScalingDifferent).Name);
        Assert.Contains("first value", c.ScalingDifferent[0].Detail);
        Assert.Equal(1, c.ShapeSwapped);
        Assert.Equal("Different shape", Assert.Single(c.ShapeDifferent).Name);
        Assert.Equal(4, c.A.Constants);
        Assert.Equal(2, c.A.Tables);
        Assert.Equal("Built by hand", c.A.Header);
        Assert.Equal(0, c.A.Checksums);

        string text = c.ToText();
        Assert.Contains("Only in A (1)", text);
        Assert.Contains("rounding", text);
        Assert.Contains("rows and columns swapped", text);
        Assert.Contains("3x6 in A, 1x3 in B", text);
    }
}
