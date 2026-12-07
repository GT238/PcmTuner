using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tuning.Core.Seeker
{
    /// <summary>What one round of learning from an opened BIN came to.</summary>
    public sealed record TrainResult(int Added, int Improved, int Partners, string? Skipped)
    {
        public bool Changed => this.Added + this.Improved > 0;
    }

    /// <summary>
    /// Lets the Tuner learn on its own: each time a BIN is opened with a definition that works, the code that uses its tables is learned and kept in the user's own
    /// library (never in the files that ship), so a later BIN of the same family, even of an OS no one has made a definition for, gets its tables found.
    /// </summary>
    public static class SignatureTrainer
    {
        /// <summary>The smallest definition worth learning from: a handful of tables says too little about the code.</summary>
        public const int MinimumTables = 50;

        public static string LibraryPath(string folder, int binSize) => Path.Combine(folder, $"learned-{binSize / 1024}KiB.json");

        /// <summary>
        /// Learns from <paramref name="bin"/> and its <paramref name="tables"/>, using the other BINs of the same family (no definition needed for those) to see which
        /// bytes change between OSs, and keeps the result in the learned library for this BIN size in <paramref name="folder"/>.
        /// </summary>
        /// <param name="osId">The BIN's OS ID. An OS already learned from, or already in <paramref name="alreadyKnown"/>, is skipped.</param>
        /// <param name="alreadyKnown">OS IDs the shipped libraries were made from.</param>
        public static TrainResult Train(
            string folder, string osId, byte[] bin, IReadOnlyList<TableDefinition> tables,
            IEnumerable<(string OsId, byte[] Bin)> partners, IEnumerable<string>? alreadyKnown = null)
        {
            if (tables.Count < MinimumTables)
            {
                return new TrainResult(0, 0, 0, "the definition has too few tables to learn from");
            }

            string path = LibraryPath(folder, bin.Length);
            SignatureLibrary library = File.Exists(path) ? SignatureLibrary.Load(path) : new SignatureLibrary
            {
                Platform = $"Learned from your BINs ({bin.Length / 1024} KiB)",
                BinSizes = { bin.Length },
            };

            if (library.LearnedFrom.Contains(osId) || (alreadyKnown?.Contains(osId) ?? false))
            {
                return new TrainResult(0, 0, 0, "this OS has been learned from already");
            }

            List<LearnSample> samples = new() { new LearnSample(osId, bin, tables) };
            HashSet<string> seen = new() { osId };
            foreach ((string id, byte[] other) in partners)
            {
                if (other.Length == bin.Length && seen.Add(id))
                {
                    samples.Add(new LearnSample(id, other, Array.Empty<TableDefinition>()));
                }
            }

            // Learned alone, a signature is exact bytes that will not hold in another OS, so a BIN with no partner teaches nothing yet:
            // it is remembered by the next BIN of the family, which finds it as a partner for its own learning.
            if (samples.Count < 2)
            {
                return new TrainResult(0, 0, 0, "there is no other BIN of this family to compare it with yet");
            }

            LearnResult learned = SignatureLearner.Learn(samples);
            learned.Library.Signatures.RemoveAll(s => s.Support < 2);
            (int added, int improved) = library.MergeFrom(learned.Library);
            library.LearnedFrom.Add(osId);
            library.Source = string.Join(", ", library.LearnedFrom);
            library.Save(path);
            return new TrainResult(added, improved, samples.Count - 1, null);
        }
    }
}
