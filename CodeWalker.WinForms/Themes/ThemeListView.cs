using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CodeWalker.WinForms.Themes
{
    public class ThemeListView : ListView
    {
        private Theme? Theme;

        [StructLayout(LayoutKind.Sequential)]
        private struct NMHDR
        {
            public IntPtr hwndFrom;
            public IntPtr idFrom;
            public int code;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct NMCUSTOMDRAW
        {
            public NMHDR hdr;
            public int dwDrawStage;
            public IntPtr hdc;
            public int left, top, right, bottom;
            public IntPtr dwItemSpec;
            public int uItemState;
            public IntPtr lItemlParam;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int left, top, right, bottom; }
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

        private bool flatRows;
        private string emptyText = "";
        private ImageList? RowSpacer;
        private ImageList? viewIcons;
        private int HoverIndex = -1;

        //owner drawn rows and header in the details view; rows are taller and striped
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool FlatRows { get => flatRows; set { flatRows = value; UpdateImageList(); Invalidate(); } }
        //shown in place of the first row when there are no rows
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string EmptyText { get => emptyText; set { if (emptyText != value) { emptyText = value; Invalidate(); } } }
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Func<ListViewItem, Image?>? RowImage { get; set; }
        //indices of the columns drawn in the dim text colour
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public HashSet<int>? DimColumns { get; set; }
        //the icons of the views other than details
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public ImageList? ViewIcons { get => viewIcons; set { viewIcons = value; UpdateImageList(); } }

        private bool DrawFlat => flatRows && (Theme != null) && (View == View.Details);

        public ThemeListView()
        {
            DoubleBuffered = true;
        }

        public void SetTheme(Theme theme)
        {
            Theme = theme;
            BackColor = theme.WindowBack;
            ForeColor = theme.Fore;
            ApplyNative();
            Invalidate();
        }

        public int HeaderHeight
        {
            get
            {
                var header = HeaderHandle;
                return ((header != IntPtr.Zero) && GetWindowRect(header, out var r)) ? r.bottom - r.top : 0;
            }
        }

        //a blank image list sets the row height and keeps the native label (hit testing, rename box) where the name is drawn
        public void UpdateImageList()
        {
            if (!flatRows) return;
            if (View != View.Details)
            {
                SmallImageList = viewIcons;
                return;
            }
            var size = new Size(LogicalToDeviceUnits(38) - 4, LogicalToDeviceUnits(25) - 1);
            if ((RowSpacer == null) || (RowSpacer.ImageSize != size))
            {
                var old = RowSpacer;
                RowSpacer = new ImageList { ImageSize = size, ColorDepth = ColorDepth.Depth32Bit };
                SmallImageList = RowSpacer;
                old?.Dispose();
            }
            SmallImageList = RowSpacer;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyNative();
        }
        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            UpdateImageList();
        }
        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            if (flatRows) Invalidate();
        }
        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            if (flatRows) Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (DrawFlat) SetHover(GetItemAt(e.X, e.Y)?.Index ?? -1);
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (DrawFlat) SetHover(-1);
        }

        private void SetHover(int index)
        {
            if (index == HoverIndex) return;
            var old = HoverIndex;
            HoverIndex = index;
            InvalidateRow(old);
            InvalidateRow(index);
        }
        private void InvalidateRow(int index)
        {
            var count = VirtualMode ? VirtualListSize : Items.Count;
            if ((index < 0) || (index >= count)) return;
            var r = GetItemRect(index);
            Invalidate(new Rectangle(0, r.Y, ClientSize.Width, r.Height));
        }

        private IntPtr HeaderHandle => IsHandleCreated ? ThemeNative.SendMessage(Handle, 0x101F, IntPtr.Zero, IntPtr.Zero) : IntPtr.Zero;

        private void ApplyNative()
        {
            if (!IsHandleCreated || (Theme == null)) return;
            var dark = Theme is DarkTheme;
            try
            {
                ThemeNative.SetWindowTheme(Handle, dark ? "DarkMode_Explorer" : "Explorer", null);
                var header = HeaderHandle;
                if (header != IntPtr.Zero)
                {
                    ThemeNative.SetWindowTheme(header, dark ? "DarkMode_ItemsView" : "ItemsView", null);
                }
            }
            catch
            {
            }
        }

        protected override void WndProc(ref Message m)
        {
            if ((m.Msg == 0x004E) && (flatRows || (Theme is DarkTheme))) //WM_NOTIFY from the header
            {
                var nm = Marshal.PtrToStructure<NMHDR>(m.LParam);
                if ((nm.code == -12) && (nm.hwndFrom == HeaderHandle) && (Theme != null))
                {
                    var cd = Marshal.PtrToStructure<NMCUSTOMDRAW>(m.LParam);
                    if (cd.dwDrawStage == 0x1)
                    {
                        m.Result = (IntPtr)(flatRows ? 0x30 : 0x20);
                        return;
                    }
                    if ((cd.dwDrawStage == 0x2) && flatRows)
                    {
                        DrawHeaderEnd(cd);
                        m.Result = IntPtr.Zero;
                        return;
                    }
                    if (cd.dwDrawStage == 0x10001)
                    {
                        if (flatRows)
                        {
                            DrawHeaderItem(cd);
                            m.Result = (IntPtr)0x4; //CDRF_SKIPDEFAULT
                            return;
                        }
                        ThemeNative.SetTextColor(cd.hdc, ColorTranslator.ToWin32(Theme.Fore));
                        m.Result = IntPtr.Zero;
                        return;
                    }
                }
            }
            if ((m.Msg == 0x204E) && DrawFlat) //reflected custom draw of the list itself
            {
                var nm = Marshal.PtrToStructure<NMHDR>(m.LParam);
                if ((nm.code == -12) && (nm.hwndFrom == Handle))
                {
                    var cd = Marshal.PtrToStructure<NMCUSTOMDRAW>(m.LParam);
                    switch (cd.dwDrawStage)
                    {
                        case 0x1: m.Result = (IntPtr)0x30; return; //notify items and post paint
                        case 0x2: DrawEnd(cd.hdc); m.Result = IntPtr.Zero; return;
                        case 0x10001: DrawRow(cd.hdc, (int)cd.dwItemSpec.ToInt64()); m.Result = (IntPtr)0x4; return;
                    }
                }
            }
            base.WndProc(ref m);
            if (((m.Msg == 0x020A) || (m.Msg == 0x0115)) && DrawFlat) //scrolled under a still mouse
            {
                var p = PointToClient(MousePosition);
                SetHover(ClientRectangle.Contains(p) ? (GetItemAt(p.X, p.Y)?.Index ?? -1) : -1);
            }
        }

        private static void Fill(Graphics g, Color color, int x, int y, int w, int h)
        {
            using var brush = new SolidBrush(color);
            g.FillRectangle(brush, x, y, w, h);
        }

        private void DrawRow(IntPtr hdc, int index)
        {
            var theme = Theme!; //only custom draw with a theme set gets here
            var count = VirtualMode ? VirtualListSize : Items.Count;
            if ((index < 0) || (index >= count)) return;
            var item = Items[index];
            var row = GetItemRect(index);
            var state = (int)ThemeNative.SendMessage(Handle, 0x102C, (IntPtr)index, (IntPtr)0x3); //LVM_GETITEMSTATE focused | selected
            var selected = (state & 0x2) != 0;
            var back = selected ? (Focused ? theme.Selection : theme.SelectionIdle)
                : (index == HoverIndex) ? theme.RowHover
                : ((index & 1) != 0) ? theme.RowAltBack : theme.RowBack;
            var fore = (selected && Focused) ? theme.SelectionText : theme.Fore;
            var dim = (selected && Focused) ? theme.SelectionText : theme.TextDim;
            var pad = LogicalToDeviceUnits(10);
            const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

            using var g = Graphics.FromHdc(hdc);
            Fill(g, back, 0, row.Y, Math.Max(ClientSize.Width, row.Right), row.Height);
            var x = row.X;
            for (int i = 0; i < Columns.Count; i++)
            {
                var w = Columns[i].Width;
                if (w <= 0) continue;
                var text = (i == 0) ? item.Text : (i < item.SubItems.Count) ? item.SubItems[i].Text : "";
                Rectangle r;
                if (i == 0)
                {
                    var image = RowImage?.Invoke(item);
                    if (image != null)
                    {
                        g.DrawImage(image, x + LogicalToDeviceUnits(11), row.Y + (row.Height - image.Height) / 2, image.Width, image.Height);
                    }
                    var left = LogicalToDeviceUnits(38);
                    r = new Rectangle(x + left, row.Y, w - left - LogicalToDeviceUnits(4), row.Height);
                }
                else
                {
                    r = new Rectangle(x + pad, row.Y, w - pad * 2, row.Height);
                }
                if (r.Width > 0)
                {
                    var align = (Columns[i].TextAlign == HorizontalAlignment.Right) ? TextFormatFlags.Right : TextFormatFlags.Left;
                    var secondary = DimColumns?.Contains(i) ?? false;
                    TextRenderer.DrawText(g, text, Font, r, secondary ? dim : fore, flags | align);
                }
                x += w;
                Fill(g, theme.ColumnLine, x - 1, row.Y, 1, row.Height);
            }
            if (((state & 0x1) != 0) && !selected && Focused && ShowFocusCues)
            {
                using var pen = new Pen(theme.HeaderLine);
                g.DrawRectangle(pen, 0, row.Y, ClientSize.Width - 1, row.Height - 1);
            }
        }

        private void DrawEnd(IntPtr hdc)
        {
            var theme = Theme!; //only custom draw with a theme set gets here
            var count = VirtualMode ? VirtualListSize : Items.Count;
            using var g = Graphics.FromHdc(hdc);
            var top = (count > 0) ? GetItemRect(count - 1).Bottom : HeaderHeight;
            if (top < ClientSize.Height)
            {
                Fill(g, theme.RowBack, 0, top, ClientSize.Width, ClientSize.Height - top); //no column lines below the rows
            }
            if ((count > 0) || string.IsNullOrEmpty(emptyText)) return;
            var left = LogicalToDeviceUnits(11);
            var r = new Rectangle(left, HeaderHeight, ClientSize.Width - left, LogicalToDeviceUnits(25));
            TextRenderer.DrawText(g, emptyText, Font, r, theme.TextDim, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }

        private void DrawHeaderItem(NMCUSTOMDRAW cd)
        {
            var theme = Theme!; //only custom draw with a theme set gets here
            var index = (int)cd.dwItemSpec.ToInt64();
            if ((index < 0) || (index >= Columns.Count)) return;
            var r = Rectangle.FromLTRB(cd.left, cd.top, cd.right, cd.bottom);
            if (r.Width <= 0) return;
            var active = (cd.uItemState & 0x41) != 0; //CDIS_SELECTED | CDIS_HOT
            var pad = LogicalToDeviceUnits((index == 0) ? 11 : 10);

            var order = SortOrder.None;
            var hditem = new ListViewExtensions.HDITEM { mask = ListViewExtensions.HDITEM.Mask.Format };
            if (ListViewExtensions.SendMessage(HeaderHandle, ListViewExtensions.HDM_GETITEM, (IntPtr)index, ref hditem) != IntPtr.Zero)
            {
                if ((hditem.fmt & ListViewExtensions.HDITEM.Format.SortUp) != 0) order = SortOrder.Ascending;
                if ((hditem.fmt & ListViewExtensions.HDITEM.Format.SortDown) != 0) order = SortOrder.Descending;
            }

            using var g = Graphics.FromHdc(cd.hdc);
            Fill(g, active ? theme.HeaderHover : theme.HeaderBack, r.X, r.Y, r.Width, r.Height);
            Fill(g, theme.HeaderLine, r.Right - 1, r.Y, 1, r.Height);
            var text = new Rectangle(r.X + pad, r.Y, r.Width - pad * 2, r.Height);
            if (order != SortOrder.None)
            {
                var tw = LogicalToDeviceUnits(8);
                var th = LogicalToDeviceUnits(5);
                var tx = r.Right - tw - LogicalToDeviceUnits(9);
                var ty = r.Y + (r.Height - th) / 2;
                var up = order == SortOrder.Ascending;
                var points = new[] { new PointF(tx, up ? ty + th : ty), new PointF(tx + tw, up ? ty + th : ty), new PointF(tx + tw / 2.0f, up ? ty : ty + th) };
                if (tx > r.X)
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using var brush = new SolidBrush(theme.Fore);
                    g.FillPolygon(brush, points);
                    g.SmoothingMode = SmoothingMode.Default;
                }
                text.Width = tx - text.X - LogicalToDeviceUnits(4);
            }
            if (text.Width > 0)
            {
                TextRenderer.DrawText(g, Columns[index].Text, Font, text, theme.Fore, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            }
        }

        private void DrawHeaderEnd(NMCUSTOMDRAW cd)
        {
            var theme = Theme!; //only custom draw with a theme set gets here
            var header = HeaderHandle;
            var end = 0;
            var rect = Marshal.AllocHGlobal(Marshal.SizeOf<RECT>());
            try
            {
                for (int i = 0; i < Columns.Count; i++)
                {
                    if (ThemeNative.SendMessage(header, 0x1207, (IntPtr)i, rect) != IntPtr.Zero) //HDM_GETITEMRECT
                    {
                        end = Math.Max(end, Marshal.PtrToStructure<RECT>(rect).right);
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(rect);
            }
            if (end >= cd.right) return;
            using var g = Graphics.FromHdc(cd.hdc);
            Fill(g, theme.HeaderBack, end, cd.top, cd.right - end, cd.bottom - cd.top);
        }
    }
}
