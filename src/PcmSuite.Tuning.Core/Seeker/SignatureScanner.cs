using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tuning.Core.Seeker
{
    /// <summary>A table the scan placed, and the signature that placed it.</summary>
    public sealed record SeekHit(TableDefinition Table, TableSignature Signature, int CodeAt);

    /// <summary>Why a signature placed nothing.</summary>
    public enum SeekMiss
    {
        /// <summary>The code it looks for is not in this BIN.</summary>
        NotFound,

        /// <summary>The code is there more than once and the signature does not say which is right, so it is not guessed.</summary>
        Ambiguous,

        /// <summary>The code is there but the address it holds is not a place a table of that size can be.</summary>
        OutOfRange,
    }

    public sealed record SeekMissed(TableSignature Signature, SeekMiss Why);

    /// <summary>What a scan of one BIN with one library found.</summary>
    public sealed class SeekResult
    {
        public SeekResult(SignatureLibrary library, IReadOnlyList<SeekHit> hits, IReadOnlyList<SeekMissed> missed)
        {
            this.Library = library;
            this.Hits = hits;
            this.Missed = missed;
        }

        public SignatureLibrary Library { get; }

        public IReadOnlyList<SeekHit> Hits { get; }

        public IReadOnlyList<SeekMissed> Missed { get; }

        /// <summary>The share of the library's signatures that placed a table. A BIN of the library's own family scores high.</summary>
        public double Coverage => this.Library.Signatures.Count == 0 ? 0 : (double)this.Hits.Count / this.Library.Signatures.Count;

        public int Count(SeekMiss why) => this.Missed.Count(m => m.Why == why);
    }

    /// <summary>Finds the tables of a BIN from the code that uses them, with no definition of the BIN's own.</summary>
    public static class SignatureScanner
    {
        public static SeekResult Scan(byte[] bin, SignatureLibrary library, Func<bool>? cancelled = null)
        {
            List<SeekHit> hits = new();
            List<SeekMissed> missed = new();
            foreach (TableSignature sig in library.Signatures)
            {
                if (cancelled?.Invoke() == true)
                {
                    break;
                }

                CodePattern pattern = sig.Compiled;
                List<int> matches = pattern.Find(bin);
                if (matches.Count == 0)
                {
                    missed.Add(new SeekMissed(sig, SeekMiss.NotFound));
                    continue;
                }

                int chosen;
                if (sig.UseHit > 0)
                {
                    if (sig.UseHit > matches.Count)
                    {
                        missed.Add(new SeekMissed(sig, SeekMiss.NotFound));
                        continue;
                    }

                    chosen = matches[sig.UseHit - 1];
                }
                else if (matches.Count == 1)
                {
                    chosen = matches[0];
                }
                else
                {
                    missed.Add(new SeekMissed(sig, SeekMiss.Ambiguous));
                    continue;
                }

                long address = (long)pattern.AddressAt(bin, chosen) + sig.Offset;
                TableDefinition table = Build(sig, address);
                (int start, int end) = table.Extent();
                if (address < 0 || start < 0 || end > bin.Length)
                {
                    missed.Add(new SeekMissed(sig, SeekMiss.OutOfRange));
                    continue;
                }

                hits.Add(new SeekHit(table, sig, chosen));
            }

            return new SeekResult(library, hits, missed);
        }

        /// <summary>Scans with every library that applies to the BIN and returns the one that placed the most tables (null when none applies).</summary>
        public static SeekResult? ScanBest(byte[] bin, IEnumerable<SignatureLibrary> libraries, Func<bool>? cancelled = null)
        {
            SeekResult? best = null;
            foreach (SignatureLibrary lib in libraries.Where(l => l.AppliesTo(bin)))
            {
                SeekResult r = Scan(bin, lib, cancelled);
                if (best == null || r.Hits.Count > best.Hits.Count)
                {
                    best = r;
                }
            }

            return best;
        }

        /// <summary>The table a signature describes, at an address.</summary>
        public static TableDefinition Build(TableSignature sig, long address)
        {
            TableDefinition t = new()
            {
                Name = sig.Name,
                Description = sig.Description,
                Category = string.IsNullOrEmpty(sig.Category) ? "Other" : sig.Category,
                SubCategory = sig.SubCategory,
                Address = (uint)Math.Max(0, address),
                Rows = Math.Max(1, sig.Rows),
                Columns = Math.Max(1, sig.Columns),
                ElementBits = sig.ElementBits,
                IsSigned = sig.Signed,
                ScalingEquation = string.IsNullOrWhiteSpace(sig.Scaling) ? "X" : sig.Scaling,
                ZUnits = sig.Units,
                DecimalPlaces = sig.Decimals,
                Mask = sig.Mask,
                OutputType = sig.OutputType,
                XUnits = sig.XUnits,
                YUnits = sig.YUnits,
            };

            t.XLabels = Labels(sig.XLabels, t.Columns, out bool xReal);
            t.YLabels = Labels(sig.YLabels, t.Rows, out bool yReal);
            t.XLabelsAreReal = xReal;
            t.YLabelsAreReal = yReal;
            t.XAxis = Axis(sig.XAxis, address);
            t.YAxis = Axis(sig.YAxis, address);
            return t;
        }

        private static AxisSource? Axis(AxisSignature? a, long tableAddress) => a == null
            ? null
            : new AxisSource
            {
                Address = (uint)Math.Max(0, tableAddress + a.Delta),
                Count = a.Count,
                ElementBits = a.ElementBits,
                IsSigned = a.Signed,
                StrideBits = a.Stride,
                ScalingEquation = a.Scaling,
                DecimalPlaces = a.Decimals,
            };

        private static List<string> Labels(string text, int count, out bool real)
        {
            string[] given = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            real = given.Length == count && count > 0;
            return real
                ? given.ToList()
                : Enumerable.Range(1, Math.Max(1, count)).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToList();
        }
    }
}
