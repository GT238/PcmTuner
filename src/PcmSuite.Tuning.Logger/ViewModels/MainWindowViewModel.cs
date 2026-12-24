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
public partial class MainWindowViewModel : ViewModelBase, PcmSuite.Base.UI.Services.IDeviceSettingsHost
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
    private string? _recordingPath;

    // A manual recording is written to a temporary folder and only kept when Save Log is used, so the log
    // folder is not filled with every recording ever made. The data is on disk the whole time, so a crash
    // still leaves it behind. These describe the one finished recording that is waiting to be saved.
    private bool _recordingIsTemporary;
    private string? _unsavedRecordingPath;
    private int _unsavedRecordingRows;
    [ObservableProperty] private bool _hasUnsavedRecording;

    // The package the dashboard/monitors came from, so Save can update its gauges and write it back.
    private LoggerPackage _sourcePackage = DefaultLoggerPackage.Create();

    [ObservableProperty]
    private string _statusText = "Not connected.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProfileTitle))]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private string _profileName = "(no profile)";

    // True once the Parameters tab has been changed since the profile was loaded or last saved.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProfileTitle))]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private bool _isProfileModified;

    /// <summary>The profile name as shown to the user, with a star when it has unsaved changes.</summary>
    public string ProfileTitle => this.IsProfileModified ? this.ProfileName + " *" : this.ProfileName;

    /// <summary>
    /// The window's title bar, as the WinForms logger shows it: the app name, the profile, what the
    /// logger is doing (Recording before Logging, since recording is also reading the car), and a star
    /// when the profile has unsaved changes.
    /// </summary>
    public string WindowTitle
    {
        get
        {
            System.Text.StringBuilder title = new("PCM Logger");

            if (!string.IsNullOrEmpty(this.ProfileName) && this.ProfileName != "(no profile)")
            {
                title.Append(" - ").Append(this.ProfileName);
            }

            if (this.IsRecording)
            {
                title.Append(" - Recording");
            }
            else if (this.IsLogging)
            {
                title.Append(" - Logging");
            }
            else if (this.IsPlayback)
            {
                title.Append(" - Playback");
            }

            if (this.IsProfileModified)
            {
                title.Append('*');
            }

            return title.ToString();
        }
    }

    // The file the current profile was opened from or last saved to. Null for the bundled default and
    // for a new profile, so Save asks where instead of overwriting the bundled Overview profile.
    private string? _profilePath;

    /// <summary>Asks the user to confirm (supplied by the view, which owns the dialogs). Returns true to
    /// go ahead. Unset means "just proceed", for a host with no dialog.</summary>
    public Func<string, Task<bool>>? ConfirmAsync { get; set; }

    /// <summary>Asks what to do with a recording that has not been saved (supplied by the view): true to
    /// save it, false to discard it, null to cancel what the user was doing.</summary>
    public Func<string, Task<bool?>>? AskSaveRecordingAsync { get; set; }

    /// <summary>Shows a message the user must dismiss (supplied by the view, which owns the dialogs): title,
    /// then text. Unset on a host with no dialog, where the message goes to the status line instead.</summary>
    public Func<string, string, Task>? ShowMessageAsync { get; set; }

    /// <summary>Asks whether to replace something that already exists (supplied by the view). Unset on a host
    /// with no dialog, where the system's own picker handles it.</summary>
    public Func<string, Task<bool>>? ConfirmReplaceAsync { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConnectButtonText))]
    [NotifyCanExecuteChangedFor(nameof(ToggleConnectionCommand))]
    private bool _isConnected;

    /// <summary>Why the adapter cannot be taken right now (the flasher is working on the PCM), or null. While it is set, Connect is greyed out and says why.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConnectButtonHint))]
    [NotifyCanExecuteChangedFor(nameof(ToggleConnectionCommand))]
    private string? _adapterBusyReason;

    /// <summary>The tooltip of the Connect button: what it does, or why it is greyed out.</summary>
    public string ConnectButtonHint => this.AdapterBusyReason ?? "Connect to or disconnect from the PCM with the device chosen under Configuration > Device Connection";

    private bool CanToggleConnection() => this.IsConnected || this.AdapterBusyReason == null;

    /// <summary>Whether the Settings page has its own tab header. A host that opens the page from its own menu turns this off.</summary>
    [ObservableProperty]
    private bool _showSettingsTab = true;

    /// <summary>True while a host shows the Settings page on its own: the toolbar and the tab row are hidden then.</summary>
    [ObservableProperty]
    private bool _isSettingsPage;

    /// <summary>Whether the logger's own toolbar shows its Connect button. A host with a Connect button of its own turns this off.</summary>
    [ObservableProperty]
    private bool _showConnectButton = true;

    /// <summary>The single Connect/Disconnect button's caption, as the WinForms logger does.</summary>
    public string ConnectButtonText => this.IsConnected ? "Disconnect" : "Connect";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StartStopButtonText))]
    [NotifyPropertyChangedFor(nameof(CanRecordManually))]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private bool _isLogging;

    /// <summary>The single Start/Stop Logging button's caption.</summary>
    public string StartStopButtonText => this.IsLogging ? "Stop Logging" : "Start Logging";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecordButtonText))]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private bool _isRecording;

    public string RecordButtonText =>
        this.AutoSaveActive ? "Auto" : (this.IsRecording ? "Stop Recording" : "Record");

    /// <summary>The Record button works only while logging, and not when auto-save decides by itself.</summary>
    public bool CanRecordManually => this.IsLogging && !this.AutoSaveActive;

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

    // --- Parameters tab sorting (click a column header, as in the WinForms grid) --------------------

    /// <summary>
    /// What the Parameters grid shows, in the order the header clicks chose. <see cref="ParameterRows"/>
    /// itself is never reordered: its order is also the order of the logged columns and of the live
    /// values, which sorting what is on screen must not change.
    /// </summary>
    public ObservableCollection<ParameterRow> DisplayedParameterRows { get; } = new();

    private const string SortEnable = "Enable";
    private const string SortZoom = "Zoom";
    private const string SortName = "Name";
    private const string SortUnits = "Units";

    private string? _sortColumn;
    private bool _sortDescending;
    private bool _displayRebuildPending;

    public string EnableHeader => this.SortHeader(SortEnable);
    public string ZoomHeader => this.SortHeader(SortZoom);
    public string NameHeader => this.SortHeader(SortName);
    public string UnitsHeader => this.SortHeader(SortUnits);

    private string SortHeader(string column) =>
        _sortColumn != column ? column : column + (_sortDescending ? " ▼" : " ▲");

    /// <summary>
    /// Sort the grid by a column; clicking the same column again reverses it. The Enable and Zoom columns
    /// start with the ticked rows on top, which is what answers "what have I turned on?". Rows are not
    /// re-sorted when a box is ticked, only when a header is clicked, so a row never jumps away from the
    /// pointer mid-click.
    /// </summary>
    [RelayCommand]
    private void SortParameters(string? column)
    {
        if (string.IsNullOrEmpty(column))
        {
            return;
        }

        if (_sortColumn == column)
        {
            _sortDescending = !_sortDescending;
        }
        else
        {
            _sortColumn = column;
            _sortDescending = column == SortEnable || column == SortZoom;
        }

        this.RebuildDisplayedParameterRows();
        this.OnPropertyChanged(nameof(this.EnableHeader));
        this.OnPropertyChanged(nameof(this.ZoomHeader));
        this.OnPropertyChanged(nameof(this.NameHeader));
        this.OnPropertyChanged(nameof(this.UnitsHeader));
    }

    /// <summary>Rebuild the displayed list once after the rows change, however many were added.</summary>
    private void ScheduleDisplayedRowsRebuild()
    {
        if (_displayRebuildPending)
        {
            return;
        }

        _displayRebuildPending = true;
        Dispatcher.UIThread.Post(this.RebuildDisplayedParameterRows);
    }

    private void RebuildDisplayedParameterRows()
    {
        _displayRebuildPending = false;

        IEnumerable<ParameterRow> rows = this.ParameterRows;
        IOrderedEnumerable<ParameterRow>? ordered = _sortColumn switch
        {
            SortEnable => _sortDescending ? rows.OrderByDescending(r => r.Enabled) : rows.OrderBy(r => r.Enabled),
            SortZoom => _sortDescending ? rows.OrderByDescending(r => r.Zoom) : rows.OrderBy(r => r.Zoom),
            SortName => _sortDescending
                ? rows.OrderByDescending(r => r.Name, StringComparer.OrdinalIgnoreCase)
                : rows.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase),
            SortUnits => _sortDescending
                ? rows.OrderByDescending(r => r.SelectedUnit, StringComparer.OrdinalIgnoreCase)
                : rows.OrderBy(r => r.SelectedUnit, StringComparer.OrdinalIgnoreCase),
            _ => null,
        };

        // OrderBy is stable, so rows that compare equal stay in their original order.
        List<ParameterRow> sorted = (ordered ?? rows).ToList();

        this.DisplayedParameterRows.Clear();
        foreach (ParameterRow row in sorted)
        {
            this.DisplayedParameterRows.Add(row);
        }
    }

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
    [ObservableProperty] private bool _autoStartLogging = true;

    // A short description of the chosen interface, shown in the Devices section.
    [ObservableProperty] private string _deviceSummary = "No device selected.";

    /// <summary>Recompose the Devices-section summary from the current selection.</summary>
    public void UpdateDeviceSummary()
    {
        if (this.NoInterface)
        {
            this.DeviceSummary = "No interface selected.";
        }
        else if (this.UseJ2534)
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

    /// <summary>
    /// Opens the Device Connection dialog. The screen that shows this one sets it (the Logger's own view by default; a host such as
    /// the Tuner window passes its own window as the owner).
    /// </summary>
    public Func<Task>? DeviceConnectionRequested { get; set; }

    [RelayCommand]
    private async Task ShowDeviceConnection()
    {
        if (this.DeviceConnectionRequested is { } open)
        {
            await open();
        }
    }

    System.Windows.Input.ICommand PcmSuite.Base.UI.Services.IDeviceSettingsHost.ShowDeviceConnectionCommand => this.ShowDeviceConnectionCommand;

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

    /// <summary>WinForms' monitor summary: "2 monitors, 10 traces, 10 shown, 0 unbound."</summary>
    public string MonitorSummaryText
    {
        get
        {
            List<MonitorTab> tabs = this.Monitors.ToList();
            List<MonitorSeries> series = tabs.SelectMany(m => m.Series).ToList();
            int shown = series.Count(x => x.Visible);
            int unbound = series.Count(x => string.IsNullOrEmpty(x.ParameterId));
            return $"{tabs.Count} monitor{(tabs.Count == 1 ? string.Empty : "s")}, " +
                $"{series.Count} trace{(series.Count == 1 ? string.Empty : "s")}, {shown} shown, {unbound} unbound.";
        }
    }

    private void RefreshMonitorSummary() => this.OnPropertyChanged(nameof(this.MonitorSummaryText));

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
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private bool _isPlayback;

    /// <summary>The loaded log's length in seconds (the scrub slider's maximum).</summary>
    [ObservableProperty] private double _playbackMaxSeconds;

    /// <summary>The scrub position in seconds from the log start (bound to the slider).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlaybackPositionText))]
    private double _playbackSeconds;

    /// <summary>The chart's right-edge time during playback (null when live).</summary>
    [ObservableProperty] private DateTime? _playbackNow;

    /// <summary>The log's first sample, so the chart can label its time axis with time into the log.</summary>
    public DateTime? PlaybackStart => this.IsPlayback ? _playbackStart : null;

    // Playing a log back at its own speed: a timer moves the play-head forward by the real time elapsed.
    private DispatcherTimer? _playTimer;
    private DateTime _lastPlayTick;
    private double _playbackFrameSeconds = 0.1;

    /// <summary>True while the loaded log is playing on its own (the play button shows pause).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayButtonText))]
    private bool _isPlaying;

    public string PlayButtonText => this.IsPlaying ? "⏸" : "▶";

    [RelayCommand]
    private void TogglePlayback()
    {
        if (!this.IsPlayback)
        {
            return;
        }

        if (this.IsPlaying)
        {
            this.StopPlayback();
            return;
        }

        // Played to the end already: play from the start again.
        if (this.PlaybackSeconds >= this.PlaybackMaxSeconds)
        {
            this.PlaybackSeconds = 0;
        }

        _lastPlayTick = DateTime.UtcNow;
        _playTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _playTimer.Tick -= this.OnPlayTick;
        _playTimer.Tick += this.OnPlayTick;
        _playTimer.Start();
        this.IsPlaying = true;
    }

    private void OnPlayTick(object? sender, EventArgs e)
    {
        DateTime now = DateTime.UtcNow;
        double elapsed = (now - _lastPlayTick).TotalSeconds;
        _lastPlayTick = now;

        double next = this.PlaybackSeconds + elapsed;
        if (next >= this.PlaybackMaxSeconds)
        {
            this.PlaybackSeconds = this.PlaybackMaxSeconds;
            this.StopPlayback();
            return;
        }

        this.PlaybackSeconds = next;
    }

    private void StopPlayback()
    {
        _playTimer?.Stop();
        this.IsPlaying = false;
    }

    /// <summary>Move the play-head by whole frames (negative to go back). Stops playing, as stepping is manual.</summary>
    public void StepPlayback(int frames)
    {
        if (!this.IsPlayback)
        {
            return;
        }

        this.StopPlayback();
        this.PlaybackSeconds = Math.Max(0, Math.Min(this.PlaybackMaxSeconds, this.PlaybackSeconds + (frames * _playbackFrameSeconds)));
    }

    [RelayCommand]
    private void PlaybackStepBack() => this.StepPlayback(-1);

    [RelayCommand]
    private void PlaybackStepForward() => this.StepPlayback(1);

    [RelayCommand]
    private void PlaybackToStart()
    {
        this.StopPlayback();
        this.PlaybackSeconds = 0;
    }

    [RelayCommand]
    private void PlaybackToEnd()
    {
        this.StopPlayback();
        this.PlaybackSeconds = this.PlaybackMaxSeconds;
    }

    public string PlaybackPositionText =>
        $"{FormatSeconds(this.PlaybackSeconds)} / {FormatSeconds(this.PlaybackMaxSeconds)}";

    partial void OnIsPlaybackChanged(bool value) => this.OnPropertyChanged(nameof(PlaybackStart));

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

        // Resolve each column to a parameter id (when a database is loaded), so a column can match a
        // monitor series by id even where the series' label differs from the parameter name.
        //
        // Not connected means no database yet, and without one only a column whose name is exactly a trace's
        // title would match ("Engine Speed" does, "Throttle Position" for the "Throttle" trace does not), so
        // most traces came up empty. The standard parameters apply to any operating system, so a database
        // loaded just for this lookup (the connected one is left alone) resolves them.
        Dictionary<string, string> nameToId = new(StringComparer.OrdinalIgnoreCase);
        ParameterDatabase? lookup = _database;
        if (lookup == null)
        {
            try
            {
                lookup = new ParameterDatabase(PlatformPaths.ResourceDirectory);
                lookup.LoadDatabase();
            }
            catch (Exception)
            {
                lookup = null;   // name matching still works for what it can
            }
        }

        if (lookup != null)
        {
            foreach (Parameter parameter in lookup.ListParametersBySupportedOs(_osid))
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
        _playbackFrameSeconds = data.Timestamps.Count > 1
            ? Math.Max(0.001, this.PlaybackMaxSeconds / (data.Timestamps.Count - 1))
            : 0.1;
        this.StopPlayback();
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

        this.StopPlayback();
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

    /// <summary>The user chose the "None" category in Select Device: Connect has no interface to use.</summary>
    public bool NoInterface { get; set; }

    /// <summary>Save the Configuration tab's choices as soon as one changes, so they survive a restart.</summary>
    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        switch (e.PropertyName)
        {
            case nameof(this.ShowDebug):
            case nameof(this.ShowDashboard):
            case nameof(this.ShowMonitors):
            case nameof(this.ShowPids):
            case nameof(this.ShowZoom):
            case nameof(this.AutoStartLogging):
            case nameof(this.LogFolder):
                _settings.ShowDebug = this.ShowDebug;
                _settings.ShowDashboard = this.ShowDashboard;
                _settings.ShowMonitors = this.ShowMonitors;
                _settings.ShowPids = this.ShowPids;
                _settings.ShowZoom = this.ShowZoom;
                _settings.AutoStartLogging = this.AutoStartLogging;
                _settings.LogFolder = this.LogFolder;
                _settings.Save();
                break;
        }
    }

    /// <summary>Remember the current interface choice (and 4x) so it is still there after a restart.</summary>
    public void SaveDeviceSelection()
    {
        _settings.NoInterface = this.NoInterface;
        _settings.UseJ2534 = this.UseJ2534;
        _settings.DevicePort = this.SelectedPortName ?? string.Empty;
        _settings.DeviceType = this.SelectedDeviceType ?? string.Empty;
        _settings.J2534Device = this.SelectedJ2534Device ?? string.Empty;
        _settings.Enable4x = this.Enable4x;
        _settings.Save();
    }
    public string? SelectedJ2534Device { get; set; }
    public bool Enable4x { get; set; } = true;   // on by default, matching the WinForms logger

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


    /// <summary>
    /// Add a new gauge at a default spot (the caller opens the editor to configure it). It starts with no
    /// parameter, so nothing is polled until one is chosen on purpose; it used to take the first parameter
    /// in the alphabetical list, a meaningless raw value, which stayed if the editor was cancelled.
    /// </summary>
    public GaugeTile AddGauge()
    {
        GaugeLayout layout = new()
        {
            Kind = GaugeKind.Round,
            PidId = string.Empty,
            Title = "New gauge",
            Units = string.Empty,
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

    /// <summary>Detach a gauge from its parameter, as the WinForms right-click menu does. It stays on the
    /// dashboard, reset to look like a newly added gauge (no parameter, title or units), until a parameter is
    /// chosen for it again; choosing one fills the title back in.</summary>
    public void UnbindGauge(GaugeTile tile)
    {
        tile.ParameterId = string.Empty;
        tile.Title = "New gauge";
        tile.Units = string.Empty;
        tile.ClearValue();
        this.ReindexGauges();
    }

    // What the Dashboard tab says about the loaded dashboard, as the WinForms logger does: its name, how
    // many gauges it has and how many still need a parameter. An imported TunerPro dashboard comes in with
    // its gauges unbound, and an unbound gauge never shows a value, so this is how the user finds out.
    [ObservableProperty] private string _dashboardStatus = "No dashboard loaded.";

    private string _dashboardName = string.Empty;

    private void UpdateDashboardStatus()
    {
        int gauges = this.Gauges.Count;
        int unbound = this.Gauges.Count(g => string.IsNullOrEmpty(g.ParameterId));
        string name = string.IsNullOrEmpty(_dashboardName) ? "Dashboard" : _dashboardName;
        string count = gauges == 1 ? "1 gauge" : $"{gauges} gauges";

        this.DashboardStatus = unbound == 0
            ? $"{name}: {count}, all bound."
            : $"{name}: {count}, {unbound} unbound - double-click a gauge to bind it.";
    }

    /// <summary>Rebuild the id-to-gauges map (after a gauge is added, removed or repointed).</summary>
    public void ReindexGauges()
    {
        this.UpdateDashboardStatus();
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

    /// <summary>The highest PID the support masks cover. Above it are the manufacturer's own, which the masks say
    /// nothing about.</summary>
    private const uint GenericPidCeiling = 0xFF;

    /// <summary>
    /// Grey out the generic PIDs the PCM says it does not have, as the WinForms logger does. Only the generic range
    /// is judged: the manufacturer's own PIDs are absent from the reported set whether or not the module has them,
    /// so switching those off would hide most of the useful parameters on the strength of a question never asked
    /// about them. A null set means the PCM could not say, and nothing is disabled.
    /// </summary>
    private int ApplySupportedPids(HashSet<uint>? supported)
    {
        int disabled = 0;
        foreach (ParameterRow row in this.ParameterRows)
        {
            bool missing = supported != null
                && row.Parameter is PidParameter pid
                && pid.PID <= GenericPidCeiling
                && !supported.Contains(pid.PID);

            row.IsSupportedByPcm = !missing;
            if (missing)
            {
                row.Enabled = false;
                row.Zoom = false;
                disabled++;
            }
        }

        if (disabled > 0)
        {
            _logger.AddDebugMessage($"{disabled} parameters are not supported by this PCM.");
        }

        return disabled;
    }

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

        // Any of these is saved in a profile, so the profile now differs from its file.
        if (affectsLog || e.PropertyName == nameof(ParameterRow.Zoom))
        {
            this.IsProfileModified = true;
        }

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

        // Auxiliary bus values follow the PCM's, as in the log file. They are always read when the bus is
        // on, so they have rows whether or not anything is ticked. An id that is already shown (an
        // aftermarket parameter ticked on the Parameters tab) keeps its one row.
        if (_auxiliaryLogger != null && _database != null)
        {
            foreach (BusParameter parameter in _database.BusParameters
                .OrderBy(p => p.MessageId)
                .ThenBy(p => p.Id, StringComparer.Ordinal))
            {
                if (_rowsById.ContainsKey(parameter.Id))
                {
                    continue;
                }

                // The values are formatted with the selected conversion, or the first one when none is
                // selected, so the units label follows the same rule.
                Conversion? conversion = parameter.SelectedConversion ?? parameter.Conversions.FirstOrDefault();
                ReadingRow auxiliary = new(parameter.Id, parameter.Name, conversion?.Units ?? string.Empty);
                this.Readings.Add(auxiliary);
                _rowsById[parameter.Id] = auxiliary;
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
        this.UpdateAutoSaveAvailability();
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
            _profilePath = null;
            this.IsProfileModified = false;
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
                if (byId.TryGetValue(column.Parameter.Id, out ParameterRow? row) && row.IsSupportedByPcm)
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
        // The sorted Parameters list follows ParameterRows whenever it is filled or cleared.
        this.ParameterRows.CollectionChanged += (_, _) => this.ScheduleDisplayedRowsRebuild();

        // Library messages can arrive on background threads; marshal the status update to the UI.
        _logger = new StatusLogger(
            onUserMessage: message => Dispatcher.UIThread.Post(() => this.StatusText = message),
            onDebugMessage: message =>
            {
                // Stamped here, on the thread that produced the message, not when the UI thread gets round to
                // showing it: that can be later, and the time is what the line is for. Same format as WinForms.
                string stamped = "[" + DateTime.Now.ToString("HH:mm:ss.fff") + "]  " + message;
                Dispatcher.UIThread.Post(() => this.AppendDebug(stamped));
            });

        // Trouble-code descriptions sit in the resource directory (beside the exe on desktop; a copied
        // asset folder on Android), as WinForms/PcmLogger does.
        _codeDefinitions = DiagnosticCodeDefinitions.Load(PlatformPaths.ResourceDirectory, _logger);

        _queryTimeRow.Value = "--";
        this.LoadRecentProfiles();

        // The interface chosen last time (plain properties, so nothing is saved back by loading).
        this.NoInterface = _settings.NoInterface;
        this.UseJ2534 = _settings.UseJ2534;
        this.SelectedPortName = string.IsNullOrEmpty(_settings.DevicePort) ? null : _settings.DevicePort;
        this.SelectedDeviceType = string.IsNullOrEmpty(_settings.DeviceType) ? null : _settings.DeviceType;
        this.SelectedJ2534Device = string.IsNullOrEmpty(_settings.J2534Device) ? null : _settings.J2534Device;
        this.Enable4x = _settings.Enable4x;
        this.UpdateDeviceSummary();

        // The Configuration tab's choices. Backing fields, so loading them doesn't save them straight
        // back; the theme is applied by hand for the same reason.
        _showDebug = _settings.ShowDebug;
        _showDashboard = _settings.ShowDashboard;
        _showMonitors = _settings.ShowMonitors;
        _showPids = _settings.ShowPids;
        _showZoom = _settings.ShowZoom;
        _autoStartLogging = _settings.AutoStartLogging;
        if (!string.IsNullOrEmpty(_settings.LogFolder) && Directory.Exists(_settings.LogFolder))
        {
            _logFolder = _settings.LogFolder;
        }

        // Backing fields, so loading the saved choices doesn't save them straight back.
        _autoSaveAccelerator = _settings.AutoSaveAccelerator;
        _autoSaveKnockRetard = _settings.AutoSaveKnockRetard;
        _autoSaveCruiseButton = _settings.AutoSaveCruiseButton;
        // Backing fields, so loading the saved choice doesn't save it straight back or try to open it
        // before there is a PCM connection to go with it.
        _auxiliaryBusEnabled = _settings.AuxiliaryBusEnabled;
        this.LoadAuxiliarySelection();
        if (_auxiliaryBusEnabled)
        {
            this.EnsureAuxiliaryParameters();
            this.AuxiliaryStatus = "Will start when the PCM is connected.";
        }

        this.UpdateDeviceSummary();
        WriteDefaultDashboardFile();
        this.BuildFromPackage(DefaultLoggerPackage.Create());
    }

    /// <summary>
    /// Write the built-in dashboard as Default.plz in the Dashboards folder, so going back to it is just
    /// picking "Default (built-in)" from the Dashboard list. Rewritten at each start so it always matches
    /// this version; a customized dashboard belongs under its own name. On Android too, where the list is
    /// the only way back to it.
    /// </summary>
    private static void WriteDefaultDashboardFile()
    {
        try
        {
            Directory.CreateDirectory(LoggerSettings.DashboardsFolder);
            PlzFormat.Save(
                Path.Combine(LoggerSettings.DashboardsFolder, LoggerSettings.DefaultDashboardFileName),
                DefaultLoggerPackage.Create());
        }
        catch
        {
            // The default just isn't offered in the list.
        }
    }

    /// <summary>Whether a path is the Default.plz that is rewritten at every start.</summary>
    private static bool IsDefaultDashboardFile(string path) =>
        string.Equals(
            Path.GetFullPath(path),
            Path.GetFullPath(Path.Combine(LoggerSettings.DashboardsFolder, LoggerSettings.DefaultDashboardFileName)),
            StringComparison.OrdinalIgnoreCase);

    /// <summary>The Dashboards folder as a picker start location, or null where there isn't one.</summary>
    private static async Task<IStorageFolder?> GetDashboardsStartFolderAsync(IStorageProvider storage)
    {
#if ANDROID
        await Task.CompletedTask;
        return null;
#else
        try
        {
            Directory.CreateDirectory(LoggerSettings.DashboardsFolder);
            return await storage.TryGetFolderFromPathAsync(LoggerSettings.DashboardsFolder);
        }
        catch
        {
            return null;
        }
#endif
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
    private void BuildFromPackage(LoggerPackage package, string? fileName = null)
    {
        _sourcePackage = package;
        _dashboardName = fileName ?? package.Source?.Name ?? string.Empty;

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
                series.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(MonitorSeries.Visible))
                    {
                        this.RefreshMonitorSummary();
                    }
                };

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
        this.RefreshMonitorSummary();

        // Also when the package has no dashboard, so the line never keeps describing the previous one.
        this.UpdateDashboardStatus();
    }

    /// <summary>The Connect/Disconnect button: connect when idle, release the interface when connected.</summary>
    [RelayCommand(CanExecute = nameof(CanToggleConnection))]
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

    /// <summary>
    /// Asked just before the Logger opens the adapter. A host that has other parts which use the same adapter (the flasher) asks them to let go here;
    /// false means do not connect, and <see cref="BeforeConnectRefusal"/> says why.
    /// </summary>
    public Func<Task<bool>>? BeforeConnectAsync { get; set; }

    /// <summary>What to tell the person when <see cref="BeforeConnectAsync"/> said no.</summary>
    public Func<string?>? BeforeConnectRefusal { get; set; }

    /// <summary>A connect that opened the adapter but got no further: close it again, so the port is free for the next try instead of "Access to the path is denied".</summary>
    private void ReleaseFailedConnection()
    {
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
    }

    /// <summary>
    /// After the person has chosen an interface in the Device Connection dialog: connect to it straight away, as the WinForms logger does. Whatever was connected is
    /// let go of first, so a changed choice takes effect. "No interface" only disconnects.
    /// </summary>
    public async Task ConnectToChosenDeviceAsync()
    {
        bool reconnecting = this.IsConnected;
        if (reconnecting)
        {
            await this.Disconnect();
        }

        if (this.NoInterface)
        {
            return;
        }

        // The PCM does not answer for a few seconds after a logging session ends, so a reconnect that finds no PCM is tried again a few times.
        int attempts = reconnecting ? 4 : 1;
        for (int attempt = 1; attempt <= attempts && !this.IsConnected; attempt++)
        {
            if (reconnecting)
            {
                this.StatusText = attempt == 1 ? "Reconnecting..." : $"Reconnecting (try {attempt} of {attempts})...";
                await Task.Delay(TimeSpan.FromSeconds(4));
            }

            await this.Connect();
        }
    }

    /// <summary>Lets go of the adapter for another part of the program: stops logging and releases it. Nothing happens when it is not connected.</summary>
    public Task ReleaseAdapterAsync() => this.IsConnected ? this.Disconnect() : Task.CompletedTask;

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

        // Release the analyzer with the PCM interface; it is opened again on the next connect.
        await _auxiliaryGate.WaitAsync();
        try
        {
            await this.StopAuxiliaryBusAsync();
            this.AuxiliaryStatus = this.AuxiliaryBusEnabled ? "Will start when the PCM is connected." : "Off.";
        }
        finally
        {
            _auxiliaryGate.Release();
        }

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
        _profilePath = null;
        this.IsProfileModified = false;
        this.AvailableParameters.Clear();
        this.ParameterRows.Clear();
        this.Readings.Clear();
        _rowsById.Clear();
        _autoRecording = false;
        this.UpdateAutoSaveAvailability();
        this.IsConnected = false;
        this.UpdateDeviceSummary();
        this.StatusText = "Disconnected.";
    }

    [RelayCommand]
    private async Task Connect()
    {
        if (this.IsConnected)
        {
            return;
        }

        if (this.NoInterface)
        {
            this.StatusText = "No interface selected - use Select OBD2 Device.";
            return;
        }

        if (this.BeforeConnectAsync != null && !await this.BeforeConnectAsync())
        {
            this.StatusText = this.BeforeConnectRefusal?.Invoke() ?? "The adapter is in use.";
            return;
        }

        try
        {
            string? portUsed = null;   // for the Devices summary once connected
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

                portUsed = portName;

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
                this.ReleaseFailedConnection();
                return;
            }

            Protocol protocol = new();
            ToolPresentNotifier notifier = new(_device, protocol, _logger);
            _vehicle = new Vehicle(_device, protocol, _logger, notifier, string.Empty)
            {
                Enable4xReadWrite = this.Enable4x,
            };

            // Look for the PCM on every bus the interface can reach (VPW, then CAN), as the WinForms
            // logger does. QueryOperatingSystemId is the VPW-shaped query and never changes bus, so a
            // CAN PCM was never found. This also leaves the interface on the bus that answered, and
            // Vehicle.LastDetectedBus is what makes the logging session poll a CAN PCM the CAN way.
            this.StatusText = "Looking for the PCM on VPW and CAN...";
            DetectedModule? pcm = await _vehicle.DetectAndSelectPcm(CancellationToken.None);
            if (pcm == null)
            {
                this.StatusText = $"Connected to {_device.GetDeviceType()}, but no PCM was found on VPW or CAN.";
                this.ReleaseFailedConnection();
                return;
            }

            _osid = pcm.Osid;
            string bus = pcm.Bus == BusProtocol.Can500k ? "CAN" : "VPW";

            // Ask which generic PIDs the PCM has, to grey out the rest. Null means it could not say (a CAN PCM, or
            // one that does not answer), and then nothing is disabled.
            this.StatusText = "Reading the PCM's supported parameters...";
            HashSet<uint>? supportedPids = null;
            try
            {
                supportedPids = await _vehicle.ReadSupportedPids(CancellationToken.None);
            }
            catch (Exception exception)
            {
                _logger.AddDebugMessage("Unable to read the supported PIDs: " + exception.Message);
            }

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
            int unsupportedCount = this.ApplySupportedPids(supportedPids);
            if (_pendingSetup != null)
            {
                LoggerPackage pending = _pendingSetup;
                this.ApplySetup(pending, this.ProfileName);
            }
            else if (!this.TryLoadLastProfile())
            {
                this.TryLoadDefaultProfile();
            }

            this.IsConnected = true;
            this.StatusText = $"Connected: {_device.GetDeviceType()}, OSID {_osid} on {bus}."
                + (unsupportedCount > 0 ? $" {unsupportedCount} parameters are not supported by this PCM." : string.Empty);

            // Say what was actually found, not just what was asked for: "Auto-detect on COM2" becomes
            // "OBDX Pro VT on COM2 - CAN". Disconnect puts the selection back.
            this.DeviceSummary = portUsed != null
                ? $"{_device.GetDeviceType()} on {portUsed} - {bus}"
                : $"J2534: {this.SelectedJ2534Device} - {bus}";

            // Bring the auxiliary bus up first, so a log that starts by itself already has its columns.
            // A failure there is reported on the Configuration tab and does not stop the connection.
            if (this.AuxiliaryBusEnabled)
            {
                await this.ApplyAuxiliaryBusAsync();
            }

            // Auto start logging if asked and parameters are already selected (the Configuration option).
            if (this.AutoStartLogging && !this.IsLogging && this.BuildSelectedColumns().Count > 0)
            {
                this.Start();
            }
        }
        catch (Exception exception)
        {
            this.StatusText = "Connect failed: " + exception.Message;
            this.ReleaseFailedConnection();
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

    /// <summary>Open a profile from the recent list. A file that has since been moved or deleted is
    /// dropped from the list instead of failing.</summary>
    [RelayCommand]
    private async Task OpenRecentProfile(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        if (!this.IsConnected || _database == null)
        {
            this.StatusText = "Connect to a PCM before opening a profile.";
            return;
        }

        if (!File.Exists(path))
        {
            this.RemoveRecentProfile(path);
            this.StatusText = $"'{Path.GetFileName(path)}' no longer exists and was removed from the recent list.";
            return;
        }

        if (!await this.ConfirmDiscardChangesAsync())
        {
            return;
        }

        this.LoadProfileFromPath(path);
    }

    /// <summary>Read a .LogProfile and apply it to the Parameters tab. A file the reader cannot read is not applied: the
    /// current profile stays, the status line says why, and false is returned. With <paramref name="refuseEmpty"/>, a
    /// profile that yields no parameters (nothing in it applies to this PCM) is refused too.</summary>
    private bool LoadProfileFromPath(string path, bool refuseEmpty = false)
    {
        if (_database == null)
        {
            return false;
        }

        try
        {
            LogProfileReader reader = new(_database, _osid, _logger);
            LogProfile read = reader.Read(path);
            if (reader.ReadError != null)
            {
                // Posted, like the reader's own "Unable to load profile" message, so that this one (which says why) is shown last.
                string why = $"Could not open '{Path.GetFileName(path)}': {reader.ReadError.TrimEnd('.')}. The current profile is unchanged.";
                Dispatcher.UIThread.Post(() => this.StatusText = why);
                return false;
            }

            if (refuseEmpty && read.IsEmpty)
            {
                return false;
            }

            _profile = read;

            // Apply the profile to the Parameters tab: enable the matching rows, set their units and
            // zoom. The rows are the source of truth, so the live-value pane and Start follow from them.
            this.ApplyProfileToParameterRows(_profile);

            this.ProfileName = System.IO.Path.GetFileName(path);
            _profilePath = path;
            this.IsProfileModified = false;
            _settings.LastProfile = path;
            this.AddRecentProfile(path);
            this.StatusText = $"Loaded profile '{this.ProfileName}' ({this.Readings.Count} parameters).";

            // Auto start logging if asked and already connected (the Configuration tab option).
            if (this.AutoStartLogging && this.IsConnected && !this.IsLogging)
            {
                this.Start();
            }

            return true;
        }
        catch (Exception exception)
        {
            this.StatusText = "Open profile failed: " + exception.Message;
            return false;
        }
    }

    /// <summary>
    /// On connect, start with the profile used last time, as the WinForms logger does, instead of always going back
    /// to the built-in one. False when there is none, its file has gone, or it cannot be read for this PCM; the
    /// caller then falls back to the default.
    /// </summary>
    private bool TryLoadLastProfile()
    {
        string last = _settings.LastProfile;
        if (string.IsNullOrEmpty(last) || !File.Exists(last))
        {
            return false;
        }

        // A damaged profile, or one with nothing this PCM supports, comes back empty; use the default instead of
        // showing an empty profile under that name.
        return this.LoadProfileFromPath(last, refuseEmpty: true);
    }

    // Recently opened or saved profiles, newest first, kept across runs in the logger's settings file.
    private readonly LoggerSettings _settings = LoggerSettings.Load();

    public ObservableCollection<RecentProfileItem> RecentProfiles { get; } = new();

    private void LoadRecentProfiles()
    {
        this.RecentProfiles.Clear();
        foreach (string path in _settings.RecentProfiles)
        {
            this.RecentProfiles.Add(new RecentProfileItem(path));
        }
    }

    private void AddRecentProfile(string path)
    {
        _settings.AddRecentProfile(path);
        _settings.Save();
        this.LoadRecentProfiles();
    }

    private void RemoveRecentProfile(string path)
    {
        _settings.RemoveRecentProfile(path);
        _settings.Save();
        this.LoadRecentProfiles();
    }

    /// <summary>If the profile has unsaved changes, ask before they are thrown away. True means go on.</summary>
    private async Task<bool> ConfirmDiscardChangesAsync()
    {
        if (!this.IsProfileModified || this.ConfirmAsync == null)
        {
            return true;
        }

        return await this.ConfirmAsync(
            $"'{this.ProfileName}' has unsaved changes. Discard them?");
    }

    /// <summary>Start an empty profile: every parameter off, ready to be picked on the Parameters tab.</summary>
    [RelayCommand]
    private async Task NewProfile()
    {
        if (!this.IsConnected || _database == null)
        {
            this.StatusText = "Connect to a PCM before creating a profile.";
            return;
        }

        if (!await this.ConfirmDiscardChangesAsync())
        {
            return;
        }

        _profile = new LogProfile();
        this.ApplyProfileToParameterRows(_profile);
        this.ProfileName = "(new profile)";
        _profilePath = null;
        this.IsProfileModified = false;
        this.StatusText = "New profile. Enable parameters on the Parameters tab.";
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
        _controller.PreTriggerSeconds = this.AutoSaveActive ? AutoSavePreTriggerSeconds : 0;

        // Set before Start so the first session already includes the auxiliary columns, if the bus is on.
        _controller.SetAuxiliaryBus(_auxiliaryLogger);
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
                _recordingPath = path;
                this.StatusText = "Recording frame 0";
            });
        _controller.RecordingStopped += rows =>
            Dispatcher.UIThread.Post(() =>
            {
                this.IsRecording = false;
                this.StatusText = this.DescribeFinishedRecording(rows);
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
#if ANDROID
            // The phone has no Save As, so a recording goes straight to the log folder.
            string folder = this.LogFolder;
            _recordingIsTemporary = false;
#else
            // Starting another recording would replace the one waiting to be saved, so settle that first.
            if (!await this.ResolveUnsavedRecordingAsync())
            {
                return;
            }

            string folder = TemporaryRecordingFolder;
            _recordingIsTemporary = true;
#endif
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "PcmLog_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv");
            await _controller.StartRecordingAsync(path);
        }
        catch (Exception exception)
        {
            _recordingIsTemporary = false;
            this.StatusText = "Could not start recording: " + exception.Message;
        }
    }

    private static string TemporaryRecordingFolder =>
        Path.Combine(Path.GetTempPath(), "PCMLogger", "Recordings");

    /// <summary>Move the finished recording out of the temporary folder to a place the user picks.</summary>
    [RelayCommand]
    private async Task SaveLog() => await this.SaveUnsavedRecordingAsync();

    /// <summary>True when the recording was saved. False when the user cancelled or the save failed, in which
    /// case the recording is still waiting.</summary>
    private async Task<bool> SaveUnsavedRecordingAsync()
    {
        string? temp = _unsavedRecordingPath;
        if (temp == null || !File.Exists(temp))
        {
            this.ForgetUnsavedRecording();
            return true;
        }

        if (!await this.SaveTemporaryRecordingAsync(temp, _unsavedRecordingRows, ", press Save Log to try again"))
        {
            return false;
        }

        this.ForgetUnsavedRecording();
        return true;
    }

    /// <summary>Ask where to keep a recording from the temporary folder, move it there and say so. False when the
    /// user cancelled or the copy failed; the recording is then still in the temporary folder.</summary>
    private async Task<bool> SaveTemporaryRecordingAsync(string temp, int rows, string retryHint)
    {
        IStorageProvider? storage = GetStorageProvider();
        if (storage == null)
        {
            return false;
        }

        Directory.CreateDirectory(this.LogFolder);
        IStorageFile? file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = $"Save log ({rows:N0} frames)",
            DefaultExtension = "csv",
            SuggestedFileName = Path.GetFileName(temp),
            SuggestedStartLocation = await storage.TryGetFolderFromPathAsync(this.LogFolder),
            FileTypeChoices = new[]
            {
                new FilePickerFileType("Log files (*.csv)") { Patterns = new[] { "*.csv" } },
                new FilePickerFileType("All files") { Patterns = new[] { "*" } },
            },
        });

        if (file == null)
        {
            return false;
        }

        string destination = file.Path.LocalPath;
        try
        {
            // Copy then delete rather than move: the temporary folder may be on another drive.
            File.Copy(temp, destination, overwrite: true);
            File.Delete(temp);
        }
        catch (Exception exception)
        {
            this.StatusText = $"Not saved - the recording is kept{retryHint}. {exception.Message} (Recording: {temp})";
            return false;
        }

        this.StatusText = $"Saved {rows:N0} frames to {destination}";
        return true;
    }

    // ---- Recordings left behind by a run that ended without asking (a crash, or the process being killed) ----------

    /// <summary>A recording found in the temporary folder at start-up.</summary>
    public sealed record LeftoverRecording(string Path, int Frames, long Bytes, DateTime Modified);

    /// <summary>
    /// The recordings in the temporary folder that no running logger owns: a recording is moved out of that folder
    /// when it is saved or discarded, so one still there was left by a run that ended without asking. A file another
    /// copy of the logger is still writing is open, so it is skipped, and a file with no data rows has nothing to
    /// keep and is not offered (it is not deleted either).
    /// </summary>
    public List<LeftoverRecording> FindLeftoverRecordings()
    {
        List<LeftoverRecording> found = new();
        try
        {
            if (!Directory.Exists(TemporaryRecordingFolder))
            {
                return found;
            }

            foreach (string path in Directory.GetFiles(TemporaryRecordingFolder, "*.csv"))
            {
                try
                {
                    using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    {
                    }

                    int frames = File.ReadLines(path).Count() - 1;   // the first line is the column names
                    if (frames > 0)
                    {
                        FileInfo info = new(path);
                        found.Add(new LeftoverRecording(path, frames, info.Length, info.LastWriteTime));
                    }
                }
                catch (IOException)
                {
                    // In use by another copy of the logger, or unreadable: leave it alone.
                }
            }
        }
        catch (Exception exception)
        {
            _logger.AddDebugMessage("Unable to look for leftover recordings: " + exception.Message);
        }

        return found.OrderBy(r => r.Modified).ToList();
    }

    /// <summary>Ask where to keep one leftover recording and move it there. False when cancelled or it failed.</summary>
    public Task<bool> SaveLeftoverRecordingAsync(LeftoverRecording recording) =>
        this.SaveTemporaryRecordingAsync(recording.Path, recording.Frames, ", it will be offered again next time");

    /// <summary>Delete leftover recordings the user has chosen to delete. Returns how many were deleted.</summary>
    public int DeleteLeftoverRecordings(IEnumerable<LeftoverRecording> recordings)
    {
        int deleted = 0;
        foreach (LeftoverRecording recording in recordings)
        {
            try
            {
                File.Delete(recording.Path);
                deleted++;
            }
            catch (Exception exception)
            {
                this.StatusText = $"Could not delete {Path.GetFileName(recording.Path)}: {exception.Message}";
            }
        }

        if (deleted > 0)
        {
            this.StatusText = deleted == 1 ? "Deleted 1 leftover recording." : $"Deleted {deleted} leftover recordings.";
        }

        return deleted;
    }

    /// <summary>Show the temporary recordings folder in the file manager.</summary>
    public async Task OpenLeftoverRecordingsFolderAsync()
    {
        try
        {
            ILauncher? launcher = GetLauncher();
            if (launcher != null && Directory.Exists(TemporaryRecordingFolder))
            {
                await launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(TemporaryRecordingFolder));
            }
        }
        catch (Exception exception)
        {
            this.StatusText = "Could not open the recordings folder: " + exception.Message;
        }
    }

    private void ForgetUnsavedRecording()
    {
        _unsavedRecordingPath = null;
        _unsavedRecordingRows = 0;
        this.HasUnsavedRecording = false;
    }

    /// <summary>
    /// If a recording is waiting to be saved, ask what to do with it before it is replaced or the app closes.
    /// True means go on (saved, or deliberately discarded); false means the user cancelled.
    /// </summary>
    public async Task<bool> ResolveUnsavedRecordingAsync()
    {
        if (!this.HasUnsavedRecording || this.AskSaveRecordingAsync == null)
        {
            return true;
        }

        bool? answer = await this.AskSaveRecordingAsync(
            $"The last recording ({_unsavedRecordingRows:N0} frames) has not been saved. Save it?");
        if (answer == null)
        {
            return false;
        }

        if (answer == true)
        {
            return await this.SaveUnsavedRecordingAsync();
        }

        try
        {
            if (_unsavedRecordingPath != null)
            {
                File.Delete(_unsavedRecordingPath);
            }
        }
        catch (Exception)
        {
            // A temporary file that cannot be removed now is harmless.
        }

        this.ForgetUnsavedRecording();
        return true;
    }

    /// <summary>Stop a recording in progress and wait until it has been closed. Used before the app closes.</summary>
    public async Task StopRecordingAsync()
    {
        if (_controller != null && _controller.IsRecording)
        {
            _controller.StopRecording();

            // The stop is reported on the UI thread; let it run so the recording is ready to be saved.
            await Dispatcher.UIThread.InvokeAsync(() => { });
        }
    }

    /// <summary>
    /// What to tell the user once a recording has closed. A recording with no rows is just the header, so
    /// it is removed rather than left in the log folder as clutter.
    /// </summary>
    private string DescribeFinishedRecording(int rows)
    {
        string? path = _recordingPath;
        _recordingPath = null;
        bool temporary = _recordingIsTemporary;
        _recordingIsTemporary = false;

        if (rows == 0)
        {
            if (path != null)
            {
                try
                {
                    File.Delete(path);
                }
                catch (Exception)
                {
                    // An empty file left behind is harmless.
                }
            }

            return "Nothing was recorded.";
        }

        if (temporary && path != null)
        {
            _unsavedRecordingPath = path;
            _unsavedRecordingRows = rows;
            this.HasUnsavedRecording = true;
            return $"Recorded {rows:N0} frames. Save Log to keep a copy.";
        }

        return path != null
            ? $"Recorded {rows:N0} frames to {path}"
            : $"Recorded {rows:N0} frames.";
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

        _autoRecording = false;
        this.IsLogging = false;
        this.IsRecording = false;
        // Freeze the strip chart where it stopped, so the last data can be inspected.
        this.IsMonitorPaused = true;
        this.StatusText = this.IsConnected ? "Stopped." : "Not connected.";
    }

    // ---- Auto-save --------------------------------------------------------------------------------------
    // Records by itself while a condition holds, instead of on the Record button: the accelerator pedal
    // above 80, knock retard above 0, or the cruise Set button pressed (the Uno logger's options). The two
    // seconds before the condition began are included. An option only counts while its parameter is
    // ticked on the Parameters tab, since without it there is nothing to watch.

    private const string AcceleratorPedalPositionId = "AcceleratorPedalPosition";
    private const string AcceleratorPedalId = "AcceleratorPedal";
    private const string KnockRetardId = "KnockRetardDegrees";
    private const string CruiseSetCoastSwitchId = "CruiseSetCoastSwitch";
    private const double AutoSavePreTriggerSeconds = 2;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutoSaveActive))]
    private bool _autoSaveAccelerator;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutoSaveActive))]
    private bool _autoSaveKnockRetard;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutoSaveActive))]
    private bool _autoSaveCruiseButton;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutoSaveActive))]
    private bool _autoSaveAcceleratorAvailable;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutoSaveActive))]
    private bool _autoSaveKnockRetardAvailable;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutoSaveActive))]
    private bool _autoSaveCruiseButtonAvailable;

    /// <summary>True when at least one ticked auto-save condition can actually be watched.</summary>
    public bool AutoSaveActive =>
        (this.AutoSaveAccelerator && this.AutoSaveAcceleratorAvailable)
        || (this.AutoSaveKnockRetard && this.AutoSaveKnockRetardAvailable)
        || (this.AutoSaveCruiseButton && this.AutoSaveCruiseButtonAvailable);

    // True while a recording started by auto-save is open, so only that one is stopped by it.
    private bool _autoRecording;

    // A start is under way (it writes a header first); don't begin a second one meanwhile.
    private bool _autoSaveStarting;

    partial void OnAutoSaveAcceleratorChanged(bool value) => this.AutoSaveOptionChanged();

    partial void OnAutoSaveKnockRetardChanged(bool value) => this.AutoSaveOptionChanged();

    partial void OnAutoSaveCruiseButtonChanged(bool value) => this.AutoSaveOptionChanged();

    private void AutoSaveOptionChanged()
    {
        _settings.AutoSaveAccelerator = this.AutoSaveAccelerator;
        _settings.AutoSaveKnockRetard = this.AutoSaveKnockRetard;
        _settings.AutoSaveCruiseButton = this.AutoSaveCruiseButton;
        _settings.Save();
        this.ApplyAutoSaveState();
    }

    partial void OnAutoSaveAcceleratorAvailableChanged(bool value) => this.ApplyAutoSaveState();

    partial void OnAutoSaveKnockRetardAvailableChanged(bool value) => this.ApplyAutoSaveState();

    partial void OnAutoSaveCruiseButtonAvailableChanged(bool value) => this.ApplyAutoSaveState();

    /// <summary>Keep the Record button and the controller's lead-up buffer in step with the options.</summary>
    private void ApplyAutoSaveState()
    {
        this.OnPropertyChanged(nameof(RecordButtonText));
        this.OnPropertyChanged(nameof(CanRecordManually));

        if (_controller != null)
        {
            _controller.PreTriggerSeconds = this.AutoSaveActive ? AutoSavePreTriggerSeconds : 0;
        }

        // Turning auto-save off while it is recording ends that recording.
        if (!this.AutoSaveActive && _autoRecording)
        {
            _autoRecording = false;
            _controller?.StopRecording();
        }
    }

    /// <summary>Enable each option only if its parameter is among the ticked ones.</summary>
    private void UpdateAutoSaveAvailability()
    {
        bool accelerator = false;
        bool knock = false;
        bool cruise = false;

        foreach (ParameterRow row in this.ParameterRows)
        {
            if (!row.Enabled)
            {
                continue;
            }

            if (row.Id == AcceleratorPedalPositionId || row.Id == AcceleratorPedalId)
            {
                accelerator = true;
            }
            else if (row.Id == KnockRetardId)
            {
                knock = true;
            }
            else if (row.Id == CruiseSetCoastSwitchId)
            {
                cruise = true;
            }
        }

        this.AutoSaveAcceleratorAvailable = accelerator;
        this.AutoSaveKnockRetardAvailable = knock;
        this.AutoSaveCruiseButtonAvailable = cruise;
    }

    /// <summary>Start or stop the recording to match the conditions in this row. UI thread.</summary>
    private void EvaluateAutoSave(IReadOnlyList<LogRowElement> row)
    {
        LoggingController? controller = _controller;
        if (controller == null || !this.AutoSaveActive)
        {
            return;
        }

        bool shouldBeRecording = false;
        foreach (LogRowElement element in row)
        {
            if (this.AutoSaveAccelerator
                && (element.ParameterId == AcceleratorPedalPositionId || element.ParameterId == AcceleratorPedalId))
            {
                shouldBeRecording |= element.ValueAsNumber > 80;
            }

            if (this.AutoSaveKnockRetard && element.ParameterId == KnockRetardId)
            {
                shouldBeRecording |= element.ValueAsNumber > 0;
            }

            if (this.AutoSaveCruiseButton && element.ParameterId == CruiseSetCoastSwitchId)
            {
                shouldBeRecording |= element.ValueAsString == "Pressed";
            }
        }

        if (shouldBeRecording && !controller.IsRecording && !_autoSaveStarting)
        {
            _autoSaveStarting = true;
            _ = this.StartAutoRecordingAsync(controller);
        }
        else if (!shouldBeRecording && _autoRecording && controller.IsRecording)
        {
            _autoRecording = false;
            controller.StopRecording();
        }
    }

    private async Task StartAutoRecordingAsync(LoggingController controller)
    {
        try
        {
            // A recording started by a trigger is kept: nobody is at the keyboard to click Save Log.
            _recordingIsTemporary = false;
            Directory.CreateDirectory(this.LogFolder);
            string path = Path.Combine(this.LogFolder, "PcmLog_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv");
            await controller.StartRecordingAsync(path);
            _autoRecording = true;
        }
        catch (Exception exception)
        {
            this.StatusText = "Auto-save could not start recording: " + exception.Message;
        }
        finally
        {
            _autoSaveStarting = false;
        }
    }

    // ---- Auxiliary bus -----------------------------------------------------------------------------------
    // Reads aftermarket CAN sensors (an AEM wideband and the like) from a second interface while the PCM
    // is logged, as the WinForms logger does. The interface is chosen like the PCM's (any serial type or a
    // J2534 device, or the SeeedStudio USB-CAN analyzer) and must be different hardware from it. Desktop only: it needs serial-port enumeration, which Android doesn't have
    // here. A failure to open it is reported and ignored, because a second bus that won't open is no
    // reason to stop logging the PCM.

