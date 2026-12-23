using System.Globalization;
using PcmSuite.Tuner.UI.ViewModels;
using PcmSuite.Tune;

namespace PcmSuite.Tuner.UI.Services;

/// <summary>One live reading: what it is, its units and its current number.</summary>
public readonly record struct LiveReading(string Id, string Name, string Units, double Value);

/// <summary>
/// Works out which cell of an open table the engine is in right now, from the live engine speed and manifold pressure
/// (PcmTuner's live trace rules). It only reads; nothing here touches the PCM or the BIN.
/// </summary>
public static class LiveCell
{
    /// <summary>True when this table can show a live cell: RPM on one axis, manifold pressure on the other, both axes numbers. Otherwise the reason is in <paramref name="status"/>.</summary>
    public static bool Supports(TableDocumentViewModel doc, out string status) => Axes(doc, out status) is not null;

    private static (double[] RpmAxis, double[] LoadAxis, bool XIsRpm)? Axes(TableDocumentViewModel doc, out string status)
    {
        status = "";
        if (doc.Table.RowCount < 2 || doc.Table.ColumnCount < 2)
        {
            status = "The live cell needs a table with several rows and columns.";
            return null;
        }

        var xTitle = doc.ColumnAxisUnits ?? "";
        var yTitle = doc.RowAxisUnits ?? "";
        var xRpm = IsRpm(xTitle);
        var yRpm = IsRpm(yTitle);
        if (xRpm == yRpm)
        {
            status = $"Cannot tell which axis is engine speed (axes: '{xTitle}' and '{yTitle}').";
            return null;
        }

        var loadTitle = xRpm ? yTitle : xTitle;
        if (!IsMap(loadTitle))
        {
            status = $"The other axis is '{loadTitle}'. The live cell supports tables whose load axis is manifold pressure (kPa).";
            return null;
        }

        var columns = Numbers(doc.XAxisLabels);
        var rows = Numbers(doc.YAxisLabels);
        if (columns is null || rows is null)
        {
            status = "This table's axis labels are not numbers, so the live cell cannot be found.";
            return null;
        }

        return (xRpm ? columns : rows, xRpm ? rows : columns, xRpm);
    }

    /// <summary>The row and column of the live cell, or null (with the reason in <paramref name="status"/>).</summary>
    public static (int Row, int Column)? Find(TableDocumentViewModel doc, IReadOnlyList<LiveReading> values, out string status)
    {
        if (Axes(doc, out status) is not { } axes) return null;
        var (rpmAxis, loadAxis, xRpm) = axes;

        var rpm = values.FirstOrDefault(v => (IsRpm(v.Id) || IsRpm(v.Name)) && !IsTarget(v));
        var map = values.FirstOrDefault(v => IsMapReading(v.Id) || IsMapReading(v.Name));
        if (rpm.Id is null || map.Id is null)
        {
            status = "The logger is not reading engine speed and MAP.";
            return null;
        }

        var load = map.Value;
        if (map.Units.Contains("psi", StringComparison.OrdinalIgnoreCase)) load *= 6.894757;
        else if (map.Units.Contains("inhg", StringComparison.OrdinalIgnoreCase)) load *= 3.386389;
        else if (map.Units.Contains("bar", StringComparison.OrdinalIgnoreCase)) load *= 100;

        var rpmCell = LogBinning.Nearest(rpmAxis, rpm.Value);
        var loadCell = LogBinning.Nearest(loadAxis, load);
        if (rpmCell < 0 || loadCell < 0)
        {
            status = $"{rpm.Value:0} rpm, {load:0.#} kPa: outside this table";
            return null;
        }

        status = $"{rpm.Value:0} rpm, {load:0} kPa";
        return xRpm ? (loadCell, rpmCell) : (rpmCell, loadCell);
    }

    private static double[]? Numbers(IList<string> labels)
    {
        var result = new double[labels.Count];
        for (var i = 0; i < labels.Count; i++)
            if (!double.TryParse(labels[i], NumberStyles.Float, CultureInfo.InvariantCulture, out result[i])) return null;
        return result;
    }

    private static bool IsTarget(LiveReading v) =>
        v.Name.Contains("target", StringComparison.OrdinalIgnoreCase) || v.Name.Contains("desired", StringComparison.OrdinalIgnoreCase)
        || v.Id.Contains("target", StringComparison.OrdinalIgnoreCase) || v.Id.Contains("desired", StringComparison.OrdinalIgnoreCase);

    private static bool IsRpm(string text) =>
        text.Contains("rpm", StringComparison.OrdinalIgnoreCase)
        || text.Contains("engine speed", StringComparison.OrdinalIgnoreCase)
        || text.Contains("enginespeed", StringComparison.OrdinalIgnoreCase);

    private static bool IsMap(string text) =>
        text.Contains("kpa", StringComparison.OrdinalIgnoreCase)
        || text.Contains("map", StringComparison.OrdinalIgnoreCase)
        || text.Contains("manifold", StringComparison.OrdinalIgnoreCase);

    private static bool IsMapReading(string text) =>
        (text.Contains("mapsensor", StringComparison.OrdinalIgnoreCase)
         || text.Contains("map sensor", StringComparison.OrdinalIgnoreCase)
         || text.Contains("manifold absolute", StringComparison.OrdinalIgnoreCase))
        && !text.Contains("target", StringComparison.OrdinalIgnoreCase)
        && !text.Contains("desired", StringComparison.OrdinalIgnoreCase);
}
