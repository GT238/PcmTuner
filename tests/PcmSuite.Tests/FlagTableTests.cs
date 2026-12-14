using PcmSuite.Tune;
using Xunit;

namespace PcmSuite.Tests;

public sealed class FlagTableTests
{
    [Theory]
    [InlineData(new double[] { 0, 0, 1, 0, 1 }, true)]       // an options table
    [InlineData(new double[] { 0, 0, 0 }, true)]             // all off
    [InlineData(new double[] { 1, 1 }, true)]                // all on
    [InlineData(new double[] { 3, 4, 3 }, true)]             // two neighbouring whole numbers
    [InlineData(new double[] { 0.85, 0.95, 1.05 }, false)]   // real values that stay within one unit are still a heat map
    [InlineData(new double[] { 0.9, 0.9, 0.9 }, false)]      // equal but not whole: a real value
    [InlineData(new double[] { 0, 1, 2 }, false)]            // more than two values
    [InlineData(new double[] { 0, 0.5, 1 }, false)]
    [InlineData(new double[] { 0, 1000 }, false)]
    public void FlagLike_OnlyForWholeNumbersOfTwoNeighbouringValues(double[] values, bool expected) =>
        Assert.Equal(expected, ValueEditorViewModel.IsFlagLike(values));

    [Fact]
    public void FlagLike_EmptyOrNaN_IsNotAFlagTable()
    {
        Assert.False(ValueEditorViewModel.IsFlagLike(System.Array.Empty<double>()));
        Assert.False(ValueEditorViewModel.IsFlagLike(new[] { 0, double.NaN }));
    }
}
