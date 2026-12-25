using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>The Tuner ships with no catalogue address; only one the person added is kept.</summary>
public class CatalogueDefaultTests
{
    [Fact]
    public void A_new_install_has_no_catalogue_address_and_the_catalogue_is_off()
    {
        var settings = new AppSettings();
        Assert.Equal("", settings.CatalogueUrl);
        Assert.False(settings.UseCatalogue);
    }

    [Fact]
    public void The_former_built_in_address_is_cleared_when_settings_are_loaded()
    {
        string path = Path.Combine(Path.GetTempPath(), "settings-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, "{\"UseCatalogue\":true,\"CatalogueUrl\":\"https://gt238.github.io/Tuning-Files/catalog/index.json\"}");
            var loaded = AppSettings.LoadFrom(path);
            Assert.Equal("", loaded.CatalogueUrl);
            Assert.False(loaded.UseCatalogue);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void An_address_the_person_added_is_kept()
    {
        string path = Path.Combine(Path.GetTempPath(), "settings-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, "{\"UseCatalogue\":true,\"CatalogueUrl\":\"https://example.org/catalog/index.json\"}");
            var loaded = AppSettings.LoadFrom(path);
            Assert.Equal("https://example.org/catalog/index.json", loaded.CatalogueUrl);
            Assert.True(loaded.UseCatalogue);
        }
        finally { File.Delete(path); }
    }
}
