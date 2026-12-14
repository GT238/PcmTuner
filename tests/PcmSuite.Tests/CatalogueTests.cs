using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Catalogue;
using PcmSuite.Tuning.Core.Models;
using Xunit;
using static PcmSuite.Tests.SyntheticPcm;

namespace PcmSuite.Tests;

/// <summary>
/// Reading the Tuning Files archive: which of its segments fit the open BIN, that nothing touches the network until asked, and that a
/// download is only used when it matches the checksum the archive lists. No real network is used: the HTTP handler is a fake.
/// </summary>
public class CatalogueTests : IDisposable
{
    private const string IndexUrl = "https://example.test/Tuning-Files/catalog/index.json";

    private readonly string folder = Path.Combine(Path.GetTempPath(), "PcmTunerCatalogueTests_" + Guid.NewGuid().ToString("N"));

    public CatalogueTests() => Directory.CreateDirectory(this.folder);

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

    /// <summary>A made-up P01 with plausible part numbers in its calibration segments and the OS header the Tuner reads the OS id from.</summary>
    private static byte[] Image(uint osId, int seed)
    {
        byte[] image = Stock(P01Size, osId, seed);
        uint[] parts = { 12587601, 12587602, 12587604, 12587605, 12587606, 12587607, 12587608 };
        for (int i = 0; i < parts.Length; i++)
        {
            int start = (int)Read32(image, 0x514 + 8 * i);
            Write32(image, start + 4, parts[i]);
        }

        image[0x502] = 0x00;
        image[0x503] = 0x01;
        image[0x508] = (byte)'A';
        image[0x509] = (byte)'B';
        ChecksumCalculator.CorrectSegmentTable(image);
        return image;
    }

    private static uint Read32(byte[] b, int at) => (uint)((b[at] << 24) | (b[at + 1] << 16) | (b[at + 2] << 8) | b[at + 3]);

    private static void Write32(byte[] b, int at, uint v)
    {
        b[at] = (byte)(v >> 24);
        b[at + 1] = (byte)(v >> 16);
        b[at + 2] = (byte)(v >> 8);
        b[at + 3] = (byte)v;
    }

    private static string Sha(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private static string SegmentId(byte[] image, int tableIndex)
    {
        int start = (int)Read32(image, 0x50C + 8 * tableIndex);
        int end = (int)Read32(image, 0x50C + 8 * tableIndex + 4);
        return Sha(image.AsSpan(start, end - start + 1).ToArray());
    }

    private static object Segment(byte[] image, int tableIndex, string kind, string osId, string path, bool modified = false, bool needs = false, long? imageSize = null, string engine = "5.7L V8")
    {
        int start = (int)Read32(image, 0x50C + 8 * tableIndex);
        int end = (int)Read32(image, 0x50C + 8 * tableIndex + 4);
        return new
        {
            id = SegmentId(image, tableIndex),
            kind,
            part_number = "00C0138E",
            part_number_decimal = "12587918",
            cvn = "7009",
            gm_record = "match",
            ranges = new[] { new[] { start, end } },
            length = end - start + 1,
            image_size = imageSize ?? image.Length,
            engine,
            modified,
            needs_metadata = needs,
            checksum_ok = true,
            seen_in = new[] { new { os_id = osId, path, sha256 = Sha(image) } },
        };
    }

    private static string Index(object[] segments, params (string Path, byte[] Bin)[] files) => JsonSerializer.Serialize(new
    {
        generated = "2026-12-07T00:00:00+00:00",
        files = files.Select(f => new
        {
            path = f.Path, name = Path.GetFileName(f.Path), size = f.Bin.Length, sha256 = Sha(f.Bin), download_url = "/Tuning-Files/files/" + f.Path,
        }).ToArray(),
        segments,
    });

    private sealed class FakeHttp : HttpMessageHandler
    {
        private readonly Func<Uri, HttpResponseMessage> answer;

        public FakeHttp(Func<Uri, HttpResponseMessage> answer) => this.answer = answer;

        public List<Uri> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            this.Requests.Add(request.RequestUri!);
            return Task.FromResult(this.answer(request.RequestUri!));
        }
    }

