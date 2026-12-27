using System.Drawing;
using System.Windows.Forms;
using CodeWalker.WinForms.Themes;
using Xunit;

namespace CodeWalker.WinForms.Tests;

//styling happens in form constructors: a handle forced there costs startup time, for hidden tabs most of all
public class ThemeStyleHandleTests
{
    private static IEnumerable<Control> All(Control root) =>
        root.Controls.Cast<Control>().SelectMany(All).Prepend(root);

    private static Control[] EveryKind()
    {
        var strip = new ToolStrip();
        strip.Items.Add(new ToolStripComboBox());
        var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        combo.Items.Add("one");
        return new Control[]
        {
            combo, new ComboBox(), strip,
            new TreeView { CheckBoxes = true }, new ThemeTreeView(), new ListView(), new ThemeListView(),
            new TextBox { Multiline = true }, new NumericUpDown(), new Button(), new CheckBox(), new ListBox(),
            new CheckedListBox(), new ProgressBar(), new TrackBar(), new PropertyGrid(), new SplitContainer(),
        };
    }

    [Theory]
    [InlineData("Dark")]
    [InlineData("Windows")]
    public void StylingControlsOnAHiddenTabCreatesNoHandle(string name) => StaThread.Run(() =>
    {
        using var form = new Form();
        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add("first");
        tabs.TabPages.Add("hidden");
        tabs.TabPages[1].Controls.AddRange(EveryKind());
        form.Controls.Add(tabs);

        ThemeStyle.Apply(form, Theme.Get(name));
        ThemeStyle.Apply(form, Theme.Get(name == "Dark" ? "Windows" : "Dark"));
        ThemeStyle.Apply(form, Theme.Get(name));

        Assert.Empty(All(form).Where(c => c.IsHandleCreated).Select(c => c.GetType().Name));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AComboStyledBeforeItExistsHasItsHeightAndLooks(bool keepHeight) => StaThread.Run(() =>
    {
        using var form = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-20000, 0) };
        var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        var native = combo.Height;
        form.Controls.Add(combo);
        ThemeComboPainter.Attach(combo, Theme.Get("Dark"), keepHeight);
        var expected = keepHeight ? native : combo.LogicalToDeviceUnits(18) + 6;

        Assert.False(combo.IsHandleCreated);
        //a box asked to keep its height has it from the start; a taller one gets there with its handle
        Assert.Equal(native, combo.Height);

        form.Show();
        Application.DoEvents();
        Assert.Equal(expected, combo.Height);
        Assert.Equal(DrawMode.OwnerDrawFixed, combo.DrawMode);

        typeof(Control).GetMethod("RecreateHandle", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(combo, null);
        Assert.Equal(expected, combo.Height);

        ThemeComboPainter.Attach(combo, Theme.Get("Windows"), keepHeight);
        Assert.Equal(DrawMode.Normal, combo.DrawMode);
        Assert.Equal(native, combo.Height);

        ThemeComboPainter.Attach(combo, Theme.Get("Dark"), keepHeight);
        Assert.Equal(expected, combo.Height);
    });
}
