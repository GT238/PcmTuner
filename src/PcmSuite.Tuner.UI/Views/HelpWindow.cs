using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using PCMLoggerAvalonia.Controls;

namespace PcmSuite.Tuner.UI.Views;

/// <summary>The manual for the Tuner and the Logger (Assets/tuner-help.md), drawn without a web view so menus and dialogs are never hidden behind it.</summary>
public sealed class HelpWindow : Window
{
    public HelpWindow()
    {
        Title = "Help - The Tuner and the Logger";
        Width = 940; Height = 780; MinWidth = 520; MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this[!BackgroundProperty] = this.GetResourceObservable("ShellGradientBrush").ToBinding();

        var view = new MarkdownView();
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://PcmSuite.Tuner.UI/Assets/tuner-help.md"));
            using var reader = new StreamReader(stream);
            view.Render(reader.ReadToEnd());
            Content = view;
        }
        catch (Exception ex)
        {
            Content = new TextBlock
            {
                Text = "The help page could not be shown: " + ex.Message,
                Margin = new Thickness(16),
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            };
        }
    }
}
