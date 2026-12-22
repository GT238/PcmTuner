using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PcmSuite.Tuner.UI.Services;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tuner.UI.Views;

/// <summary>The form for a new vehicle project. The result is the project that was made, or null when cancelled.</summary>
public sealed class NewProjectWindow : Window
{
    private readonly TextBox _name = new() { Watermark = "e.g. Weekend truck" };
    private readonly TextBox _year = new() { Watermark = "e.g. 2002" };
    private readonly TextBox _make = new() { Watermark = "e.g. Chevrolet" };
    private readonly TextBox _model = new() { Watermark = "e.g. Tahoe" };
    private readonly TextBox _engine = new() { Watermark = "e.g. 5.3L LM7" };
    private readonly TextBox _vin = new() { MaxLength = 17, Watermark = "17 characters" };
    private readonly TextBox _notes = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 64, Watermark = "Headers, cam, injectors, target power..." };
    private readonly RadioButton _later = new() { GroupName = "Start", Content = "Decide later (an empty project)", IsChecked = true };
    private readonly RadioButton _file = new() { GroupName = "Start", Content = "Start from a BIN file I already have" };
    private readonly TextBox _startPath = new() { IsReadOnly = true, Watermark = "Choose a BIN (it is copied into the project, never changed)" };
    private readonly TextBlock _problem = new() { Foreground = Brushes.Orange, TextWrapping = TextWrapping.Wrap };
    private string? _startBin;

    public NewProjectWindow()
    {
        Title = "New Vehicle Project";
        Width = 560; Height = 720; MinWidth = 460; MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this[!BackgroundProperty] = this.GetResourceObservable("ShellGradientBrush").ToBinding();

        var heading = new TextBlock { Text = "NEW VEHICLE PROJECT", FontSize = 16, FontWeight = FontWeight.ExtraBold };
        heading[!TextBlock.ForegroundProperty] = this.GetResourceObservable("AccentBrightBrush").ToBinding();

        var browse = new Button { Content = "BROWSE..." };
        browse.Click += async (_, _) => await BrowseAsync();
        var startRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        Grid.SetColumn(browse, 1);
        startRow.Children.Add(_startPath); startRow.Children.Add(browse);
        startRow.IsVisible = false;
        _file.IsCheckedChanged += (_, _) => startRow.IsVisible = _file.IsChecked == true;

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 12, RowSpacing = 10 };
        Place(grid, Field("Year", _year), 0, 0); Place(grid, Field("Make", _make), 0, 1);
        Place(grid, Field("Model", _model), 1, 0); Place(grid, Field("Engine", _engine), 1, 1);

        var create = new Button { Content = "CREATE PROJECT" };
        create.Click += (_, _) => OnCreate();
        var cancel = new Button { Content = "CANCEL", Classes = { "ghost" } };
        cancel.Click += (_, _) => Close(null);

        var body = new StackPanel { Spacing = 10, Margin = new Thickness(0, 8, 8, 0), Children =
        {
            Field("Project name", _name), grid, Field("VIN (optional)", _vin), Field("Notes (optional)", _notes),
            new TextBlock { Text = "Where does the tune start?", FontWeight = FontWeight.SemiBold },
            _later, _file, startRow,
            new TextBlock { Text = "It will be made inside " + ProjectInfo.DefaultProjectsRoot, FontSize = 12, Opacity = 0.8, TextWrapping = TextWrapping.Wrap },
            _problem,
        } };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0), Children = { cancel, create } };
        var dock = new DockPanel();
        DockPanel.SetDock(heading, Dock.Top); DockPanel.SetDock(buttons, Dock.Bottom);
        dock.Children.Add(heading); dock.Children.Add(buttons); dock.Children.Add(new ScrollViewer { Content = body });
        Content = new Border { Margin = new Thickness(10), Padding = new Thickness(18), Classes = { "panel" }, Child = dock };
    }

    private static StackPanel Field(string label, Control box) =>
        new() { Spacing = 4, Children = { new TextBlock { Text = label, FontSize = 12, Opacity = 0.92 }, box } };

    private static void Place(Grid g, Control c, int row, int col) { Grid.SetRow(c, row); Grid.SetColumn(c, col); g.Children.Add(c); }

    private async Task BrowseAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose the BIN to start from", AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("BIN files") { Patterns = new[] { "*.bin", "*.BIN" } } },
        });
        _startBin = files.Count == 1 ? files[0].TryGetLocalPath() : null;
        _startPath.Text = _startBin;
    }

    private void OnCreate()
    {
        var draft = new ProjectInfo
        {
            Name = (_name.Text ?? "").Trim(), Year = (_year.Text ?? "").Trim(), Make = (_make.Text ?? "").Trim(),
            Model = (_model.Text ?? "").Trim(), Engine = (_engine.Text ?? "").Trim(), Vin = (_vin.Text ?? "").Trim(),
            Notes = (_notes.Text ?? "").Trim(),
        };
        if (draft.Name.Length == 0 && draft.Summary == "(no vehicle details)")
        {
            _problem.Text = "Give the project a name, or fill in the vehicle.";
            return;
        }
        var fromFile = _file.IsChecked == true;
        if (fromFile && (_startBin == null || !File.Exists(_startBin)))
        {
            _problem.Text = "Choose the BIN to start from, or pick another way to start.";
            return;
        }
        try { Close(ProjectTools.Create(draft, fromFile ? _startBin : null)); }
        catch (Exception ex) { _problem.Text = "Could not create the project: " + ex.Message; }
    }
}
