using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PcmSuite.Tune;

namespace PcmSuite.Tuner.UI.Views;

/// <summary>
/// Chooses a change to make to every definition at once: the sign, the byte order, or a shift of every address
/// (for example to move an XDF to a variant whose tables sit a fixed distance away). The result is the options, or null.
/// </summary>
public sealed class BulkEditWindow : Window
{
    private readonly CheckBox _changeSign = new() { Content = "Change the sign of every value" };
    private readonly ComboBox _sign = new();
    private readonly CheckBox _changeOrder = new() { Content = "Change the byte order of every value and stored heading" };
    private readonly ComboBox _order = new();
    private readonly CheckBox _changeAddress = new() { Content = "Move every address by a fixed distance" };
    private readonly TextBox _offset = new() { Text = "0", Width = 140 };
    private readonly TextBlock _problem = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.IndianRed };

    public BulkEditWindow()
    {
        Title = "Bulk Edit Definition";
        Width = 560; Height = 480; MinWidth = 440; MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this[!BackgroundProperty] = this.GetResourceObservable("ShellGradientBrush").ToBinding();

        _sign.Items.Add(new ComboBoxItem { Content = "All signed" });
        _sign.Items.Add(new ComboBoxItem { Content = "All unsigned" });
        _sign.SelectedIndex = 1;
        _order.Items.Add(new ComboBoxItem { Content = "High byte first" });
        _order.Items.Add(new ComboBoxItem { Content = "Low byte first" });
        _order.SelectedIndex = 0;
        _offset.Classes.Add("mono");

        var heading = new TextBlock { Text = "BULK EDIT DEFINITION", FontSize = 16, FontWeight = FontWeight.ExtraBold };
        heading[!TextBlock.ForegroundProperty] = this.GetResourceObservable("AccentBrightBrush").ToBinding();

        var card = new Border { Child = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                _changeSign, _sign,
                _changeOrder, _order,
                _changeAddress,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children =
                {
                    new TextBlock { Text = "Move by (bytes, + or -, 0x for hex)", VerticalAlignment = VerticalAlignment.Center }, _offset } },
                new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap, FontSize = 11, Opacity = 0.7,
                    Text = "This changes the definitions in this session only. The BIN and the XDF file are not touched. Use Undo Definition Change to take it back, " +
                           "Save Edits into XDF File to write it into a copy of the XDF, or Save as My Definition to keep it in your XDF folder."
                }
            }
        } };
        card.Classes.Add("card");

        var apply = new Button { Content = "APPLY" };
        var cancel = new Button { Content = "CANCEL", Classes = { "ghost" } };
        apply.Click += (_, _) => OnApply();
        cancel.Click += (_, _) => Close(null);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, apply } };

        var foot = new StackPanel { Spacing = 8, Margin = new Thickness(0, 10, 0, 0), Children = { _problem, buttons } };
        var dock = new DockPanel();
        DockPanel.SetDock(heading, Dock.Top); heading.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(foot, Dock.Bottom);
        dock.Children.Add(heading);
        dock.Children.Add(foot);
        dock.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = card });
        Content = new Border { Margin = new Thickness(10), Padding = new Thickness(18), Classes = { "panel" }, Child = dock };
    }

    private void OnApply()
    {
        var offset = 0;
        if (_changeAddress.IsChecked == true && !TryParseOffset(_offset.Text, out offset))
        {
            _problem.Text = "The distance must be a whole number such as 16, -32 or 0x20.";
            return;
        }
        var options = new BulkEditOptions(
            _changeSign.IsChecked == true, _sign.SelectedIndex == 0,
            _changeOrder.IsChecked == true, _order.SelectedIndex == 1,
            _changeAddress.IsChecked == true, offset);
        if (options.IsEmpty)
        {
            _problem.Text = "Tick at least one change first.";
            return;
        }
        Close(options);
    }

    private static bool TryParseOffset(string? text, out int value)
    {
        value = 0;
        var t = (text ?? "").Trim().Replace(" ", "");
        if (t.Length == 0) return false;
        var negative = t.StartsWith('-');
        t = t.TrimStart('+', '-');
        var ok = t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? int.TryParse(t[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value)
            : int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        if (negative) value = -value;
        return ok;
    }
}
