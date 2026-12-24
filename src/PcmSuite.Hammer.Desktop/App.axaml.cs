using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using PcmSuite.Base.UI.Services;

namespace PcmHammer;

public partial class App : global::Avalonia.Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        AppIdentity.Name = "PcmHammer";
        AppFolders.DataFolderOverride = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PcmHammerApp");
        ThemeSettings.DefaultStyle = ThemeSettings.Classic;
        ThemeSettings.Apply(ThemeSettings.Load());

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();

        base.OnFrameworkInitializationCompleted();
    }
}
