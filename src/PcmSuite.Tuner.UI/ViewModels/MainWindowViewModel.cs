using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PcmSuite.Tuner.UI.Models;
using PcmSuite.Tuner.UI.Services;

namespace PcmSuite.Tuner.UI.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private CalibrationImage? _image;
    private CalibrationImage? _compareImage;
    private byte[]? _compareBytes;
    private string _compareName = "";
    private readonly PcmSuite.Tune.CopyBackHistory _copyBack = new();
    private bool _bytesChanged;
    private readonly HashSet<string> _backedUp = new(StringComparer.OrdinalIgnoreCase);
    private string? _calibrationPath;

    /// <summary>Whether reading or writing the PCM is available in this program (greys out those commands).</summary>
    public bool CanFlash => PcmSuite.Base.UI.Services.AppIdentity.CanFlash;

    /// <summary>Whether the read and write commands are shown at all (hidden in the standalone Tuner).</summary>
    public bool ShowFlash => PcmSuite.Base.UI.Services.AppIdentity.ShowFlashCommands;

    /// <summary>The tool tip that says where reading and writing the PCM is available.</summary>
    public string FlashHint => PcmSuite.Base.UI.Services.AppIdentity.FlashHint;

    public MainWindowViewModel()
    {
        Title = PcmSuite.Base.UI.Services.AppIdentity.Name;
        ActiveFileName = "No calibration loaded";
        ControllerInfo = "Controller: --";
        VinInfo = "VIN: --";
        OsInfo = "OS: --";
        Scanner.Log = Log;

        Nodes = new ObservableCollection<CalibrationTreeNodeViewModel>(BuildSampleTree().Select(n => new CalibrationTreeNodeViewModel(n)));
        // The navigator shows FilteredNodes, so it must be told whenever the tree is replaced (a newly opened BIN).
        LoadRecent();
        RestoreLastProject();
        Nodes.CollectionChanged += (_, _) => OnPropertyChanged(nameof(FilteredNodes));
        CalibrationTreeNodeViewModel.MarkChanged += OnMarkChanged;
        var liveTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        liveTimer.Tick += (_, _) => UpdateLiveCell();
        liveTimer.Start();
        Nodes.CollectionChanged += (_, _) => OnPropertyChanged(nameof(PinnedNodes));
        CompareDiffs.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasCompareDiffs));
            OnPropertyChanged(nameof(FilteredNodes));
        };
        OpenDocuments = new ObservableCollection<TableDocumentViewModel>();
        WorkspaceTabs = new ObservableCollection<object>();
        OpenDocuments.CollectionChanged += (_, e) =>
        {
            OnPropertyChanged(nameof(HasManyDocuments));
            // The workspace tab strip shows the tables and any panel tabs; keep the tables in step.
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
            {
                foreach (var d in WorkspaceTabs.OfType<TableDocumentViewModel>().ToList()) WorkspaceTabs.Remove(d);
                return;
            }
            if (e.OldItems != null) foreach (var o in e.OldItems) WorkspaceTabs.Remove(o);
            if (e.NewItems != null) foreach (var n in e.NewItems) WorkspaceTabs.Add(n);
        };
        ChangeHistory = new ObservableCollection<ChangeHistoryEntry>();
        LogMessages = new ObservableCollection<string>
        {
            "[00:00:00] Ready.",
            "[00:00:00] Load a calibration file (.bin/.hpt/.tun) to begin.",
            "[00:00:00] Tip: Use the Calibration Navigator to browse tables, scalars, and flags."
        };

        // Open a sample table so the UI shows the intended layout.
        var firstTable = Nodes.SelectMany(n => n.Flatten()).FirstOrDefault(n => n.Kind == CalibrationItemKind.Table);
        if (firstTable != null)
        {
            OpenTable(firstTable);
            SelectedNode = firstTable;
        }
    }

    public string Title { get; }
    public ScannerViewModel Scanner { get; } = new();

    [ObservableProperty]
    private string _activeFileName;

    [ObservableProperty]
    private string _controllerInfo;

    [ObservableProperty]
    private string _vinInfo;

    [ObservableProperty]
    private string _osInfo;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private CalibrationTreeNodeViewModel? _selectedNode;

    [ObservableProperty]
    private TableDocumentViewModel? _selectedDocument;

    /// <summary>Every tab of the workspace: the open tables, then any of the log, history and compare panels that were opened.</summary>
    public ObservableCollection<object> WorkspaceTabs { get; }

    [ObservableProperty]
    private object? _selectedTab;

    partial void OnSelectedTabChanged(object? value)
    {
        if (value is TableDocumentViewModel d && !ReferenceEquals(SelectedDocument, d)) SelectedDocument = d;
        if (value != null) IsLiveView = false;
    }

    /// <summary>Shows a panel as a workspace tab: brings it forward if it is open, opens it otherwise.</summary>
    private void ShowPanel(PanelKind kind)
    {
        IsLiveView = false;
        var tab = WorkspaceTabs.OfType<PanelTab>().FirstOrDefault(t => t.Kind == kind);
        if (tab is null)
        {
            tab = new PanelTab(kind);
            WorkspaceTabs.Add(tab);
        }
        SelectedTab = tab;
    }

    [RelayCommand]
    private void CloseTab(object? tab)
    {
        if (tab is TableDocumentViewModel doc) CloseDocument(doc);
        else if (tab is PanelTab) WorkspaceTabs.Remove(tab);
    }

    public ObservableCollection<CalibrationTreeNodeViewModel> Nodes { get; }
    public ObservableCollection<TableDocumentViewModel> OpenDocuments { get; }

    /// <summary>True when two or more tables are open: only then is "Close All" worth showing.</summary>
    public bool HasManyDocuments => OpenDocuments.Count > 1;
    public ObservableCollection<ChangeHistoryEntry> ChangeHistory { get; }
    public ObservableCollection<string> LogMessages { get; }

    public IEnumerable<CalibrationTreeNodeViewModel> FilteredNodes
    {
        get
        {
            var changedOnly = ChangedTablesOnly && CompareDiffs.Count > 0;
            var tagged = TagFilter != "All tags";
            if (string.IsNullOrWhiteSpace(SearchText) && !changedOnly && !tagged)
                return Nodes;

            var term = SearchText?.Trim() ?? "";
            var differing = changedOnly ? CompareDiffs.Select(d => d.Def).ToHashSet() : null;
            return Nodes
                .SelectMany(n => n.Flatten())
                .Where(n => differing is null
                    ? true
                    : n.Kind == CalibrationItemKind.Table && n.Item.Xdf?.Def is { } def && differing.Contains(def))
                .Where(n => !tagged || (n.CanMark && n.Tag == TagFilter))
                .Where(n => term.Length == 0
                         || n.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                         || (n.Description?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false))
                .Select(n => new CalibrationTreeNodeViewModel(n.Item));
        }
    }

    /// <summary>Which tag to show: "All tags" or one of Done, Needs Work, WOT, Review, Skip.</summary>
    [ObservableProperty]
    private string _tagFilter = "All tags";

    public IReadOnlyList<string> TagFilterChoices => Services.TableMeta.FilterChoices;

    partial void OnTagFilterChanged(string value) => OnPropertyChanged(nameof(FilteredNodes));

    /// <summary>The tables the user pinned, for the Favorites tab.</summary>
    public IEnumerable<CalibrationTreeNodeViewModel> PinnedNodes =>
        Nodes.SelectMany(n => n.Flatten()).Where(n => n.CanMark && n.IsFavorite)
            .OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase);

    [ObservableProperty]
    private CalibrationTreeNodeViewModel? _selectedPinnedNode;

    partial void OnSelectedPinnedNodeChanged(CalibrationTreeNodeViewModel? value)
    {
        if (value is null) return;
        SelectedNode = value;
        SelectedPinnedNode = null;
    }

    private void OnMarkChanged(CalibrationTreeNodeViewModel changed)
    {
        foreach (var n in Nodes.SelectMany(x => x.Flatten()))
            if (!ReferenceEquals(n, changed) && n.CanMark && string.Equals(n.Name, changed.Name, StringComparison.OrdinalIgnoreCase))
                n.CopyMarks(changed);
        OnPropertyChanged(nameof(PinnedNodes));
        if (TagFilter != "All tags") OnPropertyChanged(nameof(FilteredNodes));
        Log(changed.Tag.Length > 0
            ? $"Tagged {changed.Name}: {changed.Tag}"
            : $"{(changed.IsFavorite ? "Pinned" : "Unpinned or untagged")}: {changed.Name}");
    }

    // ---- the live cell: while the logger is running (or a log is playing), outline the cell the engine is in ----

    /// <summary>The LIVE button: outline the engine's cell while the logger runs or a log plays.</summary>
    [ObservableProperty]
    private bool _liveCellEnabled = true;

    /// <summary>What the live cell is doing, or why there is none (shown beside the LIVE button).</summary>
    [ObservableProperty]
    private string _liveStatus = "";

    private void UpdateLiveCell()
    {
        var logger = Scanner.Logger;
        var running = (logger.IsLogging || logger.IsPlayback) && LiveCellEnabled;
        var doc = SelectedDocument;
        foreach (var other in OpenDocuments)
            if (!ReferenceEquals(other, doc) || !running) other.SetLiveCell(-1, -1);
        if (!LiveCellEnabled) { LiveStatus = "Live cell off."; return; }
        if (!running) { LiveStatus = "Logger idle"; return; }
        if (doc is null || !ReferenceEquals(SelectedTab, doc) || !doc.LiveSupported) { LiveStatus = ""; return; }

        var readings = new List<LiveReading>();
        if (logger.IsLogging)
            foreach (var r in logger.Readings)
                if (double.TryParse(r.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out var v))
                    readings.Add(new LiveReading(r.ParameterId, r.Name, r.Units, v));
        foreach (var g in logger.Gauges)
            if (double.TryParse(g.ValueText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out var v))
                readings.Add(new LiveReading(g.ParameterId ?? "", g.Title ?? "", g.Units ?? "", v));

        var cell = Services.LiveCell.Find(doc, readings, out var status);
        LiveStatus = status;
        doc.SetLiveCell(cell?.Row ?? -1, cell?.Column ?? -1);
    }

    /// <summary>True when a compare BIN is loaded and at least one table differs.</summary>
    public bool HasCompareDiffs => CompareDiffs.Count > 0;

    /// <summary>While comparing: list only the tables that differ from the compare BIN.</summary>
    [ObservableProperty]
    private bool _changedTablesOnly;

    partial void OnChangedTablesOnlyChanged(bool value) => OnPropertyChanged(nameof(FilteredNodes));

    partial void OnSearchTextChanged(string value) => OnPropertyChanged(nameof(FilteredNodes));

    [ObservableProperty]
    private bool _showNavigator = true;

    /// <summary>Brings a tab of the bottom dock forward (0 Output Log, 1 Change History, 2 Compare).</summary>
    [RelayCommand]
    private async Task ShowCalibrationDetailsAsync()
    {
        if (_image is null)
        {
            Notify("Open a calibration first to see its details.");
            return;
        }
        var checks = PcmSuite.Tune.ChecksumService.Validate(_image.Bytes);
        var items = _image.Definition.Items;
        var text = new StringBuilder();
        text.AppendLine($"File:        {_image.BinPath}");
        text.AppendLine($"Size:        {_image.Length:N0} bytes");
        text.AppendLine($"OS ID:       {DetectOs(_image)}");
        text.AppendLine($"Controller:  {ControllerInfo.Replace("Controller: ", "")}");
        text.AppendLine($"VIN:         {VinInfo.Replace("VIN: ", "")}");
        text.AppendLine();
        text.AppendLine($"Definition:  {_image.XdfPath}");
        text.AppendLine($"Items:       {items.Count:N0} ({items.Count(i => i.Kind == CalibrationItemKind.Table):N0} tables, " +
                        $"{items.Count(i => i.Kind == CalibrationItemKind.Scalar):N0} scalars, " +
                        $"{items.Count(i => i.Kind == CalibrationItemKind.Flag):N0} flags)");
        text.AppendLine();
        text.AppendLine($"Checksums:   {(checks.Valid ? "valid" : "not valid")} - {checks.Summary}");
        if (!string.IsNullOrWhiteSpace(checks.Details)) { text.AppendLine(); text.AppendLine(checks.Details); }
        var dirty = OpenDocuments.Count(d => d.IsDirty);
        text.AppendLine();
        text.AppendLine(dirty > 0 || _bytesChanged ? "Unsaved changes: yes (Save recalculates the checksums)." : "Unsaved changes: none.");
        if (ShowInfoDialog != null) await ShowInfoDialog("Calibration Details", text.ToString());
    }

    /// <summary>The checks made when a BIN is saved, against the BIN as it was opened. Changes nothing.</summary>
    private static Task<PcmSuite.Tune.SaveReviewResult> RunSaveReviewAsync(CalibrationImage image)
    {
        var edited = (byte[])image.Bytes.Clone();
        var opened = image.OriginalBytes;
        var tables = image.Definition.Tables.ToList();
        return Task.Run(() =>
        {
            var seek = DefinitionResolver.Seek(edited);
            var definition = seek is null ? null : PcmSuite.Tune.DefinitionCheck.Run(tables, seek);
            var corrected = (byte[])edited.Clone();
            var checksums = PcmSuite.Tune.ChecksumService.CorrectAndValidate(corrected);
            var gm = PcmSuite.Tuning.Core.Models.GmCvn.Check(corrected, PcmSuite.Tuning.Core.Models.GmCvnReference.Default);
            return PcmSuite.Tune.SaveReview.Run(opened, edited, tables, checksums, gm, definition);
        });
    }

    /// <summary>Shows what was found and asks. Result: "save", "saveas" (declined to overwrite) or null (cancelled). Arguments: review, open file name, whether to offer overwrite.</summary>
    public Func<PcmSuite.Tune.SaveReviewResult, string, bool, Task<string?>>? ShowSaveReviewDialog { get; set; }

    // ---- Change log: what was done to the BIN, one line each, in a file that stays with it ----

    /// <summary>The change log: the project's own log in a project, otherwise a .changes file beside the BIN.</summary>
    public string? ChangeLogPath =>
        CurrentProject is { } p ? p.ChangeLogFile
        : _calibrationPath is null ? null
        : System.IO.Path.ChangeExtension(_calibrationPath, ".changes");

    private void AppendChangeLog(string text)
    {
        var log = ChangeLogPath;
        if (log is null) return;
        try
        {
            var bin = CurrentProject != null && _calibrationPath != null ? System.IO.Path.GetFileName(_calibrationPath) + " | " : "";
            File.AppendAllText(log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} | {bin}{text}{Environment.NewLine}");
        }
        catch { /* a read-only folder must not stop editing; the log is a convenience */ }
    }

    /// <summary>A BIN saved under a new name keeps its history (a project keeps one log for all its BINs).</summary>
    private void CopyChangeLog(string fromBin, string toBin)
    {
        if (CurrentProject != null) return;
        try
        {
            var from = System.IO.Path.ChangeExtension(fromBin, ".changes");
            var to = System.IO.Path.ChangeExtension(toBin, ".changes");
            if (File.Exists(from) && !string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) File.Copy(from, to, true);
        }
        catch { }
    }

    [RelayCommand]
    private async Task ShowChangeLogAsync()
    {
        var log = ChangeLogPath;
        if (log is null || !File.Exists(log))
        {
            if (ShowInfoDialog != null) await ShowInfoDialog("Change Log", "Nothing has been logged for this BIN yet. Edits, segment copies and saves are written here as they happen.");
            return;
        }
        string text;
        try { text = await File.ReadAllTextAsync(log); } catch (Exception ex) { text = "The change log could not be read: " + ex.Message; }
        if (ShowInfoDialog != null) await ShowInfoDialog("Change Log - " + log, text);
    }

    /// <summary>Writes every value the definition reads from the open BIN (edits included) to a text file.</summary>
    [RelayCommand]
    private async Task ExportDataAsync()
    {
        if (_image is null) { Notify("Open a calibration first."); return; }
        var path = SaveTextFilePicker is null ? null
            : await SaveTextFilePicker("Export Data to Text File", System.IO.Path.GetFileNameWithoutExtension(ActiveFileName) + "_data.txt");
        if (string.IsNullOrWhiteSpace(path)) { Log("Data export cancelled."); return; }
        try
        {
            FlushEditsIntoImage();
            var tables = _image.Definition.Tables.ToList();
            var text = PcmSuite.Tune.DataExport.Build(tables, _image.Bytes, _image.ResolveReference,
                ActiveFileName, System.IO.Path.GetFileName(_image.XdfPath));
            await System.IO.File.WriteAllTextAsync(path, text);
            Log($"Exported {tables.Count:N0} entries to {path}.");
        }
        catch (Exception ex) { Log("Failed to export data: " + ex.Message); }
    }

    /// <summary>Writes the notes kept for the open BIN to a text file.</summary>
    [RelayCommand]
    private async Task ExportNotesAsync()
    {
        if (_image is null) { Notify("Open a calibration first."); return; }
        var notes = Services.TableNotes.For(_image.BinPath);
        if (notes.Count == 0)
        {
            Log("There are no notes for this BIN yet.");
            if (ShowInfoDialog != null) await ShowInfoDialog("Export Notes", "There are no notes for this BIN yet. Notes are written in the Note box of a table.");
            return;
        }
        var path = SaveTextFilePicker is null ? null
            : await SaveTextFilePicker("Export Notes", System.IO.Path.GetFileNameWithoutExtension(ActiveFileName) + "_notes.txt");
        if (string.IsNullOrWhiteSpace(path)) { Log("Notes export cancelled."); return; }
        try
        {
            var text = new StringBuilder();
            text.AppendLine("Tuning notes for " + ActiveFileName);
            text.AppendLine("Exported " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
            text.AppendLine(new string('=', 60));
            text.AppendLine();
            foreach (var note in notes)
            {
                text.AppendLine(note.Key);
                text.AppendLine(new string('-', Math.Min(60, note.Key.Length)));
                text.AppendLine(note.Value);
                text.AppendLine();
            }
            await System.IO.File.WriteAllTextAsync(path, text.ToString());
            Log($"Exported {notes.Count} note(s) to {path}.");
        }
        catch (Exception ex) { Log("Failed to export notes: " + ex.Message); }
    }

    /// <summary>Compares the BIN as it is now with the BIN as it was opened and says what a save would write. Changes nothing.</summary>
    [RelayCommand]
    private async Task ReviewBeforeSavingAsync()
    {
        if (_image is null) { Notify("Open a calibration first."); return; }
        FlushEditsIntoImage();
        PcmSuite.Tune.SaveReviewResult review;
        try { review = await RunSaveReviewAsync(_image); }
        catch (Exception ex)
        {
            Log("The review could not be made: " + ex.Message);
            if (ShowInfoDialog != null) await ShowInfoDialog("Review Before Saving", "The review could not be made: " + ex.Message);
            return;
        }
        var text = new StringBuilder();
        text.AppendLine(review.Headline);
        text.AppendLine();
        text.AppendLine($"Changed bytes: {review.ChangedBytes:N0}");
        if (review.ChangedTables.Count > 0)
            text.AppendLine("Tables with changes: " + string.Join(", ", review.ChangedTables));
        if (review.Findings.Count > 0) { text.AppendLine(); text.AppendLine(review.Describe()); }
        text.AppendLine();
        text.AppendLine("Nothing was saved or changed.");
        Log("Review: " + review.Headline);
        if (ShowInfoDialog != null) await ShowInfoDialog("Review Before Saving", text.ToString());
    }

    /// <summary>Checks the checksums (and the GM calibration check) of the BIN as it is now, edits included, without changing the file.</summary>
    [RelayCommand]
    private async Task CheckChecksumsAsync()
    {
        if (_image is null) { Notify("Open a calibration first."); return; }
        FlushEditsIntoImage();
        var copy = (byte[])_image.Bytes.Clone();
        var (report, gm) = await Task.Run(() => (PcmSuite.Tune.ChecksumService.Validate(copy),
            PcmSuite.Tuning.Core.Models.GmCvn.Check(copy, PcmSuite.Tuning.Core.Models.GmCvnReference.Default)));
        var dirty = _bytesChanged || OpenDocuments.Any(d => d.IsDirty);
        var text = new StringBuilder();
        text.AppendLine($"File: {ActiveFileName}");
        text.AppendLine();
        text.AppendLine($"Checksums: {(report.Valid ? "valid" : "not valid")} - {report.Summary}");
        if (!string.IsNullOrWhiteSpace(report.Details)) { text.AppendLine(); text.AppendLine(report.Details); }
        if (gm != null) { text.AppendLine(); text.AppendLine(gm.Describe()); }
        text.AppendLine();
        text.AppendLine(report.Valid ? "Nothing was changed."
            : dirty ? "Your edits are not saved yet; Save recalculates the checksums where it can."
            : "Save recalculates the checksums where it can.");
        Log($"Checksums: {(report.Valid ? "valid" : "not valid")} - {report.Summary}" + (gm == null ? "" : $" GM check: {gm.Summary}."));
        if (ShowInfoDialog != null) await ShowInfoDialog("Check Checksums", text.ToString());
    }

    /// <summary>The text stored at each XDF item named VIN, read as ASCII from the open BIN (the definition says where).</summary>
    private List<(string Name, string Address, string Text)> ReadVinItems(CalibrationImage image)
    {
        var found = new List<(string, string, string)>();
        foreach (var item in image.Definition.Items.Where(i => i.Name.StartsWith("VIN", StringComparison.OrdinalIgnoreCase)))
        {
            var d = item.Def;
            var sb = new StringBuilder();
            for (int r = 0; r < d.Rows; r++)
                for (int c = 0; c < d.Columns; c++)
                {
                    var v = (int)d.GetRawValue(image.Bytes, r, c);
                    sb.Append(v is >= 32 and <= 126 ? (char)v : '?');
                }
            found.Add((item.Name, item.AddressText, sb.ToString()));
        }
        return found;
    }

    // ---- Editing the definition (the XDF side of the calibration) ----

    public Func<PcmSuite.Tune.DefinitionDraft, byte[], IReadOnlyList<PcmSuite.Tuning.Core.Models.TableDefinition>, Task<PcmSuite.Tuning.Core.Models.TableDefinition?>>? ShowDefinitionEditor { get; set; }
    public Func<Task<PcmSuite.Tune.BulkEditOptions?>>? ShowBulkEditDialog { get; set; }

    /// <summary>Shows the VE wizard for a table; returns true when the user chose to apply the proposed values.</summary>
    public Func<PcmSuite.Tune.VeWizardViewModel, Task<bool>>? ShowVeWizardDialog { get; set; }

    /// <summary>Suggests corrections for the open table from a log file. Nothing changes until the user applies them.</summary>
    [RelayCommand]
    private async Task VeWizardAsync()
    {
        if (_image is null) { Notify("Open a calibration first."); return; }
        if (SelectedDocument is not { Item: { } xdfItem } doc)
        {
            Log("Open the table to correct first (for example the main VE table).");
            if (ShowInfoDialog != null) await ShowInfoDialog("VE Wizard", "Open the table to correct first (for example the main VE table), then start the wizard.");
            return;
        }
        if (ShowVeWizardDialog is null) return;

        // The wizard works on a copy of the BIN that holds the table as it stands now, edits included.
        var copy = (byte[])_image.Bytes.Clone();
        var editor = new PcmSuite.Tune.ValueEditorViewModel(xdfItem.Def, copy, null);
        var all = new List<(int, int, double)>();
        for (var r = 0; r < doc.Table.RowCount; r++)
        for (var c = 0; c < doc.Table.ColumnCount; c++)
            all.Add((r, c, doc.Table.Values[r, c]));
        editor.ApplyBatch(all, "Current values");

        var wizard = new PcmSuite.Tune.VeWizardViewModel(editor);
        if (!await ShowVeWizardDialog(wizard)) return;
        var changed = doc.ApplyScaled(wizard.Results.Select(x => (x.Row, x.Column, x.NewScaled)), "VE wizard corrections");
        Log($"VE wizard: {changed} cell(s) of {doc.Title} changed. Undo takes it back.");
    }
    // ---- projects ---------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProject))]
    [NotifyPropertyChangedFor(nameof(ProjectChip))]
    private PcmSuite.Tuning.Core.Models.ProjectInfo? _currentProject;

    partial void OnCurrentProjectChanged(PcmSuite.Tuning.Core.Models.ProjectInfo? value)
    {
        Services.TableNotes.UseProject(value);
        WatchReads(value);
    }

    // ---- new reads: a BIN that appears in the project's reads folder is offered for opening ----

    private System.IO.FileSystemWatcher? _readsWatcher;
    private readonly HashSet<string> _knownReads = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Asks a yes/no question: title, message, label of the yes button.</summary>
    public Func<string, string, string, Task<bool>>? ShowConfirmDialog { get; set; }

    private void WatchReads(PcmSuite.Tuning.Core.Models.ProjectInfo? project)
    {
        _readsWatcher?.Dispose();
        _readsWatcher = null;
        _knownReads.Clear();
        if (project is null) return;
        try
        {
            System.IO.Directory.CreateDirectory(project.ReadsFolder);
            foreach (var file in System.IO.Directory.GetFiles(project.ReadsFolder, "*.bin")) _knownReads.Add(file);
            var watcher = new System.IO.FileSystemWatcher(project.ReadsFolder, "*.bin")
            {
                NotifyFilter = System.IO.NotifyFilters.FileName | System.IO.NotifyFilters.Size | System.IO.NotifyFilters.LastWrite,
                EnableRaisingEvents = true
            };
            watcher.Created += (_, e) => _ = ReadSettledAsync(project, e.FullPath);
            watcher.Renamed += (_, e) => _ = ReadSettledAsync(project, e.FullPath);
            _readsWatcher = watcher;
        }
        catch { /* no watching (a network folder, say): reads can still be added with Add BIN to Project */ }
    }

    /// <summary>A read takes a while to write: wait until its size stops changing, then offer it.</summary>
    private async Task ReadSettledAsync(PcmSuite.Tuning.Core.Models.ProjectInfo project, string path)
    {
        if (!_knownReads.Add(path)) return;
        long last = -1;
        var stable = 0;
        for (var i = 0; i < 120 && stable < 2; i++)
        {
            await Task.Delay(1000);
            try
            {
                var length = new System.IO.FileInfo(path).Length;
                stable = length > 0 && length == last ? stable + 1 : 0;
                last = length;
            }
            catch { stable = 0; }
        }
        if (stable < 2) return;
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(async () =>
        {
            if (!ReferenceEquals(project, CurrentProject)) return;
            if (project.BaseBinName is null)
            {
                // The first read of a project is its untouched starting point.
                project.BaseBinName = System.IO.Path.GetRelativePath(project.ProjectFolder, path);
                try { project.Save(); } catch { }
            }
            // A BIN added with Add BIN to Project, or already open, needs no question.
            if (string.Equals(path, _calibrationPath, StringComparison.OrdinalIgnoreCase)) return;
            Log($"New read in the project's reads folder: {System.IO.Path.GetFileName(path)}");
            var warning = HasUnsavedWork ? " Your unsaved edits to the open BIN would be lost." : "";
            if (ShowConfirmDialog != null &&
                await ShowConfirmDialog("New read", $"{System.IO.Path.GetFileName(path)} has arrived in the project's reads folder. Open it?{warning}", "OPEN IT"))
                await OpenPathAsync(path);
        });
    }

    public bool HasProject => CurrentProject != null;
    public string ProjectChip => CurrentProject is null ? "" : "PROJECT: " + CurrentProject.DisplayName;

    /// <summary>Shows the Projects window; the result says which project to open, or that the current one should close.</summary>
    public Func<string?, Task<PcmSuite.Tuner.UI.Views.ProjectChoice?>>? ShowProjectsDialog { get; set; }

    /// <summary>True when the open BIN has edits that are not saved.</summary>
    public bool HasUnsavedChanges => HasUnsavedWork;

    /// <summary>A short description of what is unsaved, for the prompt shown when the window is closed.</summary>
    public string UnsavedSummary
    {
        get
        {
            var n = OpenDocuments.Count(d => d.Item is not null && d.IsDirty);
            if (n > 0) return n == 1 ? "1 edited table" : $"{n} edited tables";
            return _bytesChanged ? "a segment copy" : "";
        }
    }

    public string OpenBinName => string.IsNullOrWhiteSpace(ActiveFileName) ? "The open BIN" : ActiveFileName;

    /// <summary>Runs the normal Save (with its review and overwrite question). True when nothing is left unsaved afterwards.</summary>
    public async Task<bool> SaveBeforeClosingAsync()
    {
        await SaveAsync(saveAs: false);
        return !HasUnsavedWork;
    }

    private bool HasUnsavedWork => _bytesChanged || OpenDocuments.Any(d => d.Item is not null && d.IsDirty);

    [RelayCommand]
    private async Task ShowProjectsAsync()
    {
        if (ShowProjectsDialog is null) return;
        var choice = await ShowProjectsDialog(CurrentProject?.DisplayName);
        if (choice is null) return;
        if (choice.CloseCurrent) { CloseProject(); return; }
        if (choice.Open is { } project) await OpenProjectAsync(project);
    }

    private async Task OpenProjectAsync(PcmSuite.Tuning.Core.Models.ProjectInfo project)
    {
        if (HasUnsavedWork && _image is not null && FindBestBinOf(project) is not null)
        {
            Log("Save or undo your edits before switching project: opening the project's BIN would lose them.");
            if (ShowInfoDialog != null) await ShowInfoDialog("Unsaved edits", "The open BIN has edits that are not saved. Save them (or undo them) first, then open the project.");
            return;
        }
        SetProject(project);
        if (FindBestBinOf(project) is { } bin) await OpenPathAsync(bin);
        else Log($"Project '{project.DisplayName}' has no BIN yet. Use File > Add BIN to Project, or save one into {project.ReadsFolder}.");
    }

    private static string? FindBestBinOf(PcmSuite.Tuning.Core.Models.ProjectInfo project) => project.FindBestBin();

    private void SetProject(PcmSuite.Tuning.Core.Models.ProjectInfo project)
    {
        project.EnsureFolders();
        CurrentProject = project;
        try
        {
            var settings = PcmSuite.Tuning.Core.Models.AppSettings.Load();
            settings.LastProject = project.ProjectFolder;
            settings.Save();
        }
        catch { /* remembering the project is a convenience */ }
        Log($"Project '{project.DisplayName}' is open. Its reads, saved tunes and logs are in {project.ProjectFolder}.");
    }

    private void CloseProject()
    {
        CurrentProject = null;
        try
        {
            var settings = PcmSuite.Tuning.Core.Models.AppSettings.Load();
            settings.LastProject = string.Empty;
            settings.Save();
        }
        catch { }
        Log("Project closed.");
    }

    /// <summary>Opens the last project again (without opening its BIN), if its folder is still there.</summary>
    private void RestoreLastProject()
    {
        try
        {
            var last = PcmSuite.Tuning.Core.Models.AppSettings.Load().LastProject;
            if (last.Length > 0 && PcmSuite.Tuning.Core.Models.ProjectInfo.Load(last) is { } project)
            {
                project.EnsureFolders();
                CurrentProject = project;
            }
        }
        catch { }
    }

    /// <summary>A BIN just opened: remember it in the project it sits in (switching to that project when another one was open).</summary>
    private void NoteProjectFiles(string binPath, string xdfPath)
    {
        try
        {
            var owner = PcmSuite.Tuning.Core.Models.ProjectInfo.FindContaining(binPath);
            if (owner != null && !string.Equals(owner.ProjectFolder, CurrentProject?.ProjectFolder, StringComparison.OrdinalIgnoreCase))
            {
                SetProject(owner);
                CurrentProject = owner;
            }
            if (CurrentProject is not { } project) return;
            // Only a BIN that lives in the project is recorded: opening some other file must not rewrite the project.
            if (!PcmSuite.Tuning.Core.Models.AppPaths.IsInside(binPath, project.ProjectFolder)) return;
            project.LastBinName = System.IO.Path.GetRelativePath(project.ProjectFolder, binPath);
            project.XdfFileName = System.IO.Path.GetFileName(xdfPath);
            project.Save();
        }
        catch { /* not being able to update project.json must not stop the BIN opening */ }
    }

    public string SuggestedSaveName() => PcmSuite.Tuner.UI.Services.ProjectTools.SuggestedSaveName(CurrentProject, _calibrationPath);
    public string? SaveFolder => CurrentProject?.EditsFolder;

    [RelayCommand]
    private async Task OpenProjectFolderAsync()
    {
        if (CurrentProject is null) { Log("No project is open. Use File > Projects to open or make one."); return; }
        if (OpenFolderAsync != null) await OpenFolderAsync(CurrentProject.ProjectFolder);
    }

    [RelayCommand]
    private async Task OpenReferenceBinsFolderAsync()
    {
        var folder = PcmSuite.Tuning.Core.Models.ProjectInfo.StockBinsFolder;
        try { Directory.CreateDirectory(folder); } catch { }
        if (OpenFolderAsync != null) await OpenFolderAsync(folder);
    }

    /// <summary>Adds a BIN to the open project: a file from elsewhere is copied into reads (the original is left alone) and the copy is opened.</summary>
    [RelayCommand]
    private async Task AddBinToProjectAsync()
    {
        if (CurrentProject is not { } project) { Log("No project is open. Use File > Projects to open or make one."); return; }
        if (OpenCalibrationFilePicker is null) return;
        var path = await OpenCalibrationFilePicker();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
        if (HasUnsavedWork && _image is not null)
        {
            Log("Save or undo your edits first: adding a BIN opens it and would lose them.");
            if (ShowInfoDialog != null) await ShowInfoDialog("Unsaved edits", "The open BIN has edits that are not saved. Save them (or undo them) first, then add the BIN to the project.");
            return;
        }

        try
        {
            var dest = path;
            if (!PcmSuite.Tuning.Core.Models.AppPaths.IsInside(path, project.ProjectFolder))
            {
                dest = PcmSuite.Tuning.Core.Models.ProjectInfo.CopyIn(path, project.ReadsFolder);
                Log($"Copied {System.IO.Path.GetFileName(path)} into the project's reads folder.");
            }
            if (project.BaseBinName is null)
            {
                project.BaseBinName = System.IO.Path.GetRelativePath(project.ProjectFolder, dest);
                project.Save();
            }
            await OpenPathAsync(dest);
        }
        catch (Exception ex) { Log($"Could not add the BIN to the project: {ex.Message}"); }
    }

    // ---- segments ---------------------------------------------------------

    private readonly PcmSuite.Tune.SwapHistory _swapHistory = new();

    [ObservableProperty]
    private bool _canUndoSegmentCopy;

    /// <summary>Shows the segment copy window; true when the user confirmed copying the ticked segments.</summary>
    public Func<PcmSuite.Tune.SegmentSwapViewModel, Task<bool>>? ShowSegmentSwapDialog { get; set; }
    public Func<PcmSuite.Tune.SegmentExportViewModel, Task>? ShowSegmentExportDialog { get; set; }

    /// <summary>Shows the window that builds a BIN from a segment library (the window saves its own result, as a new file).</summary>
    public Func<PcmSuite.Tune.BinWizardViewModel, Action<string>, Task>? ShowBinWizardDialog { get; set; }

    /// <summary>Writes the tables edited so far into the image, so a byte-level change does not lose or overrule them.</summary>
    private void FlushEditsIntoImage()
    {
        if (_image is null) return;
        foreach (var doc in OpenDocuments.Where(d => d.Item is not null && d.IsDirty))
        {
            _image.WriteTable(doc.Item!, doc.Table.Values);
            _image.WriteAxisValues(doc.Item!, rowAxis: true, doc.YAxisLabels);
            _image.WriteAxisValues(doc.Item!, rowAxis: false, doc.XAxisLabels);
        }
    }

    [RelayCommand]
    private async Task CopySegmentsAsync()
    {
        if (_image is null) { Notify("Open a calibration first."); return; }
        if (ShowSegmentSwapDialog is null) return;
        FlushEditsIntoImage();
        var model = new PcmSuite.Tune.SegmentSwapViewModel(ActiveFileName, _image.Bytes);
        if (!await ShowSegmentSwapDialog(model)) return;
        var picked = model.Selected;
        if (picked.Count == 0 || model.Donor is null) return;

        _swapHistory.Apply(_image.Bytes, model.Donor, picked);
        _bytesChanged = true;
        CanUndoSegmentCopy = _swapHistory.Count > 0;
        ReloadOpenTables(_image.Definition.Items);
        AppendChangeLog($"Segment copy from {model.DonorName}: {string.Join(", ", picked.Select(s => s.Name))}");
        Log($"Copied segment(s) {string.Join(", ", picked.Select(s => s.Name))} from {model.DonorName} (not saved yet; Save recalculates the checksums, Undo Segment Copy reverses it).");
    }

    [RelayCommand]
    private async Task BuildFromLibraryAsync()
    {
        if (ShowBinWizardDialog is null) return;
        var settings = PcmSuite.Tuning.Core.Models.AppSettings.Load();

        // The online library is offered only when the person has switched the online catalogue on and given its address. Nothing is contacted
        // here: that happens when they press the button in the window, and only a public file's address is sent.
        System.Net.Http.HttpClient? http = null;
        Func<System.Threading.CancellationToken, Task<PcmSuite.Tuning.Core.Catalogue.OnlineLibraryLoad>>? openOnline = null;
        if (settings.UseCatalogue && Uri.TryCreate(settings.CatalogueUrl, UriKind.Absolute, out var indexUri) && PcmSuite.Tuning.Core.Catalogue.CatalogueClient.IsAllowed(indexUri))
        {
            http = PcmSuite.Tuning.Core.Catalogue.CatalogueClient.CreateHttpClient();
            var cacheRoot = System.IO.Path.Combine(PcmSuite.Tuning.Core.Models.AppPaths.DataFolder, "catalogue");
            var client = new PcmSuite.Tuning.Core.Catalogue.CatalogueClient(http, cacheRoot);
            openOnline = ct => PcmSuite.Tuning.Core.Catalogue.OnlineSegmentLibrary.OpenAsync(client, indexUri, System.IO.Path.Combine(cacheRoot, "segment-library"), ct);
        }

        var model = new PcmSuite.Tune.BinWizardViewModel(openOnline);
        if (!string.IsNullOrEmpty(settings.SegmentLibraryFolder) && System.IO.Directory.Exists(settings.SegmentLibraryFolder)) model.LoadLibrary(settings.SegmentLibraryFolder);
        try
        {
            await ShowBinWizardDialog(model, folder =>
            {
                var latest = PcmSuite.Tuning.Core.Models.AppSettings.Load();
                latest.SegmentLibraryFolder = folder;
                latest.Save();
            });
        }
        finally
        {
            http?.Dispose();
        }

        if (model.Status.StartsWith("Saved ", StringComparison.Ordinal)) Log(model.Status);
    }

    [RelayCommand]
    private void UndoSegmentCopy()
    {
        if (_image is null) return;
        FlushEditsIntoImage();
        if (_swapHistory.Undo(_image.Bytes) is not { } names) { Log("There is no segment copy to undo."); return; }
        _bytesChanged = true;
        CanUndoSegmentCopy = _swapHistory.Count > 0;
        ReloadOpenTables(_image.Definition.Items);
        AppendChangeLog($"Segment copy undone: {names}");
        Log($"Segment copy undone: {names} (not saved yet).");
    }

    [RelayCommand]
    private async Task SaveSegmentsAsync()
    {
        if (_image is null) { Notify("Open a calibration first."); return; }
        if (ShowSegmentExportDialog is null) return;
        FlushEditsIntoImage();
        await ShowSegmentExportDialog(new PcmSuite.Tune.SegmentExportViewModel(ActiveFileName, (byte[])_image.Bytes.Clone()));
    }

    public Func<PcmSuite.Tune.DefinitionCheckResult, Task<bool>>? ShowDefinitionCheckDialog { get; set; }
    public Func<byte[], string?, int, Task<FoundSelection?>>? ShowFindTablesDialog { get; set; }
    public Func<byte[], string, uint?, string?, Task>? ShowHexDialog { get; set; }
    public Func<string, Task>? OpenFolderAsync { get; set; }
    public Func<Task<string?>>? OpenCsvFilePicker { get; set; }
    public Func<string, Task<string?>>? SaveCsvFilePicker { get; set; }
    public Func<string, Task<string?>>? OpenXdfTitledPicker { get; set; }
    public Func<string, Task<string?>>? SaveXdfFilePicker { get; set; }

    [ObservableProperty]
    private bool _canUndoDefinition;

    // The definitions as they were before the last change (this session's objects; the XDF file is never touched by an edit).
    private List<PcmSuite.Tuning.Core.Models.TableDefinition>? _beforeDefinitionEdit;

    /// <summary>Puts an edited set of definitions in place and rebuilds the navigator. Open tables are closed, because they point at the old definitions.</summary>
    private void CommitDefinitions(CalibrationImage image, List<PcmSuite.Tuning.Core.Models.TableDefinition> before,
        List<PcmSuite.Tuning.Core.Models.TableDefinition> after, string logMessage)
    {
        _beforeDefinitionEdit = before;
        CanUndoDefinition = true;
        ApplyDefinitions(image, after);
        Log(logMessage);
    }

    private void ApplyDefinitions(CalibrationImage image, IReadOnlyList<PcmSuite.Tuning.Core.Models.TableDefinition> tables)
    {
        image.ReplaceTables(tables);
        Nodes.Clear();
        foreach (var node in BuildDefinitionTree(image.Definition, image.Patches))
            Nodes.Add(new CalibrationTreeNodeViewModel(node));
        OpenDocuments.Clear();
        SelectedNode = null;
        var vinText = ReadVinItems(image).Select(v => v.Text).FirstOrDefault(t => t.Length == 17 && !t.Contains('?'));
        VinInfo = vinText != null ? $"VIN: {vinText}" : "VIN: not stored in BIN";
    }

    [RelayCommand]
    private async Task EditDefinitionAsync()
    {
        if (_image is null || SelectedDocument?.Item is not { } item)
        {
            Log("Open a table from the calibration navigator first, then its definition can be edited.");
            return;
        }
        if (ShowDefinitionEditor is null) return;
        var original = item.Def;
        var draft = PcmSuite.Tune.DefinitionDraft.From(original);
        var before = _image.Definition.Tables.ToList();
        var edited = await ShowDefinitionEditor(draft, _image.Bytes, before);
        if (edited is null) return;

        var after = before.Select(t => ReferenceEquals(t, original) ? edited : t.Clone()).ToList();
        // A table that was renamed keeps the equations that point at it working.
        if (!string.Equals(original.Name, edited.Name, StringComparison.Ordinal))
        {
            var pattern = @"(?<![A-Za-z0-9_])(ref|table)(\s*:\s*)'" + System.Text.RegularExpressions.Regex.Escape(original.Name) + "'";
            foreach (var t in after)
                t.ScalingEquation = System.Text.RegularExpressions.Regex.Replace(t.ScalingEquation, pattern,
                    m => m.Groups[1].Value + m.Groups[2].Value + "'" + edited.Name + "'", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }
        CommitDefinitions(_image, before, after,
            $"Changed the definition of {edited.Name} in this session. Use Save Edits into XDF File or Save as My Definition to keep it; the XDF you opened is not changed.");

        var node = Nodes.SelectMany(n => n.Flatten()).FirstOrDefault(n => ReferenceEquals(n.Item.Xdf?.Def, edited));
        if (node != null) { SelectedNode = node; OpenTable(node); }
    }

    [RelayCommand]
    private async Task BulkEditDefinitionAsync()
    {
        if (_image is null) { Notify("Open a calibration first."); return; }
        if (ShowBulkEditDialog is null) return;
        var options = await ShowBulkEditDialog();
        if (options is null || options.IsEmpty) return;

        var before = _image.Definition.Tables.ToList();
        var after = before.Select(t => t.Clone()).ToList();
        try
        {
            PcmSuite.Tune.DefinitionBulkEdit.Apply(after, options, _image.Length);
        }
        catch (InvalidOperationException ex)
        {
            Log(ex.Message);
            if (ShowInfoDialog != null) await ShowInfoDialog("Bulk Edit Definition", ex.Message);
            return;
        }
        var parts = new List<string>();
        if (options.ChangeSign) parts.Add(options.Signed ? "all signed" : "all unsigned");
        if (options.ChangeByteOrder) parts.Add(options.LowByteFirst ? "low byte first" : "high byte first");
        if (options.ChangeAddress && options.AddressOffset != 0) parts.Add($"addresses moved by {options.AddressOffset:+#;-#}");
        var summary = $"Changed {after.Count:N0} definitions in this session ({string.Join(", ", parts)}). Open tables were closed.";
        CommitDefinitions(_image, before, after, summary);
        if (ShowInfoDialog != null)
            await ShowInfoDialog("Bulk Edit Definition", summary + "\n\nThe BIN and the XDF file are not changed. Use Undo Definition Change to take it back, " +
                                 "Save Edits into XDF File to write it into a copy of the XDF, or Save as My Definition to keep it.");
    }

    /// <summary>Adds tables whose names the definition does not have yet, as one step Undo Definition Change takes back. Returns how many were added.</summary>
    private int AddTablesToDefinition(CalibrationImage image, IEnumerable<PcmSuite.Tuning.Core.Models.TableDefinition> tables, string label)
    {
        var before = image.Definition.Tables.ToList();
        var after = before.Select(t => t.Clone()).ToList();
        var names = new HashSet<string>(before.Select(t => t.Name.Trim()), StringComparer.OrdinalIgnoreCase);
        var added = 0;
        foreach (var t in tables)
        {
            if (!names.Add(t.Name.Trim())) continue;
            after.Add(t);
            added++;
        }
        if (added == 0) return 0;
        CommitDefinitions(image, before, after, $"{label}: added {added:N0} table(s) to this session's definition. Open tables were closed. Use Save as My Definition to keep them, or Undo Definition Change.");
        return added;
    }

    [RelayCommand]
    private async Task CreateDefinitionFromBinAsync()
    {
        if (_image is null) { Notify("Open a calibration first."); return; }
        var image = _image;
        var bytes = image.Bytes;
        Log("Looking for the tables in the code of this BIN...");
        PcmSuite.Tuning.Core.Seeker.SeekResult? seek;
        try { seek = await Task.Run(() => DefinitionResolver.Seek(bytes)); }
        catch (Exception ex)
        {
            Log("The tables could not be looked for: " + ex.Message);
            if (ShowInfoDialog != null) await ShowInfoDialog("Create Definition from This BIN", "The tables could not be looked for: " + ex.Message);
            return;
        }
        string msg;
        if (seek is null)
            msg = "No signature library applies to a BIN of this size, so its tables cannot be found from its code. Use Find Tables from a Similar BIN instead.";
        else if (seek.Coverage < 0.2)
            msg = $"This BIN does not look like a {seek.Library.Platform} BIN: only {seek.Hits.Count} of {seek.Library.Signatures.Count} known tables were found, so none were added. Use Find Tables from a Similar BIN instead.";
        else
        {
            if (!ReferenceEquals(image, _image)) return;
            var added = AddTablesToDefinition(image, seek.Hits.Select(h => h.Table), "Found from the code of this BIN (" + seek.Library.Platform + ")");
            var missing = seek.Library.Signatures.Count - seek.Hits.Count;
            msg = added == 0
                ? "Nothing was added: the definition already has every table the code placed."
                : $"Added {added:N0} tables found from the code of this BIN. The code placed {seek.Hits.Count:N0} of the {seek.Library.Signatures.Count:N0} known {seek.Library.Platform} tables" +
                  (missing > 0 ? $"; {missing:N0} could not be placed in this OS" : "") +
                  ".\n\nThey were not checked by anyone: open a few and see that the numbers look right. Use Save as My Definition to keep them.";
        }
        Log(msg.Replace("\n\n", " "));
        if (ShowInfoDialog != null) await ShowInfoDialog("Create Definition from This BIN", msg);
    }

    [RelayCommand]
    private async Task FindTablesFromSimilarBinAsync()
    {
        if (_image is null) { Notify("Open a calibration first."); return; }
        if (ShowFindTablesDialog is null) return;
        var image = _image;
        var selection = await ShowFindTablesDialog(image.Bytes, image.BinPath, image.Definition.Items.Count);
        if (selection is null || !ReferenceEquals(image, _image)) return;
        var added = AddTablesToDefinition(image, selection.Tables, "Found by comparing with " + selection.XdfName);
        var msg = added == 0
            ? "Nothing was added: the definition already has a table of each of those names."
            : $"Added {added:N0} tables placed by comparing with {selection.ReferenceName}. They were not checked by anyone: open a few and see that the numbers look right. Use Save as My Definition to keep them.";
        if (added == 0) Log(msg);
        if (ShowInfoDialog != null) await ShowInfoDialog("Find Tables from a Similar BIN", msg);
    }

    [RelayCommand]
    private async Task NewTableDefinitionAsync()
    {
        if (_image is null) { Notify("Open a calibration first, then a new table can be described for it."); return; }
        if (ShowDefinitionEditor is null) return;
        var image = _image;
        var draft = PcmSuite.Tune.DefinitionDraft.Blank(SelectedDocument?.Item?.Category ?? "Other");
        var built = await ShowDefinitionEditor(draft, image.Bytes, image.Definition.Tables.ToList());
        if (built is null || !ReferenceEquals(image, _image)) return;
        if (AddTablesToDefinition(image, new[] { built }, "New table " + built.Name) == 0) return;
        var node = Nodes.SelectMany(n => n.Flatten()).FirstOrDefault(n => string.Equals(n.Item.Xdf?.Name, built.Name, StringComparison.OrdinalIgnoreCase));
        if (node != null) { SelectedNode = node; OpenTable(node); }
    }

    [RelayCommand]
    private async Task ExportDefinitionsAsync()
    {
        if (_image is null) { Notify("Open a calibration first."); return; }
        if (SaveCsvFilePicker is null) return;
        var path = await SaveCsvFilePicker(System.IO.Path.GetFileNameWithoutExtension(_image.XdfPath) + ".csv");
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            var tables = _image.Definition.Tables.ToList();
            await System.IO.File.WriteAllTextAsync(path, PcmSuite.Tune.DelimitedDefinitionExport.Build(tables));
            Log($"Exported {tables.Count:N0} definitions to {System.IO.Path.GetFileName(path)}.");
            if (ShowInfoDialog != null) await ShowInfoDialog("Export Definitions to CSV", $"Exported {tables.Count:N0} definitions to:\n{path}");
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Log("Could not export the definitions: " + ex.Message);
            if (ShowInfoDialog != null) await ShowInfoDialog("Export Definitions to CSV", "Could not export the definitions: " + ex.Message);
        }
    }

    [RelayCommand]
    private async Task ImportDefinitionsAsync()
    {
        if (_image is null) { Notify("Open a calibration first, then definitions can be imported for it."); return; }
        if (OpenCsvFilePicker is null) return;
        var image = _image;
        var path = await OpenCsvFilePicker();
        if (string.IsNullOrWhiteSpace(path)) return;
        string text;
        try { text = await System.IO.File.ReadAllTextAsync(path); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Log("Could not read the file: " + ex.Message);
            if (ShowInfoDialog != null) await ShowInfoDialog("Import Definitions from CSV", "Could not read the file: " + ex.Message);
            return;
        }
        var first = text.Split('\n').FirstOrDefault() ?? "";
        var delimiter = new[] { ',', ';', '\t' }.OrderByDescending(d => first.Count(c => c == d)).First();
        List<PcmSuite.Tuning.Core.Models.TableDefinition> imported;
        List<string> problems;
        try { imported = PcmSuite.Tune.DelimitedDefinitionImport.Parse(text, delimiter, null, true, image.Length, out problems); }
        catch (FormatException ex)
        {
            var help = ex.Message + "\n\nThe first line of the file must name the columns. Accepted names include: " +
                       string.Join(", ", PcmSuite.Tune.DelimitedDefinitionImport.Fields.Keys) +
                       ".\nA file made by Export Definitions to CSV always works.";
            Log("Could not import " + System.IO.Path.GetFileName(path) + ": " + ex.Message);
            if (ShowInfoDialog != null) await ShowInfoDialog("Import Definitions from CSV", help);
            return;
        }
        var existing = new HashSet<string>(image.Definition.Tables.Select(t => t.Name.Trim()), StringComparer.OrdinalIgnoreCase);
        var already = imported.Count(t => existing.Contains(t.Name.Trim()));
        var added = AddTablesToDefinition(image, imported, "Imported from " + System.IO.Path.GetFileName(path));
        var msg = added == 0
            ? $"Nothing was added from {System.IO.Path.GetFileName(path)}." + (problems.Count > 0 ? " " + problems[0] : "")
            : $"Added {added:N0} definition(s) from {System.IO.Path.GetFileName(path)} to this session. Open tables were closed. Use Save as My Definition to keep them, or Undo Definition Change.";
        if (already > 0) msg += $"\n\n{already:N0} name(s) are already in the definition and were left as they are.";
        if (problems.Count > 0) msg += $"\n\n{problems.Count:N0} problem(s) in the file. First: {problems[0]}";
        if (ShowInfoDialog != null) await ShowInfoDialog("Import Definitions from CSV", msg);
    }

    [RelayCommand]
    private async Task CompareXdfFilesAsync()
    {
        if (OpenXdfTitledPicker is null) return;
        var a = await OpenXdfTitledPicker("Pick the first XDF");
        if (string.IsNullOrWhiteSpace(a)) return;
        var b = await OpenXdfTitledPicker("Pick the second XDF to compare it with");
        if (string.IsNullOrWhiteSpace(b)) return;
        var bin = _image?.Bytes;
        try
        {
            var result = await Task.Run(() => PcmSuite.Tuning.Core.Parsers.XdfComparer.Compare(a, b, bin));
            if (ShowInfoDialog != null) await ShowInfoDialog("Compare Two XDF Files", result.ToText(60));
        }
        catch (Exception ex)
        {
            Log("The XDFs could not be compared: " + ex.Message);
            if (ShowInfoDialog != null) await ShowInfoDialog("Compare Two XDF Files", "The XDFs could not be compared: " + ex.Message +
                "\n\n(A protected XDF is scrambled by its author, so only TunerPro can open it.)");
        }
    }

    [RelayCommand]
    private async Task ShowHexViewAsync()
    {
        if (_image is null) { Notify("Open a calibration first."); return; }
        var item = SelectedDocument?.Item;
        if (ShowHexDialog != null)
            await ShowHexDialog(_image.Bytes, System.IO.Path.GetFileName(_image.BinPath), item is null ? null : (uint)item.Address, item?.Name);
    }

    [RelayCommand]
    private async Task ShowXdfFolderAsync()
    {
        try
        {
            var folder = PcmSuite.Tuning.Core.Models.XdfLocation.Folder;
            System.IO.Directory.CreateDirectory(folder);
            if (OpenFolderAsync != null) await OpenFolderAsync(folder);
        }
        catch (Exception ex)
        {
            Log("Could not open the XDF folder: " + ex.Message);
        }
    }

    [RelayCommand]
    private async Task CheckDefinitionAsync()
    {
        if (_image is null) { Notify("Open a calibration first, then its definition can be checked against it."); return; }
        var image = _image;
        Log("Checking the definition against the code of this BIN...");
        PcmSuite.Tune.DefinitionCheckResult? result;
        try
        {
            var tables = image.Definition.Tables.ToList();
            var bytes = image.Bytes;
            result = await Task.Run(() =>
            {
                var seek = DefinitionResolver.Seek(bytes);
                return seek is null ? null : PcmSuite.Tune.DefinitionCheck.Run(tables, seek);
            });
        }
        catch (Exception ex)
        {
            Log("The definition could not be checked: " + ex.Message);
            if (ShowInfoDialog != null) await ShowInfoDialog("Check Definition Against BIN", "The definition could not be checked: " + ex.Message);
            return;
        }
        if (result is null)
        {
            var msg = "No signature library applies to a BIN of this size, so its tables cannot be checked against its code.";
            Log(msg);
            if (ShowInfoDialog != null) await ShowInfoDialog("Check Definition Against BIN", msg);
            return;
        }
        Log(PcmSuite.Tune.DefinitionCheck.Summary(result));
        if (ShowDefinitionCheckDialog is null || !await ShowDefinitionCheckDialog(result) || result.Moved.Count == 0) return;
        if (!ReferenceEquals(image, _image)) return; // another calibration was opened while the window was up

        var before = image.Definition.Tables.ToList();
        var after = PcmSuite.Tune.DefinitionCheck.Correct(before, result.Moved);
        CommitDefinitions(image, before, after,
            $"Moved {result.Moved.Count:N0} tables to the addresses the code of this BIN holds (this session only). Open tables were closed. Use Save as My Definition to keep it, or Undo Definition Change.");
    }

    [RelayCommand]
    private void UndoDefinitionChange()
    {
        if (_image is null || _beforeDefinitionEdit is not { } before) return;
        _beforeDefinitionEdit = null;
        CanUndoDefinition = false;
        ApplyDefinitions(_image, before);
        Log("The last change to the definition is undone: the definitions are as they were. Open tables were closed.");
    }

    private int PendingXdfEdits(CalibrationImage image) =>
        image.Definition.Tables.Count(t =>
            image.LoadedTables.FirstOrDefault(o => o.SourceIndex >= 0 && o.SourceIndex == t.SourceIndex && o.SourceKind == t.SourceKind) is { } o
            && PcmSuite.Tuning.Core.Parsers.XdfPatcher.Differs(o, t));

    [RelayCommand]
    private async Task SaveDefinitionIntoXdfAsync()
    {
        if (_image is null) { Notify("Open a calibration first."); return; }
        if (string.IsNullOrWhiteSpace(_image.XdfPath) || !System.IO.File.Exists(_image.XdfPath))
        {
            Log("These definitions did not come from an XDF file, so there is nothing to patch. Use Save as My Definition.");
            return;
        }
        var pending = PendingXdfEdits(_image);
        if (pending == 0)
        {
            var msg = "No change that can be written to the XDF (names, addresses, sign, byte order, units, decimals, equations) has been made, so there is nothing to write into it.";
            Log(msg);
            if (ShowInfoDialog != null) await ShowInfoDialog("Save Edits into XDF File", msg);
            return;
        }
        if (SaveXdfFilePicker is null) return;
        var source = _image.XdfPath;
        var outPath = await SaveXdfFilePicker(System.IO.Path.GetFileNameWithoutExtension(source) + " (edited).xdf");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        try
        {
            var original = _image.LoadedTables;
            var edited = _image.Definition.Tables;
            var result = await Task.Run(() => PcmSuite.Tuning.Core.Parsers.XdfPatcher.Apply(source, original, edited, outPath));
            var text = new StringBuilder();
            text.AppendLine($"Wrote {result.Changed:N0} edited {(result.Changed == 1 ? "definition" : "definitions")} to:");
            text.AppendLine(outPath);
            if (result.BackupPath != null) { text.AppendLine(); text.AppendLine($"The file it replaced is kept as {System.IO.Path.GetFileName(result.BackupPath)}."); }
            if (result.Unsupported.Count > 0)
            {
                text.AppendLine();
                text.AppendLine($"{result.Unsupported.Count:N0} other change(s) are not in the file:");
                foreach (var u in result.Unsupported.Take(10)) text.AppendLine("  " + u);
            }
            Log($"Saved {result.Changed:N0} edited definitions into {System.IO.Path.GetFileName(outPath)}.");
            if (ShowInfoDialog != null) await ShowInfoDialog("Save Edits into XDF File", text.ToString());
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.IO.IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            Log("The XDF could not be saved: " + ex.Message);
            if (ShowInfoDialog != null) await ShowInfoDialog("Save Edits into XDF File", "The XDF could not be saved: " + ex.Message);
        }
    }

    [RelayCommand]
    private async Task SaveMyDefinitionAsync()
    {
        if (_image is null) { Notify("Open a calibration first."); return; }
        try
        {
            var tables = _image.Definition.Tables.ToList();
            var bytes = _image.Bytes;
            var source = System.IO.Path.GetFileName(_image.XdfPath);
            var path = await Task.Run(() => PcmSuite.Tuning.Core.Models.DefinitionStore.Save(tables, bytes, source, PcmSuite.Tuning.Core.Models.ProjectInfo.XdfLibraryFolder));
            var msg = $"Saved {tables.Count:N0} definitions as {System.IO.Path.GetFileName(path)} in your XDF folder. It is offered automatically for any BIN with the same OS ID.";
            Log(msg);
            if (ShowInfoDialog != null) await ShowInfoDialog("Save as My Definition", msg + "\n\n" + path);
        }
        catch (Exception ex)
        {
            Log("The definition could not be saved: " + ex.Message);
            if (ShowInfoDialog != null) await ShowInfoDialog("Save as My Definition", "The definition could not be saved: " + ex.Message);
        }
    }

    [RelayCommand]
    private async Task ShowTablePropertiesAsync()
    {
        var item = SelectedDocument?.Item;
        if (item is null)
        {
            Log("Open a table from the calibration navigator to see its properties.");
            return;
        }
        var d = item.Def;
        var text = new StringBuilder();
        text.AppendLine($"Name:        {item.Name}");
        text.AppendLine($"Category:    {item.Category}");
        text.AppendLine($"Kind:        {item.Kind}");
        text.AppendLine($"Address:     {item.AddressText}");
        text.AppendLine($"Size:        {item.Rows} rows x {item.Columns} columns, {d.SizeInBytes * Math.Max(1, d.Rows) * Math.Max(1, d.Columns):N0} bytes");
        text.AppendLine($"Data type:   {d.ElementBits}-bit {(d.IsSigned ? "signed" : "unsigned")}, {(d.IsBigEndian ? "big" : "little")}-endian");
        if (d.Mask != 0) text.AppendLine($"Bit mask:    0x{d.Mask:X}");
        text.AppendLine($"Units:       {item.Units}");
        text.AppendLine($"Equation:    {d.ScalingEquation}   (X is the stored value)");
        text.AppendLine($"Decimals:    {d.DecimalPlaces}");
        if (item.RowSource != null || item.ColumnSource != null)
        {
            text.AppendLine();
            if (item.ColumnSource != null) text.AppendLine($"Column axis: {item.ColumnAxisUnits} ({item.ColumnSource})");
            if (item.RowSource != null) text.AppendLine($"Row axis:    {item.RowAxisUnits} ({item.RowSource})");
        }
        if (!string.IsNullOrWhiteSpace(item.Description))
        {
            text.AppendLine();
            text.AppendLine(item.Description);
        }
        if (ShowInfoDialog != null) await ShowInfoDialog("Table Properties", text.ToString());
    }

    [RelayCommand]
    private async Task ShowUnitsAsync()
    {
        if (_image is null)
        {
            Log("Open a calibration to see which units its XDF uses.");
            return;
        }
        var counts = _image.Definition.Items
            .Where(i => !string.IsNullOrWhiteSpace(i.Units))
            .GroupBy(i => i.Units!.Trim())
            .OrderByDescending(g => g.Count())
            .ToList();
        var text = new StringBuilder();
        text.AppendLine("Units come from the XDF, not from a setting here.");
        text.AppendLine("Each table is shown in the units its definition scales it to,");
        text.AppendLine("so a temperature table is Celsius or Fahrenheit because the XDF says so.");
        text.AppendLine();
        text.AppendLine($"Definition: {System.IO.Path.GetFileName(_image.XdfPath)}");
        text.AppendLine($"{counts.Sum(g => g.Count())} of {_image.Definition.Items.Count} items carry a unit.");
        text.AppendLine();
        text.AppendLine("Units used (items):");
        foreach (var g in counts.Take(40)) text.AppendLine($"  {g.Key,-28} {g.Count()}");
        if (counts.Count > 40) text.AppendLine($"  ... and {counts.Count - 40} more");
        if (ShowInfoDialog != null) await ShowInfoDialog("Units", text.ToString());
    }

    [RelayCommand]
    private void ShowDockTab(string index)
    {
        IsLiveView = false;
        ShowPanel((PanelKind)int.Parse(index, CultureInfo.InvariantCulture));
    }

    /// <summary>True while a Live page replaces the tables in the workspace.</summary>
    [ObservableProperty]
    private bool _isLiveView;

    partial void OnSelectedDocumentChanged(TableDocumentViewModel? value)
    {
        if (value != null) IsLiveView = false;
        if (value != null && SelectedTab is null or TableDocumentViewModel) SelectedTab = value;
    }

    partial void OnSelectedNodeChanged(CalibrationTreeNodeViewModel? value)
    {
        if (value is null) return;
        IsLiveView = false;
        // Single values (scalars and flags) open as a one-cell table, the same as in PcmTuner.
        if (value.Kind == CalibrationItemKind.Table
            || (value.Kind is CalibrationItemKind.Scalar or CalibrationItemKind.Flag && value.Item.Xdf is not null))
        {
            OpenTable(value);
        }
        else if (value.Kind == CalibrationItemKind.Patch && value.Item.Patch is { } patch)
        {
            _ = ShowPatchAsync(patch);
        }
    }

    // Platform services supplied by the view.
    public Func<Task<string?>>? OpenCalibrationFilePicker { get; set; }
    public Func<Task<string?>>? OpenXdfFilePicker { get; set; }
    public Func<Task<string?>>? OpenCompareBinFilePicker { get; set; }
    public Func<Task<string?>>? OpenCompareXdfFilePicker { get; set; }
    public Func<Task<string?>>? ExportHistoryFilePicker { get; set; }
    public Func<Task<string?>>? SaveCalibrationFilePicker { get; set; }
    public Func<Task<string?>>? SaveReportFilePicker { get; set; }
    /// <summary>Asks where to save a text file: dialog title, suggested file name.</summary>
    public Func<string, string, Task<string?>>? SaveTextFilePicker { get; set; }
    public Func<Task<string?>>? GetClipboardTextAsync { get; set; }
    public Func<string, Task>? SetClipboardTextAsync { get; set; }
    public Func<string, string, string, Task<string?>>? PromptText { get; set; }
    public Action? FocusSearch { get; set; }
    public Action? ExitApplication { get; set; }
    public Func<Task>? ShowAboutDialog { get; set; }
    public Func<string, string, Task>? ShowInfoDialog { get; set; }

    [RelayCommand]
    private async Task OpenFileAsync()
    {
        if (OpenCalibrationFilePicker is null)
        {
            LoadSample();
            return;
        }

        var binPath = await OpenCalibrationFilePicker();
        if (string.IsNullOrWhiteSpace(binPath))
        {
            Log("Open cancelled.");
            return;
        }

        await OpenPathAsync(binPath);
    }

    [RelayCommand]
    private async Task OpenRecentAsync(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (!File.Exists(path))
        {
            Log($"{path} is no longer there; removed from Recent Files.");
            RemoveRecent(path);
            return;
        }
        await OpenPathAsync(path);
    }

    /// <summary>Opens a BIN named by the host (the command line, a file association); says so in the log when it is not there.</summary>
    public async Task OpenFromHostAsync(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (!File.Exists(path))
        {
            Log($"{path} is not there.");
            return;
        }

        await OpenPathAsync(path);
    }

    /// <summary>Finds the definition for the BIN (asking only when nothing fits) and loads both.</summary>
    private async Task OpenPathAsync(string binPath)
    {

        // Find the definition on its own first; only ask when nothing fits.
        string? xdfPath = null;
        try
        {
            var found = await DefinitionResolver.FindAsync(binPath, await File.ReadAllBytesAsync(binPath));
            Log(found.Message);
            xdfPath = found.XdfPath;
        }
        catch (Exception ex)
        {
            Log($"Could not look for a definition: {ex.Message}");
        }

        if (string.IsNullOrWhiteSpace(xdfPath) && OpenXdfFilePicker is not null)
        {
            Log("No definition found automatically: choose the XDF for this BIN.");
            xdfPath = await OpenXdfFilePicker();
        }
        if (string.IsNullOrWhiteSpace(xdfPath))
        {
            Log("Open cancelled: choose a matching XDF definition for the BIN.");
            return;
        }

        LoadImage(binPath, xdfPath);
    }

    private void LoadImage(string binPath, string xdfPath)
    {
        try
        {
            var image = CalibrationImage.Load(binPath, xdfPath);
            _image = image;
            AddRecent(binPath);
            _compareImage = null;
            _compareBytes = null;
            _copyBack.Clear();
            _swapHistory.Clear();
            _patchViewModels = new();
            CanUndoSegmentCopy = false;
            StockBinPath = null;
            _bytesChanged = false;
            CompareDiffs.Clear();
            CompareDiffSummary = DefaultCompareText;
            CompareDiffDetail = "";
            CanUndoCopy = false;
            _beforeDefinitionEdit = null;
            CanUndoDefinition = false;
            _calibrationPath = binPath;
            NoteProjectFiles(binPath, xdfPath);
            _ = FindStockBinAsync(binPath, image.Bytes);

            var os = DetectOs(image);
            ActiveFileName = System.IO.Path.GetFileName(binPath);
            OsInfo = $"OS: {os}";
            ControllerInfo = $"Controller: {os} {PcmSuite.Tune.ChecksumService.FamilyName(image.Bytes) ?? "PCM"} (GM PCM)";
            var vinText = ReadVinItems(image).Select(v => v.Text).FirstOrDefault(t => t.Length == 17 && !t.Contains('?'));
            VinInfo = vinText != null ? $"VIN: {vinText}" : "VIN: not stored in BIN";

            Nodes.Clear();
            foreach (var node in BuildDefinitionTree(image.Definition, image.Patches))
                Nodes.Add(new CalibrationTreeNodeViewModel(node));
            OpenDocuments.Clear();
            ChangeHistory.Clear();
            SearchText = string.Empty;

            var firstTable = Nodes.SelectMany(n => n.Flatten())
                .FirstOrDefault(n => n.Kind == CalibrationItemKind.Table);
            SelectedNode = firstTable;
            if (firstTable != null) OpenTable(firstTable);

            var tableCount = image.Definition.Items.Count(i => i.Kind == CalibrationItemKind.Table);
            Log($"Loaded {System.IO.Path.GetFileName(binPath)} with {System.IO.Path.GetFileName(xdfPath)}.");
            Log($"{image.Definition.Items.Count} parameters: {tableCount} tables, " +
                $"{image.Definition.Items.Count(i => i.Kind == CalibrationItemKind.Scalar)} scalars, " +
                $"{image.Definition.Items.Count(i => i.Kind == CalibrationItemKind.Flag)} flags.");
            Log("Edits write straight into the BIN image. Recalculate segment checksums before flashing.");
        }
        catch (Exception ex)
        {
            Log($"Failed to load calibration: {ex.Message}");
        }
    }

    /// <summary>Save writes the edits into the BIN that is open.</summary>
    [RelayCommand]
    private Task SaveFileAsync() => SaveAsync(saveAs: false);

    /// <summary>Save As writes a copy under a new name and keeps working on that copy.</summary>
    [RelayCommand]
    private Task SaveFileAsAsync() => SaveAsync(saveAs: true);

    private async Task SaveAsync(bool saveAs)
    {
        if (_image is null || _calibrationPath is null)
        {
            Log("No calibration loaded. Open a BIN + XDF first.");
            return;
        }

        var dirty = OpenDocuments.Where(d => d.Item is not null && d.IsDirty).ToList();
        if (dirty.Count == 0 && !_bytesChanged && !saveAs)
        {
            Log("No edited tables to save.");
            return;
        }

        await Task.Run(() =>
        {
            foreach (var doc in dirty)
            {
                _image.WriteTable(doc.Item!, doc.Table.Values);
                _image.WriteAxisValues(doc.Item!, rowAxis: true, doc.YAxisLabels);
                _image.WriteAxisValues(doc.Item!, rowAxis: false, doc.XAxisLabels);
            }
        });

        // A read taken from the PCM is the stock file: it is never overwritten, so Save turns into Save As.
        if (!saveAs && CurrentProject is { } owner && PcmSuite.Tuning.Core.Models.AppPaths.IsInside(_calibrationPath, owner.ReadsFolder))
        {
            saveAs = true;
            Log($"{System.IO.Path.GetFileName(_calibrationPath)} is a read in the project's reads folder (the stock file), so it is not overwritten. Saving a new file instead.");
        }

        // What was changed, checked against the BIN as it was opened, before any file is chosen or written.
        PcmSuite.Tune.SaveReviewResult? review = null;
        try { review = await RunSaveReviewAsync(_image); }
        catch (Exception ex)
        {
            Log("The check before saving failed (" + ex.Message + "); the file will be saved without it.");
            review = new PcmSuite.Tune.SaveReviewResult();
            review.Add(PcmSuite.Tune.ReviewLevel.Stop, "The check before saving failed (" + ex.Message + "), so nothing is known about this file.");
        }
        Log("Check before saving: " + review.Headline);
        if (ShowSaveReviewDialog != null)
        {
            var choice = await ShowSaveReviewDialog(review, System.IO.Path.GetFileName(_calibrationPath), !saveAs);
            if (choice is null)
            {
                Log("Save cancelled: nothing was written.");
                return;
            }
            if (choice == "saveas") saveAs = true;
        }

        var target = _calibrationPath;
        if (saveAs && SaveCalibrationFilePicker != null)
        {
            var chosen = await SaveCalibrationFilePicker();
            if (string.IsNullOrWhiteSpace(chosen))
            {
                Log("Save cancelled: nothing was written.");
                return;
            }
            target = chosen;
        }

        // Save overwrites the open BIN: keep the untouched file once per session, in a Backups folder beside it.
        if (!saveAs && File.Exists(target) && _backedUp.Add(System.IO.Path.GetFullPath(target)))
        {
            try
            {
                var folder = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(target))!, "Backups");
                Directory.CreateDirectory(folder);
                var name = $"{System.IO.Path.GetFileNameWithoutExtension(target)} (before save {DateTime.Now:yyyy-MM-dd HH-mm}){System.IO.Path.GetExtension(target)}";
                var backup = System.IO.Path.Combine(folder, name);
                File.Copy(target, backup, overwrite: false);
                Log($"Backed up the original to {backup}");
            }
            catch (Exception ex)
            {
                _backedUp.Remove(System.IO.Path.GetFullPath(target));
                Log($"Save cancelled: could not back up the original first ({ex.Message}). Nothing was written.");
                return;
            }
        }

        // PcmTuner's checksum engine: fix the segment checksums so the saved BIN is ready to flash.
        var checksums = PcmSuite.Tune.ChecksumService.CorrectAndValidate(_image.Bytes);
        _image.Save(target);
        _image.MarkSavedBaseline();
        if (_calibrationPath != null && !string.Equals(_calibrationPath, target, StringComparison.OrdinalIgnoreCase)) Services.TableNotes.Copy(_calibrationPath, target);
        var previousPath = _calibrationPath;
        _calibrationPath = target;
        if (previousPath != null && !string.Equals(previousPath, target, StringComparison.OrdinalIgnoreCase)) CopyChangeLog(previousPath, target);
        AppendChangeLog("Saved as " + System.IO.Path.GetFileName(target) + $" ({dirty.Count} edited table(s)); checksums: {checksums.Summary}");
        if (review.Level != PcmSuite.Tune.ReviewLevel.Info) AppendChangeLog($"Save review ({review.Level}): {review.Headline}");
        foreach (var doc in dirty) doc.MarkSaved();
        _bytesChanged = false;

        ActiveFileName = System.IO.Path.GetFileName(target);
        Log($"Saved {dirty.Count} edited table(s) to {target}.");
        Log($"Checksums: {checksums.Summary}");
    }

    private void LoadSample()
    {
        ActiveFileName = "example_12212156_stock.bin";
        OsInfo = "OS: 12212156";
        ControllerInfo = "Controller: P01 (GM PCM)";
        VinInfo = "VIN: 1G1XXXXXXXXXXXXXX";
        Log("Loaded calibration: example_12212156_stock.bin (sample metadata).");
    }

    private static string DetectOs(CalibrationImage image) =>
        PcmSuite.Tuning.Core.Parsers.OsIdDetector.PrimaryId(image.Bytes) is { Length: > 0 } fromBin
            ? fromBin
            : Regex.Match(image.Definition.Title + " " + System.IO.Path.GetFileName(image.BinPath), @"\b\d{8}\b").Value is { Length: 8 } os
            ? os
            : "unknown";

    private static List<CalibrationItem> BuildDefinitionTree(XdfDefinition definition,
        IReadOnlyList<PcmSuite.Tuning.Core.Models.PatchDefinition> patches)
    {
        var roots = new List<CalibrationItem>();
        foreach (var group in definition.Items
                     .GroupBy(i => i.Category ?? "General")
                     .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var category = new CalibrationItem
            {
                Id = "cat." + group.Key,
                Name = group.Key,
                Kind = CalibrationItemKind.Category
            };
            foreach (var item in group.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase))
            {
                category.Children.Add(new CalibrationItem
                {
                    Id = "xdf." + item.Id,
                    Name = item.Name,
                    Kind = item.Kind,
                    Description = item.Description,
                    Units = item.Units,
                    Address = item.AddressText,
                    Xdf = item
                });
            }
            roots.Add(category);
        }

        // The XDF's binary patches sit in their own categories (or "Patches"), beside the tables.
        foreach (var patch in patches)
        {
            var name = string.IsNullOrWhiteSpace(patch.Category) ? "Patches" : patch.Category;
            var category = roots.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
            if (category is null)
            {
                category = new CalibrationItem { Id = "cat." + name, Name = name, Kind = CalibrationItemKind.Category };
                roots.Add(category);
            }
            category.Children.Add(new CalibrationItem
            {
                Id = "patch." + patch.Name,
                Name = patch.Name,
                Kind = CalibrationItemKind.Patch,
                Description = string.IsNullOrWhiteSpace(patch.Description) ? null : patch.Description,
                Units = "patch",
                Patch = patch
            });
        }
        roots.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        return roots;
    }

    // ---- XDF patches: apply one to the open BIN, or take it back ----

    public Func<PcmSuite.Tune.PatchViewModel, Task>? ShowPatchDialog { get; set; }
    private Dictionary<PcmSuite.Tuning.Core.Models.PatchDefinition, PcmSuite.Tune.PatchViewModel> _patchViewModels = new();

    private async Task ShowPatchAsync(PcmSuite.Tuning.Core.Models.PatchDefinition patch)
    {
        if (_image is null || ShowPatchDialog is null) return;
        if (!_patchViewModels.TryGetValue(patch, out var vm))
        {
            var image = _image;
            vm = new PcmSuite.Tune.PatchViewModel(patch, image.Bytes, () => image.OriginalBytes, () =>
            {
                _bytesChanged = true;
                AppendChangeLog("Patch changed: " + patch.Name);
                Log("Patch changed: " + patch.Name + " (not saved yet).");
                ReloadOpenTables(image.Definition.Items);
            });
            _patchViewModels[patch] = vm;
        }
        else
        {
            vm.Refresh();
        }
        await ShowPatchDialog(vm);
        SelectedNode = null;
    }

    [RelayCommand]
    private async Task OpenCompareAsync()
    {
        if (_image is null)
        {
            Notify("Open a calibration first, then load a compare calibration.");
            return;
        }

        var binPath = OpenCompareBinFilePicker is null ? null : await OpenCompareBinFilePicker();
        if (string.IsNullOrWhiteSpace(binPath))
        {
            Log("Compare load cancelled.");
            return;
        }

        await CompareWithAsync(binPath);
    }

    // ---- the stock offer: a BIN in the Reference BINs folder with the same part numbers as the open one ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOfferStock))]
    [NotifyPropertyChangedFor(nameof(StockBinLabel))]
    private string? _stockBinPath;

    public bool CanOfferStock => StockBinPath != null;
    public string StockBinLabel => "Compare with: " + System.IO.Path.GetFileName(StockBinPath);

    [RelayCommand]
    private async Task CompareWithStockAsync()
    {
        if (StockBinPath is { } path) await CompareWithAsync(path);
    }

    /// <summary>Looks in the Reference BINs folder for a file with the same part numbers as the BIN just opened.</summary>
    private async Task FindStockBinAsync(string binPath, byte[] bytes)
    {
        string? match = null;
        try
        {
            match = await Task.Run(() => PcmSuite.Tuning.Core.Models.StockBins.FindMatch(bytes, binPath, PcmSuite.Tuning.Core.Models.StockBins.Folder));
        }
        catch { /* no suggestion is not an error */ }
        // The user may have opened something else while this ran.
        if (!string.Equals(_calibrationPath, binPath, StringComparison.OrdinalIgnoreCase)) return;
        StockBinPath = match;
        if (match != null)
            Log($"A BIN with the same part numbers is in your Reference BINs folder: {System.IO.Path.GetFileName(match)} (Tools > Compare with).");
    }

    private async Task CompareWithAsync(string binPath)
    {
        if (_image is null) return;
        // Like PcmTuner: the other BIN is read with the open BIN's definition, so no second XDF is asked for.
        var xdfPath = _image.XdfPath;
        try
        {
            var other = System.IO.File.ReadAllBytes(binPath);
            if (other.Length != _image.Length)
            {
                Log($"Cannot compare: {System.IO.Path.GetFileName(binPath)} is {other.Length:N0} bytes, the open BIN is {_image.Length:N0}.");
                CompareDiffSummary = $"Cannot compare: {System.IO.Path.GetFileName(binPath)} is {other.Length:N0} bytes, the open BIN is {_image.Length:N0}.";
                ShowPanel(PanelKind.Compare);
                return;
            }
            _compareBytes = other;
            _compareName = System.IO.Path.GetFileName(binPath);
            var openOs = PcmSuite.Tuning.Core.Parsers.OsIdDetector.PrimaryId(_image.Bytes);
            var otherOs = PcmSuite.Tuning.Core.Parsers.OsIdDetector.PrimaryId(other);
            if (!string.IsNullOrEmpty(openOs) && !string.IsNullOrEmpty(otherOs) && openOs != otherOs)
                Log($"Warning: the compare BIN is OS {otherOs} but the open one is OS {openOs}; table positions may not line up.");
        }
        catch (Exception ex)
        {
            Log($"Failed to read the compare BIN: {ex.Message}");
            return;
        }

        try
        {
            var compareImage = CalibrationImage.Load(binPath, xdfPath);
            _compareImage = compareImage;

            var matched = 0;
            var skipped = 0;
            foreach (var doc in OpenDocuments)
            {
                if (doc.Item is null) continue;
                var compareItem = FindCompareItem(doc.Item, compareImage.Definition);
                if (compareItem is null)
                {
                    skipped++;
                    continue;
                }

                var compareTable = compareImage.ReadTable(compareItem);
                if (compareTable.RowCount != doc.Table.RowCount || compareTable.ColumnCount != doc.Table.ColumnCount)
                {
                    skipped++;
                    continue;
                }

                doc.SetCompare(compareTable);
                matched++;
            }

            RefreshCompareDiffs();
            ShowPanel(PanelKind.Compare);
            Log($"Loaded compare calibration: {System.IO.Path.GetFileName(binPath)}.");
            Log($"Matched {matched} open table(s) by XDF ID; skipped {skipped}.");
            if (matched == 0)
                Log("Tip: open the tables you want to compare, then load the compare calibration again.");
        }
        catch (Exception ex)
        {
            Log($"Failed to load compare calibration: {ex.Message}");
        }
    }

    [RelayCommand]
    private void ClearCompare()
    {
        _compareImage = null;
        _compareBytes = null;
        CompareDiffs.Clear();
        CompareDiffSummary = DefaultCompareText;
        CompareDiffDetail = "";
        foreach (var doc in OpenDocuments) doc.ClearCompare();
        Log("Cleared compare data from all open tables.");
    }

    public ObservableCollection<RecentFileItem> RecentFiles { get; } = new();

    /// <summary>Shrink the grid's columns so the whole table fits across the workspace (down to a floor; wider tables scroll).</summary>
    [ObservableProperty] private bool _fitTableWidth = true;

    private static string RecentListPath => System.IO.Path.Combine(PcmSuite.Tuner.UI.Services.TunerPaths.DataFolder, "recent.txt");

    private void LoadRecent()
    {
        try
        {
            if (!File.Exists(RecentListPath)) return;
            foreach (var line in File.ReadAllLines(RecentListPath).Where(l => !string.IsNullOrWhiteSpace(l)).Take(10))
                RecentFiles.Add(new RecentFileItem(line.Trim()));
        }
        catch { /* a missing or unreadable list just means no recent files */ }
    }

    private void SaveRecent()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(RecentListPath)!);
            File.WriteAllLines(RecentListPath, RecentFiles.Select(r => r.Path));
        }
        catch { /* not being able to remember is not worth interrupting the user */ }
    }

    private void AddRecent(string path)
    {
        var full = System.IO.Path.GetFullPath(path);
        var existing = RecentFiles.FirstOrDefault(r => string.Equals(r.Path, full, StringComparison.OrdinalIgnoreCase));
        if (existing != null) RecentFiles.Remove(existing);
        RecentFiles.Insert(0, new RecentFileItem(full));
        while (RecentFiles.Count > 10) RecentFiles.RemoveAt(RecentFiles.Count - 1);
        SaveRecent();
    }

    private void RemoveRecent(string path)
    {
        var existing = RecentFiles.FirstOrDefault(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));
        if (existing != null) { RecentFiles.Remove(existing); SaveRecent(); }
    }

    private const string DefaultCompareText =
        "Choose a BIN of the same size, such as the stock file or a friend's tune. Tables whose values differ are listed here; " +
        "tick some and copy them into the open BIN. Nothing is saved until you Save.";

    public ObservableCollection<CompareDiffItem> CompareDiffs { get; } = new();

    [ObservableProperty]
    private string _compareDiffSummary = DefaultCompareText;

    [ObservableProperty]
    private string _compareDiffDetail = "";

    [ObservableProperty]
    private bool _canUndoCopy;

    [ObservableProperty]
    private CompareDiffItem? _selectedCompareDiff;

    partial void OnSelectedCompareDiffChanged(CompareDiffItem? value)
    {
        CompareDiffDetail = value is null || _image is null || _compareBytes is null
            ? ""
            : DescribeDiff(value.Def, _image.Bytes, _compareBytes);
    }

    private void RefreshCompareDiffs()
    {
        if (_image is null || _compareBytes is null) return;
        var byDef = _image.Definition.Items.GroupBy(i => i.Def).ToDictionary(g => g.Key, g => g.First());
        var result = PcmSuite.Tune.BinCompare.Compare(byDef.Keys, _image.Bytes, _compareBytes);
        CompareDiffs.Clear();
        foreach (var d in result.Tables)
            CompareDiffs.Add(new CompareDiffItem { Item = byDef[d.Table], CellsChanged = d.CellsChanged, CellsTotal = d.CellsTotal });
        CompareDiffDetail = "";
        CompareDiffSummary = result.DifferingBytes == 0
            ? $"The open BIN is identical to {_compareName}."
            : $"{CompareDiffs.Count} table{(CompareDiffs.Count == 1 ? "" : "s")} differ from {_compareName}. " +
              $"{result.UnmappedBytes:N0} of {result.DifferingBytes:N0} differing bytes are outside every table in the XDF (code, checksums, OS id) and are not listed.";
        CanUndoCopy = _copyBack.Count > 0;
    }

    private string DescribeDiff(PcmSuite.Tuning.Core.Models.TableDefinition table, byte[] open, byte[] other)
    {
        const int max = 400;
        var text = new System.Text.StringBuilder();
        text.AppendLine(table.Name);
        text.AppendLine($"open BIN  ->  {_compareName}");
        var shown = 0;
        var rows = Math.Max(1, table.Rows);
        var columns = Math.Max(1, table.Columns);
        for (var r = 0; r < rows && shown < max; r++)
        for (var c = 0; c < columns && shown < max; c++)
        {
            if (table.GetRawValue(open, r, c) == table.GetRawValue(other, r, c)) continue;
            var mine = table.FormatValue(table.GetScaledValue(open, r, c));
            var theirs = table.FormatValue(table.GetScaledValue(other, r, c));
            if (mine == theirs) theirs += $"  (stored {table.GetRawValue(open, r, c)} -> {table.GetRawValue(other, r, c)})";
            var where = rows > 1 && columns > 1 ? $"row {r + 1}, col {c + 1}" : $"cell {r * columns + c + 1}";
            text.AppendLine($"{where,-16} {mine,10}  ->  {theirs,-10} {table.ZUnits}");
            shown++;
        }
        if (shown == max) text.AppendLine($"(the first {max} changed cells)");
        return text.ToString();
    }

    [RelayCommand]
    private void SelectAllDiffs()
    {
        foreach (var d in CompareDiffs) d.IsChecked = true;
    }

    [RelayCommand]
    private void CopyDiffsIntoOpenBin()
    {
        if (_image is null || _compareBytes is null) return;
        var picked = CompareDiffs.Where(d => d.IsChecked).ToList();
        if (picked.Count == 0 && SelectedCompareDiff != null) picked.Add(SelectedCompareDiff);
        if (picked.Count == 0)
        {
            Log("Tick the tables to copy from the compare BIN first.");
            return;
        }

        _copyBack.Apply(_image.Bytes, _compareBytes, picked.Select(p => p.Def).ToList());
        _bytesChanged = true;
        ReloadOpenTables(picked.Select(p => p.Item));
        var names = picked.Count <= 3 ? string.Join(", ", picked.Select(p => p.Item.Name)) : $"{picked.Count} tables";
        AppendChangeLog($"Copied from {_compareName}: {string.Join(", ", picked.Select(p => p.Item.Name))}");
        Log($"Copied from {_compareName}: {names} (not saved yet; Undo Copy reverses it).");
        RefreshCompareDiffs();
    }

    [RelayCommand]
    private void UndoCopy()
    {
        if (_image is null || _copyBack.Undo(_image.Bytes) is not { } description) return;
        _bytesChanged = true;
        ReloadOpenTables(_image.Definition.Items);
        AppendChangeLog("Copy undone: " + description);
        Log($"Copy undone: {description} (not saved yet).");
        RefreshCompareDiffs();
    }

    /// <summary>Open tables whose bytes changed under them show the fresh values.</summary>
    private void ReloadOpenTables(IEnumerable<XdfItem> changed)
    {
        if (_image is null) return;
        var ids = changed.Select(i => i.Id).ToHashSet();
        foreach (var doc in OpenDocuments)
            if (doc.Item != null && ids.Contains(doc.Item.Id))
                doc.ReloadValues(_image.ReadTable(doc.Item));
    }

    private static XdfItem? FindCompareItem(XdfItem source, XdfDefinition definition)
    {
        var byId = definition.Items.FirstOrDefault(i => i.Id == source.Id);
        if (byId != null) return byId;
        return definition.Items.FirstOrDefault(i => i.Kind == source.Kind
            && string.Equals(i.Name, source.Name, StringComparison.OrdinalIgnoreCase));
    }

    [RelayCommand]
    private void CloseDocument(TableDocumentViewModel? doc)
    {
        if (doc is null) return;
        var idx = OpenDocuments.IndexOf(doc);
        var wasShown = ReferenceEquals(SelectedTab, doc);
        OpenDocuments.Remove(doc);
        if (SelectedDocument == doc)
            SelectedDocument = OpenDocuments.Count > 0
                ? OpenDocuments[Math.Clamp(idx - 1, 0, OpenDocuments.Count - 1)]
                : null;
        // Closing the table on show moves to the next table, not to a panel tab that happened to sit beside it.
        if (wasShown && SelectedDocument != null) SelectedTab = SelectedDocument;
    }

    [RelayCommand]
    private void ToggleFavorite()
    {
        if (SelectedNode is null) return;
        if (!SelectedNode.CanMark) { Log("Pick a table, scalar or flag to pin."); return; }
        SelectedNode.TogglePinCommand.Execute(null);
    }

    [RelayCommand]
    private void ShowAbout() => ShowAboutDialog?.Invoke();

    /// <summary>Set by the window: opens the credits page.</summary>
    public Func<Task>? ShowCreditsDialog { get; set; }

    [RelayCommand]
    private void ShowCredits() => ShowCreditsDialog?.Invoke();

    /// <summary>Set by the window: opens the manual.</summary>
    public Func<Task>? ShowHelpDialog { get; set; }

    [RelayCommand]
    private void ShowHelp() => ShowHelpDialog?.Invoke();

    [RelayCommand]
    private void Undo()
    {
        if (SelectedDocument is null) { Log("Open a table first, then undo."); return; }
        SelectedDocument.Undo();
    }

    [RelayCommand]
    private void Redo()
    {
        if (SelectedDocument is null) { Log("Open a table first, then redo."); return; }
        SelectedDocument.Redo();
    }

    [RelayCommand]
    private async Task CopyAsync()
    {
        if (SelectedDocument is null || SetClipboardTextAsync is null) return;
        var text = SelectedDocument.GetSelectionAsTsv();
        await SetClipboardTextAsync(text);
        Log($"Copied {SelectedDocument.SelectedCellCount} cell(s) from {SelectedDocument.Title}.");
    }

    [RelayCommand]
    private async Task CutAsync()
    {
        if (SelectedDocument is null || SetClipboardTextAsync is null) return;
        var text = SelectedDocument.GetSelectionAsTsv();
        await SetClipboardTextAsync(text);
        SelectedDocument.ClearSelection();
        Log($"Cut {SelectedDocument.SelectedCellCount} cell(s) from {SelectedDocument.Title}.");
    }

    [RelayCommand]
    private async Task PasteAsync() => await PasteWithScaleAsync(1.0, "Paste");

    [RelayCommand]
    private async Task PasteScaleAsync()
    {
        var answer = await PromptTextAsync("Paste with Multiply",
            "Multiply pasted values by this percentage:", "100");
        if (!double.TryParse(answer, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var percent) || percent <= 0)
        {
            Log("Paste cancelled - enter a positive percentage.");
            return;
        }
        await PasteWithScaleAsync(percent / 100.0, $"Paste ×{percent:0}%");
    }

    private async Task PasteWithScaleAsync(double scale, string label)
    {
        if (SelectedDocument is null || GetClipboardTextAsync is null) return;
        var text = await GetClipboardTextAsync();
        if (string.IsNullOrWhiteSpace(text))
        {
            Log("Clipboard is empty.");
            return;
        }

        var values = ParseTsv(text);
        if (values is null)
        {
            Log("Clipboard does not contain numeric table data.");
            return;
        }

        SelectedDocument.PasteValues(values, scale);
        Log($"{label}: {values.GetLength(0)}x{values.GetLength(1)} cells into {SelectedDocument.Title}.");
    }

    [RelayCommand]
    private void IncrementSelection() => SelectedDocument?.AdjustSelection(1);

    [RelayCommand]
    private void DecrementSelection() => SelectedDocument?.AdjustSelection(-1);

    [RelayCommand]
    private async Task ScaleSelectionAsync()
    {
        var answer = await PromptTextAsync("Scale Selection",
            "Multiply selected values by this percentage:", "100");
        if (!double.TryParse(answer, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var percent) || percent <= 0)
        {
            Log("Scale cancelled - enter a positive percentage.");
            return;
        }
        SelectedDocument?.ScaleSelection(percent / 100.0);
        Log($"Scaled selection by {percent:0}%.");
    }

    [RelayCommand]
    private async Task AddAmountToSelectionAsync()
    {
        if (SelectedDocument is null) return;
        var answer = await PromptTextAsync("Add an Amount",
            "Add this amount to every selected cell (use a minus sign to subtract):", "1");
        if (!double.TryParse(answer, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var amount) || amount == 0)
        {
            Log("Add cancelled - enter an amount other than zero.");
            return;
        }
        SelectedDocument.AddAmountToSelection(amount);
        Log($"Added {amount:0.####} to the selection.");
    }

    [RelayCommand]
    private void FindParameter() => FocusSearch?.Invoke();

    [RelayCommand]
    private async Task GoToAddressAsync()
    {
        var answer = await PromptTextAsync("Go To Address", "Enter a calibration address:", "0x");
        if (string.IsNullOrWhiteSpace(answer)) return;
        var node = Nodes.SelectMany(n => n.Flatten())
            .FirstOrDefault(n => string.Equals(n.Address, answer.Trim(), StringComparison.OrdinalIgnoreCase));
        if (node is null)
        {
            Notify($"No parameter found at address {answer}.");
            return;
        }
        SelectedNode = node;
        Log($"Jumped to {node.Name} ({node.Address}).");
    }

    [RelayCommand]
    private void CloseCurrentTab()
    {
        if (SelectedTab is not null) CloseTab(SelectedTab);
    }

    [RelayCommand]
    private void CloseAllTabs()
    {
        foreach (var doc in OpenDocuments.ToList()) CloseDocument(doc);
        Log("Closed all tables.");
    }

    [RelayCommand]
    private void Exit() => ExitApplication?.Invoke();

    [RelayCommand]
    private void ReadFromVehicle()
    {
        ShowLivePage?.Invoke(null);
        Log("Reading a PCM's calibration is not built in yet. The Live menu reads values and trouble codes; read the BIN with PCM Hammer, then open it here.");
    }

    [RelayCommand]
    private void WriteCalibrationToVehicle()
    {
        var dirty = OpenDocuments.Count(d => d.IsDirty);
        if (dirty > 0)
            Log($"{dirty} unsaved table(s): save the BIN first.");
        Log("Flashing is not built in yet and nothing was written to a vehicle. Flash the saved BIN with PCM Hammer.");
    }

    /// <summary>Set by the window: shows the named logger page (or just the logger when null) in the workspace.</summary>
    public Action<string?>? ShowLivePage { get; set; }

    [RelayCommand]
    private void ShowLive(string? page) => ShowLivePage?.Invoke(page);

    /// <summary>Set by the window: opens the device connection dialog.</summary>
    public Func<Task>? ShowDeviceConnection { get; set; }

    /// <summary>Configuration > Device Connection: the interface used by the logger (and later the flasher).</summary>
    [RelayCommand]
    private async Task DeviceConnection()
    {
        if (ShowDeviceConnection != null) await ShowDeviceConnection();
    }

    /// <summary>Set by the window: puts the panel sizes back to the defaults.</summary>
    public Action? ResetPanelSizes { get; set; }

    [RelayCommand]
    private void ResetLayout()
    {
        ShowNavigator = true;
        IsLiveView = false;
        ResetPanelSizes?.Invoke();
        Log("Layout reset: navigator shown, tables view, default panel sizes.");
    }

    [RelayCommand]
    private void BackToTables() => IsLiveView = false;

    /// <summary>Choose both files yourself: the BIN, then the XDF to read it with (no searching).</summary>
    [RelayCommand]
    private async Task OpenWithChosenXdfAsync()
    {
        var binPath = OpenCalibrationFilePicker is null ? null : await OpenCalibrationFilePicker();
        if (string.IsNullOrWhiteSpace(binPath)) return;
        var xdfPath = OpenXdfFilePicker is null ? null : await OpenXdfFilePicker();
        if (string.IsNullOrWhiteSpace(xdfPath))
        {
            Log("Open cancelled: no XDF chosen.");
            return;
        }

        LoadImage(binPath, xdfPath);
    }

    /// <summary>Read the BIN that is already open with a different XDF.</summary>
    [RelayCommand]
    private async Task LoadXdfForOpenBinAsync()
    {
        if (_calibrationPath is null)
        {
            Notify("Open a BIN first, or use Open BIN with XDF.");
            return;
        }

        var xdfPath = OpenXdfFilePicker is null ? null : await OpenXdfFilePicker();
        if (string.IsNullOrWhiteSpace(xdfPath)) return;
        LoadImage(_calibrationPath, xdfPath);
    }

    public Func<Task<string?>>? ShowOnlineFilesDialog { get; set; }

    /// <summary>Opens the user's list of websites; an XDF they download or pick becomes the definition, a BIN is opened.</summary>
    [RelayCommand]
    private async Task DownloadFileAsync()
    {
        if (ShowOnlineFilesDialog is null) return;
        var path = await ShowOnlineFilesDialog();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;

        if (path.EndsWith(".xdf", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                if (!PcmSuite.Tuning.Core.Catalogue.XdfDownloader.LooksLikeXdf(File.ReadAllBytes(path)))
                {
                    Log($"{System.IO.Path.GetFileName(path)} does not look like an XDF file; nothing was changed.");
                    return;
                }
                var folder = PcmSuite.Tuning.Core.Models.XdfLocation.Folder;
                var inFolder = string.Equals(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)), System.IO.Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase);
                if (!inFolder)
                {
                    Directory.CreateDirectory(folder);
                    var target = System.IO.Path.Combine(folder, System.IO.Path.GetFileName(path));
                    if (File.Exists(target)) Log($"{System.IO.Path.GetFileName(path)} is already in your XDF folder; using that copy.");
                    else { File.Copy(path, target); Log($"Copied {System.IO.Path.GetFileName(path)} into {folder}."); }
                    path = target;
                }
            }
            catch (Exception ex) { Log($"Could not use that XDF: {ex.Message}"); return; }

            if (_calibrationPath is not null)
            {
                Log("Loading it with the open BIN.");
                LoadImage(_calibrationPath, path);
            }
            else Log("The XDF is in your XDF folder. Open a BIN and it will be found.");
        }
        else
        {
            await OpenPathAsync(path);
        }
    }

    [RelayCommand]
    private void ToggleCatalogue()
    {
        var settings = PcmSuite.Tuning.Core.Models.AppSettings.Load();
        if (!settings.UseCatalogue && string.IsNullOrWhiteSpace(settings.CatalogueUrl))
        {
            Notify("There is no catalogue address yet. Add one under Configuration > Settings > Catalogue first; the Tuner contacts nothing until you do.");
            return;
        }

        settings.UseCatalogue = !settings.UseCatalogue;
        settings.Save();
        Log(settings.UseCatalogue
            ? "Online catalogue is on: Identify BIN in Catalogue will contact " + settings.CatalogueUrl + " and send only that address."
            : "Online catalogue is off: nothing is contacted.");
    }

    [RelayCommand]
    private async Task IdentifyInCatalogueAsync()
    {
        if (_image is null)
        {
            Notify("Open a BIN first.");
            return;
        }

        var settings = PcmSuite.Tuning.Core.Models.AppSettings.Load();
        if (!settings.UseCatalogue)
        {
            Notify("The online catalogue is off. Turn it on in Tools > Use Online Catalogue; nothing is contacted until you do.");
            return;
        }

        if (string.IsNullOrWhiteSpace(settings.CatalogueUrl))
        {
            Notify("There is no catalogue address yet. Add one under Configuration > Settings > Catalogue.");
            return;
        }

        try
        {
            using var http = PcmSuite.Tuning.Core.Catalogue.CatalogueClient.CreateHttpClient();
            var client = new PcmSuite.Tuning.Core.Catalogue.CatalogueClient(
                http, System.IO.Path.Combine(PcmSuite.Tuning.Core.Models.AppPaths.DataFolder, "catalogue"));
            var load = await client.LoadIndexAsync(settings.CatalogueUrl);
            if (load.Index is null)
            {
                Log("Catalogue unavailable: " + (load.Problem ?? "no reason given"));
                return;
            }

            var known = PcmSuite.Tuning.Core.Catalogue.CatalogueMatcher.Identify(load.Index, _image.Bytes);
            Log(load.FromCache ? "Using the saved copy of the catalogue." : "Catalogue loaded.");
            if (known.Count == 0)
                Log("No segment of this BIN is in the catalogue (or it is not a P01/P59 image).");
            foreach (var pair in known.OrderBy(k => k.Key))
                Log($"{PcmSuite.Tuning.Core.Catalogue.CatalogueMatcher.Kinds[pair.Key]}: {pair.Value.PartNumberDecimal} is in the catalogue.");
        }
        catch (Exception ex)
        {
            Log($"Catalogue lookup failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task GenerateDiffReportAsync()
    {
        if (SelectedDocument is null)
        {
            Log("Open a table first, then generate a difference report.");
            return;
        }

        var path = SaveReportFilePicker is null ? null : await SaveReportFilePicker();
        if (string.IsNullOrWhiteSpace(path))
        {
            Log("Difference report cancelled.");
            return;
        }

        await System.IO.File.WriteAllTextAsync(path, SelectedDocument.BuildDiffReport());
        Log($"Wrote difference report: {path}");
    }

    [RelayCommand]
    private async Task ExportHistoryAsync()
    {
        if (ChangeHistory.Count == 0)
        {
            Log("No change history to export yet — edit a table first.");
            return;
        }

        var path = ExportHistoryFilePicker is null ? null : await ExportHistoryFilePicker();
        if (string.IsNullOrWhiteSpace(path))
        {
            Log("Change history export cancelled.");
            return;
        }

        try
        {
            // Oldest first for a chronological log.
            var entries = ChangeHistory.Reverse().ToList();
            var text = path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                ? BuildHistoryJson(entries)
                : BuildHistoryCsv(entries);
            await System.IO.File.WriteAllTextAsync(path, text);
            Log($"Exported {entries.Count} history entries to {path}.");
        }
        catch (Exception ex)
        {
            Log($"Failed to export change history: {ex.Message}");
        }
    }

    private static string BuildHistoryCsv(IReadOnlyList<ChangeHistoryEntry> entries)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Timestamp,Table,Row,Column,OldValue,NewValue,RowAxis,ColumnAxis,Message");
        foreach (var e in entries)
        {
            sb.Append(e.Timestamp.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append(',')
              .Append(CsvEscape(e.Table)).Append(',')
              .Append(e.Row).Append(',')
              .Append(e.Column).Append(',')
              .Append(e.OldValue.ToString("0.####", CultureInfo.InvariantCulture)).Append(',')
              .Append(e.NewValue.ToString("0.####", CultureInfo.InvariantCulture)).Append(',')
              .Append(CsvEscape(e.RowAxis)).Append(',')
              .Append(CsvEscape(e.ColumnAxis)).Append(',')
              .Append(CsvEscape(e.Message));
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static string BuildHistoryJson(IReadOnlyList<ChangeHistoryEntry> entries)
    {
        var dto = entries.Select(e => new HistoryExportEntry(
            e.Timestamp, e.Table, e.Row, e.Column, e.OldValue, e.NewValue,
            e.RowAxis, e.ColumnAxis, e.Message)).ToArray();
        return JsonSerializer.Serialize(dto, new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
    }

    private static string CsvEscape(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        return value;
    }

    private sealed record HistoryExportEntry(
        DateTime Timestamp,
        string Table,
        int Row,
        int Column,
        double OldValue,
        double NewValue,
        string? RowAxis,
        string? ColumnAxis,
        string? Message);

    private async Task<string?> PromptTextAsync(string title, string message, string defaultValue) =>
        PromptText is null ? null : await PromptText(title, message, defaultValue);

    private static double[,]? ParseTsv(string text)
    {
        var lines = text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
        if (lines.Length == 0) return null;
        var columns = lines[0].Split('\t').Length;
        if (columns == 0) return null;
        var result = new double[lines.Length, columns];
        for (var r = 0; r < lines.Length; r++)
        {
            var parts = lines[r].Split('\t');
            if (parts.Length != columns) return null;
            for (var c = 0; c < columns; c++)
            {
                if (!double.TryParse(parts[c], System.Globalization.NumberStyles.Any,
                        System.Globalization.CultureInfo.InvariantCulture, out var value))
                    return null;
                result[r, c] = value;
            }
        }
        return result;
    }

    private void OpenTable(CalibrationTreeNodeViewModel node)
    {
        var existing = OpenDocuments.FirstOrDefault(d => d.Title == node.Name);
        if (existing != null)
        {
            SelectedDocument = existing;
            SelectedTab = existing;
            return;
        }

        var table = node.Item.Xdf is not null && _image is not null
            ? _image.ReadTable(node.Item.Xdf)
            : BuildSampleTable(node.Name, node.Description, node.Units);

        TableData? compareTable = null;
        if (_compareImage is not null && node.Item.Xdf is not null)
        {
            var compareItem = FindCompareItem(node.Item.Xdf, _compareImage.Definition);
            if (compareItem is not null)
            {
                var candidate = _compareImage.ReadTable(compareItem);
                if (candidate.RowCount == table.RowCount && candidate.ColumnCount == table.ColumnCount)
                    compareTable = candidate;
            }
        }

        var doc = new TableDocumentViewModel(table, compareTable, node.Item.Xdf);
        var noteBin = _image?.BinPath;
        doc.Note = Services.TableNotes.Get(noteBin, table.Name);
        // Read the BIN path at edit time, so a note typed after Save As goes to the new file.
        var openedImage = _image;
        doc.NoteEdited += text => Services.TableNotes.Set(openedImage?.BinPath ?? noteBin, table.Name, text);
        doc.HistoryChanged += entry =>
        {
            AppendChangeLog(entry.Row < 0
                ? $"{entry.Table} | {entry.Message ?? (entry.RowAxis is "All" or null ? "bulk edit applied" : $"{entry.RowAxis} ({entry.ColumnAxis})")}"
                : $"{entry.Table} | {(entry.RowAxis != null && entry.ColumnAxis != null ? $"{entry.RowAxis} x {entry.ColumnAxis}   " : $"row {entry.Row + 1}, column {entry.Column + 1}   ")}{entry.OldValue:0.####} -> {entry.NewValue:0.####}");
            if (entry.Row < 0)
            {
                ChangeHistory.Insert(0, entry);
                Log(entry.Message
                    ?? (entry.RowAxis is "All" or null
                        ? $"{entry.Table}: bulk edit applied."
                        : $"{entry.Table}: {entry.RowAxis} ({entry.ColumnAxis})."));
                return;
            }

            ChangeHistory.Insert(0, entry);
            var axis = (entry.RowAxis != null && entry.ColumnAxis != null)
                ? $" [{entry.RowAxis} x {entry.ColumnAxis}]"
                : "";
            Log($"{entry.Table}{axis}: {entry.OldValue:0.##} -> {entry.NewValue:0.##}");
        };
        OpenDocuments.Add(doc);
        SelectedDocument = doc;
        SelectedTab = doc;
        Log($"Opened table: {node.Name}");
    }

    /// <summary>Tells the person something they need to see now (a command that cannot run yet), in a small window as well as the Output Log, which may not be on screen.</summary>
    private void Notify(string message)
    {
        Log(message);
        if (ShowInfoDialog != null) _ = ShowInfoDialog("PcmTuner", message);
    }

    private void Log(string message)
    {
        LogMessages.Insert(0, $"[{DateTime.Now:HH:mm:ss}] {message}");
    }

    private static List<CalibrationItem> BuildSampleTree()
    {
        return new List<CalibrationItem>
        {
            new()
            {
                Id = "engine",
                Name = "Engine",
                Kind = CalibrationItemKind.Category,
                Children =
                {
                    new()
                    {
                        Id = "engine.airflow",
                        Name = "Airflow",
                        Kind = CalibrationItemKind.Category,
                        Children =
                        {
                            new() { Id = "tbl.ve", Name = "VE Table (Primary)", Kind = CalibrationItemKind.Table, Description = "Volumetric efficiency vs RPM and MAP.", Units = "%", Address = "0x3A200" },
                            new() { Id = "tbl.maf", Name = "MAF Calibration", Kind = CalibrationItemKind.Table, Description = "MAF frequency to airflow.", Units = "g/s", Address = "0x3B100" },
                            new() { Id = "tbl.sd_multiplier", Name = "Speed Density Multiplier", Kind = CalibrationItemKind.Table, Description = "SD airflow multiplier.", Units = "ratio", Address = "0x3B800" },
                        }
                    },
                    new()
                    {
                        Id = "engine.fuel",
                        Name = "Fuel",
                        Kind = CalibrationItemKind.Category,
                        Children =
                        {
                            new() { Id = "tbl.pe", Name = "Power Enrichment", Kind = CalibrationItemKind.Table, Description = "PE fueling vs RPM.", Units = "AFR eq", Address = "0x3C000" },
                            new() { Id = "tbl.cranking", Name = "Cranking Fuel", Kind = CalibrationItemKind.Table, Description = "Cranking fuel vs ECT.", Units = "ms", Address = "0x3C400" },
                            new() { Id = "scalar.inj_flow", Name = "Injector Flow Rate", Kind = CalibrationItemKind.Scalar, Description = "Static injector flow rate.", Units = "g/s", Address = "0x3C900" },
                            new() { Id = "flag.dfco", Name = "DFCO Enable", Kind = CalibrationItemKind.Flag, Description = "Enable decel fuel cut.", Units = "on/off", Address = "0x3CA10" },
                        }
                    },
                    new()
                    {
                        Id = "engine.spark",
                        Name = "Spark",
                        Kind = CalibrationItemKind.Category,
                        Children =
                        {
                            new() { Id = "tbl.spark_high", Name = "High Octane Spark", Kind = CalibrationItemKind.Table, Description = "Main spark advance (high octane).", Units = "deg", Address = "0x3D000" },
                            new() { Id = "tbl.spark_low", Name = "Low Octane Spark", Kind = CalibrationItemKind.Table, Description = "Spark advance (low octane).", Units = "deg", Address = "0x3D400" },
                            new() { Id = "tbl.kr_retard", Name = "KR Retard vs RPM", Kind = CalibrationItemKind.Table, Description = "Knock retard response.", Units = "deg", Address = "0x3D800" },
                        }
                    },
                    new()
                    {
                        Id = "engine.idle",
                        Name = "Idle",
                        Kind = CalibrationItemKind.Category,
                        Children =
                        {
                            new() { Id = "tbl.idle_rpm", Name = "Desired Idle RPM", Kind = CalibrationItemKind.Table, Description = "Target idle speed vs ECT.", Units = "RPM", Address = "0x3E000" },
                            new() { Id = "scalar.idle_airflow", Name = "Base Idle Airflow", Kind = CalibrationItemKind.Scalar, Description = "Base idle airflow.", Units = "g/s", Address = "0x3E200" },
                        }
                    }
                }
            },
            new()
            {
                Id = "trans",
                Name = "Transmission",
                Kind = CalibrationItemKind.Category,
                Children =
                {
                    new()
                    {
                        Id = "trans.shift",
                        Name = "Shift Scheduling",
                        Kind = CalibrationItemKind.Category,
                        Children =
                        {
                            new() { Id = "tbl.shift_1_2", Name = "1-2 Shift Speed", Kind = CalibrationItemKind.Table, Description = "Upshift speed vs TPS.", Units = "mph", Address = "0x4A000" },
                            new() { Id = "tbl.shift_2_3", Name = "2-3 Shift Speed", Kind = CalibrationItemKind.Table, Description = "Upshift speed vs TPS.", Units = "mph", Address = "0x4A200" },
                        }
                    },
                    new()
                    {
                        Id = "trans.tcc",
                        Name = "Torque Converter",
                        Kind = CalibrationItemKind.Category,
                        Children =
                        {
                            new() { Id = "tbl.tcc_apply", Name = "TCC Apply Speed", Kind = CalibrationItemKind.Table, Description = "TCC apply speed vs TPS.", Units = "mph", Address = "0x4B000" },
                            new() { Id = "flag.tcc_lock", Name = "TCC Lock Enable", Kind = CalibrationItemKind.Flag, Description = "Enable TCC lockup.", Units = "on/off", Address = "0x4B200" },
                        }
                    }
                }
            },
            new()
            {
                Id = "diagnostics",
                Name = "Diagnostics",
                Kind = CalibrationItemKind.Category,
                Children =
                {
                    new() { Id = "tbl.dtc_enable", Name = "DTC Enable/Disable", Kind = CalibrationItemKind.Table, Description = "Diagnostic trouble code configuration.", Units = "state", Address = "0x5A000" },
                    new() { Id = "tbl.fan", Name = "Fan Control", Kind = CalibrationItemKind.Table, Description = "Fan on/off temps vs ECT.", Units = "°C", Address = "0x5B000" },
                }
            },
            new()
            {
                Id = "system",
                Name = "System / General",
                Kind = CalibrationItemKind.Category,
                Children =
                {
                    new() { Id = "scalar.vss", Name = "VSS Pulses Per Mile", Kind = CalibrationItemKind.Scalar, Description = "Vehicle speed sensor calibration.", Units = "pulses/mi", Address = "0x6A000" },
                    new() { Id = "scalar.tire", Name = "Tire Size Rev/Mile", Kind = CalibrationItemKind.Scalar, Description = "Tire revolutions per mile.", Units = "rev/mi", Address = "0x6A010" },
                }
            }
        };
    }

    private static TableData BuildSampleTable(string name, string? description, string? units)
    {
        // Sample 16x10 VE-like table so the grid looks real.
        var rows = new[] { "15", "20", "30", "40", "50", "60", "70", "80", "90", "100" }; // kPa
        var cols = new[] { "400", "800", "1200", "1600", "2000", "2400", "2800", "3200", "3600", "4000", "4400", "4800", "5200", "5600", "6000", "6400" }; // RPM
        var values = new double[rows.Length, cols.Length];
        var rand = new Random(name.Length * 97);
        for (int r = 0; r < rows.Length; r++)
        {
            for (int c = 0; c < cols.Length; c++)
            {
                // Create a smooth-ish VE surface.
                double baseVal = 45 + (r * 4.2) + (c * 0.6);
                double ripple = Math.Sin(c * 0.35) * 1.5 + Math.Cos(r * 0.4) * 1.0;
                values[r, c] = Math.Round(Math.Clamp(baseVal + ripple, 20, 110), 1);
            }
        }

        // Make specific named tables vary a bit.
        if (name.Contains("Spark", StringComparison.OrdinalIgnoreCase))
        {
            for (int r = 0; r < rows.Length; r++)
                for (int c = 0; c < cols.Length; c++)
                    values[r, c] = Math.Round(10 + (c * 1.8) - (r * 0.6) + (rand.NextDouble() * 1.5), 1);
        }
        else if (name.Contains("Shift", StringComparison.OrdinalIgnoreCase) || name.Contains("TCC", StringComparison.OrdinalIgnoreCase))
        {
            for (int r = 0; r < rows.Length; r++)
                for (int c = 0; c < cols.Length; c++)
                    values[r, c] = Math.Round(10 + (r * 6) + (c * 0.8), 0);
        }

        return new TableData
        {
            Name = name,
            Description = description,
            Units = units ?? "",
            RowAxis = rows,
            ColumnAxis = cols,
            Values = values
        };
    }
}
