using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;

namespace PcmSuite;

/// <summary>
/// The credits page: the HTML files named, from the Credits folder, one after the other. The program that hosts it says which, so the
/// standalone Tuner shows the Tuner's own credits, and the suite shows its own, the Tuner's, and PCM Hammer's (which is taken straight
/// from the PcmHammer source tree at build time, so it follows the submodule).
/// </summary>
public sealed class CreditsView : UserControl
{
    /// <param name="files">File names in the Credits folder, in the order to show them, with a rule between them. A whole HTML document contributes only its body.</param>
    public CreditsView(params string[] files)
    {
        HtmlPageView page = new();
        page.Show(BuildHtml(files), "credits");
        this.Content = page;
    }

    private static string BuildHtml(IEnumerable<string> files)
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "Credits");
        string body = string.Join("<hr/>", files.Select(f => BodyOf(Read(Path.Combine(folder, f)))));

        return "<html><head><base target=\"_blank\"/><style>" +
               "* { font-family: sans-serif; } p, li { font-size: 0.875em; } " +
               "@media (prefers-color-scheme: dark) { body { background: #202020; color: #e6e6e6; } a { color: #8ab4f8; } }" +
               "</style></head><body>" + body + "</body></html>";
    }

    /// <summary>A whole HTML document (PCM Hammer's page) keeps only what is inside its body; a fragment is used as it is.</summary>
    private static string BodyOf(string html)
    {
        Match body = Regex.Match(html, "<body[^>]*>(.*)</body>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        return body.Success ? body.Groups[1].Value : html;
    }

    private static string Read(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : $"<p>Credits file not found: {Path.GetFileName(path)}</p>";
        }
        catch (Exception ex)
        {
            return $"<p>Could not read {Path.GetFileName(path)}: {ex.Message}</p>";
        }
    }
}
