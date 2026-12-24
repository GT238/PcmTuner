using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PcmHacking;
using PCMHammerAvalonia.Models;
using PCMHammerAvalonia.ViewModels;
using PcmSuite.Base.UI.Services;
using PcmSuite.Base.UI.Views;
using PcmSuite.Hammer.UI.Views;

namespace PcmSuite.Hammer.UI.Services;

/// <summary>
/// The flasher as a module a program hosts inside the shared frame (header and menu bar from the Base UI), the way the Logger is hosted. It builds the
/// flasher's screen over PCM Hammer's own view-model, shows the Base's Device Connection picker and hands the chosen device to the flasher, adds the
/// flasher's box to the Settings page, and supplies the Flasher menu. It adds no flashing of its own.
/// </summary>
public sealed partial class HammerHost : ObservableObject, IDeviceSettingsHost, IDeviceUser, IModulePage
{
    private readonly Func<Window?> _owner;
    private readonly FlasherBridge _bridge;

    /// <summary>PCM Hammer's flasher view-model: the device, the operations, the logs and the status.</summary>
    public MainWindowViewModel Flasher { get; }

    /// <summary>The flasher's screen.</summary>
    public HammerView View { get; }

    /// <summary>The "Flasher" menu for the shell's module-menu slot.</summary>
    public MenuItem Menu { get; }

    /// <summary>Opens the Device Connection dialog (the Base's picker).</summary>
    public IAsyncRelayCommand DeviceConnectionCommand { get; }

    /// <summary>Shows or hides the Settings page.</summary>
    public IRelayCommand<bool> ShowSettingsCommand { get; }

    string IModulePage.Title => "Flasher";

    Control IModulePage.View => View;

    string IDeviceUser.Name => "The flasher";

    bool IDeviceUser.HoldsDevice => Flasher.Vehicle != null;

    /// <summary>Another part wants the adapter. Let go of it, unless a read, a write or a connect is in progress: that must finish first.</summary>
    Task<bool> IDeviceUser.ReleaseDeviceAsync(Action<string> reason)
    {
        if (Flasher.IsOperationRunning || Flasher.IsRestoringDevice)
        {
            reason("The flasher is working on the PCM. Wait for it to finish (or cancel it) before using the Logger.");
            return Task.FromResult(false);
        }

        _bridge.Release();
        Flasher.StatusText = "Ready";
        return Task.FromResult(true);
    }

    /// <summary>The same command, under the name the Base's Device box on the Settings page binds to (it finds public properties by name).</summary>
    public System.Windows.Input.ICommand ShowDeviceConnectionCommand => DeviceConnectionCommand;

    /// <summary>A short description of the chosen interface, from PCM Hammer's saved settings.</summary>
    public string DeviceSummary
    {
        get
        {
            AppSettings s = Flasher.PersistedSettings;
            if (string.IsNullOrEmpty(s.SavedDeviceType) || s.SavedDeviceType == DeviceConfiguration.Constants.DeviceCategoryNone) return "No interface chosen";
            return s.SavedDeviceType == DeviceConfiguration.Constants.DeviceCategorySerial
                ? (string.IsNullOrEmpty(s.SavedSerialDevice) ? "Serial" : s.SavedSerialDevice) + " on " + s.SavedSerialPort
                : s.SavedJ2534Device;
        }
    }

