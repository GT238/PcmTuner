using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using PcmSuite.Tuner.UI.Services;
using PcmSuite.Tuner.UI.ViewModels;
using PcmSuite.Tuner.UI.Views;

namespace PcmSuite;

public partial class App : global::Avalonia.Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        ThemeSettings.Apply(ThemeSettings.Load());
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow { DataContext = new MainWindowViewModel() };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
