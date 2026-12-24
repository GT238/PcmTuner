using Avalonia.Controls;
using PCMHammerAvalonia.ViewModels;
using PcmSuite.Hammer.UI.Views;

namespace PcmSuite.Hammer.UI.Services;

/// <summary>
/// The flasher as a module a program hosts inside the shared frame (header and menu bar from the Base UI), the way the Logger is hosted. It builds the
/// flasher's screen over PCM Hammer's own view-model and supplies the Flasher menu. It adds no flashing of its own.
/// </summary>
public sealed class HammerHost
{
    /// <summary>PCM Hammer's flasher view-model: the device, the operations, the logs and the status.</summary>
    public MainWindowViewModel Flasher { get; }

    /// <summary>The flasher's screen.</summary>
    public HammerView View { get; }

    /// <summary>The "Flasher" menu for the shell's module-menu slot.</summary>
    public MenuItem Menu { get; }

    public HammerHost()
    {
        Flasher = new MainWindowViewModel();
        View = new HammerView { DataContext = Flasher };
        Menu = BuildMenu();
    }

    private MenuItem BuildMenu()
    {
        MenuItem Item(string header, System.Windows.Input.ICommand command) => new() { Header = header, Command = command };

        return new MenuItem
        {
            Header = "_Flasher",
            ItemsSource = new object[]
            {
                Item("_Read Entire PCM", Flasher.ReadPCMCommand),
                Item("_Verify Entire PCM", Flasher.VerifyPCMCommand),
                Item("Change _VIN", Flasher.ChangeVINCommand),
                new Separator(),
                Item("Write _Parameters", Flasher.WriteParametersCommand),
                Item("Write _OS, Calibration && Boot", Flasher.WriteOSCalibrationBootCommand),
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
