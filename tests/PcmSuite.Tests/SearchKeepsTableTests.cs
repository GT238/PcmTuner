using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>Searching the list must never close the table being worked on.</summary>
[Collection("ScratchEnvironment")]
public class SearchKeepsTableTests
{
    [Fact]
    public async Task TypingAndClearingASearch_LeavesTheOpenTableOpen()
    {
        string scratch = Path.Combine(Path.GetTempPath(), "pcmtuner-search-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        string? data = Environment.GetEnvironmentVariable("PCMTUNER_DATA");
        string? docs = Environment.GetEnvironmentVariable("PCMTUNER_DOCS");
        Environment.SetEnvironmentVariable("PCMTUNER_DATA", scratch);
        Environment.SetEnvironmentVariable("PCMTUNER_DOCS", scratch);
        try
        {
            string bin = Path.Combine(scratch, "in.bin");
            await File.WriteAllBytesAsync(bin, new byte[8192]);
            TuneViewModel tune = new();
            await tune.OpenBinAsync(bin);
            tune.ApplyDefinition(null, new TableDefinition { Name = "Test table", Category = "Spark", Address = 16, Rows = 2, Columns = 2, ElementBits = 8, ScalingEquation = "X" });
            ValueEditorViewModel editor = tune.Editor!;

            foreach (string search in new[] { "test", "nothing matches this", "" })
            {
                tune.SearchText = search;
                tune.SelectedNode = null;   // what the TreeView reports once the row is gone
                Assert.Same(editor, tune.Editor);
                Assert.Single(tune.OpenTabs);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("PCMTUNER_DATA", data);
            Environment.SetEnvironmentVariable("PCMTUNER_DOCS", docs);
            Directory.Delete(scratch, true);
        }
    }
}
