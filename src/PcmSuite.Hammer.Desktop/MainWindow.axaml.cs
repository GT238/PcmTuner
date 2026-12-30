using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using System.Linq;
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
        // The header shows the chosen interface (click it for Device Connection), as every program does; the flasher connects only while it works.
        Strip.DeviceCommand = _hammer.DeviceConnectionCommand;
        Strip.DeviceText = _hammer.DeviceSummary;
        _hammer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(HammerHost.DeviceSummary)) Dispatcher.UIThread.Post(() => Strip.DeviceText = _hammer.DeviceSummary);
        };
        // The flasher is this program's only screen, so its menu has no "Flasher Screen" item. Settings is a switch instead: choosing it again, or
        // choosing anything from the Flasher menu, brings the flasher back.
        _hammer.HideScreenItem();
        SettingsItem.ToggleType = MenuItemToggleType.CheckBox;
        SettingsItem.Command = new RelayCommand(() =>
        {
            _hammer.ShowSettingsCommand.Execute(!_hammer.View.SettingsShown);
            Dispatcher.UIThread.Post(() => SettingsItem.IsChecked = _hammer.View.SettingsShown);
        });
        _hammer.Menu.AddHandler(MenuItem.ClickEvent, (object? _, RoutedEventArgs e) =>
        {
            if (e.Source is MenuItem item && !item.Items.OfType<MenuItem>().Any())
            {
                _hammer.ShowSettingsCommand.Execute(false);
                SettingsItem.IsChecked = false;
            }
        }, RoutingStrategies.Bubble, true);
        Menu.CreditsCommand = new RelayCommand(() => new CreditsWindow().Show(this));
        Menu.AboutCommand = new RelayCommand(ShowAbout);
        Closing += OnClosing;
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F1), Command = new RelayCommand(() => new HelpWindow().Show(this)) });
    }

    private bool _closed, _closing;

    // Closing waits for the logs to be saved and the adapter released, then closes again.
    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closed) return;
        e.Cancel = true;
        if (_closing) return;   // a second click on X while the first close is still working
        _closing = true;
        await _hammer.ShutdownAsync();
        _closed = true;
        Close();
    }

    private void Exit_Click(object? sender, RoutedEventArgs e) => Close();

    private void Help_Click(object? sender, RoutedEventArgs e) => new HelpWindow().Show(this);

    private void ShowAbout()
    {
        string version = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "";
        new InfoWindow("About " + AppIdentity.Name, AppIdentity.Name + "\n" + AppIdentity.Subtitle + "\nVersion " + version).ShowDialog(this);
    }
}
