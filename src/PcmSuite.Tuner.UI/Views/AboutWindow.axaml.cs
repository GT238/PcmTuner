using Avalonia.Controls;
using Avalonia.Interactivity;
using PcmSuite.Tuner.UI;

namespace PcmSuite.Tuner.UI.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        Title = "About " + Services.AppIdentity.Name;
        NameText.Text = Services.AppIdentity.Name;
        SubtitleText.Text = Services.AppIdentity.Subtitle;
        var commit = PcmSuite.Tuning.Core.Models.BuildInfo.TunerCommit;
        VersionText.Text = PcmSuite.Tuning.Core.Models.BuildInfo.Version
            + (commit == "unknown" ? "" : "  (" + (commit.Length > 7 ? commit[..7] : commit) + (commit.EndsWith("+changes") ? "+changes" : "") + ")");
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}
