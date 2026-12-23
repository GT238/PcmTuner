using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.VisualTree;
using PcmSuite.Base.UI.Views;
using Stream = System.IO.Stream;
using StreamReader = System.IO.StreamReader;
using TextWrapping = Avalonia.Media.TextWrapping;

namespace PCMLoggerAvalonia.Controls;

/// <summary>
/// The manual: Assets/help.md, drawn by <see cref="MarkdownView"/>. It is the content of the Help tab on both the
/// desktop and the phone. It is read when the tab is first shown, and again if the theme changes (the colours of its
/// links follow the theme).
/// </summary>
public sealed class HelpView : UserControl
{
    private readonly MarkdownView _view = new();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        if (this.Content != null)
        {
            return;
        }

        this.Content = _view;
        this.ActualThemeVariantChanged += (_, _) => this.Load();
        this.Load();
    }

    /// <summary>The text of the Logger's manual (Assets/help.md in this assembly). Hosts that build their own help window use it.</summary>
    public static string ReadManual()
    {
        // The resource is addressed by this assembly's own name, so it is found whatever the project is called.
        Uri resource = new($"avares://{typeof(HelpView).Assembly.GetName().Name}/Assets/help.md", UriKind.Absolute);
        using Stream stream = AssetLoader.Open(resource);
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }

    private void Load()
    {
        try
        {
            _view.Render(ReadManual());
        }
        catch (Exception exception)
        {
            this.Content = new TextBlock
            {
                Text = "The help page could not be shown: " + exception.Message
                    + " The same text is in Apps/UI/Avalonia/PCMLoggerAvalonia/Assets/help.md in the source.",
                Margin = new Thickness(16),
                TextWrapping = TextWrapping.Wrap,
            };
        }
    }
}
