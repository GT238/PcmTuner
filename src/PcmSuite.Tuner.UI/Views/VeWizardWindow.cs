using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PcmSuite.Tune;

namespace PcmSuite.Tuner.UI.Views;

/// <summary>
/// Suggests corrections for the open table from a log file written by the Logger. The work is PcmTuner's
/// <see cref="VeWizardViewModel"/>; this window only fills it in. Nothing changes until Apply, and the result is true when applied.
/// </summary>
public sealed class VeWizardWindow : Window
{
    private readonly VeWizardViewModel _model;

    public VeWizardWindow() : this(null!) { }

    public VeWizardWindow(VeWizardViewModel model)
    {
        _model = model;
        Title = "VE Wizard";
        Width = 760; Height = 820; MinWidth = 600; MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this[!BackgroundProperty] = this.GetResourceObservable("ShellGradientBrush").ToBinding();
        if (model is null) return;
        DataContext = model;

        var open = new Button { Content = "OPEN LOG..." };
        open.Click += async (_, _) => await OpenLogAsync();
        var logName = Label("LogName"); logName.FontWeight = FontWeight.SemiBold;

        var columns = new StackPanel { Spacing = 6, Children =
        {
            Row("Engine speed", Combo("Headings", "RpmIndex")),
            Row("Load (MAP)", Combo("Headings", "LoadIndex")),
            Row("Measurement", Combo("Headings", "ValueIndex")),
            Row("Second trim", Combo("HeadingsOptional", "TrimIndex")),
            Row("Measurement is", ModeBox()),
            Row("Other bank, short", Combo("HeadingsOptional", "OtherTrimIndex"), "IsTrimMode"),
            Row("Other bank, long", Combo("HeadingsOptional", "OtherLongTrimIndex"), "IsTrimMode"),
        } };

        var numbers = new WrapPanel { Children =
        {
            Spin("Target", "Target", 0.1m, 0, 100, "0.0##", "IsAfrMode"),
            Spin("Min samples per cell", "MinSamples", 1, 1, 1000, "0"),
            Spin("Max change %", "MaxChange", 1, 1, 50, "0"),
        } };

        var filters = new StackPanel { Spacing = 6, Children =
        {
            Note("A cold engine, a closed throttle (fuel cut), open loop, power enrichment and a moving throttle give readings that do not belong to the cell they landed in. Each rule works when its column is chosen; pick (none) to switch it off. After Calculate, the summary says how many samples each rule left out."),
            Row("Coolant", Combo("HeadingsOptional", "CoolantIndex")),
            Spin("   at least", "MinCoolant", 5, -100, 500, "0"),
            Row("Throttle", Combo("HeadingsOptional", "ThrottleIndex")),
            Spin("   moves under (% per s)", "MaxThrottleRate", 10, 1, 1000, "0"),
            Row("Fuel cut", Combo("HeadingsOptional", "InjectorIndex")),
            Row("Loop status", Combo("HeadingsOptional", "LoopIndex"), "IsTrimMode"),
            Row("Power enrichment", Combo("HeadingsOptional", "EnrichmentIndex"), "IsTrimMode"),
            Spin("Steady for (ms, 0 = off)", "SteadyMs", 100, 0, 10000, "0"),
            Spin("Wideband delay (ms, 0 = off)", "DelayMs", 50, 0, 3000, "0", "IsAfrMode"),
            Warn("This log has no readable elapsed times, so the throttle, steady and delay settings will not work.", "!HasTiming"),
        } };
        var expander = new Expander { Header = "Leave out samples that cannot be trusted", IsExpanded = true, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = filters };

        var rpmOnColumns = new CheckBox { Content = "RPM runs along the table's columns (the top row)" };
        rpmOnColumns.Bind(ToggleButton_IsChecked, new Binding("RpmOnColumns") { Mode = BindingMode.TwoWay });
        var calculate = new Button { Content = "CALCULATE" };
        calculate.Click += (_, _) => _model.Calculate();

        var results = new ItemsControl { ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<VeCellResult>((r, _) =>
            new StackPanel { Margin = new Thickness(0, 3), Children =
            {
                new TextBlock { Text = r?.Where, Classes = { "mono" } },
                new TextBlock { Text = $"{r?.Change}  {r?.Samples} samples", Classes = { "mono" }, Opacity = 0.85 },
            } }) };
        results.Bind(ItemsControl.ItemsSourceProperty, new Binding("Results"));

        var maf = Warn("", "HasMafWarning"); maf.Bind(TextBlock.TextProperty, new Binding("MafWarning"));
        var body = new StackPanel { Spacing = 10, Margin = new Thickness(0, 0, 8, 0), Children =
        {
            Note("Each logged sample is placed in the nearest cell using the table's own axes. A cell's correction is the average over its samples. Only meaningful for driving where this table actually sets the fuelling (for example speed-density, or MAF failure), so treat the result as a suggestion to review."),
            maf,
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { open, logName } },
            columns, numbers, expander, rpmOnColumns, calculate, results,
        } };

