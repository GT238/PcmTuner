using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tuning.Core.Seeker
{
    /// <summary>A BIN with a definition that is right for it: what signatures are learned from.</summary>
    public sealed record LearnSample(string Label, byte[] Bin, IReadOnlyList<TableDefinition> Tables);

    public sealed class LearnOptions
    {
        /// <summary>Tables below this address are the program itself, not calibration, and are left out.</summary>
        public int MinAddress { get; set; } = 0x1000;

        /// <summary>How many bytes before the address a pattern may reach.</summary>
        public int MaxBefore { get; set; } = 16;

        /// <summary>How many bytes after the address a pattern may reach.</summary>
        public int MaxAfter { get; set; } = 12;

        /// <summary>A pattern needs at least this many bytes that must match exactly.</summary>
        public int MinFixed { get; set; } = 5;

        /// <summary>How many places that load the same address are tried for one table.</summary>
        public int MaxHitsTried { get; set; } = 12;
    }

    public sealed class LearnResult
    {
        public SignatureLibrary Library { get; init; } = new();

        /// <summary>How many tables were tried and how many got a signature, for the report.</summary>
        public int Tried { get; init; }

        public List<string> NotLearned { get; init; } = new();
    }

    /// <summary>
    /// Learns signatures from BINs whose tables are known. The code that loads a table's address is found, then widened until what it matches is that one place;
    /// where the same table is known in a second BIN of another OS, the bytes that differ between the two (addresses, jump distances) become wildcards,
    /// so the signature is not tied to one OS. The more OSs it is shown, the more general it gets.
    /// </summary>
    public static class SignatureLearner
    {
        public static LearnResult Learn(IReadOnlyList<LearnSample> samples, LearnOptions? options = null, Action<string>? progress = null)
        {
            LearnOptions o = options ?? new LearnOptions();
            Dictionary<string, TableSignature> best = new(StringComparer.Ordinal);
            List<string> failed = new();
            int tried = 0;

            // Every sample takes a turn as the one the code is read from, so a table known only in the second sample is still learned.
            for (int lead = 0; lead < samples.Count; lead++)
            {
                LearnSample a = samples[lead];
                List<(LearnSample Sample, Dictionary<string, TableDefinition> ByName)> others = samples
                    .Where((_, i) => i != lead)
                    .Select(s => (s, Index(s.Tables)))
                    .ToList();
                bool[] isData = DataMap(a);

                foreach (TableDefinition t in a.Tables)
                {
                    if (t.Address < (uint)o.MinAddress || t.RowAddressOverrides != null)
                    {
                        continue;
                    }

                    string key = Key(t.Name);
                    if (best.TryGetValue(key, out TableSignature? done) && done.Support >= samples.Count)
                    {
                        continue;
                    }

                    tried++;
                    TableSignature? sig = LearnOne(a, isData, t, others, o);
                    if (sig == null)
                    {
                        if (!best.ContainsKey(key))
                        {
                            failed.Add(t.Name);
                        }

                        continue;
                    }

                    failed.Remove(t.Name);
                    if (!best.TryGetValue(key, out TableSignature? old) || sig.Support > old.Support ||
                        (sig.Support == old.Support && sig.Compiled.FixedCount < old.Compiled.FixedCount))
                    {
                        best[key] = sig;
                    }
                }

                progress?.Invoke($"{a.Label}: {best.Count} signatures so far");
            }

            SignatureLibrary lib = new()
            {
                Source = string.Join(", ", samples.Select(s => s.Label)),
                Signatures = best.Values.OrderBy(s => s.Category, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            };
            return new LearnResult { Library = lib, Tried = tried, NotLearned = failed };
        }

        /// <summary>The same code in another BIN: where it is, and where the table it loads is there.</summary>
        private sealed record Partner(LearnSample Sample, int At, uint TableAddress);

        private static TableSignature? LearnOne(
            LearnSample a, bool[] isData, TableDefinition t,
            List<(LearnSample Sample, Dictionary<string, TableDefinition> ByName)> others, LearnOptions o)
        {
            List<int> hits = CodeReferences(a.Bin, t.Address, isData);
            if (hits.Count == 0 || hits.Count > 64)
            {
                return null;
            }

            TableSignature? bestSig = null;
            foreach (int hit in hits.Take(o.MaxHitsTried))
            {
                // The same piece of code in each other BIN is found by its bytes, not by the name an author gave the table.
                List<Partner> partners = new();
                foreach ((LearnSample sample, _) in others)
                {
                    Partner? p = Align(a, hit, t, sample, o);
                    if (p != null)
                    {
                        partners.Add(p);
                    }
                }

                TableSignature? sig = Widen(a, hit, t, partners, o);
                if (sig != null && (bestSig == null || sig.Support > bestSig.Support))
                {
                    bestSig = sig;
                    if (sig.Support > partners.Count)
                    {
                        break;
                    }
                }
            }

            return bestSig;
        }

        /// <summary>
        /// Finds, in another BIN, the code that is the same as the code at <paramref name="hit"/>: it starts with the same opcode, the bytes around the
        /// address agree, and the address it holds points at a table whose bytes are much the same as this one's. Null when there is no such place or it is not clear which.
        /// </summary>
        private static Partner? Align(LearnSample a, int hit, TableDefinition t, LearnSample other, LearnOptions o)
        {
            const int Reach = 12;
            byte[] x = a.Bin, y = other.Bin;
            if (hit < Reach || hit + 4 + Reach > x.Length)
            {
                return null;
            }

            ReadOnlySpan<byte> opcode = x.AsSpan(hit - 2, 2);
            int best = -1, second = -1, bestAt = -1;
            uint bestTable = 0;
            int from = 0;
            while (from < y.Length - 4)
            {
                int i = y.AsSpan(from).IndexOf(opcode);
                if (i < 0)
                {
                    break;
                }

                int at = from + i + 2;
                from += i + 1;
                if (at < Reach || at + 4 + Reach > y.Length)
                {
                    continue;
                }

                uint addr = ((uint)y[at] << 24) | ((uint)y[at + 1] << 16) | ((uint)y[at + 2] << 8) | y[at + 3];
                if (addr < (uint)o.MinAddress || addr >= y.Length)
                {
                    continue;
                }

                int score = Agreement(x, hit, y, at, Reach);
                if (score > best)
                {
                    second = best;
                    best = score;
                    bestAt = at;
                    bestTable = addr;
                }
                else if (score > second)
                {
                    second = score;
                }
            }

            // Of the 24 bytes around the address, most must be the same, and clearly more than at the next-best place.
            if (bestAt < 0 || best < 16 || best - second < 2)
            {
                return null;
            }

            // The table it loads has to look like this table: a small table or a single value is judged by the code alone (and must agree more).
            int size = Math.Min(Math.Max(1, t.Rows * t.Columns * t.SizeInBytes), 256);
            if (size >= 8)
            {
                int same = 0;
                for (int i = 0; i < size; i++)
                {
                    int p = (int)t.Address + i, q = (int)bestTable + i;
                    if (p < x.Length && q < y.Length && x[p] == y[q])
                    {
                        same++;
                    }
                }

                if (same < size * 0.3)
                {
                    return null;
                }
            }
            else if (best < 20)
            {
                return null;
            }

            return new Partner(other, bestAt, bestTable);
        }

        private static TableSignature? Widen(LearnSample a, int hit, TableDefinition t, List<Partner> partners, LearnOptions o)
        {
            // The window around the address: a byte is fixed when the lead BIN and every partner BIN agree on it.
            int before = Math.Min(o.MaxBefore, hit);
            int after = Math.Min(o.MaxAfter, a.Bin.Length - hit - 4);
            int width = before + 4 + after;
            byte[] bytes = new byte[width];
            bool[] fixedAt = new bool[width];
            for (int i = 0; i < width; i++)
            {
                int o1 = hit - before + i;
                bytes[i] = a.Bin[o1];
                fixedAt[i] = true;
                foreach (Partner p in partners)
                {
                    int o2 = p.At - before + i;
                    if (o2 < 0 || o2 >= p.Sample.Bin.Length || p.Sample.Bin[o2] != bytes[i])
                    {
                        fixedAt[i] = false;
                        break;
                    }
                }
            }

            int slot = before;

            // The instruction's opcode just before the address has to agree, or this is not the same piece of code.
            if (before < 2 || !fixedAt[slot - 1] || !fixedAt[slot - 2])
            {
                return null;
            }

            // Smallest window first: the fewer bytes a signature depends on, the more OSs it holds for.
            List<(int Pre, int Post)> windows = new();
            for (int pre = 2; pre <= before; pre++)
            {
                for (int post = 0; post <= after; post++)
                {
                    windows.Add((pre, post));
                }
            }

            foreach ((int pre, int post) in windows.OrderBy(w => w.Pre + w.Post).ThenBy(w => w.Post))
            {
                int from = slot - pre, to = slot + 4 + post;
                byte[] wb = bytes[from..to];
                bool[] wf = fixedAt[from..to];

                // The first and last bytes of a pattern are fixed (wildcards at the ends add nothing).
                if (!wf[0] || (post > 0 && !wf[^1]))
                {
                    continue;
                }

                CodePattern p = CodePattern.From(wb, wf, pre);
                if (p.FixedCount < o.MinFixed || !OnlyAt(p, a.Bin, hit - pre))
                {
                    continue;
                }

                if (partners.Any(q => !OnlyAt(p, q.Sample.Bin, q.At - pre)))
                {
                    continue;
                }

                return Describe(a, t, p, partners);
            }

            return null;
        }

        private static bool OnlyAt(CodePattern p, byte[] bin, int position)
        {
            List<int> found = p.Find(bin);
            return found.Count == 1 && found[0] == position;
        }

        private static TableSignature Describe(LearnSample a, TableDefinition t, CodePattern p, List<Partner> partners)
        {
            TableSignature s = new()
            {
                Name = t.Name,
                Category = t.Category == "Other" ? "" : t.Category,
                SubCategory = t.SubCategory,
                Description = t.Description,
                Pattern = p.ToString(),
                Rows = t.Rows,
                Columns = t.Columns,
                ElementBits = t.ElementBits,
                Signed = t.IsSigned,
                Scaling = t.ScalingEquation,
                Units = t.ZUnits,
                Decimals = t.DecimalPlaces,
                Mask = t.Mask,
                OutputType = t.OutputType,
                XUnits = t.XUnits,
                YUnits = t.YUnits,
                Support = 1 + partners.Count,
            };

            // Headings kept in the BIN stay relative to the table when the same bytes are there in the other BINs; fixed text is kept as text.
            s.XAxis = AxisFor(a, t, t.XAxis, partners);
            s.YAxis = AxisFor(a, t, t.YAxis, partners);
            if (s.XAxis == null && t.XLabelsAreReal)
            {
                s.XLabels = string.Join(",", t.XLabels);
            }

            if (s.YAxis == null && t.YLabelsAreReal)
            {
                s.YLabels = string.Join(",", t.YLabels);
            }

            return s;
        }

        private static AxisSignature? AxisFor(LearnSample a, TableDefinition t, AxisSource? axis, List<Partner> partners)
        {
            if (axis == null)
            {
                return null;
            }

            int delta = (int)axis.Address - (int)t.Address;
            int length = Math.Max(1, axis.Count * axis.SizeInBytes);
            foreach (Partner p in partners)
            {
                // Headings are numbers like RPM that stay the same from OS to OS: the same bytes at the same distance from the table.
                int same = 0;
                for (int i = 0; i < length; i++)
                {
                    int x = (int)axis.Address + i, y = (int)p.TableAddress + delta + i;
                    if (x >= 0 && y >= 0 && x < a.Bin.Length && y < p.Sample.Bin.Length && a.Bin[x] == p.Sample.Bin[y])
                    {
                        same++;
                    }
                }

                if (same < length * 0.6)
                {
                    return null;
                }
            }

            return new AxisSignature
            {
                Delta = delta,
                Count = axis.Count,
                ElementBits = axis.ElementBits,
                Signed = axis.IsSigned,
                Stride = axis.StrideBits,
                Scaling = axis.ScalingEquation,
                Decimals = axis.DecimalPlaces,
            };
        }

        /// <summary>Where the code holds this address as a 32-bit number, leaving out places inside known data tables.</summary>
        private static List<int> CodeReferences(byte[] bin, uint address, bool[]? isData)
        {
            byte[] needle = { (byte)(address >> 24), (byte)(address >> 16), (byte)(address >> 8), (byte)address };
            List<int> found = new();
            int from = 0;
            while (from < bin.Length - 3)
            {
                int i = bin.AsSpan(from).IndexOf(needle);
                if (i < 0)
                {
                    break;
                }

                int at = from + i;
                if (at >= 4 && (isData == null || !isData[at]) && !InPointerList(bin, at))
                {
                    found.Add(at);
                }

                from = at + 1;
            }

            return found;
        }

        /// <summary>
        /// A list of addresses (a table of pointers) holds addresses one after another. Code that loads an address has an opcode next to it, not another address,
        /// so a 32-bit number with address-like numbers on either side is data, and says nothing about code.
        /// </summary>
        private static bool InPointerList(byte[] bin, int at)
        {
            bool Looks(int p) => p >= 0 && p + 4 <= bin.Length && bin[p] == 0 && bin[p + 1] <= 0x0F && !(bin[p + 1] == 0 && bin[p + 2] == 0);
            return Looks(at - 4) || Looks(at + 4);
        }

        /// <summary>The bytes that lie inside a table of the definition: numbers, not code.</summary>
        private static bool[] DataMap(LearnSample s)
        {
            bool[] map = new bool[s.Bin.Length];
            foreach (TableDefinition t in s.Tables)
            {
                if (t.Rows * t.Columns < 4 || t.RowAddressOverrides != null)
                {
                    continue;
                }

                (int start, int end) = t.Extent();
                for (int i = Math.Max(0, start); i < Math.Min(end, map.Length); i++)
                {
                    map[i] = true;
                }
            }

            return map;
        }

        /// <summary>How many of the bytes around the address (not the address itself) are the same in the two places.</summary>
        private static int Agreement(byte[] x, int xAt, byte[] y, int yAt, int reach)
        {
            int same = 0;
            for (int d = -reach; d < 4 + reach; d++)
            {
                if (d >= 0 && d < 4)
                {
                    continue;
                }

                int i = xAt + d, j = yAt + d;
                if (i >= 0 && j >= 0 && i < x.Length && j < y.Length && x[i] == y[j])
                {
                    same++;
                }
            }

            return same;
        }

        private static bool SameShape(TableDefinition a, TableDefinition b) =>
            a.Rows == b.Rows && a.Columns == b.Columns && a.ElementBits == b.ElementBits && a.Mask == b.Mask;

        private static Dictionary<string, TableDefinition> Index(IEnumerable<TableDefinition> tables)
        {
            Dictionary<string, TableDefinition> map = new(StringComparer.Ordinal);
            foreach (TableDefinition t in tables)
            {
                map.TryAdd(Key(t.Name), t);
            }

            return map;
        }

        /// <summary>A name without the things authors differ on: case, spacing and a leading [address] or code.</summary>
        public static string Key(string name)
        {
            string n = Regex.Replace(name, @"^\s*\[[0-9A-Fa-f]+\]\s*", string.Empty);
            n = Regex.Replace(n, @"^\s*[A-Z]\d{4}\s*-\s*", string.Empty);
            return Regex.Replace(n.ToLowerInvariant(), @"[^a-z0-9]+", " ").Trim();
        }
    }
}
