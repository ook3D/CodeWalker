using System;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CodeWalker.WinForms.Themes
{
    //flat dark combo boxes: the native one has a light border and button. Attach after Theme.Apply.
    public sealed class ThemeComboPainter : NativeWindow
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct PAINTSTRUCT
        {
            public IntPtr hdc;
            public int fErase, left, top, right, bottom, fRestore, fIncUpdate;
            public long reserved0, reserved1, reserved2, reserved3;
        }
        [DllImport("user32.dll")] private static extern IntPtr BeginPaint(IntPtr hwnd, out PAINTSTRUCT ps);
        [DllImport("user32.dll")] private static extern bool EndPaint(IntPtr hwnd, ref PAINTSTRUCT ps);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);

        [StructLayout(LayoutKind.Sequential)]
        private struct COMBOBOXINFO
        {
            public int cbSize;
            public int itemLeft, itemTop, itemRight, itemBottom;
            public int buttonLeft, buttonTop, buttonRight, buttonBottom;
            public int stateButton;
            public IntPtr hwndCombo, hwndItem, hwndList;
        }
        [DllImport("user32.dll")] private static extern bool GetComboBoxInfo(IntPtr combo, ref COMBOBOXINFO info);

        private static readonly ConditionalWeakTable<ComboBox, ThemeComboPainter> All = new ConditionalWeakTable<ComboBox, ThemeComboPainter>();
        private const TextFormatFlags RowText = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        private readonly ComboBox Box;
        private Theme Theme;

        //themes without flat toolbars keep the native combo box, and get it back.
        //keepHeight: leave the box as high as it is, for forms whose layout must not move
        public static void Attach(ComboBox box, Theme theme, bool keepHeight = false)
        {
            if (All.TryGetValue(box, out var painter))
            {
                painter.SetTheme(theme);
                return;
            }
            if (!theme.FlatToolStrip || (box.DrawMode != DrawMode.Normal)) return;
            painter = new ThemeComboPainter(box, theme, keepHeight);
            All.Add(box, painter);
            painter.SetTheme(theme);
        }

        private readonly bool KeepHeight;
        private readonly int NativeHeight;
        private Color NativeBack;
        private Color NativeFore;
        private int Current = -1; //the value when the list was opened

        private void SetTheme(Theme theme)
        {
            var flat = theme.FlatToolStrip;
            if (flat)
            {
                Theme = theme;
                if (Box.DrawMode == DrawMode.Normal)
                {
                    NativeBack = Box.BackColor;
                    NativeFore = Box.ForeColor;
                    //in this order: on an owner drawn box ItemHeight creates the handle, on a normal one it is kept for it
                    Box.ItemHeight = ItemHeight;
                    Box.DrawMode = DrawMode.OwnerDrawFixed;
                }
                Box.BackColor = theme.Field;
                Box.ForeColor = theme.Fore;
            }
            else
            {
                if (Box.DrawMode == DrawMode.Normal) return;
                Theme = theme;
                Box.DrawMode = DrawMode.Normal;
                Box.BackColor = NativeBack;
                Box.ForeColor = NativeFore;
            }
            Box.Invalidate();
        }

        private int ItemHeight => KeepHeight ? NativeHeight - 6 : Box.LogicalToDeviceUnits(18); //6: the borders of the closed box

        private ThemeComboPainter(ComboBox box, Theme theme, bool keepHeight)
        {
            Box = box;
            Theme = theme;
            KeepHeight = keepHeight;
            NativeHeight = box.PreferredHeight;
            box.DrawItem += DrawItem;
            box.HandleCreated += (s, e) => OnHandle();
            box.HandleDestroyed += (s, e) => ReleaseHandle();
            box.GotFocus += (s, e) => box.Invalidate();
            box.LostFocus += (s, e) => box.Invalidate();
            box.DropDownClosed += (s, e) => box.Invalidate();
            box.DropDown += (s, e) =>
            {
                Current = box.SelectedIndex;
                if (Theme.FlatToolStrip)
                {
                    SetRowHeight(); //WinForms puts the rows back to the box's height at times
                    StyleList(); //and theming the box resets its list
                }
            };
            box.MouseEnter += (s, e) => box.Invalidate();
            box.MouseLeave += (s, e) => box.Invalidate();
            box.DpiChangedAfterParent += (s, e) => { if (!keepHeight && box.IsHandleCreated) box.ItemHeight = box.LogicalToDeviceUnits(18); };
            if (box.IsHandleCreated) OnHandle();
        }

        private void OnHandle()
        {
            AssignHandle(Box.Handle);
            //the text of an editable box in line with that of a list: EM_SETMARGINS, left
            var edit = FindWindowEx(Box.Handle, IntPtr.Zero, "Edit", null);
            if (edit != IntPtr.Zero)
            {
                ThemeNative.SendMessage(edit, 0x00D3, (IntPtr)1, (IntPtr)Box.LogicalToDeviceUnits(7));
            }
            if (!Theme.FlatToolStrip) { return; }
            SetRowHeight();
            StyleList();
        }

        //the open list: round corners, and the scroll bar of the other dark lists (the combo box theme has a white track)
        private void StyleList()
        {
            var info = new COMBOBOXINFO { cbSize = Marshal.SizeOf<COMBOBOXINFO>() };
            if (!GetComboBoxInfo(Box.Handle, ref info)) { return; }
            ThemeNative.RoundPopup(info.hwndList, Theme.MenuBorder);
            ThemeNative.SetWindowTheme(info.hwndList, "DarkMode_Explorer", null);
        }

        //the rows of the open list only, the closed box keeps its height (CB_SETITEMHEIGHT, index 0)
        private void SetRowHeight()
        {
            ThemeNative.SendMessage(Box.Handle, 0x153, IntPtr.Zero, (IntPtr)Box.LogicalToDeviceUnits(24));
            //the list shows at least CB_SETMINVISIBLE rows, 30 by default: fewer of the taller ones, for about the same height
            if (Box.IntegralHeight) { ThemeNative.SendMessage(Box.Handle, 0x1701, (IntPtr)Math.Max(Box.MaxDropDownItems, 20), IntPtr.Zero); }
        }

        //the usual side padding, or less where the box is too narrow to hold its text with that
        private int Padding(int room, string? text, int sides)
        {
            var spare = room - TextRenderer.MeasureText(text, Box.Font, new Size(int.MaxValue, int.MaxValue), RowText & ~TextFormatFlags.EndEllipsis).Width;
            return Math.Clamp(spare / sides, Box.LogicalToDeviceUnits(2), Box.LogicalToDeviceUnits(10));
        }

        private void DrawItem(object? sender, DrawItemEventArgs e)
        {
            if ((e.State & DrawItemState.ComboBoxEdit) != 0)
            {
                //the native box redraws its own field when the selection changes: paint the themed one over it
                if (Theme.FlatToolStrip) Box.Invalidate();
                return;
            }
            if (e.Index < 0) return;
            var g = e.Graphics;
            var selected = (e.State & DrawItemState.Selected) != 0;
            using (var b = new SolidBrush(Theme.Field))
            {
                g.FillRectangle(b, e.Bounds);
            }
            var row = Rectangle.Inflate(e.Bounds, -Box.LogicalToDeviceUnits(4), -Box.LogicalToDeviceUnits(1));
            if (selected) { ThemeShapes.Fill(g, Theme.PopupHovered, row, Box.LogicalToDeviceUnits(ThemeShapes.ControlRadius)); }
            if (e.Index == Current)
            {
                var width = Box.LogicalToDeviceUnits(3);
                var height = row.Height / 2;
                ThemeShapes.Fill(g, Theme.Accent, new Rectangle(row.X, row.Y + ((row.Height - height) / 2), width, height), width / 2.0f);
            }
            var text = Box.GetItemText(Box.Items[e.Index]);
            var pad = Math.Max(Padding(row.Width, text, 1), Box.LogicalToDeviceUnits(6)); //clear of the bar
            TextRenderer.DrawText(g, text, Box.Font, new Rectangle(row.X + pad, row.Y, row.Width - pad, row.Height), Theme.Fore, RowText);
        }

        protected override void WndProc(ref Message m)
        {
            if (!Theme.FlatToolStrip)
            {
                base.WndProc(ref m);
                return;
            }
            if ((m.Msg == 0x0014) || ((m.Msg == 0x000F) && (m.WParam == IntPtr.Zero))) //WM_ERASEBKGND, WM_PAINT
            {
                if (m.Msg == 0x000F)
                {
                    var hdc = BeginPaint(Handle, out var ps);
                    using (var g = Graphics.FromHdc(hdc))
                    {
                        Paint(g);
                    }
                    EndPaint(Handle, ref ps);
                }
                m.Result = (IntPtr)1;
                return;
            }
            base.WndProc(ref m);
            if ((m.Msg == 0x0317) && (m.WParam != IntPtr.Zero)) //WM_PRINT
            {
                using var g = Graphics.FromHdc(m.WParam);
                Paint(g);
            }
        }

        private void Paint(Graphics g)
        {
            var hot = Box.Enabled && Box.ClientRectangle.Contains(Box.PointToClient(Control.MousePosition));
            var list = Box.DropDownStyle == ComboBoxStyle.DropDownList;
            var r = Box.ClientRectangle;
            var radius = Box.LogicalToDeviceUnits(ThemeShapes.ControlRadius);
            //the edit of an editable box keeps the field colour, so only a list's fill follows the pointer
            var back = !Box.Enabled ? Theme.DisabledBack : (hot && list) ? Theme.FieldHover : Theme.Field;
            var edge = (Box.ContainsFocus || Box.DroppedDown) ? Theme.Accent : hot ? Theme.FieldHoverBorder : Theme.FieldBorder;
            g.Clear(ThemeStyle.Behind(Box, Theme));
            ThemeShapes.Fill(g, back, r, radius);
            ThemeShapes.Stroke(g, edge, r, radius);
            var size = Box.LogicalToDeviceUnits(10);
            //left of the text, between it and the arrow, and right of the arrow
            var pad = (Box.DropDownStyle == ComboBoxStyle.DropDownList) ? Padding(Box.Width - size, Box.Text, 3) : Box.LogicalToDeviceUnits(10);
            if (Box.DropDownStyle == ComboBoxStyle.DropDownList) //an editable box draws its own text
            {
                TextRenderer.DrawText(g, Box.Text, Box.Font, new Rectangle(pad, 0, Box.Width - (pad * 3) - size, Box.Height), Box.Enabled ? Theme.Fore : Theme.MenuTextDisabled, RowText);
            }
            g.DrawImage(FileGlyphs.Glyph(FileGlyphs.ChevronDown, size, Box.Enabled ? Theme.TextDim : Theme.MenuTextDisabled), Box.Width - pad - size, (Box.Height - size) / 2, size, size);
        }
    }
}
