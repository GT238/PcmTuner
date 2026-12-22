using Avalonia.Controls;
using Avalonia.Interactivity;

namespace PcmSuite.Tuner.UI.Views;

public partial class PromptWindow : Window
{
    public PromptWindow() : this("Input", "", "") { }

    public PromptWindow(string title, string message, string defaultValue)
    {
        InitializeComponent();
        Title = title;
        TitleText.Text = title.ToUpperInvariant();
        MessageText.Text = message;
        ValueBox.Text = defaultValue;
        ValueBox.Focus();
    }

    private void Ok_Click(object? sender, RoutedEventArgs e) => Close(ValueBox.Text);

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(null);
}
