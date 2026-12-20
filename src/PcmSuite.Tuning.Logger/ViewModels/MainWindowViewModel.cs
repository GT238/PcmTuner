using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PcmHacking;
using PCMLoggerAvalonia.Services;
// On the android target Android.App.Application is also in scope; this keeps Application meaning
// Avalonia's (harmless on desktop, where it is the only Application).
using Application = Avalonia.Application;

namespace PCMLoggerAvalonia.ViewModels;

/// <summary>
/// The logger's main view model. "Dumb front-end": it drives the shared PcmLibrary backend (device
/// connect, profile loading, LoggingController) and exposes observable state for the view. All the
/// protocol/logging work lives in PcmLibrary; this only connects the pieces and marshals rows to the
/// UI thread.
/// </summary>
public partial class MainWindowViewModel : ViewModelBase
{
    private readonly StatusLogger _logger;

    private Device? _device;
    private Vehicle? _vehicle;
    private uint _osid;
    private ParameterDatabase? _database;
    private LogProfile? _profile;
    private LoggingController? _controller;

    // parameter id -> its row/gauge, so each reading updates in place rather than rebuilding the list.
    private readonly Dictionary<string, ReadingRow> _rowsById = new();

    // A synthetic "Query time" row pinned to the bottom of the live-value pane (the ms between rows),
    // as the WinForms logger shows. Not a real PID, so it is not in _rowsById; updated per row.
    private readonly ReadingRow _queryTimeRow = new("__querytime", "Query time", "ms");
    private DateTime _lastRowTime;

    // A parameter can drive more than one gauge (e.g. the same PID shown twice), so each id maps to a
    // list - otherwise repointing a gauge onto a parameter another gauge already shows leaves one unfed.
    private readonly Dictionary<string, List<GaugeTile>> _gaugesById = new();
    private readonly Dictionary<string, List<MonitorSeries>> _seriesByPid = new();

    // The package the dashboard/monitors came from, so Save can update its gauges and write it back.
    private LoggerPackage _sourcePackage = DefaultLoggerPackage.Create();

    [ObservableProperty]
    private string _statusText = "Not connected.";

