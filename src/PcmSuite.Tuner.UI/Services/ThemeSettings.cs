using System.Text.Json;
using Avalonia;
using Avalonia.Styling;

namespace PcmSuite.Tuner.UI.Services;

/// <summary>The look the person chose (System, Dark or Light), kept in this app's own small file.</summary>
public static class ThemeSettings
{
    public const string FollowSystem = "System";
    public const string Dark = "Dark";
    public const string Light = "Light";

    private static string FilePath => System.IO.Path.Combine(TunerPaths.DataFolder, "settings.json");

    private sealed class Stored { public string Theme { get; set; } = Dark; }

    public static string Load()
    {
        // GMPCMTUNER_THEME=System|Dark|Light overrides the saved choice (for checking a look without changing the setting).
        var forced = Environment.GetEnvironmentVariable("GMPCMTUNER_THEME");
        if (forced is FollowSystem or Dark or Light) return forced;
        try
        {
            if (File.Exists(FilePath))
            {
                var theme = JsonSerializer.Deserialize<Stored>(File.ReadAllText(FilePath))?.Theme;
                if (theme is FollowSystem or Dark or Light) return theme;
            }
        }
        catch { /* unreadable settings: use the default */ }
        return Dark;
    }

    public static void Save(string theme)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(new Stored { Theme = theme }));
        }
        catch { /* not being able to remember the choice is not worth interrupting the user */ }
    }

    public static void Apply(string theme)
    {
        if (Application.Current is null) return;
        Application.Current.RequestedThemeVariant = theme switch
        {
            Light => ThemeVariant.Light,
            Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
    }
}
