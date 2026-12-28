using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Forms.VisualStyles;
using ContentAlignment = System.Drawing.ContentAlignment;

namespace CodeWalker.WinForms.Themes
{
    //what colours alone cannot reach. The handlers do nothing unless the control's theme is dark
    public static partial class ThemeStyle
    {
        private const TextFormatFlags LineText = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;

        private static void Hook(Control c, State state)
        {
            switch (c)
            {
                case Button:
                case CheckBox { Appearance: Appearance.Button }:
                case RadioButton { Appearance: Appearance.Button }:
                    c.Paint += Button_Paint;
                    break;
                case CheckBox:
                case RadioButton:
                    c.Paint += Check_Paint;
                    break;
                case GroupBox:
                    c.Paint += Group_Paint;
                    break;
                case LinkLabel:
                    break;
                case Label:
                    c.Paint += Label_Paint;
                    break;
                case TextBoxBase text:
                    state.Hook = new FrameHook(text, () => text.BorderStyle);
                    text.ReadOnlyChanged += Text_ReadOnlyChanged;
                    break;
                case UpDownBase number:
                    state.Hook = new UpDownHook(number);
                    break;
                case CheckedListBox list:
                    state.Hook = new CheckListHook(list);
                    break;
                case ListBox list:
                    state.Hook = new ListHook(list);
                    break;
                case ThemeListView:
                case ThemeTreeView:
                    break;
                case ListView list:
                    state.Hook = new ListViewHook(list);
                    break;
                case TreeView tree:
                    state.Hook = new TreeHook(tree);
                    break;
                case TabControl tabs:
                    state.Hook = new TabHook(tabs);
                    break;
                case TrackBar track:
                    state.Hook = new TrackHook(track);
                    break;
            }
        }

        private static void Text_ReadOnlyChanged(object? sender, EventArgs e)
        {
            var text = (TextBoxBase)sender!;
            if (DarkThemeOf(text) is { } theme) Paint(text, States.GetValue(text, (k) => new State()), theme, false);
        }

        private static void Fill(Graphics g, Color color, Rectangle r)
        {
            using var brush = new SolidBrush(color);
            g.FillRectangle(brush, r);
        }

        private static bool IsHot(Control c) => c.Enabled && c.IsHandleCreated && c.ClientRectangle.Contains(c.PointToClient(Control.MousePosition));

        //what shows around the rounded corners of a control
        internal static Color Behind(Control c, Theme theme)
        {
            for (var p = c.Parent; p != null; p = p.Parent)
            {
                if (p.BackColor.A == 255) { return p.BackColor; }
            }
            return theme.RowBack;
        }

        //focus that came with keyboard cues (WM_QUERYUISTATE, UISF_HIDEFOCUS)
        private static bool KeyboardFocus(Control c) => c.Focused && (((int)ThemeNative.SendMessage(c.Handle, 0x129, IntPtr.Zero, IntPtr.Zero) & 0x1) == 0);

        private static void Button_Paint(object? sender, PaintEventArgs e)
        {
            var b = (ButtonBase)sender!;
            var theme = DarkThemeOf(b);
            if ((theme == null) || (b.FlatStyle != FlatStyle.Flat) || (b.BackgroundImage != null) || (b.FlatAppearance.BorderSize != 0)) return;
            var state = States.GetValue(b, (k) => new State());
            if (!state.Changes.ContainsKey("Flat")) return; //left alone, for its own colour
            var g = e.Graphics;
            var on = (b is CheckBox { Checked: true }) || (b is RadioButton { Checked: true });
            var hot = IsHot(b);
            var down = hot && b.Capture && ((Control.MouseButtons & MouseButtons.Left) != 0);
            g.Clear(Behind(b, theme));
            var radius = b.LogicalToDeviceUnits(ThemeShapes.ControlRadius);
            var color = !b.Enabled ? theme.DisabledBack : down ? theme.ButtonBackPressed : on ? theme.Selection : hot ? theme.ButtonBackHovered : theme.ButtonBack;
            var edge = !b.Enabled ? theme.FieldBorder : b.Focused ? theme.Accent : on ? theme.PopupCheckHover : (hot && !down) ? theme.FieldHoverBorder : theme.ButtonEdge;
            ThemeShapes.Fill(g, color, b.ClientRectangle, radius);
            ThemeShapes.Stroke(g, edge, b.ClientRectangle, radius);
            var text = b.ClientRectangle;
            if (b.Image != null)
            {
                var x = string.IsNullOrEmpty(b.Text) ? (b.Width - b.Image.Width) / 2 : b.LogicalToDeviceUnits(6);
                g.DrawImage(b.Image, x, (b.Height - b.Image.Height) / 2, b.Image.Width, b.Image.Height);
                text = Rectangle.FromLTRB(x + b.Image.Width, 0, b.Width, b.Height);
            }
            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
            if (!b.Text.Contains('\n') && (b.Height < b.Font.Height * 2)) flags |= TextFormatFlags.SingleLine;
            else flags |= TextFormatFlags.WordBreak;
            TextRenderer.DrawText(g, b.Text, b.Font, text, b.Enabled ? b.ForeColor : theme.MenuTextDisabled, flags);
        }

