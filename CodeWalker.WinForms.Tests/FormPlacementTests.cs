using System.Drawing;
using Xunit;

namespace CodeWalker.WinForms.Tests;

public class FormPlacementTests
{
    private static readonly Rectangle Primary = new(0, 0, 2560, 1392);
    private static readonly Rectangle LeftMonitor = new(-1920, 1085, 1920, 1032);

    [Fact]
    public void CentresOverTheOpener()
    {
        Assert.Equal(new Point(400, 300), FormPlacement.CentreOver(new Rectangle(100, 100, 1000, 800), new Size(400, 400), Primary));
    }

    [Fact]
    public void CentresOnAMonitorWithNegativeCoordinates()
    {
        Assert.Equal(new Point(-1220, 1385), FormPlacement.CentreOver(new Rectangle(-1920, 1085, 1920, 1032), new Size(520, 432), LeftMonitor));
    }

    [Fact]
    public void MaximisedOpenerBoundsStayInsideTheWorkingArea()
    {
        Assert.Equal(new Point(880, 496), FormPlacement.CentreOver(new Rectangle(-8, -8, 2576, 1408), new Size(800, 400), Primary));
    }

    [Theory]
    [InlineData(2300, 1200, 1760, 992)]
    [InlineData(-500, -500, 0, 0)]
    public void OpenerPartlyOffScreenKeepsTheWindowInside(int openerX, int openerY, int x, int y)
    {
        Assert.Equal(new Point(x, y), FormPlacement.CentreOver(new Rectangle(openerX, openerY, 600, 500), new Size(800, 400), Primary));
    }

    [Fact]
    public void WindowBiggerThanTheWorkingAreaAlignsToItsTopLeft()
    {
        Assert.Equal(new Point(-1920, 1085), FormPlacement.CentreOver(new Rectangle(-1500, 1200, 800, 600), new Size(2200, 1300), LeftMonitor));
    }
}
