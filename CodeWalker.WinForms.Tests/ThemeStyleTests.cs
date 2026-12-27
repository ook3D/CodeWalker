using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CodeWalker.Project;
using CodeWalker.Project.Panels;
using CodeWalker.WinForms.Themes;
using FastColoredTextBoxNS;
using WeifenLuo.WinFormsUI.Docking;
using Xunit;

namespace CodeWalker.WinForms.Tests;

public class ThemeStyleTests
{
    private static Theme Dark => Theme.Get("Dark");
    private static Theme Windows => Theme.Get("Windows");

    private static IEnumerable<Control> All(Control root) =>
        root.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(All(c))).Prepend(root);

    //panels only reach for their owner once there is a project to edit
    private static ProjectPanel Create(Type type)
    {
        var constructor = type.GetConstructors()[0];
        var args = constructor.GetParameters()
            .Select(p => p.ParameterType == typeof(ProjectForm) ? RuntimeHelpers.GetUninitializedObject(typeof(ProjectForm)) : null)
            .ToArray();
        foreach (var owner in args.OfType<ProjectForm>())
        {
            GC.SuppressFinalize(owner);
        }
        return (ProjectPanel)constructor.Invoke(args);
    }

    private static void ShowOffScreen(Form form)
    {
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-20000, 0);
        form.ShowInTaskbar = false;
        form.Show();
    }

    private static List<(Control, Control?, Rectangle, int, int)> Layout(Control root) =>
        All(root).Skip(1).Select(c => (c, c.Parent, c.Bounds, c.TabIndex, c.Parent!.Controls.GetChildIndex(c))).ToList();

    private static List<(Color, Color)> Colours(Control root) =>
        All(root).Select(c => (c.BackColor, c.ForeColor)).ToList();

    public static TheoryData<Type> PanelTypes()
    {
        var data = new TheoryData<Type>();
        foreach (var type in typeof(ProjectForm).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(ProjectPanel)) && !t.IsAbstract))
        {
            data.Add(type);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(PanelTypes))]
    public void EveryPanelIsStyledInBothThemesWithoutMovingAnything(Type type) => StaThread.Run(() =>
    {
        using var panel = Create(type);
        ShowOffScreen(panel);
        var layout = Layout(panel);

        ThemeStyle.Apply(panel, Dark);
        ThemeStyle.Apply(panel, Dark);
        Assert.Equal(layout, Layout(panel));
        var dark = Colours(panel);
        Assert.Equal(Dark.RowBack, panel.BackColor);

        ThemeStyle.Apply(panel, Windows);
        Assert.Equal(layout, Layout(panel));
        Assert.NotEqual(Dark.RowBack, panel.BackColor);

        ThemeStyle.Apply(panel, Dark);
        Assert.Equal(layout, Layout(panel));
        Assert.Equal(dark, Colours(panel));
    });

    [Fact]
    public void ColoursChosenByCodeSurvive() => StaThread.Run(() =>
    {
        using var form = new Form();
        var swatch = new Panel { BackColor = Color.FromArgb(10, 200, 30) };
        var warning = new Label { ForeColor = Color.OrangeRed };
        var kept = new TextBox().KeepColours();
        var later = new TextBox();
        form.Controls.AddRange(new Control[] { swatch, warning, kept, later });
        var keptBack = kept.BackColor;

        ThemeStyle.Apply(form, Dark);
        Assert.Equal(keptBack, kept.BackColor);
        Assert.Equal(Dark.Field, later.BackColor);
        later.BackColor = Color.Yellow;

        foreach (var theme in new[] { Dark, Windows, Dark })
        {
            ThemeStyle.Apply(form, theme);
            Assert.Equal(Color.FromArgb(10, 200, 30), swatch.BackColor);
            Assert.Equal(Color.OrangeRed, warning.ForeColor);
            Assert.Equal(Color.Yellow, later.BackColor);
        }
    });

    [Fact]
    public void ADisabledTextEditorIsVeiledInTheThemesOwnColour() => StaThread.Run(() =>
    {
        using var editor = new FastColoredTextBox();
        var designed = editor.DisabledColor;

        AppTheme.Apply(editor); //registers the editor styler
        ThemeStyle.Apply(editor, Dark);
        Assert.Equal(Color.FromArgb(100, Dark.RowBack), editor.DisabledColor);

        ThemeStyle.Apply(editor, Windows);
        Assert.Equal(designed, editor.DisabledColor);
    });

    private sealed class Choice
    {
        public DayOfWeek Day { get; set; }
    }

    [Fact]
    public void ThePropertyGridDropDownButtonIsNotWhiteInDark() => StaThread.Run(() =>
    {
        using var form = new Form { ClientSize = new Size(400, 300) };
        var grid = new PropertyGrid { Dock = DockStyle.Fill, PropertySort = PropertySort.Alphabetical };
        form.Controls.Add(grid);
        ThemeStyle.Apply(form, Dark);
        ShowOffScreen(form);
        grid.SelectedObject = new Choice(); //the only row, so the selected one
        Application.DoEvents();

        //the grid makes it up front and shows it on the selected row
        var button = All(grid).OfType<Button>().First(b => b.GetType().Name == "DropDownButton");
        button.Visible = true;
        button.Size = new Size(20, 20);
        using var image = new Bitmap(button.Width, button.Height);
        button.DrawToBitmap(image, button.ClientRectangle);

        Assert.Equal(Dark.HeaderBack.ToArgb(), image.GetPixel(2, 2).ToArgb());
    });

    [Fact]
    public void CheckedSplitButtonsAndSystemColouredLabelsBlendIntoADarkStrip() => StaThread.Run(() =>
    {
        using var strip = new StatusStrip();
        var label = new ToolStripStatusLabel { BackColor = SystemColors.Control };
        var warning = new ToolStripStatusLabel { BackColor = Color.Gold };
        var split = new ToolStripSplitButtonFix { Checked = true };
        strip.Items.AddRange(new ToolStripItem[] { label, warning, split });
        var border = split.CheckedBorderColor;

        ThemeStyle.Apply(strip, Dark);
        strip.BackColor = Dark.BarBack; //set after styling, as the views do
        Assert.Equal(Dark.BarBack, label.BackColor);
        Assert.Equal(Color.Gold, warning.BackColor);
        Assert.Equal(Color.Transparent, split.CheckedBorderColor); //the renderer's fill shows the state

        ThemeStyle.Apply(strip, Windows);
        Assert.Equal(SystemColors.Control, label.BackColor);
        Assert.Equal(border, split.CheckedBorderColor);
    });

    //the bright pixels of a closed combo box are its text, the arrow is dim
    private static (int Width, int Pixels) PaintedText(ComboBox combo)
    {
        using var image = new Bitmap(combo.Width, combo.Height);
        combo.DrawToBitmap(image, new Rectangle(Point.Empty, combo.Size));
        var lit = new List<int>();
        for (var x = 1; x < image.Width - 1; x++)
        {
            for (var y = 1; y < image.Height - 1; y++)
            {
                if (image.GetPixel(x, y).GetBrightness() > 0.7f) lit.Add(x);
            }
        }
        return (lit.Count == 0 ? 0 : lit[^1] - lit[0] + 1, lit.Count);
    }

    [Theory]
    [InlineData("16")]
    [InlineData("32")]
    [InlineData("Text")]
    public void ANarrowComboShowsAsMuchOfItsTextAsAWideOne(string text) => StaThread.Run(() =>
    {
        using var form = new Form { ClientSize = new Size(400, 100) };
        var narrow = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 49 };
        var wide = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, Left = 100 };
        foreach (var combo in new[] { narrow, wide })
        {
            combo.Items.Add(text);
            combo.SelectedIndex = 0;
            form.Controls.Add(combo);
        }
        ShowOffScreen(form);
        ThemeStyle.Apply(form, Dark);
        Application.DoEvents();

        Assert.Equal(PaintedText(wide), PaintedText(narrow));
    });

    [DllImport("user32.dll")] private static extern bool GetUpdateRect(IntPtr window, IntPtr rect, bool erase);

    //a new selection is drawn by the native box itself, over the themed one, so it has to be painted again
    [Fact]
    public void ADarkComboIsRepaintedWhenItsSelectionChanges() => StaThread.Run(() =>
    {
        using var form = new Form { Opacity = 0, ShowInTaskbar = false };
        var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        combo.Items.AddRange(new object[] { "8", "16" });
        combo.SelectedIndex = 0;
        form.Controls.Add(combo);
        ThemeStyle.Apply(form, Dark);
        form.Show();
        Application.DoEvents();
        combo.Update();
        Assert.False(GetUpdateRect(combo.Handle, IntPtr.Zero, false));

        combo.SelectedIndex = 1;

        Assert.True(GetUpdateRect(combo.Handle, IntPtr.Zero, false));
    });

    [Fact]
    public void TheWelcomeTextWrapsInANarrowPane() => StaThread.Run(() =>
    {
        using var panel = Create(typeof(WelcomePanel));
        ShowOffScreen(panel);

        panel.ClientSize = new Size(panel.ClientSize.Width * 2 / 3, panel.ClientSize.Height);
        Application.DoEvents();

        Assert.False(panel.HorizontalScroll.Visible);
        Assert.All(panel.Controls.Cast<Control>(), c => Assert.True(c.Right <= panel.ClientSize.Width, c.Name));
    });

    [Fact]
    public void ControlsAddedLaterAreStyled() => StaThread.Run(() =>
    {
        using var form = new Form();
        ThemeStyle.Apply(form, Dark);
        var group = new GroupBox();
        var box = new TextBox();
        group.Controls.Add(box);
        form.Controls.Add(group);
        Assert.Equal(Dark.Field, box.BackColor);
    });

    [Fact]
    public void ADisposedFormCanBeCollected() => StaThread.Run(() =>
    {
        var reference = StyleAndDispose();
        Application.DoEvents();
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.False(reference.IsAlive);
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference StyleAndDispose()
    {
        var form = new Form();
        var tabs = new TabControl();
        var page = new TabPage();
        page.Controls.AddRange(new Control[]
        {
            new Button(), new TextBox(), new NumericUpDown(), new ComboBox(), new CheckBox(), new CheckedListBox(),
            new ListBox(), new ListView { View = View.Details }, new TreeView { CheckBoxes = true }, new TrackBar(),
            new PropertyGrid(), new ProgressBar(), new GroupBox()
        });
        tabs.TabPages.Add(page);
        var menu = new ContextMenuStrip();
        menu.Items.Add("Item");
        form.Controls.Add(tabs);
        form.ContextMenuStrip = menu;
        ShowOffScreen(form);
        ThemeStyle.Apply(form, Dark);
        ThemeStyle.Apply(form, Windows);
        ThemeStyle.Apply(form, Dark);
        form.Dispose();
        menu.Dispose();
        return new WeakReference(form);
    }

    [Theory]
    [MemberData(nameof(PanelTypes))]
    public void APanelSmallerThanItsDesignScrollsInsteadOfSquashing(Type type) => StaThread.Run(() =>
    {
        using var panel = Create(type);
        ShowOffScreen(panel);
        var fills = type == typeof(ProjectExplorerPanel) || type == typeof(EditProjectManifestPanel)
            || type == typeof(EditYmapLodHierarchyPanel) || type == typeof(EditAudioShorelinePanel) || type == typeof(WelcomePanel);
        var design = panel.ClientSize;
        var children = panel.Controls.Cast<Control>().Select(c => c.Bounds).ToList();

        panel.ActiveControl = null; //or the panel scrolls to it, which an off screen window does not draw
        panel.ClientSize = new Size(design.Width / 2, design.Height / 2);
        Application.DoEvents();

        if (fills)
        {
            Assert.False(panel.AutoScroll);
            return;
        }
        Assert.Equal(design, panel.AutoScrollMinSize);
        Assert.True(panel.VerticalScroll.Visible && panel.HorizontalScroll.Visible);
        Assert.Equal(children, panel.Controls.Cast<Control>().Select(c => c.Bounds));
    });

    [Fact]
    public void ADockedPanelKeepsItsRowsApartWhenTheDockIsLow() => StaThread.Run(() =>
    {
        using var form = new Form { ClientSize = new Size(1000, 600) };
        var dock = new DockPanel { Dock = DockStyle.Fill, DocumentStyle = DocumentStyle.DockingWindow, Theme = DockTheme.Create(Dark) };
        form.Controls.Add(dock);
        ShowOffScreen(form);
        var panel = Create(typeof(EditYnvPanel));
        var design = panel.ClientSize;
        var rows = panel.Controls.Cast<Control>().Select(c => (c.Top, c.Height)).ToList();

        panel.Show(dock, DockState.DockBottom);
        Application.DoEvents();

        Assert.True(panel.ClientSize.Height < design.Height);
        Assert.True(panel.VerticalScroll.Visible);
        Assert.Equal(design, panel.AutoScrollMinSize);
        Assert.Equal(rows, panel.Controls.Cast<Control>().Select(c => (c.Top, c.Height)));
    });

    [Fact]
    public void RotationRowStaysAgainstTheRightEdgeAtAnyWidth() => StaThread.Run(() =>
    {
        using var box = new QuaternionBox();
        foreach (var width in new[] { 700, 387 })
        {
            box.Width = width;
            box.PerformLayout();
            var row = box.Controls.Cast<Control>().OrderBy(c => c.Left).ToArray();
            Assert.Equal(box.ClientSize.Width, row[^1].Right);
            for (var i = 1; i < row.Length; i++)
            {
                Assert.True(row[i - 1].Right <= row[i].Left);
            }
        }
    });
}
