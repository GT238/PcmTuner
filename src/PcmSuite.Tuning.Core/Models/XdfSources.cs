using System.Text.Json;

namespace PcmSuite.Tuning.Core.Models;

/// <summary>One saved web address an XDF can be downloaded from.</summary>
public sealed class XdfSource
{
    public string Name { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;

    public override string ToString() => this.Name.Length > 0 ? this.Name + "  -  " + this.Url : this.Url;
}

/// <summary>
/// The person's own list of web addresses to download XDFs from, kept in xdf-sources.json beside the settings. Nothing is contacted
/// when the list is edited; a download happens only when the person asks for one.
/// </summary>
public static class XdfSources
{
    private static string FilePath => Path.Combine(AppPaths.DataFolder, "xdf-sources.json");

    public static List<XdfSource> Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                return JsonSerializer.Deserialize<List<XdfSource>>(File.ReadAllText(FilePath)) ?? new();
            }
        }
        catch
        {
            // An unreadable list is an empty list.
        }

        return new();
    }

    public static void Save(IEnumerable<XdfSource> sources)
    {
        Directory.CreateDirectory(AppPaths.DataFolder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(sources.ToList(), new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Whether the text is a web address the Tuner will download from (https only), with the reason when it is not.</summary>
    public static bool IsValidAddress(string? text, out string problem)
    {
        problem = string.Empty;
        if (!Uri.TryCreate(text?.Trim(), UriKind.Absolute, out Uri? uri))
        {
            problem = "That is not a complete web address (it should start with https://).";
            return false;
        }

        if (!Catalogue.CatalogueClient.IsAllowed(uri))
        {
            problem = "Only https:// addresses are used.";
            return false;
        }

        return true;
    }
}
