using System.ComponentModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Logger = PCMLoggerAvalonia.ViewModels.MainWindowViewModel;

namespace PcmSuite.Tuner.UI.ViewModels;

/// <summary>
/// The vehicle link, now PcmTuner's logger (the Live tab): connect, gauges, strip charts, recording, trouble codes.
/// This class only mirrors its connection state for the header chip and the menus; the work happens in the logger.
/// </summary>
public partial class ScannerViewModel : ViewModelBase
{
    private static readonly IBrush ConnectedBrush = new SolidColorBrush(Color.FromRgb(70, 211, 154));
    private static readonly IBrush DisconnectedBrush = new SolidColorBrush(Color.FromRgb(255, 93, 115));

    public ScannerViewModel()
    {
        Logger = new Logger();
        Logger.PropertyChanged += OnLoggerChanged;
    }

    public Logger Logger { get; }
    public Action<string>? Log { get; set; }

    public bool IsConnected => Logger.IsConnected;
    public bool IsDisconnected => !Logger.IsConnected;
    public bool IsLogging => Logger.IsLogging;
    public string ConnectionStatus => Logger.IsConnected ? (Logger.IsLogging ? "LOGGING" : "CONNECTED") : "DISCONNECTED";
    public IBrush ConnectionBrush => Logger.IsConnected ? ConnectedBrush : DisconnectedBrush;

    private void OnLoggerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Logger.IsConnected) or nameof(Logger.IsLogging))
        {
            OnPropertyChanged(nameof(IsConnected));
            OnPropertyChanged(nameof(IsDisconnected));
            OnPropertyChanged(nameof(IsLogging));
            OnPropertyChanged(nameof(ConnectionStatus));
            OnPropertyChanged(nameof(ConnectionBrush));
        }
    }

    public void Shutdown() => Logger.Shutdown();
}
