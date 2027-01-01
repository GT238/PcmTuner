using System.Security.Cryptography;
using System.Text.Json;
using PcmSuite.Tuning.Core.Catalogue;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>
/// Putting library segments into a base image. The manifest and the segments are made up here (small layout, known bytes), so what is
/// checked is exactly where bytes go and what is refused, not any real calibration.
/// </summary>
public class SegmentAssemblerTests
{
    private const int Size = 1024;

    // OS (two ranges, like a real image), EngineCal, Fuel. Gaps between them (16-31, 100-109, 1020-1023) belong to the car.
    private static readonly (string Kind, (int, int)[] Ranges)[] Layout =
    {
        ("OS", new[] { (0, 15), (32, 99) }),
        ("EngineCal", new[] { (110, 209) }),
        ("Fuel", new[] { (210, 299) }),
    };

    private sealed class MapSource : ISegmentSource
    {
        private readonly Dictionary<string, byte[]> files = new();

        public void Add(string id, byte[] bytes) => this.files[id] = bytes;

        public byte[]? Get(LibraryOption option) => this.files.TryGetValue(option.Id, out byte[]? b) ? b : null;
    }

    private static byte[] Filled(int length, byte value)
    {
        byte[] b = new byte[length];
        Array.Fill(b, value);
        return b;
    }

