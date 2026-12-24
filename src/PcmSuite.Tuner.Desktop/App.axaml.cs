using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using PcmSuite.Base.UI.Services;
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
            var vm = new MainWindowViewModel();
            var window = new MainWindow { DataContext = vm };
            desktop.MainWindow = window;
            // A BIN given on the command line (or by double-clicking it) opens once the window is up.
            string? file = desktop.Args?.FirstOrDefault(a => !a.StartsWith('-'));
            if (file is not null)
            {
                window.Opened += async (_, _) => await vm.OpenFromHostAsync(file);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
