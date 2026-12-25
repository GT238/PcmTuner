using Avalonia.Controls;
using Avalonia.Interactivity;
using PcmSuite.Tuner.UI;

namespace PcmSuite.Tuner.UI.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        Title = "About " + PcmSuite.Base.UI.Services.AppIdentity.Name;
        NameText.Text = PcmSuite.Base.UI.Services.AppIdentity.Name;
        SubtitleText.Text = PcmSuite.Base.UI.Services.AppIdentity.Subtitle;
        StatusText.Text = PcmSuite.Base.UI.Services.AppIdentity.Name == "PcmSuite"
            ? "Edits BIN files, logs live values and, on the Flasher page, reads and writes the PCM. Read the PCM and keep a copy before writing."
            : "Edits BIN files and logs live values; it does not read or write the PCM's flash. Use PCM Hammer or PcmSuite for that.";
        var commit = PcmSuite.Tuning.Core.Models.BuildInfo.TunerCommit;
        VersionText.Text = PcmSuite.Tuning.Core.Models.BuildInfo.Version
            + (commit == "unknown" ? "" : "  (" + (commit.Length > 7 ? commit[..7] : commit) + (commit.EndsWith("+changes") ? "+changes" : "") + ")");
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}
