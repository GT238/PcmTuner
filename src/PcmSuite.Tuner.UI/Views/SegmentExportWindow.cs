using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PcmSuite.Tune;

namespace PcmSuite.Tuner.UI.Views;

/// <summary>Saves chosen calibration segments of the open BIN as small files, each with a sidecar saying where it came from. The work is PcmTuner's <see cref="SegmentExportViewModel"/>.</summary>
public sealed class SegmentExportWindow : Window
{
    private readonly SegmentExportViewModel _model;

    public SegmentExportWindow() : this(null!) { }

    public SegmentExportWindow(SegmentExportViewModel model)
    {
        _model = model;
        Title = "Save Segments to Files";
        Width = 680; Height = 640; MinWidth = 520; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this[!BackgroundProperty] = this.GetResourceObservable("ShellGradientBrush").ToBinding();
        if (model is null) return;
        DataContext = model;

        var heading = new TextBlock { Text = "SAVE SEGMENTS TO FILES - " + model.BinName, FontSize = 16, FontWeight = FontWeight.ExtraBold };
        heading[!TextBlock.ForegroundProperty] = this.GetResourceObservable("AccentBrightBrush").ToBinding();

        var all = new Button { Content = "TICK ALL" }; all.Click += (_, _) => { _model.SelectAll(); Refresh(); };
        var none = new Button { Content = "CLEAR", Classes = { "ghost" } }; none.Click += (_, _) => { _model.SelectNone(); Refresh(); };
        var selection = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Name = "SelectionText", Text = _model.Selection };
        _selection = selection;

        var list = new ItemsControl { ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<SegmentExportRow>((r, _) =>
        {
            var check = new CheckBox { Content = r?.Name, FontWeight = FontWeight.SemiBold, DataContext = r };
            check.Bind(Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding("IsSelected") { Mode = BindingMode.TwoWay });
            check.IsCheckedChanged += (_, _) => Refresh();
            return new StackPanel { Margin = new Thickness(0, 4), Children =
            {
                check,
                new TextBlock { Text = r?.Detail + "   " + r?.SizeText, FontSize = 12, Opacity = 0.85, Margin = new Thickness(28, 0, 0, 0), TextWrapping = TextWrapping.Wrap },
            } };
        }) };
        list.Bind(ItemsControl.ItemsSourceProperty, new Binding("Segments"));

        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        status.Bind(TextBlock.TextProperty, new Binding("Status"));
        var save = new Button { Content = "SAVE TICKED..." };
        save.Click += async (_, _) => await SaveAsync();
        var close = new Button { Content = "CLOSE", Classes = { "ghost" } };
        close.Click += (_, _) => Close();
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { close, save } };
        var buttons = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(right, Dock.Right);
        buttons.Children.Add(right); buttons.Children.Add(status);

        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8), Children = { all, none, selection } };
        var dock = new DockPanel();
        DockPanel.SetDock(heading, Dock.Top); DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(buttons, Dock.Bottom);
        dock.Children.Add(heading); dock.Children.Add(top); dock.Children.Add(buttons);
        dock.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = list });
        Content = new Border { Margin = new Thickness(10), Padding = new Thickness(18), Classes = { "panel" }, Child = dock };
    }

    private readonly TextBlock? _selection;

    private void Refresh() { if (_selection != null) _selection.Text = _model.Selection; }

    private async Task SaveAsync()
    {
        if (_model.SelectedCount == 0) { _model.Status = "Tick at least one segment first."; return; }
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose the folder for the segment files", AllowMultiple = false });
        if (folders.Count == 1 && folders[0].TryGetLocalPath() is { } folder)
            await _model.SaveAsync(folder);
    }
}
