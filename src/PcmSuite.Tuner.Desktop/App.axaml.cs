using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace PcmSuite;

public partial class App : global::Avalonia.Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        // PCMSUITE_THEME=light or dark overrides the Windows setting (for checking both looks without changing the system).
        RequestedThemeVariant = Environment.GetEnvironmentVariable("PCMSUITE_THEME")?.ToLowerInvariant() switch
        {
            "light" => global::Avalonia.Styling.ThemeVariant.Light,
            "dark" => global::Avalonia.Styling.ThemeVariant.Dark,
            _ => RequestedThemeVariant,
        };
        WebViewGuard.Install("PcmSuiteTuner");
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow(desktop.Args?.FirstOrDefault(a => !a.StartsWith('-')));
        }

        base.OnFrameworkInitializationCompleted();
    }
}
