using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using PcmSuite.Base.UI.Services;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tuner.UI.Services;

/// <summary>
/// Adds the Tuner's boxes to the Settings page: the two shared folders (projects and XDFs) and the online-catalogue opt-in. They sit
/// after the Logger's boxes. Safe to call more than once.
/// </summary>
public static class TunerSettingsSections
{
    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        SettingsCatalog.Add(new SettingsSectionEntry("Folders", 200, BuildFolders));
        SettingsCatalog.Add(new SettingsSectionEntry("Online catalogue", 210, BuildCatalogue));
    }

    private static TextBlock Note(string text)
    {
        var note = new TextBlock { Text = text, FontSize = 11, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        if (Application.Current?.TryFindResource("SubtleTextBrush", out var brush) == true && brush is Avalonia.Media.IBrush subtle)
            note.Foreground = subtle;
        return note;
    }

    private static Control BuildFolders()
    {
        var projectsBox = new TextBox { IsReadOnly = true, FontSize = 11 };
        projectsBox.Classes.Add("mono");
        var xdfBox = new TextBox { IsReadOnly = true, FontSize = 11 };
        xdfBox.Classes.Add("mono");

        void ShowFolders()
        {
            projectsBox.Text = ProjectsLocation.Root;
            xdfBox.Text = XdfLocation.Folder;
        }

        async Task PickAsync(Control from, string title, string start, Action<string?> choose)
        {
            if (TopLevel.GetTopLevel(from)?.StorageProvider is not { } storage) return;
            var startFolder = Directory.Exists(start) ? await storage.TryGetFolderFromPathAsync(start) : null;
            var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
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

        DockPanel Row(TextBox box, string title, Func<Control, Task> browse, Action useStandard)
        {
            var standard = new Button { Content = "USE STANDARD", Margin = new Thickness(6, 0, 0, 0) };
            standard.Classes.Add("ghost");
            standard.Click += (_, _) => { useStandard(); ShowFolders(); };
            var browseButton = new Button { Content = "BROWSE...", Margin = new Thickness(6, 0, 0, 0) };
            browseButton.Click += async (_, _) => await browse(browseButton);
            DockPanel.SetDock(standard, Dock.Right);
            DockPanel.SetDock(browseButton, Dock.Right);
            var row = new DockPanel();
            row.Children.Add(standard);
            row.Children.Add(browseButton);
            row.Children.Add(box);
            return row;
        }

        ShowFolders();
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(new TextBlock { Text = "Projects folder" });
        stack.Children.Add(Row(projectsBox, "Projects folder",
            from => PickAsync(from, "Choose the projects folder", ProjectsLocation.Root, ProjectsLocation.Choose),
            () => ProjectsLocation.Choose(null)));
        stack.Children.Add(new TextBlock { Text = "XDF folder", Margin = new Thickness(0, 6, 0, 0) });
        stack.Children.Add(Row(xdfBox, "XDF folder",
            from => PickAsync(from, "Choose the XDF folder", XdfLocation.Folder, XdfLocation.Choose),
            () => XdfLocation.Choose(null)));
        stack.Children.Add(Note("These two folders are shared with PcmTuner: changing them here changes them there too. XDFs found in the XDF folder are opened automatically with a matching BIN."));
        return stack;
    }

    private static Control BuildCatalogue()
    {
        var current = AppSettings.Load();
        var address = new TextBox { Text = current.CatalogueUrl, Watermark = "https://example.org/catalog/index.json", MinWidth = 420 };
        var box = new CheckBox { Content = "Allow Identify BIN in Catalogue to contact the catalogue at this address", IsChecked = current.UseCatalogue && !string.IsNullOrWhiteSpace(current.CatalogueUrl), IsEnabled = !string.IsNullOrWhiteSpace(current.CatalogueUrl) };
        address.LostFocus += (_, _) =>
        {
            var settings = AppSettings.Load();
            settings.CatalogueUrl = (address.Text ?? "").Trim();
            if (string.IsNullOrEmpty(settings.CatalogueUrl)) settings.UseCatalogue = false;
            settings.Save();
            box.IsEnabled = !string.IsNullOrEmpty(settings.CatalogueUrl);
            if (!box.IsEnabled) box.IsChecked = false;
        };
        box.IsCheckedChanged += (_, _) =>
        {
            var settings = AppSettings.Load();
            settings.UseCatalogue = box.IsChecked == true && !string.IsNullOrWhiteSpace(settings.CatalogueUrl);
            settings.Save();
        };

        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(new TextBlock { Text = "Catalogue address (an index.json you trust)" });
        stack.Children.Add(address);
        stack.Children.Add(box);
        stack.Children.Add(Note("The Tuner has no catalogue of its own and contacts nothing until you add an address here and allow it. Only you decide which catalogues to trust; files a catalogue offers are checked against their stated checksum, but the Tuner cannot vouch for what they contain. When it is on, only the address of the public catalogue file is requested; nothing about your BIN or vehicle is sent."));
        return stack;
    }
}
