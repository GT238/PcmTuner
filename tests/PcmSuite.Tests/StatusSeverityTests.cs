using PcmSuite.Tune;
using Xunit;

namespace PcmSuite.Tests;

public class StatusSeverityTests
{
    [Theory]
    [InlineData("Loaded 1439 tables and 2 patches.", StatusKind.Plain)]
    [InlineData("Modified: Spark (not saved yet)", StatusKind.Plain)]
    [InlineData("Saved as a.bin. All checksums are valid (P59).", StatusKind.Plain)]
    [InlineData("", StatusKind.Plain)]
    [InlineData(null, StatusKind.Plain)]
    [InlineData("Save failed: disk full", StatusKind.Error)]
    [InlineData("Not saved: that folder is a catalogue. Choose another folder.", StatusKind.Error)]
    [InlineData("Could not read the segment file: x", StatusKind.Error)]
    [InlineData("Saved as a.bin. DO NOT FLASH this file: the OS code changed.", StatusKind.Error)]
    [InlineData("Warning: this table's equation uses 'x', which is not in this XDF.", StatusKind.Warning)]
    [InlineData("Saved as a.bin. Review before use: 2 thing(s) to look at.", StatusKind.Warning)]
    public void A_status_line_is_classified_by_its_wording(string? text, StatusKind expected) =>
        Assert.Equal(expected, StatusSeverity.Classify(text));
}
