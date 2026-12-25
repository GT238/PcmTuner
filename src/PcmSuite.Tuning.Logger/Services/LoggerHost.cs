using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using PcmSuite.Base.UI.Services;
using PcmSuite.Connection;
using PCMLoggerAvalonia.ViewModels;
using PCMLoggerAvalonia.Views;

namespace PCMLoggerAvalonia.Services;

/// <summary>
/// The Logger as a module a program hosts inside the shared frame (header and menu bar from the Base UI). It builds the Logger's screen,
/// shows its pages by name, wires the Device Connection dialog, and supplies the Logger menu, so the Tuner and the standalone PcmLogger
/// use the same one. It adds no logging of its own: everything it drives is the Logger view-model on top of PcmLibrary.
/// </summary>
public sealed class LoggerHost : IDeviceUser
{
    private readonly Func<Window?> _owner;

    /// <summary>The Logger's view-model: the values, recording, trouble codes and settings.</summary>
    public MainWindowViewModel Logger { get; }

    /// <summary>The Logger's screen: the tabs (Parameters, Live Values, Debug, Dashboard, Monitors, Trouble Codes, Help) and the Settings page.</summary>
    public MainView View { get; }

    /// <summary>The "Logger" menu for the shell's module-menu slot. Items that show a page also raise <see cref="PageShown"/>.</summary>
    public MenuItem Menu { get; }

    /// <summary>Show a Logger page by name ("Parameters", "Live Values", "Dashboard", "Monitors", "Trouble Codes", "Settings"); the parameter is the name.</summary>
    public ICommand ShowPageCommand { get; }

    /// <summary>Open the Device Connection dialog.</summary>
    public ICommand DeviceConnectionCommand { get; }

    /// <summary>Raised whenever a page is asked for, so a program that shows other things as well (the Tuner's tables) can bring the Logger forward first.</summary>
    public event Action<string?>? PageShown;

    private void OnDeviceChosen(object source, DeviceChoice choice)
    {
        if (ReferenceEquals(source, Logger)) return;
        Logger.NoInterface = choice.NoInterface;
        Logger.UseJ2534 = choice.UseJ2534;
        Logger.SelectedPortName = choice.PortName;
        Logger.SelectedDeviceType = choice.SerialDeviceType;
        Logger.SelectedJ2534Device = choice.J2534Device;
        Logger.Enable4x = choice.Enable4x;
        Logger.UpdateDeviceSummary();
        Logger.SaveDeviceSelection();
    }

    /// <param name="logger">The Logger view-model to host.</param>
    /// <param name="owner">The window that owns dialogs (the Device Connection picker).</param>
    /// <param name="connectOnLaunchByDefault">Whether to connect at startup until the person chooses otherwise.</param>
    public LoggerHost(MainWindowViewModel logger, Func<Window?> owner, bool connectOnLaunchByDefault = false)
    {
        Logger = logger;
        _owner = owner;
        logger.ShowConnectButton = false;   // the shared header has the Connect button
        logger.ShowSettingsTab = false;     // the Settings page is opened from the Configuration menu instead

        View = new MainView { DataContext = logger };
        ShowPageCommand = new RelayCommand<string?>(ShowPage);
        DeviceConnectionCommand = new AsyncRelayCommand(ShowDeviceConnectionAsync);
        logger.DeviceConnectionRequested = ShowDeviceConnectionAsync;
        // The Logger and the flasher share one adapter: whoever connects second makes the first let go.
        logger.BeforeConnectAsync = () => DeviceArbiter.AcquireAsync(this);
        logger.BeforeConnectRefusal = () => DeviceArbiter.Refusal;
        logger.AdapterHeldElsewhere = () => DeviceArbiter.HeldByAnother(this);
        // Greyed out while the flasher is in the middle of an operation, with the reason.
        DeviceArbiter.Register(this);
        DeviceArbiter.BusyChanged += () => Avalonia.Threading.Dispatcher.UIThread.Post(() => Logger.AdapterBusyReason = DeviceArbiter.BusyReasonFor(this));
        // An interface chosen in the flasher becomes the Logger's choice too (it is remembered; nothing connects).
        DeviceChoices.Chosen += OnDeviceChosen;
        Menu = BuildMenu();

        // Connect at startup when that is chosen (or is this program's default); a failed connect just says why in the status line.
        logger.ApplyConnectOnLaunchDefault(connectOnLaunchByDefault);
        if (logger.ConnectOnLaunch && !logger.NoInterface && MainWindowViewModel.DevicesAvailable)
            Dispatcher.UIThread.Post(async () => { try { await logger.ConnectCommand.ExecuteAsync(null); } catch (Exception) { /* shown in the status line */ } }, DispatcherPriority.Background);

        // The first tab is the hidden Settings page, so start on Parameters once the view is on screen.
        Dispatcher.UIThread.Post(() => SelectTab("Parameters"), DispatcherPriority.Loaded);
    }