    [ObservableProperty]
    private string _profileName = "(no profile)";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConnectButtonText))]
    private bool _isConnected;

    /// <summary>The single Connect/Disconnect button's caption, as the WinForms logger does.</summary>
    public string ConnectButtonText => this.IsConnected ? "Disconnect" : "Connect";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StartStopButtonText))]
    private bool _isLogging;

    /// <summary>The single Start/Stop Logging button's caption.</summary>
    public string StartStopButtonText => this.IsLogging ? "Stop Logging" : "Start Logging";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecordButtonText))]
    private bool _isRecording;

    public string RecordButtonText => this.IsRecording ? "Stop Recording" : "Record";

    // --- Configuration tab (mirrors the WinForms PcmLogger Configuration tab) --------------------

    // The "View" checkboxes (same row/order as WinForms: Debug, Dashboard, Monitors, PIDs, Zoom).
    // PIDs toggles the always-visible live-value pane on the right; the others show/hide their tabs.
    // Configuration, Parameters and Trouble Codes are always available.
    [ObservableProperty] private bool _showDebug = true;
    [ObservableProperty] private bool _showDashboard = true;
    [ObservableProperty] private bool _showMonitors = true;
    [ObservableProperty] private bool _showPids = false;

    // Zoom shows the parameters flagged Zoom in a large white-on-black readout (the WinForms Zoom view).
    [ObservableProperty] private bool _showZoom;

    /// <summary>Enabled parameters flagged Zoom, for the big Zoom display. Shares the same ReadingRow
    /// instances as the live-value pane, so they update together.</summary>
    public ObservableCollection<ReadingRow> ZoomedReadings { get; } = new();

    [ObservableProperty] private bool _hasZoomedReadings;

    /// <summary>The library's debug messages, shown on the Debug tab.</summary>
    public ObservableCollection<string> DebugMessages { get; } = new();

    /// <summary>Every supported PID as a selectable row (the Parameters tab). Source of truth for what
    /// is logged - the enabled rows build the log columns.</summary>
    public ObservableCollection<ParameterRow> ParameterRows { get; } = new();

    /// <summary>Search text for the Parameters tab; rows whose name doesn't contain it are hidden.</summary>
    [ObservableProperty] private string _parameterFilter = string.Empty;

    partial void OnParameterFilterChanged(string value)
    {
        string needle = (value ?? string.Empty).Trim();
        foreach (ParameterRow row in this.ParameterRows)
        {
            row.MatchesFilter = needle.Length == 0
                || row.Name.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    // Where recordings are written (the "Paths" section). Defaults to the user's Documents folder,
    // as the WinForms logger does.
    [ObservableProperty] private string _logFolder =
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    // Start logging automatically once connected and a profile is open (the "Options" section).
    [ObservableProperty] private bool _autoStartLogging;

    // A short description of the chosen interface, shown in the Devices section.
    [ObservableProperty] private string _deviceSummary = "No device selected.";

    /// <summary>Recompose the Devices-section summary from the current selection.</summary>
    public void UpdateDeviceSummary()
    {
        if (this.UseJ2534)
        {
            this.DeviceSummary = string.IsNullOrEmpty(this.SelectedJ2534Device)
                ? "J2534 (no device selected)"
                : "J2534: " + this.SelectedJ2534Device;
        }
        else
        {
            this.DeviceSummary = string.IsNullOrEmpty(this.SelectedPortName)
                ? "Serial (auto-detect port)"
                : (this.SelectedDeviceType ?? "Auto-detect") + " on " + this.SelectedPortName;
        }
    }

    [RelayCommand]
    private async Task SetLogFolder()
    {
        IStorageProvider? storage = GetStorageProvider();
        if (storage == null)
        {
            return;
        }

        IReadOnlyList<IStorageFolder> folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose the log folder",
            AllowMultiple = false,
        });

        if (folders.Count > 0)
        {
            this.LogFolder = folders[0].Path.LocalPath;
            this.StatusText = "Log folder set to " + this.LogFolder;
        }
    }

    [RelayCommand]
    private async Task OpenLogFolder()
    {
        try
        {
            Directory.CreateDirectory(this.LogFolder);
            ILauncher? launcher = GetLauncher();
            if (launcher != null)
            {
                await launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(this.LogFolder));
            }
        }
        catch (Exception exception)
        {
            this.StatusText = "Could not open the log folder: " + exception.Message;
        }
    }

    public ObservableCollection<ReadingRow> Readings { get; } = new();

    /// <summary>Gauges from the shared dashboard layout (DefaultLoggerPackage).</summary>
    public ObservableCollection<GaugeTile> Gauges { get; } = new();

    /// <summary>Strip-chart monitors from the shared package (Engine, Fuelling).</summary>
    public ObservableCollection<MonitorTab> Monitors { get; } = new();

    [ObservableProperty]
    private MonitorTab? _selectedMonitor;

    /// <summary>When true the monitor view is frozen: new samples are not added to the traces.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PauseButtonText))]
    private bool _isMonitorPaused;

    public string PauseButtonText => this.IsMonitorPaused ? "Resume" : "Pause";

    // --- Log playback (scrub through a loaded log) ------------------------------------------------
    private readonly Dictionary<string, List<(DateTime T, double V)>> _playbackPoints = new();
    private DateTime _playbackStart;

    /// <summary>True while a loaded log is shown on the strip chart (the scrub bar is visible).</summary>
    [ObservableProperty] private bool _isPlayback;

    /// <summary>The loaded log's length in seconds (the scrub slider's maximum).</summary>
    [ObservableProperty] private double _playbackMaxSeconds;

    /// <summary>The scrub position in seconds from the log start (bound to the slider).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlaybackPositionText))]
    private double _playbackSeconds;

    /// <summary>The chart's right-edge time during playback (null when live).</summary>
    [ObservableProperty] private DateTime? _playbackNow;

    public string PlaybackPositionText =>
        $"{FormatSeconds(this.PlaybackSeconds)} / {FormatSeconds(this.PlaybackMaxSeconds)}";

    partial void OnPlaybackSecondsChanged(double value)
    {
        if (this.IsPlayback)
        {
            this.PlaybackNow = _playbackStart + TimeSpan.FromSeconds(value);
            this.UpdatePlaybackGauges();
        }
    }

    private static string FormatSeconds(double seconds)
    {
        if (seconds < 0 || double.IsNaN(seconds))
        {
            seconds = 0;
        }

        int total = (int)Math.Round(seconds);
        return $"{total / 60}:{total % 60:00}";
    }

    [RelayCommand]
    private void ToggleMonitorPause() => this.IsMonitorPaused = !this.IsMonitorPaused;

    /// <summary>Clear the strip chart: close a loaded log if one is shown, else discard the live
    /// history and resume (Clear Log).</summary>
    [RelayCommand]
    private void ClearLog()
    {
        if (this.IsPlayback)
        {
            this.ExitPlayback();
            this.StatusText = "Playback closed.";
            return;
        }

        foreach (MonitorTab tab in this.Monitors)
        {
            tab.Clear();
        }

        this.IsMonitorPaused = false;
        this.StatusText = "Strip chart cleared.";
    }

    /// <summary>Load a saved CSV log and show it on the strip chart, paused (Load Log). The parsing is
    /// the shared <see cref="LogFileReader"/>; the end of the log is aligned to now so it sits in the
    /// window, and widening the window reveals more.</summary>
    [RelayCommand]
    private async Task LoadLog()
    {
        if (this.IsLogging)
        {
            this.StatusText = "Stop logging before loading a saved log.";
            return;
        }

        IStorageProvider? storage = GetStorageProvider();
        if (storage == null)
        {
            return;
        }

        IReadOnlyList<IStorageFile> files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open a saved log",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Log files (*.csv)") { Patterns = new[] { "*.csv" } },
                new FilePickerFileType("All files") { Patterns = new[] { "*" } },
            },
        });

        if (files.Count == 0)
        {
            return;
        }

        string path = files[0].Path.LocalPath;
        try
        {
            LoggedData data;
            using (StreamReader reader = new StreamReader(path))
            {
                data = LogFileReader.Read(reader);
            }

            if (data.Samples.Count == 0)
            {
                this.StatusText = "That log has no rows.";
                return;
            }

            this.StartPlayback(data, Path.GetFileName(path));
            string skipped = data.MalformedRows > 0 ? $", {data.MalformedRows} unreadable rows skipped" : string.Empty;
            this.StatusText =
                $"Loaded '{Path.GetFileName(path)}': {data.Samples.Count} frames, {data.Columns.Count} columns{skipped}.";
        }
        catch (Exception exception)
        {
            this.StatusText = "Unable to open that log: " + exception.Message;
        }
    }

    /// <summary>Show a loaded log the same way live data is shown: one trace and one gauge per column in
    /// the recording, with the scrub bar over its time span. The display is built from what was recorded,
    /// not from whatever is currently selected.</summary>
    internal void StartPlayback(LoggedData data, string name)
    {
        Dictionary<string, string> nameToId = new(StringComparer.OrdinalIgnoreCase);
        if (_database != null)
        {
            foreach (Parameter parameter in _database.ListParametersBySupportedOs(_osid))
            {
                nameToId[parameter.Name] = parameter.Id;
            }
        }

        List<DisplayItem> items = new();
        _playbackPoints.Clear();
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < data.Columns.Count; i++)
        {
            string columnName = data.Columns[i].Name;
            string id = nameToId.TryGetValue(columnName, out string? resolved) ? resolved : columnName;
            if (!seen.Add(id))
            {
                continue;
            }

            List<(DateTime T, double V)> points = new(data.Samples.Count);
            for (int r = 0; r < data.Samples.Count; r++)
            {
                points.Add((data.Timestamps[r], data.Samples[r][i]));
            }

            // The parameter's own scale when it is known (connected), so a trace reads as it did live;
            // otherwise the span of the recorded values.
            Conversion? known = this.ParameterRows.FirstOrDefault(r => r.Id == id)?.Parameter.Conversions
                .FirstOrDefault(c => c.Units == data.Columns[i].Units);
            (double low, double high) = known != null && known.HasRange
                ? (known.RangeLow, known.RangeHigh)
                : ColumnRange(data, i);
            double span = high - low;
            int digits = known != null ? DigitsOf(known.Format) : span >= 1000 ? 0 : span >= 100 ? 1 : 2;
            items.Add(new DisplayItem(id, columnName, data.Columns[i].Units, low, high, digits, false, null));
            _playbackPoints[id] = points;
        }

        this.BuildDisplay(items, keepHistory: false);
        foreach (DisplayItem item in items)
        {
            if (_seriesByPid.TryGetValue(item.Id, out List<MonitorSeries>? list))
            {
                foreach (MonitorSeries series in list)
                {
                    series.SetPoints(_playbackPoints[item.Id]);
                }
            }
        }

        _playbackStart = data.Timestamps[0];
        DateTime end = data.Timestamps[data.Timestamps.Count - 1];
        this.PlaybackMaxSeconds = Math.Max(0, (end - _playbackStart).TotalSeconds);
        this.IsMonitorPaused = false;             // playback uses PlaybackNow, not the live pause
        this.IsPlayback = true;
        this.PlaybackSeconds = this.PlaybackMaxSeconds;   // start at the end (triggers PlaybackNow)
        this.PlaybackNow = _playbackStart + TimeSpan.FromSeconds(this.PlaybackSeconds);
        this.UpdatePlaybackGauges();
    }

    /// <summary>Set every gauge to the loaded log's value at the play-head.</summary>
    private void UpdatePlaybackGauges()
    {
        if (!this.IsPlayback || this.PlaybackNow == null)
        {
            return;
        }

        DateTime at = this.PlaybackNow.Value;
        foreach (KeyValuePair<string, List<(DateTime T, double V)>> entry in _playbackPoints)
        {
            if (!_gaugesById.TryGetValue(entry.Key, out List<GaugeTile>? gauges))
            {
                continue;
            }

            List<(DateTime T, double V)> points = entry.Value;
            int lo = 0;
            int hi = points.Count - 1;
            int found = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (points[mid].T <= at) { found = mid; lo = mid + 1; } else { hi = mid - 1; }
            }

            if (found < 0)
            {
                continue;
            }

            double value = points[found].V;
            if (double.IsNaN(value))
            {
                continue;
            }

            foreach (GaugeTile gauge in gauges)
            {
                gauge.SetValue(value);
            }
        }
    }

    /// <summary>Min..max of a loaded column (ignoring unparseable values), padded a little.</summary>
    private static (double Low, double High) ColumnRange(LoggedData data, int index)
    {
        double min = double.PositiveInfinity;
        double max = double.NegativeInfinity;
        foreach (double[] sample in data.Samples)
        {
            double v = sample[index];
            if (double.IsNaN(v))
            {
                continue;
            }

            if (v < min) { min = v; }
            if (v > max) { max = v; }
        }

        if (double.IsInfinity(min) || double.IsInfinity(max))
        {
            return (0, 100);
        }

        if (max - min < 1e-6)
        {
            max = min + 1;
        }

        double pad = (max - min) * 0.05;
        return (min - pad, max + pad);
    }

    /// <summary>Zoom the strip chart into a dragged region (playback): narrow the window to the
    /// selection and move the play-head to its right edge.</summary>
    public void ApplyPlaybackZoom(DateTime rightEdge, double windowSeconds)
    {
        if (!this.IsPlayback || this.SelectedMonitor == null)
        {
            return;
        }

        this.SelectedMonitor.WindowSeconds = Math.Max(0.5, Math.Min(300, windowSeconds));
        double seconds = (rightEdge - _playbackStart).TotalSeconds;
        this.PlaybackSeconds = Math.Max(0, Math.Min(this.PlaybackMaxSeconds, seconds));
    }

    /// <summary>Fit the whole loaded log back in view (playback double-click).</summary>
    public void ResetPlaybackZoom()
    {
        if (!this.IsPlayback || this.SelectedMonitor == null)
        {
            return;
        }

        this.SelectedMonitor.WindowSeconds = Math.Max(2, this.PlaybackMaxSeconds);
        this.PlaybackSeconds = this.PlaybackMaxSeconds;
    }

    /// <summary>Leave playback: put the live selection's gauges and traces back.</summary>
    private void ExitPlayback()
    {
        if (this.IsPlayback)
        {
            _playbackPoints.Clear();
            if (this.ParameterRows.Count > 0)
            {
                this.RebuildDisplay();
            }
            else
            {
                this.BuildFromPackage(_sourcePackage);
            }
        }

        this.IsPlayback = false;
        this.PlaybackNow = null;
        this.PlaybackMaxSeconds = 0;
        this.PlaybackSeconds = 0;
    }

    [RelayCommand]
    private void NarrowMonitorWindow()
    {
        if (this.SelectedMonitor is MonitorTab monitor)
        {
            monitor.WindowSeconds = Math.Max(2, monitor.WindowSeconds * 0.8);
        }
    }

    [RelayCommand]
    private void WidenMonitorWindow()
    {
        if (this.SelectedMonitor is MonitorTab monitor)
        {
            monitor.WindowSeconds = Math.Min(300, monitor.WindowSeconds * 1.25);
        }
    }

    /// <summary>Every parameter the connected PCM supports, for the gauge parameter picker.</summary>
    public ObservableCollection<ParameterOption> AvailableParameters { get; } = new();

    // Device selection (from the Select Device dialog). Null port = first found; null type = auto-detect.
    public string? SelectedPortName { get; set; }
    public string? SelectedDeviceType { get; set; }
    public bool UseJ2534 { get; set; }
    public string? SelectedJ2534Device { get; set; }
    public bool Enable4x { get; set; }

    /// <summary>J2534 pass-through drivers only exist on Windows.</summary>
    /// <summary>True where the Tuner has the device layer it needs to reach a PCM (Windows, for now).</summary>
    public static bool DevicesAvailable =>
