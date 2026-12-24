using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using CommunityToolkit.Mvvm.Input;
using PcmSuite.Base.UI.Services;
using PcmSuite.Base.UI.Views;
using PcmSuite.Hammer.UI.Services;

namespace PcmHammer;

/// <summary>The standalone PcmHammer: the Base frame (header and menu bar) around the flasher's screen. Everything the flasher does comes from <see cref="HammerHost"/>.</summary>
public partial class MainWindow : Window
{
    private readonly HammerHost _hammer;

    public MainWindow()
    {
        InitializeComponent();
        _hammer = new HammerHost(() => this);
        DataContext = _hammer.Flasher;
        FlasherHost.Content = _hammer.View;

        Menu.ModuleMenus.Add(_hammer.Menu);
        DeviceItem.Command = _hammer.DeviceConnectionCommand;
        SettingsItem.Command = _hammer.ShowSettingsCommand;
        SettingsItem.CommandParameter = true;
        Menu.CreditsCommand = new RelayCommand(() => new CreditsWindow().Show(this));
        Menu.AboutCommand = new RelayCommand(ShowAbout);
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F1), Command = new RelayCommand(() => new HelpWindow().Show(this)) });
    }

    private void Exit_Click(object? sender, RoutedEventArgs e) => Close();

    private void Help_Click(object? sender, RoutedEventArgs e) => new HelpWindow().Show(this);

    private void ShowAbout()
    {
        string version = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "";
        new InfoWindow("About " + AppIdentity.Name, AppIdentity.Name + "\n" + AppIdentity.Subtitle + "\nVersion " + version).ShowDialog(this);
    }
}
