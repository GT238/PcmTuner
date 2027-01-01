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
    public void The_same_address_is_kept_once_the_person_has_added_it_again()
    {
        string path = Path.Combine(Path.GetTempPath(), "settings-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            // First load: the built-in address saved by an earlier version is cleared, and the file is marked as checked.
            File.WriteAllText(path, "{\"UseCatalogue\":true,\"CatalogueUrl\":\"https://gt238.github.io/Tuning-Files/catalog/index.json\"}");
            Assert.Equal("", AppSettings.LoadFrom(path).CatalogueUrl);

            // The person then types that address themselves and switches the catalogue on.
            var mine = AppSettings.LoadFrom(path);
            mine.CatalogueUrl = "https://gt238.github.io/Tuning-Files/catalog/index.json";
            mine.UseCatalogue = true;
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(mine));

            var again = AppSettings.LoadFrom(path);
            Assert.Equal("https://gt238.github.io/Tuning-Files/catalog/index.json", again.CatalogueUrl);
            Assert.True(again.UseCatalogue);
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
