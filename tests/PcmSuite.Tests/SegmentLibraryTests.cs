using PcmSuite.Tuning.Core.Catalogue;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>
/// Reading the Tuning Files segment library (its spec/SEGMENTS.md section 10). The manifest used here is a copy of the catalogue's own example,
/// spec/examples/library-os-12587603.json: when the catalogue changes the format, that copy changes and these tests say what broke.
/// </summary>
public class SegmentLibraryTests
{
    private static string Example() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "library-os-12587603.json"));

    private static SegmentLibraryManifest Load() => SegmentLibraryManifest.Parse(Example());

    [Fact]
    public void ReadsTheExampleManifest()
    {
        SegmentLibraryManifest m = Load();

        Assert.Equal("12587603", m.OsId);
        Assert.Equal(1048576, m.ImageSize);
        Assert.Equal(19, m.StockReads);
        Assert.Equal("thin", m.Rating);
        Assert.False(m.Offered);
        Assert.Contains("P59", m.Families);
        Assert.Equal(8, m.Kinds.Count);
        Assert.True(m.Kinds["EngineCal"].Choice);
        Assert.True(m.Kinds["TransCal"].Choice);
        Assert.False(m.Kinds["Fuel"].Choice);
        Assert.Equal(14, m.Kinds["EngineCal"].Options.Count);
        Assert.Equal(new[] { (32768L, 90831L) }, m.Kinds["EngineCal"].Ranges);
        Assert.Equal(new[] { (0L, 16383L), (131072L, 1048573L) }, m.Kinds["OS"].Ranges);
        Assert.Equal(new[] { (16384L, 32767L), (131040L, 131071L), (1048574L, 1048575L) }, m.OutsideSegments);
        Assert.Equal(19, m.Compositions.Sum(c => c.Reads));
    }

    [Fact]
    public void AnOptionCarriesWhatThePersonNeedsToChoose()
    {
        LibraryOption option = Load().Kinds["EngineCal"].Options.Single(o => o.PartNumber == "12587685");

        Assert.Equal("00C012A5", option.PartNumberHex);
        Assert.Equal("C9BB", option.Cvn);
        Assert.Equal("5.3L", option.Label);
        Assert.Equal(3, option.Reads);
        Assert.Equal("match", option.GmRecord);
        Assert.Equal($"segments/{option.Id}.bin", option.File);
        Assert.False(option.Available);
    }

    [Fact]
    public void EveryCompositionUsesOnlySegmentsTheManifestLists()
    {
        SegmentLibraryManifest m = Load();

        foreach (LibraryComposition c in m.Compositions)
        {
            foreach (KeyValuePair<string, string> s in c.Segments)
            {
                Assert.Contains(m.Kinds[s.Key].Options, o => o.Id == s.Value);
            }
        }
    }

    [Fact]
    public void AManifestFromANewerFormatIsRefusedNotGuessedAt()
    {
        string newer = Example().Replace("\"format_version\": 1", "\"format_version\": 2");

        SegmentLibraryFormatException ex = Assert.Throws<SegmentLibraryFormatException>(() => SegmentLibraryManifest.Parse(newer));

        Assert.Contains("Update PcmTuner", ex.Message);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{\"format\": \"something-else\", \"format_version\": 1, \"os_id\": \"1\"}")]
    [InlineData("[]")]
    [InlineData("{\"format\": \"tuning-files-segment-library\", \"format_version\": 1}")]
    public void ThingsThatAreNotManifestsAreRefused(string text)
    {
        Assert.Throws<SegmentLibraryFormatException>(() => SegmentLibraryManifest.Parse(text));
    }

    [Fact]
    public void AProposalForAPairSeenTogetherIsThatRead()
    {
        SegmentLibraryManifest m = Load();
        LibraryComposition read = m.Compositions.First(c => c.Segments.ContainsKey("EngineCal") && c.Segments.ContainsKey("TransCal"));

        LibraryProposal p = m.Propose(new Dictionary<string, string> { ["EngineCal"] = read.Segments["EngineCal"], ["TransCal"] = read.Segments["TransCal"] });

        Assert.True(p.SeenTogether);
        Assert.Empty(p.Unfilled);
        Assert.Equal(m.Kinds.Count, p.Segments.Count);
        Assert.Equal(read.Segments["EngineCal"], p.Segments["EngineCal"]);
        Assert.Equal(read.Segments["TransCal"], p.Segments["TransCal"]);
        // the companions are ones that really were seen with this pair
        Assert.Contains(m.Compositions, c => c.Segments["Fuel"] == p.Segments["Fuel"] && c.Segments["EngineCal"] == p.Segments["EngineCal"]);
    }

    [Fact]
    public void AProposalForAPairNeverSeenTogetherSaysSoAndStillFillsTheRest()
    {
        SegmentLibraryManifest m = Load();
        LibraryComposition a = m.Compositions[0];
        LibraryComposition other = m.Compositions.First(c => c.Segments["EngineCal"] != a.Segments["EngineCal"]
            && !m.Compositions.Any(x => x.Segments["EngineCal"] == a.Segments["EngineCal"] && x.Segments["TransCal"] == c.Segments["TransCal"]));

        LibraryProposal p = m.Propose(new Dictionary<string, string> { ["EngineCal"] = a.Segments["EngineCal"], ["TransCal"] = other.Segments["TransCal"] });

        Assert.False(p.SeenTogether);
        Assert.Empty(p.Unfilled);
        Assert.Equal(a.Segments["EngineCal"], p.Segments["EngineCal"]);
        Assert.Equal(other.Segments["TransCal"], p.Segments["TransCal"]);
        Assert.Equal(m.Kinds.Count, p.Segments.Count);
    }

    [Fact]
    public void ASegmentTheLibraryNeverSawIsKeptAndTheRestComesFromAllReads()
    {
        SegmentLibraryManifest m = Load();

        LibraryProposal p = m.Propose(new Dictionary<string, string> { ["EngineCal"] = new string('0', 64) });

        Assert.False(p.SeenTogether);
        // no read holds the pick, so the other kinds are suggested from all reads; the pick itself is kept
        Assert.Equal(new string('0', 64), p.Segments["EngineCal"]);
    }
}
