using Avalonia.Controls;
using Avalonia.Platform.Storage;
using PcmSuite.Base.UI.Services;
using PcmSuite.Tuner.UI.Services;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tuner.UI.Views;

/// <summary>Theme, the two shared folders and the online-catalogue opt-in.</summary>
public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();

        ThemeBox.ItemsSource = new[] { ThemeSettings.FollowSystem, ThemeSettings.Dark, ThemeSettings.Light };
        ThemeBox.SelectedItem = ThemeSettings.Load();
        ThemeBox.SelectionChanged += (_, _) =>
        {
            if (ThemeBox.SelectedItem is not string theme) return;
            ThemeSettings.Save(theme);
            ThemeSettings.Apply(theme);
        };

        CatalogueBox.IsChecked = AppSettings.Load().UseCatalogue;
        CatalogueBox.IsCheckedChanged += (_, _) =>
        {
            var settings = AppSettings.Load();
            settings.UseCatalogue = CatalogueBox.IsChecked == true;
            settings.Save();
        };

        ShowFolders();
        ProjectsBrowse.Click += async (_, _) => await PickAsync("Choose the projects folder", ProjectsLocation.Root, ProjectsLocation.Choose);
        ProjectsStandard.Click += (_, _) => { ProjectsLocation.Choose(null); ShowFolders(); };
        XdfBrowse.Click += async (_, _) => await PickAsync("Choose the XDF folder", XdfLocation.Folder, XdfLocation.Choose);
        XdfStandard.Click += (_, _) => { XdfLocation.Choose(null); ShowFolders(); };
        CloseButton.Click += (_, _) => Close();
    }

    private void ShowFolders()
    {
        ProjectsBox.Text = ProjectsLocation.Root;
        XdfBox.Text = XdfLocation.Folder;
    }

    private async Task PickAsync(string title, string start, Action<string?> choose)
    {
        var startFolder = Directory.Exists(start) ? await StorageProvider.TryGetFolderFromPathAsync(start) : null;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = startFolder
        });
        var path = folders.Count == 1 ? folders[0].TryGetLocalPath() : null;
        if (path == null) return;
        choose(path);
        ShowFolders();
    }
}
