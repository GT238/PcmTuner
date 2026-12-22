using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tuner.UI.Views;

/// <summary>
/// Copies calibration segments from another BIN into the open one. The work (reading the donor, comparing the operating
/// systems, listing the segments) is PcmTuner's <see cref="SegmentSwapViewModel"/>. A mismatch or a risky segment shows a
/// warning first and the copy needs a second, deliberate click. The result is true when the user confirmed the copy.
/// </summary>
public sealed class SegmentSwapWindow : Window
{
    private readonly SegmentSwapViewModel _model;
    private readonly TextBlock _warning = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold, IsVisible = false };
    private readonly Button _copy = new() { Content = "COPY INTO OPEN BIN" };
    private bool _confirming;

    public SegmentSwapWindow() : this(null!) { }

    public SegmentSwapWindow(SegmentSwapViewModel model)
    {
        _model = model;
        Title = "Copy Segments from Another BIN";
        Width = 760; Height = 700; MinWidth = 600; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this[!BackgroundProperty] = this.GetResourceObservable("ShellGradientBrush").ToBinding();
        if (model is null) return;
        DataContext = model;

        var heading = new TextBlock { Text = "COPY SEGMENTS FROM ANOTHER BIN", FontSize = 16, FontWeight = FontWeight.ExtraBold };
        heading[!TextBlock.ForegroundProperty] = this.GetResourceObservable("AccentBrightBrush").ToBinding();

        var choose = new Button { Content = "CHOOSE DONOR BIN..." };
        choose.Click += async (_, _) => await ChooseDonorAsync();
        var diff = new Button { Content = "TICK THE DIFFERING ONES" };
        diff.Bind(IsEnabledProperty, new Binding("HasSegments"));
        diff.Click += (_, _) => { _model.SelectDifferent(); ResetConfirm(); };
        var none = new Button { Content = "CLEAR", Classes = { "ghost" } };
        none.Bind(IsEnabledProperty, new Binding("HasSegments"));
        none.Click += (_, _) => { _model.SelectNone(); ResetConfirm(); };

        var osVerdict = Label("OsVerdict"); osVerdict.FontWeight = FontWeight.SemiBold; osVerdict.TextWrapping = TextWrapping.Wrap;
        var list = new ItemsControl { ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<SegmentInfo>((s, _) => Row(s)) };
        list.Bind(ItemsControl.ItemsSourceProperty, new Binding("Segments"));

        var body = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 8, 0), Children =
        {
            Note("Copies whole segments from a second BIN of the same type into the open one, in memory. Nothing is written to a file until you Save, and Undo Segment Copy takes it back."),
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { choose, diff, none } },
            DonorLine(),
            Label("OsLine"), osVerdict, list,
        } };

        var preview = Label("Preview"); preview.TextWrapping = TextWrapping.Wrap; preview.Foreground = Brushes.Orange;
        var status = Label("Status"); status.TextWrapping = TextWrapping.Wrap; status.VerticalAlignment = VerticalAlignment.Center;
        _warning.Foreground = Brushes.OrangeRed;
        _copy.Bind(IsEnabledProperty, new Binding("HasSegments"));
        _copy.Click += (_, _) => OnCopy();
        var close = new Button { Content = "CLOSE", Classes = { "ghost" } };
        close.Click += (_, _) => Close(false);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { close, _copy } };
        var buttons = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(right, Dock.Right);
        buttons.Children.Add(right); buttons.Children.Add(status);
        var foot = new StackPanel { Spacing = 6, Margin = new Thickness(0, 10, 0, 0), Children = { _warning, preview, buttons } };

        var dock = new DockPanel();
        DockPanel.SetDock(heading, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom);
        dock.Children.Add(heading); dock.Children.Add(foot);
        dock.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = body });
        Content = new Border { Margin = new Thickness(10), Padding = new Thickness(18), Classes = { "panel" }, Child = dock };
    }

    private void ResetConfirm()
    {
        _confirming = false;
        _warning.IsVisible = false;
        _copy.Content = "COPY INTO OPEN BIN";
    }

    private void OnCopy()
    {
        if (_model.Selected.Count == 0) { _model.Status = "Tick at least one segment first."; return; }
        if (!_confirming && _model.Review() is { } review)
        {
            _confirming = true;
            _warning.Text = review.Title.ToUpperInvariant() + "\n" + review.Message;
            _warning.IsVisible = true;
            _copy.Content = "COPY ANYWAY";
            return;
        }
        Close(true);
    }

    private async Task ChooseDonorAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose the donor BIN", AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Calibration / BIN") { Patterns = new[] { "*.bin", "*.hpt", "*.tun", "*.ctz", "*.efi" } },
                new FilePickerFileType("All Files") { Patterns = new[] { "*" } },
            },
        });
        if (files.Count == 1 && files[0].TryGetLocalPath() is { } path)
        {
            await _model.LoadDonorAsync(path);
            ResetConfirm();
        }
    }

    private Control Row(SegmentInfo? s)
    {
        var check = new CheckBox { VerticalAlignment = VerticalAlignment.Top };
        check.Bind(Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding("IsSelected") { Mode = BindingMode.TwoWay });
        check.Bind(IsEnabledProperty, new Binding("CanSwap"));
        check.IsCheckedChanged += (_, _) => ResetConfirm();
        var title = new TextBlock { Text = s?.Name + (s?.IsDifferent == true ? "   (differs)" : ""), FontWeight = FontWeight.SemiBold };
        var detail = new TextBlock { Text = $"0x{s?.StartAddress:X} - 0x{s?.EndAddress:X}   checksum {s?.TargetChecksum} -> {s?.DonorChecksum}", Classes = { "mono" }, FontSize = 12, Opacity = 0.85 };
        var note = new TextBlock { Text = s?.Note, TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.85 };
        if (s?.IsRisky == true) note.Foreground = Brushes.Orange;
        return new Border { BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = Brushes.Gray, Padding = new Thickness(2, 6), Child = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            Children = { check, new StackPanel { Spacing = 2, Children = { title, detail, note } } },
        }, DataContext = s };
    }

    private static TextBlock Label(string path)
    {
        var t = new TextBlock();
        t.Bind(TextBlock.TextProperty, new Binding(path));
        return t;
    }

    private static TextBlock DonorLine()
    {
        var t = new TextBlock { TextWrapping = TextWrapping.Wrap };
        t.Inlines!.Add(new Avalonia.Controls.Documents.Run("Donor: "));
        t.Inlines.Add(Run("DonorName"));
        return t;
    }

    private static Avalonia.Controls.Documents.Run Run(string path)
    {
        var r = new Avalonia.Controls.Documents.Run { FontWeight = FontWeight.SemiBold };
        r.Bind(Avalonia.Controls.Documents.Run.TextProperty, new Binding(path));
        return r;
    }

    private static TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.85, FontSize = 12 };
}
