using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CodeWalker.WinForms.Themes
{
    //window subclasses for the parts the controls paint natively
    public static partial class ThemeStyle
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct PAINTSTRUCT
        {
            public IntPtr hdc;
            public int fErase, left, top, right, bottom, fRestore, fIncUpdate;
            public long reserved0, reserved1, reserved2, reserved3;
        }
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
        private struct DRAWITEMSTRUCT
        {
            public int CtlType, CtlID, itemID, itemAction, itemState;
            public IntPtr hwndItem, hDC;
            public int left, top, right, bottom;
            public IntPtr itemData;
        }

        [DllImport("user32.dll")] private static extern IntPtr BeginPaint(IntPtr hwnd, out PAINTSTRUCT ps);
        [DllImport("user32.dll")] private static extern bool EndPaint(IntPtr hwnd, ref PAINTSTRUCT ps);
        [DllImport("user32.dll")] private static extern IntPtr GetWindowDC(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
        [DllImport("user32.dll")] private static extern bool RedrawWindow(IntPtr hwnd, IntPtr rect, IntPtr region, int flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);

        private const int WM_DESTROY = 0x2, WM_SETFOCUS = 0x7, WM_PAINT = 0xF, WM_ERASEBKGND = 0x14, WM_NOTIFY = 0x4E, WM_NCPAINT = 0x85, WM_PRINT = 0x317;
        private const int WM_REFLECT = 0x2000, WM_DRAWITEM = 0x2B;

        //follows the control through handle re-creation; passes everything on unless the theme is dark
        private class ControlHook : NativeWindow
        {
            protected readonly Control Target;

            public ControlHook(Control target)
            {
                Target = target;
                target.HandleCreated += (s, e) => Attach();
                target.HandleDestroyed += (s, e) => ReleaseHandle();
                if (target.IsHandleCreated) Attach();
            }

            private void Attach()
            {
                if (Handle != Target.Handle) AssignHandle(Target.Handle);
                OnAttached();
            }

            protected virtual void OnAttached() { }

            public virtual void ThemeChanged(Theme theme)
            {
                Redraw();
            }

            protected void Redraw()
            {
                if (Target.IsHandleCreated) RedrawWindow(Target.Handle, IntPtr.Zero, IntPtr.Zero, 0x401); //RDW_INVALIDATE | RDW_FRAME
            }

            protected override void WndProc(ref Message m)
            {
                var theme = DarkThemeOf(Target);
                if (theme == null)
                {
                    base.WndProc(ref m);
                    return;
                }
                Process(ref m, theme);
            }

            //on to the control itself
            protected void Pass(ref Message m)
            {
                base.WndProc(ref m);
            }

            protected virtual void Process(ref Message m, Theme theme)
            {
                Pass(ref m);
            }
        }

        //a rounded 1 px border in the outer ring of a box, everything inside that ring untouched.
        //a sunken border leaves 2 px and a single one 1 px, so the radius is kept small enough to clear what is inside
        private static void DrawBoxFrame(Graphics g, Control box, Theme theme, BorderStyle style)
        {
            var width = (style == BorderStyle.Fixed3D) ? 2 : 1;
            var radius = (style == BorderStyle.Fixed3D) ? Math.Min(box.LogicalToDeviceUnits(ThemeShapes.ControlRadius), 5) : 2;
            var r = new Rectangle(0, 0, box.Width, box.Height);
            var inner = r;
            inner.Inflate(-width, -width);
            var saved = g.Save();
            g.SetClip(r, CombineMode.Intersect);
            g.ExcludeClip(inner);
            Fill(g, Behind(box, theme), r);
            ThemeShapes.Fill(g, box.BackColor, r, radius);
            ThemeShapes.Stroke(g, box.ContainsFocus ? theme.Accent : theme.FieldBorder, r, radius);
            g.Restore(saved);
        }

        private class FrameHook : ControlHook
        {
            private readonly Func<BorderStyle> Border;

            public FrameHook(Control target, Func<BorderStyle> border) : base(target)
            {
                Border = border;
                target.GotFocus += (s, e) => Redraw();
                target.LostFocus += (s, e) => Redraw();
            }

            protected override void Process(ref Message m, Theme theme)
            {
                Pass(ref m);
                //a single line border of an edit is no frame: the control paints it inside its client area
                var inside = (m.Msg == WM_PAINT) && (Border() == BorderStyle.FixedSingle) && (Target.ClientSize == Target.Size);
                if ((m.Msg == WM_NCPAINT) || (m.Msg == WM_SETFOCUS) || inside)
                {
                    var hdc = GetWindowDC(Handle);
                    if (hdc != IntPtr.Zero)
                    {
                        DrawFrame(hdc, theme);
                        ReleaseDC(Handle, hdc);
                    }
                }
                else if ((m.Msg == WM_PRINT) && (m.WParam != IntPtr.Zero))
                {
                    DrawFrame(m.WParam, theme);
                }
            }

            protected void DrawFrame(IntPtr hdc, Theme theme)
            {
                var style = Border();
                if (style == BorderStyle.None) return;
                using var g = Graphics.FromHdc(hdc);
                DrawBoxFrame(g, Target, theme, style);
            }
        }

        private sealed class UpDownHook : ControlHook
        {
            private int Hot = -1; //0 up, 1 down

            public UpDownHook(UpDownBase target) : base(target)
            {
                target.Enter += (s, e) => Redraw();
                target.Leave += (s, e) => Redraw();
                var buttons = target.Controls[0]; //the up and down buttons
                buttons.Paint += Buttons_Paint;
                buttons.MouseMove += (s, e) => SetHot(buttons, (e.Y < buttons.Height / 2) ? 0 : 1);
                buttons.MouseLeave += (s, e) => SetHot(buttons, -1);
            }

            private void SetHot(Control buttons, int half)
            {
                if (half == Hot) { return; }
                Hot = half;
                buttons.Invalidate();
            }

            protected override void Process(ref Message m, Theme theme)
            {
                Pass(ref m);
                if (m.Msg == WM_PAINT)
                {
                    using var g = Graphics.FromHwnd(Handle);
                    DrawBorder(g, theme);
                }
                else if ((m.Msg == WM_PRINT) && (m.WParam != IntPtr.Zero))
                {
                    using var g = Graphics.FromHdc(m.WParam);
                    DrawBorder(g, theme);
                }
            }

            private void DrawBorder(Graphics g, Theme theme)
            {
                var style = ((UpDownBase)Target).BorderStyle;
                if (style != BorderStyle.None) { DrawBoxFrame(g, Target, theme, style); }
            }

            private void Buttons_Paint(object? sender, PaintEventArgs e)
            {
                var theme = DarkThemeOf(Target);
                if (theme == null) return;
                var buttons = (Control)sender!;
                var g = e.Graphics;
                g.Clear(Target.BackColor);
                var size = buttons.LogicalToDeviceUnits(8);
                var half = buttons.Height / 2;
                var x = (buttons.Width - size) / 2;
                Color Chevron(int which) => !Target.Enabled ? theme.MenuTextDisabled : (Hot == which) ? theme.Fore : theme.TextDim;
                g.DrawImage(FileGlyphs.Glyph(FileGlyphs.ChevronUp, size, Chevron(0)), x, (half - size) / 2, size, size);
                g.DrawImage(FileGlyphs.Glyph(FileGlyphs.ChevronDown, size, Chevron(1)), x, half + (buttons.Height - half - size) / 2, size, size);
                //the buttons lie over the corners of the box, so its border is theirs to draw there
                g.TranslateTransform(-buttons.Left, -buttons.Top);
                DrawBorder(g, theme);
                g.ResetTransform();
            }
        }

        //the background of a list row, the selected one as an inset rounded fill
        private static void DrawRow(Graphics g, ListBox list, Rectangle r, bool selected, Theme theme)
        {
            Fill(g, list.BackColor, r);
            if (!selected) { return; }
            var row = Rectangle.Inflate(r, -list.LogicalToDeviceUnits(2), 0);
            row.Height -= 1; //rows picked together stay apart
            var color = (list.Focused && list.Enabled) ? theme.Selection : theme.SelectionIdle;
            ThemeShapes.Fill(g, color, row, list.LogicalToDeviceUnits(ThemeShapes.ControlRadius));
        }

        //the rows of a plain list box, owner drawn while the theme is dark
        private sealed class ListHook : FrameHook
        {
            private bool Stale = true; //the items have changed since they were measured

            public ListHook(ListBox target) : base(target, () => target.BorderStyle)
            {
                target.DrawItem += Draw;
                target.FontChanged += (s, e) => Resize();
                target.HandleCreated += (s, e) => Resize();
            }

            private bool Ours => (DarkThemeOf(Target) != null) && States.TryGetValue(Target, out var state) && state.Changes.ContainsKey("DrawMode");

            private void Resize()
            {
                Stale = true;
                if (Ours) { ((ListBox)Target).ItemHeight = RowHeight((ListBox)Target); }
            }

            private void Draw(object? sender, DrawItemEventArgs e)
            {
                if (!Ours) { return; }
                var list = (ListBox)Target;
                var theme = DarkThemeOf(list)!;
                DrawRow(e.Graphics, list, e.Bounds, (e.State & DrawItemState.Selected) != 0, theme);
                if ((e.Index < 0) || (e.Index >= list.Items.Count)) { return; }
                var pad = list.LogicalToDeviceUnits(4);
                var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
                if (list.UseTabStops) { flags |= TextFormatFlags.ExpandTabs; }
                var width = e.Bounds.Width - pad;
                if (list.HorizontalScrollbar) { width = Math.Max(width, TextWidth(list, e.Index)); } //scrolled to, not cut short
                else { flags |= TextFormatFlags.EndEllipsis; }
                TextRenderer.DrawText(e.Graphics, list.GetItemText(list.Items[e.Index]), list.Font, new Rectangle(e.Bounds.X + pad, e.Bounds.Y, width, e.Bounds.Height),
                    list.Enabled ? list.ForeColor : theme.MenuTextDisabled, flags);
            }

            private static int TextWidth(ListBox list, int index) =>
                TextRenderer.MeasureText(list.GetItemText(list.Items[index]), list.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.ExpandTabs).Width;

            //a drawn list does not work out how far it scrolls sideways
            private void Measure()
            {
                Stale = false;
                var list = (ListBox)Target;
                if (!list.HorizontalScrollbar || (list.HorizontalExtent != 0)) { return; }
                var widest = 0;
                for (var i = 0; i < list.Items.Count; i++)
                {
                    widest = Math.Max(widest, TextWidth(list, i));
                }
                ThemeNative.SendMessage(Handle, 0x194, (IntPtr)(widest + (list.LogicalToDeviceUnits(4) * 2)), IntPtr.Zero); //LB_SETHORIZONTALEXTENT
            }

            protected override void Process(ref Message m, Theme theme)
            {
                if ((m.Msg == WM_PAINT) && Stale && Ours) { Measure(); }
                base.Process(ref m, theme);
                if (m.Msg is 0x180 or 0x181 or 0x182 or 0x184) { Stale = true; } //LB_ADDSTRING, INSERTSTRING, DELETESTRING, RESETCONTENT
            }
        }

        //draws over the rows of a checked list, whose boxes cannot be themed
        private sealed class CheckListHook : FrameHook
        {
            public CheckListHook(CheckedListBox target) : base(target, () => target.BorderStyle) { }

            protected override void Process(ref Message m, Theme theme)
            {
                base.Process(ref m, theme);
                if (m.Msg != WM_REFLECT + WM_DRAWITEM) return;
                var list = (CheckedListBox)Target;
                var item = Marshal.PtrToStructure<DRAWITEMSTRUCT>(m.LParam);
                if ((item.itemID < 0) || (item.itemID >= list.Items.Count)) return;
                var r = Rectangle.FromLTRB(item.left, item.top, item.right, item.bottom);
                var selected = (item.itemState & 0x1) != 0; //ODS_SELECTED
                using var g = Graphics.FromHdc(item.hDC);
                DrawRow(g, list, r, selected, theme);
                var size = Math.Min(list.LogicalToDeviceUnits(13), r.Height - 1);
                var check = list.GetItemCheckState(item.itemID);
                DrawCheckBox(g, new Rectangle(r.X + list.LogicalToDeviceUnits(4), r.Y + (r.Height - size) / 2, size, size), (check == CheckState.Indeterminate) ? null : (check == CheckState.Checked), list.Enabled, false, theme);
                var x = r.X + size + list.LogicalToDeviceUnits(8);
                TextRenderer.DrawText(g, list.GetItemText(list.Items[item.itemID]), list.Font, Rectangle.FromLTRB(x, r.Y, r.Right, r.Bottom),
                    list.Enabled ? list.ForeColor : theme.MenuTextDisabled, LineText | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            }
        }

        //dark header of a plain list view
        private sealed class ListViewHook : FrameHook
        {
            public ListViewHook(ListView target) : base(target, () => target.BorderStyle) { }

            private IntPtr Header => ThemeNative.SendMessage(Target.Handle, 0x101F, IntPtr.Zero, IntPtr.Zero); //LVM_GETHEADER

            protected override void OnAttached()
            {
                if (States.TryGetValue(Target, out var state)) ThemeChanged(state.Theme);
            }

            public override void ThemeChanged(Theme theme)
            {
                if (Target.IsHandleCreated && (Header != IntPtr.Zero))
                {
                    ThemeNative.SetWindowTheme(Header, IsDark(theme) ? "DarkMode_ItemsView" : "ItemsView", null);
                }
                base.ThemeChanged(theme);
            }

            protected override void Process(ref Message m, Theme theme)
            {
                if ((m.Msg == WM_NOTIFY) && !((ListView)Target).OwnerDraw)
                {
                    var nm = Marshal.PtrToStructure<NMHDR>(m.LParam);
                    if ((nm.code == -12) && (nm.hwndFrom == Header)) //NM_CUSTOMDRAW
                    {
                        var draw = Marshal.PtrToStructure<NMCUSTOMDRAW>(m.LParam);
                        if (draw.dwDrawStage == 0x1)
                        {
                            m.Result = (IntPtr)0x20; //notify items
                            return;
                        }
                        if (draw.dwDrawStage == 0x10001)
                        {
                            ThemeNative.SetTextColor(draw.hdc, ColorTranslator.ToWin32(theme.Fore));
                            m.Result = IntPtr.Zero;
                            return;
                        }
                    }
                }
                base.Process(ref m, theme);
            }
        }

        //a button of the property grid: it draws its combo box look after raising Paint, so all of the painting is taken
        private sealed class GridButtonHook : ControlHook
        {
            private readonly PropertyGrid Grid;

            public GridButtonHook(PropertyGrid grid, Button target) : base(target)
            {
                Grid = grid;
            }

            protected override void WndProc(ref Message m)
            {
                var theme = DarkThemeOf(Grid); //the button has no theme of its own
                if ((theme != null) && (m.Msg == WM_PAINT) && (m.WParam == IntPtr.Zero))
                {
                    var hdc = BeginPaint(Handle, out var ps);
                    using (var g = Graphics.FromHdc(hdc))
                    {
                        PaintGridButton((Button)Target, g, theme);
                    }
                    EndPaint(Handle, ref ps);
                    return;
                }
                base.WndProc(ref m);
                if ((theme != null) && (m.Msg == WM_PRINT))
                {
                    using var g = Graphics.FromHdc(m.WParam);
                    PaintGridButton((Button)Target, g, theme);
                }
            }
        }

        //dark check boxes: the native state images are swapped for drawn ones
        private sealed class TreeHook : FrameHook
        {
            private ImageList? Boxes;
            private IntPtr Native;
            private IntPtr Window; //the handle Native came from

            public TreeHook(TreeView target) : base(target, () => target.BorderStyle)
            {
                target.Disposed += (s, e) => Boxes?.Dispose();
            }

            public override void ThemeChanged(Theme theme)
            {
                if (!IsDark(theme)) PutBack();
                base.ThemeChanged(theme);
            }

            private void PutBack()
            {
                if ((Window != IntPtr.Zero) && Target.IsHandleCreated && (Window == Target.Handle))
                {
                    ThemeNative.SendMessage(Window, 0x1109, (IntPtr)2, Native); //TVM_SETIMAGELIST, TVSIL_STATE
                }
                Window = IntPtr.Zero;
            }

            protected override void Process(ref Message m, Theme theme)
            {
                if (m.Msg == WM_DESTROY) PutBack(); //the tree destroys the list it holds, and the drawn one is reused
                base.Process(ref m, theme);
                //after painting: the native tree makes its own boxes on the first paint, over any set before it
                var tree = (TreeView)Target;
                if ((m.Msg == WM_PAINT) && tree.CheckBoxes && (tree.StateImageList == null)) SetBoxes(theme);
            }

            private void SetBoxes(Theme theme)
            {
                var current = ThemeNative.SendMessage(Handle, 0x1108, (IntPtr)2, IntPtr.Zero); //TVM_GETIMAGELIST
                if (current == IntPtr.Zero) return;
                var size = Target.LogicalToDeviceUnits(16);
                if (Boxes == null)
                {
                    Boxes = new ImageList { ImageSize = new Size(size, size), ColorDepth = ColorDepth.Depth32Bit };
                    _ = Boxes.Handle; //added before there is one, an image is only referred to, and these are disposed
                    var box = Target.LogicalToDeviceUnits(13);
                    var r = new Rectangle((size - box) / 2, (size - box) / 2, box, box);
                    foreach (var on in new bool?[] { null, false, true }) //no box, unchecked, checked
                    {
                        using var image = new Bitmap(size, size);
                        if (on != null)
                        {
                            using var g = Graphics.FromImage(image);
                            DrawCheckBox(g, r, on, true, false, theme);
                        }
                        Boxes.Images.Add(image);
                    }
                }
                if (current == Boxes.Handle) return;
                Window = Handle;
                Native = current;
                ThemeNative.SendMessage(Handle, 0x1109, (IntPtr)2, Boxes.Handle);
            }
        }

        //the whole tab strip and the border around the page
        private sealed class TabHook : ControlHook
        {
            private int Hot = -1;

            public TabHook(TabControl target) : base(target)
            {
                target.MouseMove += (s, e) => SetHot(TabAt(e.Location));
                target.MouseLeave += (s, e) => SetHot(-1);
            }

            private int TabAt(Point p)
            {
                var tabs = (TabControl)Target;
                for (var i = 0; i < tabs.TabCount; i++)
                {
                    if (tabs.GetTabRect(i).Contains(p)) return i;
                }
                return -1;
            }

            private void SetHot(int index)
            {
                if (index == Hot) return;
                Hot = index;
                Target.Invalidate();
            }

            protected override void Process(ref Message m, Theme theme)
            {
                if (m.Msg == WM_ERASEBKGND)
                {
                    m.Result = (IntPtr)1;
                    return;
                }
                if ((m.Msg == WM_PAINT) && (m.WParam == IntPtr.Zero))
                {
                    var hdc = BeginPaint(Handle, out var ps);
                    using (var g = Graphics.FromHdc(hdc))
                    using (var buffer = BufferedGraphicsManager.Current.Allocate(g, Target.ClientRectangle))
                    {
                        Draw(buffer.Graphics, theme);
                        buffer.Render();
                    }
                    EndPaint(Handle, ref ps);
                    var arrows = FindWindowEx(Handle, IntPtr.Zero, "msctls_updown32", null); //tabs that do not fit
                    if (arrows != IntPtr.Zero) ThemeNative.SetWindowTheme(arrows, "DarkMode_Explorer", null);
                    return;
                }
                Pass(ref m);
                if ((m.Msg == WM_PRINT) && (m.WParam != IntPtr.Zero))
                {
                    using var g = Graphics.FromHdc(m.WParam);
                    Draw(g, theme);
                }
            }

            private void Draw(Graphics g, Theme theme)
            {
                var tabs = (TabControl)Target;
                var back = tabs.Parent?.BackColor ?? theme.RowBack;
                g.Clear(back);
                var line = tabs.LogicalToDeviceUnits(3);
                var bottom = tabs.Alignment == TabAlignment.Bottom;
                if (tabs.TabCount > 0)
                {
                    var first = tabs.GetTabRect(0);
                    Fill(g, theme.ButtonBorder, new Rectangle(0, bottom ? first.Top - 1 : first.Bottom, tabs.Width, 1));
                }
                for (var i = 0; i < tabs.TabCount; i++)
                {
                    var r = tabs.GetTabRect(i);
                    var active = i == tabs.SelectedIndex;
                    var page = tabs.TabPages[i];
                    var radius = tabs.LogicalToDeviceUnits(ThemeShapes.ControlRadius);
                    if ((i == Hot) && !active) { ThemeShapes.Fill(g, theme.RowHover, Rectangle.Inflate(r, -tabs.LogicalToDeviceUnits(2), -tabs.LogicalToDeviceUnits(2)), radius); }
                    if (active)
                    {
                        var side = Math.Min(tabs.LogicalToDeviceUnits(6), r.Width / 4);
                        ThemeShapes.Fill(g, theme.Accent, new Rectangle(r.X + side, bottom ? r.Y : r.Bottom - line, r.Width - (side * 2), line), line / 2.0f);
                    }
                    var text = r;
                    var image = (tabs.ImageList == null) ? null
                        : (page.ImageIndex >= 0) ? tabs.ImageList.Images[page.ImageIndex]
                        : tabs.ImageList.Images[page.ImageKey];
                    if (image != null)
                    {
                        g.DrawImage(image, r.X + tabs.LogicalToDeviceUnits(4), r.Y + (r.Height - image.Height) / 2);
                        text = Rectangle.FromLTRB(r.X + image.Width + tabs.LogicalToDeviceUnits(4), r.Y, r.Right, r.Bottom);
                    }
                    var color = !tabs.Enabled ? theme.MenuTextDisabled : active ? theme.Fore : theme.TextDim;
                    TextRenderer.DrawText(g, page.Text, tabs.Font, text, color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                    if (active && tabs.Focused && ((int)ThemeNative.SendMessage(tabs.Handle, 0x129, IntPtr.Zero, IntPtr.Zero) & 0x1) == 0) //keyboard cues shown
                    {
                        var focus = r;
                        focus.Inflate(-tabs.LogicalToDeviceUnits(2), -tabs.LogicalToDeviceUnits(3));
                        ThemeShapes.Stroke(g, theme.CheckBorder, focus, radius);
                    }
                }
            }
        }

        //a thin channel and a round thumb, without tick marks, by custom draw
        private sealed class TrackHook : ControlHook
        {
            private Rectangle Channel;
            private bool Hot;

            public TrackHook(TrackBar target) : base(target)
            {
                //the thumb is wider than the part the control repaints when it moves
                target.ValueChanged += (s, e) => target.Invalidate();
                target.MouseMove += (s, e) => SetHot(Thumb().Contains(e.Location));
                target.MouseLeave += (s, e) => SetHot(false);
            }

            private void SetHot(bool hot)
            {
                if (hot == Hot) { return; }
                Hot = hot;
                Target.Invalidate();
            }

            private Rectangle Thumb()
            {
                var rect = Marshal.AllocHGlobal(16);
                try
                {
                    ThemeNative.SendMessage(Target.Handle, 0x419, IntPtr.Zero, rect); //TBM_GETTHUMBRECT
                    return Rectangle.FromLTRB(Marshal.ReadInt32(rect), Marshal.ReadInt32(rect, 4), Marshal.ReadInt32(rect, 8), Marshal.ReadInt32(rect, 12));
                }
                finally
                {
                    Marshal.FreeHGlobal(rect);
                }
            }

            protected override void Process(ref Message m, Theme theme)
            {
                if (m.Msg == WM_REFLECT + WM_NOTIFY)
                {
                    var draw = Marshal.PtrToStructure<NMCUSTOMDRAW>(m.LParam);
                    if (draw.hdr.code == -12) //NM_CUSTOMDRAW
                    {
                        if (draw.dwDrawStage == 0x1)
                        {
                            m.Result = (IntPtr)(0x20 | 0x10); //notify items and the end
                            return;
                        }
                        if (draw.dwDrawStage == 0x10001) //tick marks, thumb, channel: all drawn at the end
                        {
                            if (draw.dwItemSpec.ToInt64() == 3) { Channel = Rectangle.FromLTRB(draw.left, draw.top, draw.right, draw.bottom); }
                            m.Result = (IntPtr)0x4; //CDRF_SKIPDEFAULT
                            return;
                        }
                        if (draw.dwDrawStage == 0x2)
                        {
                            using var g = Graphics.FromHdc(draw.hdc);
                            Draw(g, theme);
                            m.Result = IntPtr.Zero;
                            return;
                        }
                    }
                }
                Pass(ref m);
            }

            private void Draw(Graphics g, Theme theme)
            {
                var track = (TrackBar)Target;
                var vertical = track.Orientation == Orientation.Vertical;
                var thumb = Thumb();
                var channel = Channel;
                //a vertical channel may be reported lying down
                if (vertical && (channel.Width > channel.Height)) { channel = new Rectangle(channel.Y, channel.X, channel.Height, channel.Width); }
                var thickness = track.LogicalToDeviceUnits(4);
                var x = thumb.X + (thumb.Width / 2);
                var y = thumb.Y + (thumb.Height / 2);
                var bar = vertical
                    ? new Rectangle(x - (thickness / 2), channel.Y, thickness, channel.Height)
                    : new Rectangle(channel.X, y - (thickness / 2), channel.Width, thickness);
                //from the minimum to the thumb: left of it, or below it
                var done = vertical ? Rectangle.FromLTRB(bar.X, y, bar.Right, bar.Bottom) : Rectangle.FromLTRB(bar.X, bar.Y, x, bar.Bottom);
                var accent = !track.Enabled ? theme.CheckDisabled : Hot ? theme.AccentHover : theme.Accent;
                ThemeShapes.Fill(g, track.Enabled ? theme.ButtonEdge : theme.FieldBorder, bar, thickness / 2.0f);
                ThemeShapes.Fill(g, accent, done, thickness / 2.0f);

                var size = track.LogicalToDeviceUnits(16);
                var disc = new RectangleF(x - (size / 2.0f), y - (size / 2.0f), size, size);
                ThemeShapes.Fill(g, theme.HeaderBack, disc, size / 2.0f);
                ThemeShapes.Stroke(g, theme.FieldHoverBorder, disc, size / 2.0f);
                var inset = track.LogicalToDeviceUnits(Hot ? 3 : 4);
                disc.Inflate(-inset, -inset);
                ThemeShapes.Fill(g, accent, disc, disc.Width / 2);
            }
        }
    }
}
