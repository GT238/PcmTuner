using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PcmSuite.Tuner.UI.Services;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tuner.UI.Views;

/// <summary>What the Projects window asks for: open this project, or close the current one.</summary>
public sealed record ProjectChoice(ProjectInfo? Open, bool CloseCurrent);

/// <summary>The list of vehicle projects: open one, make a new one, open a folder as a project, or close the current one.</summary>
public sealed class ProjectsWindow : Window
{
    private readonly ItemsControl _list = new();
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.92 };
    private readonly bool _hasProject;

    public ProjectsWindow() : this(null) { }

    public ProjectsWindow(string? currentProject)
    {
        _hasProject = currentProject != null;
        Title = "Projects";
        Width = 780; Height = 640; MinWidth = 560; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this[!BackgroundProperty] = this.GetResourceObservable("ShellGradientBrush").ToBinding();

        var heading = new TextBlock { Text = "PROJECTS", FontSize = 16, FontWeight = FontWeight.ExtraBold };
        heading[!TextBlock.ForegroundProperty] = this.GetResourceObservable("AccentBrightBrush").ToBinding();
        var intro = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Opacity = 0.9, FontSize = 12, Margin = new Thickness(0, 6, 0, 2),
            Text = "One folder per vehicle holds its reads, saved tunes, logger recordings and notes. While a project is open, Save As starts in its edits folder " +
                   "and suggests the next version name. Projects made in PcmTuner appear here too.",
        };
        var root = new TextBlock { Text = "Projects folder: " + ProjectInfo.DefaultProjectsRoot, FontSize = 12, Opacity = 0.8, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };

        _list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<ProjectInfo>((p, _) =>
        {
            var open = new Button { Content = "OPEN", VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 0, 0, 0) };
            open.Click += (_, _) => Close(new ProjectChoice(p, false));
            var info = new StackPanel { Spacing = 3, Children =
            {
                new TextBlock { Text = p?.DisplayName, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = p?.Summary, Opacity = 0.92, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = p?.ProjectFolder, Opacity = 0.8, FontSize = 12, TextWrapping = TextWrapping.Wrap },
            } };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            Grid.SetColumn(open, 1);
            row.Children.Add(info); row.Children.Add(open);
            return new Border { BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = Brushes.Gray, Padding = new Thickness(4, 10), Child = row };
        });
        var scroll = new ScrollViewer { Content = _list, Margin = new Thickness(0, 4, 0, 8), Padding = new Thickness(0, 0, 16, 0) };

        var buttons = new WrapPanel();
        void Add(string text, Action act, bool ghost = false)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 6) };
            if (ghost) b.Classes.Add("ghost");
            b.Click += (_, _) => act();
            buttons.Children.Add(b);
        }
        Add("NEW PROJECT...", async () => await NewAsync());
        Add("OPEN A PROJECT FOLDER...", async () => await BrowseAsync());
        Add("OPEN PROJECTS FOLDER", async () => await OpenRootAsync());
        if (_hasProject) Add("CLOSE CURRENT PROJECT", () => Close(new ProjectChoice(null, true)), ghost: true);

        var close = new Button { Content = "CLOSE", Classes = { "ghost" }, HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close(null);
        var foot = new StackPanel { Spacing = 6, Children = { buttons, _message, close } };

        var dock = new DockPanel();
        var top = new StackPanel { Children = { heading, intro, root } };
        DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom);
        dock.Children.Add(top); dock.Children.Add(foot); dock.Children.Add(scroll);
        Content = new Border { Margin = new Thickness(10), Padding = new Thickness(18), Classes = { "panel" }, Child = dock };
        Reload(currentProject);
    }

    private void Reload(string? current = null)
    {
        var projects = ProjectInfo.ListProjects();
        _list.ItemsSource = projects;
        _message.Text = projects.Count == 0 ? "No projects yet. Make one with New Project..."
            : current != null ? "Open: " + current : "";
    }

    private async Task NewAsync()
    {
        var made = await new NewProjectWindow().ShowDialog<ProjectInfo?>(this);
        if (made != null) Close(new ProjectChoice(made, false));
    }

    private async Task BrowseAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose a project folder (it contains project.json)", AllowMultiple = false,
        });
        var folder = folders.Count == 1 ? folders[0].TryGetLocalPath() : null;
        if (folder == null) return;
        var project = ProjectInfo.Load(folder);
        if (project == null)
        {
            // A folder made by hand: the project's folders are added beside its files, which stay where they are.
            if (!await AskAsync("Make this a project?", $"{folder} is not a project yet (it has no project.json). Make it one? Its files stay where they are; the project's folders are added beside them."))
                return;
            project = ProjectTools.Adopt(folder);
        }
        Close(new ProjectChoice(project, false));
    }

    private async Task OpenRootAsync()
    {
        try
        {
            Directory.CreateDirectory(ProjectInfo.DefaultProjectsRoot);
            await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(ProjectInfo.DefaultProjectsRoot));
        }
        catch (Exception ex) { _message.Text = "Could not open the folder: " + ex.Message; }
    }

    private async Task<bool> AskAsync(string title, string text)
    {
        var yes = new Button { Content = "MAKE IT A PROJECT" };
        var no = new Button { Content = "CANCEL", Classes = { "ghost" } };
        var win = new Window
        {
            Title = title, Width = 480, Height = 240, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel { Margin = new Thickness(18), Spacing = 14, Children =
            {
                new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { no, yes } },
            } },
        };
        win[!BackgroundProperty] = this.GetResourceObservable("ShellGradientBrush").ToBinding();
        yes.Click += (_, _) => win.Close(true);
        no.Click += (_, _) => win.Close(false);
        return await win.ShowDialog<bool>(this);
    }
}
