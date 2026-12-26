using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Threading;
using PCMHammerAvalonia.ViewModels;

namespace PcmSuite.Hammer.UI.Views;

/// <summary>The flasher's screen. The two logs are text blocks filled from the view-model, and follow the newest line unless the person has scrolled up to read.</summary>
public partial class HammerView : UserControl
{
    private MainWindowViewModel? _flasher;

    /// <summary>The command behind Select Device: the host's Device Connection dialog.</summary>
    public System.Windows.Input.ICommand? DeviceConnectionCommand
    {
        get => SelectDeviceButton.Command;
        set => SelectDeviceButton.Command = value;
    }

    /// <summary>Connects the operation buttons to the host's commands, which ask, take the adapter and then run PCM Hammer's operation.</summary>
    internal void UseOperations(Services.HammerHost host)
    {
        ReadPropertiesButton.Command = host.ReadPropertiesCommand;
        ReadPcmButton.Command = host.ReadPcmCommand;
        WritePcmButton.Command = host.WritePcmCommand;
        TestWriteButton.Command = host.TestWriteCommand;
        VerifyPcmButton.Command = host.VerifyPcmCommand;
        HaltKernelButton.Command = host.HaltKernelCommand;
    }

    /// <summary>What the Settings page's Device box reads (the host).</summary>
    public object? SettingsContext
    {
        get => SettingsHost.DataContext;
        set => SettingsHost.DataContext = value;
    }

    /// <summary>Whether the Settings page is showing in place of the flasher.</summary>
    public bool SettingsShown => SettingsHost.IsVisible;

    /// <summary>Shows the Settings page in place of the flasher, or the flasher again.</summary>
    public void ShowSettings(bool show)
    {
        SettingsHost.IsVisible = show;
        FlasherGrid.IsVisible = !show;
    }

    public HammerView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_flasher is not null) _flasher.PropertyChanged -= OnChanged;
            _flasher = DataContext as MainWindowViewModel;
            if (_flasher is not null) _flasher.PropertyChanged += OnChanged;
            Refresh();
        };
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainWindowViewModel.LogText) or nameof(MainWindowViewModel.DebugLogText))
            Dispatcher.UIThread.Post(Refresh);
    }

    private void Refresh()
    {
        if (_flasher is null) return;
        bool followResults = NearBottom(ResultsScroll), followDebug = NearBottom(DebugScroll);
        ResultsText.Text = _flasher.LogText;
        DebugText.Text = _flasher.DebugLogText;
        Dispatcher.UIThread.Post(() =>
        {
            if (followResults) ResultsScroll.ScrollToEnd();
            if (followDebug) DebugScroll.ScrollToEnd();
        }, DispatcherPriority.Background);
    }

    private static bool NearBottom(ScrollViewer s) => s.ScrollBarMaximum.Y <= 0 || s.Offset.Y >= s.ScrollBarMaximum.Y - 40;
}