    string IDeviceUser.Name => "The Logger";

    bool IDeviceUser.HoldsDevice => Logger.IsConnected;

    string? IDeviceUser.ReleaseWarning => Logger.IsRecording
        ? "The Logger is recording a log. Taking the adapter stops the Logger and ends the recording."
        : Logger.IsLogging ? "The Logger is logging. Taking the adapter stops it." : null;

    string? IDeviceUser.BusyReason => null;   // the Logger can always let go

    async Task<bool> IDeviceUser.ReleaseDeviceAsync(Action<string> reason)
    {
        await Logger.ReleaseAdapterAsync();
        return true;
    }

    public Task ShowDeviceConnectionAsync() => View.ShowDeviceDialogAsync(_owner());

    /// <summary>Shows the named page, or just the Logger (null). Settings is shown on its own, without the Logger's header, toolbar or tabs; leaving it for the Logger without a named page lands on Parameters.</summary>
    public void ShowPage(string? page)
    {
        PageShown?.Invoke(page);
        bool wasSettings = Logger.IsSettingsPage;
        Logger.IsSettingsPage = page == "Settings";
        if (page == null && wasSettings) page = "Parameters";
        if (page == null) return;
        if (page == "Dashboard") Logger.ShowDashboard = true;
        if (page == "Monitors") Logger.ShowMonitors = true;
        Dispatcher.UIThread.Post(() => SelectTab(page), DispatcherPriority.Loaded);
    }

    /// <summary>Logger > Load Log for Playback: shows the Monitors page and asks for a saved log, which then plays back there.</summary>
    public void LoadLogForPlayback()
    {
        ShowPage("Monitors");
        Logger.LoadLogCommand.Execute(null);
    }

    // The tab bar is the screen's first TabControl; the page is picked by its header.
    private void SelectTab(string page)
    {
        var tabs = View.GetVisualDescendants().OfType<TabControl>().FirstOrDefault();
        var item = tabs?.Items.OfType<TabItem>().FirstOrDefault(t => (t.Header as string) == page);
        if (tabs != null && item != null) tabs.SelectedItem = item;
    }

    private MenuItem BuildMenu()
    {
        MenuItem Page(string name) => new() { Header = name, Command = ShowPageCommand, CommandParameter = name };
        MenuItem Bound(string property, ICommand command)
        {
            var item = new MenuItem { Command = command };
            item.Bind(MenuItem.HeaderProperty, new Binding(property) { Source = Logger });
            return item;
        }

        var record = Bound(nameof(MainWindowViewModel.RecordButtonText), Logger.ToggleRecordingCommand);
        record.Bind(MenuItem.IsEnabledProperty, new Binding(nameof(MainWindowViewModel.IsLogging)) { Source = Logger });

        var menu = new MenuItem { Header = "_Logger" };
        foreach (var item in new Control[]
        {
            Page("Parameters"), Page("Live Values"), Page("Dashboard"), Page("Monitors"), Page("Trouble Codes"),
            new Separator(),
            new MenuItem { Header = "Load Log for Playback...", Command = new RelayCommand(LoadLogForPlayback) },
            new Separator(),
            Bound(nameof(MainWindowViewModel.StartStopButtonText), Logger.ToggleLoggingCommand),
            record,
            new Separator(),
            new MenuItem { Header = "Open Setup...", Command = Logger.OpenSetupCommand },
            new MenuItem { Header = "Save Setup...", Command = Logger.SaveSetupCommand },
            new Separator(),
            new MenuItem { Header = "Read Trouble Codes", Command = Logger.ReadCodesCommand },
        })
            menu.Items.Add(item);
        return menu;
    }
}
