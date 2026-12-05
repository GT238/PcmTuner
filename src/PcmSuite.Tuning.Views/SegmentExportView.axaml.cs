using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace PcmSuite.Tune;

public partial class SegmentExportView : OverlayPage
{
    private readonly TuneViewModel tune;
    private readonly SegmentExportViewModel model;

    public SegmentExportView()
    {
        // Only for the XAML designer.
        this.tune = new TuneViewModel();
        this.model = new SegmentExportViewModel("(none)", Array.Empty<byte>());
        this.InitializeComponent();
    }

    public SegmentExportView(TuneViewModel tune, SegmentExportViewModel model)
    {
        this.tune = tune;
        this.model = model;
        this.InitializeComponent();
        this.DataContext = model;
    }

    private void OnSelectAll(object? sender, RoutedEventArgs e) => this.model.SelectAll();

    private void OnSelectNone(object? sender, RoutedEventArgs e) => this.model.SelectNone();

    private async void OnSave(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        IStorageFolder? start = null;
        if (this.tune.BinPath is { } bin && Path.GetDirectoryName(bin) is { } folder)
        {
            start = await top.StorageProvider.TryGetFolderFromPathAsync(folder);
        }

        IReadOnlyList<IStorageFolder> folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Save the segment files in",
            AllowMultiple = false,
            SuggestedStartLocation = start,
        });

        string? path = folders.Count == 1 ? folders[0].TryGetLocalPath() : null;
        if (path != null)
        {
            await this.model.SaveAsync(path);
        }
    }

    private async void OnPutBack(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        IStorageFolder? start = null;
        if (this.tune.BinPath is { } bin && Path.GetDirectoryName(bin) is { } folder)
        {
            start = await top.StorageProvider.TryGetFolderFromPathAsync(folder);
        }

        IReadOnlyList<IStorageFile> files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a saved segment",
            AllowMultiple = false,
            SuggestedStartLocation = start,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Saved segments") { Patterns = new[] { "*.segment.bin" } },
                new FilePickerFileType("All files") { Patterns = new[] { "*" } },
            },
        });

        string? path = files.Count == 1 ? files[0].TryGetLocalPath() : null;
        if (path == null)
        {
            return;
        }

        if (await this.tune.PlaceFragmentAsync(path))
        {
            this.RequestClose();
            return;
        }

        this.model.Status = this.tune.Status;
    }

    private void OnClose(object? sender, RoutedEventArgs e) => this.RequestClose();
}
