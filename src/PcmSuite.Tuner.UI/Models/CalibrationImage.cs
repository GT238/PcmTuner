using System.Globalization;
using Core = PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tuner.UI.Models;

/// <summary>A BIN image plus its XDF definition, read and written by PcmTuner's definition engine.</summary>
public sealed class CalibrationImage
{
    private readonly byte[] _bytes;
    private readonly Dictionary<string, Core.TableDefinition> _byName;

    private CalibrationImage(string binPath, string xdfPath, XdfDefinition definition, byte[] bytes)
    {
        BinPath = binPath;
        XdfPath = xdfPath;
        Definition = definition;
        // The definitions as the XDF holds them, so what was edited since can be told (and written back into the file).
        LoadedTables = definition.Tables.Select(t => t.Clone()).ToList();
        _bytes = bytes;
        OriginalBytes = (byte[])bytes.Clone();
        _byName = new Dictionary<string, Core.TableDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in definition.Items) _byName.TryAdd(item.Name, item.Def);
    }

    public string BinPath { get; private set; }
    public string XdfPath { get; }

    /// <summary>The binary patches the XDF holds (change bytes at fixed places); none when it has none or they cannot be read.</summary>
    public IReadOnlyList<Core.PatchDefinition> Patches { get; private set; } = Array.Empty<Core.PatchDefinition>();
    public XdfDefinition Definition { get; private set; }

    /// <summary>The definitions as they were read from the XDF file; never changed.</summary>
    public IReadOnlyList<Core.TableDefinition> LoadedTables { get; }

    /// <summary>Swaps in an edited set of definitions. The BIN's bytes are not touched.</summary>
    public void ReplaceTables(IReadOnlyList<Core.TableDefinition> tables)
    {
        Definition = XdfParser.FromTables(Definition.Title, Definition.Description, tables);
        _byName.Clear();
        foreach (var item in Definition.Items) _byName.TryAdd(item.Name, item.Def);
    }
    /// <summary>The BIN as it was opened, to say what was changed before it is saved.</summary>
    public byte[] OriginalBytes { get; private set; }

    /// <summary>After a save, what was saved is the new baseline, so the corrected checksum bytes are not reported as edits next time.</summary>
    public void MarkSavedBaseline() => OriginalBytes = (byte[])_bytes.Clone();

    /// <summary>Resolves a "ref:'name'" in an equation to the named item's current value.</summary>
    public double ResolveReference(string name) => Resolve(name);
    public int Length => _bytes.Length;
    public byte[] Bytes => _bytes;

    public static CalibrationImage Load(string binPath, string xdfPath)
    {
        var definition = XdfParser.Load(xdfPath);
        var bytes = File.ReadAllBytes(binPath);
        var image = new CalibrationImage(binPath, xdfPath, definition, bytes);
        try { image.Patches = PcmSuite.Tuning.Core.Parsers.XdfParser.ParsePatches(xdfPath); }
        catch { /* an XDF with unreadable patches still opens; it just lists none */ }
        return image;
    }

    /// <summary>Resolves a "ref:'name'" in an equation to the named item's current value.</summary>
    private double Resolve(string name) =>
        _byName.TryGetValue(name, out var def) ? def.GetScaledValue(_bytes, 0, 0) : 1.0;

    public TableData ReadTable(XdfItem item)
    {
        var def = item.Def;
        var values = new double[item.Rows, item.Columns];
        for (var r = 0; r < item.Rows; r++)
        for (var c = 0; c < item.Columns; c++)
            values[r, c] = def.GetScaledValue(_bytes, r, c, Resolve);

        return new TableData
        {
            Name = item.Name,
            Description = item.Description,
            Units = item.Units,
            RowAxis = AxisLabels(def.YAxis, def.YLabels, def.YLabelsAreReal, item.Rows),
            ColumnAxis = AxisLabels(def.XAxis, def.XLabels, def.XLabelsAreReal, item.Columns),
            Values = values
        };
    }

    public void WriteTable(XdfItem item, double[,] values)
    {
        var def = item.Def;
        var rows = Math.Min(item.Rows, values.GetLength(0));
        var columns = Math.Min(item.Columns, values.GetLength(1));
        for (var r = 0; r < rows; r++)
        for (var c = 0; c < columns; c++)
        {
            if (def.Mask != 0)
            {
                var offset = def.CellOffset(r, c);
                var element = def.ReadElement(_bytes, offset);
                def.WriteElement(_bytes, offset, values[r, c] >= 0.5 ? element | def.Mask : element & ~def.Mask);
            }
            else
            {
                def.SetRawValue(_bytes, r, c, def.InverseScale(values[r, c], Resolve));
            }
        }
    }

    /// <summary>Writes edited axis values back into the BIN for axes the XDF stores in the image.</summary>
    public void WriteAxisValues(XdfItem item, bool rowAxis, IReadOnlyList<string> labels)
    {
        var source = rowAxis ? item.Def.YAxis : item.Def.XAxis;
        if (source is null) return;

        var scaler = new Core.TableDefinition
        {
            ElementBits = source.ElementBits,
            IsSigned = source.IsSigned,
            ScalingEquation = source.ScalingEquation
        };
        var size = source.SizeInBytes;
        for (var i = 0; i < source.Count && i < labels.Count; i++)
        {
            if (!double.TryParse(labels[i], NumberStyles.Any, CultureInfo.InvariantCulture, out var value)) continue;
            var raw = (long)scaler.InverseScale(value);
            var offset = source.ElementOffset(i);
            if (offset < 0 || offset + size > _bytes.Length) continue;
            for (var b = 0; b < size; b++)
            {
                var shift = source.IsBigEndian ? 8 * (size - 1 - b) : 8 * b;
                _bytes[offset + b] = (byte)((raw >> shift) & 0xFF);
            }
        }
    }

    public void Save(string path)
    {
        File.WriteAllBytes(path, _bytes);
        BinPath = path;
    }

    private IReadOnlyList<string> AxisLabels(Core.AxisSource? source, List<string> fixedLabels, bool real, int count)
    {
        var labels = new string[count];
        for (var i = 0; i < count; i++)
            labels[i] = source != null ? source.Label(_bytes, i, Resolve)
                : real && i < fixedLabels.Count ? fixedLabels[i]
                : i.ToString(CultureInfo.InvariantCulture);
        return labels;
    }
}