    /// <summary>A server that never answers until the request is cancelled.</summary>
    private sealed class HangingHttp : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            await Task.Delay(Timeout.Infinite, cancel);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task Closing_the_swap_page_cancels_a_catalogue_request_that_is_still_waiting()
    {
        using HttpClient http = new(new HangingHttp());
        CatalogueClient client = new(http, this.folder);
        SegmentSwapViewModel model = new("target", new byte[16], client, IndexUrl);

        Task load = model.LoadCatalogueAsync();
        await Task.Delay(100);
        Assert.False(load.IsCompleted);

        model.CancelCatalogue();
        Task finished = await Task.WhenAny(load, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(load, finished);
        await load;
    }

    private static HttpResponseMessage Ok(byte[] body) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };

    private static HttpResponseMessage Ok(string text) => Ok(Encoding.UTF8.GetBytes(text));

    // ---- parsing ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void An_index_without_segments_is_valid_and_has_none()
    {
        CatalogueIndex index = CatalogueIndex.Parse("{\"files\":[]}");
        Assert.Empty(index.Segments);
    }

    [Fact]
    public void A_segment_missing_its_ranges_is_left_out_rather_than_failing_the_index()
    {
        CatalogueIndex index = CatalogueIndex.Parse("{\"segments\":[{\"id\":\"ab\",\"kind\":\"Fuel\"}],\"files\":[]}");
        Assert.Empty(index.Segments);
    }

    // ---- which segments fit ------------------------------------------------------------------------------------------------------

    [Fact]
    public void Segments_that_fit_are_offered_same_OS_first_and_identical_ones_are_marked()
    {
        byte[] open = Image(12587603, 1);
        byte[] sameOs = Image(12587603, 2);       // another vehicle's calibration on the same OS
        byte[] otherOs = Image(12592618, 3);      // same layout, another OS in the header

        string json = Index(
            new[]
            {
                Segment(otherOs, 1, "EngineCal", "12592618", "GM/a/other.bin"),
                Segment(sameOs, 1, "EngineCal", "12587603", "GM/a/same.bin"),
                Segment(open, 3, "TransCal", "12587603", "GM/a/open.bin"),
            },
            ("GM/a/other.bin", otherOs), ("GM/a/same.bin", sameOs), ("GM/a/open.bin", open));

        IReadOnlyList<CatalogueCandidate> found = CatalogueMatcher.Find(CatalogueIndex.Parse(json), open);

        Assert.Equal(3, found.Count);
        Assert.True(found[0].SameOs);
        Assert.Equal(1, found[0].TableIndex);
        Assert.False(found[0].IdenticalToOpen);
        Assert.True(found.Single(c => c.TableIndex == 3).IdenticalToOpen);   // the open BIN's own TransCal
        Assert.False(found.Single(c => c.Segment.SeenIn[0].OsId == "12592618").SameOs);
    }

    [Fact]
    public void Segments_that_do_not_fit_the_layout_or_are_modified_are_not_offered()
    {
        byte[] open = Image(12587603, 1);
        byte[] donor = Image(12587603, 2);

        string json = Index(
            new[]
            {
                Segment(donor, 1, "EngineDiag", "12587603", "GM/a/d.bin"),                        // wrong kind for that place
                Segment(donor, 2, "EngineDiag", "12587603", "GM/a/d.bin", imageSize: P59Size),    // another image size
                Segment(donor, 4, "TransDiag", "12587603", "GM/a/d.bin", modified: true),         // from a tune
                Segment(donor, 5, "Fuel", "12587603", "GM/a/d.bin", needs: true),                 // no engine/transmission stated
                Segment(donor, 6, "System", "12587603", "GM/a/d.bin"),                            // fits
            },
            ("GM/a/d.bin", donor));

        CatalogueIndex index = CatalogueIndex.Parse(json);
        IReadOnlyList<CatalogueCandidate> found = CatalogueMatcher.Find(index, open);
        Assert.Equal(new[] { "System" }, found.Select(c => c.Segment.Kind).ToArray());

        // The person can ask for the rest.
        Assert.Equal(3, CatalogueMatcher.Find(index, open, includeModified: true, includeNeedsMetadata: true).Count);
    }

