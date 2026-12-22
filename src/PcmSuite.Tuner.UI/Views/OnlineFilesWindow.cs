using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tuner.UI.Views;

/// <summary>
/// The person's own list of websites to get XDF and BIN files from (PcmTuner's xdf-sources.json). Nothing is contacted when the
/// list is edited. "Open page in browser" opens the site, and "Pick the downloaded file" returns the XDF or BIN they downloaded. The result is the path of the file, or null when closed.
/// </summary>
public sealed class OnlineFilesWindow : Window
{
    private readonly List<XdfSource> _sources = XdfSources.Load();
    private readonly ListBox _list = new();
    private readonly TextBox _name = new() { Watermark = "A name for it (optional)" };
    private readonly TextBox _address = new() { Watermark = "https://... website or link to a file" };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.9 };
    private readonly Button _remove = new() { Content = "REMOVE", Classes = { "ghost" }, IsEnabled = false };
    private readonly Button _browse = new() { Content = "OPEN PAGE IN BROWSER", IsEnabled = false };

    public OnlineFilesWindow()
    {
        Title = "Download File from the Web";
        Width = 720; Height = 600; MinWidth = 560; MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this[!BackgroundProperty] = this.GetResourceObservable("ShellGradientBrush").ToBinding();

        var heading = new TextBlock { Text = "DOWNLOAD A FILE FROM THE WEB", FontSize = 16, FontWeight = FontWeight.ExtraBold };
        heading[!TextBlock.ForegroundProperty] = this.GetResourceObservable("AccentBrightBrush").ToBinding();
        var intro = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Opacity = 0.85, FontSize = 12,
            Text = "Your own list of websites for XDF and BIN files. Choose one and press Open page in browser, download the file there, then press " +
                   "Pick the downloaded file (an XDF is used as the definition; a BIN is opened). The app downloads nothing itself: " +
                   "the only thing it ever does with an address is open it in your browser when you press the button. " +
                   "You are responsible for the files you choose to use.",
        };

        _list.ItemsSource = _sources.ToList();
        _list.SelectionChanged += (_, _) => _remove.IsEnabled = _browse.IsEnabled = _list.SelectedItem is XdfSource;

        var add = new Button { Content = "ADD TO LIST" };
        add.Click += (_, _) => OnAdd();
        _remove.Click += (_, _) => OnRemove();
        _browse.Click += async (_, _) => await OnBrowse();
        var picked = new Button { Content = "PICK THE DOWNLOADED FILE..." };
        picked.Click += async (_, _) => await OnPick();
        var close = new Button { Content = "CLOSE", Classes = { "ghost" }, HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close(null);

        var addRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,2*,Auto"), ColumnSpacing = 8 };
        Grid.SetColumn(_address, 1); Grid.SetColumn(add, 2);
        addRow.Children.Add(_name); addRow.Children.Add(_address); addRow.Children.Add(add);

        var buttons = new WrapPanel();
        foreach (var b in new Control[] { _browse, picked, _remove }) { b.Margin = new Thickness(0, 0, 8, 6); buttons.Children.Add(b); }

        _status.Text = (_sources.Count == 0 ? "Your list is empty: type a website below and press Add to list.  " : "") + "Saved in: " + AppPaths.DataFolder;

        var foot = new StackPanel { Spacing = 8, Margin = new Thickness(0, 10, 0, 0), Children = { buttons, addRow, _status, close } };
        var dock = new DockPanel();
        DockPanel.SetDock(heading, Dock.Top); DockPanel.SetDock(intro, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom);
        intro.Margin = new Thickness(0, 6, 0, 8);
        dock.Children.Add(heading); dock.Children.Add(intro); dock.Children.Add(foot); dock.Children.Add(_list);
        Content = new Border { Margin = new Thickness(10), Padding = new Thickness(18), Classes = { "panel" }, Child = dock };
    }

    private void Refresh() { _list.ItemsSource = null; _list.ItemsSource = _sources.ToList(); }

    private void Persist()
    {
        try { XdfSources.Save(_sources); }
        catch (Exception ex) { _status.Text = "Could not save the list: " + ex.Message; }
    }

    private void OnAdd()
    {
        var text = _address.Text?.Trim() ?? "";
        if (!XdfSources.IsValidAddress(text, out var problem)) { _status.Text = problem; return; }
        if (_sources.Any(s => string.Equals(s.Url, text, StringComparison.OrdinalIgnoreCase))) { _status.Text = "That address is already in the list."; return; }
        _sources.Add(new XdfSource { Name = _name.Text?.Trim() ?? "", Url = text });
        Persist();
        _name.Text = _address.Text = "";
        Refresh();
        _status.Text = "Added. Choose it and press Open page in browser.";
    }

    private void OnRemove()
    {
        if (_list.SelectedItem is not XdfSource s) return;
        _sources.Remove(_sources.First(x => x.Url == s.Url));
        Persist(); Refresh();
        _status.Text = "Removed from the list.";
    }

    private async Task OnBrowse()
    {
        if (_list.SelectedItem is not XdfSource s) return;
        try
        {
            await Launcher.LaunchUriAsync(new Uri(s.Url));
            _status.Text = "Opened in your browser. Download the file there, then press Pick the downloaded file.";
        }
        catch (Exception ex) { _status.Text = "Could not open the browser: " + ex.Message; }
    }

    private async Task OnPick()
    {
        var start = await StorageProvider.TryGetWellKnownFolderAsync(WellKnownFolder.Downloads);
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Pick the XDF or BIN you downloaded", AllowMultiple = false, SuggestedStartLocation = start,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("XDF or BIN") { Patterns = new[] { "*.xdf", "*.bin", "*.hpt", "*.tun", "*.ctz", "*.efi" } },
                new FilePickerFileType("All Files") { Patterns = new[] { "*" } },
            },
        });
        if (files.Count == 1 && files[0].TryGetLocalPath() is { } path) Close(path);
    }
}
