using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PcmSuite.Tune;

namespace PcmSuite.Tuner.UI.Views;

/// <summary>
/// What the checks before saving found in the BIN. The person has to tick that they have read it before the file is saved.
/// The result is "save" (write the open file, or go on to the file chooser when saving as), "saveas" (they declined to overwrite the open file), or null (cancelled).
/// </summary>
public sealed class SaveReviewWindow : Window
{
    public SaveReviewWindow() : this(new SaveReviewResult(), "file.bin", false) { }

    /// <param name="fileName">The open BIN's name.</param>
    /// <param name="offerOverwrite">True for plain Save: ask whether to overwrite the open file or save a new one instead.</param>
    public SaveReviewWindow(SaveReviewResult review, string fileName, bool offerOverwrite)
    {
        var stop = review.Level == ReviewLevel.Stop;
        var clean = review.Level == ReviewLevel.Info;
        Title = "Check Before Saving";
        Width = 760; Height = 560; MinWidth = 520; MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this[!BackgroundProperty] = this.GetResourceObservable("ShellGradientBrush").ToBinding();

        var heading = new TextBlock { Text = stop ? "DO NOT FLASH THIS FILE" : offerOverwrite ? "SAVE THIS BIN?" : clean ? "CONFIRM SAVE" : "CHECK BEFORE SAVING", FontSize = 16, FontWeight = FontWeight.ExtraBold };
        if (stop) heading.Foreground = Brushes.IndianRed;
        else heading[!TextBlock.ForegroundProperty] = this.GetResourceObservable("AccentBrightBrush").ToBinding();

        var summary = new TextBlock
        {
            Text = stop ? "This file must not be flashed. What was found:" : review.Headline,
            TextWrapping = TextWrapping.Wrap
        };

        var list = new StackPanel { Spacing = 6 };
        list.Children.Add(new TextBlock { Text = $"Changed bytes: {review.ChangedBytes:N0}", Opacity = 0.8 });
        if (review.ChangedTables.Count > 0)
            list.Children.Add(new TextBlock { Text = "Tables with changes: " + string.Join(", ", review.ChangedTables), TextWrapping = TextWrapping.Wrap, Opacity = 0.8 });
        foreach (var f in review.Findings.OrderByDescending(f => f.Level))
        {
            var tag = f.Level switch { ReviewLevel.Stop => "STOP  ", ReviewLevel.Review => "REVIEW", _ => "info  " };
            var line = new TextBlock { Text = tag + "  " + f.Text, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
            line.Classes.Add("mono");
            if (f.Level == ReviewLevel.Stop) line.Foreground = Brushes.IndianRed;
            else if (f.Level == ReviewLevel.Review) line.Foreground = Brushes.Orange;
            list.Children.Add(line);
        }
        var card = new Border { Child = list };
        card.Classes.Add("card");

        var understood = new CheckBox
        {
            Content = stop ? "I understand this file must not be flashed" : "I have read these and will check the file before using it"
        };
        var save = new Button
        {
            Content = offerOverwrite ? (stop ? "OVERWRITE, BUT NEVER FLASH" : "YES, OVERWRITE " + fileName.ToUpperInvariant())
                                     : (stop ? "SAVE, BUT NEVER FLASH" : "SAVE"),
            IsEnabled = clean
        };
        var saveAs = new Button { Content = "NO, SAVE AS A NEW FILE...", Classes = { "ghost" }, IsEnabled = clean, IsVisible = offerOverwrite };
        var cancel = new Button { Content = "CANCEL", Classes = { "ghost" }, IsDefault = true };
        understood.IsCheckedChanged += (_, _) => save.IsEnabled = saveAs.IsEnabled = understood.IsChecked == true;
        save.Click += (_, _) => Close("save");
        saveAs.Click += (_, _) => Close("saveas");
        cancel.Click += (_, _) => Close((string?)null);

        var note = new TextBlock
        {
            Text = offerOverwrite ? $"Overwriting replaces {fileName}; the original is copied into a Backups folder beside it first. Choose No to keep it and save under another name."
                 : stop
                ? "The file can still be saved to look at or keep. This warning goes into the change log."
                : "Nothing here proves the file is wrong, and nothing proves it is right. Never write a file to a vehicle that you have not checked yourself.",
            FontSize = 11, Opacity = 0.7, TextWrapping = TextWrapping.Wrap
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { save, saveAs, cancel } };
        var foot = new StackPanel { Spacing = 8, Margin = new Thickness(0, 10, 0, 0) };
        foot.Children.Add(note);
        if (!clean) foot.Children.Add(understood);
        foot.Children.Add(buttons);
        var top = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 8), Children = { heading, summary } };
        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        dock.Children.Add(top);
        dock.Children.Add(foot);
        dock.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = card });
        Content = new Border { Margin = new Thickness(10), Padding = new Thickness(18), Classes = { "panel" }, Child = dock };
    }
}
