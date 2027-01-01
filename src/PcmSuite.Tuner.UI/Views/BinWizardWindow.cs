using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Catalogue;

namespace PcmSuite.Tuner.UI.Views;

/// <summary>
/// Builds a BIN from a segment library on disk. The work (reading the library, suggesting the other segments, placing and checking) is
/// PcmTuner's <see cref="BinWizardViewModel"/>; this window only asks the questions in order and shows what the checks said. The result is
/// saved as a new file and nothing else is touched.
/// </summary>
public sealed class BinWizardWindow : Window
{
    private readonly BinWizardViewModel _model;
    private readonly Action<string> _rememberFolder;

    public BinWizardWindow() : this(null!, _ => { }) { }

    public BinWizardWindow(BinWizardViewModel model, Action<string> rememberFolder)
    {
        _model = model;
        _rememberFolder = rememberFolder;
        Title = "Build a BIN from a Segment Library";
        Width = 820; Height = 780; MinWidth = 640; MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this[!BackgroundProperty] = this.GetResourceObservable("ShellGradientBrush").ToBinding();
        if (model is null) return;
        DataContext = model;

        var heading = new TextBlock { Text = "BUILD A BIN FROM A SEGMENT LIBRARY", FontSize = 16, FontWeight = FontWeight.ExtraBold };
        heading[!TextBlock.ForegroundProperty] = this.GetResourceObservable("AccentBrightBrush").ToBinding();

        var chooseFolder = new Button { Content = "CHOOSE LIBRARY FOLDER..." };
        chooseFolder.Click += async (_, _) => await ChooseFolderAsync();
        var online = new Button { Content = "USE THE ONLINE CATALOGUE", IsVisible = model.CanUseOnline };
        online.Click += async (_, _) => await _model.LoadOnlineAsync();
        Closing += (_, _) => _model.Cancel();

        var os = new ComboBox { MinWidth = 420, ItemTemplate = new FuncDataTemplate<LibraryOsEntry>((o, _) =>
            new TextBlock { Text = o is null ? "" : $"{o.OsId}   {string.Join("/", o.Families)}   {o.Rating} ({o.StockReads} stock read{(o.StockReads == 1 ? "" : "s")})" }) };
        os.Bind(ItemsControl.ItemsSourceProperty, new Binding("Oses"));
        os.Bind(SelectingItemsControl.SelectedItemProperty, new Binding("SelectedOs") { Mode = BindingMode.TwoWay });

        var engine = Choice("EngineOptions", "SelectedEngine");
        var transmission = Choice("TransmissionOptions", "SelectedTransmission");

        var others = new ItemsControl { ItemTemplate = new FuncDataTemplate<WizardKindRow>((r, _) => OtherRow(r)) };
        others.Bind(ItemsControl.ItemsSourceProperty, new Binding("Others"));

        var chooseBase = new Button { Content = "CHOOSE YOUR OWN READ..." };
        chooseBase.Click += async (_, _) => await ChooseBaseAsync();

        var build = new Button { Content = "BUILD AND CHECK" };
        build.Bind(IsEnabledProperty, new Binding("CanBuild"));
        build.Click += async (_, _) => await _model.BuildAsync();
        var save = new Button { Content = "SAVE AS A NEW FILE..." };
        save.Bind(IsEnabledProperty, new Binding("CanSave"));
        save.Click += async (_, _) => await SaveAsync();

        var result = Label("Result"); result.FontFamily = new FontFamily("Consolas,Menlo,monospace"); result.FontSize = 12;

        var body = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 8, 0), Children =
        {
            Note("Builds a BIN from library segments and your own read of the PCM. Your read keeps its identity (VIN and the car's own data) and every byte around the segments; only the segments you choose are replaced. Nothing is written until you save, and the result is always a new file."),
            Step("1. The library"),
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { chooseFolder, online, Label("LibraryPath") } },
            Step("2. The operating system"),
            os, Warn("OsNote"),
            Step("3. The engine and the transmission"),
            Caption("Engine"), engine, Caption("Transmission"), transmission, Note2("TogetherNote"),
            Step("4. The other segments (suggested from real stock reads; change any you know better)"),
            others,
            Step("5. Your own read of the PCM (the base)"),
            chooseBase, Label("BaseLine"),
            Step("6. Build, look at the checks, save"),
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { build, save } }, result,
        } };

        var status = Label("Status"); status.TextWrapping = TextWrapping.Wrap; status.VerticalAlignment = VerticalAlignment.Center;
        var close = new Button { Content = "CLOSE", Classes = { "ghost" } };
        close.Click += (_, _) => Close();
        var foot = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(close, Dock.Right);
        foot.Children.Add(close); foot.Children.Add(status);

        var dock = new DockPanel();
        DockPanel.SetDock(heading, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom);
        dock.Children.Add(heading); dock.Children.Add(foot);
        dock.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = body });
        Content = new Border { Margin = new Thickness(10), Padding = new Thickness(18), Classes = { "panel" }, Child = dock };
    }

    private static ComboBox Choice(string items, string selected)
    {
        var box = new ComboBox { MinWidth = 520 };
        box.Bind(ItemsControl.ItemsSourceProperty, new Binding(items));
        box.Bind(SelectingItemsControl.SelectedItemProperty, new Binding(selected) { Mode = BindingMode.TwoWay });
        return box;
    }

    private static Control OtherRow(WizardKindRow? row)
    {
        var box = new ComboBox { MinWidth = 520, ItemsSource = row?.Options };
        box.Bind(SelectingItemsControl.SelectedItemProperty, new Binding("Selected") { Mode = BindingMode.TwoWay });
        var name = new TextBlock { Text = row?.Kind, Width = 110, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold };
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 2), DataContext = row, Children = { name, box } };
    }

    private async Task ChooseFolderAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose the segment library folder (the one with index.json)", AllowMultiple = false });
        if (folders.Count == 1 && folders[0].TryGetLocalPath() is { } path)
        {
            _model.LoadLibrary(path);
            if (_model.Oses.Count > 0) _rememberFolder(path);
        }
    }

    private async Task ChooseBaseAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose your own read of the PCM", AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Calibration / BIN") { Patterns = new[] { "*.bin" } },
                new FilePickerFileType("All Files") { Patterns = new[] { "*" } },
            },
        });
        if (files.Count == 1 && files[0].TryGetLocalPath() is { } path) await _model.LoadBaseAsync(path);
    }

    private async Task SaveAsync()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save the built BIN as a new file",
            SuggestedFileName = $"built_{_model.SelectedOs?.OsId}.bin",
            DefaultExtension = "bin",
            FileTypeChoices = new[] { new FilePickerFileType("Calibration BIN") { Patterns = new[] { "*.bin" } } },
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        try { _model.SaveTo(path); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException) { _model.Status = ex.Message; }
    }

    private static TextBlock Label(string path)
    {
        var t = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        t.Bind(TextBlock.TextProperty, new Binding(path));
        return t;
    }

    private static TextBlock Warn(string path)
    {
        var t = Label(path); t.Foreground = Brushes.Orange; t.FontSize = 12;
        return t;
    }

    private static TextBlock Note2(string path)
    {
        var t = Label(path); t.Opacity = 0.85; t.FontSize = 12;
        return t;
    }

    private static TextBlock Step(string text) => new() { Text = text, FontWeight = FontWeight.Bold, Margin = new Thickness(0, 10, 0, 0) };

    private static TextBlock Caption(string text) => new() { Text = text, FontSize = 12, Opacity = 0.85 };

    private static TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.85, FontSize = 12 };
}
