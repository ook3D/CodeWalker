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
        using var graphics = new ViewerGraphics(form);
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
        using var graphics = new ViewerGraphics(form);
        var view = (DXForm)form;
        Assert.True(view.ConfirmQuit());
        view.CleanupScene();
    });

    [Fact]
    public void WorldToolbarModesStillDriveTheirButtons() => StaThread.Run(() =>
    {
        using var form = new WorldForm();
        using var graphics = new ViewerGraphics(form);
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
        Assert.Equal(toolbar.Items.Cast<ToolStripItem>().Sum(i => i.Width) + toolbar.Padding.Horizontal, toolbar.Width);
        Assert.Equal(toolbar.Width + 2 * toolbar.Left, Field<Panel>(form, "ToolbarPanel").Width);
        Assert.Equal(toolbar.Height + 2 * toolbar.Top, Field<Panel>(form, "ToolbarPanel").Height);
    });

    [Fact]
    public void WorldTabRowsAreEvenlySpacedAndSurviveWidening() => StaThread.Run(() =>
    {
        using var form = new WorldForm();
        using var graphics = new ViewerGraphics(form);
        var tools = Field<Panel>(form, "ToolsPanel");
        var page = Field<TabPage>(form, "ViewWorldTabPage");
        var combo = Field<ComboBox>(form, "WorldMaxLodComboBox");
        var slider = Field<TrackBar>(form, "WorldDetailDistTrackBar");
        //from the top down: the tab controls place their pages only once they have handles
        foreach (var name in new[] { "ToolsPanel", "ToolsTabControl", "ViewTabPage", "ViewTabControl", "ViewWorldTabPage" })
        {
            _ = Field<Control>(form, name).Handle;
        }

        //the LOD distance controls are never shown
        var hidden = new[] { "label16", "WorldLodDistLabel", "WorldLodDistTrackBar" }.Select(n => Field<Control>(form, n)).ToArray();
        void NoOverlaps()
        {
            var shown = page.Controls.Cast<Control>().Except(hidden).ToArray();
            for (int i = 0; i < shown.Length; i++)
            {
                for (int j = i + 1; j < shown.Length; j++)
                {
                    Assert.False(shown[i].Bounds.IntersectsWith(shown[j].Bounds), $"{shown[i].Name} {shown[i].Bounds} / {shown[j].Name} {shown[j].Bounds}");
                }
            }
        }

        int Middle(string name) => Field<Control>(form, name).Top + Field<Control>(form, name).Height / 2;
        var pitch = form.LogicalToDeviceUnits(26);
        var groups = new[]
        {
            new[] { "WorldScriptedYmapsCheckBox", "WorldYmapTimeFilterCheckBox", "WorldYmapWeatherFilterCheckBox" },
            new[] { "EnableModsCheckBox", "EnableFiveMResourcesCheckBox", "EnableDlcCheckBox", "DlcLevelComboBox" },
            new[] { "HideNorthYanktonCheckBox", "HideCayoPericoCheckBox", "InfiniteOceanCheckBox" },
            new[] { "ReloadGameFileCacheButton" },
        };
        foreach (var group in groups)
        {
            for (int i = 1; i < group.Length; i++)
            {
                Assert.InRange(Middle(group[i]) - Middle(group[i - 1]), pitch - 1, pitch + 1);
            }
        }
        for (int i = 1; i < groups.Length; i++)
        {
            var step = Middle(groups[i][0]) - Middle(groups[i - 1][^1]);
            Assert.InRange(step, pitch + form.LogicalToDeviceUnits(10) - 1, pitch + form.LogicalToDeviceUnits(10) + 1);
        }
        NoOverlaps();

        var width = combo.Width;
        tools.Width += 100;
        Assert.Equal(width + 100, combo.Width);
        Assert.Equal(width + 100, Field<ComboBox>(form, "DlcLevelComboBox").Width);
        Assert.InRange(slider.Right - combo.Right, 0, form.LogicalToDeviceUnits(8));
        NoOverlaps();

        var checkLeft = Field<TabControl>(form, "ViewTabControl").Left + page.Left + Field<CheckBox>(form, "WorldScriptedYmapsCheckBox").Left;
        Assert.All(new[] { "StatusBarCheckBox", "ErrorConsoleCheckBox", "ShowToolbarCheckBox" },
            name => Assert.Equal(checkLeft, Field<CheckBox>(form, name).Left));
        Assert.True(Field<CheckBox>(form, "StatusBarCheckBox").Top >= Field<TabControl>(form, "ViewTabControl").Bottom);
    });

    [Theory]
    [InlineData(typeof(WorldForm))]
    [InlineData(typeof(PedsForm))]
    [InlineData(typeof(VehicleForm))]
    public void RoundedToolsPanelFollowsResizes(Type type) => StaThread.Run(() =>
    {
        using var form = (Form)Activator.CreateInstance(type)!;
        using var graphics = new ViewerGraphics(form);
        var tools = Field<Panel>(form, "ToolsPanel");
        var drag = Field<Panel>(form, "ToolsDragPanel");
        var tabs = Field<TabControl>(form, "ToolsTabControl");
        using var bitmap = new Bitmap(1, 1);
        using var g = Graphics.FromImage(bitmap);

        foreach (var grow in new[] { 0, 120, -60 })
        {
            tools.Width += grow;
            Assert.Equal(new Rectangle(0, 0, tools.Width, tools.Height), Rectangle.Round(tools.Region!.GetBounds(g)));
            Assert.False(tools.Region.IsVisible(0, 0));
            Assert.False(tools.Region.IsVisible(tools.Width - 1, tools.Height - 1));
            Assert.True(tools.Region.IsVisible(tools.Width / 2, 0));

            //nothing lies over the border
            Assert.True(new Rectangle(1, 1, tools.Width - 2, tools.Height - 2).Contains(drag.Bounds));
            Assert.True(new Rectangle(1, 1, tools.Width - 2, tools.Height - 2).Contains(tabs.Bounds));
            Assert.False(drag.Bounds.IntersectsWith(tabs.Bounds));
        }
    });

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);

    //the windows, not the Controls order: those can differ once a control is shown later than its siblings
    [Fact]
    public void ReopenedToolsPanelCoversTheButtonThatOpensIt() => StaThread.Run(() =>
    {
        using var form = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        using var tools = new Panel { Visible = false };
        using var show = new Button();
        using var status = new StatusStrip();
        form.Controls.Add(tools);
        form.Controls.Add(status);
        form.Controls.Add(show);
        typeof(WorldForm).Assembly.GetType("CodeWalker.ViewPanelStyle")!.GetMethod("Apply")!.Invoke(null, new object[] { form, Theme.Get("Dark"), tools, show, status });
        form.Show();
        show.BringToFront();
        tools.Visible = true;

        var below = new List<IntPtr>();
        for (var w = GetWindow(tools.Handle, 2); w != IntPtr.Zero; w = GetWindow(w, 2)) //GW_HWNDNEXT
        {
            below.Add(w);
        }
        Assert.Contains(show.Handle, below);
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
