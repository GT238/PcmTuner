using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>
/// The projects folder as a setting: the standard place by default, a chosen folder once chosen, kept across starts, and not undone
/// by the Tuner's own settings being saved. These tests point the settings and Documents folders at scratch folders through
/// environment variables, which the whole process shares.
/// </summary>
[Collection("ScratchEnvironment")]
public class ProjectsLocationTests : IDisposable
{
    private readonly string scratch = Path.Combine(Path.GetTempPath(), "pcmsuite-projects-" + Guid.NewGuid().ToString("N"));
    private readonly string? oldData = Environment.GetEnvironmentVariable("PCMSUITE_DATA");
    private readonly string? oldDocs = Environment.GetEnvironmentVariable("PCMSUITE_DOCS");

    public ProjectsLocationTests()
    {
        Environment.SetEnvironmentVariable("PCMSUITE_DATA", Path.Combine(this.scratch, "data"));
        Environment.SetEnvironmentVariable("PCMSUITE_DOCS", Path.Combine(this.scratch, "docs"));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PCMSUITE_DATA", this.oldData);
        Environment.SetEnvironmentVariable("PCMSUITE_DOCS", this.oldDocs);
        try { Directory.Delete(this.scratch, true); } catch { }
    }

    [Fact]
    public void ByDefault_ProjectsAreInPcmSuiteProjects_InDocuments()
    {
        Assert.Null(ProjectsLocation.Chosen);
        Assert.Equal(Path.Combine(this.scratch, "docs", "PcmSuite Projects"), ProjectInfo.DefaultProjectsRoot);
        Assert.Equal(Path.Combine(ProjectInfo.DefaultProjectsRoot, "XDFs"), ProjectInfo.XdfLibraryFolder);
    }

    [Fact]
    public void AChosenFolder_IsUsed_AndRemembered()
    {
        string chosen = Path.Combine(this.scratch, "elsewhere", "My Projects");

        ProjectsLocation.Choose(chosen);

        Assert.Equal(chosen, ProjectInfo.DefaultProjectsRoot);
        Assert.Equal(Path.Combine(chosen, "Reference BINs"), ProjectInfo.StockBinsFolder);
        Assert.True(Directory.Exists(chosen));
        Assert.Equal(chosen, File.ReadAllText(Path.Combine(this.scratch, "data", "projects-folder.txt")));
    }

    [Fact]
    public void ChoosingNothing_GoesBackToTheStandardPlace()
    {
        ProjectsLocation.Choose(Path.Combine(this.scratch, "elsewhere"));
        ProjectsLocation.Choose(null);

        Assert.Null(ProjectsLocation.Chosen);
        Assert.Equal(ProjectsLocation.Standard, ProjectInfo.DefaultProjectsRoot);
        Assert.False(File.Exists(Path.Combine(this.scratch, "data", "projects-folder.txt")));
    }

    [Fact]
    public void SavingTheTunersSettings_DoesNotUndoTheChoice()
    {
        // The Tuner keeps its settings in memory and writes them back whole; the projects folder lives apart from them.
        AppSettings settings = AppSettings.Load();
        string chosen = Path.Combine(this.scratch, "chosen");
        ProjectsLocation.Choose(chosen);

        settings.LastProject = "anything";
        settings.Save();

        Assert.Equal(chosen, ProjectInfo.DefaultProjectsRoot);
    }

    [Fact]
    public void ProjectsInTheChosenFolder_AreListed()
    {
        string chosen = Path.Combine(this.scratch, "chosen");
        ProjectsLocation.Choose(chosen);
        string folder = Path.Combine(chosen, "Truck");
        Directory.CreateDirectory(folder);
        new ProjectInfo { Name = "Truck", ProjectFolder = folder }.Save();

        Assert.Contains(ProjectInfo.ListProjects(), p => p.DisplayName == "Truck");
    }
}
