using System.Security.Cryptography;
using System.Text.Json.Nodes;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Catalogue;
using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>
/// Building a BIN from library segments on a real image: PCM Hammer's P59 test file (OS 12592433). The segments are cut from that file at the
/// catalogue's addresses, so putting them back into a copy with its calibration wiped must give the file again, byte for byte.
/// </summary>
public class BinBuilderTests
{
    private sealed class MapSource : ISegmentSource
    {
        public Dictionary<string, byte[]> Files { get; } = new();

        public byte[]? Get(LibraryOption option) => this.Files.TryGetValue(option.Id, out byte[]? b) ? b : null;
    }

    private static byte[] Image() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "PcmHammerTestData", "P59_1024KiB_12592433.bin"));

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    /// <summary>The catalogue's example manifest for the test file's OS, with each kind's options replaced by the segment cut from <paramref name="image"/>.</summary>
    private static (SegmentLibraryManifest Manifest, MapSource Source, Dictionary<string, string> Chosen) Library(byte[] image)
    {
        JsonObject root = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "library-os-12592433.json")))!.AsObject();
        MapSource source = new();
        Dictionary<string, string> chosen = new();
        foreach (KeyValuePair<string, JsonNode?> kind in root["kinds"]!.AsObject())
        {
            JsonArray ranges = kind.Value!["ranges"]!.AsArray();
            byte[] bytes = ranges.SelectMany(r => image.Skip(r![0]!.GetValue<int>()).Take(r[1]!.GetValue<int>() - r[0]!.GetValue<int>() + 1)).ToArray();
            string id = Hash(bytes);
            source.Files[id] = bytes;
            chosen[kind.Key] = id;
            kind.Value!["options"] = new JsonArray(new JsonObject
            {
                ["id"] = id, ["part_number"] = "1", ["part_number_hex"] = "00000001", ["cvn"] = "0000", ["gm_record"] = "match",
                ["length"] = bytes.Length, ["reads"] = 1, ["file"] = $"segments/{id}.bin", ["available"] = true,
            });
        }

        return (SegmentLibraryManifest.Parse(root.ToJsonString()), source, chosen);
    }

    /// <summary>A copy of the image with every segment range zeroed: what is left is the bytes outside the segments.</summary>
    private static byte[] Wiped(byte[] image, SegmentLibraryManifest m)
    {
        byte[] copy = (byte[])image.Clone();
        foreach ((long start, long end) in m.Kinds.Values.SelectMany(k => k.Ranges))
        {
            Array.Clear(copy, (int)start, (int)(end - start + 1));
        }

        return copy;
    }

    [Fact]
    public void AllTheSegmentsBackIntoTheirOwnFileGiveTheFileBack()
    {
        byte[] original = Image();
        (SegmentLibraryManifest m, MapSource source, Dictionary<string, string> chosen) = Library(original);

        // The base must still say which system it runs, so the OS is kept from it and everything else is rebuilt from the library.
        Dictionary<string, string> withoutOs = chosen.Where(c => c.Key != "OS").ToDictionary(c => c.Key, c => c.Value);
        byte[] baseImage = (byte[])original.Clone();
        foreach ((long start, long end) in m.Kinds.Where(k => k.Key != "OS").SelectMany(k => k.Value.Ranges))
        {
            Array.Clear(baseImage, (int)start, (int)(end - start + 1));
        }

        BuiltBin built = BinBuilder.Build(m, baseImage, withoutOs, source, GmCvnReference.Default);

        Assert.Equal(original, built.Image);
        Assert.True(built.Checksums.Valid, built.Checksums.Details);
        Assert.Equal("12592433", built.BaseOsId);
        Assert.Contains("OS", built.Kept);
        Assert.Equal(7, built.Placed.Count);
    }

    [Fact]
    public void AnImageThatDoesNotCheckOutIsReportedNotFixed()
    {
        byte[] original = Image();
        byte[] altered = (byte[])original.Clone();
        altered[40000] ^= 0xFF;                                                // a byte inside the engine calibration, checksum untouched
        (SegmentLibraryManifest m, MapSource source, Dictionary<string, string> chosen) = Library(altered);
        chosen.Remove("OS");

        BuiltBin built = BinBuilder.Build(m, original, chosen, source, GmCvnReference.Default);

        Assert.False(built.Checksums.Valid);
        Assert.Equal(altered[40000], built.Image[40000]);                      // it was not quietly corrected
    }

    [Fact]
    public void ABaseThatRunsAnotherSystemIsRefused()
    {
        byte[] original = Image();
        (SegmentLibraryManifest m, MapSource source, Dictionary<string, string> chosen) = Library(original);
        byte[] other = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "PcmHammerTestData", "P01_512KiB_12221588.bin"));

        Assert.Throws<SegmentAssemblyException>(() => BinBuilder.Build(m, other, chosen, source, GmCvnReference.Default));
    }

    [Fact]
    public void ABaseWhoseSystemCannotBeIdentifiedIsRefused()
    {
        byte[] original = Image();
        (SegmentLibraryManifest m, MapSource source, Dictionary<string, string> chosen) = Library(original);

        SegmentAssemblyException ex = Assert.Throws<SegmentAssemblyException>(
            () => BinBuilder.Build(m, new byte[original.Length], chosen, source, GmCvnReference.Default));

        Assert.Contains("could not be identified", ex.Message);
    }
}
