using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tuning.Core.Parsers;

/// <summary>What <see cref="XdfPatcher.Apply"/> did.</summary>
public sealed record XdfPatchResult(int Changed, IReadOnlyList<string> Unsupported, string? BackupPath);

/// <summary>
/// Writes edits back into an existing XDF file, changing only the text that has to change and leaving every other byte as it was (patches,
/// plugin settings, links, descriptions and the author's layout survive, which a rewrite of the whole file would not guarantee).
/// It writes the address of a table and of its axes, the sign and the byte order, which are what the bulk edit, the definition check and
/// the definition editor change when a definition is moved to another OS. Other changes (names, equations, sizes, added or removed
/// tables) are not written; they are reported so the person knows.
/// </summary>
public static class XdfPatcher
{
    private static readonly Regex ElementStart = new(@"<(XDFTABLE|XDFCONSTANT|XDFFLAG)\b", RegexOptions.Compiled);
    private static readonly Regex Embedded = new(@"<EMBEDDEDDATA\b[^>]*>", RegexOptions.Compiled);

    /// <summary>
    /// Patch <paramref name="sourcePath"/> so it holds <paramref name="edited"/> instead of <paramref name="original"/> (the definitions as that file
    /// was read), and write the result to <paramref name="outPath"/>. When <paramref name="outPath"/> already exists it is first copied to a
    /// .bak file. The result is read back and checked before it replaces anything; if it does not read back as the edited definitions an
    /// <see cref="InvalidOperationException"/> is thrown and nothing is written.
    /// </summary>
    public static XdfPatchResult Apply(string sourcePath, IReadOnlyList<TableDefinition> original, IReadOnlyList<TableDefinition> edited, string outPath)
    {
        // Latin-1 maps every byte to one char and back, so whatever encoding the file is in passes through untouched.
        string text = Encoding.Latin1.GetString(File.ReadAllBytes(sourcePath));
        List<string> unsupported = new();

        Dictionary<(string, int), TableDefinition> was = original.Where(t => t.SourceIndex >= 0).ToDictionary(t => (t.SourceKind, t.SourceIndex));
        List<(int Start, int End, string Kind, int Index)> spans = Spans(text);
        List<(int Start, int End, string Replacement)> edits = new();
        int changed = 0;
        int added = 0;
        HashSet<(string, int)> seen = new();
        foreach (TableDefinition now in edited)
        {
            if (now.SourceIndex < 0 || !was.TryGetValue((now.SourceKind, now.SourceIndex), out TableDefinition? before))
            {
                added++;
                continue;
            }

            seen.Add((now.SourceKind, now.SourceIndex));
            string? other = OtherChange(before, now);
            if (other != null)
            {
                unsupported.Add($"\"{before.Name}\": {other}");
            }

            if (!Differs(before, now))
            {
                continue;
            }

            // The element it was read from, and any other element of the same kind with the same title and address (a stub that the reader
            // folded into this one) so none is left behind at the old address.
            string? title = Title(text, spans.First(s => s.Kind == now.SourceKind && s.Index == now.SourceIndex));
            foreach ((int start, int end, string kind, int index) in spans.Where(s => s.Kind == now.SourceKind))
            {
                bool same = index == now.SourceIndex
                    || (title != null && Title(text, (start, end, kind, index)) == title && ZAddress(text, start, end, kind) == before.Address);
                if (!same)
                {
                    continue;
                }

                string element = text[start..end];
                string patched = PatchElement(element, kind, before, now);
                if (patched != element)
                {
                    edits.Add((start, end, patched));
                }
            }

            changed++;
        }

        int removed = original.Count(t => t.SourceIndex >= 0 && !seen.Contains((t.SourceKind, t.SourceIndex)));
        if (added > 0)
        {
            unsupported.Add($"{added:N0} table(s) that are not in the XDF were not added to it.");
        }

        if (removed > 0)
        {
            unsupported.Add($"{removed:N0} table(s) that were removed from the definition are still in the XDF.");
        }

        StringBuilder result = new(text.Length);
        int at = 0;
        foreach ((int start, int end, string replacement) in edits.OrderBy(e => e.Start).DistinctBy(e => e.Start))
        {
            result.Append(text, at, start - at).Append(replacement);
            at = end;
        }

        result.Append(text, at, text.Length - at);

        // Read it back before it replaces anything.
        string temp = outPath + ".tmp";
        File.WriteAllBytes(temp, Encoding.Latin1.GetBytes(result.ToString()));
        try
        {
            Verify(temp, original, edited);
            string? backup = null;
            if (File.Exists(outPath))
            {
                backup = outPath + ".bak";
                if (File.Exists(backup))
                {
                    backup = outPath + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".bak";
                }

                File.Copy(outPath, backup);
            }

            File.Move(temp, outPath, overwrite: true);
            return new XdfPatchResult(changed, unsupported, backup);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    /// <summary>Whether any value this class writes differs.</summary>
    public static bool Differs(TableDefinition a, TableDefinition b) =>
        a.Address != b.Address || !RowAddressesEqual(a.RowAddressOverrides, b.RowAddressOverrides) || a.IsSigned != b.IsSigned || a.IsBigEndian != b.IsBigEndian ||
        a.XAxis?.Address != b.XAxis?.Address || a.YAxis?.Address != b.YAxis?.Address ||
        (a.XAxis?.IsBigEndian ?? true) != (b.XAxis?.IsBigEndian ?? true) || (a.YAxis?.IsBigEndian ?? true) != (b.YAxis?.IsBigEndian ?? true) ||
        (a.XAxis?.IsSigned ?? false) != (b.XAxis?.IsSigned ?? false) || (a.YAxis?.IsSigned ?? false) != (b.YAxis?.IsSigned ?? false);

    /// <summary>A change this class cannot write, in words, or null when there is none.</summary>
    private static string? OtherChange(TableDefinition a, TableDefinition b)
    {
        List<string> what = new();
        if (a.Name != b.Name) what.Add("name");
        if (a.ScalingEquation != b.ScalingEquation) what.Add("equation");
        if (a.Rows != b.Rows || a.Columns != b.Columns) what.Add("rows or columns");
        if (a.ElementBits != b.ElementBits) what.Add("size in bits");
        if (a.ZUnits != b.ZUnits || a.XUnits != b.XUnits || a.YUnits != b.YUnits) what.Add("units");
        if (a.DecimalPlaces != b.DecimalPlaces) what.Add("decimals");
        if (a.Mask != b.Mask) what.Add("bit mask");
        if (a.Description != b.Description) what.Add("description");
        if (!SameRows(a.RowAddressOverrides, b.RowAddressOverrides)) what.Add("which rows have their own address");
        return what.Count == 0 ? null : "the " + string.Join(", ", what) + " changed, which is not written to the XDF";
    }

    private static bool SameRows(Dictionary<int, uint>? a, Dictionary<int, uint>? b) =>
        (a == null && b == null) || (a != null && b != null && a.Count == b.Count && a.Keys.All(b.ContainsKey));

    private static bool RowAddressesEqual(Dictionary<int, uint>? a, Dictionary<int, uint>? b) =>
        (a == null && b == null) || (a != null && b != null && a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out uint v) && v == kv.Value));