        //the box of a check box, also used by trees, checked lists and menus. on: null for indeterminate.
        //draws only the box: whatever shows around its corners is the caller's background
        public static void DrawCheckBox(Graphics g, Rectangle r, bool? on, bool enabled, bool hot, Theme theme, bool focus = false)
        {
            if ((r.Width <= 0) || (r.Height <= 0)) { return; }
            hot &= enabled;
            var box = (RectangleF)r;
            var radius = r.Width * ThemeShapes.CheckRadius / 13.0f;
            if (on == false)
            {
                if (enabled) { ThemeShapes.Fill(g, hot ? theme.FieldHover : theme.Field, box, radius); }
                var edge = !enabled ? theme.HeaderLine : focus ? theme.Accent : hot ? theme.CheckBorderHover : theme.CheckBorder;
                ThemeShapes.Stroke(g, edge, box, radius, (focus && enabled) ? 2 : 1);
                return;
            }
            if (focus && enabled)
            {
                //a ring and a gap around a smaller fill
                ThemeShapes.Stroke(g, theme.Accent, box, radius);
                var inset = Math.Max(MathF.Round(r.Width / 8.0f), 2);
                box.Inflate(-inset, -inset);
                radius = Math.Max(radius - inset, 1);
            }
            ThemeShapes.Fill(g, !enabled ? theme.CheckDisabled : hot ? theme.AccentHover : theme.Accent, box, radius);
            var smoothing = g.SmoothingMode;
            var offset = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            using (var pen = new Pen(enabled ? theme.AccentText : theme.TextDim, Math.Max(1.5f, r.Width / 9.0f)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                PointF At(float x, float y) => new PointF(box.X + (box.Width * x), box.Y + (box.Height * y));
                if (on == true)
                {
                    g.DrawLines(pen, new[] { At(0.24f, 0.51f), At(0.42f, 0.68f), At(0.76f, 0.33f) });
                }
                else
                {
                    g.DrawLine(pen, At(0.28f, 0.5f), At(0.72f, 0.5f));
                }
            }
            g.SmoothingMode = smoothing;
            g.PixelOffsetMode = offset;
        }

        private static void DrawRadio(Graphics g, Rectangle r, bool on, bool enabled, bool hot, Theme theme, bool focus)
        {
            if ((r.Width <= 0) || (r.Height <= 0)) { return; }
            hot &= enabled;
            focus &= enabled;
            var box = (RectangleF)r;
            var round = r.Width / 2.0f; //a radius of half the side makes the rounded square a circle
            if (!on)
            {
                if (enabled) { ThemeShapes.Fill(g, hot ? theme.FieldHover : theme.Field, box, round); }
                var edge = !enabled ? theme.HeaderLine : focus ? theme.Accent : hot ? theme.CheckBorderHover : theme.CheckBorder;
                ThemeShapes.Stroke(g, edge, box, round, focus ? 2 : 1);
                return;
            }
            if (focus)
            {
                ThemeShapes.Stroke(g, theme.Accent, box, round);
                var gap = Math.Max(MathF.Round(r.Width / 8.0f), 2);
                box.Inflate(-gap, -gap);
            }
            ThemeShapes.Fill(g, !enabled ? theme.CheckDisabled : hot ? theme.AccentHover : theme.Accent, box, box.Width / 2);
            var dot = box;
            var inset = box.Width * (hot ? 0.27f : 0.31f);
            dot.Inflate(-inset, -inset);
            ThemeShapes.Fill(g, enabled ? theme.AccentText : theme.TextDim, dot, dot.Width / 2);
        }

        private static void Check_Paint(object? sender, PaintEventArgs e)
        {
            var c = (ButtonBase)sender!;
            var theme = DarkThemeOf(c);
            if ((theme == null) || (c.FlatStyle == FlatStyle.System)) return;
            var check = c as CheckBox;
            var radio = c as RadioButton;
            var g = e.Graphics;
            var size = (check != null) ? CheckBoxRenderer.GetGlyphSize(g, CheckBoxState.UncheckedNormal) : RadioButtonRenderer.GetGlyphSize(g, RadioButtonState.UncheckedNormal);
            var align = check?.CheckAlign ?? radio!.CheckAlign;
            var right = (align & (ContentAlignment.MiddleRight | ContentAlignment.TopRight | ContentAlignment.BottomRight)) != 0;
            var top = (align & (ContentAlignment.TopLeft | ContentAlignment.TopRight)) != 0;
            var box = new Rectangle(right ? c.Width - size.Width - c.Padding.Right : c.Padding.Left, top ? c.Padding.Top + 2 : (c.Height - size.Height) / 2, size.Width, size.Height);
            Fill(g, (c.BackColor.A == 255) ? c.BackColor : Behind(c, theme), box);
            var hot = IsHot(c);
            if (check != null)
            {
                DrawCheckBox(g, box, (check.CheckState == CheckState.Indeterminate) ? null : check.Checked, c.Enabled, hot, theme, KeyboardFocus(c));
            }
            else
            {
                DrawRadio(g, box, radio!.Checked, c.Enabled, hot, theme, KeyboardFocus(c));
            }
            if (!c.Enabled && !right && !string.IsNullOrEmpty(c.Text))
            {
                //WinForms draws this from the back colour: dark on dark
                var text = Rectangle.FromLTRB(box.Right + 1, 0, c.Width, c.Height);
                Fill(g, c.BackColor, text);
                TextRenderer.DrawText(g, c.Text, c.Font, text, theme.MenuTextDisabled, TextFormatFlags.Left | LineText);
            }
        }

        private static void Group_Paint(object? sender, PaintEventArgs e)
        {
            var c = (GroupBox)sender!;
            var theme = DarkThemeOf(c);
            if (theme == null) return;
            var g = e.Graphics;
            g.Clear(c.BackColor);
            var pad = c.LogicalToDeviceUnits(7);
            var textSize = TextRenderer.MeasureText(g, c.Text, c.Font);
            var middle = c.Font.Height / 2;
            ThemeShapes.Stroke(g, theme.ButtonBorder, Rectangle.FromLTRB(0, middle, c.Width, c.Height), c.LogicalToDeviceUnits(ThemeShapes.ControlRadius));
            if (string.IsNullOrEmpty(c.Text)) return;
            Fill(g, c.BackColor, new Rectangle(pad, 0, textSize.Width, c.Font.Height));
            TextRenderer.DrawText(g, c.Text, c.Font, new Point(pad, 0), c.Enabled ? c.ForeColor : theme.MenuTextDisabled);
        }

        private static void Label_Paint(object? sender, PaintEventArgs e)
        {
            var c = (Label)sender!;
            var theme = DarkThemeOf(c);
            if ((theme == null) || c.Enabled || string.IsNullOrEmpty(c.Text)) return;
            var align = c.TextAlign;
            var flags = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;
            if ((align & (ContentAlignment.MiddleRight | ContentAlignment.TopRight | ContentAlignment.BottomRight)) != 0) flags |= TextFormatFlags.Right;
            else if ((align & (ContentAlignment.MiddleCenter | ContentAlignment.TopCenter | ContentAlignment.BottomCenter)) != 0) flags |= TextFormatFlags.HorizontalCenter;
            if ((align & (ContentAlignment.MiddleLeft | ContentAlignment.MiddleCenter | ContentAlignment.MiddleRight)) != 0) flags |= TextFormatFlags.VerticalCenter;
            else if ((align & (ContentAlignment.BottomLeft | ContentAlignment.BottomCenter | ContentAlignment.BottomRight)) != 0) flags |= TextFormatFlags.Bottom;
            e.Graphics.Clear(c.BackColor);
            TextRenderer.DrawText(e.Graphics, c.Text, c.Font, c.ClientRectangle, theme.MenuTextDisabled, flags);
        }
    }
}
