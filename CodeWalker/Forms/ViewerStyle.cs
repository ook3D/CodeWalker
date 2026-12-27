using CodeWalker.WinForms.Themes;
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CodeWalker.Forms
{
    //what the file viewer windows share: bar sizes, toolbar glyphs, lists and edge to edge content
    internal static class ViewerStyle
    {
        public static void Menu(MenuStrip menu)
        {
            menu.AutoSize = false;
            menu.Height = menu.LogicalToDeviceUnits(29);
            menu.Padding = new Padding(menu.LogicalToDeviceUnits(4), menu.LogicalToDeviceUnits(2), menu.LogicalToDeviceUnits(6), menu.LogicalToDeviceUnits(2));
        }

        //the new, open and save toolbar of the editors
        public static void FileToolbar(ToolStrip toolbar, Theme theme, ToolStripSplitButton newButton, ToolStripSplitButton openButton, ToolStripSplitButton saveButton)
        {
            toolbar.AutoSize = false;
            toolbar.Height = toolbar.LogicalToDeviceUnits(40);
            toolbar.Padding = new Padding(toolbar.LogicalToDeviceUnits(6), 0, toolbar.LogicalToDeviceUnits(6), 0);
            toolbar.GripStyle = ToolStripGripStyle.Hidden;

            var glyphSize = toolbar.LogicalToDeviceUnits(16);
            var buttons = new (ToolStripSplitButton Button, char Glyph, Color Color)[]
            {
                (newButton, '\uE710', theme.IconAdd),
                (openButton, '\uE8E5', theme.IconFolder),
                (saveButton, '\uE74E', theme.MenuText),
            };
            foreach (var (button, glyph, color) in buttons)
            {
                button.AutoSize = false;
                button.Size = new Size(toolbar.LogicalToDeviceUnits(44), toolbar.LogicalToDeviceUnits(28));
                button.Margin = Padding.Empty;
                button.DropDownButtonWidth = toolbar.LogicalToDeviceUnits(14);
                button.ImageScaling = ToolStripItemImageScaling.None;
                button.Image = FileGlyphs.Glyph(glyph, glyphSize, color);
            }
        }

        public static void StatusBar(StatusStrip status, Theme theme)
        {
            var side = status.LogicalToDeviceUnits(9);
            status.AutoSize = false;
            status.Height = status.LogicalToDeviceUnits(26);
            status.Padding = new Padding(side, 0, side, 0);
            status.SizingGrip = false;
            foreach (ToolStripItem item in status.Items)
            {
                item.ForeColor = theme.TextDim;
                item.TextChanged -= FitStatus;
                item.TextChanged += FitStatus;
            }
        }

        //the bar still grows for a message of several lines, as the synth errors of the rel editor are
        private static void FitStatus(object? sender, EventArgs e)
        {
            var item = (ToolStripItem)sender!;
            var status = item.Owner;
            if (status == null) return;
            var text = TextRenderer.MeasureText(item.Text, item.Font).Height + status.LogicalToDeviceUnits(9);
            status.Height = Math.Max(status.LogicalToDeviceUnits(26), text);
        }

        //takes what the docked bars and the parent's padding leave
        public static void Fill(Control content)
        {
            content.Dock = DockStyle.Fill;
            content.BringToFront();
        }

        public static void Tabs(TabControl tabs)
        {
            tabs.Padding = new Point(tabs.LogicalToDeviceUnits(10), tabs.LogicalToDeviceUnits(6));
            foreach (TabPage page in tabs.TabPages)
            {
                page.Padding = Padding.Empty;
            }
        }

        //flat rows with an icon, as in the explorer
        public static void List(ThemeListView list, Theme theme, char glyph)
        {
            var glyphSize = list.LogicalToDeviceUnits(16);
            list.BorderStyle = BorderStyle.None;
            list.FullRowSelect = true;
            list.RowImage = (item) => FileGlyphs.Glyph(glyph, glyphSize, theme.Icon);
            list.FlatRows = true;
        }

        //a plain multiline text box that is the whole content
        public static void TextArea(TextBox box, Theme theme)
        {
            box.BorderStyle = BorderStyle.None;
            box.BackColor = theme.RowBack;
            Fill(box);
        }
    }

    //a list with groups: the native group header is dark blue on any ground, so it is drawn here
    internal sealed class GroupedListView : ThemeListView
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int left, top, right, bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct NMHDR
        {
            public IntPtr hwndFrom, idFrom;
            public int code;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct NMLVCUSTOMDRAW
        {
            public NMHDR hdr;
            public int dwDrawStage;
            public IntPtr hdc;
            public RECT rc;
            public IntPtr dwItemSpec;
            public int uItemState;
            public IntPtr lItemlParam;
            public int clrText, clrTextBk, iSubItem, dwItemType;
        }

        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wparam, ref RECT rect);

        private Theme? theme;

        [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Theme GroupTheme { set { theme = value; Invalidate(); } }

        protected override void WndProc(ref Message m)
        {
            if ((m.Msg == 0x204E) && (theme is DarkTheme)) //reflected WM_NOTIFY
            {
                var draw = Marshal.PtrToStructure<NMLVCUSTOMDRAW>(m.LParam);
                if ((draw.hdr.code == -12) && (draw.dwDrawStage == 0x1) && (draw.dwItemType == 0x1)) //custom draw of a group
                {
                    DrawGroup(draw.hdc, (int)draw.dwItemSpec.ToInt64());
                    m.Result = (IntPtr)0x4; //CDRF_SKIPDEFAULT
                    return;
                }
            }
            base.WndProc(ref m);
        }

        private void DrawGroup(IntPtr hdc, int id)
        {
            var rect = new RECT { top = 1 }; //LVGGR_HEADER
            if (SendMessage(Handle, 0x1062, (IntPtr)id, ref rect) == IntPtr.Zero) return; //LVM_GETGROUPRECT
            var header = "";
            foreach (ListViewGroup group in Groups)
            {
                //the native id of a group is internal to the list
                if (typeof(ListViewGroup).GetProperty("ID", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(group) is int native && (native == id))
                {
                    header = group.Header;
                }
            }
            var bounds = Rectangle.FromLTRB(rect.left, rect.top, rect.right, rect.bottom);
            using var g = Graphics.FromHdc(hdc);
            using (var back = new SolidBrush(theme!.RowBack))
            {
                g.FillRectangle(back, bounds);
            }
            var left = LogicalToDeviceUnits(11);
            using var bold = new Font("Segoe UI Semibold", Font.SizeInPoints);
            TextRenderer.DrawText(g, header, bold, Rectangle.FromLTRB(left, bounds.Top, bounds.Right, bounds.Bottom), theme.TextDim, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
    }

    //pages reach the edges of the control, without the native frame around them
    internal sealed class FlushTabControl : TabControl
    {
        public override Rectangle DisplayRectangle
        {
            get
            {
                var r = base.DisplayRectangle;
                return Rectangle.FromLTRB(0, r.Top, Width, Height);
            }
        }
    }
}
