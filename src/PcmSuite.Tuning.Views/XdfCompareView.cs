using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PcmSuite.Tuning.Core.Parsers;

namespace PcmSuite.Tune;

/// <summary>
/// Compare two XDF files: what each holds, what they share, what only one has, and where they disagree (scaling, table shape).
/// With a BIN open, scalings that differ also show the value each equation gives. Nothing is changed in either file.
/// </summary>
public sealed class XdfCompareView : OverlayPage
{
    private readonly TuneViewModel tune;
    private readonly TextBlock pathA = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock pathB = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox report = new()
    {
        IsReadOnly = true,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.NoWrap,
        FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, monospace"),
        FontSize = 12,
    };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.8 };
    private readonly Button run = new() { Content = "Compare", IsEnabled = false };
    private readonly Button copy = new() { Content = "Copy report", IsEnabled = false };
    private readonly Button save = new() { Content = "Save report...", IsEnabled = false };

    private string? a;
    private string? b;
    private XdfComparison? result;

    public XdfCompareView(TuneViewModel tune)
    {
        this.tune = tune;
        this.a = tune.XdfPath != null && File.Exists(tune.XdfPath) ? tune.XdfPath : null;
        this.ShowPaths();

        Button chooseA = new() { Content = "Choose A..." };
        Button chooseB = new() { Content = "Choose B..." };
        chooseA.Click += async (_, _) => { this.a = await this.Pick("Pick the first XDF (A)") ?? this.a; this.ShowPaths(); };
        chooseB.Click += async (_, _) => { this.b = await this.Pick("Pick the second XDF (B)") ?? this.b; this.ShowPaths(); };
        this.run.Click += async (_, _) => await this.OnRun();
        this.copy.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard && this.result != null)
            {
                await clipboard.SetTextAsync(this.result.ToText(int.MaxValue));
                this.status.Text = "The whole report is on the clipboard.";
            }
        };
        this.save.Click += async (_, _) => await this.OnSave();

        Button close = new() { Content = "Close", HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => this.RequestClose();

        Grid files = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), RowSpacing = 6, ColumnSpacing = 8 };
        Add(files, new TextBlock { Text = "A", FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }, 0, 0);
        Add(files, this.pathA, 0, 1);
        Add(files, chooseA, 0, 2);
        Add(files, new TextBlock { Text = "B", FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }, 1, 0);
        Add(files, this.pathB, 1, 1);
        Add(files, chooseB, 1, 2);

        Grid layout = new() { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,*,Auto,Auto"), RowSpacing = 8 };
        Place(layout, new TextBlock { Text = "Compare two XDF files", FontSize = 16, FontWeight = FontWeight.SemiBold }, 0);
        Place(layout, new TextBlock
        {
            Text = "Pick two XDFs (A starts as the open one). The report shows what each holds, what only one has, and where they disagree. " +
                   "Open a BIN first to see the value each differing equation gives. Neither file is changed.",
            TextWrapping = TextWrapping.Wrap,
        }, 1);
        Place(layout, files, 2);
        Place(layout, new WrapPanel { Children = { Spaced(this.run), Spaced(this.copy), Spaced(this.save) } }, 3);
        Place(layout, this.report, 4);
        Place(layout, this.status, 5);
        Place(layout, close, 6);
        this.Content = layout;
    }

    private static Control Spaced(Control c)
    {
        c.Margin = new Thickness(0, 0, 8, 6);
        return c;
    }

    private static void Place(Grid grid, Control child, int row)
    {
        Grid.SetRow(child, row);
        grid.Children.Add(child);
    }

    private static void Add(Grid grid, Control child, int row, int column)
    {
        Grid.SetRow(child, row);
        Grid.SetColumn(child, column);
        grid.Children.Add(child);
    }

    private void ShowPaths()
    {
        this.pathA.Text = this.a ?? "(not chosen)";
        this.pathB.Text = this.b ?? "(not chosen)";
        ToolTip.SetTip(this.pathA, this.a);
        ToolTip.SetTip(this.pathB, this.b);
        this.run.IsEnabled = this.a != null && this.b != null;
    }

    private async Task<string?> Pick(string title)
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
        {
            return null;
        }

        IReadOnlyList<IStorageFile> files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = await PickerStart.XdfFolderAsync(top),
            FileTypeFilter = new[] { new FilePickerFileType("XDF files") { Patterns = new[] { "*.xdf", "*.XDF" } } },
        });
        return files.Count == 1 ? files[0].TryGetLocalPath() : null;
    }

    private async Task OnRun()
    {
        if (this.a == null || this.b == null)
        {
            return;
        }

        this.run.IsEnabled = false;
        this.status.Text = "Reading both files...";
        string pa = this.a, pb = this.b;
        byte[]? bin = this.tune.BinData;
        try
        {
            this.result = await Task.Run(() => XdfComparer.Compare(pa, pb, bin));
            this.report.Text = this.result.ToText(60);
            this.copy.IsEnabled = this.save.IsEnabled = true;
            this.status.Text = $"{this.result.Shared:N0} definitions are in both files.";
        }
        catch (Exception ex)
        {
            this.result = null;
            this.report.Text = string.Empty;
            this.copy.IsEnabled = this.save.IsEnabled = false;
            this.status.Text = "Could not compare: " + ex.Message;
        }
        finally
        {
            this.run.IsEnabled = true;
        }
    }

    private async Task OnSave()
    {
        if (TopLevel.GetTopLevel(this) is not { } top || this.result == null)
        {
            return;
        }

        IStorageFile? file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save the comparison report",
            SuggestedFileName = "XDF comparison.txt",
            DefaultExtension = "txt",
            FileTypeChoices = new[] { new FilePickerFileType("Text files") { Patterns = new[] { "*.txt" } } },
        });
        if (file?.TryGetLocalPath() is { } path)
        {
            try
            {
                await File.WriteAllTextAsync(path, this.result.ToText(int.MaxValue));
                this.status.Text = "Saved " + path;
            }
            catch (Exception ex)
            {
                this.status.Text = "Could not save the report: " + ex.Message;
            }
        }
    }
}
