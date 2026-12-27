using Xunit;

namespace CodeWalker.WinForms.Tests;

public class ExplorerColumnsTests
{
    private const int Size = 80;

    [Theory]
    //wide: Name grows up to its limit, then Path takes the rest
    [InlineData(1400, true, 440, 170, 150, 560)]
    [InlineData(1400, false, 440, 170, 150, 0)]
    [InlineData(700, false, 300, 170, 150, 0)]
    //exact
    [InlineData(980, true, 260, 170, 150, 320)]
    [InlineData(660, false, 260, 170, 150, 0)]
    //narrow: Path, Name, Type and Attributes shrink in that order
    [InlineData(880, true, 260, 170, 150, 220)]
    [InlineData(680, true, 180, 170, 150, 100)]
    [InlineData(500, false, 160, 110, 150, 0)]
    //below all minimums
    [InlineData(100, true, 160, 110, 90, 100)]
    [InlineData(0, false, 160, 110, 90, 0)]
    public void FitSharesTheWidthBetweenTheColumns(int available, bool pathShown, int name, int type, int attributes, int path)
    {
        var widths = ExplorerColumns.Fit(available, Size, pathShown, x => x);

        Assert.Equal(new ExplorerColumns.Widths(name, type, attributes, path), widths);
    }

    [Fact]
    public void FitScalesTheLimits()
    {
        var widths = ExplorerColumns.Fit(1470, 120, true, x => x * 3 / 2);

        Assert.Equal(new ExplorerColumns.Widths(390, 255, 225, 480), widths);
    }
}
