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
                    Text = "Apply the changes you tick to every table and value in the definition. Only this session's copy changes; Undo definition change takes it back.",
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

/// <summary>Asks how a delimited text file is laid out; <see cref="Result"/> is null if cancelled.</summary>
public sealed class ImportDefinitionsPage : OverlayPage
{
    private static readonly (string Label, char Delimiter)[] Delimiters = { ("Comma", ','), ("Tab", '\t'), ("Semicolon", ';'), ("Pipe |", '|') };

    public ImportDefinitionsPage(string fileName, string guessedFirstLine)
    {
        ComboBox delimiter = new() { ItemsSource = Delimiters.Select(d => d.Label).ToList(), SelectedIndex = guessedFirstLine.Contains('\t') ? 1 : guessedFirstLine.Contains(';') ? 2 : 0 };
        CheckBox header = new() { Content = "The first line names the columns", IsChecked = true };
        TextBox order = new()
        {
            Text = "Name, Address, Bits, Rows, Columns, Units, Equation",
            IsEnabled = false,
            AcceptsReturn = false,
        };
        TextBlock error = new() { Foreground = Brushes.OrangeRed, TextWrapping = TextWrapping.Wrap };
        header.IsCheckedChanged += (_, _) => order.IsEnabled = header.IsChecked != true;

        Button import = new() { Content = "Import", IsDefault = true };
        Button cancel = new() { Content = "Cancel" };
        cancel.Click += (_, _) => this.RequestClose();
        import.Click += (_, _) =>
        {
            this.Result = (Delimiters[Math.Max(0, delimiter.SelectedIndex)].Delimiter, header.IsChecked == true,
                (order.Text ?? string.Empty).Split(',').Select(s => s.Trim()).ToList());
            this.RequestClose();
        };

        this.Content = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = "Import definitions from " + fileName, FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                new TextBlock
                {
                    Text = "One table or value per line. Name and Address are needed; the rest are optional. Fields: " +
                           string.Join(", ", PcmSuite.Tune.DelimitedDefinitionImport.Fields.Keys) + ". Addresses are decimal, or hex with 0x.",
                    TextWrapping = TextWrapping.Wrap,
                },
                new TextBlock { Text = "Columns are separated by" },
                delimiter,
                header,
                new TextBlock { Text = "Otherwise, the field in each column, in order:" },
                order,
                error,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { import, cancel },
                },
            },
        };
    }

    public (char Delimiter, bool HeaderRow, IReadOnlyList<string> Order)? Result { get; private set; }

    public override bool StretchHeight => false;
}

/// <summary>The result of checking a definition against the BIN's code, with a button to move the tables the code puts elsewhere.</summary>
public sealed class DefinitionCheckPage : OverlayPage
{
    public DefinitionCheckPage(PcmSuite.Tune.DefinitionCheckResult result)
    {
        List<string> lines = new();
        foreach (PcmSuite.Tune.MovedTable m in result.Moved.Take(60))
        {
            lines.Add(m.AxesOnly
                ? $"{m.Table.Name}: data at 0x{m.Table.Address:X} is right, an axis is somewhere else"
                : $"{m.Table.Name}: definition 0x{m.Table.Address:X}, code 0x{m.CodeAddress:X} ({(m.Delta >= 0 ? "+" : "-")}0x{Math.Abs(m.Delta):X})");
        }

        if (result.Moved.Count > 60)
        {
            lines.Add($"... and {result.Moved.Count - 60:N0} more");
        }

        foreach (string note in result.Notes.Take(20))
        {
            lines.Add("Note: " + note);
        }

        Button apply = new() { Content = $"Move {result.Moved.Count:N0} {(result.Moved.Count == 1 ? "table" : "tables")} to the code's addresses", IsDefault = true, IsEnabled = result.Moved.Count > 0 };
        Button close = new() { Content = "Close" };
        close.Click += (_, _) => this.RequestClose();
        apply.Click += (_, _) =>
        {
            this.Apply = true;
            this.RequestClose();
        };

        this.Content = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = "Definition check", FontSize = 16, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = PcmSuite.Tune.DefinitionCheck.Summary(result), TextWrapping = TextWrapping.Wrap },
                new TextBlock
                {
                    Text = "The code of a PCM loads each table's address, so a table the code puts somewhere else is probably in the wrong place in the definition. " +
                           "Moving changes this session's copy only; Undo definition change takes it back.",
                    TextWrapping = TextWrapping.Wrap, Opacity = 0.8,
                },
                new ScrollViewer
                {
                    MaxHeight = 300,
                    Content = new TextBlock { Text = lines.Count == 0 ? "Nothing is out of place." : string.Join("\n", lines), TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas, Menlo, monospace") },
                },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { apply, close } },
            },
        };
    }

    /// <summary>True when the person chose to move the tables.</summary>
    public bool Apply { get; private set; }

    public override bool StretchHeight => false;
}

/// <summary>What the checks found in the BIN about to be saved. The person has to tick that they have read it before saving a file that needs review.</summary>
public sealed class SaveReviewPage : OverlayPage
{
    public SaveReviewPage(PcmSuite.Tune.SaveReviewResult review)
    {
        bool stop = review.Level == PcmSuite.Tune.ReviewLevel.Stop;
        StackPanel list = new() { Spacing = 6 };
        foreach (PcmSuite.Tune.ReviewFinding f in review.Findings.OrderByDescending(f => f.Level))
        {
            string tag = f.Level switch
            {
                PcmSuite.Tune.ReviewLevel.Stop => "STOP  ",
                PcmSuite.Tune.ReviewLevel.Review => "REVIEW",
                _ => "info  ",
            };
            TextBlock line = new()
            {
                Text = tag + "  " + f.Text,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Consolas, Menlo, monospace"),
            };
            // An explicit null brush would hide the text on a dark theme; leave the theme's colour for information lines.
            if (f.Level != PcmSuite.Tune.ReviewLevel.Info)
            {
                line.Foreground = f.Level == PcmSuite.Tune.ReviewLevel.Stop ? Brushes.IndianRed : Brushes.Orange;
            }

            list.Children.Add(line);
        }

        CheckBox understood = new()
        {
            Content = stop ? "I understand this file must not be flashed" : "I have read these and will check the file before using it",
        };
        Button save = new() { Content = stop ? "Save, but never flash" : "Save", IsEnabled = false };
        Button cancel = new() { Content = "Cancel", IsDefault = true };
        understood.IsCheckedChanged += (_, _) => save.IsEnabled = understood.IsChecked == true;
        save.Click += (_, _) =>
        {
            this.Proceed = true;
            this.RequestClose();
        };
        cancel.Click += (_, _) => this.RequestClose();

        this.Content = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = stop ? "Do not flash this file" : "Check before saving", FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = stop ? Brushes.IndianRed : Brushes.Orange },
                new TextBlock { Text = stop ? "This file must not be flashed. What was found:" : review.Headline, TextWrapping = TextWrapping.Wrap },
                new ScrollViewer { MaxHeight = 320, Content = list },
                new TextBlock
                {
                    Text = stop
                        ? "The file can still be saved to look at or keep, but it is marked do not flash (a Flash tool should not offer it), and this warning goes into the change log."
                        : "Nothing here proves the file is wrong, and nothing proves it is right. Never write a file to a vehicle that you have not checked yourself.",
                    TextWrapping = TextWrapping.Wrap, Opacity = 0.8,
                },
                understood,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { save, cancel } },
            },
        };
    }

    /// <summary>True when the person chose to save.</summary>
    public bool Proceed { get; private set; }

    public override bool StretchHeight => false;
}