    private static List<(int Start, int End, string Kind, int Index)> Spans(string text)
    {
        List<(int, int, string, int)> spans = new();
        Dictionary<string, int> counts = new();
        foreach (Match m in ElementStart.Matches(text))
        {
            string kind = m.Groups[1].Value;
            int end = text.IndexOf("</" + kind + ">", m.Index, StringComparison.Ordinal);
            if (end < 0)
            {
                continue;
            }

            end += kind.Length + 3;
            counts.TryGetValue(kind, out int index);
            counts[kind] = index + 1;
            spans.Add((m.Index, end, kind, index));
        }

        return spans;
    }

    private static string? Title(string text, (int Start, int End, string Kind, int Index) span)
    {
        Match m = Regex.Match(text[span.Start..span.End], @"<title>(.*?)</title>", RegexOptions.Singleline);
        return m.Success ? m.Groups[1].Value : null;
    }

    private static uint? ZAddress(string text, int start, int end, string kind)
    {
        string element = text[start..end];
        foreach ((int s, int e, string axisId) in AxisSegments(element, kind))
        {
            if (axisId != "z")
            {
                continue;
            }

            Match m = Regex.Match(Embedded.Match(element, s, e - s).Value, @"mmedaddress=""(0x)?([0-9A-Fa-f]+)""");
            if (m.Success && uint.TryParse(m.Groups[2].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v))
            {
                return v;
            }
        }

        return null;
    }

    /// <summary>The parts of an element that carry data: the three axes of a table, or the whole of a constant or flag (as axis "z").</summary>
    private static List<(int Start, int End, string Id)> AxisSegments(string element, string kind)
    {
        List<(int, int, string)> parts = new();
        if (kind != "XDFTABLE")
        {
            parts.Add((0, element.Length, "z"));
            return parts;
        }

        foreach (Match m in Regex.Matches(element, @"<XDFAXIS\b[^>]*\bid=""([xyz])""[^>]*>"))
        {
            int end = element.IndexOf("</XDFAXIS>", m.Index, StringComparison.Ordinal);
            if (end >= 0)
            {
                parts.Add((m.Index, end, m.Groups[1].Value));
            }
        }

        return parts;
    }

