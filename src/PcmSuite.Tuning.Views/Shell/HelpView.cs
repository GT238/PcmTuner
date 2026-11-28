using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using PcmSuite.Tune;

namespace PcmSuite;

/// <summary>One topic of the Help tab: a key to refer to it, its title in the list, and the HTML file in the Help folder.</summary>
public sealed record HelpTopic(string Key, string Title, string File);

/// <summary>One line in the "How do I...?" list or the search results: what to do, a little detail, and the topic and section that answer it.</summary>
public sealed record HelpTask(string Title, string Detail, string Topic, string? Anchor);

/// <summary>
/// The Help tab: a topic list over one web view, with a search box and a "How do I...?" list. The program that hosts it says which
/// topics and tasks it has: the standalone Tuner shows its own manual, the suite adds its welcome page and PCM Hammer's help.
/// </summary>
public sealed class HelpView : UserControl
{
    private readonly IReadOnlyList<HelpTopic> topics;
    private readonly IReadOnlyList<HelpTask> tasks;

    private readonly ComboBox picker = new() { HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 260 };
    private readonly TextBox search = new()
    {
        PlaceholderText = "Ask a question or type a few words, for example: save the file",
        HorizontalAlignment = HorizontalAlignment.Stretch,
    };

    private readonly Expander quick = new() { Header = "How do I...?", IsExpanded = false, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly ListBox list = new() { MaxHeight = 280 };
    private readonly HelpSearch index = new();
    private IReadOnlyList<HelpTask> shown;
    private readonly HtmlPageView page = new();
    private bool showing;
    private string currentKey;
    private string? currentAnchor;

    /// <param name="topics">The pages to offer, the first one shown to begin with. At least one.</param>
    /// <param name="tasks">The "How do I...?" lines; each names one of the topics.</param>
    public HelpView(IReadOnlyList<HelpTopic> topics, IReadOnlyList<HelpTask> tasks)
    {
        if (topics.Count == 0)
        {
            throw new ArgumentException("The help view needs at least one topic.", nameof(topics));
        }

        this.topics = topics;
        this.tasks = tasks;
        this.shown = tasks;
        this.currentKey = topics[0].Key;

        foreach (HelpTopic topic in this.topics)
        {
            this.picker.Items.Add(topic.Title);
        }

        this.picker.SelectionChanged += (_, _) =>
        {
            if (!this.showing && this.picker.SelectedIndex >= 0)
            {
                this.Render(this.topics[this.picker.SelectedIndex].Key, null);
            }
        };

        // The search covers every page; it is built once, from the same files the pages show.
        foreach (HelpTopic topic in this.topics)
        {
            this.index.AddPage(topic.Key, topic.Title, Read(Path.Combine(AppContext.BaseDirectory, "Help", topic.File)));
        }

        this.list.ItemTemplate = new FuncDataTemplate<HelpTask>((entry, _) =>
            entry == null
                ? null
                : new StackPanel
                {
                    Margin = new Thickness(2, 4),
                    Children =
                    {
                        new TextBlock { Text = entry.Title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                        new TextBlock { Text = entry.Detail, Opacity = 0.7, FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = entry.Detail.Length > 0 },
                    },
                });
        this.list.ItemsSource = this.tasks;
        this.list.SelectionChanged += (_, _) =>
        {
            if (this.list.SelectedItem is HelpTask entry && entry.Topic.Length > 0)
            {
                this.Open(entry);
            }
        };

        this.quick.Content = this.list;
        this.search.TextChanged += (_, _) => this.UpdateResults();
        this.search.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter && this.shown.Count > 0 && this.shown[0].Topic.Length > 0)
            {
                this.Open(this.shown[0]);
                e.Handled = true;
            }
            else if (e.Key == Avalonia.Input.Key.Escape)
            {
                this.search.Text = string.Empty;
            }
        };

        DockPanel layout = new() { Margin = new Thickness(8) };
        StackPanel top = new() { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(new TextBlock { Text = "Topic", VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 });
        top.Children.Add(this.picker);
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(this.search, Dock.Top);
        this.search.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(this.quick, Dock.Top);
        this.quick.Margin = new Thickness(0, 0, 0, 8);
        layout.Children.Add(top);
        layout.Children.Add(this.search);
        layout.Children.Add(this.quick);
        layout.Children.Add(this.page);
        this.Content = layout;

        this.Show(this.topics[0].Key, null);
    }

    private void Open(HelpTask entry)
    {
        this.Show(entry.Topic, entry.Anchor);
        this.list.SelectedItem = null;   // so the same line can be picked again
        this.quick.IsExpanded = false;
    }

    /// <summary>Typing in the box turns the "How do I...?" list into the matching sections; empty brings the list back.</summary>
    private void UpdateResults()
    {
        string query = this.search.Text?.Trim() ?? string.Empty;
        if (query.Length == 0)
        {
            this.shown = this.tasks;
            this.quick.Header = "How do I...?";
        }
        else
        {
            IReadOnlyList<HelpHit> hits = this.index.Search(query);
            if (hits.Count == 0)
            {
                this.shown = new[] { new HelpTask($"Nothing found for \"{query}\"", "Try other words, or pick a topic above.", string.Empty, null) };
                this.quick.Header = "No results";
            }
            else
            {
                this.shown = hits.Select(h => new HelpTask(h.Section.Title, h.Section.TopicTitle + ": " + h.Snippet, h.Section.Topic, h.Section.Anchor)).ToList();
                this.quick.Header = $"Results ({hits.Count}) - press Enter for the first";
            }

            this.quick.IsExpanded = true;
        }

        this.list.ItemsSource = this.shown;
    }

    /// <summary>Show a topic by its key (the first one when there is no such topic), scrolled to an anchor in it when one is given.</summary>
    public void Show(string topic, string? anchor)
    {
        int index = this.topics.ToList().FindIndex(t => t.Key == topic);
        if (index < 0)
        {
            index = 0;
        }

        this.showing = true;
        this.picker.SelectedIndex = index;
        this.showing = false;
        this.Render(this.topics[index].Key, anchor);
    }

    /// <summary>Show the current topic again from its start (called when the Help tab is opened).</summary>
    public void Refresh() => this.Render(this.currentKey, this.currentAnchor);

    private void Render(string key, string? anchor)
    {
        this.currentKey = key;
        this.currentAnchor = anchor;
        string file = this.topics.First(t => t.Key == key).File;
        string html = Wrap(Read(Path.Combine(AppContext.BaseDirectory, "Help", file)), anchor);
        this.page.Show(html, key);
    }

    private static string Wrap(string document, string? anchor)
    {
        // A whole HTML document (PCM Hammer's page): keep only what is inside its <body>.
        Match body = Regex.Match(document, "<body[^>]*>(.*)</body>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        string content = body.Success ? body.Groups[1].Value : document;

        // An in-page link (href="#section") is treated by the web view as a navigation away from this inline page and
        // does nothing. Make it scroll to the section itself instead.
        content = Regex.Replace(
            content,
            @"<a\b([^>]*?)href=""#([A-Za-z0-9_-]+)""([^>]*)>",
            "<a$1href=\"#$2\" onclick=\"var t=document.getElementById('$2'); if (t) { t.scrollIntoView(); } return false;\"$3>",
            RegexOptions.IgnoreCase);
        // Always start where it was asked to: at the anchor, or at the very top.
        string jump = string.IsNullOrEmpty(anchor)
            ? "<script>window.addEventListener('load',function(){window.scrollTo(0,0);});</script>"
            : "<script>window.addEventListener('load',function(){var t=document.getElementById('" + Regex.Replace(anchor, "[^A-Za-z0-9_-]", string.Empty) + "'); if (t) { t.scrollIntoView(); }});</script>";

        return "<html><head><base target=\"_blank\"/><style>" +
               "* { font-family: sans-serif; } body { max-width: 52em; margin: 1em auto; padding: 0 1em; } " +
               "p, li, dd, dt { font-size: 0.9em; line-height: 1.45; } h1 { margin-top: 0.2em; } h3 { margin-top: 1.4em; } " +
               "h4 { margin-top: 1.1em; margin-bottom: 0.25em; } h4 + p, h4 + ul { margin-top: 0.2em; } " +
               "code { background: rgba(128,128,128,0.2); padding: 0 0.25em; border-radius: 3px; } " +
               "dt { font-weight: bold; margin-top: 0.5em; } dd { margin-left: 1.5em; } " +
               "@media (prefers-color-scheme: dark) { body { background: #202020; color: #e6e6e6; } a { color: #8ab4f8; } }" +
               "</style></head><body>" + content + jump + "</body></html>";
    }

    private static string Read(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : $"<p>Help file not found: {Path.GetFileName(path)}</p>";
        }
        catch (Exception ex)
        {
            return $"<p>Could not read {Path.GetFileName(path)}: {ex.Message}</p>";
        }
    }
}
