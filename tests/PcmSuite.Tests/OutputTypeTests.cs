using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.Tests;

public class OutputTypeTests
{
    [Fact]
    public void Output_type_2_shows_a_whole_number_cut_off_like_TunerPro()
    {
        var t = new TableDefinition { OutputType = 2, DecimalPlaces = 1 };
        Assert.Equal("13", t.FormatValue(13.1));
        Assert.Equal("260", t.FormatValue(260.6));
        Assert.Equal("0", t.FormatValue(0.1));
    }

    [Fact]
    public void A_definition_with_no_output_type_shows_its_decimal_places()
    {
        var t = new TableDefinition { DecimalPlaces = 1 };
        Assert.Equal("0.9", t.FormatValue(0.86));
    }

    [Fact]
    public void Output_type_1_shows_its_decimal_places()
    {
        var t = new TableDefinition { OutputType = 1, DecimalPlaces = 2 };
        Assert.Equal("1.50", t.FormatValue(1.5));
    }
}