    private static string PatchElement(string element, string kind, TableDefinition before, TableDefinition now)
    {
        StringBuilder sb = new(element);
        // Work from the last segment to the first so earlier offsets stay valid.
        foreach ((int start, int end0, string id) in AxisSegments(element, kind).OrderByDescending(p => p.Start))
        {
            int end = end0;
            Match embed = Embedded.Match(element, start, end - start);
            if (!embed.Success)
            {
                continue;
            }

            if (id == "z" && now.RowAddressOverrides != null && before.RowAddressOverrides != null)
            {
                string segment = element[start..end];
                string fixedSegment = Regex.Replace(segment, @"(<MATH\b[^>]*\brow=""(\d+)""[^>]*>.*?address="")([^""]*)("")", m =>
                    int.TryParse(m.Groups[2].Value, out int rowN) && now.RowAddressOverrides.TryGetValue(rowN - 1, out uint to)
                        ? m.Groups[1].Value + "0x" + to.ToString("X", CultureInfo.InvariantCulture) + m.Groups[4].Value
                        : m.Value, RegexOptions.Singleline);
                if (fixedSegment != segment)
                {
                    sb.Remove(start, end - start).Insert(start, fixedSegment);
                    element = sb.ToString();
                    end = start + fixedSegment.Length;
                    embed = Embedded.Match(element, start, end - start);
                }
            }

            string tag = embed.Value;
            string patched = tag;
            if (id == "z")
            {
                patched = SetAddress(patched, before.Address, now.Address);
                patched = SetFlags(patched, before.IsSigned, now.IsSigned, before.IsBigEndian, now.IsBigEndian);
            }
            else
            {
                AxisSource? was = id == "x" ? before.XAxis : before.YAxis;
                AxisSource? is_ = id == "x" ? now.XAxis : now.YAxis;
                if (was != null && is_ != null)
                {
                    patched = SetAddress(patched, was.Address, is_.Address);
                    patched = SetFlags(patched, was.IsSigned, is_.IsSigned, was.IsBigEndian, is_.IsBigEndian);
                }
            }

            if (patched != tag)
            {
                sb.Remove(embed.Index, tag.Length).Insert(embed.Index, patched);
            }

            element = sb.ToString();
        }

        return sb.ToString();
    }

    private static string SetAddress(string tag, uint from, uint to)
    {
        if (from == to)
        {
            return tag;
        }

        return Regex.Replace(tag, @"mmedaddress=""[^""]*""", $"mmedaddress=\"0x{to:X}\"");
    }

    private static string SetFlags(string tag, bool wasSigned, bool isSigned, bool wasBig, bool isBig)
    {
        if (wasSigned == isSigned && wasBig == isBig)
        {
            return tag;
        }

        Match m = Regex.Match(tag, @"mmedtypeflags=""([^""]*)""");
        long flags = 0;
        if (m.Success)
        {
            string v = m.Groups[1].Value.Trim();
            try
            {
                flags = v.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? Convert.ToInt64(v, 16) : long.Parse(v, CultureInfo.InvariantCulture);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                throw new InvalidOperationException($"The XDF has a type-flags value ({v}) that is not a number.");
            }
        }

        flags = isSigned ? flags | 0x01 : flags & ~0x01L;
        flags = isBig ? flags & ~0x12L : (flags & ~0x10L) | 0x02;   // the XDF's low-byte-first flag is 0x02; 0x10 is also read as one, so it is cleared and 0x02 used
        string replacement = "mmedtypeflags=\"0x" + flags.ToString("X", CultureInfo.InvariantCulture) + "\"";
        return m.Success
            ? tag.Remove(m.Index, m.Length).Insert(m.Index, replacement)
            : tag.Insert("<EMBEDDEDDATA".Length, " " + replacement);
    }

    /// <summary>Read the patched file and check every edited table has the address, sign and byte order it was given.</summary>
    private static void Verify(string path, IReadOnlyList<TableDefinition> original, IReadOnlyList<TableDefinition> edited)
    {
        List<TableDefinition> back = XdfParser.Parse(path);
        Dictionary<(string, int), TableDefinition> byKey = back.Where(t => t.SourceIndex >= 0).ToDictionary(t => (t.SourceKind, t.SourceIndex));
        foreach (TableDefinition want in edited.Where(t => t.SourceIndex >= 0))
        {
            if (!byKey.TryGetValue((want.SourceKind, want.SourceIndex), out TableDefinition? got))
            {
                continue;   // folded into another by the reader
            }

            if (got.Address != want.Address || got.IsSigned != want.IsSigned || got.IsBigEndian != want.IsBigEndian ||
                got.XAxis?.Address != want.XAxis?.Address || got.YAxis?.Address != want.YAxis?.Address ||
                !RowAddressesEqual(got.RowAddressOverrides, want.RowAddressOverrides))
            {
                throw new InvalidOperationException($"The patched XDF does not read back as the edited definition at \"{want.Name}\". Nothing was written.");
            }
        }
    }
}
