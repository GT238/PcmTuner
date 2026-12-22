using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace PcmSuite.Tuner.UI.Views;

/// <summary>A read-only hex view of the open BIN: 16 bytes a line, with the address and the text, and a box to jump to an address.</summary>
public sealed class HexWindow : Window
{
    private const int Width16 = 16;
    private readonly ListBox _list = new() { FontSize = 12 };
    private readonly TextBox _goto = new() { Width = 130, Watermark = "address (hex)" };
    private readonly TextBlock _problem = new() { Foreground = Brushes.IndianRed, VerticalAlignment = VerticalAlignment.Center };
    private readonly int _length;

    public HexWindow() : this(Array.Empty<byte>(), "", null, null) { }

    public HexWindow(byte[] bytes, string fileName, uint? tableAddress, string? tableName)
    {
        _length = bytes.Length;
        Title = "Hex View - " + fileName;
        Width = 880; Height = 720; MinWidth = 640; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this[!BackgroundProperty] = this.GetResourceObservable("ShellGradientBrush").ToBinding();

        var lines = new List<string>((bytes.Length + Width16 - 1) / Width16);
        var hex = new StringBuilder();
        var text = new StringBuilder();
        for (var offset = 0; offset < bytes.Length; offset += Width16)
        {
            hex.Clear(); text.Clear();
            for (var i = 0; i < Width16; i++)
            {
                if (offset + i < bytes.Length)
                {
                    var b = bytes[offset + i];
                    hex.Append(b.ToString("X2")).Append(i == 7 ? "  " : " ");
                    text.Append(b is >= 32 and <= 126 ? (char)b : '.');
                }
                else hex.Append(i == 7 ? "    " : "   ");
            }
            lines.Add($"{offset:X8}  {hex} |{text}|");
        }
        _list.Classes.Add("mono");
        _list.Styles.Add(new Avalonia.Styling.Style(x => Avalonia.Styling.Selectors.OfType<ListBoxItem>(x))
        {
            Setters = { new Avalonia.Styling.Setter(PaddingProperty, new Thickness(4, 0)), new Avalonia.Styling.Setter(MinHeightProperty, 0.0) }
        });
        _list.ItemsSource = lines;

        var go = new Button { Content = "GO" };
        go.Click += (_, _) => GoTo();
        _goto.KeyDown += (_, e) => { if (e.Key == Key.Enter) GoTo(); };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 8) };
        bar.Children.Add(new TextBlock { Text = "Go to", VerticalAlignment = VerticalAlignment.Center });
        bar.Children.Add(_goto);
        bar.Children.Add(go);
        if (tableAddress is { } addr)
        {
            var table = new Button { Content = "SELECTED TABLE", Classes = { "ghost" } };
            ToolTip.SetTip(table, tableName + " at 0x" + addr.ToString("X"));
            table.Click += (_, _) => Jump((int)addr);
            bar.Children.Add(table);
        }
        bar.Children.Add(_problem);
        bar.Children.Add(new TextBlock { Text = $"{_length:N0} bytes", VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 });

        var heading = new TextBlock { Text = "HEX VIEW", FontSize = 16, FontWeight = FontWeight.ExtraBold };
        heading[!TextBlock.ForegroundProperty] = this.GetResourceObservable("AccentBrightBrush").ToBinding();
        var dock = new DockPanel();
        DockPanel.SetDock(heading, Dock.Top); heading.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(bar, Dock.Top);
        dock.Children.Add(heading);
        dock.Children.Add(bar);
        dock.Children.Add(_list);
        Content = new Border { Margin = new Thickness(10), Padding = new Thickness(18), Classes = { "panel" }, Child = dock };
        if (tableAddress is { } start) Opened += (_, _) => Jump((int)start);
    }

    private void GoTo()
    {
        var t = (_goto.Text ?? "").Trim();
        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) t = t[2..];
        if (!int.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var address) || address < 0 || address >= _length)
        {
            _problem.Text = $"Enter a hex address from 0 to {Math.Max(0, _length - 1):X}.";
            return;
        }
        Jump(address);
    }

    private void Jump(int address)
    {
        _problem.Text = "";
        var index = Math.Clamp(address / Width16, 0, Math.Max(0, (_list.ItemCount) - 1));
        _list.SelectedIndex = index;
        _list.ScrollIntoView(index);
    }
}
