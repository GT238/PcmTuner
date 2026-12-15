using System.Text.RegularExpressions;
using Xunit;

namespace PcmSuite.Tests;

public class ManualTests
{
    private static string Manual()
    {
        for (string? dir = AppContext.BaseDirectory; dir != null; dir = Path.GetDirectoryName(dir))
        {
            string path = Path.Combine(dir, "src", "PcmSuite.Tuning.Views", "Help", "Tuner.html");
            if (File.Exists(path))
            {
                return File.ReadAllText(path);
            }
        }

        throw new FileNotFoundException("Tuner.html was not found above the test folder.");
    }

    [Fact]
    public void Every_how_do_I_line_points_at_a_section_that_exists()
    {
        HashSet<string> ids = Regex.Matches(Manual(), "id=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToHashSet();
        foreach (HelpTask task in TunerHelp.Tasks)
        {
            Assert.True(task.Anchor != null && ids.Contains(task.Anchor), $"\"{task.Title}\" points at #{task.Anchor}, which the manual does not have.");
        }
    }

    [Fact]
    public void Every_contents_link_points_at_a_section_that_exists()
    {
        string manual = Manual();
        HashSet<string> ids = Regex.Matches(manual, "id=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToHashSet();
        foreach (Match link in Regex.Matches(manual, "href=\"#([^\"]+)\""))
        {
            Assert.True(ids.Contains(link.Groups[1].Value), $"The contents link #{link.Groups[1].Value} has no section.");
        }
    }

    [Theory]
    [InlineData("Check definition against this BIN")]
    [InlineData("Save edits into an XDF file")]
    [InlineData("Bulk edit")]
    [InlineData("Import definitions from CSV")]
    [InlineData("Export definitions to CSV")]
    [InlineData("Intel HEX")]
    [InlineData("Export data to text file")]
    [InlineData("Undo definition change")]
    public void The_manual_describes_each_menu_command(string command) => Assert.Contains(command, Manual());
}
