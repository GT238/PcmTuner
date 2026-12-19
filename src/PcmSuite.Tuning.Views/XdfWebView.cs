using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PcmSuite.Tuning.Core.Catalogue;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tune;

/// <summary>
/// The person's saved web addresses for XDF files. Pick one and download it into the XDF folder, then it is opened. Adding or
/// removing an address contacts nothing; only the Download button does, and it fetches just that one file.
/// </summary>
public sealed class XdfWebView : OverlayPage
{
    private readonly List<XdfSource> sources = XdfSources.Load();
    private readonly ListBox list = new();
    private readonly TextBox name = new() { Watermark = "A name for it (optional)" };
    private readonly TextBox address = new() { Watermark = "https://... website or link to an .xdf file" };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.85 };
    private readonly Button download = new() { Content = "Download this file and open", IsEnabled = false };
    private readonly Button remove = new() { Content = "Remove", IsEnabled = false };
    private readonly Button browse = new() { Content = "Open page in browser", IsEnabled = false };

    /// <summary>The XDF that was downloaded, or null when the page was closed without one.</summary>
    public string? DownloadedPath { get; private set; }

    public XdfWebView()
    {
        this.RefreshList();
        this.list.SelectionChanged += (_, _) => this.download.IsEnabled = this.remove.IsEnabled = this.browse.IsEnabled = this.list.SelectedItem is XdfSource;

        Button add = new() { Content = "Add to list" };
        add.Click += (_, _) => this.OnAdd();
        this.remove.Click += (_, _) => this.OnRemove();
        this.download.Click += async (_, _) => await this.OnDownload();
        this.browse.Click += async (_, _) => await this.OnBrowse();
        Button picked = new() { Content = "Pick the downloaded file..." };
        picked.Click += async (_, _) => await this.OnPickDownloaded();
        Button close = new() { Content = "Close", HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => this.RequestClose();

        Grid add2 = new() { ColumnDefinitions = new ColumnDefinitions("*,2*,Auto"), ColumnSpacing = 8 };
        Grid.SetColumn(this.address, 1);
        Grid.SetColumn(add, 2);
        add2.Children.Add(this.name);
        add2.Children.Add(this.address);
        add2.Children.Add(add);

        Grid layout = new() { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto,Auto,Auto"), RowSpacing = 8 };
        Place(layout, new TextBlock { Text = "Find an XDF online", FontSize = 16, FontWeight = FontWeight.SemiBold }, 0);
        Place(layout, new TextBlock
        {
            Text = "Your list of websites and links for XDFs. Choose a website and press Open page in browser to search it and download an XDF there. " +
                   "Then press Pick the downloaded file: it starts in your Downloads folder, and the XDF you pick is opened (a readable XDF is copied into your XDF folder). " +
                   "If a link points straight at an .xdf file, Download this file and open fetches just that file (https only) into your XDF folder. " +
                   "Nothing is contacted until you press one of those buttons.",
            TextWrapping = TextWrapping.Wrap,
        }, 1);
        Place(layout, this.list, 2);
        Place(layout, new WrapPanel { Children = { Spaced(this.browse), Spaced(picked), Spaced(this.download), Spaced(this.remove) } }, 3);
        Place(layout, add2, 4);
        Place(layout, this.status, 5);
        Place(layout, close, 6);
        this.Content = layout;
        this.status.Text = (this.sources.Count == 0 ? "Your list is empty: type a website below and press Add to list.  " : string.Empty) + "Saved in: " + XdfLocation.Folder;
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

    private void RefreshList()
    {
        this.list.ItemsSource = null;
        this.list.ItemsSource = this.sources.ToList();
    }

    private void OnAdd()
    {
        string text = this.address.Text?.Trim() ?? string.Empty;
        if (!XdfSources.IsValidAddress(text, out string problem))
        {
            this.status.Text = problem;
            return;
        }

        if (this.sources.Any(s => string.Equals(s.Url, text, StringComparison.OrdinalIgnoreCase)))
        {
            this.status.Text = "That address is already in the list.";
            return;
        }

        this.sources.Add(new XdfSource { Name = this.name.Text?.Trim() ?? string.Empty, Url = text });
        this.Persist();
        this.name.Text = this.address.Text = string.Empty;
        this.RefreshList();
        this.status.Text = "Added. Choose it and press Open page in browser.";
    }

    private void OnRemove()
    {
        if (this.list.SelectedItem is XdfSource s)
        {
            this.sources.Remove(this.sources.First(x => x.Url == s.Url));
            this.Persist();
            this.RefreshList();
            this.status.Text = "Removed from the list.";
        }
    }

    private void Persist()
    {
        try
        {
            XdfSources.Save(this.sources);
        }
        catch (Exception ex)
        {
            this.status.Text = "Could not save the list: " + ex.Message;
        }
    }

    private async Task OnBrowse()
    {
        if (this.list.SelectedItem is XdfSource s && TopLevel.GetTopLevel(this) is { } top)
        {
            try
            {
                await top.Launcher.LaunchUriAsync(new Uri(s.Url));
                this.status.Text = "Opened in your browser. Download the XDF there, then press Pick the downloaded file.";
            }
            catch (Exception ex)
            {
                this.status.Text = "Could not open the browser: " + ex.Message;
            }
        }
    }

    private async Task OnPickDownloaded()
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        IStorageFolder? start = await top.StorageProvider.TryGetWellKnownFolderAsync(WellKnownFolder.Downloads);
        IReadOnlyList<IStorageFile> files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Pick the XDF you downloaded",
            AllowMultiple = false,
            SuggestedStartLocation = start,
            FileTypeFilter = new[] { new FilePickerFileType("XDF files") { Patterns = new[] { "*.xdf", "*.XDF" } } },
        });
        if (files.Count == 1 && files[0].TryGetLocalPath() is { } path)
        {
            this.DownloadedPath = path;
            this.RequestClose();
        }
    }

    private async Task OnDownload()
    {
        if (this.list.SelectedItem is not XdfSource s)
        {
            return;
        }

        this.download.IsEnabled = false;
        this.status.Text = "Downloading " + s.Url + " ...";
        try
        {
            using HttpClient http = CatalogueClient.CreateHttpClient();
            this.DownloadedPath = await XdfDownloader.DownloadAsync(http, s.Url, XdfLocation.Folder);
            this.RequestClose();
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            this.status.Text = "Could not download it: " + ex.Message;
            this.download.IsEnabled = true;
        }
    }
}