#if PCM_DEVICES
        true;
#else
        false;
#endif

    /// <summary>Stop logging and let go of the interface when the program closes. Does not touch the screen.</summary>
    public void Shutdown()
    {
        try
        {
            LoggingController? controller = _controller;
            _controller = null;
            if (controller != null)
            {
                controller.RowAvailable -= OnRowAvailable;
                controller.StopAsync().Wait(TimeSpan.FromSeconds(3));
            }
        }
        catch
        {
            // The program is closing: the interface is let go regardless.
        }

        try
        {
            _device?.Dispose();
        }
        catch
        {
        }

        _device = null;
        _vehicle = null;
    }

    public static bool IsJ2534Supported => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

    /// <summary>The serial ports currently present, for the Select Device dialog. Desktop only - the
    /// dialog and its Windows-only PortDiscovery/SerialPortInfo are not built for Android, which uses
    /// its own serial enumeration (see PickSerialPort) and the Android DeviceFactory.</summary>
    public IReadOnlyList<SerialPortInfo> GetSerialPorts() => PortDiscovery.GetPorts(_logger).ToList();

    /// <summary>The installed J2534 devices (Windows only; empty elsewhere).</summary>
    public IReadOnlyList<string> GetJ2534Devices()
    {
        if (!IsJ2534Supported)
        {
            return Array.Empty<string>();
        }

        try
        {
            return J2534DeviceFinder.FindInstalledJ2534DLLs(_logger).Select(d => d.Name).ToList();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }


    /// <summary>Add a new gauge at a default spot (the caller opens the editor to configure it).</summary>
    public GaugeTile AddGauge()
    {
        ParameterOption? first = this.AvailableParameters.FirstOrDefault();
        GaugeLayout layout = new()
        {
            Kind = GaugeKind.Round,
            PidId = first?.Id ?? string.Empty,
            Title = first?.Name ?? "New gauge",
            Units = first?.Units ?? string.Empty,
            RangeLow = 0,
            RangeHigh = 100,
            Digits = 1,
            HasAlarms = false,
            Left = 0.40,
            Top = 0.40,
            Width = 0.20,
            Height = 0.28,
        };

        GaugeTile tile = new(layout);
        this.Gauges.Add(tile);
        this.ReindexGauges();
        return tile;
    }

    /// <summary>Remove a gauge from the dashboard (and stop feeding it).</summary>
    public void RemoveGauge(GaugeTile tile)
    {
        this.Gauges.Remove(tile);
        this.ReindexGauges();
    }

    /// <summary>Rebuild the id-to-gauges map (after a gauge is added, removed or repointed).</summary>
    public void ReindexGauges()
    {
        _gaugesById.Clear();
        foreach (GaugeTile tile in this.Gauges)
        {
            if (string.IsNullOrEmpty(tile.ParameterId))
            {
                continue;
            }

            if (!_gaugesById.TryGetValue(tile.ParameterId, out List<GaugeTile>? list))
            {
                list = new List<GaugeTile>();
                _gaugesById[tile.ParameterId] = list;
            }

            list.Add(tile);
        }
    }

    // While true, parameter-row changes don't rebuild the readings pane (used for bulk updates).
    private bool _suppressReadingRebuild;

    /// <summary>Build the Parameters-tab rows from the supported PIDs and watch them for changes.</summary>
    internal void PopulateParameterRows(IEnumerable<Parameter> parameters)
    {
        this.ParameterRows.Clear();
        foreach (Parameter parameter in parameters)
        {
            ParameterRow row = new(parameter);
            row.PropertyChanged += this.OnParameterRowChanged;
            this.ParameterRows.Add(row);
        }

        this.OnParameterFilterChanged(this.ParameterFilter);
        this.RebuildReadings();
    }

    private void OnParameterRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_suppressReadingRebuild)
        {
            return;
        }

        // Enabling/disabling a parameter or changing its units reshapes the logged set; Zoom only
        // affects the big readout.
        bool affectsLog = e.PropertyName == nameof(ParameterRow.Enabled)
            || e.PropertyName == nameof(ParameterRow.SelectedUnit);

        if (affectsLog || e.PropertyName == nameof(ParameterRow.Zoom))
        {
            this.RebuildReadings();
        }

        if (affectsLog)
        {
            this.ReconfigureIfLogging();
        }
    }

    /// <summary>When logging, push the current selection to the running loop so it reopens the session
    /// with the new columns (hot reconfigure) instead of needing a Stop/Start.</summary>
    private void ReconfigureIfLogging()
    {
        if (_controller == null || !_controller.IsRunning || !this.IsLogging)
        {
            return;
        }

        List<LogColumn> columns = this.BuildSelectedColumns();
        if (columns.Count == 0)
        {
            // Nothing selected: leave the running session alone rather than reopen with no columns.
            return;
        }

        _controller.Reconfigure(columns);
        this.StatusText = $"Updating logged parameters ({columns.Count})...";
    }

    /// <summary>Rebuild the right-hand live-value pane from the currently enabled parameters.</summary>
    private void RebuildReadings()
    {
        this.Readings.Clear();
        this.ZoomedReadings.Clear();
        _rowsById.Clear();
        foreach (ParameterRow row in this.ParameterRows)
        {
            if (!row.Enabled)
            {
                continue;
            }

            ReadingRow reading = new(row.Id, row.Name, row.SelectedUnit);
            this.Readings.Add(reading);
            _rowsById[row.Id] = reading;

            // Same instance drives the big Zoom readout, so it updates with the pane.
            if (row.Zoom)
            {
                this.ZoomedReadings.Add(reading);
            }
        }

        // Query time is always the last row, as the WinForms logger shows.
        this.Readings.Add(_queryTimeRow);

        // Shade every other row (Live Values table and side pane).
        for (int i = 0; i < this.Readings.Count; i++)
        {
            this.Readings[i].IsAlternate = (i % 2) == 1;
        }

        this.HasZoomedReadings = this.ZoomedReadings.Count > 0;

        // The gauges and strip chart follow the same selection.
        if (!this.IsPlayback && this.ParameterRows.Count > 0)
        {
            this.RebuildDisplay();
        }
    }

    /// <summary>The log columns for the enabled parameters - what Start logs.</summary>
    private List<LogColumn> BuildSelectedColumns()
    {
        List<LogColumn> columns = new();
        foreach (ParameterRow row in this.ParameterRows)
        {
            if (!row.Enabled)
            {
                continue;
            }

            LogColumn? column = row.ToColumn();
            if (column != null)
            {
                columns.Add(column);
            }
        }

        return columns;
    }

    /// <summary>
    /// Load the bundled Overview profile on connect, so a sensible default set is pre-selected (the
    /// WinForms logger starts with a default list too). A missing or unreadable default is not fatal.
    /// </summary>
    private void TryLoadDefaultProfile()
    {
        if (_database == null)
        {
            return;
        }

        try
        {
            string path = Path.Combine(PlatformPaths.ResourceDirectory, "Overview.LogProfile");
            if (!File.Exists(path))
            {
                return;
            }

            LogProfileReader reader = new(_database, _osid, _logger);
            _profile = reader.Read(path);
            this.ApplyProfileToParameterRows(_profile);
            this.ProfileName = "Overview (default)";
        }
        catch (Exception exception)
        {
            _logger.AddDebugMessage("Default profile not loaded: " + exception.Message);
        }
    }

    /// <summary>Enable the Parameters-tab rows named by a loaded profile, with its units and zoom.</summary>
    private void ApplyProfileToParameterRows(LogProfile profile)
    {
        _suppressReadingRebuild = true;
        try
        {
            Dictionary<string, ParameterRow> byId = new();
            foreach (ParameterRow row in this.ParameterRows)
            {
                row.Enabled = false;
                byId[row.Id] = row;
            }

            foreach (LogColumn column in profile.Columns)
            {
                if (byId.TryGetValue(column.Parameter.Id, out ParameterRow? row))
                {
                    row.SelectedUnit = column.Conversion.Units;
                    row.Zoom = column.Zoom;
                    row.Enabled = true;
                }
            }
        }
        finally
        {
            _suppressReadingRebuild = false;
        }

        this.RebuildReadings();

        // Opening a profile while logging swaps the whole set; reconfigure the running loop too.
        this.ReconfigureIfLogging();
    }

    // --- Trouble Codes (mirrors the WinForms PcmLogger tab) --------------------------------------
    // The read/clear work lives in the shared PcmLibrary (Vehicle.ReadTroubleCodes / ClearTroubleCodes);
    // this only borrows the bus from the logging loop, calls the backend, and shows the result.

    private DiagnosticCodeDefinitions _codeDefinitions = new();

    /// <summary>What the last read found, so Clear can say what it is about to erase.</summary>
    private IReadOnlyList<DiagnosticCode> _lastReadCodes = Array.Empty<DiagnosticCode>();

    public ObservableCollection<TroubleCodeRow> TroubleCodes { get; } = new();

    [ObservableProperty]
    private string _troubleCodeStatus = "Connect, then read.";

    /// <summary>True while a read or clear is in flight, so the buttons disable.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReadCodes))]
    private bool _isBusyWithCodes;

    /// <summary>The Clear button is offered only once a read has found something to clear.</summary>
    [ObservableProperty]
    private bool _canClearCodes;

    public bool CanReadCodes => !this.IsBusyWithCodes;

    /// <summary>The confirmation text the view shows before clearing (what is about to be erased).</summary>
    public string ClearConfirmationText
    {
        get
        {
            string list = string.Join(
                Environment.NewLine,
                _lastReadCodes.Select(code => code.Kind == DiagnosticCodeKind.Permanent
                    ? code + "  (permanent)"
                    : code.ToString()));

            // Said plainly: a permanent code stays until the module's own monitor passes, so a clear
            // that leaves one is working correctly.
            string note = _lastReadCodes.Any(code => code.Kind == DiagnosticCodeKind.Permanent)
                ? Environment.NewLine + Environment.NewLine +
                  "Permanent codes are cleared by the module, not by a tool, so those will remain."
                : string.Empty;

            return "Clear these codes?" + Environment.NewLine + Environment.NewLine + list + note;
        }
    }

    [RelayCommand]
    private async Task ReadCodes()
    {
        if (_vehicle == null)
        {
            this.TroubleCodeStatus = "No interface is connected.";
            return;
        }

        bool borrowed = false;
        try
        {
            this.IsBusyWithCodes = true;
            this.CanClearCodes = false;
            this.TroubleCodeStatus = "Reading...";

            // Borrow the bus from the logging loop rather than stopping it, so the strip chart and any
            // recording keep going (a few rows short), as the WinForms logger does.
            if (!await this.BorrowBus())
            {
                this.TroubleCodeStatus = "The logger did not release the interface.";
                return;
            }

            borrowed = true;

            IReadOnlyList<DiagnosticCode> codes =
                await _vehicle.ReadTroubleCodes(_codeDefinitions, CancellationToken.None);

            _lastReadCodes = codes;
            this.ShowTroubleCodes(codes);
        }
        catch (Exception exception)
        {
            this.TroubleCodeStatus = "Unable to read trouble codes.";
            _logger.AddDebugMessage(exception.ToString());
        }
        finally
        {
            if (borrowed)
            {
                _controller?.ReturnBus();
            }

            this.IsBusyWithCodes = false;
        }
    }

    /// <summary>
    /// Clear the codes. Called by the view after it confirms (the view owns the dialog, as the device
    /// and gauge dialogs are). Borrows the bus like the read does.
    /// </summary>
    public async Task ClearTroubleCodesAsync()
    {
        if (_vehicle == null)
        {
            this.TroubleCodeStatus = "No interface is connected.";
            return;
        }

        bool borrowed = false;
        try
        {
            this.IsBusyWithCodes = true;
            this.CanClearCodes = false;

            if (!await this.BorrowBus())
            {
                this.TroubleCodeStatus = "The logger did not release the interface.";
                return;
            }

            borrowed = true;

            // The list on screen is left alone: what actually went is a question only another read can
            // answer, and emptying it here would assert more than is known.
            bool accepted = await _vehicle.ClearTroubleCodes(CancellationToken.None);
            this.TroubleCodeStatus = accepted
                ? "Clear request sent. Read again to see what remains."
                : "The module did not accept the clear request.";
        }
        catch (Exception exception)
        {
            this.TroubleCodeStatus = "Unable to clear trouble codes.";
            _logger.AddDebugMessage(exception.ToString());
        }
        finally
        {
            if (borrowed)
            {
                _controller?.ReturnBus();
            }

            this.IsBusyWithCodes = false;
            this.CanClearCodes = _lastReadCodes.Count > 0;
        }
    }

    private void ShowTroubleCodes(IReadOnlyList<DiagnosticCode> codes)
    {
        this.TroubleCodes.Clear();

        foreach (DiagnosticCode code in codes)
        {
            string status = code.Status.HasValue
                ? Protocol.DescribeTroubleCodeStatus(code.Status.Value)
                : code.Kind.ToString();

            this.TroubleCodes.Add(new TroubleCodeRow(
                code.Name,
                status,
                code.Description ?? "No description available"));
        }

        this.TroubleCodeStatus = codes.Count == 0 ? "No trouble codes." : $"{codes.Count} trouble codes.";

        // Offered whenever anything was found, including a list of nothing but permanent codes - letting
        // the request run and reporting what came back beats a greyed-out button.
        this.CanClearCodes = codes.Count > 0;
    }

    /// <summary>
    /// Borrow the bus from the logging loop (if one is running) so a read/clear is safe. The loop keeps
    /// the session and recording open and resumes once <see cref="LoggingController.ReturnBus"/> is
    /// called. Returns false only if the loop would not yield in time (caller then leaves it alone).
    /// </summary>
    private async Task<bool> BorrowBus()
    {
        if (_controller == null)
        {
            return true;
        }

        return await _controller.BorrowBusAsync(TimeSpan.FromSeconds(5));
    }

    public MainWindowViewModel()
    {
        // Library messages can arrive on background threads; marshal the status update to the UI.
        _logger = new StatusLogger(
            onUserMessage: message => Dispatcher.UIThread.Post(() => this.StatusText = message),
            onDebugMessage: message => Dispatcher.UIThread.Post(() => this.AppendDebug(message)));

        // Trouble-code descriptions sit in the resource directory (beside the exe on desktop; a copied
        // asset folder on Android), as WinForms/PcmLogger does.
        _codeDefinitions = DiagnosticCodeDefinitions.Load(PlatformPaths.ResourceDirectory, _logger);

        _queryTimeRow.Value = "--";
        this.UpdateDeviceSummary();
        this.BuildFromPackage(DefaultLoggerPackage.Create());
    }

    // --- One selection drives everything --------------------------------------------------------
    // The enabled rows on the Parameters tab are the single list of variables. They decide what is
    // requested from the PCM, what the Live Values page shows, which gauges and strip-chart traces
    // exist, and what the recording contains. A dashboard file (.plz/.adx) only supplies appearance
    // (kind, range, alarms, colours) for a variable it names.

    /// <summary>Traces per monitor tab; a longer selection continues on further tabs.</summary>
    private const int TracesPerMonitor = 6;

    private sealed record DisplayItem(
        string Id, string Title, string Units, double Low, double High, int Digits, bool Indicator, GaugeLayout? Template);

    private static int DigitsOf(string? format)
    {
        int dot = (format ?? string.Empty).IndexOf('.');
        if (dot < 0)
        {
            return 0;
        }

        int count = 0;
        for (int i = dot + 1; i < format!.Length && (format[i] == '0' || format[i] == '#'); i++)
        {
            count++;
        }

        return count;
    }

    /// <summary>Where a value's gauge goes: where the user put it, else where the dashboard has it.</summary>
    private (double Left, double Top, double Width, double Height)? GeometryOf(DisplayItem item)
    {
        if (_savedGeometry.TryGetValue(item.Id + "|" + item.Units, out (double, double, double, double) saved))
        {
            return saved;
        }

        return item.Template == null
            ? null
            : (item.Template.Left, item.Template.Top, item.Template.Width, item.Template.Height);
    }

    /// <summary>Rebuild the gauges and monitors from the enabled parameter rows.</summary>
    private void RebuildDisplay()
    {
        DashboardLayout? dashboard = _sourcePackage.Dashboards.FirstOrDefault();
        List<DisplayItem> items = new();
        foreach (ParameterRow row in this.ParameterRows)
        {
            Conversion? conversion = row.Enabled ? row.SelectedConversion : null;
            if (conversion == null)
            {
                continue;
            }

            GaugeLayout? template = dashboard?.Gauges.FirstOrDefault(g =>
                string.Equals(g.PidId, row.Id, StringComparison.OrdinalIgnoreCase) && g.Units == conversion.Units);

            (double low, double high) = template != null
                ? (template.RangeLow, template.RangeHigh)
                : conversion.HasRange ? (conversion.RangeLow, conversion.RangeHigh) : (0.0, 100.0);

            items.Add(new DisplayItem(
                row.Id, row.Name, conversion.Units, low, high,
                template?.Digits ?? DigitsOf(conversion.Format), conversion.IsBitMapped, template));
        }

        // Values the dashboard has a place for come first, in its reading order (top row left to right,
        // then the next); the rest follow in list order.
        items = items
            .Select((item, index) => (item, index))
            .OrderBy(x => this.GeometryOf(x.item) == null ? 1 : 0)
            .ThenBy(x => this.GeometryOf(x.item)?.Top ?? 0)
            .ThenBy(x => this.GeometryOf(x.item)?.Left ?? 0)
            .ThenBy(x => x.index)
            .Select(x => x.item)
            .ToList();

        this.BuildDisplay(items, keepHistory: true,
            plan: _sourcePackage.Source.Kind == DefaultLoggerPackage.SourceKind ? null : _sourcePackage);
    }

    /// <summary>Make one gauge and one strip-chart trace for each item, laid out to fit.</summary>
    private void BuildDisplay(List<DisplayItem> items, bool keepHistory, LoggerPackage? plan = null)
    {
        // Keep what is already on screen for a variable that stays: the gauge (with any edits made to it)
        // and the trace's history.
        Dictionary<string, GaugeTile> oldTiles = new();
        foreach (GaugeTile tile in this.Gauges)
        {
            oldTiles.TryAdd(tile.ParameterId + "|" + tile.Units, tile);
        }

        Dictionary<string, List<(DateTime T, double V)>> oldPoints = new();
        if (keepHistory)
        {
            foreach (MonitorTab tab in this.Monitors)
            {
                foreach (MonitorSeries series in tab.Series)
                {
                    oldPoints.TryAdd(series.ParameterId + "|" + series.Units, series.Points.ToList());
                }
            }
        }

        string? previousTab = this.SelectedMonitor?.Title;

        this.Gauges.Clear();
        this.Monitors.Clear();
        _seriesByPid.Clear();

        int count = items.Count;
        List<DisplayItem> placed = items.Where(i => this.GeometryOf(i) != null).ToList();
        List<DisplayItem> extras = items.Where(i => this.GeometryOf(i) == null).ToList();

        // Values the dashboard has a place for keep that place and size. Anything else goes in a strip
        // along the bottom (the dashboard shrinks a little to make room), or in a grid of its own when
        // the dashboard knows none of them (a recording opened without a layout).
        double dashboardHeight = placed.Count == 0 ? 0 : extras.Count == 0 ? 1.0 : 0.78;

        GaugeTile MakeTile(DisplayItem item)
        {
            if (oldTiles.TryGetValue(item.Id + "|" + item.Units, out GaugeTile? existing))
            {
                return existing;
            }

            GaugeLayout layout = item.Template ?? new GaugeLayout
            {
                Kind = item.Indicator ? GaugeKind.Indicator : GaugeKind.Round,
                PidId = item.Id,
                Title = item.Title,
                Units = item.Units,
                RangeLow = item.Low,
                RangeHigh = item.High,
                Digits = item.Digits,
            };

            return new GaugeTile(layout);
        }

        foreach (DisplayItem item in placed)
        {
            GaugeTile tile = MakeTile(item);
            (double Left, double Top, double Width, double Height) place = this.GeometryOf(item)!.Value;
            tile.Left = place.Left;
            tile.Top = place.Top * dashboardHeight;
            tile.RelWidth = place.Width;
            tile.RelHeight = place.Height * dashboardHeight;
            this.Gauges.Add(tile);
        }

        if (extras.Count > 0)
        {
            double areaTop = dashboardHeight;
            double areaHeight = 1.0 - areaTop;
            int columns = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(extras.Count * (placed.Count == 0 ? 1.8 : 6.0))));
            columns = Math.Min(columns, extras.Count);
            int rows = (int)Math.Ceiling(extras.Count / (double)columns);
            for (int i = 0; i < extras.Count; i++)
            {
                GaugeTile tile = MakeTile(extras[i]);
                tile.Left = (i % columns) / (double)columns;
                tile.Top = areaTop + areaHeight * (i / columns) / rows;
                tile.RelWidth = 1.0 / columns;
                tile.RelHeight = areaHeight / rows;
                this.Gauges.Add(tile);
            }
        }

        this.ReindexGauges();

        // Chart tabs: as a saved setup groups them, then the rest six to a tab.
        List<(string Title, List<DisplayItem> Items)> groups = new();
        Dictionary<string, bool> shown = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> used = new(StringComparer.OrdinalIgnoreCase);
        if (plan != null)
        {
            foreach (MonitorLayout layout in plan.Monitors.OrderBy(m => m.Order))
            {
                List<DisplayItem> members = new();
                foreach (MonitorSeriesLayout seriesLayout in layout.Series)
                {
                    DisplayItem? match = items.FirstOrDefault(i =>
                        !used.Contains(i.Id) && string.Equals(i.Id, seriesLayout.PidId, StringComparison.OrdinalIgnoreCase));
                    if (match != null)
                    {
                        members.Add(match);
                        used.Add(match.Id);
                        shown[match.Id] = seriesLayout.Visible;
                    }
                }

                if (members.Count > 0)
                {
                    groups.Add((layout.Title, members));
                }
            }
        }

        List<DisplayItem> rest = items.Where(i => !used.Contains(i.Id)).ToList();
        string restName = groups.Count == 0 ? "Selected" : "Other";
        int restTabs = (int)Math.Ceiling(rest.Count / (double)TracesPerMonitor);
        for (int t = 0; t < restTabs; t++)
        {
            groups.Add((restTabs == 1 ? restName : restName + " " + (t + 1),
                rest.Skip(t * TracesPerMonitor).Take(TracesPerMonitor).ToList()));
        }

        foreach ((string title, List<DisplayItem> members) in groups)
        {
            MonitorTab tab = new(title, 20);
            foreach (DisplayItem item in members)
            {
                MonitorSeries series = tab.AddSeries(item.Title, item.Units, item.Low, item.High, item.Id);
                if (shown.TryGetValue(item.Id, out bool visible))
                {
                    series.Visible = visible;
                }

                if (oldPoints.TryGetValue(item.Id + "|" + item.Units, out List<(DateTime T, double V)>? points))
                {
                    series.SetPoints(points);
                }

                if (!_seriesByPid.TryGetValue(item.Id, out List<MonitorSeries>? list))
                {
                    list = new List<MonitorSeries>();
                    _seriesByPid[item.Id] = list;
                }

                list.Add(series);
            }

            this.Monitors.Add(tab);
        }

        this.SelectedMonitor = this.Monitors.FirstOrDefault(m => m.Title == previousTab) ?? this.Monitors.FirstOrDefault();
    }

    /// <summary>
    /// Build the gauge dashboard and the strip-chart monitors from a shared package (the default, a
    /// loaded .plz, or a TunerPro .adx) rather than a front-end-invented layout. Values arrive by
    /// parameter id from the logging stream.
    /// </summary>
    private void BuildFromPackage(LoggerPackage package)
    {
        _sourcePackage = package;

        this.Gauges.Clear();
        this.Monitors.Clear();
        _gaugesById.Clear();
        _seriesByPid.Clear();

        DashboardLayout? dashboard = package.Dashboards.FirstOrDefault();
        if (dashboard != null)
        {
            foreach (GaugeLayout layout in dashboard.Gauges)
            {
                this.Gauges.Add(new GaugeTile(layout));
            }

            this.ReindexGauges();
        }

        foreach (MonitorLayout monitorLayout in package.Monitors)
        {
            MonitorTab tab = new(monitorLayout);
            this.Monitors.Add(tab);
            foreach (MonitorSeries series in tab.Series)
            {
                if (string.IsNullOrEmpty(series.ParameterId))
                {
                    continue;
                }

                if (!_seriesByPid.TryGetValue(series.ParameterId, out List<MonitorSeries>? list))
                {
                    list = new List<MonitorSeries>();
                    _seriesByPid[series.ParameterId] = list;
                }

                list.Add(series);
            }
        }

        this.SelectedMonitor = this.Monitors.FirstOrDefault();
    }

    /// <summary>The Connect/Disconnect button: connect when idle, release the interface when connected.</summary>
    [RelayCommand]
    private async Task ToggleConnection()
    {
        if (this.IsConnected)
        {
            await this.Disconnect();
        }
        else
        {
            await this.Connect();
        }
    }

    /// <summary>Release the interface and stop any live logging, back to the disconnected state.</summary>
    private async Task Disconnect()
    {
        if (_controller != null)
        {
            await _controller.StopAsync();
            _controller.RowAvailable -= OnRowAvailable;
            _controller = null;
        }

        this.IsLogging = false;
        this.IsRecording = false;

        try
        {
            _device?.Dispose();
        }
        catch
        {
            // Best effort: the port is being released regardless.
        }

        _device = null;
        _vehicle = null;
        _database = null;
        _profile = null;
        this.AvailableParameters.Clear();
        this.ParameterRows.Clear();
        this.Readings.Clear();
        _rowsById.Clear();
        this.IsConnected = false;
        this.StatusText = "Disconnected.";
    }

    [RelayCommand]
    private async Task Connect()
    {
        if (this.IsConnected)
        {
            return;
        }

        try
        {
            // J2534 pass-through drivers are Windows-only; Android has no J2534 path, so it compiles
            // down to the serial branch below.
            if (this.UseJ2534)
            {
                string? driverProblem = DriverCheck.Problem(this.SelectedJ2534Device, _logger);
                if (driverProblem != null)
                {
                    this.StatusText = driverProblem;
                    return;
                }

                this.StatusText = $"Opening J2534 device {this.SelectedJ2534Device}...";
                _device = DeviceFactory.CreateJ2534Device(this.SelectedJ2534Device, _logger);
                if (_device == null)
                {
                    this.StatusText = "Could not open the selected J2534 device.";
                    return;
                }
            }
            else
            {
                this.StatusText = "Looking for a serial interface...";

                string? portName = this.SelectedPortName ?? PickSerialPort();
                if (portName == null)
                {
                    this.StatusText = "No serial ports found - plug in an interface or use Select Device.";
                    return;
                }

                if (this.SelectedDeviceType == null)
                {
                    this.StatusText = $"Detecting device on {portName}...";
                    _device = await DeviceFactory.AutoDetectSerialDevice(portName, _logger);
                }
                else
                {
                    this.StatusText = $"Opening {this.SelectedDeviceType} on {portName}...";
                    _device = DeviceFactory.CreateSerialDevice(portName, this.SelectedDeviceType, _logger);
                }

                if (_device == null)
                {
                    this.StatusText = $"No supported interface found on {portName}.";
                    return;
                }
            }

            if (!await _device.Initialize())
            {
                this.StatusText = $"Could not initialize {_device.GetDeviceType()}.";
                _device = null;
                return;
            }

            Protocol protocol = new();
            ToolPresentNotifier notifier = new(_device, protocol, _logger);
            _vehicle = new Vehicle(_device, protocol, _logger, notifier, string.Empty)
            {
                Enable4xReadWrite = this.Enable4x,
            };

            Response<uint> osResponse = await _vehicle.QueryOperatingSystemId(CancellationToken.None);
            if (osResponse.Status != ResponseStatus.Success)
            {
                this.StatusText = $"Connected to {_device.GetDeviceType()}, but could not identify the PCM.";
                return;
            }

            _osid = osResponse.Value;

            _database = new ParameterDatabase(PlatformPaths.ResourceDirectory);
            _database.LoadDatabase();

            List<Parameter> supported = _database.ListParametersBySupportedOs(_osid).OrderBy(p => p.Name).ToList();

            this.AvailableParameters.Clear();
            foreach (Parameter parameter in supported)
            {
                string units = parameter.Conversions.FirstOrDefault()?.Units ?? string.Empty;
                this.AvailableParameters.Add(new ParameterOption(parameter.Id, parameter.Name, units));
            }

            this.PopulateParameterRows(supported);
            if (_pendingSetup != null)
            {
                LoggerPackage pending = _pendingSetup;
                this.ApplySetup(pending, this.ProfileName);
            }
            else
            {
                this.TryLoadDefaultProfile();
            }

            this.IsConnected = true;
            this.StatusText = $"Connected: {_device.GetDeviceType()}, OSID {_osid}.";

            // Auto start logging if asked and parameters are already selected (the Configuration option).
            if (this.AutoStartLogging && !this.IsLogging && this.BuildSelectedColumns().Count > 0)
            {
                this.Start();
            }
        }
        catch (Exception exception)
        {
            this.StatusText = "Connect failed: " + exception.Message;
        }
    }

    // --- Setups: one file holds the ticked values and how they are shown ---------------------------
    // A setup is PCM Hammer's .plz package: the values to log (with units and Zoom), the gauge layout and
    // the chart tabs. Older .LogProfile files (values only) and TunerPro .adx files also open.

    /// <summary>A setup opened before connecting; its values are ticked once the PCM is known.</summary>
    private LoggerPackage? _pendingSetup;

    /// <summary>Where the user has dragged a gauge to, by value and units, kept across rebuilds.</summary>
    private readonly Dictionary<string, (double Left, double Top, double Width, double Height)> _savedGeometry = new();

    /// <summary>Remember a gauge's place after it has been dragged.</summary>
    public void NoteGaugeMoved(GaugeTile tile)
    {
        _savedGeometry[tile.ParameterId + "|" + tile.Units] = (tile.Left, tile.Top, tile.RelWidth, tile.RelHeight);
    }

    [RelayCommand]
    private async Task OpenSetup()
    {
        IStorageProvider? storage = GetStorageProvider();
        if (storage == null)
        {
            return;
        }

        IReadOnlyList<IStorageFile> files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open a setup",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Setups, profiles and dashboards") { Patterns = new[] { "*.plz", "*.LogProfile", "*.adx" } },
                new FilePickerFileType("Setups (.plz)") { Patterns = new[] { "*.plz" } },
                new FilePickerFileType("Log profiles (.LogProfile)") { Patterns = new[] { "*.LogProfile" } },
                new FilePickerFileType("TunerPro definitions (.adx)") { Patterns = new[] { "*.adx" } },
                new FilePickerFileType("All files") { Patterns = new[] { "*" } },
            },
        });

        if (files.Count == 0)
        {
            return;
        }

        string path = files[0].Path.LocalPath;
        string name = Path.GetFileName(path);
        try
        {
            string extension = Path.GetExtension(path);
            if (extension.Equals(".LogProfile", StringComparison.OrdinalIgnoreCase))
            {
                if (!this.IsConnected || _database == null)
                {
                    this.StatusText = "Connect to a PCM before opening a log profile (or open a .plz setup, which can be opened first).";
                    return;
                }

                LogProfileReader reader = new(_database, _osid, _logger);
                _profile = reader.Read(path);
                this.ApplyProfileToParameterRows(_profile);
                this.ProfileName = name;
                this.StatusText = $"Opened '{name}' ({this.Readings.Count - 1} values).";
            }
            else
            {
                LoggerPackage package = extension.Equals(".adx", StringComparison.OrdinalIgnoreCase)
                    ? LoggerPackage.FromAdx(AdxDocument.Load(path), name)
                    : PlzFormat.Load(path);
                this.ApplySetup(package, name);
            }

            if (this.AutoStartLogging && this.IsConnected && !this.IsLogging)
            {
                this.Start();
            }
        }
        catch (Exception exception)
        {
            this.StatusText = "Open failed: " + exception.Message;
        }
    }

    /// <summary>Tick the values a setup names, with their units and Zoom, and show them the way it lays
    /// them out. Before a PCM is connected the setup is held and applied on connect.</summary>
    internal void ApplySetup(LoggerPackage package, string name)
    {
        _sourcePackage = package;
        _savedGeometry.Clear();
        this.ProfileName = name;

        if (this.ParameterRows.Count == 0)
        {
            _pendingSetup = package;
            this.BuildFromPackage(package);
            this.StatusText = $"Opened '{name}'. Its values are ticked when you connect.";
            return;
        }

        _pendingSetup = null;
        int missing = 0;
        if (package.Pids.Count > 0)
        {
            _suppressReadingRebuild = true;
            try
            {
                foreach (ParameterRow row in this.ParameterRows)
                {
                    row.Enabled = false;
                }

                foreach (PackagedPid pid in package.Pids)
                {
                    ParameterRow? row = this.ParameterRows.FirstOrDefault(r =>
                        string.Equals(r.Id, pid.Id, StringComparison.OrdinalIgnoreCase));
                    if (row == null)
                    {
                        missing++;
                        continue;
                    }

                    if (!string.IsNullOrEmpty(pid.Units) && row.UnitOptions.Contains(pid.Units))
                    {
                        row.SelectedUnit = pid.Units;
                    }

                    row.Zoom = pid.Zoom;
                    row.Enabled = true;
                }
            }
            finally
            {
                _suppressReadingRebuild = false;
            }
        }

        this.RebuildReadings();
        this.ReconfigureIfLogging();

        int count = this.ParameterRows.Count(r => r.Enabled);
        this.StatusText = $"Opened '{name}': {count} values"
            + (missing > 0 ? $", {missing} not available on this PCM." : ".");
    }

    [RelayCommand]
    private async Task SaveSetup()
    {
        List<LogColumn> columns = this.BuildSelectedColumns();
        if (columns.Count == 0)
        {
            this.StatusText = "Tick some values on the Parameters page before saving.";
            return;
        }

        IStorageProvider? storage = GetStorageProvider();
        if (storage == null)
        {
            return;
        }

        IStorageFile? file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save setup",
            DefaultExtension = "plz",
            SuggestedFileName = "Setup.plz",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("Setup: values and layout (.plz)") { Patterns = new[] { "*.plz" } },
                new FilePickerFileType("Log profile: values only (.LogProfile)") { Patterns = new[] { "*.LogProfile" } },
            },
        });

        if (file == null)
        {
            return;
        }

        string path = file.Path.LocalPath;
        try
        {
            if (Path.GetExtension(path).Equals(".LogProfile", StringComparison.OrdinalIgnoreCase))
            {
                LogProfile profile = new();
                foreach (LogColumn column in columns)
                {
                    profile.AddColumn(column);
                }

                LogProfileWriter.Write(profile, path);
                _profile = profile;
            }
            else
            {
                if (!Path.HasExtension(path))
                {
                    path += ".plz";
                }

                LoggerPackage package = this.BuildSetupPackage(Path.GetFileName(path));
                PlzFormat.Save(path, package);
                _sourcePackage = package;
                _savedGeometry.Clear();
            }

            this.ProfileName = Path.GetFileName(path);
            this.StatusText = $"Saved '{this.ProfileName}' ({columns.Count} values).";
        }
        catch (Exception exception)
        {
            this.StatusText = "Save failed: " + exception.Message;
        }
    }

    /// <summary>The ticked values and the gauges and charts as they are on screen now.</summary>
    internal LoggerPackage BuildSetupPackage(string name)
    {
        LoggerPackage package = new()
        {
            Description = "Saved from the PCM Tuner Live tab.",
            CreatedBy = "PCM Tuner",
            Source = new PackagedSource { Kind = "manual", Name = name },
            Communications = new PackagedCommunications { Osid = _osid },
        };

        foreach (ParameterRow row in this.ParameterRows)
        {
            Conversion? conversion = row.Enabled ? row.SelectedConversion : null;
            if (conversion != null)
            {
                package.Pids.Add(new PackagedPid { Id = row.Id, Name = row.Name, Units = conversion.Units, Zoom = row.Zoom });
            }
        }

        DashboardLayout dashboard = new() { Id = "dash1", Title = "Overview", Visible = true };
        foreach (GaugeTile tile in this.Gauges)
        {
            dashboard.Gauges.Add(tile.ToLayout());
        }

        package.Dashboards.Add(dashboard);

        int order = 0;
        foreach (MonitorTab tab in this.Monitors)
        {
            MonitorLayout monitor = new()
            {
                Id = "mon" + order,
                Title = tab.Title,
                Order = order++,
                TimeSpanSeconds = tab.WindowSeconds,
            };

            foreach (MonitorSeries series in tab.Series)
            {
                monitor.Series.Add(new MonitorSeriesLayout
                {
                    PidId = series.ParameterId,
                    Title = series.Title,
                    Units = series.Units,
                    Color = (series.Color.R << 16) | (series.Color.G << 8) | series.Color.B,
                    RangeLow = series.Range.Low,
                    RangeHigh = series.Range.High,
                    Visible = series.Visible,
                });
            }

            package.Monitors.Add(monitor);
        }

        return package;
    }

    /// <summary>The Start/Stop Logging button: start when idle, stop when logging.</summary>
    [RelayCommand]
    private async Task ToggleLogging()
    {
        if (this.IsLogging)
        {
            await this.Stop();
        }
        else
        {
            this.Start();
        }
    }

    [RelayCommand]
    private void Start()
    {
        if (_vehicle == null || this.IsLogging)
        {
            this.StatusText = "Connect first.";
            return;
        }

        List<LogColumn> columns = this.BuildSelectedColumns();
        if (columns.Count == 0)
        {
            this.StatusText = "Enable parameters on the Parameters tab (or open a profile) before starting.";
            return;
        }

        this.ExitPlayback();   // leave any loaded-log playback before going live

        _lastRowTime = default;
        _queryTimeRow.Value = "--";

        // Going live: resume the chart (a previous stop left it frozen for inspection).
        this.IsMonitorPaused = false;

        _controller = new LoggingController(_vehicle, _osid, _logger);
        _controller.RowAvailable += OnRowAvailable;
        _controller.Stopped += () => Dispatcher.UIThread.Post(() =>
        {
            this.IsLogging = false;
            // Freeze the strip chart where it stopped, so the last data can be inspected.
            this.IsMonitorPaused = true;
        });
        _controller.Failed += exception =>
            Dispatcher.UIThread.Post(() => this.StatusText = "Logging error: " + exception.Message);
        _controller.RecordingStarted += path =>
            Dispatcher.UIThread.Post(() =>
            {
                this.IsRecording = true;
                this.StatusText = "Recording to " + path;
            });
        _controller.RecordingStopped += rows =>
            Dispatcher.UIThread.Post(() =>
            {
                this.IsRecording = false;
                this.StatusText = $"Recording stopped - {rows} rows saved.";
            });
        _controller.Reconfigured += count =>
            Dispatcher.UIThread.Post(() => this.StatusText = $"Logging {count} parameters.");

        _controller.Start(columns);
        this.IsLogging = true;
        this.StatusText = "Logging...";
    }

    [RelayCommand]
    private async Task ToggleRecording()
    {
        if (_controller == null || !this.IsLogging)
        {
            this.StatusText = "Start logging before recording.";
            return;
        }

        if (_controller.IsRecording)
        {
            _controller.StopRecording();
            return;
        }

        try
        {
            Directory.CreateDirectory(this.LogFolder);
            string path = Path.Combine(this.LogFolder, "PcmLog_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv");
            await _controller.StartRecordingAsync(path);
        }
        catch (Exception exception)
        {
            this.StatusText = "Could not start recording: " + exception.Message;
        }
    }

    [RelayCommand]
    private async Task Stop()
    {
        if (_controller != null)
        {
            await _controller.StopAsync();
            _controller.RowAvailable -= OnRowAvailable;
            _controller = null;
        }

        this.IsLogging = false;
        this.IsRecording = false;
        // Freeze the strip chart where it stopped, so the last data can be inspected.
        this.IsMonitorPaused = true;
        this.StatusText = this.IsConnected ? "Stopped." : "Not connected.";
    }

    /// <summary>Append a debug line to the Debug tab, keeping the list bounded.</summary>
    private void AppendDebug(string message)
    {
        this.DebugMessages.Add(message);
        const int max = 2000;
        while (this.DebugMessages.Count > max)
        {
            this.DebugMessages.RemoveAt(0);
        }
    }

    private void OnRowAvailable(IReadOnlyList<LogRowElement> row)
    {
        // Fired on the controller's background thread; update bound values on the UI thread.
        Dispatcher.UIThread.Post(() =>
        {
            foreach (LogRowElement element in row)
            {
                if (_rowsById.TryGetValue(element.ParameterId, out ReadingRow? target))
                {
                    target.Value = element.ValueAsString;
                }

                if (_gaugesById.TryGetValue(element.ParameterId, out List<GaugeTile>? gauges))
                {
                    foreach (GaugeTile gauge in gauges)
                    {
                        gauge.SetValue(element.ValueAsNumber);
                        // Keep the units label matching the conversion the profile actually logs.
                        gauge.Units = element.Units;
                    }
                }

                if (!this.IsMonitorPaused && _seriesByPid.TryGetValue(element.ParameterId, out List<MonitorSeries>? seriesList))
                {
                    foreach (MonitorSeries series in seriesList)
                    {
                        series.Append(element.ValueAsNumber);
                    }
                }
            }

            // Query time: the ms since the previous row (the WinForms "Query time" readout).
            DateTime now = DateTime.Now;
            if (_lastRowTime != default)
            {
                _queryTimeRow.Value = (now - _lastRowTime).TotalMilliseconds.ToString("0.00");
            }

            _lastRowTime = now;
        });
    }

    private static string? PickSerialPort()
    {
        List<SerialPortInfo> ports = PortDiscovery.GetPorts(NullLogger).ToList();
        if (ports.Count == 0)
        {
            return null;
        }

        // Prefer a USB CDC / ACM device (the OBDX and similar) over a legacy ttyS* port.
        SerialPortInfo? preferred = ports.FirstOrDefault(p =>
            (p.PortName ?? string.Empty).IndexOf("ACM", StringComparison.OrdinalIgnoreCase) >= 0 ||
            (p.PortName ?? string.Empty).IndexOf("USB", StringComparison.OrdinalIgnoreCase) >= 0);

        return (preferred ?? ports[0]).PortName;
    }

    private static readonly ILogger NullLogger = new StatusLogger(_ => { }, _ => { });

    private static IStorageProvider? GetStorageProvider()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            return desktop.MainWindow?.StorageProvider;
        }

        return null;
    }

    private static ILauncher? GetLauncher()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            return desktop.MainWindow?.Launcher;
        }

        return null;
    }
}