#if ANDROID
    public bool AuxiliaryBusSupported => false;
#else
    public bool AuxiliaryBusSupported => true;
#endif

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAuxiliaryBus))]
    private bool _auxiliaryBusEnabled;

    /// <summary>The Auxiliary Bus tab and its device picker are shown only while the View option is ticked,
    /// as in the WinForms logger: few people have a second bus, so they stay out of the way until asked for.</summary>
    public bool ShowAuxiliaryBus => this.AuxiliaryBusSupported && this.AuxiliaryBusEnabled;

    /// <summary>The broadcast parameters the auxiliary bus can supply, for the Auxiliary Bus tab.</summary>
    public ObservableCollection<AuxiliaryParameterRow> AuxiliaryParameters { get; } = new();

    /// <summary>Fill the Auxiliary Bus grid the first time it is needed. It does not need a PCM connection, so a
    /// database is loaded just for listing; the connected one is given the same units when the bus starts.</summary>
    private void EnsureAuxiliaryParameters()
    {
#if !ANDROID
        if (this.AuxiliaryParameters.Count > 0)
        {
            return;
        }

        try
        {
            ParameterDatabase database = _database ?? new ParameterDatabase(PlatformPaths.ResourceDirectory);
            if (_database == null)
            {
                database.LoadDatabase();
            }

            foreach (BusParameter parameter in database.ListParametersForConnection(_osid, ParameterSources.AuxiliaryConnection)
                .OfType<BusParameter>())
            {
                _settings.AuxiliaryUnits.TryGetValue(parameter.Name, out string? saved);
                this.AuxiliaryParameters.Add(new AuxiliaryParameterRow(parameter, saved, this.OnAuxiliaryUnitsChanged));
            }
        }
        catch (Exception exception)
        {
            _logger.AddDebugMessage("Unable to list the auxiliary bus parameters: " + exception.Message);
        }
#endif
    }

    private void OnAuxiliaryUnitsChanged(AuxiliaryParameterRow row)
    {
        _settings.AuxiliaryUnits[row.Name] = row.SelectedUnit;
        _settings.Save();

        // The bus may already be running on the connected database's own copy of the parameter.
        BusParameter? live = _database?.BusParameters.FirstOrDefault(p => p.Id == row.Parameter.Id);
        if (live != null && !ReferenceEquals(live, row.Parameter))
        {
            live.SelectedConversion = live.Conversions?.FirstOrDefault(c => c.Units == row.SelectedUnit);
        }
    }

    /// <summary>Give the connected database's bus parameters the units chosen on the Auxiliary Bus tab.</summary>
    private void ApplyAuxiliaryUnits(ParameterDatabase database)
    {
        foreach (BusParameter parameter in database.BusParameters)
        {
            string? units = _settings.AuxiliaryUnits.TryGetValue(parameter.Name, out string? saved) ? saved : null;
            parameter.SelectedConversion =
                parameter.Conversions?.FirstOrDefault(c => c.Units == units) ?? parameter.Conversions?.FirstOrDefault();
        }
    }

    [ObservableProperty]
    private string _auxiliaryStatus = "Off.";

    /// <summary>The interface chosen for the auxiliary bus; empty ("none") until one is picked.</summary>
    private DeviceSelection _auxiliarySelection = DeviceSelection.None;

    [ObservableProperty]
    private string _auxiliarySummary = "No interface selected";

    public DeviceSelection AuxiliarySelection => _auxiliarySelection;

    private AuxiliaryBusLogger? _auxiliaryLogger;
    private Device? _auxiliaryDevice;

    // Opening and closing the analyzer must not overlap (a toggle followed quickly by a port change).
    private readonly SemaphoreSlim _auxiliaryGate = new(1, 1);

    partial void OnAuxiliaryBusEnabledChanged(bool value)
    {
        _settings.AuxiliaryBusEnabled = value;
        _settings.Save();

        if (value)
        {
            this.EnsureAuxiliaryParameters();
        }

        _ = this.ApplyAuxiliaryBusAsync();
    }

    /// <summary>The PCM interface as a selection, so it can be compared with the auxiliary one.</summary>
    private DeviceSelection PcmSelection =>
        this.NoInterface
            ? DeviceSelection.None
            : this.UseJ2534
                ? new DeviceSelection(DeviceConstants.DeviceCategoryJ2534, this.SelectedJ2534Device, string.Empty, string.Empty)
                : new DeviceSelection(DeviceConstants.DeviceCategorySerial, string.Empty, this.SelectedPortName, this.SelectedDeviceType);

    /// <summary>Whether two selections are the same piece of hardware: the same serial port, or the same J2534
    /// device. The serial device type is ignored, since the PCM's can be "auto-detect" and still be that port.</summary>
    private static bool SameHardware(DeviceSelection a, DeviceSelection b)
    {
        if (!a.IsSelected || !b.IsSelected || a.Category != b.Category)
        {
            return false;
        }

        return a.Category == DeviceConstants.DeviceCategoryJ2534
            ? !string.IsNullOrEmpty(a.J2534DeviceType)
                && string.Equals(a.J2534DeviceType, b.J2534DeviceType, StringComparison.OrdinalIgnoreCase)
            : !string.IsNullOrEmpty(a.SerialPort)
                && string.Equals(a.SerialPort, b.SerialPort, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Load the saved auxiliary interface. Settings from before it was an ordinary choice hold only a
    /// port, which was always the SeeedStudio analyzer.</summary>
    private void LoadAuxiliarySelection()
    {
        string category = _settings.AuxiliaryDeviceCategory;
        if (string.IsNullOrEmpty(category) && !string.IsNullOrEmpty(_settings.AuxiliaryPort))
        {
            _auxiliarySelection = new DeviceSelection(
                DeviceConstants.DeviceCategorySerial, string.Empty, _settings.AuxiliaryPort, UsbCanAnalyzerDevice.DeviceType);
        }
        else
        {
            _auxiliarySelection = new DeviceSelection(
                category, _settings.AuxiliaryJ2534Device, _settings.AuxiliaryPort, _settings.AuxiliaryDeviceType);
        }

        this.AuxiliarySummary = _auxiliarySelection.Describe();
    }

    /// <summary>Tell the user something they must not miss: a popup where there is a dialog host, with the
    /// same text on the status line either way.</summary>
    private async Task TellUserAsync(string title, string message)
    {
        this.StatusText = message;
        if (this.ShowMessageAsync != null)
        {
            await this.ShowMessageAsync(title, message);
        }
    }

    /// <summary>
    /// Use <paramref name="chosen"/> for the auxiliary bus. One interface cannot serve both buses, so choosing
    /// the PCM's hands it over (as the WinForms logger does) rather than leaving the user to undo that first,
    /// unless the PCM is connected through it right now.
    /// </summary>
    public async Task ChooseAuxiliaryDeviceAsync(DeviceSelection chosen)
    {
        if (chosen.IsSelected && !chosen.IsUsable)
        {
            await this.TellUserAsync(
                "Auxiliary device",
                "That interface is not fully specified, so the auxiliary bus is unchanged.");
            return;
        }

        if (SameHardware(chosen, this.PcmSelection))
        {
            if (this.IsConnected)
            {
                await this.TellUserAsync(
                    "Auxiliary device",
                    $"{chosen.Describe()} is the PCM interface and is connected. Disconnect first, or choose another interface. "
                    + "The auxiliary bus is unchanged.");
                return;
            }

            this.NoInterface = true;
            this.UseJ2534 = false;
            this.SelectedPortName = null;
            this.SelectedDeviceType = null;
            this.SelectedJ2534Device = null;
            this.UpdateDeviceSummary();
            this.SaveDeviceSelection();
            await this.TellUserAsync(
                "Auxiliary device",
                $"{chosen.Describe()} was the PCM's interface, so it has been released from the PCM. "
                + "Choose a PCM interface with Select OBD2 Device.");
        }

        _auxiliarySelection = chosen;
        _settings.AuxiliaryDeviceCategory = chosen.IsSelected ? chosen.Category : string.Empty;
        _settings.AuxiliaryPort = chosen.SerialPort;
        _settings.AuxiliaryDeviceType = chosen.SerialPortDeviceType;
        _settings.AuxiliaryJ2534Device = chosen.J2534DeviceType;
        _settings.Save();
        this.AuxiliarySummary = chosen.Describe();
        this.OnPropertyChanged(nameof(AuxiliarySelection));

        if (this.AuxiliaryBusEnabled)
        {
            await this.ApplyAuxiliaryBusAsync();
        }
    }

    /// <summary>Open the analyzer and start reading it, or stop, to match the settings and connection.</summary>
    private async Task ApplyAuxiliaryBusAsync()
    {
#if !ANDROID
        await _auxiliaryGate.WaitAsync();
        try
        {
            await this.StopAuxiliaryBusAsync();

            if (!this.AuxiliaryBusEnabled)
            {
                this.AuxiliaryStatus = "Off.";
                return;
            }

            ParameterDatabase? database = _database;
            if (database == null)
            {
                this.AuxiliaryStatus = "Will start when the PCM is connected.";
                return;
            }

            DeviceSelection wanted = _auxiliarySelection;
            if (!wanted.IsUsable)
            {
                this.AuxiliaryStatus = "Choose an interface for the auxiliary bus.";
                return;
            }

            if (SameHardware(wanted, this.PcmSelection))
            {
                this.AuxiliaryStatus = $"{wanted.Describe()} is the PCM's interface. The auxiliary bus needs its own.";
                return;
            }

            Device? device = null;
            try
            {
                this.AuxiliaryStatus = $"Opening {wanted.Describe()}...";

                device = await Task.Run(() => wanted.Category == DeviceConstants.DeviceCategoryJ2534
                    ? DeviceFactory.CreateJ2534Device(wanted.J2534DeviceType, _logger)
                    : DeviceFactory.CreateSerialDevice(wanted.SerialPort, wanted.SerialPortDeviceType, _logger));

                if (device == null || !await device.Initialize())
                {
                    device?.Dispose();
                    this.AuxiliaryStatus = $"Unable to open {wanted.Describe()}.";
                    return;
                }

                // Whichever bus the interface can do. One that offers both is put on CAN, since a VPW auxiliary
                // bus is the rarer case and the PCM interface is usually the VPW one (as in the WinForms logger).
                BusProtocol protocol = device.MonitorableProtocols.Contains(BusProtocol.Can500k)
                    ? BusProtocol.Can500k
                    : BusProtocol.VPW;

                this.ApplyAuxiliaryUnits(database);
                AuxiliaryBusLogger busLogger = new(database, _logger);
                await busLogger.Start(device, protocol);
                if (!busLogger.IsRunning)
                {
                    device.Dispose();
                    this.AuxiliaryStatus = $"{wanted.Describe()} could not start reading {protocol}.";
                    return;
                }

                _auxiliaryDevice = device;
                _auxiliaryLogger = busLogger;
                _controller?.SetAuxiliaryBus(busLogger);
                this.RebuildReadings();
                this.AuxiliaryStatus = $"Reading {protocol} on {wanted.Describe()}.";
            }
            catch (Exception exception)
            {
                // Opening a port that is absent or held by something else throws rather than returning
                // false. Logging the PCM carries on without the second bus.
                device?.Dispose();
                this.AuxiliaryStatus = $"Unable to open {wanted.Describe()}: {exception.Message}";
                _logger.AddDebugMessage(exception.ToString());
            }
        }
        finally
        {
            _auxiliaryGate.Release();
        }
#else
        await Task.CompletedTask;
#endif
    }

    /// <summary>Stop reading the analyzer and release it. The read loop must end before the device is
    /// disposed, or the driver can still be servicing a read when the port closes.</summary>
    private async Task StopAuxiliaryBusAsync()
    {
        _controller?.SetAuxiliaryBus(null);

        AuxiliaryBusLogger? busLogger = _auxiliaryLogger;
        Device? device = _auxiliaryDevice;
        _auxiliaryLogger = null;
        _auxiliaryDevice = null;

        if (busLogger != null)
        {
            try
            {
                await busLogger.Stop();
            }
            catch (Exception exception)
            {
                _logger.AddDebugMessage("Auxiliary bus did not stop cleanly: " + exception.Message);
            }

            busLogger.Dispose();
        }

        try
        {
            device?.Dispose();
        }
        catch (Exception exception)
        {
            _logger.AddDebugMessage("Unable to close the auxiliary device: " + exception.Message);
        }

        if (busLogger != null)
        {
            this.RebuildReadings();
        }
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

            this.EvaluateAutoSave(row);

            // Query time: the ms since the previous row (the WinForms "Query time" readout).
            DateTime now = DateTime.Now;
            if (_lastRowTime != default)
            {
                _queryTimeRow.Value = (now - _lastRowTime).TotalMilliseconds.ToString("0.00");
            }

            _lastRowTime = now;

            // Like WinForms: a running count while a recording is being written.
            if (this.IsRecording && _controller != null)
            {
                this.StatusText = "Recording frame " + _controller.RecordedRowCount.ToString("N0");
            }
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
