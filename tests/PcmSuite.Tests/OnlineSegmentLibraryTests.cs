using System.Net;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Catalogue;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>
/// Reading the segment library from the catalogue's site. No real network is used: the HTTP handler is a fake that serves a library folder.
/// What is checked: only files under the library's own address are asked for, a segment is fetched only when a build needs it, a file that
/// does not match its checksum is refused and not kept, and the last good copy is used when the site does not answer.
/// </summary>
public class OnlineSegmentLibraryTests : IDisposable
{
    private static readonly Uri IndexUri = new("https://example.test/Tuning-Files/catalog/index.json");
    private const string LibraryPrefix = "/Tuning-Files/catalog/library/";

    private readonly TestSegmentLibrary lib = new();
    private readonly string cache = Path.Combine(Path.GetTempPath(), "PcmTunerOnlineCache_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        this.lib.Dispose();
        try
        {
            Directory.Delete(this.cache, true);
        }
        catch (IOException)
        {
        }
    }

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

    /// <summary>Serves the library folder under the library's address.</summary>
    private HttpResponseMessage Serve(Uri uri, Func<string, byte[]?>? tamper = null)
    {
        if (!uri.AbsolutePath.StartsWith(LibraryPrefix, StringComparison.Ordinal))
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        string relative = uri.AbsolutePath[LibraryPrefix.Length..];
        string path = Path.Combine(this.lib.Folder, relative.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path))
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        byte[] bytes = tamper?.Invoke(relative) ?? File.ReadAllBytes(path);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
    }

    private CatalogueClient Client(FakeHttp handler) => new(new HttpClient(handler), Path.Combine(this.cache, "catalogue")) { RetryDelay = TimeSpan.Zero };

    private string LibraryCache => Path.Combine(this.cache, "segment-library");

    [Fact]
    public async Task OpensTheLibraryAndAsksOnlyForFilesUnderItsOwnAddress()
    {
        FakeHttp http = new(u => this.Serve(u));

        OnlineLibraryLoad load = await OnlineSegmentLibrary.OpenAsync(this.Client(http), IndexUri, this.LibraryCache);

        Assert.NotNull(load.Library);
        Assert.False(load.FromCache);
        Assert.Equal("12592433", Assert.Single(load.Library!.Oses).OsId);
        Assert.All(http.Requests, u => Assert.StartsWith("https://example.test" + LibraryPrefix, u.AbsoluteUri));
        Assert.Equal(2, http.Requests.Count);                                  // the index and the one manifest: no segment file yet
        Assert.True(File.Exists(Path.Combine(this.LibraryCache, "index.json")));
    }

    [Fact]
    public async Task FetchesASegmentOnlyWhenAskedAndKeepsItOnDisk()
    {
        FakeHttp http = new(u => this.Serve(u));
        OnlineSegmentLibrary library = (await OnlineSegmentLibrary.OpenAsync(this.Client(http), IndexUri, this.LibraryCache)).Library!;
        SegmentLibraryManifest m = library.LoadManifest(library.Oses[0]);
        LibraryOption fuel = m.Kinds["Fuel"].Options[0];

        Assert.True(library.Has(fuel));                                        // published, so it can be used
        Assert.Null(library.Get(fuel));                                        // but not fetched yet

        await library.PrepareAsync(new[] { fuel });

        Assert.Equal(this.lib.IdOfKind["Fuel"], Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(library.Get(fuel)!)).ToLowerInvariant());
        int requests = http.Requests.Count;
        await library.PrepareAsync(new[] { fuel });
        Assert.Equal(requests, http.Requests.Count);                           // the second time it comes from the cache
    }

    [Fact]
    public async Task ASegmentThatDoesNotMatchItsChecksumIsRefusedAndNotKept()
    {
        FakeHttp http = new(u => this.Serve(u, rel => rel.StartsWith("segments/", StringComparison.Ordinal) ? new byte[] { 1, 2, 3 } : null));
        OnlineSegmentLibrary library = (await OnlineSegmentLibrary.OpenAsync(this.Client(http), IndexUri, this.LibraryCache)).Library!;
        LibraryOption fuel = library.LoadManifest(library.Oses[0]).Kinds["Fuel"].Options[0];

        InvalidDataException ex = await Assert.ThrowsAsync<InvalidDataException>(() => library.PrepareAsync(new[] { fuel }));

        Assert.Contains("does not match", ex.Message);
        Assert.Null(library.Get(fuel));
    }

    [Fact]
    public async Task UsesTheLastGoodCopyWhenTheSiteDoesNotAnswer()
    {
        _ = await OnlineSegmentLibrary.OpenAsync(this.Client(new FakeHttp(u => this.Serve(u))), IndexUri, this.LibraryCache);

        OnlineLibraryLoad offline = await OnlineSegmentLibrary.OpenAsync(
            this.Client(new FakeHttp(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))), IndexUri, this.LibraryCache);

        Assert.NotNull(offline.Library);
        Assert.True(offline.FromCache);
        Assert.Single(offline.Library!.Oses);
    }

    [Fact]
    public async Task SaysSoWhenTheCatalogueHasNoLibraryYet()
    {
        OnlineLibraryLoad load = await OnlineSegmentLibrary.OpenAsync(
            this.Client(new FakeHttp(_ => new HttpResponseMessage(HttpStatusCode.NotFound))), IndexUri, this.LibraryCache);

        Assert.Null(load.Library);
        Assert.Contains("no segment library yet", load.Problem);
    }

    [Fact]
    public async Task AManifestAtAnotherAddressIsNeverFetched()
    {
        string index = File.ReadAllText(Path.Combine(this.lib.Folder, "index.json")).Replace("os/12592433.json", "https://evil.test/x.json");
        FakeHttp http = new(u => u.AbsolutePath.EndsWith("index.json", StringComparison.Ordinal) && u.Host == "example.test"
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(index) }
            : new HttpResponseMessage(HttpStatusCode.NotFound));

        OnlineLibraryLoad load = await OnlineSegmentLibrary.OpenAsync(this.Client(http), IndexUri, this.LibraryCache);

        Assert.Null(load.Library);
        Assert.DoesNotContain(http.Requests, u => u.Host == "evil.test");
        Assert.False(File.Exists(Path.Combine(this.LibraryCache, "index.json")));   // nothing half-read was kept
    }

    [Fact]
    public async Task AnHttpAddressThatIsNotLoopbackIsRefused()
    {
        FakeHttp http = new(u => this.Serve(u));

        OnlineLibraryLoad load = await OnlineSegmentLibrary.OpenAsync(this.Client(http), new Uri("http://example.test/catalog/index.json"), this.LibraryCache);

        Assert.Null(load.Library);
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task TheWizardBuildsFromTheOnlineLibraryAndFetchesSegmentsOnlyWhenBuilding()
    {
        FakeHttp http = new(u => this.Serve(u));
        CatalogueClient client = this.Client(http);
        BinWizardViewModel vm = new(ct => OnlineSegmentLibrary.OpenAsync(client, IndexUri, this.LibraryCache, ct));
        Assert.True(vm.CanUseOnline);

        await vm.LoadOnlineAsync();
        vm.SelectedOs = vm.Oses[0];
        vm.SelectedEngine = vm.EngineOptions[0];
        vm.SelectedTransmission = vm.TransmissionOptions[0];
        string basePath = Path.Combine(this.cache, "base.bin");
        Directory.CreateDirectory(this.cache);
        byte[] baseImage = (byte[])this.lib.Original.Clone();
        SegmentLibraryManifest m = SegmentLibraryManifest.Parse(File.ReadAllText(Path.Combine(this.lib.Folder, "os", "12592433.json")));
        foreach ((long start, long end) in m.Kinds.Where(k => k.Key != "OS").SelectMany(k => k.Value.Ranges))
        {
            Array.Clear(baseImage, (int)start, (int)(end - start + 1));
        }

        File.WriteAllBytes(basePath, baseImage);
        await vm.LoadBaseAsync(basePath);
        Assert.DoesNotContain(http.Requests, u => u.AbsolutePath.Contains("/segments/"));   // nothing fetched until the build

        await vm.BuildAsync();

        Assert.True(vm.CanSave, vm.Result);
        Assert.Equal(this.lib.Original, vm.Built!.Image);
        Assert.Equal(8, http.Requests.Count(u => u.AbsolutePath.Contains("/segments/")));
    }

    [Fact]
    public async Task ABuildStopsAndSaysSoWhenASegmentCannotBeFetched()
    {
        FakeHttp http = new(u => u.AbsolutePath.Contains("/segments/") ? new HttpResponseMessage(HttpStatusCode.NotFound) : this.Serve(u));
        CatalogueClient client = this.Client(http);
        BinWizardViewModel vm = new(ct => OnlineSegmentLibrary.OpenAsync(client, IndexUri, this.LibraryCache, ct));
        await vm.LoadOnlineAsync();
        vm.SelectedOs = vm.Oses[0];
        vm.SelectedEngine = vm.EngineOptions[0];
        vm.SelectedTransmission = vm.TransmissionOptions[0];
        Directory.CreateDirectory(this.cache);
        string basePath = Path.Combine(this.cache, "base.bin");
        File.WriteAllBytes(basePath, this.lib.Original);
        await vm.LoadBaseAsync(basePath);

        await vm.BuildAsync();

        Assert.Null(vm.Built);
        Assert.False(vm.CanSave);
        Assert.Contains("Nothing was built", vm.Result);
    }

    [Fact]
    public async Task WithTheOnlineCatalogueOffNothingIsOfferedOrContacted()
    {
        BinWizardViewModel vm = new();

        await vm.LoadOnlineAsync();

        Assert.False(vm.CanUseOnline);
        Assert.Empty(vm.Oses);
    }
}
