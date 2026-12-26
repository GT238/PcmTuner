using PcmSuite.Tune;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>The "N of M segment(s) ticked" line must follow every tick, so the screen can show it straight from the model.</summary>
public class SegmentExportCountTests
{
    [Fact]
    public void TickingASegment_SaysSoAndTheCountIsCurrentWhenItDoes()
    {
        var image = SyntheticPcm.Stock(SyntheticPcm.P01Size, 12212156, 3);
        var model = new SegmentExportViewModel("stock.bin", image);
        Assert.NotEmpty(model.Segments);
        var total = model.Segments.Count;

        var seen = new List<string>();
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SegmentExportViewModel.Selection)) seen.Add(model.Selection);
        };

        model.Segments[0].IsSelected = true;
        model.Segments[1].IsSelected = true;
        model.SelectNone();

        Assert.Equal(new[]
        {
            $"1 of {total} segment(s) ticked",
            $"2 of {total} segment(s) ticked",
            $"1 of {total} segment(s) ticked",
            $"0 of {total} segment(s) ticked",
        }, seen);
    }
}
