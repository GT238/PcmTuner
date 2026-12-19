using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace PcmSuite.Tune;

/// <summary>
/// The Live page: connect to a PCM, choose the values to read, watch them change, and record them to a log file the Tuner opens.
/// It only reads. Nothing on this page writes to a PCM.
/// </summary>
public sealed class LiveView : UserControl
{
    private readonly LiveViewModel vm;
    private readonly ComboBox interfaces = new() { MinWidth = 340, MaxWidth = 520 };
    private readonly Button refresh = new() { Content = "Refresh" };
    private readonly Button connect = new() { Content = "Connect", MinWidth = 100 };
    private readonly Button read = new() { Content = "Start reading", MinWidth = 120 };
    private readonly Button record = new() { Content = "Start recording", MinWidth = 130 };
    private readonly Button profile = new() { Content = "Open profile..." };
    private readonly TextBox filter = new() { PlaceholderText = "Search values", MinWidth = 220 };
    private readonly CheckBox onlyChosen = new() { Content = "Only the chosen values", VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock connection = new() { Opacity = 0.8 };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock empty = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        TextAlignment = TextAlignment.Center,
        Opacity = 0.6,
    };

    public LiveView(LiveViewModel vm)
    {
        this.vm = vm;
        vm.Post = a => Dispatcher.UIThread.Post(a);
        this.DataContext = vm;

        this.interfaces.ItemsSource = vm.Interfaces;
        this.interfaces.SelectedItem = vm.SelectedInterface;
        this.interfaces.SelectionChanged += (_, _) => vm.SelectedInterface = this.interfaces.SelectedItem as Live.LiveInterface;
        this.refresh.Click += (_, _) =>
        {
            vm.RefreshInterfaces();
            this.interfaces.SelectedItem = vm.SelectedInterface;
            this.Sync();
        };
        this.connect.Click += async (_, _) =>
        {
            this.connect.IsEnabled = false;
            if (vm.IsConnected)
            {
                await vm.DisconnectAsync();
            }
            else
            {
                await vm.ConnectAsync();
            }

            this.Sync();
        };
        this.read.Click += async (_, _) =>
        {
            if (vm.IsReading)
            {
                await vm.StopReadingAsync();
            }
            else
            {
                vm.StartReading();
            }

            this.Sync();
        };
        this.record.Click += async (_, _) =>
        {
            if (vm.IsRecording)
            {
                vm.StopRecording();
            }
            else
            {
                await vm.StartRecordingAsync();
            }

            this.Sync();
        };
        this.profile.Click += async (_, _) => await this.OnOpenProfile();
        this.filter.TextChanged += (_, _) => vm.Filter = this.filter.Text ?? string.Empty;
        this.onlyChosen.IsCheckedChanged += (_, _) => vm.OnlyChosen = this.onlyChosen.IsChecked == true;
        vm.PropertyChanged += (_, _) => Dispatcher.UIThread.Post(this.Sync);

        ToolTip.SetTip(this.connect, "Open the interface and find out which PCM is on the other end. This only reads.");
        ToolTip.SetTip(this.read, "Ask the PCM for the chosen values, over and over, and show them as they arrive");
        ToolTip.SetTip(this.record, "Save the values as they arrive to a log file in the project's logs folder. The Tuner's log tools open it.");
        ToolTip.SetTip(this.profile, "Choose the values a PcmLogger profile file names");

        ItemsControl list = new() { ItemsSource = vm.Rows, ItemTemplate = new FuncDataTemplate<LiveRow>((_, _) => RowTemplate()) };

        Grid layout = new() { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,*,Auto"), RowSpacing = 8, Margin = new Thickness(16) };
        Place(layout, new TextBlock { Text = "Live", FontSize = 18, FontWeight = FontWeight.SemiBold }, 0);
        Place(layout, new TextBlock
        {
            Text = "Read values from the PCM while the engine runs, and record them for the Tuner. It only reads: nothing on this page writes to the PCM.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.85,
        }, 1);

        StackPanel connectRow = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
        connectRow.Children.Add(this.interfaces);
        connectRow.Children.Add(this.refresh);
        connectRow.Children.Add(this.connect);
        connectRow.Children.Add(this.connection);
        Place(layout, connectRow, 2);

        WrapPanel actions = new() { Orientation = Orientation.Horizontal };
        foreach (Control c in new Control[] { this.read, this.record, this.profile, this.filter, this.onlyChosen })
        {
            c.Margin = new Thickness(0, 0, 8, 4);
            actions.Children.Add(c);
        }

        Place(layout, actions, 3);
        this.empty.Text = LiveViewModel.IsSupported
            ? "Connect to a PCM to see the values it can report."
            : "Reading values from a PCM is available on Windows for now.\nA log recorded with PcmLogger opens in the Tuner on every system.";
        Place(layout, new Border
        {
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(60, 128, 128, 128)),
            CornerRadius = new CornerRadius(4),
            Child = new Grid { Children = { new ScrollViewer { Content = list }, this.empty } },
        }, 4);
        Place(layout, this.status, 5);
        this.Content = layout;

        this.status.Bind(TextBlock.TextProperty, new Binding(nameof(LiveViewModel.Status)));
        this.connection.Bind(TextBlock.TextProperty, new Binding(nameof(LiveViewModel.Connection)));
        this.Sync();
    }

