using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PcmSuite.Tune;

/// <summary>
/// A dialog-like page shown on top of the Tune screen (not in a separate window), so the same screens work
/// in a single-view host such as a phone. The host is <see cref="TuneView.ShowOverlayAsync"/>.
/// </summary>
public abstract class OverlayPage : UserControl
{
    public event EventHandler? CloseRequested;

    /// <summary>Set by the host: shows a Yes/No question over everything and returns the answer.</summary>
    public Func<string, string, string, Task<bool>>? Confirm { get; set; }

    /// <summary>True for pages that fill the available height (with their own scrolling area).</summary>
    public virtual bool StretchHeight => true;

    protected void RequestClose() => this.CloseRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Ask the host to take the page down (the Esc shortcut uses this).</summary>
    public void Close() => this.RequestClose();
}

/// <summary>A short question with two buttons.</summary>
public sealed class ConfirmPage : OverlayPage
{
    public ConfirmPage(string title, string text, string yesLabel, string noLabel)
    {
        Button yes = new() { Content = yesLabel };
        Button no = new() { Content = noLabel, IsDefault = true };
        yes.Click += (_, _) =>
        {
            this.Answer = true;
            this.RequestClose();
        };
        no.Click += (_, _) => this.RequestClose();

        this.Content = new StackPanel
        {
            Spacing = 14,
            Children =
            {
                new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { yes, no },
                },
            },
        };
    }

    public bool Answer { get; private set; }

    public override bool StretchHeight => false;
}

/// <summary>A question with several buttons; <see cref="Choice"/> is the index of the one pressed (-1 if closed another way).</summary>
public sealed class ChoicePage : OverlayPage
{
    public ChoicePage(string title, string text, params string[] labels)
    {
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        for (int i = 0; i < labels.Length; i++)
        {
            int index = i;
            Button button = new() { Content = labels[i], IsDefault = i == 0 };
            button.Click += (_, _) =>
            {
                this.Choice = index;
                this.RequestClose();
            };
            buttons.Children.Add(button);
        }

        this.Content = new StackPanel
        {
            Spacing = 14,
            Children =
            {
                new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
                buttons,
            },
        };
    }

    public int Choice { get; private set; } = -1;

    public override bool StretchHeight => false;
}

/// <summary>Asks which of the three bulk changes to make to every definition; <see cref="Result"/> is null if cancelled.</summary>
public sealed class BulkEditPage : OverlayPage
{
    public BulkEditPage()
    {
        CheckBox sign = new() { Content = "Sign" };
        CheckBox signed = new() { Content = "Signed", IsEnabled = false, Margin = new Thickness(24, 0, 0, 0) };
        CheckBox order = new() { Content = "Byte order" };
        CheckBox low = new() { Content = "Low byte first", IsEnabled = false, Margin = new Thickness(24, 0, 0, 0) };
        CheckBox shift = new() { Content = "Move every address" };
        TextBox offset = new() { Watermark = "+/- whole number, e.g. 16 or -0x10", IsEnabled = false, Margin = new Thickness(24, 0, 0, 0) };
        TextBlock error = new() { Foreground = Brushes.OrangeRed, TextWrapping = TextWrapping.Wrap };
        sign.IsCheckedChanged += (_, _) => signed.IsEnabled = sign.IsChecked == true;
        order.IsCheckedChanged += (_, _) => low.IsEnabled = order.IsChecked == true;
        shift.IsCheckedChanged += (_, _) => offset.IsEnabled = shift.IsChecked == true;

        Button apply = new() { Content = "Apply to every definition", IsDefault = true };
        Button cancel = new() { Content = "Cancel" };
        cancel.Click += (_, _) => this.RequestClose();
        apply.Click += (_, _) =>
        {
            int by = 0;
            if (shift.IsChecked == true && !TryParseOffset(offset.Text, out by))
            {
                error.Text = "Type the offset as a whole number such as 16, -16 or -0x10.";
                return;
            }

            this.Result = new PcmSuite.Tune.BulkEditOptions(
                sign.IsChecked == true, signed.IsChecked == true,
                order.IsChecked == true, low.IsChecked == true,
                shift.IsChecked == true, by);
            this.RequestClose();
        };

        this.Content = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = "Bulk edit the definition", FontSize = 16, FontWeight = FontWeight.SemiBold },
                new TextBlock
                {
                    Text = "Apply the changes you tick to every table and value in the definition. Only this session's copy changes; Undo bulk edit takes it back.",
                    TextWrapping = TextWrapping.Wrap,
                },
                sign, signed, order, low, shift, offset, error,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { apply, cancel },
                },
            },
        };
    }

    public PcmSuite.Tune.BulkEditOptions? Result { get; private set; }

    public override bool StretchHeight => false;

    /// <summary>A whole number, optionally signed, decimal or 0x hexadecimal.</summary>
    public static bool TryParseOffset(string? text, out int value)
    {
        value = 0;
        string t = (text ?? string.Empty).Trim();
        bool negative = t.StartsWith('-');
        if (negative || t.StartsWith('+'))
        {
            t = t[1..].Trim();
        }

        bool ok = t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? int.TryParse(t[2..], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out int n)
            : int.TryParse(t, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out n);
        value = negative ? -n : n;
        return ok;
    }
}
