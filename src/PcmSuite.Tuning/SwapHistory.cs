using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tune;

/// <summary>
/// Copies segments from a donor into a BIN and remembers what each copy overwrote, so swaps can be undone one at a time,
/// newest first. Only the swapped address ranges are put back, so edits made elsewhere survive.
/// </summary>
public sealed class SwapHistory
{
    private readonly Stack<(string Description, List<(uint Start, byte[] Bytes)> Ranges)> swaps = new();

    /// <summary>How many swaps can still be undone.</summary>
    public int Count => this.swaps.Count;

    /// <summary>Copy the segments from the donor into the target (in memory) and remember what they replaced.</summary>
    public void Apply(byte[] target, byte[] donor, IReadOnlyList<SegmentInfo> segments)
    {
        List<(uint, byte[])> backup = new();
        foreach (SegmentInfo s in segments)
        {
            byte[] before = new byte[s.ByteCount];
            Array.Copy(target, s.StartAddress, before, 0, s.ByteCount);
            backup.Add((s.StartAddress, before));
            Array.Copy(donor, s.StartAddress, target, s.StartAddress, s.ByteCount);
        }

        this.swaps.Push((string.Join(", ", segments.Select(s => s.Name)), backup));
    }

    /// <summary>
    /// Copy one saved range (a segment fragment) into the target and remember what it replaced, so it can be undone
    /// like a segment swap.
    /// </summary>
    public void ApplyRange(byte[] target, long start, byte[] bytes, string description)
    {
        if (start < 0 || start + bytes.Length > target.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(start), "The range does not fit the image.");
        }

        byte[] before = new byte[bytes.Length];
        Array.Copy(target, start, before, 0, bytes.Length);
        this.swaps.Push((description, new List<(uint, byte[])> { ((uint)start, before) }));
        Array.Copy(bytes, 0, target, start, bytes.Length);
    }

    /// <summary>
    /// Copy several saved ranges into the target as one step, remembering what they replaced, so a single undo puts all of
    /// them back. Every range is checked before any is written, so a range that does not fit leaves the target unchanged.
    /// </summary>
    public void ApplyRanges(byte[] target, IReadOnlyList<(uint Start, byte[] Bytes)> ranges, string description)
    {
        foreach ((uint start, byte[] bytes) in ranges)
        {
            if ((long)start + bytes.Length > target.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(ranges), $"The range at 0x{start:X} does not fit the image.");
            }
        }

        List<(uint, byte[])> backup = new();
        foreach ((uint start, byte[] bytes) in ranges)
        {
            byte[] before = new byte[bytes.Length];
            Array.Copy(target, start, before, 0, bytes.Length);
            backup.Add((start, before));
            Array.Copy(bytes, 0, target, start, bytes.Length);
        }

        // Undo puts back newest range first, so overlapping ranges end up as they were.
        backup.Reverse();
        this.swaps.Push((description, backup));
    }

    /// <summary>Put back what the newest swap overwrote. Returns the names of the segments restored, or null if there was nothing to undo.</summary>
    public string? Undo(byte[] target)
    {
        if (this.swaps.Count == 0)
        {
            return null;
        }

        (string description, List<(uint Start, byte[] Bytes)> ranges) = this.swaps.Pop();
        foreach ((uint start, byte[] bytes) in ranges)
        {
            Array.Copy(bytes, 0, target, start, bytes.Length);
        }

        return description;
    }

    /// <summary>Forget everything (a different BIN was opened).</summary>
    public void Clear() => this.swaps.Clear();
}