    [Fact]
    public void What_the_open_BIN_carries_is_recognised_by_its_bytes_and_unknown_parts_are_left_out()
    {
        byte[] open = Image(12587603, 1);
        byte[] other = Image(12587603, 2);
        object engine = Segment(open, 1, "EngineCal", "12587603", "GM/a/open.bin");   // the open BIN's own engine calibration is known
        CatalogueIndex index = CatalogueIndex.Parse(Index(new[] { engine, Segment(other, 3, "TransCal", "12587603", "GM/a/o.bin") }, ("GM/a/open.bin", open), ("GM/a/o.bin", other)));

        IReadOnlyDictionary<int, CatalogueSegment> known = CatalogueMatcher.Identify(index, open);

        Assert.Equal(new[] { 1 }, known.Keys.ToArray());
        Assert.Equal("Your BIN: engine calibration 12587918 (5.7L V8); transmission calibration: not in the catalogue.", SegmentSwapViewModel.DescribeCurrent(known));
    }

    [Fact]
    public async Task Segments_that_state_the_same_engine_as_the_open_BIN_come_first_and_nothing_is_hidden()
    {
        byte[] open = Image(12587603, 1);
        byte[] a = Image(12587603, 2);
        byte[] b = Image(12587603, 3);
        byte[] c = Image(12587603, 4);
        string json = Index(
            new[]
            {
                Segment(open, 1, "EngineCal", "12587603", "GM/a/open.bin", engine: "LQ4 6.0L"),   // what the open BIN carries
                Segment(a, 1, "EngineCal", "12587603", "GM/a/a.bin", engine: "LM7 5.3L"),          // another engine, listed first by part number
                Segment(b, 1, "EngineCal", "12587603", "GM/a/b.bin", engine: "6.0L V8"),           // the same engine, worded differently
                Segment(c, 1, "EngineCal", "12587603", "GM/a/c.bin", engine: "5.7L V8 (LS1/LS6)"),
            },
            ("GM/a/open.bin", open), ("GM/a/a.bin", a), ("GM/a/b.bin", b), ("GM/a/c.bin", c));
        SegmentSwapViewModel model = new("open.bin", open, new CatalogueClient(new HttpClient(new FakeHttp(_ => Ok(json))), this.folder), IndexUrl);

        await model.LoadCatalogueAsync();

        Assert.Equal(4, model.Candidates.Count);                      // nothing hidden
        CatalogueRow first = model.Candidates[0];
        Assert.True(first.SameAsOpenBin);
        Assert.Equal("6.0L V8", first.Candidate.Segment.Engine);
        Assert.Contains("same engine", first.Badge);
        Assert.Equal(2, model.Candidates.Count(r => !r.SameAsOpenBin));   // the 5.3L and the 5.7L
    }

    [Fact]
    public void Labels_are_compared_by_what_they_state_and_agree_with_the_archives_shared_cases()
    {
        Assert.True(CatalogueLabels.Same("6.0L V8", "LQ4 6.0L"));
        Assert.False(CatalogueLabels.Agree("LM7 5.3L", "L59 5.3L flex-fuel"));
        Assert.False(CatalogueLabels.Same("", "6.0L"));          // nothing stated is not "the same"

        string path = Path.GetFullPath(Path.Combine(TestData.Root, "..", "Tuning FIles", "spec", "labels.json"));
        if (!File.Exists(path))
        {
            return;   // the archive checkout is not here: the cases above still ran
        }

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
        List<string> wrong = new();
        foreach (JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            string a = c.GetProperty("a").GetString()!;
            string b = c.GetProperty("b").GetString()!;
            if (CatalogueLabels.Agree(a, b) != c.GetProperty("agree").GetBoolean())
            {
                wrong.Add($"'{a}' vs '{b}'");
            }
        }

        Assert.True(wrong.Count == 0, "differs from spec/labels.json: " + string.Join("; ", wrong));
    }

