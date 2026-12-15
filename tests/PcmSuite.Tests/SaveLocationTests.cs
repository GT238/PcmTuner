using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>A tune must never be saved into a clone of the Tuning Files catalogue, however the folder was reached.</summary>
[Collection("ScratchEnvironment")]
public class SaveLocationTests
{
    private static string Scratch() =>
        Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "pcmsuite-test-" + Guid.NewGuid().ToString("N"))).FullName;

    [Fact]
    public void A_folder_inside_a_catalogue_clone_is_refused()
    {
        string root = Scratch();
        try
        {
            File.WriteAllText(Path.Combine(root, "build_catalog.py"), "# generator");
            string deep = Directory.CreateDirectory(Path.Combine(root, "files", "GM", "P59", "12587603", "stock")).FullName;

            Assert.NotNull(SaveLocation.WhyNot(Path.Combine(deep, "tune.bin")));
            Assert.NotNull(SaveLocation.WhyNot(Path.Combine(root, "tune.bin")));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public void A_catalogue_without_its_generator_is_still_recognised_by_its_metadata()
    {
        string root = Scratch();
        try
        {
            File.WriteAllText(Path.Combine(root, "metadata.yaml"), "files: {}");
            Directory.CreateDirectory(Path.Combine(root, "files"));
            Assert.NotNull(SaveLocation.WhyNot(Path.Combine(root, "files", "x.bin")));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public void An_ordinary_folder_is_allowed()
    {
        string root = Scratch();
        try
        {
            Assert.Null(SaveLocation.WhyNot(Path.Combine(root, "mytune.bin")));
            Assert.Null(SaveLocation.WhyNot(null));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public void The_tuners_own_catalogue_cache_is_refused_and_the_default_folder_is_not()
    {
        string root = Scratch();
        string? oldData = Environment.GetEnvironmentVariable("PCMTUNER_DATA");
        string? oldDocs = Environment.GetEnvironmentVariable("PCMTUNER_DOCS");
        Environment.SetEnvironmentVariable("PCMTUNER_DATA", root);
        Environment.SetEnvironmentVariable("PCMTUNER_DOCS", root);
        try
        {
            Assert.NotNull(SaveLocation.WhyNot(Path.Combine(root, "catalogue", "bins", "a.bin")));

            string def = SaveLocation.DefaultFolder();
            Assert.True(Directory.Exists(def));
            Assert.Null(SaveLocation.WhyNot(Path.Combine(def, "tune.bin")));
        }
        finally
        {
            Environment.SetEnvironmentVariable("PCMTUNER_DATA", oldData);
            Environment.SetEnvironmentVariable("PCMTUNER_DOCS", oldDocs);
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
