using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using CodeWalker.Rendering;
using CodeWalker.World;
using CodeWalker.WinForms.Themes;
using Xunit;

namespace CodeWalker.WinForms.Tests;

//the 3D views are never shown or closed: loading scans the game, closing saves settings
public class ViewFormsTests
{
    private static T Field<T>(object target, string name) =>
        (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;

    [Theory]
    [InlineData(typeof(WorldForm))]
    [InlineData(typeof(PedsForm))]
    [InlineData(typeof(VehicleForm))]
    public void ViewIsStyledOnConstructionAndTakesBothThemes(Type type) => StaThread.Run(() =>
    {
        using var form = (Form)Activator.CreateInstance(type)!;
        var tools = Field<Panel>(form, "ToolsPanel");
        var status = Field<StatusStrip>(form, "StatusStrip");
        Assert.Equal(AppTheme.Current.BarBack, tools.BackColor);
        Assert.Equal(AppTheme.Current.BarBack, status.BackColor);
        Assert.All(status.Items.Cast<ToolStripItem>(), item => Assert.Equal(AppTheme.Current.BarBack, item.BackColor));
        var bounds = tools.Bounds;

        ThemeStyle.Apply(form, Theme.Get("Windows"));
        ThemeStyle.Apply(form, Theme.Get("Dark"));

        Assert.Equal(bounds, tools.Bounds);
    });

    //what DXManager runs when a view closes before InitScene; a throw there is a modal dialog
    [Theory]
    [InlineData(typeof(WorldForm))]
    [InlineData(typeof(PedsForm))]
    [InlineData(typeof(VehicleForm))]
    [InlineData(typeof(CodeWalker.Forms.ModelForm))]
    public void ViewCleansUpWithoutEverHavingRendered(Type type) => StaThread.Run(() =>
    {
        using var form = type == typeof(CodeWalker.Forms.ModelForm) ? new CodeWalker.Forms.ModelForm() : (Form)Activator.CreateInstance(type)!;
        var view = (DXForm)form;
        Assert.True(view.ConfirmQuit());
        view.CleanupScene();
    });

    [Fact]
    public void WorldToolbarModesStillDriveTheirButtons() => StaThread.Run(() =>
    {
        using var form = new WorldForm();
        foreach (var (button, choice) in new[]
        {
            ("ToolbarSnapButton", "ToolbarSnapToGridButton"),
            ("ToolbarSnapButton", "ToolbarSnapToGroundGridButton"),
            ("ToolbarTransformSpaceButton", "ToolbarWorldSpaceButton"),
            ("ToolbarCameraModeButton", "ToolbarCameraMapViewButton"),
            ("ToolbarCameraModeButton", "ToolbarCameraOrthographicButton"),
        })
        {
            var item = Field<ToolStripMenuItem>(form, choice);
            item.PerformClick();
            Assert.True(item.Checked, choice);
            Assert.Same(item.Image, Field<ToolStripItem>(form, button).Image);
        }

        var rotate = Field<ToolStripButton>(form, "ToolbarRotateButton");
        rotate.PerformClick();
        Assert.True(rotate.Checked);

        var toolbar = Field<ToolStrip>(form, "Toolbar");
        Assert.All(toolbar.Items.Cast<ToolStripItem>().Where(i => i is not ToolStripSeparator),
            item => Assert.Equal(form.LogicalToDeviceUnits(16), item.Image!.Width));
        Assert.Equal(toolbar.Items.Cast<ToolStripItem>().Sum(i => i.Width) + toolbar.Padding.Horizontal, Field<Panel>(form, "ToolbarPanel").Width);
    });

    private sealed class SizeProbe : DefaultWidget
    {
        public float SizeAt(float pixels, float distance, Camera camera) => GetWorldSize(pixels, distance, camera);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WidgetsKeepTheirSizeOnScreenAtHigherDpi(bool orthographic) => StaThread.Run(() =>
    {
        var camera = new Camera(0, 0, 1) { Height = 1000, IsOrthographic = orthographic, OrthographicSize = 20 };
        var probe = new SizeProbe();
        var distance = orthographic ? 20 : 50;
        Assert.Equal(90.0f / 1000 * distance, probe.SizeAt(90, 50, camera));

        camera.DpiScale = 1.5f;
        Assert.Equal(135.0f / 1000 * distance, probe.SizeAt(90, 50, camera));
    });

    [Theory]
    [InlineData(1.0f)]
    [InlineData(1.5f)]
    public void MarkerClickAreaGrowsWithTheDrawnMarker(float scale)
    {
        var icon = new MapIcon("test", "test.png", 32, 32, 11, 32, 1);
        Assert.True(Renderer.IsOnMarker(icon, 11 * scale, -32 * scale, scale));
        Assert.True(Renderer.IsOnMarker(icon, -11 * scale, 0, scale));
        Assert.False(Renderer.IsOnMarker(icon, 11 * scale + 0.1f, -1, scale));
        Assert.False(Renderer.IsOnMarker(icon, 0, -32 * scale - 0.1f, scale));
        Assert.False(Renderer.IsOnMarker(icon, 0, 0.1f, scale));
    }
}
