using PcmSuite.Tuning.Core.Models;
using PcmSuite.Tuning.Core.Seeker;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>The Tuner learning, on its own, how to find tables from the BINs it is given.</summary>
public class SignatureTrainerTests
{
    private const int Tables = 60;

    /// <summary>
    /// A BIN of one OS of a made-up family: <see cref="Tables"/> tables, each loaded by an instruction in a stretch of code that is the same in every OS
    /// of the family. Between OSs the tables move (by <paramref name="shift"/>) and so does the code; the bytes of the code itself stay.
    /// </summary>
    private static (byte[] Bin, List<TableDefinition> Tables) Os(int shift, int seed)
    {
        byte[] bin = new byte[0x20000];
        new Random(seed).NextBytes(bin);
        List<TableDefinition> tables = new();
        for (int i = 0; i < Tables; i++)
        {
            int table = 0x8000 + shift + i * 0x40;
            int code = 0x2000 + shift * 2 + i * 0x60;
            byte[] shared = new byte[44];
            new Random(1000 + i).NextBytes(shared);            // this table's code: the same bytes in every OS
            shared.CopyTo(bin, code - 20);
            new byte[] { 0x24, 0x7C, 0, (byte)(table >> 16), (byte)(table >> 8), (byte)table }.CopyTo(bin, code);
            for (int k = 0; k < 16; k++)
            {
                bin[table + k] = (byte)(10 + i + k);          // the table's numbers, much the same in every OS
            }

            tables.Add(new TableDefinition { Name = "Table " + i, Address = (uint)table, Rows = 4, Columns = 4, ElementBits = 8, ScalingEquation = "X*2" });
        }

        return (bin, tables);
    }

