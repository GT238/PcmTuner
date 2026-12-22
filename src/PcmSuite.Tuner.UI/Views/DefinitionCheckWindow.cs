using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PcmSuite.Tune;

namespace PcmSuite.Tuner.UI.Views;

/// <summary>
/// Shows what the check of the definition against the BIN's own code found: which tables the code confirms, and which it puts somewhere else.
/// The result is true when the person chose to move the tables the code puts elsewhere (the window itself changes nothing).
/// </summary>
public sealed class DefinitionCheckWindow : Window
{
    public DefinitionCheckWindow() : this(new DefinitionCheckResult()) { }

    public DefinitionCheckWindow(DefinitionCheckResult result)
    {
        Title = "Check Definition Against BIN";
        Width = 760; Height = 640; MinWidth = 520; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this[!BackgroundProperty] = this.GetResourceObservable("ShellGradientBrush").ToBinding();

        var heading = new TextBlock { Text = "CHECK DEFINITION AGAINST BIN", FontSize = 16, FontWeight = FontWeight.ExtraBold };
        heading[!TextBlock.ForegroundProperty] = this.GetResourceObservable("AccentBrightBrush").ToBinding();

        var summary = new TextBlock { Text = DefinitionCheck.Summary(result), TextWrapping = TextWrapping.Wrap };

        var text = new StringBuilder();
        if (result.Moved.Count > 0)
        {
            text.AppendLine($"THE CODE PUTS THESE SOMEWHERE ELSE ({result.Moved.Count:N0})");
            text.AppendLine("name: where the definition has it  ->  where the code says");
            text.AppendLine();
            foreach (var m in result.Moved.Take(400))
                text.AppendLine(m.AxesOnly
                    ? $"{m.Table.Name}: values agree; the headings stored in the BIN are elsewhere"
                    : $"{m.Table.Name}: 0x{m.Table.Address:X} -> 0x{m.CodeAddress:X}  ({m.Delta:+#;-#;0} bytes)");
            if (result.Moved.Count > 400) text.AppendLine($"... and {result.Moved.Count - 400:N0} more");
            text.AppendLine();
        }
        if (result.Notes.Count > 0)
        {
            text.AppendLine($"WORTH A LOOK, NEVER CHANGED ({result.Notes.Count:N0})");
            foreach (var n in result.Notes.Take(200)) text.AppendLine("• " + n);
            if (result.Notes.Count > 200) text.AppendLine($"... and {result.Notes.Count - 200:N0} more");
            text.AppendLine();
        }
        if (result.Moved.Count == 0 && result.Notes.Count == 0)
            text.AppendLine("Nothing disagrees: every table the code speaks about is where the definition says.");

        var body = new TextBlock { Text = text.ToString(), TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        body.Classes.Add("mono");
        var card = new Border { Child = new StackPanel { Spacing = 10, Children = { summary, body } } };
        card.Classes.Add("card");

        var close = new Button { Content = "CLOSE", Classes = { "ghost" } };
        close.Click += (_, _) => Close(false);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(close);
        if (result.Moved.Count > 0)
        {
            var move = new Button { Content = $"MOVE {result.Moved.Count:N0} TABLE{(result.Moved.Count == 1 ? "" : "S")} TO WHERE THE CODE SAYS" };
            move.Click += (_, _) => Close(true);
            buttons.Children.Add(move);
        }
        var note = new TextBlock
        {
            Text = "Moving changes this session's definitions only; the BIN and the XDF file are not touched. Undo Definition Change takes it back.",
            FontSize = 11, Opacity = 0.7, TextWrapping = TextWrapping.Wrap
        };

        var foot = new StackPanel { Spacing = 8, Margin = new Thickness(0, 10, 0, 0) };
        if (result.Moved.Count > 0) foot.Children.Add(note);
        foot.Children.Add(buttons);
        var dock = new DockPanel();
        DockPanel.SetDock(heading, Dock.Top); heading.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(foot, Dock.Bottom);
        dock.Children.Add(heading);
        dock.Children.Add(foot);
        dock.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = card });
        Content = new Border { Margin = new Thickness(10), Padding = new Thickness(18), Classes = { "panel" }, Child = dock };
    }
}
