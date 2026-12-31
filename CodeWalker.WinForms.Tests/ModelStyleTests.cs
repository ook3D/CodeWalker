using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using CodeWalker.Forms;
using CodeWalker.GameFiles;
using CodeWalker.Tools;
using CodeWalker.Utils;
using CodeWalker.WinForms.Themes;
using Xunit;

namespace CodeWalker.WinForms.Tests;

//the model viewer and its editors. Nothing is shown, and the viewer is only disposed: closing one needs a renderer.
//Not parallel: a viewer's constructor creates its window, which changes Application.OpenForms under other tests
[CollectionDefinition(nameof(ModelStyleTests), DisableParallelization = true)]
[Collection(nameof(ModelStyleTests))]
public class ModelStyleTests
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, Members)!.GetValue(target)!;

    private static void Invoke(object target, string name, params object[] args) => target.GetType().GetMethod(name, Members)!.Invoke(target, args);

    private static IEnumerable<Control> All(Control root) =>
        root.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(All(c)));

    private static void TakesBothThemes(Form form)
    {
        ThemeStyle.Apply(form, Theme.Get("Dark"));
        Assert.Equal(Theme.Get("Dark").RowBack, form.BackColor);
        ThemeStyle.Apply(form, Theme.Get("Windows"));
        Assert.NotEqual(Theme.Get("Dark").RowBack, form.BackColor);
    }

    [Fact]
    public void ViewerToolbarHasGlyphsAndKeepsItsHandlers() => StaThread.Run(() =>
    {
        using var viewer = new ModelForm();
        using var graphics = new ViewerGraphics(viewer);
        var toolbar = Field<ToolStrip>(viewer, "MainToolbar");
        Assert.All(toolbar.Items.Cast<ToolStripItem>().Where(i => i is not ToolStripSeparator), i => Assert.NotNull(i.Image));
        Assert.All(Field<ToolStrip>(viewer, "MainToolbar").Items.OfType<ToolStripButton>(), b => Assert.Equal(Color.Empty, b.ImageTransparentColor));

        //PerformClick needs the panel the toolbar is on
        Field<Panel>(viewer, "ToolsPanel").Visible = true;
        var rotate = Field<ToolStripButton>(viewer, "ToolbarRotateButton");
        var move = Field<ToolStripButton>(viewer, "ToolbarMoveButton");
        viewer.CreateControl();
        rotate.PerformClick();
        Assert.True(rotate.Checked);
        move.PerformClick();
        Assert.True(move.Checked);
        Assert.False(rotate.Checked);
    });

    [Fact]
    public void TabsBuiltInCodeAreThemed() => StaThread.Run(() =>
    {
        using var viewer = new ModelForm();
        using var graphics = new ViewerGraphics(viewer);
        Invoke(viewer, "InitParticleUI");
        Invoke(viewer, "InitMrfUI");

        foreach (var name in new[] { "ParticlesTabPage", "MrfTabPage" })
        {
            var buttons = All(Field<TabPage>(viewer, name)).OfType<Button>().ToList();
            Assert.NotEmpty(buttons);
            if (AppTheme.Current is DarkTheme)
            {
                Assert.All(buttons, b => Assert.Equal(FlatStyle.Flat, b.FlatStyle));
            }
        }
        Assert.Equal(BorderStyle.None, Field<TreeView>(viewer, "MrfTreeView").BorderStyle);
    });

    [Fact]
    public void EditorWindowsTakeBothThemes() => StaThread.Run(() =>
    {
        using var viewer = new ModelForm();
        using var graphics = new ViewerGraphics(viewer);
        var png = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".png");
        using (var image = new Bitmap(8, 8))
        {
            image.Save(png);
        }
        try
        {
            using var light = new ModelLightForm(viewer);
            using var material = new ModelMatForm(viewer);
            using var import = new TextureImportForm(png);
            using var audio = new AudioExplorerForm(GameFileCacheFactory.Create());
            using var picker = new ColourPickerForm();
            foreach (var form in new Form[] { light, material, import, audio, picker })
            {
                TakesBothThemes(form);
            }
        }
        finally
        {
            File.Delete(png);
        }
    });

    [Fact]
    public void ColourPickerHitTestsItsPaletteWherePaintPutsIt() => StaThread.Run(() =>
    {
        using var form = new ColourPickerForm();
        var picker = Field<ColourPicker>(form, "Picker");
        var palette = Field<Color[]>(picker, "CustomColours");
        var scale = picker.DeviceDpi / 96.0f;

        //left clicks only: a right click stores the palette in the user's settings
        for (var i = 1; i < 3; i++)
        {
            var point = new Point((int)((130 + (i * 26) + 12) * scale), (int)((286 + 12) * scale));
            Invoke(picker, "ColourPicker_MouseDown", picker, new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0));
            Assert.Equal(palette[i].ToArgb(), picker.SelectedColour.ToArgb());
        }

        var labels = All(picker).OfType<Label>().Single(l => l.Name == "PaletteLabel");
        Assert.True(labels.Top >= (286 + 50) * scale);
        Assert.True(picker.Height >= labels.Bottom);
    });
}
