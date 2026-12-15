using System;
using System.IO;
using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.Tests;

public class LegacyFoldersTests
{
    private static (string Roaming, string Docs) Scratch()
    {
        string root = Path.Combine(Path.GetTempPath(), "legacy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Roaming"));
        Directory.CreateDirectory(Path.Combine(root, "Docs"));
        return (Path.Combine(root, "Roaming"), Path.Combine(root, "Docs"));
    }

    [Fact]
    public void Old_folders_move_to_the_new_names_and_settings_paths_follow()
    {
        (string roaming, string docs) = Scratch();
        string oldProjects = Path.Combine(docs, "PcmSuite Projects");
        Directory.CreateDirectory(Path.Combine(oldProjects, "Impala"));
        File.WriteAllText(Path.Combine(oldProjects, "Impala", "project.json"), "{}");
        Directory.CreateDirectory(Path.Combine(docs, "PcmSuite Tuner Saves"));
        Directory.CreateDirectory(Path.Combine(docs, "PcmSuite", "Profiles"));
        File.WriteAllText(Path.Combine(docs, "PcmSuite", "Profiles", "a.LogProfile"), "x");
        Directory.CreateDirectory(Path.Combine(roaming, "PcmSuite", "crashes"));
        string recent = Path.Combine(oldProjects, "Impala", "reads", "a.bin");
        File.WriteAllText(Path.Combine(roaming, "PcmSuite", "settings.json"),
            "{\"RecentBins\":[\"" + recent.Replace("\\", "\\\\") + "\"],\"LastProject\":\"" + Path.Combine(oldProjects, "Impala").Replace("\\", "\\\\") + "\"}");
        File.WriteAllText(Path.Combine(roaming, "PcmSuite", "projects-folder.txt"), oldProjects);

        LegacyFolders.Migrate(roaming, docs);

        Assert.True(File.Exists(Path.Combine(docs, "PcmTuner Projects", "Impala", "project.json")));
        Assert.True(Directory.Exists(Path.Combine(docs, "PcmTuner Saves")));
        Assert.True(File.Exists(Path.Combine(docs, "PcmTuner", "Profiles", "a.LogProfile")));
        Assert.True(Directory.Exists(Path.Combine(roaming, "PcmTuner", "crashes")));
        Assert.False(Directory.Exists(Path.Combine(docs, "PcmSuite Projects")));
        Assert.False(Directory.Exists(Path.Combine(roaming, "PcmSuite")));

        string settings = File.ReadAllText(Path.Combine(roaming, "PcmTuner", "settings.json"));
        Assert.DoesNotContain("PcmSuite", settings);
        Assert.Contains("PcmTuner Projects", settings);
        Assert.Equal(Path.Combine(docs, "PcmTuner Projects"), File.ReadAllText(Path.Combine(roaming, "PcmTuner", "projects-folder.txt")));
    }

    [Fact]
    public void An_existing_new_folder_is_never_merged_or_overwritten()
    {
        (string roaming, string docs) = Scratch();
        Directory.CreateDirectory(Path.Combine(docs, "PcmSuite Projects"));
        File.WriteAllText(Path.Combine(docs, "PcmSuite Projects", "old.txt"), "old");
        Directory.CreateDirectory(Path.Combine(docs, "PcmTuner Projects"));
        File.WriteAllText(Path.Combine(docs, "PcmTuner Projects", "new.txt"), "new");

        LegacyFolders.Migrate(roaming, docs);

        Assert.True(File.Exists(Path.Combine(docs, "PcmSuite Projects", "old.txt")));
        Assert.True(File.Exists(Path.Combine(docs, "PcmTuner Projects", "new.txt")));
        Assert.False(File.Exists(Path.Combine(docs, "PcmTuner Projects", "old.txt")));
    }

    [Fact]
    public void Nothing_to_move_does_nothing_and_overridden_folders_are_left_alone()
    {
        (string roaming, string docs) = Scratch();
        LegacyFolders.Migrate(roaming, docs);
        Assert.Empty(Directory.GetFileSystemEntries(roaming));
        Assert.Empty(Directory.GetFileSystemEntries(docs));

        Directory.CreateDirectory(Path.Combine(docs, "PcmSuite Projects"));
        Directory.CreateDirectory(Path.Combine(roaming, "PcmSuite"));
        LegacyFolders.Migrate(roaming, docs, dataOverridden: true, docsOverridden: true);
        Assert.True(Directory.Exists(Path.Combine(docs, "PcmSuite Projects")));
        Assert.True(Directory.Exists(Path.Combine(roaming, "PcmSuite")));
    }
}
