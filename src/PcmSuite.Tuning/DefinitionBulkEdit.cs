using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tune;

/// <summary>
/// What a bulk edit changes in every definition at once, as in TunerPro's "XDF Item Bulk Editor". Each change is optional:
/// the sign of the values, the byte order of the values and of the axes stored in the BIN, and a shift of every address.
/// A shift is how a definition written for one OS is moved to a variant whose tables sit a fixed distance away.
/// </summary>
public sealed record BulkEditOptions(
    bool ChangeSign = false, bool Signed = false,
    bool ChangeByteOrder = false, bool LowByteFirst = false,
    bool ChangeAddress = false, int AddressOffset = 0)
{
    public bool IsEmpty => !this.ChangeSign && !this.ChangeByteOrder && !(this.ChangeAddress && this.AddressOffset != 0);
}

public static class DefinitionBulkEdit
{
    /// <summary>
    /// Apply the options to these definitions (changing them in place). A shift that would put any address before the start of
    /// the image or past its end is refused with an <see cref="InvalidOperationException"/> before anything is changed.
    /// Returns how many definitions were changed.
    /// </summary>
    public static int Apply(IReadOnlyList<TableDefinition> tables, BulkEditOptions options, long imageLength)
    {
        bool shift = options.ChangeAddress && options.AddressOffset != 0;
        if (shift)
        {
            foreach (TableDefinition t in tables)
            {
                foreach (long address in Addresses(t))
                {
                    long moved = address + options.AddressOffset;
                    if (moved < 0 || moved >= imageLength)
                    {
                        throw new InvalidOperationException(
                            $"Shifting by {options.AddressOffset:+#;-#} would put \"{t.Name}\" at 0x{moved:X}, outside the {imageLength:N0}-byte image. Nothing was changed.");
                    }
                }
            }
        }

        foreach (TableDefinition t in tables)
        {
            if (options.ChangeSign)
            {
                t.IsSigned = options.Signed;
            }

            if (options.ChangeByteOrder)
            {
                t.IsBigEndian = !options.LowByteFirst;
                if (t.XAxis != null)
                {
                    t.XAxis.IsBigEndian = !options.LowByteFirst;
                }

                if (t.YAxis != null)
                {
                    t.YAxis.IsBigEndian = !options.LowByteFirst;
                }
            }

            if (shift)
            {
                int by = options.AddressOffset;
                t.Address = (uint)(t.Address + by);
                if (t.XAxis != null)
                {
                    t.XAxis.Address = (uint)(t.XAxis.Address + by);
                }

                if (t.YAxis != null)
                {
                    t.YAxis.Address = (uint)(t.YAxis.Address + by);
                }

                if (t.RowAddressOverrides != null)
                {
                    foreach (int row in t.RowAddressOverrides.Keys.ToList())
                    {
                        t.RowAddressOverrides[row] = (uint)(t.RowAddressOverrides[row] + by);
                    }
                }
            }
        }

        return options.IsEmpty ? 0 : tables.Count;
    }

    private static IEnumerable<long> Addresses(TableDefinition t)
    {
        yield return t.Address;
        if (t.XAxis != null)
        {
            yield return t.XAxis.Address;
        }

        if (t.YAxis != null)
        {
            yield return t.YAxis.Address;
        }

        if (t.RowAddressOverrides != null)
        {
            foreach (uint row in t.RowAddressOverrides.Values)
            {
                yield return row;
            }
        }
    }
}
