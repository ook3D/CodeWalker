using System.ComponentModel;
using System.Reflection;
using CodeWalker.Forms;
using CodeWalker.WinForms.Themes;
using FastColoredTextBoxNS;
using Xunit;

namespace CodeWalker.WinForms.Tests;

public class ViewerFormTests
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    private static readonly Dictionary<string, Func<Form>> Forms = new()
    {
        ["Text"] = () => new TextForm(null),
        ["Xml"] = () => new XmlForm(null),
        ["Meta"] = () => new MetaForm(null!),
        ["Hex"] = () => new HexForm(),
        ["Generic"] = () => new GenericForm(null!),
        ["Ycd"] = () => new YcdForm(),
        ["Yvr"] = () => new YvrForm(),
        ["Ywr"] = () => new YwrForm(),
        ["Fxc"] = () => new FxcForm(),
        ["Rel"] = () => new RelForm(null!),
        ["Awc"] = () => new AwcForm(),
    };

    public static TheoryData<string> Names() => new(Forms.Keys);

    [Theory]
    [MemberData(nameof(Names))]
    public void IsStyledInBothThemesAndItsContentStaysInside(string name) => StaThread.Run(() =>
    {
        using var form = Forms[name]();
        form.ShowInTaskbar = false;
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-32000, -32000);
        form.Show();

        foreach (var theme in new[] { Theme.Get("Dark"), Theme.Get("Windows"), Theme.Get("Dark") })
        {
            form.GetType().GetMethod("ApplyViewerStyle", Hidden)!.Invoke(form, [theme]);
        }
        form.Size = new Size(form.Width + 120, form.Height + 90);

        foreach (var tabs in All(form).OfType<TabControl>().ToArray())
        {
            foreach (TabPage page in tabs.TabPages)
            {
                tabs.SelectedTab = page;
                Assert.Equal(new Size(tabs.Width, tabs.Height - page.Top), page.Size);
                AssertInside(page);
            }
        }
        AssertInside(form);
        foreach (var strip in All(form).OfType<ToolStrip>().Where(s => s is MenuStrip || s is StatusStrip))
        {
            Assert.Equal(strip.LogicalToDeviceUnits(strip is MenuStrip ? 29 : 26), strip.Height);
        }
    });

    [Theory]
    [InlineData("Text")]
    [InlineData("Xml")]
    [InlineData("Meta")]
    [InlineData("Rel")]
    public void KeepsEveryMenuAndToolbarCommand(string name) => StaThread.Run(() =>
    {
        using var form = Forms[name]();

        var menu = (ToolStripMenuItem)Field(form, "FileMenu");
        var commands = menu.DropDownItems.OfType<ToolStripMenuItem>().ToArray();
        Assert.Equal(new[] { "New", "Open...", "Save", "Save As...", "Close" }, commands.Select(c => c.Text));
        Assert.All(commands, c => Assert.True(HasHandler(c, typeof(ToolStripItem), "s_clickEvent"), c.Text));
        Assert.Equal(Keys.Alt | Keys.F4, commands[4].ShortcutKeys);

        var buttons = ((ToolStrip)Field(form, "MainToolbar")).Items.Cast<ToolStripSplitButton>().ToArray();
        Assert.Equal(new[] { "New...", "Open...", "Save" }, buttons.Select(b => b.Text));
        Assert.All(buttons, b =>
        {
            Assert.True(HasHandler(b, typeof(ToolStripSplitButton), "s_eventButtonClick"), b.Text);
            Assert.NotNull(b.Image);
        });
        Assert.False(((ToolStripMenuItem)Field(form, "EditMenu")).Enabled);
        Assert.False(((ToolStripMenuItem)Field(form, "ViewMenu")).Enabled);
    });

    [Fact]
    public void TheStatusBarGrowsForSeveralLines() => StaThread.Run(() =>
    {
        using var form = new RelForm(null!);
        var status = (StatusStrip)Field(form, "MainStatusStrip");
        var label = (ToolStripStatusLabel)Field(form, "StatusLabel");
        var height = status.Height;

        label.Text = "one\r\ntwo\r\nthree";
        Assert.True(status.Height > height);
        label.Text = "";
        Assert.Equal(height, status.Height);
    });

    [Fact]
    public void KeepsTheContextMenusOfTheLists() => StaThread.Run(() =>
    {
        using var ycd = new YcdForm();
        using var awc = new AwcForm();

        var export = ((ListView)Field(ycd, "MainListView")).ContextMenuStrip!.Items[0];
        Assert.True(HasHandler(export, typeof(ToolStripItem), "s_clickEvent"));
        var wav = ((ListView)Field(awc, "PlayListView")).ContextMenuStrip!.Items[0];
        Assert.True(HasHandler(wav, typeof(ToolStripItem), "s_clickEvent"));
    });

    private static IEnumerable<Control> All(Control root) =>
        root.Controls.Cast<Control>().SelectMany(c => All(c).Prepend(c));

    //what docks fills its parent, and what is anchored is neither squashed nor cut off
    private static void AssertInside(Control root)
    {
        foreach (Control control in root.Controls)
        {
            if (control is TabPage || !control.Visible || control is Label { Text: "" })
            {
                continue;
            }
            var area = new Rectangle(Point.Empty, root.ClientSize);
            Assert.True(control.Width > 0 && control.Height > 0 && area.Contains(control.Bounds), $"{control.Name} {control.Bounds} in {root.Name} {area}");
            if (control.Dock == DockStyle.Fill && root is not SplitContainer)
            {
                var free = root.DisplayRectangle;
                var bars = root.Controls.Cast<Control>().Where(c => c.Visible && c.Dock is DockStyle.Top or DockStyle.Bottom).Sum(c => c.Height);
                Assert.Equal(new Size(free.Width, free.Height - bars), control.Size);
            }
            if (control is not (PropertyGrid or TabControl or FastColoredTextBox or ToolStrip or UpDownBase))
            {
                AssertInside(control);
            }
        }
    }

    private static object Field(object owner, string name) =>
        owner.GetType().GetField(name, Hidden)!.GetValue(owner)!;

    private static bool HasHandler(ToolStripItem item, Type declaring, string key)
    {
        var events = (EventHandlerList)typeof(Component).GetProperty("Events", Hidden)!.GetValue(item)!;
        return events[declaring.GetField(key, BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!] != null;
    }
}
