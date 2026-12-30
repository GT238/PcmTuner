using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using CommunityToolkit.Mvvm.Input;
using PCMLoggerAvalonia.Services;
using PCMLoggerAvalonia.ViewModels;
using PcmSuite.Base.UI.Services;
using PcmSuite.Base.UI.Views;

namespace PcmLogger;

/// <summary>
/// The standalone PcmLogger: the Base frame (header and menu bar) around the Logger's own screen. Everything the Logger does comes from
/// <see cref="LoggerHost"/>; this window only fills the frame's slots.
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _logger = new();

    public MainWindow()
    {
        InitializeComponent();

        PlatformPaths.ResourceDirectory = Path.Combine(AppContext.BaseDirectory, "LiveData");
        _logger.ApplyLogFolderDefault(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PcmLogger", "Live logs"));
        if (!MainWindowViewModel.DevicesAvailable)
            _logger.StatusText = "Reading values from a PCM is available on Windows for now.";

        DataContext = _logger;   // the header chips and the Connect button bind to the Logger
        var host = new LoggerHost(_logger, () => this, connectOnLaunchByDefault: true);
        LiveHost.Content = host.View;

        Menu.ModuleMenus.Add(host.Menu);
        DeviceItem.Command = host.DeviceConnectionCommand;
        Strip.DeviceCommand = host.DeviceConnectionCommand;
        SettingsItem.Command = host.ShowPageCommand;
        SettingsItem.CommandParameter = "Settings";
        Menu.CreditsCommand = new RelayCommand(() => new CreditsWindow().Show(this));
        Menu.AboutCommand = new RelayCommand(ShowAbout);

        LoggerHelpAndCredits.Register();
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F1), Command = new RelayCommand(() => new HelpWindow().Show(this)) });

        Closed += (_, _) => _logger.Shutdown();   // stop logging and let go of the adapter
    }

    private void Exit_Click(object? sender, RoutedEventArgs e) => Close();

    private void Help_Click(object? sender, RoutedEventArgs e) => new HelpWindow().Show(this);

    private void ShowAbout()
    {
        string version = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "";
        new InfoWindow("About " + AppIdentity.Name, AppIdentity.Name + "\n" + AppIdentity.Subtitle + "\nVersion " + version).ShowDialog(this);
    }
}
