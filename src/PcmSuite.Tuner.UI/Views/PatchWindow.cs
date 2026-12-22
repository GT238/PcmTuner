using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PcmSuite.Tune;

namespace PcmSuite.Tuner.UI.Views;

/// <summary>One binary patch from the XDF: what it changes, whether the open BIN already has it, and Apply / Take back.</summary>
public sealed class PatchWindow : Window
{
    public PatchWindow() : this(null!) { }

    public PatchWindow(PatchViewModel patch)
    {
        Title = "XDF Patch";
        Width = 620; Height = 520; MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this[!BackgroundProperty] = this.GetResourceObservable("ShellGradientBrush").ToBinding();
        if (patch is null) return;

        var heading = new TextBlock { Text = patch.Name, FontSize = 16, FontWeight = FontWeight.ExtraBold, TextWrapping = TextWrapping.Wrap };
        heading[!TextBlock.ForegroundProperty] = this.GetResourceObservable("AccentBrightBrush").ToBinding();
        var description = new TextBlock { Text = patch.Description, TextWrapping = TextWrapping.Wrap, IsVisible = !string.IsNullOrWhiteSpace(patch.Description) };
        var state = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold };
        state[!TextBlock.ForegroundProperty] = this.GetResourceObservable("CyanBrightBrush").ToBinding();

        var entries = new StackPanel { Spacing = 4 };
        foreach (var e in patch.Entries)
            entries.Children.Add(new TextBlock
            {
                Text = $"{e.Address}  {e.Size}   {e.Data}" + (string.IsNullOrWhiteSpace(e.Name) ? "" : $"   ({e.Name})"),
                FontFamily = new FontFamily("Consolas,Menlo,monospace"), FontSize = 12, TextWrapping = TextWrapping.Wrap
            });

        var apply = new Button { Content = "APPLY PATCH" };
        var revert = new Button { Content = "TAKE PATCH BACK", Classes = { "ghost" } };
        var close = new Button { Content = "CLOSE", Classes = { "ghost" }, IsDefault = true };
        void Sync()
        {
            state.Text = patch.State;
            apply.IsEnabled = patch.CanApply;
            revert.IsEnabled = patch.CanRevert;
        }
        patch.PropertyChanged += (_, _) => Sync();
        Sync();
        apply.Click += (_, _) => patch.Apply();
        revert.Click += (_, _) => patch.Revert();
        close.Click += (_, _) => Close();

        var note = new TextBlock
        {
            Text = "The change is made to the open BIN only; nothing reaches the file until you Save.",
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.8
        };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0), Children = { apply, revert, close }
        };
        var top = new StackPanel { Spacing = 8, Children = { heading, description, state } };
        var bottom = new StackPanel { Spacing = 6, Children = { note, buttons } };
        var body = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        body.Children.Add(top);
        body.Children.Add(bottom);
        body.Children.Add(new ScrollViewer { Margin = new Thickness(0, 10), Content = entries });
        Content = new Border { Margin = new Thickness(10), Padding = new Thickness(18), Classes = { "panel" }, Child = body };
    }
}
