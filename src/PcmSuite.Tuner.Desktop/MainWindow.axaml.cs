using Avalonia.Controls;

namespace PcmSuite;

/// <summary>
/// The Tuner on its own. It is the same TuneViewModel and TuneView the full suite hosts, plus the Live tab (reading values from a PCM).
/// This shell leaves out what writes to a PCM (Send to Flash, reading or flashing a BIN) and says where to go instead.
/// </summary>
public partial class MainWindow : Window
{
    private const int TuneTab = 0;
    private const int HelpTab = 3;

    private readonly HelpView helpView;
    private readonly Tune.TuneViewModel tune;
    private readonly Tune.TuneView tuneView;
    private readonly Tune.LiveViewModel live;
    private bool closeConfirmed;

    // A BIN or XDF given on the command line (for example "Open with" from Explorer), opened at start.
    private readonly string? startupFile;

    public MainWindow() : this(null)
    {
    }

    public MainWindow(string? startupFile)
    {
        this.startupFile = startupFile is { Length: > 0 } && File.Exists(startupFile) ? Path.GetFullPath(startupFile) : null;
        InitializeComponent();

        this.Opened += async (_, _) =>
        {
            if (this.Screens.ScreenFromWindow(this) is { } screen)
            {
                double maxWidth = screen.WorkingArea.Width / screen.Scaling;
                double maxHeight = screen.WorkingArea.Height / screen.Scaling;
                if (this.Width > maxWidth || this.Height > maxHeight)
                {
                    this.Width = Math.Min(this.Width, maxWidth);
                    this.Height = Math.Min(this.Height, maxHeight);
                    this.Position = screen.WorkingArea.Position;
                }
            }

            try
            {
                await this.tune.RestoreLastProjectAsync(this.startupFile == null);
                if (this.startupFile != null)
                {
                    if (Path.GetExtension(this.startupFile).Equals(".xdf", StringComparison.OrdinalIgnoreCase))
                    {
                        await this.tune.OpenXdfAsync(this.startupFile);
                    }
                    else
                    {
                        await this.tune.ImportBinAsync(this.startupFile, copyIntoProject: false);
                    }
                }
            }
            catch (Exception ex)
            {
                this.tune.Status = "Could not reopen the last project: " + ex.Message;
            }
        };

        // The Live tab records into the project's logs folder, and log files come from there. There is no live feed into the open table yet.
        // The Live tab opens a logging profile from a file the person chooses; nothing is seeded into a Logger from here.
        this.tune = new Tune.TuneViewModel();
        this.tune.LogFolderProvider = () => this.tune.CurrentProject?.LogsFolder;

        this.tuneView = new Tune.TuneView { DataContext = this.tune };
        this.TuneHost.Content = this.tuneView;
        // Live: reading values from a PCM and recording them into the open project's logs folder, where the Tuner's log tools find them.
        this.live = new Tune.LiveViewModel { LogFolderProvider = () => this.tune.CurrentProject?.LogsFolder };
        this.live.RecordingSaved += path => this.live.Status = "Recording saved: " + path + ". Open it from the Tuner's log tools.";
        this.LiveHost.Content = new Tune.LiveView(this.live);
        this.helpView = new HelpView(TunerHelp.Topics, TunerHelp.Tasks);
        this.HelpHost.Content = this.helpView;
        this.LogsHost.Content = new LogsView("PcmTuner");
        this.AboutHost.Content = new AboutView("PcmTuner", "PCM Tuner");
        this.CreditsHost.Content = new CreditsView("PcmTuner-credits.html");

        this.Tabs.SelectionChanged += (_, e) =>
        {
            if (ReferenceEquals(e.Source, this.Tabs) && this.Tabs.SelectedIndex == HelpTab)
            {
                this.helpView.Refresh();
            }
        };

        this.tune.HelpRequested += topic =>
        {
            string[] parts = topic.Split('#', 2);
            this.helpView.Show(parts[0], parts.Length > 1 ? parts[1] : null);
            this.Tabs.SelectedIndex = HelpTab;
        };

        // The pieces that need the other apps: say where the file is instead (in the Tuner's own status line).
        // There is no Send to Flash here: it is shown only where TuneViewModel.FlashAvailable is set, which the PcmSuite host does.
        this.tune.FlashReadRequested += project =>
            this.tune.Status = $"Read the PCM with PCM Hammer, then save the file in {project.ReadsFolder} and open it here.";

        // Let go of the interface when the window closes.
        this.Closed += (_, _) => this.live.Dispose();

        // Closing must not lose unsaved edits.
        this.Closing += async (_, e) =>
        {
            if (this.closeConfirmed || !this.tune.IsDirty)
            {
                return;
            }

            e.Cancel = true;
            this.Tabs.SelectedIndex = TuneTab;
            if (!await this.tuneView.ConfirmDiscardAsync())
            {
                return;
            }

            this.closeConfirmed = true;
            this.Close();
        };
    }
}
