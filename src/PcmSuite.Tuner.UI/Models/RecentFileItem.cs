namespace PcmSuite.Tuner.UI.Models;

/// <summary>One entry of File ▸ Recent Files.</summary>
public sealed record RecentFileItem(string Path)
{
    public string Display => System.IO.Path.GetFileName(Path) + "   —   " + System.IO.Path.GetDirectoryName(Path);
}
