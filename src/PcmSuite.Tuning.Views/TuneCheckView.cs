using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PcmSuite.TuneCheck;

namespace PcmSuite.Tune;

/// <summary>
/// What "Check tune" found: pass, needs review or fail at the top, then the reasons, the tables that changed and how the check was done.
/// Built in code, like the other small pages. A pass only means a sound image of the right OS with only calibration changed;
/// it says nothing about whether the numbers are good for an engine, and the page says so.
/// </summary>
public sealed class TuneCheckView : OverlayPage
{
    /// <param name="copy">Puts text on the clipboard.</param>
    /// <param name="openReferenceFolder">Opens the Reference BINs folder, where an unmodified file of the OS can be put.</param>
    public TuneCheckView(TuneCheckResult result, Func<string, Task> copy, Func<Task> openReferenceFolder)
    {
        TuneReport report = result.Report;
        StackPanel form = new() { Spacing = 10 };
        form.Children.Add(new TextBlock { Text = "Tune check: " + result.Name, FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });

        // The verdict.
        (string headline, string meaning, string colour) = report.Verdict switch
        {
            Verdict.Pass => ("PASS", "A sound image of the right operating system, and only calibration data was changed.", "#2E7D32"),
            Verdict.Review => (TuneCheckResult.ReviewLabel, "The file is sound, but something could not be confirmed or deserves a closer look. See below.", "#B26A00"),
            _ => ("FAIL", "Do not flash this file: it has a problem that could stop the PCM working. See below.", "#B71C1C"),
        };
        form.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.Parse(colour)),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 10),
            Child = new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = headline, FontSize = 22, FontWeight = FontWeight.Bold, Foreground = Brushes.White },
                    new TextBlock { Text = meaning, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap },
                },
            },
        });

        string what = $"{report.PcmType}, OS {(report.OsId == 0 ? "not found" : report.OsId.ToString())}, {report.Size / 1024} KiB" +
                      (report.Reference != null ? $". Compared with '{report.Reference}' ({report.ReferenceCount} stock file(s) of this OS)." : ".");
        form.Children.Add(new TextBlock { Text = what, Opacity = 0.8, FontSize = 12, TextWrapping = TextWrapping.Wrap });

        // The reasons, worst first.
        foreach (Finding finding in report.Findings.OrderByDescending(f => f.Severity))
        {
            (string icon, string tint) = finding.Severity switch
            {
                Severity.Failure => ("✖", "#E05252"),
                Severity.Warning => ("⚠", "#E8A838"),
                _ => ("ℹ", "#8A8A8A"),
            };
            Grid row = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
            row.Children.Add(new TextBlock { Text = icon, Foreground = new SolidColorBrush(Color.Parse(tint)), FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Top });
            TextBlock text = new() { Text = finding.Message, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            form.Children.Add(row);
        }

        // Nothing to compare with: say how to fix that, with a way to do it.
        if (result.NeedsReference)
        {
            form.Children.Add(new Border
            {
                BorderBrush = new SolidColorBrush(Color.Parse("#B26A00")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 8),
                Child = new StackPanel
                {
                    Spacing = 8,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = $"To check what you changed, put an unmodified read of operating system {report.OsId} in your Reference BINs folder " +
                                   "(or make it the first BIN of your project), then check again.",
                            TextWrapping = TextWrapping.Wrap,
                        },
                        MakeButton("Open Reference BINs folder", openReferenceFolder),
                    },
                },
            });
        }

        // What changed, by table.
        if (report.ChangedTables.Count > 0)
        {
            form.Children.Add(new TextBlock { Text = $"Tables that changed ({report.ChangedTables.Count})", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
            form.Children.Add(new ListBox
            {
                MaxHeight = 220,
                ItemsSource = report.ChangedTables.Select(t => $"{t.Category.Trim()} / {t.Name.Trim()}   ({t.ChangedBytes} byte{(t.ChangedBytes == 1 ? string.Empty : "s")})").ToList(),
            });
        }

        foreach (string note in result.Notes)
        {
            form.Children.Add(new TextBlock { Text = note, Opacity = 0.7, FontSize = 12, TextWrapping = TextWrapping.Wrap });
        }

        form.Children.Add(new TextBlock
        {
            Text = "This checks that the file is sound and what you changed. It cannot tell whether the values suit your engine: test carefully, and keep a backup read.",
            Opacity = 0.7,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            FontStyle = FontStyle.Italic,
        });

        Button copyButton = new() { Content = "Copy report" };
        copyButton.Click += async (_, _) =>
        {
            await copy(result.Text);
            copyButton.Content = "Copied";
        };
        Button close = new() { Content = "Close", MinWidth = 90, IsDefault = true };
        close.Click += (_, _) => this.RequestClose();

        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { copyButton, close } };
        Grid layout = new() { RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 10 };
        layout.Children.Add(new ScrollViewer { Content = form, Padding = new Thickness(0, 0, 12, 0) });
        Grid.SetRow(buttons, 1);
        layout.Children.Add(buttons);
        this.Content = layout;
    }

    private static Button MakeButton(string label, Func<Task> action)
    {
        Button button = new() { Content = label, HorizontalAlignment = HorizontalAlignment.Left };
        button.Click += async (_, _) => await action();
        return button;
    }
}