        var apply = new Button { Content = "APPLY TO TABLE" };
        apply.Bind(IsEnabledProperty, new Binding("HasResults"));
        apply.Click += (_, _) => Close(_model.Results.Count > 0);
        var close = new Button { Content = "CLOSE", Classes = { "ghost" } };
        close.Click += (_, _) => Close(false);
        var status = Label("Status"); status.TextWrapping = TextWrapping.Wrap; status.VerticalAlignment = VerticalAlignment.Center;
        var summary = Label("Summary"); summary.TextWrapping = TextWrapping.Wrap; summary.Foreground = Brushes.Orange;
        var buttons = new DockPanel { LastChildFill = true };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { close, apply } };
        DockPanel.SetDock(right, Dock.Right);
        buttons.Children.Add(right); buttons.Children.Add(status);
        var foot = new StackPanel { Spacing = 6, Margin = new Thickness(0, 10, 0, 0), Children = { summary, buttons } };

        var heading = new TextBlock { Text = "VE WIZARD - SUGGEST CORRECTIONS FROM A LOG", FontSize = 16, FontWeight = FontWeight.ExtraBold };
        heading[!TextBlock.ForegroundProperty] = this.GetResourceObservable("AccentBrightBrush").ToBinding();
        var table = new TextBlock { Text = "Table: " + _model.TableName, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 8) };
        var dock = new DockPanel();
        DockPanel.SetDock(heading, Dock.Top); DockPanel.SetDock(table, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom);
        dock.Children.Add(heading); dock.Children.Add(table); dock.Children.Add(foot);
        dock.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = body });
        Content = new Border { Margin = new Thickness(10), Padding = new Thickness(18), Classes = { "panel" }, Child = dock };
    }

    private static readonly AvaloniaProperty<bool?> ToggleButton_IsChecked = Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty;

    private async Task OpenLogAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a log file", AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Log files") { Patterns = new[] { "*.csv" } } },
        });
        if (files.Count == 1 && files[0].TryGetLocalPath() is { } path)
            await _model.LoadAsync(path);
    }

    // ---- builders ---------------------------------------------------------

    private static TextBlock Label(string path)
    {
        var t = new TextBlock();
        t.Bind(TextBlock.TextProperty, new Binding(path));
        return t;
    }

    private static TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.85, FontSize = 12 };

    private static TextBlock Warn(string text, string visiblePath)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.Parse("#E8A838")) };
        t.Bind(IsVisibleProperty, new Binding(visiblePath));
        return t;
    }

    private static ComboBox Combo(string items, string selected)
    {
        var c = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        c.Bind(ItemsControl.ItemsSourceProperty, new Binding(items));
        c.Bind(Avalonia.Controls.Primitives.SelectingItemsControl.SelectedIndexProperty, new Binding(selected) { Mode = BindingMode.TwoWay });
        return c;
    }

    private static ComboBox ModeBox()
    {
        var c = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        c.Items.Add(new ComboBoxItem { Content = "Air/fuel ratio or lambda (divided by the target)" });
        c.Items.Add(new ComboBoxItem { Content = "Fuel trim percent (added to the second trim, if chosen)" });
        c.Bind(Avalonia.Controls.Primitives.SelectingItemsControl.SelectedIndexProperty, new Binding("Mode") { Mode = BindingMode.TwoWay });
        return c;
    }

    private static Control Row(string label, Control field, string? visiblePath = null)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("150,*"), ColumnSpacing = 10 };
        g.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(field, 1);
        g.Children.Add(field);
        if (visiblePath != null) g.Bind(IsVisibleProperty, new Binding(visiblePath));
        return g;
    }

    private static Control Spin(string label, string path, decimal step, decimal min, decimal max, string format, string? visiblePath = null)
    {
        var box = new NumericUpDown { Increment = step, Minimum = min, Maximum = max, FormatString = format, MinWidth = 130 };
        box.Bind(NumericUpDown.ValueProperty, new Binding(path) { Mode = BindingMode.TwoWay });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 14, 6),
            Children = { new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }, box } };
        if (visiblePath != null) row.Bind(IsVisibleProperty, new Binding(visiblePath));
        return row;
    }
}
