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
                    state.Hook = new FrameHook(list, () => list.BorderStyle);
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

        private static void Frame(Graphics g, Color color, Rectangle r)
        {
            using var pen = new Pen(color);
            g.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
        }

        private static bool IsHot(Control c) => c.Enabled && c.IsHandleCreated && c.ClientRectangle.Contains(c.PointToClient(Control.MousePosition));

        private static GraphicsPath Round(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            var d = Math.Max(radius * 2, 2);
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d - 1, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d - 1, r.Bottom - d - 1, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d - 1, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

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
            g.Clear(b.Parent?.BackColor ?? theme.RowBack);
            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Round(b.ClientRectangle, b.LogicalToDeviceUnits(3)))
            {
                var color = !b.Enabled ? theme.DisabledBack : down ? theme.ButtonBackPressed : on ? theme.Selection : hot ? theme.ButtonBackHovered : theme.ButtonBack;
                using (var fill = new SolidBrush(color))
                {
                    g.FillPath(fill, path);
                }
                if (b.Focused || !b.Enabled)
                {
                    using var pen = new Pen(b.Enabled ? theme.Accent : theme.FieldBorder);
                    g.DrawPath(pen, path);
                }
            }
            g.SmoothingMode = smoothing;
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

        //the box of a check box, also used by trees and checked lists. on: null for indeterminate
        public static void DrawCheckBox(Graphics g, Rectangle r, bool? on, bool enabled, bool hot, Theme theme)
        {
            var fill = (on == true) && enabled;
            Fill(g, fill ? theme.Accent : enabled ? theme.Field : theme.RowBack, r);
            Frame(g, (hot && enabled) ? theme.Fore : fill ? theme.Accent : enabled ? theme.TextDim : theme.MenuTextDisabled, r);
            if (on == true)
            {
                var smoothing = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using var pen = new Pen(enabled ? theme.AccentText : theme.TextDim, Math.Max(1.6f, r.Width / 8.0f));
                g.DrawLines(pen, new[] { new PointF(r.X + (r.Width * 0.22f), r.Y + (r.Height * 0.5f)), new PointF(r.X + (r.Width * 0.42f), r.Y + (r.Height * 0.69f)), new PointF(r.X + (r.Width * 0.76f), r.Y + (r.Height * 0.29f)) });
                g.SmoothingMode = smoothing;
            }
            else if (on == null)
            {
                Fill(g, theme.TextDim, new Rectangle(r.X + (r.Width / 4), r.Y + (r.Height / 2) - 1, r.Width / 2, 2));
            }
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
            Fill(g, c.BackColor, box);
            var hot = c.Focused || IsHot(c);
            if (check != null)
            {
                DrawCheckBox(g, box, (check.CheckState == CheckState.Indeterminate) ? null : check.Checked, c.Enabled, hot, theme);
            }
            else
            {
                var on = radio!.Checked;
                var smoothing = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var r = new Rectangle(box.X, box.Y, box.Width - 1, box.Height - 1);
                using (var back = new SolidBrush(theme.Field))
                using (var pen = new Pen(!c.Enabled ? theme.MenuTextDisabled : hot ? theme.Fore : on ? theme.Accent : theme.TextDim))
                {
                    g.FillEllipse(back, r);
                    g.DrawEllipse(pen, r);
                }
                if (on)
                {
                    using var dot = new SolidBrush(c.Enabled ? theme.Accent : theme.TextDim);
                    var inset = r.Width * 0.27f;
                    g.FillEllipse(dot, r.X + inset, r.Y + inset, r.Width - (inset * 2), r.Height - (inset * 2));
                }
                g.SmoothingMode = smoothing;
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
            Frame(g, theme.ButtonBorder, Rectangle.FromLTRB(0, middle, c.Width, c.Height));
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
