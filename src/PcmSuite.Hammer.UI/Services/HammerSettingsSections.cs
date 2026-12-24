using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using PCMHammerAvalonia.Models;
using PcmSuite.Base.UI.Services;

namespace PcmSuite.Hammer.UI.Services;

/// <summary>
/// The flasher's box on the Settings page: where logs and BIN files go, and whether the logs are saved when the program closes. They are PCM Hammer's own
/// settings (the same file PCM Hammer keeps), read and written through the flasher view-model, so the two programs agree. Safe to call more than once.
/// </summary>
public static class HammerSettingsSections
{
    private static HammerHost? _host;

    public static void Register(HammerHost host)
    {
        _host = host;
        SettingsCatalog.Add(new SettingsSectionEntry("PCM Hammer", 100, Build));
    }

    private static Control Build()
    {
        HammerHost host = _host!;
        AppSettings settings = host.Flasher.PersistedSettings;
        void Save() => host.Flasher.SavePersistedSettings();

        Control FolderRow(string label, Func<string> get, Action<string> set)
        {
            var box = new TextBox { IsReadOnly = true, FontSize = 11, Text = get() };
            box.Classes.Add("mono");
            var browse = new Button { Content = "Browse...", MinWidth = 90 };
            browse.Click += async (_, _) =>
            {
                if (TopLevel.GetTopLevel(browse)?.StorageProvider is not { } storage) return;
                var start = Directory.Exists(get()) ? await storage.TryGetFolderFromPathAsync(get()) : null;
                var picked = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = label, AllowMultiple = false, SuggestedStartLocation = start });
                if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } path) return;
                set(path);
                Save();
                box.Text = path;
            };
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*,Auto"), ColumnSpacing = 8 };
            var title = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(box, 1);
            Grid.SetColumn(browse, 2);
            grid.Children.Add(title);
            grid.Children.Add(box);
            grid.Children.Add(browse);
            return grid;
        }

        CheckBox Check(string text, Func<bool> get, Action<bool> set)
        {
            var check = new CheckBox { Content = text, IsChecked = get() };
            check.IsCheckedChanged += (_, _) => { set(check.IsChecked == true); Save(); };
            return check;
        }

        var note = new TextBlock { Text = "These are PCM Hammer's own settings, so they are the same ones PCM Hammer uses.", FontSize = 11, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        if (Application.Current?.TryFindResource("SubtleTextBrush", out var brush) == true && brush is Avalonia.Media.IBrush subtle) note.Foreground = subtle;

        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(FolderRow("Log folder", () => settings.LogDirectory, v => settings.LogDirectory = v));
        stack.Children.Add(FolderRow("BIN folder", () => settings.BinDirectory, v => settings.BinDirectory = v));
        stack.Children.Add(Check("Ask where to save a log (otherwise it is saved in the log folder)", () => settings.UseLogSaveAsDialog, v => settings.UseLogSaveAsDialog = v));
        stack.Children.Add(Check("Save the Results log when the program closes", () => settings.SaveResultsLogOnExit, v => settings.SaveResultsLogOnExit = v));
        stack.Children.Add(Check("Save the Debug log when the program closes", () => settings.SaveDebugLogOnExit, v => settings.SaveDebugLogOnExit = v));
        stack.Children.Add(note);
        return stack;
    }
}
