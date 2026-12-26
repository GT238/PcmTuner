using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PcmHacking;
using PCMHammerAvalonia.Models;
using PCMHammerAvalonia.ViewModels;
using PcmSuite.Base.UI.Services;
using PcmSuite.Base.UI.Views;
using PcmSuite.Connection;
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
    private readonly List<IAsyncRelayCommand> _operations = new();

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

    string? IDeviceUser.ReleaseWarning => null;   // letting go of the flasher's idle connection costs nothing

    string? IDeviceUser.BusyReason => Flasher.IsOperationRunning || Flasher.IsRestoringDevice
        ? "The flasher is working on the PCM. Wait for it to finish (or cancel it) before using the Logger."
        : null;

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
            {
                DeviceConnectionCommand.NotifyCanExecuteChanged();
                foreach (IAsyncRelayCommand operation in _operations) operation.NotifyCanExecuteChanged();
                DeviceArbiter.NotifyBusyChanged();
            }
        };
        PcmHammerCredits.Register();
        HammerHelp.Register();
        DeviceArbiter.Register(this);
        DeviceArbiter.BusyChanged += () => Dispatcher.UIThread.Post(() => { foreach (IAsyncRelayCommand operation in _operations) operation.NotifyCanExecuteChanged(); });
        BuildOperations();

        View = new HammerView { DataContext = Flasher, SettingsContext = this, DeviceConnectionCommand = DeviceConnectionCommand };
        View.UseOperations(this);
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
            IReadOnlyList<DevicePort> ports = DeviceLists.Ports(log);
            IReadOnlyList<string> j2534 = DeviceLists.J2534Names(log);
            bool windows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
            var dialog = new DeviceSelectDialog(
                new PcmDeviceProbe(log), ports, j2534, windows,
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

            if (!await TakeAdapterAsync()) return;

            Device? device = await OpenInitializedAsync(!dialog.UseJ2534, dialog.PortName, dialog.DeviceType, dialog.J2534DeviceType);
            if (device == null) return;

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
    /// Asks the arbiter for the adapter. When another part had it (the Logger), it has just stopped talking to the PCM, and the PCM does not answer for a few seconds after
    /// that (a device opened straight away finds no PCM), so wait before the caller opens the device. False, with the reason in the Results log, when the adapter was refused.
    /// </summary>
    private async Task<bool> TakeAdapterAsync()
    {
        bool fromAnother = DeviceArbiter.HolderNameFor(this) != null;
        if (!await DeviceArbiter.AcquireAsync(this))
        {
            _bridge.Logger.AddUserMessage(DeviceArbiter.Refusal ?? "The adapter is in use.");
            return false;
        }

        if (fromAnother)
        {
            Flasher.StatusText = "Waiting for the PCM to settle...";
            await Task.Delay(TimeSpan.FromSeconds(6));
        }

        return true;
    }

    /// <summary>Opens and initializes a device (20 seconds at most for the initialize), saying in the Results log what went wrong. Null when it could not be used; nothing is left open then.</summary>
    private async Task<Device?> OpenInitializedAsync(bool serial, string? port, string? serialType, string? j2534)
    {
        ILogger log = _bridge.Logger;
        Flasher.StatusText = "Opening the device...";
        OpenResult opened = await DeviceOpener.OpenAsync(new DeviceChoice(false, !serial, port, serialType, j2534, true), log, s => Flasher.StatusText = s);
        if (opened.Device == null)
        {
            log.AddUserMessage(opened.Problem + " Use Device Connection to choose another.");
            return null;
        }

        return opened.Device;
    }

    /// <summary>
    /// Makes sure the flasher has the adapter: it already does, or it takes it (the Logger lets go) and opens the device saved in PCM Hammer's settings.
    /// False, with the reason in the Results log, when there is no saved device, the adapter cannot be taken, or the device will not open.
    /// </summary>
    private async Task<bool> EnsureConnectedAsync()
    {
        if (Flasher.Vehicle != null) return true;

        AppSettings saved = Flasher.PersistedSettings;
        ILogger log = _bridge.Logger;
        if (string.IsNullOrEmpty(saved.SavedDeviceType) || saved.SavedDeviceType == DeviceConfiguration.Constants.DeviceCategoryNone)
        {
            log.AddUserMessage("No device is chosen. Use Select Device first.");
            return false;
        }

        if (!await TakeAdapterAsync()) return false;

        try
        {
            bool serial = saved.SavedDeviceType == DeviceConfiguration.Constants.DeviceCategorySerial;
            Device? device = await OpenInitializedAsync(serial, Empty(saved.SavedSerialPort), Empty(saved.SavedSerialDevice), Empty(saved.SavedJ2534Device));
            if (device == null) return false;

            _bridge.Use(device, saved.SavedDevice4xCommunicationEnabled);
            return true;
        }
        catch (Exception exception)
        {
            log.AddDebugMessage("Connecting for an operation failed: " + exception);
            Flasher.StatusText = "Error opening device: " + exception.Message;
            return false;
        }
        finally
        {
            if (Flasher.Vehicle == null) Flasher.StatusText = "Ready";
            OnPropertyChanged(nameof(DeviceSummary));
        }
    }

    /// <summary>
    /// Wraps one of PCM Hammer's operations: asks first (always for those that change the PCM or upload a kernel, and for a read-only one only when it would take the adapter from
    /// the Logger), then takes the adapter and runs PCM Hammer's own command. Cancelling the question changes nothing.
    /// </summary>
    private IAsyncRelayCommand Operation(IRelayCommand inner, string title, string message, string confirm, bool danger, bool alwaysAsk)
    {
        var command = new AsyncRelayCommand(async () =>
        {
            if (_owner() is not Window owner) return;
            string? holder = DeviceArbiter.HolderNameFor(this);
            if (alwaysAsk || holder != null)
            {
                string text = message;
                if (holder != null) text += "\n\n" + holder + " has the adapter. It will let go of it so the flasher can use it.";
                string? warning = DeviceArbiter.ReleaseWarningFor(this);
                if (warning != null) text += "\n" + warning;
                if (!await ConfirmDialog.AskAsync(owner, title, text, confirm, danger)) return;
            }

            if (!await EnsureConnectedAsync()) return;
            if (inner.CanExecute(null)) inner.Execute(null);
            else _bridge.Logger.AddUserMessage(title + " is not available right now.");
        }, () => !Flasher.IsOperationRunning && !Flasher.IsRestoringDevice && DeviceArbiter.BusyReasonFor(this) == null);
        _operations.Add(command);
        return command;
    }

    public IAsyncRelayCommand ReadPropertiesCommand { get; private set; } = null!;
    public IAsyncRelayCommand ReadPcmCommand { get; private set; } = null!;
    public IAsyncRelayCommand VerifyPcmCommand { get; private set; } = null!;
    public IAsyncRelayCommand ChangeVinCommand { get; private set; } = null!;
    public IAsyncRelayCommand WritePcmCommand { get; private set; } = null!;
    public IAsyncRelayCommand TestWriteCommand { get; private set; } = null!;
    public IAsyncRelayCommand WriteParametersCommand { get; private set; } = null!;
    public IAsyncRelayCommand WriteOsCalibrationBootCommand { get; private set; } = null!;
    public IAsyncRelayCommand WriteFullFlashCommand { get; private set; } = null!;
    public IAsyncRelayCommand BruteForceUnlockCommand { get; private set; } = null!;
    public IAsyncRelayCommand HaltKernelCommand { get; private set; } = null!;
    public IAsyncRelayCommand BusMonitorCommand { get; private set; } = null!;
    public IAsyncRelayCommand UserDefinedKeyCommand { get; private set; } = null!;
    public IAsyncRelayCommand RecoveryReadCommand { get; private set; } = null!;
    public IAsyncRelayCommand RecoveryWriteCommand { get; private set; } = null!;

    private void BuildOperations()
    {
        const string powerNote = " Keep the power supply connected and do not interrupt it.";
        const string readNote = " The PCM's flash is not changed.";
        ReadPropertiesCommand = Operation(Flasher.ReadPropertiesCommand, "Read Properties", "Read Properties asks the PCM for its operating system, VIN and serial numbers." + readNote, "Read", false, false);
        ReadPcmCommand = Operation(Flasher.ReadPCMCommand, "Read PCM", "Read PCM uploads a kernel to the PCM and reads its whole flash into a file." + readNote, "Read", false, true);
        VerifyPcmCommand = Operation(Flasher.VerifyPCMCommand, "Verify PCM", "Verify PCM uploads a kernel to the PCM and compares its flash with a file you choose." + readNote, "Verify", false, true);
        ChangeVinCommand = Operation(Flasher.ChangeVINCommand, "Change VIN", "Change VIN changes the vehicle identification number stored in the PCM." + powerNote, "Continue", true, true);
        WritePcmCommand = Operation(Flasher.WritePCMCommand, "Write PCM", "Write PCM changes the flash in the PCM. A failed or interrupted write can leave the PCM unusable." + powerNote, "Write", true, true);
        TestWriteCommand = Operation(Flasher.TestWriteCommand, "Test Write", "Test Write runs PCM Hammer's write test on the PCM." + powerNote, "Test Write", true, true);
        WriteParametersCommand = Operation(Flasher.WriteParametersCommand, "Write Parameters", "Write Parameters changes the parameter block in the PCM's flash. A failed or interrupted write can leave the PCM unusable." + powerNote, "Write", true, true);
        WriteOsCalibrationBootCommand = Operation(Flasher.WriteOSCalibrationBootCommand, "Write OS, Calibration & Boot", "This changes the operating system, calibration and boot block in the PCM's flash. A failed or interrupted write can leave the PCM unusable." + powerNote, "Write", true, true);
        WriteFullFlashCommand = Operation(Flasher.WriteFullFlashCloneCommand, "Write Full Flash (Clone)", "This rewrites the whole flash of the PCM. A failed or interrupted write can leave the PCM unusable." + powerNote, "Write", true, true);
        BruteForceUnlockCommand = Operation(Flasher.BruteForceUnlockCommand, "Brute Force Unlock", "Brute Force Unlock tries keys on the PCM to find the one that unlocks it. It can take a long time." + powerNote, "Continue", true, true);
        BusMonitorCommand = Operation(Flasher.OpenBusMonitorCommand, "Bus Monitor", "Bus Monitor listens to the bus and shows the raw messages. It sends nothing to the PCM.", "Open", false, false);
        UserDefinedKeyCommand = Operation(Flasher.UserDefinedKeyCommand, "User Defined Key", "A user-defined key replaces the PCM's usual unlock key for the next operations in this session. Choosing it again removes the key.", "Continue", false, false);
        RecoveryReadCommand = Operation(Flasher.RecoveryReadCommand, "PCM Recovery Read", "PCM Recovery is for a PCM that is stuck in its boot loader and cannot be identified. Recovery Read asks you for the PCM type, uploads a kernel and reads the flash into a file, without detecting the PCM first." + readNote, "Continue", false, true);
        RecoveryWriteCommand = Operation(Flasher.RecoveryWriteCommand, "PCM Recovery Write", "PCM Recovery is for a PCM that is stuck in its boot loader and cannot be identified. Recovery Write asks you for a file and the PCM type, then writes the whole flash without detecting or checking the PCM first. A wrong file or type, or an interrupted write, can leave the PCM unusable." + powerNote, "Continue", true, true);
        HaltKernelCommand = Operation(Flasher.HaltRunningKernelCommand, "Halt Running Kernel", "Halt Running Kernel tells a kernel that is running in the PCM to stop.", "Halt", false, true);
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

    private MenuItem? _screenItem;

    /// <summary>For a program whose only screen is the flasher (the standalone PcmHammer): the menu's "Flasher Screen" item has nowhere to go, so it is hidden.</summary>
    public void HideScreenItem()
    {
        if (_screenItem is not null) _screenItem.IsVisible = false;
    }

    private MenuItem BuildMenu()
    {
        _screenItem = new MenuItem { Header = "_Flasher Screen", Command = ShowSettingsCommand, CommandParameter = false };
        MenuItem Item(string header, System.Windows.Input.ICommand command) => new() { Header = header, Command = command };

        // A check mark that follows whether a key is set; choosing it again removes the key.
        MenuItem KeyItem()
        {
            var item = new MenuItem { Header = "User Defined _Key...", Command = UserDefinedKeyCommand, ToggleType = MenuItemToggleType.CheckBox };
            item.Bind(MenuItem.IsCheckedProperty, new Avalonia.Data.Binding(nameof(Flasher.IsUserDefinedKeySet)) { Source = Flasher, Mode = Avalonia.Data.BindingMode.OneWay });
            return item;
        }

        return new MenuItem
        {
            Header = "_Flasher",
            ItemsSource = new object[]
            {
                _screenItem,
                Item("Device _Connection...", DeviceConnectionCommand),
                new Separator(),
                Item("_Identify PCM (Read Properties)", ReadPropertiesCommand),
                Item("_Read Entire PCM", ReadPcmCommand),
                Item("_Verify Entire PCM", VerifyPcmCommand),
                Item("Change _VIN", ChangeVinCommand),
                new Separator(),
                Item("Write _Parameters", WriteParametersCommand),
                Item("Write _OS, Calibration & Boot", WriteOsCalibrationBootCommand),
                Item("Write _Full Flash (Clone)", WriteFullFlashCommand),
                new Separator(),
                new MenuItem
                {
                    Header = "PC_M Recovery",
                    ItemsSource = new object[] { Item("_Read...", RecoveryReadCommand), Item("_Write...", RecoveryWriteCommand) },
                },
                Item("_Test File Checksums...", Flasher.TestFileChecksumsCommand),
                Item("Brute Force _Unlock...", BruteForceUnlockCommand),
                KeyItem(),
                Item("_Bus Monitor...", BusMonitorCommand),
                new Separator(),
                Item("_Halt Running Kernel", HaltKernelCommand),
                new Separator(),
                Item("Save _Results Log", Flasher.SaveResultsLogCommand),
                Item("Save _Debug Log", Flasher.SaveDebugLogCommand),
            },
        };
    }
}
