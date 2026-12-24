using Avalonia.Styling;
using PcmSuite.Base.UI.Services;
using Xunit;

namespace PcmSuite.Tests;

public class ThemeStyleTests
{
    [Fact]
    public void IsDark_CoversTheDarkVariantsOfEveryStyle()
    {
        Assert.True(ThemeSettings.IsDark(ThemeVariant.Dark));
        Assert.True(ThemeSettings.IsDark(ThemeSettings.ClassicDark));
        Assert.False(ThemeSettings.IsDark(ThemeVariant.Light));
        Assert.False(ThemeSettings.IsDark(ThemeSettings.ClassicLight));
    }

    [Fact]
    public void IsDark_AcceptsNull_ForAControlNotOnScreenYet()
    {
        Assert.False(ThemeSettings.IsDark(null));
    }

    [Fact]
    public void EveryStyleListedIsKnown_AndIgnitionComesFirst()
    {
        Assert.Equal(ThemeSettings.Ignition, ThemeSettings.Styles[0]);
        Assert.Contains(ThemeSettings.Classic, ThemeSettings.Styles);
    }
}
