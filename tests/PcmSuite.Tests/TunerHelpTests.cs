using System.Text.RegularExpressions;
using PcmSuite;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>The Tuner's own help: its "How do I...?" lines lead to sections that exist in its manual.</summary>
public class TunerHelpTests
{
    /// <summary>The manual in the Tuner module's source folder, found by walking up from the test's folder; null when the sources are not around.</summary>
    private static string? ManualPath()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "src", "PcmSuite.Tuning.Views", "Help", TunerHelp.Manual.File);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    [Fact]
    public void EveryTask_LeadsToAnExistingSectionOfTheManual()
    {
        string? path = ManualPath();
        if (path == null)
        {
            return;
        }

        string html = File.ReadAllText(path);
        HashSet<string> ids = Regex.Matches(html, "id=\"([A-Za-z0-9_-]+)\"").Select(m => m.Groups[1].Value).ToHashSet();

        foreach (HelpTask task in TunerHelp.Tasks)
        {
            Assert.Equal(TunerHelp.Manual.Key, task.Topic);
            Assert.True(task.Anchor != null && ids.Contains(task.Anchor), $"'{task.Title}' points at section '{task.Anchor}', which the manual does not have.");
        }
    }

    [Fact]
    public void TheManualsTableOfContents_OnlyLinksToSectionsThatExist()
    {
        string? path = ManualPath();
        if (path == null)
        {
            return;
        }

        string html = File.ReadAllText(path);
        HashSet<string> ids = Regex.Matches(html, "id=\"([A-Za-z0-9_-]+)\"").Select(m => m.Groups[1].Value).ToHashSet();
        List<string> links = Regex.Matches(html, "href=\"#([A-Za-z0-9_-]+)\"").Select(m => m.Groups[1].Value).ToList();

        Assert.NotEmpty(links);
        Assert.All(links, l => Assert.True(ids.Contains(l), $"The manual links to section '{l}', which does not exist."));
    }
}
