using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

namespace PcmSuite.Base.UI.Views;

/// <summary>
/// The right-hand part of the brand strip, the same in every program: the chosen interface as a chip (clicking it runs
/// <see cref="DeviceCommand"/>, which opens Device Connection) and, when the program gives a <see cref="ConnectCommand"/>, the
/// connection state and the Connect / Disconnect button. A program that connects only while it works (the flasher) leaves the
/// connection part out and shows just the chip.
/// </summary>
public partial class DeviceStrip : UserControl
{
    /// <summary>The chosen interface, as a short description.</summary>
    public static readonly StyledProperty<string?> DeviceTextProperty =
        AvaloniaProperty.Register<DeviceStrip, string?>(nameof(DeviceText));

    /// <summary>Runs when the chip is clicked: opens Device Connection.</summary>
    public static readonly StyledProperty<ICommand?> DeviceCommandProperty =
        AvaloniaProperty.Register<DeviceStrip, ICommand?>(nameof(DeviceCommand));

    /// <summary>Whether the program is connected. Colours the state and turns the button into Disconnect.</summary>
    public static readonly StyledProperty<bool> IsConnectedProperty =
        AvaloniaProperty.Register<DeviceStrip, bool>(nameof(IsConnected));

    /// <summary>The state in words. Left empty, it reads CONNECTED or DISCONNECTED.</summary>
    public static readonly StyledProperty<string?> ConnectionTextProperty =
        AvaloniaProperty.Register<DeviceStrip, string?>(nameof(ConnectionText));

    /// <summary>The Connect / Disconnect button's text.</summary>
    public static readonly StyledProperty<string?> ConnectTextProperty =
        AvaloniaProperty.Register<DeviceStrip, string?>(nameof(ConnectText));

    /// <summary>The Connect / Disconnect button's tooltip.</summary>
    public static readonly StyledProperty<string?> ConnectHintProperty =
        AvaloniaProperty.Register<DeviceStrip, string?>(nameof(ConnectHint));

    /// <summary>Connects or disconnects. Without it the connection part is not shown.</summary>
    public static readonly StyledProperty<ICommand?> ConnectCommandProperty =
        AvaloniaProperty.Register<DeviceStrip, ICommand?>(nameof(ConnectCommand));

    /// <summary>The state in words as shown (<see cref="ConnectionText"/>, or CONNECTED / DISCONNECTED).</summary>
    public static readonly StyledProperty<string> StateTextProperty =
        AvaloniaProperty.Register<DeviceStrip, string>(nameof(StateText), "DISCONNECTED");

    public DeviceStrip() => InitializeComponent();

    public string? DeviceText { get => GetValue(DeviceTextProperty); set => SetValue(DeviceTextProperty, value); }

    public ICommand? DeviceCommand { get => GetValue(DeviceCommandProperty); set => SetValue(DeviceCommandProperty, value); }

    public bool IsConnected { get => GetValue(IsConnectedProperty); set => SetValue(IsConnectedProperty, value); }

    public string? ConnectionText { get => GetValue(ConnectionTextProperty); set => SetValue(ConnectionTextProperty, value); }

    public string? ConnectText { get => GetValue(ConnectTextProperty); set => SetValue(ConnectTextProperty, value); }

    public string? ConnectHint { get => GetValue(ConnectHintProperty); set => SetValue(ConnectHintProperty, value); }

    public ICommand? ConnectCommand { get => GetValue(ConnectCommandProperty); set => SetValue(ConnectCommandProperty, value); }

    public string StateText => GetValue(StateTextProperty);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ConnectionTextProperty || change.Property == IsConnectedProperty)
            SetValue(StateTextProperty, string.IsNullOrEmpty(ConnectionText) ? (IsConnected ? "CONNECTED" : "DISCONNECTED") : ConnectionText);
        else if (change.Property == ConnectCommandProperty)
            this.FindControl<StackPanel>("ConnectionPart")!.IsVisible = ConnectCommand is not null;
    }
}