    [Fact]
    public void A_BIN_that_is_not_a_P01_P59_gets_no_candidates()
    {
        byte[] donor = Image(12587603, 2);
        CatalogueIndex index = CatalogueIndex.Parse(Index(new[] { Segment(donor, 1, "EngineCal", "12587603", "GM/a/d.bin") }, ("GM/a/d.bin", donor)));
        Assert.Empty(CatalogueMatcher.Find(index, new byte[P01Size]));
    }

    // ---- the network ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Nothing_is_requested_until_the_catalogue_is_asked_for()
    {
        FakeHttp http = new(_ => Ok("{}"));
        CatalogueClient client = new(new HttpClient(http), this.folder);
        SegmentSwapViewModel model = new("open.bin", Image(12587603, 1), client, IndexUrl);

        model.LoadDonorBytes(Image(12587603, 2), "d.bin");

        Assert.Empty(http.Requests);
        Assert.False(new AppSettings().UseCatalogue);   // and it starts switched off
    }

    [Fact]
    public async Task A_plain_http_address_is_refused_without_a_request()
    {
        FakeHttp http = new(_ => Ok("{}"));
        CatalogueLoad load = await new CatalogueClient(new HttpClient(http), this.folder).LoadIndexAsync("http://example.test/index.json");
        Assert.Null(load.Index);
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task The_last_good_index_is_used_when_the_catalogue_cannot_be_reached()
    {
        byte[] donor = Image(12587603, 2);
        string json = Index(new[] { Segment(donor, 1, "EngineCal", "12587603", "GM/a/d.bin") }, ("GM/a/d.bin", donor));

        FakeHttp up = new(_ => Ok(json));
        CatalogueLoad first = await new CatalogueClient(new HttpClient(up), this.folder).LoadIndexAsync(IndexUrl);
        Assert.NotNull(first.Index);
        Assert.False(first.FromCache);

        FakeHttp down = new(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        CatalogueLoad second = await new CatalogueClient(new HttpClient(down), this.folder).LoadIndexAsync(IndexUrl);
        Assert.NotNull(second.Index);
        Assert.True(second.FromCache);
        Assert.Single(second.Index!.Segments);
    }

    [Fact]
    public async Task A_dropped_connection_is_tried_once_more()
    {
        byte[] donor = Image(12587603, 2);
        string json = Index(new[] { Segment(donor, 1, "EngineCal", "12587603", "GM/a/d.bin") }, ("GM/a/d.bin", donor));
        int calls = 0;
        FakeHttp http = new(_ => ++calls == 1 ? throw new HttpRequestException("The SSL connection could not be established") : Ok(json));

        CatalogueLoad load = await new CatalogueClient(new HttpClient(http), this.folder) { RetryDelay = TimeSpan.Zero }.LoadIndexAsync(IndexUrl);

        Assert.NotNull(load.Index);
        Assert.False(load.FromCache);
        Assert.Equal(2, http.Requests.Count);
    }

    [Fact]
    public async Task A_server_error_is_not_retried_and_the_reason_is_given_with_the_saved_copy()
    {
        byte[] donor = Image(12587603, 2);
        string json = Index(new[] { Segment(donor, 1, "EngineCal", "12587603", "GM/a/d.bin") }, ("GM/a/d.bin", donor));
        await new CatalogueClient(new HttpClient(new FakeHttp(_ => Ok(json))), this.folder).LoadIndexAsync(IndexUrl);

        FakeHttp down = new(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        CatalogueLoad load = await new CatalogueClient(new HttpClient(down), this.folder) { RetryDelay = TimeSpan.Zero }.LoadIndexAsync(IndexUrl);

        Assert.Single(down.Requests);
        Assert.True(load.FromCache);
        Assert.NotNull(load.CachedAt);
        Assert.Contains("503", load.Problem);
    }

    [Fact]
    public async Task A_garbled_index_is_not_cached_over_a_good_one()
    {
        byte[] donor = Image(12587603, 2);
        string good = Index(new[] { Segment(donor, 1, "EngineCal", "12587603", "GM/a/d.bin") }, ("GM/a/d.bin", donor));
        await new CatalogueClient(new HttpClient(new FakeHttp(_ => Ok(good))), this.folder).LoadIndexAsync(IndexUrl);

        CatalogueLoad bad = await new CatalogueClient(new HttpClient(new FakeHttp(_ => Ok("<html>not json"))), this.folder).LoadIndexAsync(IndexUrl);

        Assert.True(bad.FromCache);
        Assert.Single(bad.Index!.Segments);
    }

    [Fact]
    public async Task A_download_that_does_not_match_the_listed_checksum_is_refused_and_not_kept()
    {
        byte[] real = Image(12587603, 2);
        byte[] tampered = (byte[])real.Clone();
        tampered[0x9000] ^= 1;
        CatalogueFile file = new("GM/a/d.bin", "d.bin", Sha(real), real.Length, "/Tuning-Files/files/GM/a/d.bin");

        CatalogueClient client = new(new HttpClient(new FakeHttp(_ => Ok(tampered))), this.folder);
        await Assert.ThrowsAsync<InvalidDataException>(() => client.GetBinAsync(file, new Uri(IndexUrl)));

        // A good copy then downloads normally, so nothing bad was left behind in the cache.
        FakeHttp good = new(_ => Ok(real));
        byte[] got = await new CatalogueClient(new HttpClient(good), this.folder).GetBinAsync(file, new Uri(IndexUrl));
        Assert.Equal(real, got);
        Assert.Single(good.Requests);
    }

    [Fact]
    public async Task A_BIN_already_downloaded_is_not_downloaded_again()
    {
        byte[] real = Image(12587603, 2);
        CatalogueFile file = new("GM/a/d.bin", "d.bin", Sha(real), real.Length, "/Tuning-Files/files/GM/a/d.bin");
        FakeHttp http = new(_ => Ok(real));
        CatalogueClient client = new(new HttpClient(http), this.folder);

        await client.GetBinAsync(file, new Uri(IndexUrl));
        await client.GetBinAsync(file, new Uri(IndexUrl));

        Assert.Single(http.Requests);
        Assert.Equal("https://example.test/Tuning-Files/files/GM/a/d.bin", http.Requests[0].ToString());
    }

    // ---- the swap, end to end ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Choosing_a_catalogue_segment_loads_its_BIN_as_the_donor_and_ticks_that_segment()
    {
        byte[] open = Image(12587603, 1);
        byte[] donor = Image(12587603, 2);
        string json = Index(new[] { Segment(donor, 3, "TransCal", "12587603", "GM/a/donor.bin") }, ("GM/a/donor.bin", donor));
        FakeHttp http = new(uri => uri.AbsolutePath.EndsWith("index.json") ? Ok(json) : Ok(donor));
        SegmentSwapViewModel model = new("open.bin", open, new CatalogueClient(new HttpClient(http), this.folder), IndexUrl);

        await model.LoadCatalogueAsync();
        Assert.Single(model.Candidates);
        Assert.Contains("Your BIN:", model.CurrentLine);
        Assert.Contains("1 from the same operating system", model.CatalogueStatus);

        await model.UseCandidateAsync(model.Candidates[0]);

        Assert.NotNull(model.Donor);
        Assert.StartsWith("Catalogue: ", model.DonorName);
        Assert.Equal(new[] { 3 }, model.Selected.Select(s => s.Index).ToArray());
        Assert.False(model.HasCandidates);   // the list gives way to the donor's segments
    }

    [Fact]
    public async Task An_unreachable_catalogue_says_so_and_leaves_the_swap_usable()
    {
        FakeHttp http = new(_ => throw new HttpRequestException("no network"));
        SegmentSwapViewModel model = new("open.bin", Image(12587603, 1), new CatalogueClient(new HttpClient(http), this.folder) { RetryDelay = TimeSpan.Zero }, IndexUrl);

        await model.LoadCatalogueAsync();

        Assert.Contains("Could not reach the catalogue", model.CatalogueStatus);
        Assert.Empty(model.Candidates);
        model.LoadDonorBytes(Image(12587603, 2), "d.bin");
        Assert.True(model.HasSegments);
    }
}
