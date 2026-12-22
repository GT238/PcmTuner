using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tuner.UI.Views;

/// <summary>
/// Edits one table's definition (name, address, size, sign, byte order, units, decimals, equation and its headings).
/// The checks are PcmTuner's <see cref="DefinitionDraft"/>; the window only fills it in and shows what is wrong.
/// The result is the new definition, or null when cancelled. Nothing is written to the BIN or the XDF here.
/// </summary>
public sealed class DefinitionEditorWindow : Window
{
    private readonly DefinitionDraft _draft;
    private readonly byte[] _bin;
    private readonly IReadOnlyList<TableDefinition> _others;
    private readonly TextBlock _problems = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _apply = new() { Content = "APPLY" };
    private bool _warned;
    private readonly TextBlock _preview = new() { FontFamily = new FontFamily("Consolas, Cascadia Mono, monospace"), FontSize = 12 };

    private readonly TextBox _name, _category, _subCategory, _description, _address, _rows, _columns, _units, _decimals, _equation, _mask;
    private readonly ComboBox _bits;
    private readonly CheckBox _signed, _little;
    private readonly AxisFields _x, _y;

    public DefinitionEditorWindow() : this(new DefinitionDraft(), Array.Empty<byte>(), Array.Empty<TableDefinition>()) { }

    public DefinitionEditorWindow(DefinitionDraft draft, byte[] bin, IReadOnlyList<TableDefinition> others)
    {
        _draft = draft;
        _bin = bin;
        _others = others;
        Title = "Edit Table Definition";
        Width = 640; Height = 760; MinWidth = 520; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this[!BackgroundProperty] = this.GetResourceObservable("ShellGradientBrush").ToBinding();

        _name = Text(draft.Name); _category = Text(draft.Category); _subCategory = Text(draft.SubCategory);
        _description = Text(draft.Description); _description.AcceptsReturn = true; _description.Height = 64; _description.TextWrapping = TextWrapping.Wrap;
        _address = Text(draft.Address, mono: true); _rows = Text(draft.Rows); _columns = Text(draft.Columns);
        _units = Text(draft.Units); _decimals = Text(draft.Decimals); _equation = Text(draft.Equation, mono: true); _mask = Text(draft.Mask, mono: true);
        _bits = Bits(draft.ElementBits);
        _signed = new CheckBox { Content = "Signed", IsChecked = draft.IsSigned };
        _little = new CheckBox { Content = "Low byte first", IsChecked = draft.IsLittleEndian };
        _x = new AxisFields(draft.X);
        _y = new AxisFields(draft.Y);

        foreach (var box in new[] { _address, _rows, _columns, _units, _decimals, _equation, _mask })
            box.TextChanged += (_, _) => UpdatePreview();
        _bits.SelectionChanged += (_, _) => UpdatePreview();
        _signed.IsCheckedChanged += (_, _) => UpdatePreview();
        _little.IsCheckedChanged += (_, _) => UpdatePreview();

        var table = Card("TABLE",
            Row("Name", _name), Row("Category", _category), Row("Sub-category", _subCategory), Row("Description", _description));
        var layoutRows = new List<Control>
        {
            Row("Address (hex)", _address),
            Pair("Rows", _rows, "Columns", _columns),
            Pair("Value size (bits)", _bits, "", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Children = { _signed, _little } }),
            Note("The sign and byte order apply to every value of this table."),
        };
        if (draft.HasSpecialLayout)
            layoutRows.Add(Note("This table keeps each row at its own address or uses a stride. Those parts are carried over unchanged."));
        var layout = Card("WHERE THE VALUES ARE", layoutRows.ToArray());
        var scaling = Card("HOW THE VALUES ARE SHOWN",
            Row("Units", _units), Row("Decimals", _decimals), Row("Equation (X = stored number)", _equation),
            Row("Flag mask (hex, a single on/off flag only)", _mask));