    /// <param name="owner">The window that owns dialogs (the Device Connection picker).</param>
    public HammerHost(Func<Window?> owner)
    {
        _owner = owner;
        Flasher = new MainWindowViewModel();
        _bridge = new FlasherBridge(Flasher);
        DeviceConnectionCommand = new AsyncRelayCommand(ShowDeviceConnectionAsync, () => !Flasher.IsOperationRunning && !Flasher.IsRestoringDevice);
        Flasher.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainWindowViewModel.IsOperationRunning) or nameof(MainWindowViewModel.IsRestoringDevice))
                DeviceConnectionCommand.NotifyCanExecuteChanged();
        };

        View = new HammerView { DataContext = Flasher, SettingsContext = this, DeviceConnectionCommand = DeviceConnectionCommand };
        ShowSettingsCommand = new RelayCommand<bool>(View.ShowSettings);
        Menu = BuildMenu();
        HammerSettingsSections.Register(this);
        DeviceChoices.Chosen += OnDeviceChosen;
    }

    /// <summary>An interface chosen in the Logger becomes the flasher's saved choice too. It is only remembered: the flasher keeps whatever device it has open.</summary>
    private void OnDeviceChosen(object source, DeviceChoice choice)
    {
        if (ReferenceEquals(source, this)) return;
        AppSettings saved = Flasher.PersistedSettings;
        if (choice.NoInterface)
        {
            saved.SavedDeviceType = DeviceConfiguration.Constants.DeviceCategoryNone;
            saved.SavedSerialPort = saved.SavedSerialDevice = saved.SavedJ2534Device = string.Empty;
        }
        else
        {
            saved.SavedDeviceType = choice.UseJ2534 ? DeviceConfiguration.Constants.DeviceCategoryJ2534 : DeviceConfiguration.Constants.DeviceCategorySerial;
            saved.SavedSerialPort = choice.UseJ2534 ? string.Empty : choice.PortName ?? string.Empty;
            saved.SavedSerialDevice = choice.UseJ2534 ? string.Empty : choice.SerialDeviceType ?? string.Empty;
            saved.SavedJ2534Device = choice.UseJ2534 ? choice.J2534Device ?? string.Empty : string.Empty;
        }
        saved.SavedDevice4xCommunicationEnabled = choice.Enable4x;
        Flasher.SavePersistedSettings();
        OnPropertyChanged(nameof(DeviceSummary));
    }

    /// <summary>
    /// Device Connection: lets go of the current device so the picker can open its port, shows the Base picker, and on OK opens and initializes the choice, saves it in
    /// PCM Hammer's settings and gives it to the flasher. A cancelled or failed choice brings the previous device back, as PCM Hammer's own picker does.
    /// </summary>
    public async Task ShowDeviceConnectionAsync()
    {
        if (Flasher.IsOperationRunning || Flasher.IsRestoringDevice) return;
        if (_owner() is not Window owner) return;

        AppSettings saved = Flasher.PersistedSettings;
        bool hadDevice = Flasher.Vehicle != null;
        bool had4x = Flasher.Vehicle?.Enable4xReadWrite ?? false;
        ILogger log = _bridge.Logger;
        bool connected = false;

        _bridge.Release();
        Flasher.StatusText = "Selecting Device...";
        try
        {
            IReadOnlyList<DevicePort> ports = PortDiscovery.GetPorts(log).Select(p => new DevicePort(p.PortName, p.Name)).ToList();
            IReadOnlyList<string> j2534 = J2534Names(log);
            bool windows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
            var dialog = new DeviceSelectDialog(
                new HammerDeviceProbe(log), ports, j2534, windows,
                saved.SavedDeviceType == DeviceConfiguration.Constants.DeviceCategoryJ2534,
                Empty(saved.SavedSerialPort), Empty(saved.SavedSerialDevice), Empty(saved.SavedJ2534Device),
                saved.SavedDevice4xCommunicationEnabled,
                saved.SavedDeviceType == DeviceConfiguration.Constants.DeviceCategoryNone,
                DeviceArbiter.HeldByAnother(this));   // the Logger has the port open: the dialog cannot Test or Auto Detect until it lets go
            await dialog.ShowDialog(owner);
            if (!dialog.Accepted) return;

            if (dialog.NoInterface)
            {
                // "None" is a choice: stay disconnected, and remember it so the next start does not try to reconnect anything.
                saved.SavedDeviceType = DeviceConfiguration.Constants.DeviceCategoryNone;
                saved.SavedSerialPort = saved.SavedSerialDevice = saved.SavedJ2534Device = string.Empty;
                Flasher.SavePersistedSettings();
                log.AddDebugMessage("No interface selected.");
                return;
            }

            if (!await DeviceArbiter.AcquireAsync(this))
            {
                log.AddUserMessage(DeviceArbiter.Refusal ?? "The adapter is in use.");
                return;
            }

            Flasher.StatusText = "Opening the device...";
            Device? device = await HammerDevices.OpenAsync(!dialog.UseJ2534, dialog.PortName, dialog.DeviceType, dialog.J2534DeviceType, log);
            if (device == null)
            {
                log.AddUserMessage("Could not open the chosen device. Use Device Connection to choose another.");
                return;
            }

            Task<bool> initialize = device.Initialize();
            if (!await initialize.AwaitWithTimeout(TimeSpan.FromSeconds(20)) || !initialize.Result)
            {
                try { device.Dispose(); } catch (Exception) { /* the open failed; nothing more to release */ }
                log.AddUserMessage("Unable to initialize " + device.GetDeviceType() + ". Use Device Connection to choose another.");
                return;
            }

            saved.SavedDeviceType = dialog.UseJ2534 ? DeviceConfiguration.Constants.DeviceCategoryJ2534 : DeviceConfiguration.Constants.DeviceCategorySerial;
            saved.SavedSerialPort = dialog.UseJ2534 ? string.Empty : dialog.PortName ?? string.Empty;
            saved.SavedSerialDevice = dialog.UseJ2534 ? string.Empty : dialog.DeviceType ?? string.Empty;
            saved.SavedJ2534Device = dialog.UseJ2534 ? dialog.J2534DeviceType ?? string.Empty : string.Empty;
            saved.SavedDevice4xCommunicationEnabled = dialog.Enable4x;
            Flasher.SavePersistedSettings();
            DeviceChoices.Publish(this, new DeviceChoice(false, dialog.UseJ2534, dialog.PortName, dialog.DeviceType, dialog.J2534DeviceType, dialog.Enable4x));
            _bridge.Use(device, dialog.Enable4x);
            connected = true;
        }
        catch (Exception exception)
        {
            _bridge.Logger.AddDebugMessage("Device Connection failed: " + exception);
            Flasher.StatusText = "Error selecting device: " + exception.Message;
            return;
        }
        finally
        {
            // Closing the picker without choosing must not leave the person disconnected.
            if (hadDevice && !connected && Flasher.Vehicle == null) await _bridge.ReconnectSavedAsync(had4x);
            Flasher.StatusText = "Ready";
            OnPropertyChanged(nameof(DeviceSummary));
        }
    }

    /// <summary>
    /// What to do when the program closes: save the Results and Debug logs if the settings ask for it (as PCM Hammer's own window does), then let go of the
    /// adapter so the port is free for the next program.
    /// </summary>
    public async Task ShutdownAsync()
    {
        await Flasher.HandleApplicationShutdownAsync();
        try { _bridge.Release(); }
        catch (Exception exception) { _bridge.Logger.AddDebugMessage("Releasing the device on close: " + exception.Message); }
    }

    private static string? Empty(string value) => string.IsNullOrEmpty(value) ? null : value;

    private static IReadOnlyList<string> J2534Names(ILogger log)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return Array.Empty<string>();
        try { return J2534DeviceFinder.FindInstalledJ2534DLLs(log).Select(d => d.Name).ToList(); }
        catch (Exception) { return Array.Empty<string>(); }
    }

    private MenuItem BuildMenu()
    {
        MenuItem Item(string header, System.Windows.Input.ICommand command) => new() { Header = header, Command = command };

        return new MenuItem
        {
            Header = "_Flasher",
            ItemsSource = new object[]
            {
                new MenuItem { Header = "_Flasher Screen", Command = ShowSettingsCommand, CommandParameter = false },
                Item("Device _Connection...", DeviceConnectionCommand),
                new Separator(),
                Item("_Read Entire PCM", Flasher.ReadPCMCommand),
                Item("_Verify Entire PCM", Flasher.VerifyPCMCommand),
                Item("Change _VIN", Flasher.ChangeVINCommand),
                new Separator(),
                Item("Write _Parameters", Flasher.WriteParametersCommand),
                Item("Write _OS, Calibration & Boot", Flasher.WriteOSCalibrationBootCommand),
                Item("Write _Full Flash (Clone)", Flasher.WriteFullFlashCloneCommand),
                new Separator(),
                Item("_Test File Checksums...", Flasher.TestFileChecksumsCommand),
                Item("Brute Force _Unlock...", Flasher.BruteForceUnlockCommand),
                new Separator(),
                Item("_Halt Running Kernel", Flasher.HaltRunningKernelCommand),
                new Separator(),
                Item("Save _Results Log", Flasher.SaveResultsLogCommand),
                Item("Save _Debug Log", Flasher.SaveDebugLogCommand),
            },
        };
    }
}