    private static string Id(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    /// <summary>A manifest whose kinds each list the given segments (kind, bytes). Lengths come from the layout.</summary>
    private static SegmentLibraryManifest Manifest(params (string Kind, byte[] Bytes)[] segments)
    {
        Dictionary<string, object> kinds = new();
        foreach ((string kind, (int, int)[] ranges) in Layout)
        {
            kinds[kind] = new
            {
                choice = kind == "EngineCal",
                ranges = ranges.Select(r => new[] { r.Item1, r.Item2 }),
                options = segments.Where(s => s.Kind == kind).Select(s => new
                {
                    id = Id(s.Bytes), part_number = "1", part_number_hex = "00000001", cvn = "0000", gm_record = "match",
                    length = s.Bytes.Length, reads = 1, file = $"segments/{Id(s.Bytes)}.bin", available = true,
                }),
            };
        }

        string json = JsonSerializer.Serialize(new
        {
            format = "tuning-files-segment-library", format_version = 1, os_id = "99999999", families = new[] { "P59" },
            image_size = Size, rating = "well seeded", offered = true, stock_reads = 5, donors = 3, kinds,
            outside_segments = new[] { new[] { 16, 31 }, new[] { 100, 109 }, new[] { 300, 1023 } },
            stock_compositions = Array.Empty<object>(),
        });
        return SegmentLibraryManifest.Parse(json);
    }

    private static byte[] Base() => Filled(Size, 0xAA);

    [Fact]
    public void PlacesSegmentsAtTheirRangesAndLeavesEverythingElseAlone()
    {
        byte[] os = Filled(16 + 68, 0x01);      // 0-15 and 32-99
        byte[] engine = Filled(100, 0x02);
        byte[] fuel = Filled(90, 0x03);
        SegmentLibraryManifest m = Manifest(("OS", os), ("EngineCal", engine), ("Fuel", fuel));
        MapSource source = new();
        source.Add(Id(os), os);
        source.Add(Id(engine), engine);
        source.Add(Id(fuel), fuel);
        byte[] baseImage = Base();

        AssemblyResult r = SegmentAssembler.Assemble(m, baseImage, new Dictionary<string, string>
        {
            ["OS"] = Id(os), ["EngineCal"] = Id(engine), ["Fuel"] = Id(fuel),
        }, source);

        Assert.All(r.Image.Take(16), b => Assert.Equal(0x01, b));
        Assert.All(r.Image.Skip(16).Take(16), b => Assert.Equal(0xAA, b));     // the car's own bytes between the OS ranges
        Assert.All(r.Image.Skip(32).Take(68), b => Assert.Equal(0x01, b));
        Assert.All(r.Image.Skip(100).Take(10), b => Assert.Equal(0xAA, b));
        Assert.All(r.Image.Skip(110).Take(100), b => Assert.Equal(0x02, b));
        Assert.All(r.Image.Skip(210).Take(90), b => Assert.Equal(0x03, b));
        Assert.All(r.Image.Skip(300), b => Assert.Equal(0xAA, b));
        Assert.Equal(new[] { "OS", "EngineCal", "Fuel" }, r.Placed);
        Assert.Empty(r.Kept);
        Assert.All(baseImage, b => Assert.Equal(0xAA, b));                     // the base itself is never changed
    }

    [Fact]
    public void AKindThatIsNotChosenKeepsTheBasesOwnBytes()
    {
        byte[] engine = Filled(100, 0x02);
        SegmentLibraryManifest m = Manifest(("EngineCal", engine), ("Fuel", Filled(90, 0x03)));
        MapSource source = new();
        source.Add(Id(engine), engine);

        AssemblyResult r = SegmentAssembler.Assemble(m, Base(), new Dictionary<string, string> { ["EngineCal"] = Id(engine) }, source);

        Assert.All(r.Image.Skip(210).Take(90), b => Assert.Equal(0xAA, b));
        Assert.Equal(new[] { "EngineCal" }, r.Placed);
        Assert.Contains("Fuel", r.Kept);
    }

    [Fact]
    public void RefusesBytesThatAreNotTheFileTheLibraryLists()
    {
        byte[] engine = Filled(100, 0x02);
        SegmentLibraryManifest m = Manifest(("EngineCal", engine));
        MapSource source = new();
        byte[] damaged = Filled(100, 0x02);
        damaged[50] = 0x99;
        source.Add(Id(engine), damaged);

        SegmentAssemblyException ex = Assert.Throws<SegmentAssemblyException>(
            () => SegmentAssembler.Assemble(m, Base(), new Dictionary<string, string> { ["EngineCal"] = Id(engine) }, source));

        Assert.Contains("checksum differs", ex.Message);
    }

    [Fact]
    public void RefusesASegmentThatIsNotAvailable()
    {
        byte[] engine = Filled(100, 0x02);
        SegmentLibraryManifest m = Manifest(("EngineCal", engine));

        SegmentAssemblyException ex = Assert.Throws<SegmentAssemblyException>(
            () => SegmentAssembler.Assemble(m, Base(), new Dictionary<string, string> { ["EngineCal"] = Id(engine) }, new MapSource()));

        Assert.Contains("not available", ex.Message);
    }

    [Fact]
    public void RefusesABaseImageOfTheWrongSize()
    {
        byte[] engine = Filled(100, 0x02);
        SegmentLibraryManifest m = Manifest(("EngineCal", engine));
        MapSource source = new();
        source.Add(Id(engine), engine);

        Assert.Throws<SegmentAssemblyException>(
            () => SegmentAssembler.Assemble(m, new byte[Size / 2], new Dictionary<string, string> { ["EngineCal"] = Id(engine) }, source));
    }

    [Fact]
    public void RefusesAnUnknownKindAndAnUnknownSegment()
    {
        byte[] engine = Filled(100, 0x02);
        SegmentLibraryManifest m = Manifest(("EngineCal", engine));
        MapSource source = new();
        source.Add(Id(engine), engine);

        Assert.Throws<SegmentAssemblyException>(
            () => SegmentAssembler.Assemble(m, Base(), new Dictionary<string, string> { ["Nonsense"] = Id(engine) }, source));
        Assert.Throws<SegmentAssemblyException>(
            () => SegmentAssembler.Assemble(m, Base(), new Dictionary<string, string> { ["EngineCal"] = new string('0', 64) }, source));
    }

    [Fact]
    public void NothingIsWrittenWhenALaterSegmentFails()
    {
        byte[] engine = Filled(100, 0x02);
        byte[] fuel = Filled(90, 0x03);
        SegmentLibraryManifest m = Manifest(("EngineCal", engine), ("Fuel", fuel));
        MapSource source = new();
        source.Add(Id(engine), engine);                                        // Fuel is missing

        Assert.Throws<SegmentAssemblyException>(() => SegmentAssembler.Assemble(
            m, Base(), new Dictionary<string, string> { ["EngineCal"] = Id(engine), ["Fuel"] = Id(fuel) }, source));
    }
}
