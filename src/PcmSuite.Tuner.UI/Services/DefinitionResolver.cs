using PcmSuite.Tuning.Core.Models;
using PcmSuite.Tuning.Core.Parsers;
using PcmSuite.Tuning.Core.Seeker;

namespace PcmSuite.Tuner.UI.Services;

/// <summary>What the search for a BIN's definition found, and how it got there.</summary>
public sealed record DefinitionResult(string? XdfPath, string Message);

/// <summary>
/// Finds a definition for a BIN that was opened without one, using PcmTuner's engine: an XDF in the library or beside the BIN
/// with the same OS ID, and failing that the tables found by the code that uses them (the signature library), kept as the
/// user's own definition for next time. Nothing here contacts the internet.
/// </summary>
public static class DefinitionResolver
{
    /// <summary>
    /// Looks in the BIN's own code for where its tables are, to check a definition against. Null when no signature library applies to this BIN.
    /// </summary>
    public static SeekResult? Seek(byte[] bin)
    {
        var problems = new List<string>();
        var libraries = SignatureLibrary.LoadFolders(SignatureFolders, problems).Where(l => l.AppliesTo(bin)).ToList();
        return libraries.Count == 0 ? null : SignatureScanner.Scan(bin, SignatureLibrary.Combine(libraries));
    }

    /// <summary>Signature libraries: the ones that ship, and the user's own and shared ones.</summary>
    public static IReadOnlyList<string> SignatureFolders => new[]
    {
        System.IO.Path.Combine(AppContext.BaseDirectory, "Data", "Signatures"),
        System.IO.Path.Combine(ProjectsLocation.Root, "Signatures"),
    };

    /// <summary>The share of a library's signatures that must place a table before the BIN is taken to be of its family.</summary>
    public const double MinimumCoverage = 0.2;

    public static Task<DefinitionResult> FindAsync(string binPath, byte[] bin) => Task.Run(() => Find(binPath, bin));

    public static DefinitionResult Find(string binPath, byte[] bin)
    {
        var os = OsIdDetector.PrimaryId(bin);

        // 1. A definition for this OS ID, beside the BIN or in the XDF library.
        var folders = new List<string>();
        if (System.IO.Path.GetDirectoryName(binPath) is { Length: > 0 } beside) folders.Add(beside);
        folders.Add(XdfLocation.Folder);
        foreach (var folder in folders.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists))
        {
            var match = OsIdDetector.FindMatchingXdfs(bin, folder).FirstOrDefault();
            if (match != null && !System.IO.Path.IsPathRooted(match)) match = System.IO.Path.Combine(folder, match);
            if (match != null)
                return new DefinitionResult(match, $"Found a definition for OS {os} in {folder}: {System.IO.Path.GetFileName(match)}.");
        }

        // 1b. A single XDF beside the BIN is the one meant for it.
        if (System.IO.Path.GetDirectoryName(binPath) is { Length: > 0 } dir && Directory.Exists(dir))
        {
            var only = Directory.GetFiles(dir, "*.xdf");
            if (only.Length == 1)
                return new DefinitionResult(only[0], $"Using the one XDF beside the BIN: {System.IO.Path.GetFileName(only[0])}.");
        }

        // 2. Find the tables from the code that uses them.
        var problems = new List<string>();
        var libraries = SignatureLibrary.LoadFolders(SignatureFolders, problems).Where(l => l.AppliesTo(bin)).ToList();
        if (libraries.Count == 0)
            return new DefinitionResult(null,
                $"No definition for OS {os ?? "(unknown)"} and no signature library fits this BIN. Choose an XDF, or add one to {XdfLocation.Folder}.");

        var seek = SignatureScanner.Scan(bin, SignatureLibrary.Combine(libraries));
        if (seek.Coverage < MinimumCoverage)
            return new DefinitionResult(null,
                $"This does not look like a {seek.Library.Platform} BIN: only {seek.Hits.Count} of {seek.Library.Signatures.Count} known tables were found, so none were used. Choose an XDF instead.");
        if (os == null)
            return new DefinitionResult(null, "Tables were found but the BIN holds no OS ID to name a definition after. Choose an XDF instead.");

        var path = DefinitionStore.Save(seek.Hits.Select(h => h.Table).ToList(), bin, "signature search", XdfLocation.Folder, os);
        return new DefinitionResult(path,
            $"No XDF was given, so the tables were found from the code that uses them: {seek.Hits.Count} of {seek.Library.Signatures.Count} known tables " +
            $"({seek.Coverage:P0}). Kept as {System.IO.Path.GetFileName(path)} in {XdfLocation.Folder}.");
    }
}
