using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using PcmSuite.Base.UI.Services;

namespace PcmLogger;

public partial class App : global::Avalonia.Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // The program's own name (header, About), its own settings folder, and the plain look of the PCM Logger until the person picks another.
        AppIdentity.Name = "PcmLogger";
        AppFolders.DataFolderOverride = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PcmLoggerApp");
        ThemeSettings.DefaultStyle = ThemeSettings.Classic;
        ThemeSettings.Apply(ThemeSettings.Load());

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();

        base.OnFrameworkInitializationCompleted();
    }
}
