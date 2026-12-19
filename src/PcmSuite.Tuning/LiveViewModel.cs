using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PcmSuite.Tune.Live;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tune;

/// <summary>One value the PCM can report, as the Live page lists it.</summary>
public sealed partial class LiveRow : ObservableObject
{
    private readonly LiveParameter parameter;
    private readonly Action changed;

    internal LiveRow(LiveParameter parameter, Action changed)
    {
        this.parameter = parameter;
        this.changed = changed;
        this.enabled = parameter.Enabled;
        this.selectedUnit = parameter.SelectedUnit;
    }

    public string Id => this.parameter.Id;

    public string Name => this.parameter.Name;

    public IReadOnlyList<string> UnitOptions => this.parameter.UnitOptions;

    [ObservableProperty] private bool enabled;

    [ObservableProperty] private string selectedUnit;

    [ObservableProperty] private string value = string.Empty;

    [ObservableProperty] private bool visible = true;

    partial void OnEnabledChanged(bool value)
    {
        this.parameter.Enabled = value;
        this.changed();
    }

    partial void OnSelectedUnitChanged(string value)
    {
        this.parameter.SelectedUnit = value;
        this.changed();
    }

    internal void Refresh()
    {
        this.Enabled = this.parameter.Enabled;
        this.SelectedUnit = this.parameter.SelectedUnit;
    }
}

/// <summary>
/// The Live page: connect to a PCM, choose the values to read, watch them, and record them to a log file the Tuner opens.
/// It only reads; nothing here writes to a PCM. The connection itself is <see cref="LiveSession"/>.
/// </summary>
public sealed partial class LiveViewModel : ObservableObject, IDisposable
{
    private readonly LiveSession session;
    private readonly Dictionary<string, LiveRow> rowsById = new();
    private readonly List<LiveRow> allRows = new();

    /// <summary>Runs an action on the screen's thread. The screen sets it; by default it runs at once.</summary>
    public Action<Action> Post { get; set; } = a => a();

    /// <summary>The folder a recording goes in: the open project's logs folder.</summary>
    public Func<string?> LogFolderProvider { get; set; } = () => null;

    /// <summary>Raised when a recording has been saved, with its path.</summary>
    public event Action<string>? RecordingSaved;

    public LiveViewModel() : this(new LiveSession())
    {
    }

    internal LiveViewModel(LiveSession session)
    {
        this.session = session;
        session.Status += m => this.Post(() => this.Status = m);
        session.StateChanged += () => this.Post(this.SyncState);
        session.Reading += this.OnReading;
        this.RefreshInterfaces();
    }

    public static bool IsSupported => LiveSession.IsSupported;

    public ObservableCollection<LiveInterface> Interfaces { get; } = new();

    public ObservableCollection<LiveRow> Rows { get; } = new();

    [ObservableProperty] private LiveInterface? selectedInterface;

    [ObservableProperty] private string status = LiveSession.IsSupported
        ? "Not connected. Plug in the interface, turn the ignition on, choose it and press Connect."
        : "Connecting to a PCM from the Tuner is available on Windows for now. Log files from PcmLogger open in the Tuner on every system.";

    [ObservableProperty] private bool isConnected;

    [ObservableProperty] private bool isReading;

    [ObservableProperty] private bool isRecording;

    [ObservableProperty] private string filter = string.Empty;

    [ObservableProperty] private bool onlyChosen;

    [ObservableProperty] private string connection = string.Empty;

    partial void OnFilterChanged(string value) => this.ApplyFilter();

    partial void OnOnlyChosenChanged(bool value) => this.ApplyFilter();

    public void RefreshInterfaces()
    {
        this.Interfaces.Clear();
        foreach (LiveInterface i in LiveSession.FindInterfaces())
        {
            this.Interfaces.Add(i);
        }

        // Start on one that can be used: a 32-bit driver is listed (so people can see why) but not chosen first.
        this.SelectedInterface = this.Interfaces.FirstOrDefault(i => i.Problem == null) ?? this.Interfaces.FirstOrDefault();
        if (LiveSession.IsSupported && !this.IsConnected)
        {
            this.Status = this.Interfaces.Count == 0
                ? "No interface found. Plug in the adapter (or install its J2534 driver) and press Refresh."
                : "Not connected. Turn the ignition on, choose the interface and press Connect.";
        }
    }

    public async Task ConnectAsync()
    {
        if (this.SelectedInterface == null)
        {
            this.Status = "Choose an interface first.";
            return;
        }

        if (!await this.session.ConnectAsync(this.SelectedInterface))
        {
            return;
        }

        this.allRows.Clear();
        this.rowsById.Clear();
        foreach (LiveParameter p in this.session.Parameters)
        {
            LiveRow row = new(p, this.session.ParametersChanged);
            this.allRows.Add(row);
            this.rowsById[row.Id] = row;
        }

        this.Connection = $"{this.session.DeviceName}, operating system {this.session.OsId}";
        this.ApplyFilter();
        this.SyncState();
    }

    public async Task DisconnectAsync()
    {
        await this.session.DisconnectAsync();
        this.allRows.Clear();
        this.rowsById.Clear();
        this.Rows.Clear();
        this.Connection = string.Empty;
        this.SyncState();
    }

    public void StartReading()
    {
        foreach (LiveRow r in this.allRows)
        {
            r.Value = string.Empty;
        }

        this.session.Start();
        this.SyncState();
    }

    public async Task StopReadingAsync()
    {
        await this.session.StopAsync();
        this.SyncState();
    }

    public async Task StartRecordingAsync()
    {
        string? folder = this.LogFolderProvider();
        if (string.IsNullOrEmpty(folder))
        {
            folder = Path.Combine(ProjectsLocation.Root, "Live logs");
        }

        try
        {
            string? path = await this.session.StartRecordingAsync(folder);
            if (path == null)
            {
                this.Status = "Start reading before recording.";
            }

            this.SyncState();
        }
        catch (Exception ex)
        {
            this.Status = "Could not start recording: " + ex.Message;
        }
    }

    public void StopRecording()
    {
        string? path = this.session.RecordingPath;
        this.session.StopRecording();
        this.SyncState();
        if (path != null && File.Exists(path))
        {
            this.RecordingSaved?.Invoke(path);
        }
    }

    /// <summary>Switch on the values a PcmLogger profile names.</summary>
    public void OpenProfile(string path)
    {
        if (!this.session.UseProfile(path))
        {
            this.Status = "That profile could not be read for this PCM.";
            return;
        }

        foreach (LiveRow r in this.allRows)
        {
            r.Refresh();
        }

        this.ApplyFilter();
    }

    private void SyncState()
    {
        this.IsConnected = this.session.IsConnected;
        this.IsReading = this.session.IsLogging;
        this.IsRecording = this.session.IsRecording;
    }

    private void ApplyFilter()
    {
        string f = this.Filter.Trim();
        foreach (LiveRow r in this.allRows)
        {
            r.Visible = (f.Length == 0 || r.Name.Contains(f, StringComparison.OrdinalIgnoreCase)) && (!this.OnlyChosen || r.Enabled);
        }

        this.Rows.Clear();
        foreach (LiveRow r in this.allRows.Where(r => r.Visible))
        {
            this.Rows.Add(r);
        }
    }

    private void OnReading(IReadOnlyList<LiveReading> readings) => this.Post(() =>
    {
        foreach (LiveReading r in readings)
        {
            if (this.rowsById.TryGetValue(r.Id, out LiveRow? row))
            {
                row.Value = r.Text;
            }
        }
    });

    public void Dispose() => this.session.Dispose();
}
