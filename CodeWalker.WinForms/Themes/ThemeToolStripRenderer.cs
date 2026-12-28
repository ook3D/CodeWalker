using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace CodeWalker.WinForms.Themes
{
    //the standard look for toolbars of themes without a renderer of their own, less the dot a zero width arrow part leaves
    public class NoZeroArrowToolStripRenderer : ToolStripProfessionalRenderer
    {
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            if ((e.Item is ToolStripSplitButton split) && (split.DropDownButtonWidth == 0)) return;
            base.OnRenderArrow(e);
        }
    }

    public class ThemeToolStripRenderer : ToolStripProfessionalRenderer
    {
        private static Rectangle[] baseSizeGripRectangles = new Rectangle[10]
        {
            new Rectangle(6, 0, 1, 1),
            new Rectangle(6, 2, 1, 1),
            new Rectangle(6, 4, 1, 1),
            new Rectangle(6, 6, 1, 1),
            new Rectangle(4, 2, 1, 1),
            new Rectangle(4, 4, 1, 1),
            new Rectangle(4, 6, 1, 1),
            new Rectangle(2, 4, 1, 1),
            new Rectangle(2, 6, 1, 1),
            new Rectangle(0, 6, 1, 1)
        };

        private const int GRIP_PADDING = 4;
        private SolidBrush _statusGripBrush;
        private SolidBrush _statusGripAccentBrush;
        private SolidBrush _toolBarBrush;
        private SolidBrush _toolBarGripBrush;
        private Pen _toolBarBorderPen;

        private ThemeColorTable _table;
        private Theme _theme;

        public bool UseGlassOnMenuStrip
        {
            get;
            set;
        }

        public event Action<Graphics, ToolStrip>? ToolbarBackground; //flat themes only: painted under the toolbar items

        public ThemeToolStripRenderer(Theme theme)
            : base(new ThemeColorTable(theme))
        {
            _table = (ThemeColorTable)base.ColorTable;
            _theme = theme;
            base.RoundedEdges = false;
            _statusGripBrush = new SolidBrush(theme.StatusGrip);
            _statusGripAccentBrush = new SolidBrush(theme.StatusGripAccent);
            _toolBarBrush = new SolidBrush(theme.ToolbarBack);
            _toolBarGripBrush = new SolidBrush(theme.ToolbarGrip);
            _toolBarBorderPen = new Pen(theme.ToolbarBorder);
            UseGlassOnMenuStrip = false;// true;
        }

        private static void FillFlat(Graphics g, ToolStrip? strip, Rectangle rect, Color color)
        {
            ThemeShapes.Fill(g, color, rect, Scale(strip, ThemeShapes.ControlRadius));
        }

        private static int Scale(ToolStrip? strip, int value) => value * (strip?.DeviceDpi ?? 96) / 96;

        //menus and drop downs whose window DWM rounds, with its own border
        private static readonly ConditionalWeakTable<ToolStripDropDown, StrongBox<bool>> Popups = new ConditionalWeakTable<ToolStripDropDown, StrongBox<bool>>();

        private static void Popup_Changed(object? sender, EventArgs e)
        {
            var menu = (ToolStripDropDown)sender!;
            if (!menu.IsHandleCreated || !Popups.TryGetValue(menu, out var rounded)) { return; }
            var theme = (menu.Renderer as ThemeToolStripRenderer)?._theme;
            var flat = theme?.FlatToolStrip ?? false;
            rounded.Value = ThemeNative.RoundPopup(menu.Handle, flat ? theme!.MenuBorder : null) && flat;
        }

        private static bool IsRounded(ToolStrip strip) => (strip is ToolStripDropDown menu) && Popups.TryGetValue(menu, out var rounded) && rounded.Value;

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            if (!_theme.FlatToolStrip)
            {
                base.OnRenderItemCheck(e);
                return;
            }
            var r = e.ImageRectangle;
            if (e.Item.Image != null)
            {
                r.Inflate(Scale(e.ToolStrip, 2), Scale(e.ToolStrip, 2));
                FillFlat(e.Graphics, e.ToolStrip, r, _theme.PopupCheckBack); //behind the item's own picture
                return;
            }
            var size = Math.Min(Scale(e.ToolStrip, 14), Math.Min(r.Width, r.Height));
            var box = new Rectangle(r.X + ((r.Width - size) / 2), r.Y + ((r.Height - size) / 2), size, size);
            var state = (e.Item as ToolStripMenuItem)?.CheckState ?? CheckState.Checked;
            ThemeStyle.DrawCheckBox(e.Graphics, box, (state == CheckState.Indeterminate) ? null : true, e.Item.Enabled, false, _theme);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            if (!_theme.FlatToolStrip || !(e.ToolStrip is ToolStripDropDown))
            {
                base.OnRenderSeparator(e);
                return;
            }
            var inset = Scale(e.ToolStrip, 8);
            using var brush = new SolidBrush(_theme.MenuBorder);
            e.Graphics.FillRectangle(brush, inset - e.Item.Bounds.X, e.Item.Height / 2, e.ToolStrip.Width - (inset * 2), 1);
        }

        protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
        {
            if (!_theme.FlatToolStrip || e.Item.Enabled || (e.Image == null))
            {
                base.OnRenderItemImage(e);
                return;
            }
            using (var attr = new ImageAttributes())
            {
                attr.SetColorMatrix(new ColorMatrix { Matrix33 = 0.35f }); //faded rather than the washed out grey
                e.Graphics.DrawImage(e.Image, e.ImageRectangle, 0, 0, e.Image.Width, e.Image.Height, GraphicsUnit.Pixel, attr);
            }
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Enabled)
            {
                return;
            }
            if (_theme.FlatToolStrip)
            {
                if (e.Item.Selected || e.Item.Pressed)
                {
                    if (e.Item.Owner is MenuStrip)
                    {
                        FillFlat(e.Graphics, e.ToolStrip, new Rectangle(2, 0, e.Item.Width - 4, e.Item.Height), _theme.MenuHovered);
                    }
                    else if (e.ToolStrip != null)
                    {
                        var inset = Scale(e.ToolStrip, 4);
                        FillFlat(e.Graphics, e.ToolStrip, new Rectangle(inset - e.Item.Bounds.X, 0, e.ToolStrip.Width - (inset * 2), e.Item.Height), _theme.PopupHovered);
                    }
                }
                return;
            }

            bool flag = e.Item.Owner is MenuStrip;
            if (flag && e.Item.Pressed)
            {
                base.OnRenderMenuItemBackground(e);
            }
            else if (e.Item.Selected)
            {
                Rectangle contentRectangle = e.Item.ContentRectangle;
                Rectangle rect = flag ? new Rectangle(contentRectangle.X + 2, contentRectangle.Y - 2, contentRectangle.Width - 5, contentRectangle.Height + 3) : new Rectangle(contentRectangle.X, contentRectangle.Y - 1, contentRectangle.Width, contentRectangle.Height + 1);
                Color menuItemBorder = base.ColorTable.MenuItemBorder;
                Color brushBegin;
                Color brushEnd;
                if (flag)
                {
                    brushBegin = base.ColorTable.MenuItemSelectedGradientBegin;
                    brushEnd = base.ColorTable.MenuItemSelectedGradientEnd;
                }
                else
                {
                    brushBegin = base.ColorTable.MenuItemSelected;
                    brushEnd = Color.Empty;
                }

                DrawRectangle(e.Graphics, rect, brushBegin, brushEnd, menuItemBorder, UseGlassOnMenuStrip);
            }
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (_theme.FlatToolStrip && !(e.ToolStrip is ToolStripDropDown))
            {
                return;
            }
            if (_theme.FlatToolStrip && IsRounded(e.ToolStrip)) { return; } //DWM draws the border
            if (!(e.ToolStrip is StatusStrip))
            {
                if (e.ToolStrip is MenuStrip)
                {
                    base.OnRenderToolStripBorder(e);
                    return;
                }

                if (e.ToolStrip is ToolStripDropDown)
                {
                    base.OnRenderToolStripBorder(e);
                    return;
                }

                Rectangle clientRectangle = e.ToolStrip.ClientRectangle;
                e.Graphics.DrawRectangle(_toolBarBorderPen, new Rectangle(clientRectangle.Location, new Size(clientRectangle.Width - 1, clientRectangle.Height - 1)));
            }
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            if (e.ToolStrip is StatusStrip)
            {
                base.OnRenderToolStripBackground(e);
            }
            else if (e.ToolStrip is MenuStrip)
            {
                base.OnRenderToolStripBackground(e);
            }
            else if (e.ToolStrip is ToolStripDropDown)
            {
                base.OnRenderToolStripBackground(e);
            }
            else
            {
                e.Graphics.FillRectangle(_toolBarBrush, e.ToolStrip.ClientRectangle);
                if (_theme.FlatToolStrip) ToolbarBackground?.Invoke(e.Graphics, e.ToolStrip);
            }
        }

        protected override void OnRenderStatusStripSizingGrip(ToolStripRenderEventArgs e)
        {
            Graphics graphics = e.Graphics;
            StatusStrip? statusStrip = e.ToolStrip as StatusStrip;
            if (statusStrip == null)
            {
                return;
            }

            Rectangle sizeGripBounds = statusStrip.SizeGripBounds;
            if ((sizeGripBounds.Width == 0) || (sizeGripBounds.Height == 0)) //(LayoutUtils.IsZeroWidthOrHeight(sizeGripBounds))
            {
                return;
            }

            Rectangle[] array = new Rectangle[baseSizeGripRectangles.Length];
            Rectangle[] array2 = new Rectangle[baseSizeGripRectangles.Length];
            for (int i = 0; i < baseSizeGripRectangles.Length; i++)
            {
                Rectangle rectangle = baseSizeGripRectangles[i];
                if (statusStrip.RightToLeft == RightToLeft.Yes)
                {
                    rectangle.X = sizeGripBounds.Width - rectangle.X - rectangle.Width;
                }

                rectangle.Offset(sizeGripBounds.X, sizeGripBounds.Bottom - 12);
                array2[i] = rectangle;
                if (statusStrip.RightToLeft == RightToLeft.Yes)
                {
                    rectangle.Offset(1, -1);
                }
                else
                {
                    rectangle.Offset(-1, -1);
                }

                array[i] = rectangle;
            }

            graphics.FillRectangles(_statusGripAccentBrush, array);
            graphics.FillRectangles(_statusGripBrush, array2);
        }

        protected override void OnRenderGrip(ToolStripGripRenderEventArgs e)
        {
            if (_theme.FlatToolStrip)
            {
                return;
            }
            Graphics graphics = e.Graphics;
            Rectangle gripBounds = e.GripBounds;
            ToolStrip? toolStrip = e.ToolStrip;
            bool flag = e.ToolStrip.RightToLeft == RightToLeft.Yes;
            int num = (toolStrip.Orientation == Orientation.Horizontal) ? gripBounds.Height : gripBounds.Width;
            int num2 = (toolStrip.Orientation == Orientation.Horizontal) ? gripBounds.Width : gripBounds.Height;
            int num3 = (num - 8) / 4;
            if (num3 <= 0)
            {
                return;
            }

            num3++;
            int num4 = (toolStrip is MenuStrip) ? 2 : 0;
            Rectangle[] array = new Rectangle[num3];
            int num5 = 5 + num4;
            int num6 = num2 / 2;
            for (int i = 0; i < num3; i++)
            {
                array[i] = ((toolStrip.Orientation == Orientation.Horizontal) ? new Rectangle(num6, num5, 1, 1) : new Rectangle(num5, num6, 1, 1));
                num5 += 4;
            }

            int num7 = flag ? 2 : (-2);
            if (flag)
            {
                for (int j = 0; j < num3; j++)
                {
                    array[j].Offset(-num7, 0);
                }
            }

            Brush gripBrush = _toolBarGripBrush;
            for (int k = 0; k < num3 - 1; k++)
            {
                graphics.FillRectangle(gripBrush, array[k]);
            }

            for (int l = 0; l < num3; l++)
            {
                array[l].Offset(num7, -2);
            }

            graphics.FillRectangles(gripBrush, array);
            for (int m = 0; m < num3; m++)
            {
                array[m].Offset(-2 * num7, 0);
            }

            graphics.FillRectangles(gripBrush, array);
        }

        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
        {
            ToolStripButton? toolStripButton = e.Item as ToolStripButton;
            if (_theme.FlatToolStrip)
            {
                if ((toolStripButton != null) && (toolStripButton.Checked || (toolStripButton.Enabled && (toolStripButton.Selected || toolStripButton.Pressed))))
                {
                    var color = !toolStripButton.Checked ? _theme.ButtonBackHovered : toolStripButton.Selected ? _theme.PopupCheckHover : _theme.PopupCheckBack;
                    FillFlat(e.Graphics, e.ToolStrip, new Rectangle(Point.Empty, toolStripButton.Size), color);
                }
                return;
            }
            if (toolStripButton != null && toolStripButton.Enabled)
            {
                if (!toolStripButton.Selected && !toolStripButton.Checked)
                {
                    return;
                }

                Rectangle rect = new Rectangle(0, 0, toolStripButton.Width - 1, toolStripButton.Height - 1);
                Color penColor;
                Color brushBegin;
                Color brushMiddle;
                Color brushEnd;
                if (toolStripButton.Checked)
                {
                    if (toolStripButton.Selected)
                    {
                        penColor = _table.ButtonCheckedHoveredBorder;
                        brushBegin = _table.ButtonCheckedHoveredBackground;
                        brushMiddle = _table.ButtonCheckedHoveredBackground;
                        brushEnd = _table.ButtonCheckedHoveredBackground;
                    }
                    else
                    {
                        penColor = _table.ButtonCheckedBorder;
                        brushBegin = base.ColorTable.ButtonCheckedGradientBegin;
                        brushMiddle = base.ColorTable.ButtonCheckedGradientMiddle;
                        brushEnd = base.ColorTable.ButtonCheckedGradientEnd;
                    }
                }
                else if (toolStripButton.Pressed)
                {
                    penColor = base.ColorTable.ButtonPressedBorder;
                    brushBegin = base.ColorTable.ButtonPressedGradientBegin;
                    brushMiddle = base.ColorTable.ButtonPressedGradientMiddle;
                    brushEnd = base.ColorTable.ButtonPressedGradientEnd;
                }
                else
                {
                    penColor = base.ColorTable.ButtonSelectedBorder;
                    brushBegin = base.ColorTable.ButtonSelectedGradientBegin;
                    brushMiddle = base.ColorTable.ButtonSelectedGradientMiddle;
                    brushEnd = base.ColorTable.ButtonSelectedGradientEnd;
                }

                DrawRectangle(e.Graphics, rect, brushBegin, brushMiddle, brushEnd, penColor, glass: false);
            }
            else
            {
                base.OnRenderButtonBackground(e);
            }
        }

        protected override void OnRenderSplitButtonBackground(ToolStripItemRenderEventArgs e)
        {
            var sbf = e.Item as ToolStripSplitButtonFix;
            if (_theme.FlatToolStrip && (e.Item is ToolStripSplitButton split))
            {
                var check = sbf?.Checked ?? false;
                if (check || (split.Enabled && (split.Selected || split.ButtonPressed || split.DropDownButtonPressed)))
                {
                    var color = !check ? _theme.ButtonBackHovered : split.Selected ? _theme.PopupCheckHover : _theme.PopupCheckBack;
                    FillFlat(e.Graphics, e.ToolStrip, new Rectangle(Point.Empty, split.Size), color);
                }
                if (split.DropDownButtonWidth > 0)
                {
                    DrawArrow(new ToolStripArrowRenderEventArgs(e.Graphics, split, split.DropDownButtonBounds, split.Enabled ? _theme.MenuText : _theme.MenuTextDisabled, ArrowDirection.Down));
                }
                return;
            }
            if ((sbf != null) && sbf.Checked)
            {
                var rect = new Rectangle(0, 0, sbf.Width, sbf.Height);
                Color penColor;
                Color brushBegin;
                Color brushMiddle;
                Color brushEnd;
                if (sbf.Checked)
                {
                    if (sbf.Selected)
                    {
                        penColor = _table.ButtonCheckedHoveredBorder;
                        brushBegin = _table.ButtonCheckedHoveredBackground;
                        brushMiddle = _table.ButtonCheckedHoveredBackground;
                        brushEnd = _table.ButtonCheckedHoveredBackground;
                    }
                    else
                    {
                        penColor = _table.ButtonCheckedBorder;
                        brushBegin = base.ColorTable.ButtonCheckedGradientBegin;
                        brushMiddle = base.ColorTable.ButtonCheckedGradientMiddle;
                        brushEnd = base.ColorTable.ButtonCheckedGradientEnd;
                    }
                }
                else if (sbf.Pressed)
                {
                    penColor = base.ColorTable.ButtonPressedBorder;
                    brushBegin = base.ColorTable.ButtonPressedGradientBegin;
                    brushMiddle = base.ColorTable.ButtonPressedGradientMiddle;
                    brushEnd = base.ColorTable.ButtonPressedGradientEnd;
                }
                else
                {
                    penColor = base.ColorTable.ButtonSelectedBorder;
                    brushBegin = base.ColorTable.ButtonSelectedGradientBegin;
                    brushMiddle = base.ColorTable.ButtonSelectedGradientMiddle;
                    brushEnd = base.ColorTable.ButtonSelectedGradientEnd;
                }
                DrawRectangle(e.Graphics, rect, brushBegin, brushMiddle, brushEnd, penColor, glass: false);

                DrawArrow(new ToolStripArrowRenderEventArgs(e.Graphics, sbf, sbf.DropDownButtonBounds, SystemColors.ControlText, ArrowDirection.Down));

            }
            else
            {
                base.OnRenderSplitButtonBackground(e);
            }
        }

        protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e)
        {
            if (!_theme.FlatToolStrip)
            {
                base.OnRenderDropDownButtonBackground(e);
                return;
            }
            if (e.Item.Enabled && (e.Item.Selected || e.Item.Pressed))
            {
                FillFlat(e.Graphics, e.ToolStrip, new Rectangle(Point.Empty, e.Item.Size), _theme.ButtonBackHovered);
            }
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            if (_theme.FlatToolStrip && (e.Item != null))
            {
                e.ArrowColor = e.Item.Enabled ? _theme.MenuText : _theme.MenuTextDisabled; //otherwise black
            }
            base.OnRenderArrow(e);
        }

        protected override void Initialize(ToolStrip toolStrip)
        {
            base.Initialize(toolStrip);
            toolStrip.GripMargin = new Padding(toolStrip.GripMargin.All + 1);
            if ((toolStrip is ToolStripDropDown menu) && _theme.FlatToolStrip && !Popups.TryGetValue(menu, out _))
            {
                Popups.Add(menu, new StrongBox<bool>());
                menu.HandleCreated += Popup_Changed;
                menu.RendererChanged += Popup_Changed;
                Popup_Changed(menu, EventArgs.Empty);
            }
        }

        protected override void OnRenderOverflowButtonBackground(ToolStripItemRenderEventArgs e)
        {
            if (_theme.FlatToolStrip)
            {
                var bounds = new Rectangle(Point.Empty, e.Item.Size);
                if (e.Item.Selected || e.Item.Pressed) FillFlat(e.Graphics, e.ToolStrip, bounds, _theme.ButtonBackHovered);
                var glyph = FileGlyphs.Glyph(FileGlyphs.ChevronDown, 9 * (e.ToolStrip?.DeviceDpi ?? 96) / 96, _theme.Icon);
                e.Graphics.DrawImage(glyph, (bounds.Width - glyph.Width) / 2, (bounds.Height - glyph.Height) / 2, glyph.Width, glyph.Height);
                return;
            }
            //Color backgroundTop = _palette.CommandBarMenuPopupDefault.BackgroundTop;
            //if (e.Item.Pressed)
            //{
            //    _palette.CommandBarMenuPopupDefault.BackgroundTop = _palette.CommandBarToolbarOverflowPressed.Background;
            //}

            base.OnRenderOverflowButtonBackground(e);
            //if (e.Item.Pressed)
            //{
            //    _palette.CommandBarMenuPopupDefault.BackgroundTop = backgroundTop;
            //}
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            Color black = Color.Black;
            ToolStrip? toolStrip = e.ToolStrip;
            if (_theme.FlatToolStrip && (toolStrip is StatusStrip))
            {
                black = ((e.Item as ToolStripStatusLabel)?.Spring ?? false) ? _theme.TextDim : e.Item.ForeColor; //the spring label carries messages
            }
            else if (toolStrip is StatusStrip)
            {
                black = ((!e.Item.Selected) ? 
                    _theme.StatusText : 
                    _theme.MenuTextHovered);//TODO: fix this?
            }
            else if (toolStrip is MenuStrip)
            {
                ToolStripButton? toolStripButton = e.Item as ToolStripButton;
                bool flag = toolStripButton?.Checked ?? false;
                black = ((!e.Item.Enabled) ?
                    _theme.MenuTextDisabled : 
                    ((toolStripButton != null && toolStripButton.Pressed) ?
                    _theme.MenuTextPressed : 
                    ((e.Item.Selected && flag) ?
                    _theme.MenuTextCheckedHovered : 
                    (e.Item.Selected ?
                    _theme.MenuTextHovered : 
                    ((!flag) ?
                    _theme.MenuText :
                    _theme.MenuTextChecked)))));
            }
            else if (!(toolStrip is ToolStripDropDown))
            {
                black = (e.Item.Enabled ?
                    _theme.MenuText :
                    _theme.MenuTextDisabled);
            }
            else
            {
                ToolStripButton? toolStripButton2 = e.Item as ToolStripButton;
                bool flag2 = toolStripButton2?.Checked ?? false;
                black = ((!e.Item.Enabled) ?
                    _theme.MenuTextDisabled : 
                    ((toolStripButton2 != null && toolStripButton2.Pressed) ?
                    _theme.MenuTextPressed : 
                    ((e.Item.Selected && flag2) ?
                    _theme.MenuTextCheckedHovered : 
                    (e.Item.Selected ?
                    _theme.MenuTextHovered : 
                    ((!flag2) ?
                    _theme.MenuText :
                    _theme.MenuTextChecked)))));
            }

            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, black, e.TextFormat);
        }

        private static void DrawRectangle(Graphics graphics, Rectangle rect, Color brushBegin, Color brushMiddle, Color brushEnd, Color penColor, bool glass)
        {
            RectangleF rectangleF = new RectangleF(rect.X, rect.Y, rect.Width, (float)rect.Height / 2f);
            RectangleF rectangle = new RectangleF(rect.X, (float)rect.Y + (float)rect.Height / 2f, rect.Width, (float)rect.Height / 2f);
            if (brushMiddle.IsEmpty && brushEnd.IsEmpty)
            {
                graphics.FillRectangle(new SolidBrush(brushBegin), rect);
            }

            if (brushMiddle.IsEmpty)
            {
                SafelyDrawLinearGradient(rect, brushBegin, brushEnd, LinearGradientMode.Vertical, graphics);
            }
            else
            {
                SafelyDrawLinearGradientF(rectangleF, brushBegin, brushMiddle, LinearGradientMode.Vertical, graphics);
                SafelyDrawLinearGradientF(rectangle, brushMiddle, brushEnd, LinearGradientMode.Vertical, graphics);
            }

            if (glass)
            {
                Brush brush = new SolidBrush(Color.FromArgb(120, Color.White));
                graphics.FillRectangle(brush, rectangleF);
            }

            if (penColor.A > 0)
            {
                graphics.DrawRectangle(new Pen(penColor), rect);
            }
        }

        private static void DrawRectangle(Graphics graphics, Rectangle rect, Color brushBegin, Color brushEnd, Color penColor, bool glass)
        {
            DrawRectangle(graphics, rect, brushBegin, Color.Empty, brushEnd, penColor, glass);
        }

        private static void SafelyDrawLinearGradient(Rectangle rectangle, Color startColor, Color endColor, LinearGradientMode mode, Graphics graphics)
        {
            if (rectangle.Width <= 0 || rectangle.Height <= 0)
            {
                return;
            }

            using (LinearGradientBrush linearGradientBrush = new LinearGradientBrush(rectangle, startColor, endColor, mode))
            {
                graphics.FillRectangle(linearGradientBrush, rectangle);
            }
        }

        private static void SafelyDrawLinearGradientF(RectangleF rectangle, Color startColor, Color endColor, LinearGradientMode mode, Graphics graphics)
        {
            if (rectangle.Width > 0f && rectangle.Height > 0f)
            {
                using (LinearGradientBrush brush = new LinearGradientBrush(rectangle, startColor, endColor, mode))
                {
                    graphics.FillRectangle(brush, rectangle);
                }
            }
        }
    }
}
