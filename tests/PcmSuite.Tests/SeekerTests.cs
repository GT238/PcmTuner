using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;
using PcmSuite.Tuning.Core.Seeker;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>Finding a BIN's tables from the code that uses them, with no definition of the BIN's own.</summary>
[Collection("ScratchEnvironment")]
public class SeekerTests
{
    // ── The pattern ──────────────────────────────────────────────────────────────

    [Fact]
    public void Pattern_ReadsWildcardsAndTheAddress_AndWritesThemBack()
    {
        CodePattern p = CodePattern.Parse("24 7c @@ @@ @@ @@ ?? 31 40");

        Assert.Equal(9, p.Length);
        Assert.Equal(2, p.Slot);
        Assert.Equal(4, p.FixedCount);                      // 24 7C 31 40
        Assert.Equal("24 7C @@ @@ @@ @@ ?? 31 40", p.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("24 7C 00 01 E7 20")]                       // no address
    [InlineData("24 @@ @@ @@")]                             // too short an address
    [InlineData("24 @@ 00 @@ @@ @@")]                      // address not together
    [InlineData("24 ZZ @@ @@ @@ @@")]                       // not a byte
    [InlineData("@@ @@ @@ @@ 11 @@ @@ @@ @@")]             // two addresses
    public void Pattern_RejectsWhatIsNotOne(string text) => Assert.Throws<FormatException>(() => CodePattern.Parse(text));

    [Fact]
    public void Pattern_FindsEveryMatch_AndReadsTheAddressFromIt()
    {
        byte[] bin = new byte[64];
        // 24 7C <00 01 E7 20> F8 12 at 10, and the same code with another address at 40
        Put(bin, 10, 0x24, 0x7C, 0x00, 0x01, 0xE7, 0x20, 0xF8, 0x12);
        Put(bin, 40, 0x24, 0x7C, 0x00, 0x02, 0x10, 0x00, 0xF8, 0x12);
        Put(bin, 55, 0x24, 0x7C, 0x00, 0x03, 0x00, 0x00, 0xAA, 0xAA);   // different tail: not a match

        CodePattern p = CodePattern.Parse("24 7C @@ @@ @@ @@ F8 12");
        List<int> found = p.Find(bin);

        Assert.Equal(new[] { 10, 40 }, found);
        Assert.Equal(0x0001E720u, p.AddressAt(bin, 10));
        Assert.Equal(0x00021000u, p.AddressAt(bin, 40));
    }

    [Fact]
    public void Pattern_AWildcardMatchesAnyByte() =>
        Assert.Equal(new[] { 0 }, CodePattern.Parse("11 ?? 33 @@ @@ @@ @@").Find(new byte[] { 0x11, 0x99, 0x33, 0, 0, 0, 0 }));

    // ── The scan ─────────────────────────────────────────────────────────────────

    private static TableSignature Sig(string name, string pattern, int rows = 2, int cols = 2, int bits = 8) => new()
    {
        Name = name, Pattern = pattern, Rows = rows, Columns = cols, ElementBits = bits, Scaling = "X*0.5", Units = "deg",
        XLabels = "1000,2000", YLabels = "10,20",
    };

    [Fact]
    public void Scan_PlacesATableWhereTheCodeSaysItIs()
    {
        byte[] bin = new byte[0x4000];
        Put(bin, 0x100, 0x24, 0x7C, 0x00, 0x00, 0x20, 0x00, 0xF8, 0x12);   // the code loads 0x2000
        bin[0x2000] = 7;

        SeekResult r = SignatureScanner.Scan(bin, new SignatureLibrary { Signatures = { Sig("Spark", "24 7C @@ @@ @@ @@ F8 12") } });

        SeekHit hit = Assert.Single(r.Hits);
        Assert.Equal(0x2000u, hit.Table.Address);
        Assert.Equal("Spark", hit.Table.Name);
        Assert.Equal("X*0.5", hit.Table.ScalingEquation);
        Assert.Equal(new[] { "1000", "2000" }, hit.Table.XLabels);
        Assert.True(hit.Table.XLabelsAreReal);
        Assert.Equal(3.5, hit.Table.GetScaledValue(bin, 0, 0));
        Assert.Equal(1.0, r.Coverage);
    }

    [Fact]
    public void Scan_DoesNotGuessBetweenTwoPlaces_UnlessTheSignatureSaysWhich()
    {
        byte[] bin = new byte[0x4000];
        Put(bin, 0x100, 0x24, 0x7C, 0x00, 0x00, 0x20, 0x00, 0xF8, 0x12);
        Put(bin, 0x200, 0x24, 0x7C, 0x00, 0x00, 0x30, 0x00, 0xF8, 0x12);

        SeekResult guessing = SignatureScanner.Scan(bin, new SignatureLibrary { Signatures = { Sig("T", "24 7C @@ @@ @@ @@ F8 12") } });
        Assert.Empty(guessing.Hits);
        Assert.Equal(SeekMiss.Ambiguous, Assert.Single(guessing.Missed).Why);

        TableSignature second = Sig("T", "24 7C @@ @@ @@ @@ F8 12");
        second.UseHit = 2;
        SeekResult told = SignatureScanner.Scan(bin, new SignatureLibrary { Signatures = { second } });
        Assert.Equal(0x3000u, Assert.Single(told.Hits).Table.Address);
    }

    [Fact]
    public void Scan_OffsetMovesTheAddress_AndATableOutsideTheBinIsRefused()
    {
        byte[] bin = new byte[0x4000];
        Put(bin, 0x100, 0x24, 0x7C, 0x00, 0x00, 0x20, 0x00, 0xF8, 0x12);

        TableSignature shifted = Sig("T", "24 7C @@ @@ @@ @@ F8 12");
        shifted.Offset = 6;
        Assert.Equal(0x2006u, Assert.Single(SignatureScanner.Scan(bin, new SignatureLibrary { Signatures = { shifted } }).Hits).Table.Address);

        byte[] small = new byte[0x1000];
        Put(small, 0x100, 0x24, 0x7C, 0x00, 0x00, 0x20, 0x00, 0xF8, 0x12);   // 0x2000 is past the end
        SeekResult r = SignatureScanner.Scan(small, new SignatureLibrary { Signatures = { Sig("T", "24 7C @@ @@ @@ @@ F8 12") } });
        Assert.Equal(SeekMiss.OutOfRange, Assert.Single(r.Missed).Why);
    }

    [Fact]
    public void Scan_AnAxisKeptInTheBinFollowsTheTable()
    {
        byte[] bin = new byte[0x4000];
        Put(bin, 0x100, 0x24, 0x7C, 0x00, 0x00, 0x20, 0x00, 0xF8, 0x12);
        TableSignature s = Sig("T", "24 7C @@ @@ @@ @@ F8 12");
        s.XLabels = "";
        s.XAxis = new AxisSignature { Delta = -4, Count = 2, ElementBits = 16, Scaling = "X" };

        TableDefinition t = Assert.Single(SignatureScanner.Scan(bin, new SignatureLibrary { Signatures = { s } }).Hits).Table;

        Assert.Equal(0x1FFCu, t.XAxis!.Address);
        Assert.Equal(2, t.XAxis.Count);
    }

    [Fact]
    public void Library_SurvivesBeingSavedAndLoaded()
    {
        SignatureLibrary lib = new() { Platform = "Test", BinSizes = { 524288 }, Signatures = { Sig("T", "24 7C @@ @@ @@ @@ F8 12") } };
        SignatureLibrary back = SignatureLibrary.Parse(lib.ToJson());

        Assert.Equal("Test", back.Platform);
        Assert.Equal("24 7C @@ @@ @@ @@ F8 12", back.Signatures[0].Compiled.ToString());
        Assert.Equal("X*0.5", back.Signatures[0].Scaling);
        Assert.True(back.AppliesTo(new byte[524288]));
        Assert.False(back.AppliesTo(new byte[1048576]));
    }

    [Fact]
    public void Library_AFileWithABrokenSignatureIsLoadedWithoutIt_AndTheProblemIsSaid()
    {
        string folder = Path.Combine(Path.GetTempPath(), "pcmsuite-seek-" + Guid.NewGuid().ToString("N"));
        try
        {
            SignatureLibrary lib = new() { Platform = "Test", Signatures = { Sig("Good", "24 7C @@ @@ @@ @@ F8 12"), Sig("Bad", "24 7C 00") } };
            lib.Save(Path.Combine(folder, "t.json"));
            File.WriteAllText(Path.Combine(folder, "garbage.json"), "{ not json");
            List<string> problems = new();

            List<SignatureLibrary> loaded = SignatureLibrary.LoadFolders(new[] { folder, Path.Combine(folder, "missing") }, problems);

            Assert.Equal("Good", Assert.Single(Assert.Single(loaded).Signatures).Name);
            Assert.Equal(2, problems.Count);
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch { }
        }
    }

    // ── Learning ─────────────────────────────────────────────────────────────────

    /// <summary>A BIN of the same family: the same code with its table address and a jump distance changed, and the tables elsewhere.</summary>
    private static (byte[] Bin, TableDefinition Table) Os(int tableAt, byte jump, int codeAt, int seed)
    {
        byte[] bin = new byte[0x8000];
        new Random(seed).NextBytes(bin);
        for (int i = 0x1000; i < 0x1400; i++)
        {
            bin[i] = 0x00;     // erased gap so the random filler never matches by chance
        }

        // Code, as in a real OS: most of what surrounds the instruction that loads the table's address is the same in every OS of the family.
        byte[] shared = Enumerable.Range(0, 48).Select(i => (byte)(0x90 + i * 3)).ToArray();
        Put(bin, codeAt - 20, shared);
        Put(bin, codeAt, 0x48, 0xE7, 0x60, 0x80, 0x24, 0x7C, 0, 0, (byte)(tableAt >> 8), (byte)tableAt, 0x66, jump, 0x31, 0x40);
        for (int i = 0; i < 16; i++)
        {
            bin[tableAt + i] = (byte)(20 + i);     // the table's numbers (much the same in every OS)
        }

        return (bin, new TableDefinition { Name = "Spark Advance", Address = (uint)tableAt, Rows = 4, Columns = 4, ElementBits = 8, ScalingEquation = "X*0.25", ZUnits = "deg" });
    }

    [Fact]
    public void Learn_ASignatureHoldsInAnOsThatWasNeverSeen()
    {
        (byte[] a, TableDefinition ta) = Os(0x6000, 0x08, 0x2000, 1);
        (byte[] b, _) = Os(0x6200, 0x0C, 0x2400, 2);                     // another OS: the table moved, a jump distance differs
        (byte[] c, _) = Os(0x6420, 0x14, 0x2A00, 3);                     // a third OS, never shown to the learner

        LearnResult learned = SignatureLearner.Learn(new[]
        {
            new LearnSample("A", a, new[] { ta }),
            new LearnSample("B", b, Array.Empty<TableDefinition>()),     // no definition for it: it only shows what changes
        });

        TableSignature sig = Assert.Single(learned.Library.Signatures);
        Assert.Equal(2, sig.Support);
        Assert.DoesNotContain("66", sig.Pattern.Split(' '));             // nothing that differs between the two OSs (the jump) is in it
        Assert.Equal("X*0.25", sig.Scaling);

        SeekResult found = SignatureScanner.Scan(c, learned.Library);
        TableDefinition t = Assert.Single(found.Hits).Table;
        Assert.Equal(0x6420u, t.Address);
        Assert.Equal("Spark Advance", t.Name);
        Assert.Equal(4, t.Rows);
    }

    [Fact]
    public void Learn_ACodeLookingPlaceWithDifferentCodeInTheOtherBin_IsNotTrusted()
    {
        (byte[] a, TableDefinition ta) = Os(0x6000, 0x08, 0x2000, 1);
        byte[] unrelated = new byte[0x8000];
        new Random(77).NextBytes(unrelated);

        LearnResult learned = SignatureLearner.Learn(new[]
        {
            new LearnSample("A", a, new[] { ta }),
            new LearnSample("Z", unrelated, Array.Empty<TableDefinition>()),
        });

        // Learned from A alone (the unrelated BIN confirmed nothing), so it counts as seen once.
        Assert.All(learned.Library.Signatures, s => Assert.Equal(1, s.Support));
    }

    [Fact]
    public void Learn_AListOfAddressesIsDataNotCode()
    {
        // 0x6000 appears only inside a list of addresses (a pointer table), never as an operand next to an opcode.
        byte[] bin = new byte[0x8000];
        Put(bin, 0x3000, 0, 1, 0x50, 0, 0, 1, 0x60, 0, 0, 1, 0x70, 0);
        bin[0x6000] = 1;
        TableDefinition t = new() { Name = "Pointed", Address = 0x6000, Rows = 2, Columns = 2, ElementBits = 8 };

        LearnResult learned = SignatureLearner.Learn(new[] { new LearnSample("A", bin, new[] { t }) });

        Assert.Empty(learned.Library.Signatures);
        Assert.Contains("Pointed", learned.NotLearned);
    }

    [Fact]
    public void Key_IgnoresWhatAuthorsDifferOn()
    {
        Assert.Equal(SignatureLearner.Key("Spark Advance"), SignatureLearner.Key("[1A2B]  spark_advance"));
        Assert.Equal(SignatureLearner.Key("Spark Advance"), SignatureLearner.Key("B0102 - Spark  Advance"));
    }

    // ── In the Tuner ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Tuner_CreatesADefinitionFromTheOpenBin_AndRefusesABinOfAnotherFamily()
    {
        string scratch = Path.Combine(Path.GetTempPath(), "pcmsuite-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        string? oldData = Environment.GetEnvironmentVariable("PCMSUITE_DATA");
        string? oldDocs = Environment.GetEnvironmentVariable("PCMSUITE_DOCS");
        Environment.SetEnvironmentVariable("PCMSUITE_DATA", scratch);
        Environment.SetEnvironmentVariable("PCMSUITE_DOCS", scratch);
        try
        {
            (byte[] a, TableDefinition ta) = Os(0x6000, 0x08, 0x2000, 1);
            (byte[] b, _) = Os(0x6200, 0x0C, 0x2400, 2);
            LearnResult learned = SignatureLearner.Learn(new[] { new LearnSample("A", a, new[] { ta }), new LearnSample("B", b, Array.Empty<TableDefinition>()) });
            learned.Library.Platform = "Test family";
            learned.Library.Save(Path.Combine(TuneViewModel.SignatureFolders[1], "test.json"));

            (byte[] c, _) = Os(0x6420, 0x14, 0x2A00, 3);
            string binPath = Path.Combine(scratch, "c.bin");
            await File.WriteAllBytesAsync(binPath, c);
            TuneViewModel tune = new();
            await tune.OpenBinAsync(binPath);
            Assert.True(tune.IsBinOnly);

            SeekResult? result = await tune.SeekTablesAsync();
            Assert.NotNull(result);
            Assert.Equal(1, tune.ApplySeek(result!));
            Assert.False(tune.IsBinOnly);
            Assert.Equal("Spark Advance", tune.TableNameAt(0x6420));

            // A BIN that is not of the family: nothing is added and it says why.
            byte[] other = new byte[0x8000];
            new Random(5).NextBytes(other);
            string otherPath = Path.Combine(scratch, "other.bin");
            await File.WriteAllBytesAsync(otherPath, other);
            TuneViewModel tune2 = new();
            await tune2.OpenBinAsync(otherPath);
            SeekResult? none = await tune2.SeekTablesAsync();
            Assert.NotNull(none);
            Assert.Equal(0, tune2.ApplySeek(none!));
            Assert.Contains("does not look like", tune2.Status);
            Assert.True(tune2.IsBinOnly);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PCMSUITE_DATA", oldData);
            Environment.SetEnvironmentVariable("PCMSUITE_DOCS", oldDocs);
            try { Directory.Delete(scratch, true); } catch { }
        }
    }

    // ── The libraries that ship with the Tuner, on real BINs ─────────────────────

    private static SignatureLibrary Shipped(string file) =>
        SignatureLibrary.Load(Path.Combine(TestData.Root, "src", "PcmSuite.Tuning.Views", "Data", "Signatures", file));

    [RealBinFact("Impala_LS2_P1_Modified_v3.bin")]
    public void ShippedP01Library_FindsTheTablesOfARealP01Bin_AndIsTheOneChosenForIt()
    {
        byte[] bin = File.ReadAllBytes(TestData.Bin("Impala_LS2_P1_Modified_v3.bin")!);

        SeekResult p01 = SignatureScanner.Scan(bin, Shipped("p01.json"));
        Assert.True(p01.Coverage > 0.9, $"P01 library placed only {p01.Hits.Count} of {p01.Library.Signatures.Count}");
        Assert.All(p01.Hits, h => Assert.True(h.Table.Extent().End <= bin.Length));

        // P01 and P59 share much of their code, so the family is chosen by the size of the BIN, and the 1 MiB library is not tried on a 512 KiB BIN.
        Assert.False(Shipped("p59.json").AppliesTo(bin));
        SeekResult best = SignatureScanner.ScanBest(bin, new[] { Shipped("p59.json"), Shipped("p01.json") })!;
        Assert.StartsWith("P01", best.Library.Platform);
    }

    [Fact]
    public void ShippedLibraries_AreAllValid()
    {
        foreach (string file in new[] { "p01.json", "p59.json" })
        {
            string path = Path.Combine(TestData.Root, "src", "PcmSuite.Tuning.Views", "Data", "Signatures", file);
            SignatureLibrary lib = SignatureLibrary.Load(path);
            Assert.NotEmpty(lib.Platform);
            Assert.True(lib.Signatures.Count > 500, file);
            Assert.All(lib.Signatures, s =>
            {
                Assert.NotEmpty(s.Name);
                Assert.True(s.Compiled.FixedCount >= 5, s.Name + ": " + s.Pattern);
                Assert.True(s.Support >= 2, s.Name);
            });
        }
    }

    private static void Put(byte[] bin, int at, params byte[] bytes) => bytes.CopyTo(bin, at);
}
