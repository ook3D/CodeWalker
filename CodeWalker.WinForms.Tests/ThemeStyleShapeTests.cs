using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CodeWalker.WinForms.Themes;
using Xunit;

namespace CodeWalker.WinForms.Tests;

//the rounded controls of the dark theme: what shows at their corners, their states and the combo box list
public class ThemeStyleShapeTests
{
    [StructLayout(LayoutKind.Sequential)]
    private struct ComboBoxInfo
    {
        public int Size;
        public int ItemLeft, ItemTop, ItemRight, ItemBottom;
        public int ButtonLeft, ButtonTop, ButtonRight, ButtonBottom;
        public int State;
        public IntPtr Combo, Item, List;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")] private static extern bool GetComboBoxInfo(IntPtr combo, ref ComboBoxInfo info);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window, int msg, IntPtr w, IntPtr l);

    private static Theme Dark => Theme.Get("Dark");

    private static Form OffScreen() => new Form { ClientSize = new Size(400, 300), ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-20000, 0) };

    [Fact]
    public void EveryCheckBoxStateLooksDifferent() => StaThread.Run(() =>
    {
        var seen = new List<string>();
        foreach (var on in new bool?[] { false, true, null })
        {
            //enabled, hot, keyboard focus
            foreach (var (enabled, hot, focus) in new[] { (true, false, false), (true, true, false), (true, false, true), (false, false, false) })
            {
                using var image = new Bitmap(20, 20);
                using (var g = Graphics.FromImage(image))
                {
                    g.Clear(Dark.RowBack);
                    ThemeStyle.DrawCheckBox(g, new Rectangle(0, 0, 20, 20), on, enabled, hot, Dark, focus);
                }
                Assert.Equal(Dark.RowBack.ToArgb(), image.GetPixel(0, 0).ToArgb()); //a rounded corner
                seen.Add(string.Join(",", Enumerable.Range(0, 400).Select(i => image.GetPixel(i % 20, i / 20).ToArgb())));
            }
        }
        Assert.Equal(seen.Count, seen.Distinct().Count());
    });

    [Fact]
    public void RoundedCornersShowTheParentsColour() => StaThread.Run(() =>
    {
        using var form = OffScreen();
        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(120, 20, 20) };
        var controls = new Control[]
        {
            new Button(), new TextBox(), new ListBox(), new NumericUpDown(), new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, new ComboBox(),
        };
        for (var i = 0; i < controls.Length; i++)
        {
            controls[i].Location = new Point(10, 10 + i * 45);
            panel.Controls.Add(controls[i]);
        }
        form.Controls.Add(panel);
        ThemeStyle.Apply(form, Dark);
        form.Show();
        Application.DoEvents();

        foreach (var c in controls)
        {
            using var image = new Bitmap(c.Width, c.Height);
            c.DrawToBitmap(image, new Rectangle(Point.Empty, c.Size));
            foreach (var x in new[] { 0, c.Width - 1 })
            {
                foreach (var y in new[] { 0, c.Height - 1 })
                {
                    Assert.True(image.GetPixel(x, y).ToArgb() == panel.BackColor.ToArgb(), $"{c.GetType().Name} {x},{y}: {image.GetPixel(x, y)}");
                }
            }
        }
    });

    [Fact]
    public void ADrawnListKeepsItsRowsSelectionAndScrollAndGoesBack() => StaThread.Run(() =>
    {
        using var form = new Form { Opacity = 0, ShowInTaskbar = false };
        var list = new ListBox { SelectionMode = SelectionMode.MultiExtended, HorizontalScrollbar = true, Height = 80, FormattingEnabled = true, FormatString = "X2" };
        list.Items.AddRange(Enumerable.Range(0, 30).Cast<object>().ToArray());
        list.Items.Add(new string('w', 80));
        var drawn = new ListBox { DrawMode = DrawMode.OwnerDrawVariable, Left = 200 };
        form.Controls.AddRange(new Control[] { list, drawn });
        form.Show();
        Application.DoEvents();
        list.SetSelected(12, true);
        list.SetSelected(14, true);
        list.TopIndex = 11;
        var bounds = list.Bounds;
        var height = list.GetItemHeight(0);

        foreach (var theme in new[] { Dark, Theme.Get("Windows"), Dark })
        {
            ThemeStyle.Apply(form, theme);
            list.Refresh();
            Application.DoEvents();

            Assert.Equal(theme == Dark ? DrawMode.OwnerDrawFixed : DrawMode.Normal, list.DrawMode);
            Assert.Equal(DrawMode.OwnerDrawVariable, drawn.DrawMode);
            Assert.Equal(new[] { 12, 14 }, list.SelectedIndices.Cast<int>());
            Assert.Equal(11, list.TopIndex);
            Assert.Equal(bounds, list.Bounds);
            Assert.Equal(height, list.GetItemHeight(0));
            Assert.True((long)SendMessage(list.Handle, 0x193, IntPtr.Zero, IntPtr.Zero) > list.Width, "scrolls sideways"); //LB_GETHORIZONTALEXTENT
        }

        using var image = new Bitmap(list.Width, list.Height);
        list.DrawToBitmap(image, list.ClientRectangle);
        var row = list.GetItemRectangle(12);
        //the middle of the selected row's right half, clear of the text (the list is 2 px inside its frame)
        var selection = list.Focused ? Dark.Selection : Dark.SelectionIdle;
        Assert.Equal(selection.ToArgb(), image.GetPixel(row.X + row.Width * 3 / 4, 2 + row.Y + row.Height / 2).ToArgb());
    });

    [Fact]
    public void TheComboListHasTallerWholeRowsUnderAnUnchangedBox() => StaThread.Run(() =>
    {
        using var form = new Form { Opacity = 0, ShowInTaskbar = false };
        var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        combo.Items.AddRange(new object[] { "1", "2", "3", "4", "5", "6", "7", "8" });
        combo.SelectedIndex = 2;
        var height = combo.Height;
        form.Controls.Add(combo);
        ThemeStyle.Apply(form, Dark);
        form.Show();
        Application.DoEvents();

        combo.DroppedDown = true;
        Application.DoEvents();

        var rows = combo.LogicalToDeviceUnits(24);
        Assert.Equal(height, combo.Height);
        Assert.Equal(rows, (int)SendMessage(combo.Handle, 0x154, IntPtr.Zero, IntPtr.Zero)); //CB_GETITEMHEIGHT
        var info = new ComboBoxInfo { Size = Marshal.SizeOf<ComboBoxInfo>() };
        Assert.True(GetComboBoxInfo(combo.Handle, ref info));
        GetClientRect(info.List, out var list);
        var shown = list.Bottom - list.Top;
        Assert.Equal(0, shown % rows); //none cut off
        //the combo box of the apps (common controls 6) sizes the list by its rows; the test host has the older one
        if (SendMessage(combo.Handle, 0x1702, IntPtr.Zero, IntPtr.Zero) != IntPtr.Zero) { Assert.Equal(rows * combo.Items.Count, shown); } //CB_GETMINVISIBLE
        combo.DroppedDown = false;
    });
}
