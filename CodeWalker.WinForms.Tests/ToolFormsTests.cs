using System.Drawing;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using CodeWalker.Tools;
using CodeWalker.Utils;
using CodeWalker.World;
using CodeWalker.WinForms.Themes;
using Xunit;

namespace CodeWalker.WinForms.Tests;

//the forms are never shown: their load handlers read keys and scan the game
public class ToolFormsTests
{
    private static Theme Dark => Theme.Get("Dark");
    private static Theme Windows => Theme.Get("Windows");

    public static TheoryData<Type> FormTypes() => new()
    {
        typeof(AboutForm), typeof(BinarySearchForm), typeof(BrowseForm), typeof(ConvertAssetsForm), typeof(ExtractKeysForm),
        typeof(ExtractRawForm), typeof(ExtractScriptsForm), typeof(ExtractShadersForm), typeof(ExtractTexForm), typeof(ImportFbxForm),
        typeof(JenkGenForm), typeof(JenkIndForm), typeof(MenuForm), typeof(SelectFolderForm), typeof(TextInputForm), typeof(KeyBindForm),
        typeof(WorldSearchForm), typeof(WorldInfoForm), typeof(SettingsForm), typeof(StatisticsForm), typeof(CutsceneForm),
    };

    private static object Blank(Type type)
    {
        var blank = RuntimeHelpers.GetUninitializedObject(type);
        GC.SuppressFinalize(blank);
        return blank;
    }

    //some constructors reach into the world view, which is stood in for by an empty one
    private static object FakeWorldForm()
    {
        var world = Blank(typeof(WorldForm));
        foreach (var name in new[] { "camera", "Renderer" })
        {
            var field = typeof(WorldForm).GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
            field.SetValue(world, Blank(field.FieldType));
        }
        return world;
    }

    private static Form Create(Type type)
    {
        var constructor = type.GetConstructors()[0];
        var args = constructor.GetParameters().Select(p => p.ParameterType == typeof(WorldForm) ? FakeWorldForm() : null).ToArray();
        return (Form)constructor.Invoke(args);
    }

    private static IEnumerable<Control> All(Control root) =>
        root.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(All(c)));

    private static List<(Control, Rectangle, int, bool)> Layout(Control root) =>
        All(root).Select(c => (c, c.Bounds, c.TabIndex, c.Enabled)).ToList();

    [Theory]
    [MemberData(nameof(FormTypes))]
    public void IsStyledOnConstructionAndTakesBothThemesWithoutChangingTheForm(Type type) => StaThread.Run(() =>
    {
        using var form = Create(type);
        if (AppTheme.Current is DarkTheme)
        {
            Assert.Equal(Dark.RowBack, form.BackColor);
        }
        var accept = form.AcceptButton;
        var cancel = form.CancelButton;
        var layout = Layout(form);

        ThemeStyle.Apply(form, Dark);
        Assert.Equal(Dark.RowBack, form.BackColor);
        Assert.All(All(form).OfType<Button>(), b => Assert.Equal(FlatStyle.Flat, b.FlatStyle));
        ThemeStyle.Apply(form, Windows);
        Assert.NotEqual(Dark.RowBack, form.BackColor);
        Assert.All(All(form).OfType<Button>(), b => Assert.NotEqual(FlatStyle.Flat, b.FlatStyle));

        Assert.Equal(layout, Layout(form));
        Assert.Same(accept, form.AcceptButton);
        Assert.Same(cancel, form.CancelButton);
    });

    [Fact]
    public void ImportFbxOpensOverItsOpener() => StaThread.Run(() =>
    {
        using var form = new ImportFbxForm();
        Assert.Equal(FormStartPosition.CenterParent, form.StartPosition);
    });
}
