using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PcmHacking;

namespace PcmSuite.Tune;

/// <summary>One cell of the table with a proposed new value.</summary>
public sealed class VeCellResult
{
    public int Row { get; init; }

    public int Column { get; init; }

    public string Where { get; init; } = string.Empty;

    public int Samples { get; init; }

    public double Percent { get; init; }

    public double NewScaled { get; init; }

    public string Change { get; init; } = string.Empty;
}

/// <summary>
/// Suggests corrections for the open table (for example the main VE table) from a log file written by
/// the Logger. Each logged sample is placed in the nearest cell of the table, using the table's own
/// axes; the cell's correction is the average over its samples. Nothing changes until Apply.
/// </summary>
public sealed partial class VeWizardViewModel : ObservableObject
{
    private readonly ValueEditorViewModel editor;
    private LoggedData? log;
    private double[]? elapsed;

    [ObservableProperty] private string _logName = "No log loaded";
    [ObservableProperty] private string _status = "Choose a log file written by the Logger.";
    [ObservableProperty] private int _rpmIndex = -1;
    [ObservableProperty] private int _loadIndex = -1;
    [ObservableProperty] private int _valueIndex = -1;
    [ObservableProperty] private int _trimIndex;       // 0 = none (in the optional list)
    [ObservableProperty] private int _mode;            // 0 = air/fuel or lambda, 1 = fuel trims
    [ObservableProperty] private double _target = 14.7;
    [ObservableProperty] private int _minSamples = 5;
    [ObservableProperty] private double _maxChange = 15;
    [ObservableProperty] private bool _rpmOnColumns;

    // Samples to leave out. Each column choice is in the optional list (0 = none, so rule off).
    [ObservableProperty] private int _coolantIndex;
    [ObservableProperty] private double _minCoolant = 160;
    [ObservableProperty] private int _throttleIndex;
    [ObservableProperty] private double _maxThrottleRate = 50;
    [ObservableProperty] private int _injectorIndex;
    [ObservableProperty] private double _steadyMs;
    [ObservableProperty] private double _delayMs;
    [ObservableProperty] private int _otherTrimIndex;      // the other bank's short term trim (optional list)
    [ObservableProperty] private int _otherLongTrimIndex;  // the other bank's long term trim (optional list)
    [ObservableProperty] private int _loopIndex;
    [ObservableProperty] private int _enrichmentIndex;
    [ObservableProperty] private string _mafWarning = string.Empty;
    [ObservableProperty] private bool _hasResults;
    [ObservableProperty] private string _summary = string.Empty;

    public VeWizardViewModel(ValueEditorViewModel editor)
    {
        this.editor = editor;
        this.RpmOnColumns = !(editor.YAxisTitle ?? string.Empty).Contains("rpm", StringComparison.OrdinalIgnoreCase);
    }

    public string TableName => this.editor.Name;

    public ObservableCollection<string> Headings { get; } = new();

    public ObservableCollection<string> HeadingsOptional { get; } = new();

    public ObservableCollection<VeCellResult> Results { get; } = new();

    public bool IsAfrMode => this.Mode == 0;

    public bool IsTrimMode => this.Mode == 1;

    public bool HasMafWarning => this.MafWarning.Length > 0;

    partial void OnMafWarningChanged(string value) => this.OnPropertyChanged(nameof(this.HasMafWarning));

    partial void OnModeChanged(int value)
    {
        this.OnPropertyChanged(nameof(this.IsAfrMode));
        this.OnPropertyChanged(nameof(this.IsTrimMode));
    }

    // Words such as "Open" and "Active", by column; PCM Hammer's reader keeps only numbers.
    private readonly Dictionary<int, string[]> words = new();

    /// <summary>The log has readable elapsed times, so the throttle, steady and delay settings can work.</summary>
    [ObservableProperty] private bool _hasTiming = true;   // no warning until a log has been read and found to lack times