    private static void Place(Grid grid, Control child, int row)
    {
        Grid.SetRow(child, row);
        grid.Children.Add(child);
    }

    private static Control RowTemplate()
    {
        CheckBox chosen = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 0 };
        chosen.Bind(Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(nameof(LiveRow.Enabled)) { Mode = BindingMode.TwoWay });

        TextBlock name = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        name.Bind(TextBlock.TextProperty, new Binding(nameof(LiveRow.Name)));

        TextBlock value = new()
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, monospace"),
            FontWeight = FontWeight.SemiBold,
        };
        value.Bind(TextBlock.TextProperty, new Binding(nameof(LiveRow.Value)));

        ComboBox units = new() { MinWidth = 120, Margin = new Thickness(8, 0, 0, 0) };
        units.Bind(ItemsControl.ItemsSourceProperty, new Binding(nameof(LiveRow.UnitOptions)));
        units.Bind(Avalonia.Controls.Primitives.SelectingItemsControl.SelectedItemProperty, new Binding(nameof(LiveRow.SelectedUnit)) { Mode = BindingMode.TwoWay });

        Grid row = new() { ColumnDefinitions = new ColumnDefinitions("32,*,140,Auto"), Margin = new Thickness(8, 2) };
        Grid.SetColumn(name, 1);
        Grid.SetColumn(value, 2);
        Grid.SetColumn(units, 3);
        row.Children.Add(chosen);
        row.Children.Add(name);
        row.Children.Add(value);
        row.Children.Add(units);
        return row;
    }

    private void Sync()
    {
        bool supported = LiveViewModel.IsSupported;
        this.interfaces.IsEnabled = supported && !this.vm.IsConnected;
        this.refresh.IsEnabled = supported && !this.vm.IsConnected;
        this.connect.IsEnabled = supported && this.interfaces.SelectedItem != null || this.vm.IsConnected;
        this.connect.Content = this.vm.IsConnected ? "Disconnect" : "Connect";
        this.read.IsEnabled = this.vm.IsConnected;
        this.read.Content = this.vm.IsReading ? "Stop reading" : "Start reading";
        this.record.IsEnabled = this.vm.IsReading;
        this.record.Content = this.vm.IsRecording ? "Stop recording" : "Start recording";
        this.profile.IsEnabled = this.vm.IsConnected;
        this.filter.IsEnabled = this.vm.IsConnected;
        this.onlyChosen.IsEnabled = this.vm.IsConnected;
        this.empty.IsVisible = !this.vm.IsConnected;
    }

    private async Task OnOpenProfile()
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        IReadOnlyList<IStorageFile> files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open a logging profile",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("PcmLogger profiles") { Patterns = new[] { "*.LogProfile", "*.logprofile" } } },
        });
        if (files.Count == 1 && files[0].TryGetLocalPath() is { } path)
        {
            this.vm.OpenProfile(path);
        }
    }
}
