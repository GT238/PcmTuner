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
/// It writes a table's name and description, its address and its axes' addresses (and per-row addresses), sign, byte order, units, decimals and
/// equations: what the bulk edit, the definition check and the definition editor change. Other changes (sizes, row and column counts, bit masks,
/// equations that point at other tables, added or removed tables) are not written; they are reported so the person knows.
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
        List<TableDefinition> expected = new();
        foreach (TableDefinition edit in edited)
        {
            if (edit.SourceIndex < 0 || !was.TryGetValue((edit.SourceKind, edit.SourceIndex), out TableDefinition? before))
            {
                added++;
                continue;
            }

            string elementText = text[spans.First(sp => sp.Kind == edit.SourceKind && sp.Index == edit.SourceIndex).Start..spans.First(sp => sp.Kind == edit.SourceKind && sp.Index == edit.SourceIndex).End];
            TableDefinition now = Writable(before, edit, elementText, edit.SourceKind);
            expected.Add(now);

            seen.Add((now.SourceKind, now.SourceIndex));
            string? other = OtherChange(before, edit) ?? (now.ScalingEquation != edit.ScalingEquation ? "the equation changed, but this XDF entry has no equation to change, so it is not written to the XDF" : null);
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
            var primary = spans.First(s => s.Kind == now.SourceKind && s.Index == now.SourceIndex);
            string? title = Title(text, primary);
            foreach ((int start, int end, string kind, int index) in spans.Where(s => s.Kind == now.SourceKind))
            {
                // A copy that has its own visibility level is a deliberate twin (metric and imperial), not a stub of this table.
                bool same = index == now.SourceIndex
                    || (title != null && Title(text, (start, end, kind, index)) == title && ZAddress(text, start, end, kind) == before.Address
                        && VisLevel(text, start) == VisLevel(text, primary.Start));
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
            Verify(temp, expected);
            string? backup = null;
            if (File.Exists(outPath))
            {
                backup = outPath + ".bak";
                for (int n = 1; File.Exists(backup); n++)
                {
                    backup = outPath + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + (n > 1 ? "-" + n : string.Empty) + ".bak";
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
        a.Name != b.Name || a.Description != b.Description || a.ScalingEquation != b.ScalingEquation || a.ZUnits != b.ZUnits || a.DecimalPlaces != b.DecimalPlaces ||
        a.XUnits != b.XUnits || a.YUnits != b.YUnits || AxisDiffers(a.XAxis, b.XAxis) || AxisDiffers(a.YAxis, b.YAxis);

    private static bool AxisDiffers(AxisSource? a, AxisSource? b) =>
        a == null || b == null
            ? !(a == null && b == null)
            : a.Address != b.Address || a.IsSigned != b.IsSigned || a.IsBigEndian != b.IsBigEndian || a.ScalingEquation != b.ScalingEquation || a.DecimalPlaces != b.DecimalPlaces;

    /// <summary>The edit with the parts that cannot be written put back to what the XDF holds, so what is patched and what is checked agree.</summary>
    private static TableDefinition Writable(TableDefinition before, TableDefinition edit, string elementText, string kind)
    {
        TableDefinition t = edit.Clone();

        // An equation can only be changed where the XDF has one (a flag, for one, does not).
        Regex hasEquation = new(@"<MATH\b(?![^>]*\brow="")[^>]*?\bequation=""", RegexOptions.Singleline);
        foreach ((int start, int end, string id) in AxisSegments(elementText, kind))
        {
            if (hasEquation.IsMatch(elementText[start..end]))
            {
                continue;
            }

            if (id == "z")
            {
                t.ScalingEquation = before.ScalingEquation;
            }
            else if (id == "x" && t.XAxis != null && before.XAxis != null)
            {
                t.XAxis.ScalingEquation = before.XAxis.ScalingEquation;
            }
            else if (id == "y" && t.YAxis != null && before.YAxis != null)
            {
                t.YAxis.ScalingEquation = before.YAxis.ScalingEquation;
            }
        }

        if (before.ScalingEquation != edit.ScalingEquation && (before.ScalingEquation.Contains("ref:") || edit.ScalingEquation.Contains("ref:")))
        {
            t.ScalingEquation = before.ScalingEquation;
        }

        if (t.XAxis != null && before.XAxis != null && before.XAxis.ScalingEquation != t.XAxis.ScalingEquation &&
            (before.XAxis.ScalingEquation.Contains("ref:") || t.XAxis.ScalingEquation.Contains("ref:")))
        {
            t.XAxis.ScalingEquation = before.XAxis.ScalingEquation;
        }

        if (t.YAxis != null && before.YAxis != null && before.YAxis.ScalingEquation != t.YAxis.ScalingEquation &&
            (before.YAxis.ScalingEquation.Contains("ref:") || t.YAxis.ScalingEquation.Contains("ref:")))
        {
            t.YAxis.ScalingEquation = before.YAxis.ScalingEquation;
        }

        return t;
    }

    /// <summary>A change this class cannot write, in words, or null when there is none.</summary>
    private static string? OtherChange(TableDefinition a, TableDefinition b)
    {
        List<string> what = new();
        if (a.Rows != b.Rows || a.Columns != b.Columns) what.Add("rows or columns");
        if (a.ElementBits != b.ElementBits) what.Add("size in bits");
        if (a.Mask != b.Mask) what.Add("bit mask");
        if (!SameRows(a.RowAddressOverrides, b.RowAddressOverrides)) what.Add("which rows have their own address");
        // An equation that points at another table is stored in the XDF as a link, not as the text the Tuner shows.
        if ((a.ScalingEquation != b.ScalingEquation && (a.ScalingEquation.Contains("ref:") || b.ScalingEquation.Contains("ref:"))) ||
            (a.XAxis != null && b.XAxis != null && a.XAxis.ScalingEquation != b.XAxis.ScalingEquation && (a.XAxis.ScalingEquation.Contains("ref:") || b.XAxis.ScalingEquation.Contains("ref:"))) ||
            (a.YAxis != null && b.YAxis != null && a.YAxis.ScalingEquation != b.YAxis.ScalingEquation && (a.YAxis.ScalingEquation.Contains("ref:") || b.YAxis.ScalingEquation.Contains("ref:"))))
        {
            what.Add("equation that refers to another table");
        }

        if (a.XAxis == null != (b.XAxis == null) || a.YAxis == null != (b.YAxis == null)) what.Add("whether an axis is stored in the BIN");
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

    private static string VisLevel(string text, int start)
    {
        int close = text.IndexOf('>', start);
        Match m = Regex.Match(text[start..(close < 0 ? text.Length : close)], @"vislevel=""([^""]*)""");
        return m.Success ? m.Groups[1].Value : string.Empty;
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
        string result = element;
        // Last segment first, so the offsets of the earlier ones stay valid.
        foreach ((int start, int end, string id) in AxisSegments(element, kind).OrderByDescending(p => p.Start))
        {
            string segment = result[start..end];
            string patched = PatchSegment(segment, id, kind != "XDFTABLE", before, now);
            if (patched != segment)
            {
                result = result[..start] + patched + result[end..];
            }
        }

        // The title and description of a table come before its axes; a constant or flag was handled as one segment above.
        if (kind == "XDFTABLE")
        {
            int firstAxis = result.IndexOf("<XDFAXIS", StringComparison.Ordinal);
            if (firstAxis > 0)
            {
                string head = result[..firstAxis];
                string patchedHead = PatchHead(head, before, now);
                result = patchedHead + result[firstAxis..];
            }
        }

        return result;
    }

    private static string PatchHead(string head, TableDefinition before, TableDefinition now)
    {
        if (before.Name != now.Name)
        {
            head = SetText(head, "title", now.Name, null);
        }

        if (before.Description != now.Description)
        {
            head = SetText(head, "description", now.Description, new Regex(@"</title>"));
        }

        return head;
    }

    private static string PatchSegment(string segment, string id, bool wholeElement, TableDefinition before, TableDefinition now)
    {
        AxisSource? was = id == "x" ? before.XAxis : id == "y" ? before.YAxis : null;
        AxisSource? is_ = id == "x" ? now.XAxis : id == "y" ? now.YAxis : null;
        string wasUnits = id == "z" ? before.ZUnits : id == "x" ? before.XUnits : before.YUnits;
        string isUnits = id == "z" ? now.ZUnits : id == "x" ? now.XUnits : now.YUnits;
        string wasEquation = id == "z" ? before.ScalingEquation : was?.ScalingEquation ?? string.Empty;
        string isEquation = id == "z" ? now.ScalingEquation : is_?.ScalingEquation ?? string.Empty;
        int wasDecimals = id == "z" ? before.DecimalPlaces : was?.DecimalPlaces ?? 0;
        int isDecimals = id == "z" ? now.DecimalPlaces : is_?.DecimalPlaces ?? 0;

        // Per-row addresses of the data.
        if (id == "z" && now.RowAddressOverrides != null && before.RowAddressOverrides != null)
        {
            segment = Regex.Replace(segment, @"(<MATH\b[^>]*\brow=""(\d+)""[^>]*>.*?address="")([^""]*)("")", m =>
                int.TryParse(m.Groups[2].Value, out int rowN) && now.RowAddressOverrides.TryGetValue(rowN - 1, out uint to)
                    ? m.Groups[1].Value + "0x" + to.ToString("X", CultureInfo.InvariantCulture) + m.Groups[4].Value
                    : m.Value, RegexOptions.Singleline);
        }

        // Where the data is, its sign and its byte order.
        Match embed = Embedded.Match(segment);
        if (embed.Success)
        {
            string tag = embed.Value;
            string patched = tag;
            if (id == "z")
            {
                patched = SetAddress(patched, before.Address, now.Address);
                patched = SetFlags(patched, before.IsSigned, now.IsSigned, before.IsBigEndian, now.IsBigEndian);
            }
            else if (was != null && is_ != null)
            {
                patched = SetAddress(patched, was.Address, is_.Address);
                patched = SetFlags(patched, was.IsSigned, is_.IsSigned, was.IsBigEndian, is_.IsBigEndian);
            }

            if (patched != tag)
            {
                segment = segment.Remove(embed.Index, tag.Length).Insert(embed.Index, patched);
            }
        }

        // Units, decimals and equation. The text after the data tag is where a missing element is added.
        Regex afterEmbed = new(@"<EMBEDDEDDATA\b[^>]*>");
        if (wasUnits != isUnits)
        {
            segment = SetText(segment, "units", isUnits, afterEmbed);
        }

        if (wasDecimals != isDecimals && (id == "z" || was != null))
        {
            segment = SetText(segment, "decimalpl", isDecimals.ToString(CultureInfo.InvariantCulture), afterEmbed);
        }

        if (wasEquation != isEquation && (id == "z" || was != null) && !isEquation.Contains("ref:") && !wasEquation.Contains("ref:"))
        {
            segment = SetEquation(segment, isEquation);
        }

        if (wholeElement)
        {
            // A constant or flag keeps its title and description in the same element.
            segment = PatchHead(segment, before, now);
        }

        return segment;
    }

    private static string SetEquation(string segment, string equation)
    {
        Regex math = new(@"(<MATH\b(?![^>]*\brow="")[^>]*?\bequation="")([^""]*)("")", RegexOptions.Singleline);
        Match m = math.Match(segment);
        if (!m.Success)
        {
            return segment;
        }

        return segment.Remove(m.Groups[2].Index, m.Groups[2].Length).Insert(m.Groups[2].Index, Escape(equation));
    }

    /// <summary>Set the text of &lt;tag&gt;, or add the element after <paramref name="insertAfter"/> when the segment has none.</summary>
    private static string SetText(string segment, string tag, string value, Regex? insertAfter)
    {
        Regex existing = new($@"(<{tag}>)(.*?)(</{tag}>)", RegexOptions.Singleline);
        Match m = existing.Match(segment);
        if (m.Success)
        {
            return segment.Remove(m.Groups[2].Index, m.Groups[2].Length).Insert(m.Groups[2].Index, Escape(value));
        }

        // An empty element, <tag />.
        Match empty = Regex.Match(segment, $@"<{tag}\s*/>");
        if (empty.Success)
        {
            return segment.Remove(empty.Index, empty.Length).Insert(empty.Index, $"<{tag}>{Escape(value)}</{tag}>");
        }

        if (insertAfter == null)
        {
            return segment;
        }

        Match at = insertAfter.Match(segment);
        if (!at.Success)
        {
            return segment;
        }

        string newline = segment.Contains("\r\n") ? "\r\n" : "\n";
        return segment.Insert(at.Index + at.Length, newline + "    " + $"<{tag}>{Escape(value)}</{tag}>");
    }

    /// <summary>XML text for a value: the characters XML reserves, line breaks as TunerPro writes them, and anything outside ASCII as a character reference (the file is read byte for byte).</summary>
    private static string Escape(string value)
    {
        StringBuilder sb = new(value.Length);
        foreach (char c in value.Replace("\r\n", "\n"))
        {
            switch (c)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                case '\n': sb.Append("&#013;&#010;"); break;
                default:
                    if (c > 126 || c < 32)
                    {
                        sb.Append("&#").Append((int)c).Append(';');
                    }
                    else
                    {
                        sb.Append(c);
                    }

                    break;
            }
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

    /// <summary>A name without the " (0xADDR)" the reader adds to tell tables of one title apart: that address follows the table when it moves.</summary>
    private static string PlainName(string name) => Regex.Replace(name, @"\s*\(0x[0-9A-Fa-f]+\)(\s*#\d+)?\s*$", string.Empty);

    /// <summary>Read the patched file and check every edited table has the address, sign and byte order it was given.</summary>
    private static void Verify(string path, IReadOnlyList<TableDefinition> edited)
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
                !RowAddressesEqual(got.RowAddressOverrides, want.RowAddressOverrides) ||
                PlainName(got.Name) != PlainName(want.Name) || got.Description.Replace("\r\n", "\n") != want.Description.Replace("\r\n", "\n") || got.ZUnits != want.ZUnits || got.XUnits != want.XUnits || got.YUnits != want.YUnits ||
                got.DecimalPlaces != want.DecimalPlaces || got.ScalingEquation != want.ScalingEquation ||
                AxisDiffers(got.XAxis, want.XAxis) || AxisDiffers(got.YAxis, want.YAxis))
            {
                throw new InvalidOperationException($"The patched XDF does not read back as the edited definition at \"{want.Name}\". Nothing was written.");
            }
        }
    }
}