    // A coolant reading in Fahrenheit and one in Celsius need very different limits, so picking the column sets a sensible one.
    partial void OnCoolantIndexChanged(int value)
    {
        if (this.log != null && value > 0)
        {
            string units = this.log.Columns[value - 1].Units;
            this.MinCoolant = units.Contains('F', StringComparison.OrdinalIgnoreCase) ? 160 : 70;
        }
    }

    public async Task LoadAsync(string path)
    {
        try
        {
            LoggedData data = await Task.Run(() =>
            {
                using StreamReader reader = new(path);
                return LogFileReader.Read(reader);
            });

            this.log = data;
            this.elapsed = await Task.Run(() => LogTiming.ReadElapsedSeconds(path, data.Samples.Count));
            this.HasTiming = this.elapsed != null;
            this.words.Clear();
            for (int i = 0; i < data.Columns.Count; i++)
            {
                string heading = data.Columns[i].Heading;
                if ((heading.Contains("loop status", StringComparison.OrdinalIgnoreCase) || heading.Contains("power enrichment", StringComparison.OrdinalIgnoreCase))
                    && LogTiming.ReadTextColumn(path, i, data.Samples.Count) is { } text)
                {
                    this.words[i] = text;
                }
            }
            this.LogName = Path.GetFileName(path);
            this.Headings.Clear();
            this.HeadingsOptional.Clear();
            this.HeadingsOptional.Add("(none)");
            foreach (LoggedColumn c in data.Columns)
            {
                this.Headings.Add(c.Heading);
                this.HeadingsOptional.Add(c.Heading);
            }

            this.RpmIndex = LogBinning.FindColumn(data, "engine speed", "rpm");
            this.LoadIndex = LogBinning.FindColumn(data, "manifold", "map", "load");
            int wideband = LogBinning.FindColumn(data, "air/fuel", "afr", "lambda", "wideband");
            (int shortLeft, int shortRight) = Banks(data, "short term", "stft");
            (int longLeft, int longRight) = Banks(data, "long term", "ltft");
            this.ValueIndex = wideband >= 0 ? wideband : shortLeft;
            this.TrimIndex = longLeft + 1;
            this.OtherTrimIndex = shortRight + 1;
            this.OtherLongTrimIndex = longRight + 1;
            this.LoopIndex = this.words.Keys.Where(i => data.Columns[i].Heading.Contains("loop", StringComparison.OrdinalIgnoreCase)).Select(i => i + 1).FirstOrDefault();
            this.EnrichmentIndex = this.words.Keys.Where(i => data.Columns[i].Heading.Contains("enrichment", StringComparison.OrdinalIgnoreCase)).Select(i => i + 1).FirstOrDefault();
            this.MafWarning = DescribeMaf(data, LogBinning.FindColumn(data, "engine speed", "rpm"));
            this.Mode = this.ValueIndex >= 0 && data.Columns[this.ValueIndex].Name.Contains("term", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

            // The rules that keep the numbers honest: on whenever the log has the column for them.
            int coolant = LogBinning.FindColumn(data, "coolant", "ect");
            this.CoolantIndex = coolant < 0 ? 0 : coolant + 1;
            int throttle = LogBinning.FindColumn(data, "throttle", "tps");
            this.ThrottleIndex = throttle < 0 ? 0 : throttle + 1;
            int injector = LogBinning.FindColumn(data, "injector pwm", "idc", "injector");
            this.InjectorIndex = injector < 0 ? 0 : injector + 1;
            this.SteadyMs = 0;
            this.DelayMs = 0;

            this.Results.Clear();
            this.HasResults = false;
            this.Status = $"{data.Samples.Count:N0} samples, {data.Columns.Count} columns" +
                          (data.MalformedRows > 0 ? $" ({data.MalformedRows} unreadable rows skipped)" : string.Empty) +
                          ". Check the column choices, then press Calculate.";
        }
        catch (Exception ex)
        {
            this.Status = "Could not read the log: " + ex.Message;
        }
    }

    public void Calculate()
    {
        this.Results.Clear();
        this.HasResults = false;
        if (this.log == null || this.RpmIndex < 0 || this.LoadIndex < 0 || this.ValueIndex < 0)
        {
            this.Status = "Pick the RPM, load and measurement columns first.";
            return;
        }

        if (this.Mode == 0 && this.Target <= 0)
        {
            this.Status = "Enter a target above zero (14.7 for air/fuel, 1.0 for lambda).";
            return;
        }

        if (!LogBinning.TryReadAxes(this.editor, out double[] colAxis, out double[] rowAxis, out string axisError))
        {
            this.Status = axisError;
            return;
        }

        int rows = this.editor.Rows;
        int cols = this.editor.Columns;
        int trimColumn = this.TrimIndex - 1;
        int otherShort = this.OtherTrimIndex - 1;
        int otherLong = this.OtherLongTrimIndex - 1;
        int valueColumn = this.ValueIndex;
        bool afr = this.Mode == 0;
        double target = this.Target;

        LoggedData data = this.log;
        // Leave out the samples that cannot say what the table should hold.
        double[] loadAxis = this.RpmOnColumns ? rowAxis : colAxis;
        double loadSpan = loadAxis.Length > 1 ? loadAxis.Max() - loadAxis.Min() : 0;
        SampleFilterSettings rules = new()
        {
            CoolantIndex = this.CoolantIndex - 1,
            MinCoolant = this.MinCoolant,
            ThrottleIndex = this.ThrottleIndex - 1,
            MaxThrottleRate = this.MaxThrottleRate,
            InjectorIndex = this.InjectorIndex - 1,
            FuelCutBelow = this.InjectorIndex > 0 && data.Columns[this.InjectorIndex - 1].Units.Contains('%') ? 1.0 : 0.3,
            SteadyMs = this.SteadyMs,
            LoadTolerance = Math.Max(1, loadSpan * 0.05),

            // Open loop and enrichment only spoil the trims. Wideband tuning is often done in open loop on purpose.
            OpenLoop = afr ? null : this.Flags(this.LoopIndex - 1, "Open"),
            Enrichment = afr ? null : this.Flags(this.EnrichmentIndex - 1, "Active"),
        };
        SampleFilterResult filtered = SampleFilter.Evaluate(data, this.elapsed, rules, this.RpmIndex, this.LoadIndex);

        // A wideband reads the exhaust a moment after the burn, so for air/fuel the reading that belongs to a sample is a later one.
        int[]? later = afr && this.DelayMs > 0 && this.elapsed != null ? SampleFilter.DelayedIndex(this.elapsed, this.DelayMs) : null;

        // Each sample becomes a fuel correction factor; one the wizard cannot use (no reading, or a factor of zero or less) returns NaN and is skipped.
        CellStats stats = LogBinning.Bin(
            this.log,
            this.RpmIndex,
            this.LoadIndex,
            (index, sample) =>
            {
                double[] reading = sample;
                if (later != null)
                {
                    if (later[index] < 0)
                    {
                        return double.NaN;
                    }

                    reading = data.Samples[later[index]];
                }

                double factor;
                if (afr)
                {
                    factor = reading[valueColumn] / target;
                }
                else
                {
                    // Each bank is short term plus long term; with two banks, the average of the two.
                    double first = reading[valueColumn] + (trimColumn >= 0 ? sample[trimColumn] : 0);
                    double second = otherShort < 0 ? double.NaN : sample[otherShort] + (otherLong >= 0 ? sample[otherLong] : 0);
                    double total = double.IsNaN(second) ? first : double.IsNaN(first) ? second : (first + second) / 2;
                    factor = 1 + total / 100.0;
                }

                return double.IsNaN(factor) || factor <= 0 ? double.NaN : factor;
            },
            colAxis,
            rowAxis,
            this.RpmOnColumns,
            filtered.Accepted);
        int used = stats.Used;
        int outside = stats.Outside;
        int[,] count = stats.Count;
        double[,] sum = stats.Sum;

        double limit = this.MaxChange / 100.0;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                if (count[r, c] < Math.Max(1, this.MinSamples))
                {
                    continue;
                }

                double factor = Math.Clamp(sum[r, c] / count[r, c], 1 - limit, 1 + limit);
                double old = this.editor.Scaled(r, c);
                double next = old * factor;
                double percent = (factor - 1) * 100;
                this.Results.Add(new VeCellResult
                {
                    Row = r,
                    Column = c,
                    Where = $"{this.editor.ColumnLabel(c)}  x  {this.editor.RowLabel(r)}",
                    Samples = count[r, c],
                    Percent = percent,
                    NewScaled = next,
                    Change = $"{old:0.##} → {next:0.##}   ({(percent >= 0 ? "+" : string.Empty)}{percent:0.0}%)",
                });
            }
        }

