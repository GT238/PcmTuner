using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace PcmSuite.Tuning.Core.Seeker
{
    /// <summary>
    /// A run of code bytes with wildcards, written as hex: "24 7C @@ @@ @@ @@ ?? 31 40".
    /// <c>??</c> matches any byte. Four <c>@@</c> in a row are the address the code loads (a big-endian 32-bit number): wherever the rest matches,
    /// those four bytes say where the table is. This is how a table is found in a BIN that no one has written a definition for:
    /// the code that uses a table is much the same from one OS to the next, while the table's address changes.
    /// </summary>
    public sealed class CodePattern
    {
        private readonly byte[] bytes;
        private readonly bool[] isFixed;
        private readonly int anchorStart;
        private readonly int anchorLength;

        private CodePattern(byte[] bytes, bool[] isFixed, int slot)
        {
            this.bytes = bytes;
            this.isFixed = isFixed;
            this.Slot = slot;

            // The longest run of fixed bytes is what is searched for first (a vectorised search), and the rest is checked around it.
            int bestStart = 0, bestLen = 0;
            for (int i = 0; i < bytes.Length;)
            {
                if (!isFixed[i])
                {
                    i++;
                    continue;
                }

                int j = i;
                while (j < bytes.Length && isFixed[j])
                {
                    j++;
                }

                if (j - i > bestLen)
                {
                    bestStart = i;
                    bestLen = j - i;
                }

                i = j;
            }

            this.anchorStart = bestStart;
            this.anchorLength = bestLen;
        }

        /// <summary>Where the four address bytes start within the pattern.</summary>
        public int Slot { get; }

        public int Length => this.bytes.Length;

        /// <summary>How many bytes of the pattern must match exactly (the address and wildcards do not count).</summary>
        public int FixedCount => this.isFixed.Count(f => f);

        public bool IsFixed(int index) => this.isFixed[index];

        public byte ByteAt(int index) => this.bytes[index];

        /// <summary>Reads a pattern. Throws <see cref="FormatException"/> when it is not one (no address, or not four <c>@@</c> together).</summary>
        public static CodePattern Parse(string text)
        {
            string[] parts = text.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                throw new FormatException("The pattern is empty.");
            }

            byte[] bytes = new byte[parts.Length];
            bool[] isFixed = new bool[parts.Length];
            int slot = -1;
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i];
                if (p == "@@")
                {
                    if (slot < 0)
                    {
                        slot = i;
                    }
                    else if (i - slot > 3)
                    {
                        throw new FormatException("A pattern has one address of four '@@' bytes.");
                    }

                    continue;
                }

                if (p == "??" || p == "*")
                {
                    continue;
                }

                if (!byte.TryParse(p, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bytes[i]))
                {
                    throw new FormatException("'" + p + "' is not a byte (two hex digits, ?? or @@).");
                }

                isFixed[i] = true;
            }

            if (slot < 0 || slot + 4 > parts.Length || Enumerable.Range(slot, 4).Any(i => parts[i] != "@@") ||
                parts.Count(p => p == "@@") != 4)
            {
                throw new FormatException("A pattern needs its address as four '@@' bytes together.");
            }

            return new CodePattern(bytes, isFixed, slot);
        }

        /// <summary>Builds a pattern from bytes, a mask of which of them are fixed, and where the address is.</summary>
        public static CodePattern From(byte[] bytes, bool[] isFixed, int slot)
        {
            bool[] f = (bool[])isFixed.Clone();
            for (int i = 0; i < 4; i++)
            {
                f[slot + i] = false;
            }

            return new CodePattern((byte[])bytes.Clone(), f, slot);
        }

        public override string ToString()
        {
            StringBuilder sb = new();
            for (int i = 0; i < this.bytes.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append(' ');
                }

                if (i >= this.Slot && i < this.Slot + 4)
                {
                    sb.Append("@@");
                }
                else if (this.isFixed[i])
                {
                    sb.Append(this.bytes[i].ToString("X2", CultureInfo.InvariantCulture));
                }
                else
                {
                    sb.Append("??");
                }
            }

            return sb.ToString();
        }

        /// <summary>Does the pattern match with its first byte at this position?</summary>
        public bool MatchesAt(byte[] bin, int position)
        {
            if (position < 0 || position + this.bytes.Length > bin.Length)
            {
                return false;
            }

            for (int i = 0; i < this.bytes.Length; i++)
            {
                if (this.isFixed[i] && bin[position + i] != this.bytes[i])
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Every position where the pattern matches, in order.</summary>
        public List<int> Find(byte[] bin)
        {
            List<int> found = new();
            if (this.anchorLength == 0)
            {
                return found;   // nothing fixed to search for: such a pattern would match everywhere
            }

            ReadOnlySpan<byte> anchor = this.bytes.AsSpan(this.anchorStart, this.anchorLength);
            int from = this.anchorStart;
            while (from <= bin.Length - (this.bytes.Length - this.anchorStart))
            {
                int hit = bin.AsSpan(from).IndexOf(anchor);
                if (hit < 0)
                {
                    break;
                }

                int position = from + hit - this.anchorStart;
                if (this.MatchesAt(bin, position))
                {
                    found.Add(position);
                }

                from += hit + 1;
            }

            return found;
        }

        /// <summary>The address the code holds at a match (the four bytes of the address slot).</summary>
        public uint AddressAt(byte[] bin, int position)
        {
            int s = position + this.Slot;
            return ((uint)bin[s] << 24) | ((uint)bin[s + 1] << 16) | ((uint)bin[s + 2] << 8) | bin[s + 3];
        }
    }
}
