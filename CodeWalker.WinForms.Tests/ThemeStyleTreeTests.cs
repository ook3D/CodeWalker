using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CodeWalker.WinForms.Themes;
using Xunit;

namespace CodeWalker.WinForms.Tests;

public class ThemeStyleTreeTests
{
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
    [DllImport("comctl32.dll")] private static extern bool ImageList_Draw(IntPtr list, int index, IntPtr hdc, int x, int y, int style);
    [DllImport("comctl32.dll")] private static extern bool ImageList_GetIconSize(IntPtr list, out int width, out int height);

    //the middle left of the unchecked box, as the native tree would draw it
    private static Color UncheckedBox(TreeView tree)
    {
        var list = SendMessage(tree.Handle, 0x1108, (IntPtr)2, IntPtr.Zero); //TVM_GETIMAGELIST, TVSIL_STATE
        Assert.NotEqual(IntPtr.Zero, list);
        ImageList_GetIconSize(list, out var width, out var height);
        using var image = new Bitmap(width, height);
        using (var g = Graphics.FromImage(image))
        {
            g.Clear(Color.Magenta);
            var hdc = g.GetHdc();
            ImageList_Draw(list, 1, hdc, 0, 0, 0);
            g.ReleaseHdc(hdc);
        }
        return image.GetPixel(width / 3, height / 2);
    }

    private static void Settle(Control tree)
    {
        for (var i = 0; i < 3; i++)
        {
            Application.DoEvents();
            tree.Update();
        }
    }

    private static void AssertBoxes(TreeView tree, bool dark)
    {
        Settle(tree);
        var field = Theme.Get("Dark").Field.ToArgb();
        if (dark)
        {
            Assert.Equal(field, UncheckedBox(tree).ToArgb());
        }
        else
        {
            Assert.NotEqual(field, UncheckedBox(tree).ToArgb());
        }
    }

    [Fact]
    public void TreeCheckBoxesStayDark() => StaThread.Run(() =>
    {
        using var form = new Form { Opacity = 0, ShowInTaskbar = false };
        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add("first");
        tabs.TabPages.Add("second");
        var tree = new TreeView { CheckBoxes = true, Dock = DockStyle.Fill };
        tree.Nodes.Add("node");
        tabs.TabPages[1].Controls.Add(tree);
        form.Controls.Add(tabs);
        ThemeStyle.Apply(form, Theme.Get("Dark"));
        form.Show();
        Application.DoEvents();

        tabs.SelectedIndex = 1; //first shown later
        AssertBoxes(tree, true);

        typeof(Control).GetMethod("RecreateHandle", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(tree, null);
        AssertBoxes(tree, true);

        ThemeStyle.Apply(form, Theme.Get("Windows"));
        AssertBoxes(tree, false);

        ThemeStyle.Apply(form, Theme.Get("Dark"));
        AssertBoxes(tree, true);
    });
}
