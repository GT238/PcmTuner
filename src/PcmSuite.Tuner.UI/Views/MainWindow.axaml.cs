using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.Templates;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.ComponentModel;
using PcmSuite.Tuner.UI.Services;
using PcmSuite.Tuner.UI.ViewModels;

using PcmSuite.Base.UI.Views;

namespace PcmSuite.Tuner.UI.Views;

public partial class MainWindow : Window
{
    private (int Row, int Column)? _selectionAnchor;
    private readonly HashSet<DataGrid> _selectionGrids = new();
    private readonly Dictionary<TableDocumentViewModel, Canvas> _chartCanvases = new();

    public MainWindow()
    {
        InitializeComponent();
        Services.TunerHelpAndCredits.Register();
        Services.TunerSettingsSections.Register();
        Closed += (_, _) => (DataContext as MainWindowViewModel)?.Scanner.Shutdown();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not MainWindowViewModel vm) return;

            vm.OpenCalibrationFilePicker = PickCalibrationFileAsync;
            vm.OpenXdfFilePicker = PickXdfFileAsync;
            vm.OpenCompareBinFilePicker = PickCompareBinFileAsync;
            vm.OpenCompareXdfFilePicker = PickCompareXdfFileAsync;
            vm.ExportHistoryFilePicker = PickHistoryFileAsync;
            vm.SaveCalibrationFilePicker = PickCalibrationSaveFileAsync;
            HostLive(vm);
            vm.SaveReportFilePicker = PickReportFileAsync;
            vm.SaveTextFilePicker = PickTextSaveAsync;
            vm.GetClipboardTextAsync = async () => Clipboard is null ? null : await Clipboard.TryGetTextAsync();
            vm.SetClipboardTextAsync = text => Clipboard is null ? Task.CompletedTask : Clipboard.SetTextAsync(text);
            vm.PromptText = (title, message, value) =>
                new PromptWindow(title, message, value).ShowDialog<string?>(this);
            vm.ShowAboutDialog = () => new AboutWindow().ShowDialog(this);
            vm.ShowCreditsDialog = () => { new CreditsWindow().Show(this); return Task.CompletedTask; };
            vm.ShowHelpDialog = () => { new HelpWindow().Show(this); return Task.CompletedTask; };
            vm.ShowInfoDialog = (title, body) => new InfoWindow(title, body).ShowDialog(this);
            vm.ShowDefinitionEditor = (draft, bin, others) => new DefinitionEditorWindow(draft, bin, others).ShowDialog<PcmSuite.Tuning.Core.Models.TableDefinition?>(this);
            vm.ShowVeWizardDialog = async wizard => await new VeWizardWindow(wizard).ShowDialog<bool>(this);
            vm.ShowPatchDialog = patch => new PatchWindow(patch).ShowDialog(this);
            vm.ShowConfirmDialog = (title, message, yes) => new ConfirmWindow(title, message, yes).ShowDialog<bool>(this);
            vm.ShowSaveReviewDialog = async (review, name, offer) => await new SaveReviewWindow(review, name, offer).ShowDialog<string?>(this);
            vm.ShowSegmentSwapDialog = async model => await new SegmentSwapWindow(model).ShowDialog<bool>(this);
            vm.ShowSegmentExportDialog = model => new SegmentExportWindow(model).ShowDialog(this);
            vm.ShowBinWizardDialog = (model, remember) => new BinWizardWindow(model, remember).ShowDialog(this);
            vm.ShowOnlineFilesDialog = () => new OnlineFilesWindow().ShowDialog<string?>(this);
            vm.ShowProjectsDialog = current => new ProjectsWindow(current).ShowDialog<ProjectChoice?>(this);
            vm.ShowBulkEditDialog = () => new BulkEditWindow().ShowDialog<PcmSuite.Tune.BulkEditOptions?>(this);
            vm.SaveXdfFilePicker = PickXdfSaveFileAsync;
            vm.ShowDefinitionCheckDialog = result => new DefinitionCheckWindow(result).ShowDialog<bool>(this);
            vm.ShowFindTablesDialog = (bin, path, existing) => new FindTablesWindow(bin, path, existing).ShowDialog<PcmSuite.Tuner.UI.Services.FoundSelection?>(this);
            vm.ShowHexDialog = (bin, name, address, table) => new HexWindow(bin, name, address, table).ShowDialog(this);
            vm.OpenFolderAsync = async folder => { await Launcher.LaunchDirectoryInfoAsync(new System.IO.DirectoryInfo(folder)); };
            vm.OpenCsvFilePicker = PickCsvOpenAsync;
            vm.SaveCsvFilePicker = PickCsvSaveAsync;
            vm.OpenXdfTitledPicker = PickXdfTitledAsync;
            vm.FocusSearch = () => SearchBox.Focus();
            // Closing the window (rather than shutting down) lets the unsaved-changes question run for Exit as well.
            vm.ExitApplication = () => Close();
        };
    }

    private bool _closeConfirmed;

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closeConfirmed || DataContext is not MainWindowViewModel vm || !vm.HasUnsavedChanges) return;
        e.Cancel = true;
        _ = AskBeforeClosingAsync(vm);
    }

    private async Task AskBeforeClosingAsync(MainWindowViewModel vm)
    {
        var choice = await new UnsavedChangesWindow(vm.OpenBinName, vm.UnsavedSummary).ShowDialog<string?>(this);
        if (choice == "discard") _closeConfirmed = true;
        else if (choice == "save" && await vm.SaveBeforeClosingAsync()) _closeConfirmed = true;
        if (_closeConfirmed) Close();
    }

    /// <summary>The logger pages replace the tables in the workspace when a Live menu item is chosen.</summary>
    private void HostLive(MainWindowViewModel vm)
    {
        PCMLoggerAvalonia.Services.PlatformPaths.ResourceDirectory = System.IO.Path.Combine(AppContext.BaseDirectory, "LiveData");
        var logger = vm.Scanner.Logger;
        logger.ApplyLogFolderDefault(PcmSuite.Tuner.UI.Services.TunerPaths.LiveLogsFolder);
        if (!PCMLoggerAvalonia.ViewModels.MainWindowViewModel.DevicesAvailable)
            logger.StatusText = "Reading values from a PCM is available on Windows for now.";

        // The Logger tab takes the whole work area (the navigator too) so the dashboard has room.
        void ApplyLayout()
        {
            var logger = vm.IsLiveView || ModulePageHost.IsVisible;
            var nav = !logger && vm.ShowNavigator;
            NavigatorPanel.IsVisible = nav;
            NavigatorSplitter.IsVisible = nav;
            // The workspace takes whatever room the hidden side panels leave.
            var first = nav ? 2 : 0;
            var last = 2;
            Grid.SetColumn(WorkspacePanel, first);
            Grid.SetColumnSpan(WorkspacePanel, last - first + 1);
        }
        _applyLayout = ApplyLayout;
        vm.ResetPanelSizes = () =>
        {
            MainColumns.ColumnDefinitions[0].Width = new GridLength(300);
            ApplyLayout();
        };
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainWindowViewModel.IsLiveView) or nameof(MainWindowViewModel.ShowNavigator))
            {
                if (vm.IsLiveView) HideModulePage();
                ApplyLayout();
            }
            else if (e.PropertyName == nameof(MainWindowViewModel.FitTableWidth))
                ApplyFitEverywhere();
        };
        // The two menus act as the mode tabs: choosing an item from Tuner shows the tables, from Logger shows the logger.
        // Opening the menu alone changes nothing; the mode follows the item that is chosen.
        void SwitchOnChoice(MenuItem menu, Action switchMode)
        {
            // One handler on the menu itself, also for events already handled: a leaf's Click bubbles up to here
            // whether or not its command has run, so every item (including those in submenus) switches the mode.
            menu.AddHandler(MenuItem.ClickEvent, (object? _, Avalonia.Interactivity.RoutedEventArgs e) =>
            {
                if (e.Source is MenuItem { } item && !item.Items.OfType<MenuItem>().Any()) switchMode();
            }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        }
        SwitchOnChoice(TunerMenu, () => { HideModulePage(); vm.IsLiveView = false; });
        // The Logger (its screen, pages, Device Connection and menu) is hosted by the Logger library; the Tuner puts its menu
        // in the module-menu slot and brings the Logger forward whenever a page is asked for.
        var host = new PCMLoggerAvalonia.Services.LoggerHost(logger, () => this);
        ShellBar.ModuleMenus.Insert(0, host.Menu);
        SwitchOnChoice(host.Menu, () => { HideModulePage(); if (!vm.IsLiveView) vm.ShowLiveCommand.Execute(null); });
        LiveHost.Content = host.View;
        vm.ShowDeviceConnection = host.ShowDeviceConnectionAsync;
        host.PageShown += _ => vm.IsLiveView = true;
        vm.ShowLivePage = host.ShowPage;

        // Pages other modules give the program (the Suite's flasher): their menus join the menu bar, and a page is shown while its menu is in use.
        foreach (var page in PcmSuite.Base.UI.Services.ModulePages.All)
        {
            ShellBar.ModuleMenus.Add(page.Menu);
            SwitchOnChoice(page.Menu, () => ShowModulePage(vm, page));
        }
    }

    private Action? _applyLayout;

    private void ShowModulePage(MainWindowViewModel vm, PcmSuite.Base.UI.Services.IModulePage page)
    {
        vm.IsLiveView = false;
        ModulePageContent.Content = page.View;
        ModulePageHost.IsVisible = true;
        _applyLayout?.Invoke();
    }

    private void HideModulePage()
    {
        if (!ModulePageHost.IsVisible) return;
        ModulePageHost.IsVisible = false;
        _applyLayout?.Invoke();
    }

    /// <summary>The X on a workspace tab: the button's own data is the tab (a table or a panel) to close.</summary>
    private void OnCloseTabClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Control { DataContext: { } tab } && DataContext is MainWindowViewModel vm)
            vm.CloseTabCommand.Execute(tab);
        e.Handled = true;
    }

    private async Task<string?> PickTextSaveAsync(string title, string suggestedName)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = "txt",
            FileTypeChoices = new[] { new FilePickerFileType("Text File") { Patterns = new[] { "*.txt" } } }
        });
        return file?.TryGetLocalPath();
    }

    private async Task<string?> PickReportFileAsync()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save Difference Report",
            SuggestedFileName = "pcm-diff-report.txt",
            DefaultExtension = "txt",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("Text Report") { Patterns = new[] { "*.txt" } }
            }
        });
        return file?.TryGetLocalPath();
    }

    private static (int Row, int Column)? GetPointerCell(object? source)
    {
        if (source is not Visual visual) return null;
        var cell = visual as DataGridCell
                   ?? visual.GetVisualAncestors().OfType<DataGridCell>().FirstOrDefault();
        if (cell?.DataContext is not TableRowViewModel row) return null;
        var parent = cell.GetVisualParent();
        if (parent is null) return null;
        var column = parent.GetVisualChildren().OfType<DataGridCell>().ToList().IndexOf(cell);
        // The first cell in every row is the row label, so the value columns start at 1.
        return column < 1 ? null : (row.RowIndex, column - 1);
    }

    private void TableGrid_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (sender is not DataGrid grid || grid.DataContext is not TableDocumentViewModel doc) return;
        var cell = GetPointerCell(e.Source);
        if (cell is null) return;
        _selectionAnchor = cell;
        doc.SetSelection(cell.Value.Row, cell.Value.Column, cell.Value.Row, cell.Value.Column);
    }

    private void TableGrid_OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_selectionAnchor is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (sender is not DataGrid grid || grid.DataContext is not TableDocumentViewModel doc) return;
        var cell = GetPointerCell(grid.InputHitTest(e.GetPosition(grid)));
        if (cell is null) return;
        var anchor = _selectionAnchor.Value;
        doc.SetSelection(anchor.Row, anchor.Column, cell.Value.Row, cell.Value.Column);
    }

    /// <summary>Shift + an arrow key (or Home, End, Page Up, Page Down) stretches the cell selection, the way dragging with the mouse does.</summary>
    private void TableGrid_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        if (e.Source is TextBox) return; // a cell being edited keeps its own keys
        if (sender is not DataGrid grid || grid.DataContext is not TableDocumentViewModel doc) return;
        var (dRow, dColumn) = e.Key switch
        {
            Key.Up => (-1, 0),
            Key.Down => (1, 0),
            Key.Left => (0, -1),
            Key.Right => (0, 1),
            Key.PageUp => (-10, 0),
            Key.PageDown => (10, 0),
            Key.Home => (0, -100000),
            Key.End => (0, 100000),
            _ => (0, 0)
        };
        if (dRow == 0 && dColumn == 0) return;
        doc.ExtendSelectionBy(dRow, dColumn);
        var active = doc.SelectionActiveCell;
        if (active.Row >= 0 && active.Row < doc.Rows.Count && active.Column + 1 < grid.Columns.Count)
            grid.ScrollIntoView(doc.Rows[active.Row], grid.Columns[active.Column + 1]);
        e.Handled = true;
    }

    private void TableGrid_OnPointerReleased(object? sender, PointerReleasedEventArgs e) =>
        _selectionAnchor = null;

    private void ChartCanvas_OnDataContextChanged(object? sender, EventArgs e)
    {
        if (sender is not Canvas canvas) return;
        if (canvas.Tag is TableDocumentViewModel previous)
        {
            previous.PropertyChanged -= ChartDoc_OnPropertyChanged;
            if (_chartCanvases.TryGetValue(previous, out var mapped) && mapped == canvas)
                _chartCanvases.Remove(previous);
        }
        if (canvas.DataContext is TableDocumentViewModel doc)
        {
            canvas.Tag = doc;
            doc.PropertyChanged += ChartDoc_OnPropertyChanged;
            _chartCanvases[doc] = canvas;
            ChartRenderer.Render(canvas, doc);
        }
    }

    private void ChartCanvas_OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not Canvas canvas || canvas.DataContext is not TableDocumentViewModel doc) return;
        _chartCanvases[doc] = canvas;
        if (canvas.Tag is not TableDocumentViewModel)
        {
            canvas.Tag = doc;
            doc.PropertyChanged += ChartDoc_OnPropertyChanged;
        }
        ChartRenderer.Render(canvas, doc);
    }

    private void ChartCanvas_OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not Canvas canvas || canvas.Tag is not TableDocumentViewModel doc) return;
        doc.PropertyChanged -= ChartDoc_OnPropertyChanged;
        if (_chartCanvases.TryGetValue(doc, out var mapped) && mapped == canvas)
            _chartCanvases.Remove(doc);
    }

    private void ChartCanvas_OnSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (sender is Canvas canvas && canvas.DataContext is TableDocumentViewModel doc)
            ChartRenderer.Render(canvas, doc);
    }

    private void ChartDoc_OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not TableDocumentViewModel doc) return;
        if (e.PropertyName is not (nameof(TableDocumentViewModel.SelectedView)
            or nameof(TableDocumentViewModel.StatusText))) return;
        if (_chartCanvases.TryGetValue(doc, out var canvas))
            ChartRenderer.Render(canvas, doc);
    }

    // The heading is drawn as a centred label; the box on top is invisible until it is clicked, then it shows for editing.
    private static void ShowHeaderEditor(TextBox box, bool editing)
    {
        box.Opacity = editing ? 1 : 0;
        if (box.Parent is Grid grid)
            foreach (var label in grid.Children.OfType<TextBlock>())
                label.Opacity = editing ? 0 : 1;
    }

    private void ColumnHeaderTextBox_OnGotFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox box) ShowHeaderEditor(box, true);
    }

    private void ColumnHeaderTextBox_OnLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is not TextBox { DataContext: ColumnHeaderViewModel header } textBox) return;
        ShowHeaderEditor(textBox, false);
        header.CommitLabelText(textBox.Text);
    }

    private void ColumnHeaderTextBox_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox { DataContext: ColumnHeaderViewModel header } textBox)
            return;
        header.CommitLabelText(textBox.Text);
        e.Handled = true;
    }

    private async Task<string?> PickCalibrationFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Calibration File",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Calibration / BIN") { Patterns = new[] { "*.bin", "*.hpt", "*.tun", "*.ctz", "*.efi" } },
                new FilePickerFileType("All Files") { Patterns = new[] { "*" } }
            }
        });

        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    private async Task<string?> PickXdfFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open XDF Definition (press Cancel to auto-detect beside the BIN)",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("XDF Definition") { Patterns = new[] { "*.xdf" } },
                new FilePickerFileType("All Files") { Patterns = new[] { "*" } }
            }
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    private async Task<string?> PickCompareBinFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Compare Calibration BIN",
            AllowMultiple = false,
            SuggestedStartLocation = PcmSuite.Tuning.Core.Models.StockBins.HasFiles()
                ? await StorageProvider.TryGetFolderFromPathAsync(PcmSuite.Tuning.Core.Models.StockBins.Folder) : null,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Calibration / BIN") { Patterns = new[] { "*.bin", "*.hpt", "*.tun", "*.ctz", "*.efi" } },
                new FilePickerFileType("All Files") { Patterns = new[] { "*" } }
            }
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    private async Task<string?> PickCompareXdfFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Compare XDF (press Cancel to auto-detect beside the BIN)",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("XDF Definition") { Patterns = new[] { "*.xdf" } },
                new FilePickerFileType("All Files") { Patterns = new[] { "*" } }
            }
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    private async Task<string?> PickHistoryFileAsync()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Change History",
            SuggestedFileName = "pcm-change-history.csv",
            DefaultExtension = "csv",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("CSV Log") { Patterns = new[] { "*.csv" } },
                new FilePickerFileType("JSON Log") { Patterns = new[] { "*.json" } }
            }
        });
        return file?.TryGetLocalPath();
    }

    private async Task<string?> PickXdfSaveFileAsync(string suggestedName)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save the edited definitions into an XDF (a file you replace is kept as .bak)",
            SuggestedFileName = suggestedName,
            DefaultExtension = "xdf",
            FileTypeChoices = new[] { new FilePickerFileType("XDF files") { Patterns = new[] { "*.xdf" } } }
        });
        return file?.TryGetLocalPath();
    }

    private async Task<string?> PickCsvOpenAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open a delimited text file of definitions",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Text and CSV files") { Patterns = new[] { "*.csv", "*.CSV", "*.txt", "*.tsv" } } }
        });
        return files.Count == 1 ? files[0].TryGetLocalPath() : null;
    }

    private async Task<string?> PickCsvSaveAsync(string suggestedName)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export definitions to CSV",
            SuggestedFileName = suggestedName,
            DefaultExtension = "csv",
            FileTypeChoices = new[] { new FilePickerFileType("CSV files") { Patterns = new[] { "*.csv" } } }
        });
        return file?.TryGetLocalPath();
    }

    private async Task<string?> PickXdfTitledAsync(string title)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("XDF files") { Patterns = new[] { "*.xdf", "*.XDF" } } }
        });
        return files.Count == 1 ? files[0].TryGetLocalPath() : null;
    }

    private async Task<string?> PickCalibrationSaveFileAsync()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save Calibration BIN As",
            SuggestedFileName = (DataContext as MainWindowViewModel) is { HasProject: true } pv ? pv.SuggestedSaveName() : (DataContext as MainWindowViewModel)?.ActiveFileName ?? "calibration.bin",
            SuggestedStartLocation = (DataContext as MainWindowViewModel)?.SaveFolder is { } sf && System.IO.Directory.Exists(sf) ? await StorageProvider.TryGetFolderFromPathAsync(sf) : null,
            DefaultExtension = "bin",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("Calibration BIN") { Patterns = new[] { "*.bin" } }
            }
        });
        return file?.TryGetLocalPath();
    }

    private void TableGrid_OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is DataGrid grid)
        {
            if (_selectionGrids.Add(grid))
            {
                // Handled events too: the grid itself swallows presses and moves on its cells.
                var both = Avalonia.Interactivity.RoutingStrategies.Tunnel | Avalonia.Interactivity.RoutingStrategies.Bubble;
                grid.AddHandler(PointerPressedEvent, TableGrid_OnPointerPressed, both, true);
                grid.AddHandler(PointerMovedEvent, TableGrid_OnPointerMoved, both, true);
                grid.AddHandler(PointerReleasedEvent, TableGrid_OnPointerReleased, both, true);
                grid.AddHandler(KeyDownEvent, TableGrid_OnKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
            }
            RebuildGridColumns(grid);
            ApplyFit(grid);
        }
    }

    private void TableGrid_OnDataContextChanged(object? sender, EventArgs e)
    {
        if (sender is DataGrid grid)
        {
            RebuildGridColumns(grid);
            ApplyFit(grid);
        }
    }

    // Same sizing rules as PcmTuner's table editor: cells 44-72 px wide (wider when there are few columns) and 22-32 px tall,
    // sized so the table fills the pane across and down; the number font drops from 13 to 11 before cells get narrower.
    private const double RowHeaderWidth = 56, HeaderHeight = 53;   // the heading row (33) and room for a scroll bar
    private const double MinCellWidth = 44, MaxCellWidth = 72, MinCellHeight = 22, MaxCellHeight = 32;

    private void TableGrid_OnSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (sender is DataGrid grid)
            ApplyFit(grid);
    }

    private void ApplyFit(DataGrid grid)
    {
        if (grid.DataContext is not TableDocumentViewModel doc || grid.Columns.Count < 2 || DataContext is not MainWindowViewModel vm)
            return;
        var columns = grid.Columns.Count - 1;
        var rows = Math.Max(1, doc.Table.RowCount);
        double cellWidth = 72, cellHeight = MaxCellHeight, font = 13;
        if (vm.FitTableWidth && grid.Bounds.Width > 0 && grid.Bounds.Height > 0)
        {
            var maxChars = 3;
            foreach (var v in doc.Table.Values)
                maxChars = Math.Max(maxChars, v.ToString(doc.ValueFormat, System.Globalization.CultureInfo.InvariantCulture).Length);
            var availableHeight = grid.Bounds.Height - HeaderHeight;
            // Room for a vertical scroll bar only when the rows cannot all fit even at their smallest.
            var availableWidth = grid.Bounds.Width - RowHeaderWidth - (rows * MinCellHeight > availableHeight ? 24 : 4);
            var maxWidth = columns <= 4 ? 160 : MaxCellWidth;
            cellWidth = Math.Clamp(availableWidth / columns, MinCellWidth, maxWidth);
            font = 13;
            while (font > 11 && maxChars * 0.56 * font + 6 > cellWidth) font -= 1;
            var needed = maxChars * 0.56 * font + 6;
            cellWidth = Math.Clamp(availableWidth / columns, Math.Max(MinCellWidth, needed), maxWidth);
            cellHeight = Math.Clamp(availableHeight / rows, MinCellHeight, MaxCellHeight);
        }
        cellWidth = Math.Floor(cellWidth);
        cellHeight = Math.Floor(cellHeight);
        for (var i = 1; i < grid.Columns.Count; i++)
        {
            if (Math.Abs(grid.Columns[i].Width.Value - cellWidth) > 0.5)
                grid.Columns[i].Width = new DataGridLength(cellWidth);
            if (grid.Columns[i].Header is ContentControl headerBox && Math.Abs(headerBox.Width - (cellWidth - 2)) > 0.5)
                headerBox.Width = cellWidth - 2;
        }
        if (Math.Abs(grid.RowHeight - cellHeight) > 0.5) grid.RowHeight = cellHeight;
        if (Math.Abs(grid.FontSize - font) > 0.05) grid.FontSize = font;
    }

    private void ApplyFitEverywhere()
    {
        foreach (var grid in this.GetVisualDescendants().OfType<DataGrid>())
            ApplyFit(grid);
    }

    private void TableGrid_OnCellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction == DataGridEditAction.Cancel)
            return;
        if (sender is not DataGrid grid || grid.DataContext is not TableDocumentViewModel doc)
            return;
        if (e.Row.DataContext is not TableRowViewModel row)
            return;

        // Column 0 is the row-axis label; value columns start at 1.
        var colIndex = e.Column.DisplayIndex - 1;
        if (colIndex < 0)
        {
            if (e.EditingElement is TextBox labelEditor && !string.IsNullOrWhiteSpace(labelEditor.Text))
                doc.SetRowLabel(row.RowIndex, labelEditor.Text);
            return;
        }
        if (colIndex >= row.Values.Count)
            return;

        // Read the editor text so history/dirty state reflects the final value
        // even if the binding has not pushed yet.
        var newValue = row.Values[colIndex].Value;
        if (e.EditingElement is TextBox editor
            && double.TryParse(editor.Text, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var parsed))
        {
            newValue = parsed;
        }

        doc.OnCellEdited(row.RowIndex, colIndex, newValue);
    }

    // A grid cell's data context is the row; hand the template that row's value for this column.
    private static Avalonia.Controls.Templates.IDataTemplate CellOf(int column, Avalonia.Controls.Templates.IDataTemplate template) =>
        new Avalonia.Controls.Templates.FuncDataTemplate<TableRowViewModel>((row, _) =>
            new ContentControl
            {
                Content = row != null && column < row.Values.Count ? row.Values[column] : null,
                ContentTemplate = template,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Stretch
            });

    private void RebuildGridColumns(DataGrid grid)
    {
        if (grid.DataContext is not TableDocumentViewModel doc)
            return;

        // Avoid rebuilding if already matching.
        if (grid.Columns.Count == doc.Table.ColumnCount + 1)
            return;

        var rowHeaderTemplate = (DataTemplate)this.FindResource("RowHeaderCellTemplate")!;
        var rowHeaderEditTemplate = (DataTemplate)this.FindResource("RowHeaderEditTemplate")!;
        
        var cellTemplate = (DataTemplate)this.FindResource("HeatCellTemplate")!;
        var editTemplate = (DataTemplate)this.FindResource("HeatCellEditTemplate")!;

        grid.Columns.Clear();
        grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "ROW \\ COL",
            CellTemplate = rowHeaderTemplate,
            CellEditingTemplate = rowHeaderEditTemplate,
            IsReadOnly = false,
            Width = new DataGridLength(RowHeaderWidth)
        });

        for (int i = 0; i < doc.ColumnHeaders.Count; i++)
        {
            var index = i;
            grid.Columns.Add(new DataGridTemplateColumn
            {
                Header = new ContentControl { Width = 70, Content = doc.ColumnHeaders[i], HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch },
                CellTemplate = CellOf(index, cellTemplate),
                CellEditingTemplate = CellOf(index, editTemplate),
                Width = new DataGridLength(72)
            });
        }
    }
}
