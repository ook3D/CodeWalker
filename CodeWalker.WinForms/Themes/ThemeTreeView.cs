using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace CodeWalker.WinForms.Themes
{
    //owner drawn folder tree with the same rows as ThemeListView
    public class ThemeTreeView : TreeView
    {
        private Theme? Theme;
        private ImageList? Spacer;
        private TreeNode? HoverNode;

        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Func<TreeNode, Image?>? NodeImage { get; set; }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.Style |= 0x8000; //TVS_NOHSCROLL
                return cp;
            }
        }

        public ThemeTreeView()
        {
            DrawMode = TreeViewDrawMode.OwnerDrawAll;
        }

        public void SetTheme(Theme theme)
        {
            Theme = theme;
            BackColor = theme.RowBack;
            ForeColor = theme.Fore;
            ApplyMetrics();
            ApplyNative();
            Invalidate();
        }

        //the blank image list and the indent put the native expand button and label where they are drawn
        private void ApplyMetrics()
        {
            ItemHeight = LogicalToDeviceUnits(25);
            Indent = LogicalToDeviceUnits(16);
            var size = new Size(LogicalToDeviceUnits(18), LogicalToDeviceUnits(16)); //a native label close to where the name is drawn
            if ((Spacer == null) || (Spacer.ImageSize != size))
            {
                var old = Spacer;
                Spacer = new ImageList { ImageSize = size, ColorDepth = ColorDepth.Depth32Bit };
                ImageList = Spacer;
                old?.Dispose();
            }
        }

        private void ApplyNative()
        {
            if (!IsHandleCreated || (Theme == null)) return;
            try
            {
                ThemeNative.SetWindowTheme(Handle, (Theme is DarkTheme) ? "DarkMode_Explorer" : "Explorer", null);
                ThemeNative.SendMessage(Handle, 0x112C, (IntPtr)0x4, (IntPtr)0x4); //TVS_EX_DOUBLEBUFFER
            }
            catch
            {
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyNative();
        }
        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            if (Theme != null) ApplyMetrics();
        }
        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }
        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            SetHover(GetNodeAt(e.X, e.Y));
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            SetHover(null);
        }
        protected override void WndProc(ref Message m)
        {
            //a double click on a check box would toggle the native state only
            if ((m.Msg == 0x0203) && CheckBoxes && (HitTest(PointToClient(MousePosition)).Location == TreeViewHitTestLocations.StateImage))
            {
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
            if ((m.Msg == 0x020A) || (m.Msg == 0x0115)) //scrolled under a still mouse
            {
                var p = PointToClient(MousePosition);
                SetHover(ClientRectangle.Contains(p) ? GetNodeAt(p) : null);
            }
        }

        private void SetHover(TreeNode? node)
        {
            if (node == HoverNode) return;
            var old = HoverNode;
            HoverNode = node;
            InvalidateRow(old);
            InvalidateRow(node);
        }
        private void InvalidateRow(TreeNode? node)
        {
            if (node?.TreeView != this) return;
            var r = node.Bounds;
            if (r.Height > 0) Invalidate(new Rectangle(0, r.Y, ClientSize.Width, r.Height));
        }

        private const TextFormatFlags RowText = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        protected override void OnDrawNode(DrawTreeNodeEventArgs e)
        {
            if ((Theme == null) || (e.Node == null))
            {
                e.DrawDefault = true;
                return;
            }
            var label = e.Node.Bounds;
            if ((e.Bounds.Height <= 0) || (label.Height <= 0)) return;
            //colours that code gave a node are kept; the system highlight stands for a picked row, as in a multiple selection
            var picked = e.Node.BackColor == SystemColors.Highlight;
            var selected = e.Node.IsSelected || picked;
            var back = selected ? (Focused ? Theme.Selection : Theme.SelectionIdle)
                : !e.Node.BackColor.IsEmpty ? e.Node.BackColor
                : (e.Node == HoverNode) ? Theme.RowHover : Theme.RowBack;
            var fore = (selected && Focused) ? Theme.SelectionText : (picked || e.Node.ForeColor.IsEmpty) ? Theme.Fore : e.Node.ForeColor;
            var g = e.Graphics;
            var row = new Rectangle(0, label.Y, ClientSize.Width, label.Height);
            using (var brush = new SolidBrush(back))
            {
                g.FillRectangle(brush, row);
            }

            var left = e.Node.Level * Indent; //the native expand button slot
            if (e.Node.Nodes.Count > 0)
            {
                var chevron = FileGlyphs.Glyph(e.Node.IsExpanded ? FileGlyphs.ChevronDown : FileGlyphs.ChevronRight, LogicalToDeviceUnits(10), (selected && Focused) ? Theme.SelectionText : Theme.TextDim);
                g.DrawImage(chevron, left + (Indent - chevron.Width) / 2, row.Y + (row.Height - chevron.Height) / 2, chevron.Width, chevron.Height);
            }
            var shift = 0;
            if (CheckBoxes)
            {
                var size = LogicalToDeviceUnits(14);
                var box = new Rectangle(left + Indent + LogicalToDeviceUnits(1), row.Y + (row.Height - size) / 2, size, size); //the native state image slot
                ThemeStyle.DrawCheckBox(g, box, e.Node.Checked, Enabled, false, Theme);
                shift = LogicalToDeviceUnits(18);
            }
            var image = NodeImage?.Invoke(e.Node);
            if (image != null)
            {
                g.DrawImage(image, left + shift + Indent + LogicalToDeviceUnits(1), row.Y + (row.Height - image.Height) / 2, image.Width, image.Height);
            }
            var x = left + shift + LogicalToDeviceUnits(38); //a top level name lines up with the names in the file list
            var right = ClientSize.Width - LogicalToDeviceUnits(4);
            if (right <= x) return;
            TextRenderer.DrawText(g, e.Node.Text, Font, new Rectangle(x, row.Y, right - x, row.Height), fore, RowText);
        }
    }
}
