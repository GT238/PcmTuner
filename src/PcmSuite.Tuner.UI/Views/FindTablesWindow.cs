using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PcmSuite.Tuner.UI.Services;
using PcmSuite.Tuning.Core.Services;

namespace PcmSuite.Tuner.UI.Views;

/// <summary>
/// "Find tables from a similar BIN": for a BIN that has no XDF of its own (or gaps in it). The person names a BIN of a similar OS that does have
/// a readable XDF; the engine works out where that definition's tables are in the open BIN, shows what it found and how sure it is, and only
/// then are the chosen ones used. The result is the placed tables, or null when cancelled. Nothing in either BIN or in the XDF is changed.
/// </summary>
public sealed class FindTablesWindow : Window
{
    private readonly byte[] _target;
    private readonly string? _ownPath;
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar _busy = new() { IsIndeterminate = true, IsVisible = false };
    private readonly Button _chooseXdf = new() { Content = "CHOOSE ITS XDF...", IsVisible = false };
    private readonly StackPanel _results = new() { Spacing = 8, IsVisible = false };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold };
    private readonly CheckBox _includeInferred = new() { Content = "Also use tables placed by their neighbours (less certain)", IsChecked = true };
    private readonly ListBox _list = new() { MaxHeight = 260 };
    private readonly Button _use = new() { Content = "USE THESE TABLES", IsEnabled = false };
    private readonly StackPanel _suggestions = new() { Spacing = 6 };
    private readonly TextBlock _suggestNote = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.75, FontSize = 12 };
    private readonly CancellationTokenSource _stop = new();
    private string? _referenceBin;
    private FoundTables? _found;

    public FindTablesWindow() : this(Array.Empty<byte>(), null, 0) { }

    public FindTablesWindow(byte[] target, string? ownPath, int existingTables)
    {
        _target = target;
        _ownPath = ownPath;
        Title = "Find Tables from a Similar BIN";
        Width = 760; Height = 720; MinWidth = 520; MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this[!BackgroundProperty] = this.GetResourceObservable("ShellGradientBrush").ToBinding();
        Closed += (_, _) => _stop.Cancel();

        var heading = new TextBlock { Text = "FIND TABLES FROM A SIMILAR BIN", FontSize = 16, FontWeight = FontWeight.ExtraBold };
        heading[!TextBlock.ForegroundProperty] = this.GetResourceObservable("AccentBrightBrush").ToBinding();

        var choose = new Button { Content = "CHOOSE A SIMILAR BIN..." };
        choose.Click += async (_, _) =>
        {
            var path = await PickAsync("Pick a BIN of a similar operating system that has an XDF", "BIN files", "*.bin", "*.BIN");
            if (path == null) return;
            _referenceBin = path;
            await AnalyseAsync(null);
        };
        _chooseXdf.Click += async (_, _) =>
        {
            var xdf = await PickAsync("Select the XDF for that BIN", "XDF files", "*.xdf", "*.XDF");
            if (xdf != null && _referenceBin != null) await AnalyseAsync(xdf);
        };
        _includeInferred.IsCheckedChanged += (_, _) => UpdateUse();
        _use.Click += (_, _) =>
        {
            if (_found == null) return;
            var include = _includeInferred.IsChecked == true;
            var tables = _found.Result.Placed
                .Where(m => include || m.Kind == MatchKind.Content)
                .Select(m => MigrationResult.Place(m, _found.XdfName))
                .ToList();
            Close(new FoundSelection(tables, _found.XdfName, _found.ReferenceName));
        };
        var cancel = new Button { Content = "CANCEL", Classes = { "ghost" } };
        cancel.Click += (_, _) => Close(null);

        _results.Children.Add(_summary);
        _results.Children.Add(_includeInferred);
        _results.Children.Add(new TextBlock
        {
            Text = "● found by its values   ◐ placed because the tables around it moved by the same amount   ○ not placed",
            Opacity = 0.7, FontSize = 12, TextWrapping = TextWrapping.Wrap
        });
        _list.Classes.Add("mono");
        _results.Children.Add(_list);

        var form = new StackPanel { Spacing = 10, Margin = new Thickness(0, 0, 8, 0) };
        form.Children.Add(new TextBlock
        {
            Text = "For a BIN that has no XDF of its own. Pick a BIN of a similar operating system that you do have an XDF for. " +
                   "The two BINs are compared, each of that XDF's tables is placed in this one, and you see what was found before anything is added. " +
                   "Nothing in either BIN or in the XDF is changed.",
            TextWrapping = TextWrapping.Wrap, Opacity = 0.75, FontSize = 12
        });
        if (existingTables > 0)
            form.Children.Add(new TextBlock
            {
                Text = $"This BIN already has {existingTables:N0} tables in its definition. Tables with a name it already has are kept as they are; only tables it does not have are added, " +
                       "and names from a different XDF may differ, so you could end up with near-duplicates.",
                Foreground = Brushes.Goldenrod, TextWrapping = TextWrapping.Wrap, FontSize = 12
            });
        form.Children.Add(new TextBlock { Text = "Suggested from your own BINs", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 4, 0, 0) });
        form.Children.Add(_suggestNote);
        form.Children.Add(_suggestions);
        form.Children.Add(new TextBlock { Text = "Or pick one yourself", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
        form.Children.Add(new WrapPanel { Children = { Spaced(choose), Spaced(_chooseXdf) } });
        form.Children.Add(_busy);
        form.Children.Add(_message);
        form.Children.Add(_results);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, _use } };
        var foot = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Children = { buttons } };
        var dock = new DockPanel();
        DockPanel.SetDock(heading, Dock.Top); heading.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(foot, Dock.Bottom);
        dock.Children.Add(heading);
        dock.Children.Add(foot);
        dock.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = form });
        Content = new Border { Margin = new Thickness(10), Padding = new Thickness(18), Classes = { "panel" }, Child = dock };

        _suggestNote.Text = "Looking through the BINs in your projects folder...";
        Opened += (_, _) => _ = LoadSuggestionsAsync();
    }

    private static Control Spaced(Control c) { c.Margin = new Thickness(0, 0, 8, 6); return c; }

    private async Task<string?> PickAsync(string title, string kind, params string[] patterns)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType(kind) { Patterns = patterns } }
        });
        return files.Count == 1 ? files[0].TryGetLocalPath() : null;
    }

    private async Task LoadSuggestionsAsync()
    {
        if (_target.Length == 0) { _suggestNote.Text = ""; return; }
        try
        {
            var best = await DefinitionTools.SuggestReferencesAsync(_target, _ownPath, _stop.Token);
            _suggestions.Children.Clear();
            if (best.Count == 0)
            {
                _suggestNote.Text = "No suggestion: none of your other BINs is the same size as this one and has an XDF that can be read. Pick a BIN yourself below.";
                return;
            }
            _suggestNote.Text = "Your other BINs of the same size that have a readable XDF, the most alike first. More tables found by their values means a closer match.";
            for (var i = 0; i < best.Count; i++) _suggestions.Children.Add(SuggestionButton(best[i], i == 0));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _suggestNote.Text = "Could not look through your BINs: " + ex.Message; }
    }

    private Button SuggestionButton(ReferenceCandidate c, bool best)
    {
        var text = new StackPanel { Spacing = 2 };
        text.Children.Add(new TextBlock
        {
            Text = (best ? "Best:  " : "") + c.FileName + "   (" + c.Origin + ")",
            FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis
        });
        text.Children.Add(new TextBlock
        {
            Text = $"{c.Content} tables found by their values, {c.Inferred} placed by their neighbours, {c.Unresolved} not placed   -   XDF: {c.XdfName}",
            FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap
        });
        var button = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
        button.Click += (_, _) =>
        {
            _referenceBin = c.BinPath;
            _found = new FoundTables(c.Result, c.XdfName, c.FileName);
            _chooseXdf.IsVisible = false;
            _message.Foreground = null;
            Show(_found);
        };
        return button;
    }

    private async Task AnalyseAsync(string? xdf)
    {
        _found = null;
        _results.IsVisible = false;
        _chooseXdf.IsVisible = false;
        _use.IsEnabled = false;
        _busy.IsVisible = true;
        _message.Foreground = null;
        _message.Text = "Comparing with " + Path.GetFileName(_referenceBin) + "...";
        try
        {
            _found = await DefinitionTools.FindAsync(_target, _referenceBin!, xdf, _stop.Token);
            Show(_found);
        }
        catch (NoReadableDefinitionException ex)
        {
            _message.Text = ex.Message;
            _message.Foreground = Brushes.Goldenrod;
            _chooseXdf.IsVisible = true;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _message.Text = "That did not work: " + ex.Message;
            _message.Foreground = Brushes.IndianRed;
        }
        finally { _busy.IsVisible = false; }
    }

    private void Show(FoundTables f)
    {
        var r = f.Result;
        _message.Text = $"Compared {f.ReferenceName} (using {f.XdfName}) with this BIN.";
        _summary.Text = $"{r.Matches.Count} tables in that XDF: {r.Count(MatchKind.Content)} found by their values, {r.Count(MatchKind.Inferred)} placed by their neighbours, {r.Count(MatchKind.Unresolved)} not placed.";
        var lines = new List<string>();
        foreach (var m in r.Matches.OrderBy(m => m.Kind).ThenBy(m => m.Source.Name, StringComparer.OrdinalIgnoreCase))
        {
            var mark = m.Kind switch { MatchKind.Content => "●", MatchKind.Inferred => "◐", _ => "○" };
            var detail = m.Kind == MatchKind.Unresolved ? "not placed" : $"moved {m.Shift:+#;-#;0} bytes, {m.Similarity:P0} of its values the same";
            lines.Add($"{mark}  {m.Source.Name}   -   {detail}");
        }
        _list.ItemsSource = lines;
        _results.IsVisible = true;
        UpdateUse();
    }

    private void UpdateUse()
    {
        if (_found == null) { _use.IsEnabled = false; return; }
        var count = _found.Result.Count(MatchKind.Content) + (_includeInferred.IsChecked == true ? _found.Result.Count(MatchKind.Inferred) : 0);
        _use.IsEnabled = count > 0;
        _use.Content = count > 0 ? $"USE {count} TABLES" : "USE THESE TABLES";
    }
}