        this.HasResults = this.Results.Count > 0;
        this.Summary = this.HasResults
            ? $"{this.Results.Count} cell(s) have at least {this.MinSamples} samples. {used:N0} samples used" +
              (outside > 0 ? $", {outside:N0} fell outside the table" : string.Empty) + "."
            : "No cell has enough samples. Lower the minimum, or log more driving in the table's range.";
        if (filtered.TotalRejected > 0)
        {
            this.Summary += $" Left out: {filtered.Describe()}.";
        }

        if (!afr && rules.OpenLoop == null && rules.Enrichment == null)
        {
            this.Summary += " No loop status or power enrichment column is chosen, so open-loop samples could not be left out.";
        }

        if (filtered.SkippedForWantOfTime)
        {
            this.Summary += " This log has no readable elapsed times, so the throttle and steady rules were skipped.";
        }

        // The summary line already says what happened; this one says what to do next.
        this.Status = this.HasResults ? "Review the corrections, then Apply to table." : "Nothing to apply.";
    }

    private bool[]? Flags(int column, string word) =>
        this.words.TryGetValue(column, out string[]? text)
            ? text.Select(t => t.Equals(word, StringComparison.OrdinalIgnoreCase)).ToArray()
            : null;

    // The columns for the two banks of a trim: left (or bank 1) first, right (or bank 2) second; -1 for one that is not there.
    private static (int Left, int Right) Banks(LoggedData data, params string[] words)
    {
        List<int> found = new();
        for (int i = 0; i < data.Columns.Count; i++)
        {
            string heading = data.Columns[i].Heading;
            if (words.Any(w => heading.Contains(w, StringComparison.OrdinalIgnoreCase)))
            {
                found.Add(i);
            }
        }

        int Pick(string side, string bank) => found
            .Where(i => data.Columns[i].Heading.Contains(side, StringComparison.OrdinalIgnoreCase)
                        || data.Columns[i].Heading.Contains(bank, StringComparison.OrdinalIgnoreCase))
            .DefaultIfEmpty(-1)
            .First();

        int left = Pick("left", "bank 1");
        int right = Pick("right", "bank 2");
        if (left < 0)
        {
            left = found.Where(i => i != right).DefaultIfEmpty(-1).First();
        }

        return (left, right);
    }

    private static string DescribeMaf(LoggedData data, int rpmIndex)
    {
        for (int i = 0; i < data.Columns.Count; i++)
        {
            string heading = data.Columns[i].Heading;
            string units = data.Columns[i].Units;
            if (!heading.Contains("maf", StringComparison.OrdinalIgnoreCase)
                || !(units.StartsWith("g/s", StringComparison.OrdinalIgnoreCase) || units.Equals("Hz", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            // Above 1 (g/s or Hz) with the engine turning: the sensor is reading air.
            bool reading = data.Samples.Any(s => s[i] > 1 && (rpmIndex < 0 || s[rpmIndex] > 0));
            return reading
                ? "The MAF sensor is reading in this log. If the PCM was fuelling from it, the corrections mostly reflect MAF and injector error, " +
                  "not the VE table. VE is normally tuned in speed density."
                : string.Empty;
        }

        return string.Empty;
    }

    /// <summary>Put the proposed values into the open table as one undoable edit.</summary>
    public int Apply() =>
        this.editor.ApplyBatch(this.Results.Select(r => (r.Row, r.Column, r.NewScaled)), "VE wizard corrections");
}
