namespace PcmSuite;

/// <summary>
/// The Tuner's own help: its manual (<c>Help/Tuner.html</c>, shipped with the Tuner) and the "How do I...?" lines that lead into it.
/// The standalone Tuner shows just this; a program that hosts the Tuner among other tools adds its own topics beside it.
/// </summary>
public static class TunerHelp
{
    /// <summary>The Tuner's manual.</summary>
    public static HelpTopic Manual { get; } = new("tuner", "The Tuner (manual)", "Tuner.html");

    public static IReadOnlyList<HelpTopic> Topics { get; } = new[] { Manual };

    /// <summary>Common tasks in the Tuner, each leading to the section of the manual that answers it.</summary>
    public static IReadOnlyList<HelpTask> Tasks { get; } = new HelpTask[]
    {
        new("Start a new project from a read or a BIN", "Make a vehicle folder for reads, tunes, logs and notes", "tuner", "projects"),
        new("Open a BIN and get its XDF", "How the matching XDF is found", "tuner", "opening"),
        new("Fix \"No XDF found\" or a protected XDF", "Why some XDF files cannot be read", "tuner", "problems"),
        new("Edit a table", "Select cells, type values, nudge, fill, scale, interpolate, smooth", "tuner", "grid"),
        new("Undo or redo a change", "Undo, redo and the history list", "tuner", "undo"),
        new("See what I have changed compared with stock", "Compare with the base BIN", "tuner", "compare"),
        new("Keep reference BINs (factory files and others) in one place and compare with them quickly", "The Reference BINs folder and Compare with: a matching BIN", "tuner", "reference"),
        new("See which tables another tune changed, and copy them into mine", "The compare workbench", "tuner", "workbench"),
        new("Look at the BIN byte by byte", "The hex view: go to an address, search, see differences", "tuner", "hex"),
        new("See where a logged drive went on a table", "The log map", "tuner", "log-map"),
        new("Save my tune and fix the checksums", "Save As and the validity check", "tuner", "saving"),
        new("Keep a record of every edit", "The change log", "tuner", "records"),
        new("Write notes about a table", "Notes, pins and tags", "tuner", "meta"),
        new("Get VE table corrections from a log", "The VE wizard", "tuner", "ve-wizard"),
        new("Read values from the PCM while the engine runs, and record a log", "The Live tab", "tuner", "live-tab"),
        new("Watch which cell the engine is in", "Live trace", "tuner", "live"),
        new("Move a definition to another operating system", "Check it against the BIN's code, move the tables and save the XDF", "tuner", "definitions"),
        new("Edit an XDF and save the changes into it", "Save edits into an XDF file, with a backup", "tuner", "definitions"),
        new("Import an S-record or Intel HEX file", "Turn it into a BIN, or patch the open BIN with it", "tuner", "import-files"),
        new("Export every value to compare with TunerPro", "Export data to text file", "tuner", "records"),
        new("Use a patch or swap segments", "Patches and segment swap", "tuner", "patches"),
        new("Open files by dragging them in", "Drag and drop and the command line", "tuner", "drop"),
        new("See the keyboard shortcuts", "Grid keys", "tuner", "keys"),
    };
}
