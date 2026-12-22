using PcmSuite.Tuning.Core.Models;
using PcmSuite.Tuning.Core.Parsers;
using PcmSuite.Tuning.Core.Services;

namespace PcmSuite.Tuner.UI.Services;

/// <summary>Where the tables of another OS's definition are in the open BIN (see <see cref="DefinitionTools.FindAsync"/>).</summary>
public sealed record FoundTables(MigrationResult Result, string XdfName, string ReferenceName);

/// <summary>The tables the person chose to use from a comparison with a similar BIN.</summary>
public sealed record FoundSelection(IReadOnlyList<TableDefinition> Tables, string XdfName, string ReferenceName);

public sealed class NoReadableDefinitionException(string message) : Exception(message);

/// <summary>The searches behind "Find tables from a similar BIN": which XDFs fit a BIN, and where one BIN's tables went in another.</summary>
public static class DefinitionTools
{
    /// <summary>XDFs that fit a BIN by its OS ID, from beside the BIN and the XDF folder; the user's own saved definitions first.</summary>
    public static IReadOnlyList<string> DetectXdfs(string binPath, byte[]? data = null)
    {
        var found = new List<string>();
        try
        {
            var bin = data ?? File.ReadAllBytes(binPath);
            foreach (var folder in new[] { Path.GetDirectoryName(binPath), XdfLocation.Folder })
            {
                if (folder == null || !Directory.Exists(folder)) continue;
                foreach (var match in OsIdDetector.FindMatchingXdfs(bin, folder))
                    if (!found.Any(f => string.Equals(Path.GetFileName(f), match, StringComparison.OrdinalIgnoreCase)))
                        found.Add(Path.Combine(folder, match));
            }
        }
        catch
        {
            // Treated as "none found".
        }

        return found
            .OrderByDescending(DefinitionStore.IsMine)
            .ThenByDescending(f => DefinitionStore.IsMine(f) ? File.GetLastWriteTimeUtc(f) : DateTime.MinValue)
            .ToList();
    }

    /// <summary>Your other BINs of the same size that have a readable XDF, the most alike first, each already compared with this one.</summary>
    public static Task<IReadOnlyList<ReferenceCandidate>> SuggestReferencesAsync(byte[] target, string? ownPath, CancellationToken cancel) =>
        Task.Run(() =>
        {
            var bins = ReferenceFinder.Gather(ProjectsLocation.Root, XdfLocation.Folder);
            return ReferenceFinder.Rank(target, ownPath, bins, (path, data) => DetectXdfs(path, data), cancel: cancel);
        }, cancel);

    /// <summary>
    /// Works out where the tables of another BIN's definition are in <paramref name="target"/>. The reference BIN's XDF is found by its OS ID,
    /// or <paramref name="xdf"/> is used. Nothing is changed.
    /// </summary>
    public static async Task<FoundTables> FindAsync(byte[] target, string referenceBin, string? xdf, CancellationToken cancel = default)
    {
        var reference = await Task.Run(() => File.ReadAllBytes(referenceBin), cancel);
        var candidates = xdf != null ? new List<string> { xdf } : (await Task.Run(() => DetectXdfs(referenceBin, reference), cancel)).ToList();
        if (candidates.Count == 0)
            throw new NoReadableDefinitionException("No XDF was found for " + Path.GetFileName(referenceBin) +
                                                    " (looked beside it and in the XDF folder).");
        foreach (var candidate in candidates)
        {
            List<TableDefinition> tables;
            try { tables = await Task.Run(() => XdfParser.Parse(candidate), cancel); }
            catch (Exception) { continue; } // protected or not an XDF: try the next one
            if (tables.Count == 0) continue;
            var result = await Task.Run(() => DefinitionMigrator.Migrate(reference, target, tables, cancel: cancel), cancel);
            return new FoundTables(result, Path.GetFileName(candidate), Path.GetFileName(referenceBin));
        }
        throw new NoReadableDefinitionException("None of the XDFs for " + Path.GetFileName(referenceBin) + " could be read " +
                                                "(protected XDFs only open in TunerPro). Choose an unprotected one.");
    }
}