    private static string Scratch() => Path.Combine(Path.GetTempPath(), "pcmsuite-train-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Train_LearnsFromABinAndItsFamily_AndALaterOsOfTheFamilyGetsItsTablesFound()
    {
        string folder = Scratch();
        try
        {
            (byte[] a, List<TableDefinition> tablesA) = Os(0, 1);
            (byte[] b, _) = Os(0x300, 2);
            (byte[] c, _) = Os(0x500, 3);                       // an OS the Tuner has never seen

            TrainResult r = SignatureTrainer.Train(folder, "10000001", a, tablesA, new[] { ("10000002", b) });

            Assert.Equal(Tables, r.Added);
            Assert.Equal(1, r.Partners);
            SignatureLibrary learned = SignatureLibrary.Load(SignatureTrainer.LibraryPath(folder, a.Length));
            Assert.Equal(new[] { "10000001" }, learned.LearnedFrom);
            Assert.All(learned.Signatures, s => Assert.Equal(2, s.Support));
            Assert.False(File.Exists(SignatureTrainer.LibraryPath(folder, a.Length) + ".tmp"));

            SeekResult found = SignatureScanner.Scan(c, learned);
            Assert.Equal(Tables, found.Hits.Count);
            Assert.All(found.Hits, h => Assert.Equal((uint)(0x8000 + 0x500 + int.Parse(h.Table.Name[6..]) * 0x40), h.Table.Address));
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch { }
        }
    }

    [Fact]
    public void Train_AnOsIsLearnedFromOnce_AndWhatIsAlreadyKnownIsLeftAlone()
    {
        string folder = Scratch();
        try
        {
            (byte[] a, List<TableDefinition> tablesA) = Os(0, 1);
            (byte[] b, _) = Os(0x300, 2);
            var partners = new[] { ("10000002", b) };

            Assert.True(SignatureTrainer.Train(folder, "10000001", a, tablesA, partners).Changed);
            TrainResult again = SignatureTrainer.Train(folder, "10000001", a, tablesA, partners);
            Assert.False(again.Changed);
            Assert.Contains("already", again.Skipped);

            Assert.Contains("already", SignatureTrainer.Train(Scratch(), "10000001", a, tablesA, partners, new[] { "10000001" }).Skipped);
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch { }
        }
    }

    [Fact]
    public void Train_WithNoOtherBinOfTheFamily_WritesNothing_AndLearnsWhenOneTurnsUp()
    {
        string folder = Scratch();
        try
        {
            (byte[] a, List<TableDefinition> tablesA) = Os(0, 1);

            TrainResult alone = SignatureTrainer.Train(folder, "10000001", a, tablesA, Array.Empty<(string, byte[])>());
            Assert.Contains("no other BIN", alone.Skipped);
            Assert.False(File.Exists(SignatureTrainer.LibraryPath(folder, a.Length)));   // so the same BIN is tried again later

            (byte[] b, _) = Os(0x300, 2);
            Assert.True(SignatureTrainer.Train(folder, "10000001", a, tablesA, new[] { ("10000002", b) }).Changed);
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch { }
        }
    }

    [Fact]
    public void Train_AThinDefinitionIsNotLearnedFrom_AndABinOfAnotherSizeIsNotAPartner()
    {
        string folder = Scratch();
        try
        {
            (byte[] a, List<TableDefinition> tablesA) = Os(0, 1);
            (byte[] b, _) = Os(0x300, 2);

            Assert.Contains("too few", SignatureTrainer.Train(folder, "1", a, tablesA.Take(10).ToList(), new[] { ("2", b) }).Skipped);
            Assert.Contains("no other BIN", SignatureTrainer.Train(folder, "1", a, tablesA, new[] { ("2", new byte[0x10000]) }).Skipped);
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch { }
        }
    }

    [Fact]
    public void Train_EachNewOsMakesTheLibraryBetter_NeverWorse()
    {
        string folder = Scratch();
        try
        {
            (byte[] a, List<TableDefinition> tablesA) = Os(0, 1);
            (byte[] b, List<TableDefinition> tablesB) = Os(0x300, 2);
            (byte[] c, _) = Os(0x500, 3);

            SignatureTrainer.Train(folder, "1", a, tablesA, new[] { ("2", b) });
            SignatureLibrary first = SignatureLibrary.Load(SignatureTrainer.LibraryPath(folder, a.Length));

            TrainResult second = SignatureTrainer.Train(folder, "2", b, tablesB, new[] { ("1", a), ("3", c) });
            SignatureLibrary after = SignatureLibrary.Load(SignatureTrainer.LibraryPath(folder, a.Length));

            Assert.True(second.Improved > 0);                                        // seen in three OSs now, not two
            Assert.All(after.Signatures, s => Assert.Equal(3, s.Support));
            Assert.Equal(first.Signatures.Count, after.Signatures.Count);
            Assert.Equal(new[] { "1", "2" }, after.LearnedFrom);
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch { }
        }
    }

    [Fact]
    public void Merge_TakesNewTablesAndBetterSupportedSignatures_ButKeepsWhatIsAsGood()
    {
        TableSignature S(string name, string pattern, int support) => new() { Name = name, Pattern = pattern, Support = support };
        SignatureLibrary mine = new() { Signatures = { S("A", "24 7C @@ @@ @@ @@ 11", 2), S("B", "24 7C @@ @@ @@ @@ 22", 3) } };
        SignatureLibrary other = new()
        {
            Signatures = { S("a", "24 7C @@ @@ @@ @@ 99", 4), S("B", "24 7C @@ @@ @@ @@ 98", 3), S("C", "24 7C @@ @@ @@ @@ 33", 2) },
            LearnedFrom = { "X" },
        };

        (int added, int improved) = mine.MergeFrom(other);

        Assert.Equal((1, 1), (added, improved));
        Assert.Equal("24 7C @@ @@ @@ @@ 99", mine.Signatures.First(s => s.Name.ToLower() == "a").Pattern);   // names match however they are written
        Assert.Equal("24 7C @@ @@ @@ @@ 22", mine.Signatures.First(s => s.Name == "B").Pattern);             // equal support: unchanged
        Assert.Contains("X", mine.LearnedFrom);
    }
}
