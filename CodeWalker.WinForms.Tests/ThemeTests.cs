using CodeWalker.WinForms.Themes;
using Xunit;

namespace CodeWalker.WinForms.Tests;

public class ThemeTests
{
    [Theory]
    [InlineData("Dark")]
    [InlineData("dark")]
    [InlineData("DARK")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Blue")]
    public void GetReturnsDarkThemeByNameAndByDefault(string? name)
    {
        Assert.IsType<DarkTheme>(Theme.Get(name));
    }

    [Theory]
    [InlineData("Windows")]
    [InlineData("windows")]
    [InlineData("WINDOWS")]
    public void GetReturnsWindowsThemeIgnoringCase(string name)
    {
        Assert.IsType<WindowsTheme>(Theme.Get(name));
    }
}