        _apply.Click += (_, _) => OnApply();
        var cancel = new Button { Content = "CANCEL", Classes = { "ghost" } };
        cancel.Click += (_, _) => Close(null);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, _apply } };
        var body = new StackPanel
        {
            Spacing = 12, Margin = new Thickness(0, 0, 8, 0),
            Children = { table, layout, scaling, Card("COLUMN HEADINGS (ACROSS)", _x.Panel), Card("ROW HEADINGS (DOWN)", _y.Panel) }
        };
        var heading = new TextBlock { Text = "EDIT TABLE DEFINITION", FontSize = 16, FontWeight = FontWeight.ExtraBold };
        heading[!TextBlock.ForegroundProperty] = this.GetResourceObservable("AccentBrightBrush").ToBinding();
        var foot = new StackPanel { Spacing = 8, Margin = new Thickness(0, 10, 0, 0), Children = { _problems, buttons } };
        var dock = new DockPanel();
        var previewCard = Card("PREVIEW (VALUES AS THEY WILL SHOW, FROM THE OPEN BIN)", _preview);
        previewCard.Margin = new Thickness(0, 0, 0, 10);
        DockPanel.SetDock(previewCard, Dock.Top);
        DockPanel.SetDock(heading, Dock.Top); heading.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(foot, Dock.Bottom);
        dock.Children.Add(heading);
        dock.Children.Add(previewCard);
        dock.Children.Add(foot);
        dock.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = body });
        var frame = new Border { Margin = new Thickness(10), Padding = new Thickness(18), Classes = { "panel" }, Child = dock };
        Content = frame;
        UpdatePreview();
    }

    private void Collect()
    {
        _draft.Name = _name.Text ?? ""; _draft.Category = _category.Text ?? ""; _draft.SubCategory = _subCategory.Text ?? "";
        _draft.Description = _description.Text ?? ""; _draft.Address = _address.Text ?? "";
        _draft.Rows = _rows.Text ?? ""; _draft.Columns = _columns.Text ?? "";
        _draft.ElementBits = int.TryParse((_bits.SelectedItem as ComboBoxItem)?.Content as string, out var b) ? b : 16;
        _draft.IsSigned = _signed.IsChecked == true; _draft.IsLittleEndian = _little.IsChecked == true;
        _draft.Units = _units.Text ?? ""; _draft.Decimals = _decimals.Text ?? ""; _draft.Equation = _equation.Text ?? "";
        _draft.Mask = _mask.Text ?? "";
        _x.WriteTo(_draft.X); _y.WriteTo(_draft.Y);
    }

    /// <summary>Shows the first values of the table as the entries now stand, or the first thing that is wrong.</summary>
    private void UpdatePreview()
    {
        Collect();
        if (!_draft.TryBuild(_bin, _others, out var t, out var errors, out _) || t is null)
        {
            _preview.Foreground = Brushes.IndianRed;
            _preview.Text = errors.Count > 0 ? errors[0] : "Not a valid definition yet.";
            return;
        }
        const int maxRows = 6, maxCols = 8;
        var rows = Math.Min(t.Rows, maxRows); var cols = Math.Min(t.Columns, maxCols);
        var cells = new string[rows, cols];
        var width = 4;
        for (var r = 0; r < rows; r++)
            for (var c = 0; c < cols; c++)
            {
                string text;
                try { text = t.FormatValue(t.GetScaledValue(_bin, r, c)); } catch { text = "?"; }
                cells[r, c] = text; width = Math.Max(width, text.Length);
            }
        var sb = new System.Text.StringBuilder();
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++) sb.Append(cells[r, c].PadLeft(width + 1));
            sb.AppendLine();
        }
        sb.Append(string.IsNullOrWhiteSpace(t.ZUnits) ? "(no units)" : t.ZUnits)
          .Append($"   {t.Rows} x {t.Columns}");
        if (t.Rows > rows || t.Columns > cols) sb.Append("   (first values only)");
        _preview.ClearValue(TextBlock.ForegroundProperty);
        _preview.Text = sb.ToString();
    }

    private void OnApply()
    {
        Collect();

        if (!_draft.TryBuild(_bin, _others, out var built, out var errors, out var warnings) || built is null)
        {
            Show(Brushes.IndianRed, "Fix this first:\n" + string.Join("\n", errors.Select(e => "• " + e)));
            _warned = false;
            _apply.Content = "APPLY";
            return;
        }
        if (warnings.Count > 0 && !_warned)
        {
            _warned = true;
            Show(Brushes.Orange, "Worth a look:\n" + string.Join("\n", warnings.Select(w => "• " + w)) + "\nPress APPLY ANYWAY to use it as it is.");
            _apply.Content = "APPLY ANYWAY";
            return;
        }
        Close(built);
    }

    private void Show(IBrush brush, string text)
    {
        _problems.Foreground = brush;
        _problems.Text = text;
    }

    // ---- small builders -------------------------------------------------

    private static TextBox Text(string value, bool mono = false)
    {
        var box = new TextBox { Text = value };
        if (mono) box.Classes.Add("mono");
        return box;
    }

    private static ComboBox Bits(int current)
    {
        var box = new ComboBox { Width = 90 };
        foreach (var v in new[] { 8, 16, 32 }) box.Items.Add(new ComboBoxItem { Content = v.ToString() });
        box.SelectedIndex = current == 8 ? 0 : current == 32 ? 2 : 1;
        return box;
    }

    private static StackPanel Row(string label, Control field) =>
        new() { Spacing = 3, Children = { new TextBlock { Text = label, FontSize = 12, Opacity = 0.8 }, field } };

    private static Grid Pair(string a, Control fa, string b, Control fb)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*") };
        var left = Row(a, fa);
        var right = b.Length > 0 ? Row(b, fb) : new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Children = { fb } };
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    private static TextBlock Note(string text) =>
        new() { Text = text, FontSize = 11, TextWrapping = TextWrapping.Wrap, Opacity = 0.7 };

    private static Border Card(string title, params Control[] children)
    {
        var inner = new StackPanel { Spacing = 8 };
        var heading = new TextBlock { Text = title };
        heading.Classes.Add("micro-label");
        inner.Children.Add(heading);
        foreach (var c in children) inner.Children.Add(c);
        var card = new Border { Child = inner };
        card.Classes.Add("card");
        return card;
    }

    /// <summary>The headings (across or down) of one table: not known, typed in, or read from the BIN.</summary>
    private sealed class AxisFields
    {
        private readonly ComboBox _mode = new();
        private readonly TextBox _units, _labels, _address, _decimals, _equation;
        private readonly ComboBox _bits;
        private readonly CheckBox _signed, _little;
        private readonly StackPanel _typed, _stored;
        public StackPanel Panel { get; } = new() { Spacing = 8 };

        public AxisFields(AxisDraft a)
        {
            foreach (var t in new[] { "Not known (shown as 1, 2, 3...)", "Typed values", "Read from the BIN" })
                _mode.Items.Add(new ComboBoxItem { Content = t });
            _mode.SelectedIndex = (int)a.Mode;
            _units = Text(a.Units);
            _labels = Text(a.Labels); _labels.AcceptsReturn = true; _labels.TextWrapping = TextWrapping.Wrap; _labels.Height = 56;
            _address = Text(a.Address, mono: true); _decimals = Text(a.Decimals); _equation = Text(a.Equation, mono: true);
            _bits = Bits(a.Bits);
            _signed = new CheckBox { Content = "Signed", IsChecked = a.IsSigned };
            _little = new CheckBox { Content = "Low byte first", IsChecked = a.IsLittleEndian };
            _typed = new StackPanel { Spacing = 6, Children = { Row("Headings, separated by commas or spaces", _labels) } };
            _stored = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    Row("Address of the first heading (hex)", _address),
                    Pair("Size (bits)", _bits, "", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Children = { _signed, _little } }),
                    Row("Equation", _equation), Row("Decimals", _decimals),
                }
            };
            Panel.Children.Add(Row("How the headings are known", _mode));
            Panel.Children.Add(Row("Units", _units));
            Panel.Children.Add(_typed);
            Panel.Children.Add(_stored);
            _mode.SelectionChanged += (_, _) => Update();
            Update();
        }

        private void Update()
        {
            _typed.IsVisible = _mode.SelectedIndex == (int)AxisMode.Labels;
            _stored.IsVisible = _mode.SelectedIndex == (int)AxisMode.FromBin;
        }

        public void WriteTo(AxisDraft a)
        {
            a.Mode = (AxisMode)Math.Max(0, _mode.SelectedIndex);
            a.Units = _units.Text ?? ""; a.Labels = _labels.Text ?? ""; a.Address = _address.Text ?? "";
            a.Bits = int.TryParse((_bits.SelectedItem as ComboBoxItem)?.Content as string, out var b) ? b : 16;
            a.IsSigned = _signed.IsChecked == true; a.IsLittleEndian = _little.IsChecked == true;
            a.Equation = _equation.Text ?? "X"; a.Decimals = _decimals.Text ?? "0";
        }
    }
}
