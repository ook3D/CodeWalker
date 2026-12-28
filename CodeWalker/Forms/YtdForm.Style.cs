using CodeWalker.Properties;
using CodeWalker.WinForms.Themes;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace CodeWalker.Forms
{
    //the look of the texture window: layout, theme and column widths
    public partial class YtdForm
    {
        private bool ColumnsAutoFit = true; //false once the user drags a column divider
        private bool ColumnsAdjusting = false;

        private HeaderTab TextureTab = null!;
        private HeaderTab DetailsTab = null!;

        //one time setup of what the designer cannot express
        private void InitTextureStyle()
        {
            var theme = Theme.Get(Settings.Default.RPFExplorerTheme);

            TextureTab = new HeaderTab { Text = "Texture", Active = true, TabIndex = 0 };
            DetailsTab = new HeaderTab { Text = "Details", TabIndex = 1 };
            TextureTab.Click += (s, e) => ShowDetails(false);
            DetailsTab.Click += (s, e) => ShowDetails(true);
            HeaderPanel.Controls.Add(TextureTab);
            HeaderPanel.Controls.Add(DetailsTab);
            NameFieldPanel.TabIndex = 2;
            NameLabel.AutoSize = false;
            NameLabel.TextAlign = ContentAlignment.MiddleRight;
            NameFieldPanel.Resize += (s, e) => NameFieldPanel.Invalidate(); //the border

            var icon = LogicalToDeviceUnits(16);
            TexturesListView.RowImage = (i) => FileGlyphs.Get(FileTypeIcon.Image, icon);
            TexturesListView.DimColumns = new HashSet<int> { TextureSizeColumnHeader.Index };
            TexturesListView.EmptyText = "No textures";
            TexturesListView.FlatRows = true;

            HeaderPanel.Layout += (s, e) => LayoutHeader();
            BottomBarPanel.Layout += (s, e) => LayoutBottomBar();
            NameFieldPanel.Layout += (s, e) => LayoutNameField();
            NameFieldPanel.MouseDown += (s, e) => SelTextureNameTextBox.Focus();
            SelTextureNameTextBox.GotFocus += (s, e) => NameFieldPanel.Invalidate();
            SelTextureNameTextBox.LostFocus += (s, e) => NameFieldPanel.Invalidate();

            ApplyTextureStyle(theme);

            TexturesListView.ColumnWidthChanging += TexturesListView_ColumnWidthChanging;
            //after the resize: widths set during it leave the horizontal scroll bar behind
            TexturesListView.Resize += (s, e) =>
            {
                if (IsHandleCreated)
                {
                    BeginInvoke(new Action(FitTextureColumns));
                }
                else
                {
                    FitTextureColumns();
                }
            };
            TexturesListView.HandleCreated += (s, e) => UpdateHeaderHeight();
            Shown += (s, e) => UpdateHeaderHeight();
        }

        //sizes, colours and glyphs
        private void ApplyTextureStyle(Theme theme)
        {
            var glyphSize = LogicalToDeviceUnits(16);
            Bitmap Glyph(char c, Color color) => FileGlyphs.Glyph(c, glyphSize, color);

            SuspendLayout();
            Theme.Apply(this, theme);

            menuStrip1.AutoSize = false;
            menuStrip1.Height = LogicalToDeviceUnits(29);
            menuStrip1.Padding = new Padding(LogicalToDeviceUnits(4), LogicalToDeviceUnits(2), LogicalToDeviceUnits(6), LogicalToDeviceUnits(2));
            toolStrip1.AutoSize = false;
            toolStrip1.Height = LogicalToDeviceUnits(40);
            toolStrip1.Padding = new Padding(LogicalToDeviceUnits(6), 0, LogicalToDeviceUnits(6), 0);
            toolStrip1.GripStyle = ToolStripGripStyle.Hidden;
            MainToolbar.AutoSize = false;
            MainToolbar.Height = LogicalToDeviceUnits(26);
            MainToolbar.Padding = new Padding(LogicalToDeviceUnits(9), 0, LogicalToDeviceUnits(9), 0);
            MainToolbar.SizingGrip = false;

            var buttons = new (ToolStripItem Button, int Width, char Glyph, Color Color)[]
            {
                (SaveButton, 44, '\uE74E', theme.MenuText),
                (AddTextureButton, 30, '\uE710', theme.IconAdd),
                (RemoveTextureButton, 30, '\uE74D', theme.IconDelete),
                (ReplaceTextureButton, 30, '\uE8AB', theme.MenuText),
            };
            foreach (var (button, width, glyph, color) in buttons)
            {
                button.AutoSize = false;
                button.Size = new Size(LogicalToDeviceUnits(width), LogicalToDeviceUnits(28));
                button.Margin = Padding.Empty;
                button.ImageScaling = ToolStripItemImageScaling.None;
                button.Image = Glyph(glyph, color);
            }
            SaveButton.DropDownButtonWidth = LogicalToDeviceUnits(14);
            SaveButton.ToolTipText = "Save";
            ToolbarSeparator.AutoSize = false;
            ToolbarSeparator.Size = new Size(LogicalToDeviceUnits(13), LogicalToDeviceUnits(24));

            var menuIcons = new (char Glyph, ToolStripMenuItem[] Items)[]
            {
                ('\uE74E', [FileSaveMenu, ToolbarSaveMenu]), //save
                ('\uE792', [FileSaveAsMenu, ToolbarSaveAsMenu]), //save as
                ('\uEDE1', [FileSaveTextureAsMenu, ToolbarSaveTextureAsMenu]), //export
                ('\uE896', [FileSaveAllTexturesMenu, ToolbarSaveAllTexturesMenu]), //download
            };
            foreach (var (glyph, items) in menuIcons)
            {
                foreach (var item in items)
                {
                    item.Image = Glyph(glyph, theme.Icon);
                    item.ImageScaling = ToolStripItemImageScaling.None;
                }
            }
            Theme.ApplyDropDown(FileMenu.DropDown, theme);
            Theme.ApplyDropDown(SaveButton.DropDown, theme);

            MainSplitContainer.SplitterWidth = LogicalToDeviceUnits(4);
            MainSplitContainer.BackColor = theme.BarBack;
            MainSplitContainer.Panel1.BackColor = theme.RowBack;
            MainSplitContainer.Panel2.BackColor = theme.RowBack;

            HeaderPanel.BackColor = theme.HeaderBack;
            NameLabel.BackColor = theme.HeaderBack;
            NameLabel.ForeColor = theme.TextDim;
            TextureTab.Theme = theme;
            DetailsTab.Theme = theme;
            NameFieldPanel.BackColor = theme.Field;
            SelTextureNameTextBox.BackColor = theme.Field;
            SelTextureNameTextBox.ForeColor = theme.Fore;
            NameFieldPanel.Paint += (s, e) =>
            {
                var edge = SelTextureNameTextBox.Focused ? theme.Accent : theme.FieldBorder;
                if (!theme.FlatToolStrip)
                {
                    using var pen = new Pen(edge);
                    e.Graphics.DrawRectangle(pen, 0, 0, NameFieldPanel.Width - 1, NameFieldPanel.Height - 1);
                    return;
                }
                var r = NameFieldPanel.ClientRectangle;
                var radius = LogicalToDeviceUnits(ThemeShapes.ControlRadius);
                e.Graphics.Clear(theme.HeaderBack);
                ThemeShapes.Fill(e.Graphics, theme.Field, r, radius);
                ThemeShapes.Stroke(e.Graphics, edge, r, radius);
            };

            BottomBarPanel.Height = LogicalToDeviceUnits(40);
            BottomBarPanel.BackColor = theme.BarBack;
            foreach (var label in new[] { MipLabel, ZoomLabel })
            {
                label.BackColor = theme.BarBack;
                label.ForeColor = theme.TextDim;
            }
            ThemeComboPainter.Attach(SelTextureMipCombo, theme);
            ThemeComboPainter.Attach(SelTextureZoomCombo, theme);

            var checker = CreateCheckerTile(LogicalToDeviceUnits(8), theme.RowBack, theme.HeaderBack);
            SelTexturePanel.BackColor = theme.RowBack;
            SelTexturePanel.BackgroundImage = checker; //tiled with a texture brush
            SelTexturePanel.BackgroundImageLayout = ImageLayout.Tile;
            SelTexturePictureBox.BackColor = Color.Transparent;
            Disposed += (s, e) => checker.Dispose();
            ThemeNative.Apply(SelTexturePanel, theme); //scroll bars

            StyleDetailsGrid(theme, glyphSize);

            //a list column header is not there before the handle is, this is replaced then
            HeaderPanel.Height = LogicalToDeviceUnits(29);
            MainSplitContainer.Panel1MinSize = LogicalToDeviceUnits(220);
            MainSplitContainer.Panel2MinSize = LogicalToDeviceUnits(420);
            MinimumSize = SizeFromClientSize(new Size(LogicalToDeviceUnits(660), LogicalToDeviceUnits(420)));
            ResumeLayout(true);
            FitTextureColumns();
        }

        private void StyleDetailsGrid(Theme theme, int glyphSize)
        {
            var grid = DetailsPropertyGrid;
            grid.BackColor = theme.RowBack;
            grid.ViewBackColor = theme.RowBack;
            grid.ViewForeColor = theme.Fore;
            grid.ViewBorderColor = theme.RowBack;
            grid.LineColor = theme.BarBack;
            grid.CategoryForeColor = theme.Fore;
            grid.CategorySplitterColor = theme.BarBack;
            grid.HelpBackColor = theme.RowBack;
            grid.HelpForeColor = theme.Fore;
            grid.HelpBorderColor = theme.BarBack;
            grid.SelectedItemWithFocusBackColor = theme.Selection;
            grid.SelectedItemWithFocusForeColor = theme.SelectionText;
            foreach (Control child in grid.Controls)
            {
                ThemeNative.Apply(child, theme);
                foreach (var scroll in child.Controls.OfType<ScrollBar>())
                {
                    ThemeNative.Apply(scroll, theme);
                }
                if (theme.FlatToolStrip && (child is ToolStrip strip))
                {
                    //the grid's own button images are dark on dark: categorised, alphabetical, property tab (hidden), property pages
                    var images = strip.Items.OfType<ToolStripButton>().Zip(new[] { '\uE8FD', '\uE8CB', '\uE7C3', '\uE7C3' });
                    foreach (var (button, glyph) in images)
                    {
                        button.ImageScaling = ToolStripItemImageScaling.None;
                        button.Image = FileGlyphs.Glyph(glyph, glyphSize, theme.Icon);
                    }
                }
            }
        }

        private static Bitmap CreateCheckerTile(int square, Color first, Color second)
        {
            var tile = new Bitmap(square * 2, square * 2);
            using var g = Graphics.FromImage(tile);
            using var brush = new SolidBrush(second);
            g.Clear(first);
            g.FillRectangle(brush, square, 0, square, square);
            g.FillRectangle(brush, 0, square, square, square);
            return tile;
        }

        private void ShowDetails(bool details)
        {
            TextureViewPanel.Visible = !details;
            DetailsViewPanel.Visible = details;
            TextureTab.Active = !details;
            DetailsTab.Active = details;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            var key = keyData & ~Keys.Shift;
            if ((key == (Keys.Control | Keys.Tab)) && MainSplitContainer.Panel2.ContainsFocus)
            {
                var tab = DetailsViewPanel.Visible ? TextureTab : DetailsTab;
                tab.Focus(); //the focused control may be about to be hidden
                tab.PerformClick();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void UpdateHeaderHeight()
        {
            var h = TexturesListView.IsHandleCreated ? TexturesListView.HeaderHeight : 0;
            if (h > 0)
            {
                HeaderPanel.Height = h;
                HeaderPanel.PerformLayout();
            }
        }

        private void LayoutHeader()
        {
            var x = 0;
            foreach (var tab in new[] { TextureTab, DetailsTab })
            {
                var width = TextRenderer.MeasureText(tab.Text, tab.Font).Width + LogicalToDeviceUnits(20);
                tab.SetBounds(x, 0, width, HeaderPanel.Height);
                x += width;
            }
            var gap = LogicalToDeviceUnits(8);
            var labelWidth = TextRenderer.MeasureText(NameLabel.Text, NameLabel.Font).Width;
            var right = HeaderPanel.Width - LogicalToDeviceUnits(6);
            var room = right - x - labelWidth - gap * 3;
            var fieldWidth = Math.Max(Math.Min(LogicalToDeviceUnits(280), room), 0);
            var fieldHeight = HeaderPanel.Height - 2; //as high as the strip allows: the box must not cover the border
            NameFieldPanel.SetBounds(right - fieldWidth, (HeaderPanel.Height - fieldHeight) / 2, fieldWidth, fieldHeight);
            NameLabel.SetBounds(NameFieldPanel.Left - gap - labelWidth, 0, labelWidth, HeaderPanel.Height);
        }

        private void LayoutNameField()
        {
            var inset = LogicalToDeviceUnits(8);
            var box = SelTextureNameTextBox;
            box.SetBounds(inset, (NameFieldPanel.Height - box.Height) / 2, Math.Max(NameFieldPanel.Width - inset * 2, 1), box.Height);
        }

        private void LayoutBottomBar()
        {
            var gap = LogicalToDeviceUnits(8);
            var height = BottomBarPanel.Height;
            void Place(Control c, int x, int width) => c.SetBounds(x, (height - c.Height) / 2, width, c.Height);

            Place(MipLabel, LogicalToDeviceUnits(11), MipLabel.Width);
            Place(SelTextureMipCombo, MipLabel.Right + gap, LogicalToDeviceUnits(170));
            Place(SelTextureZoomCombo, BottomBarPanel.Width - LogicalToDeviceUnits(10 + 90), LogicalToDeviceUnits(90));
            Place(ZoomLabel, SelTextureZoomCombo.Left - gap - ZoomLabel.Width, ZoomLabel.Width);
        }

        private void FitTextureColumns()
        {
            if (!ColumnsAutoFit || ColumnsAdjusting)
            {
                return;
            }
            var avail = TexturesListView.ClientSize.Width - SystemInformation.VerticalScrollBarWidth; //always reserve room for it
            var size = LogicalToDeviceUnits(100);
            var name = Math.Max(avail - size, LogicalToDeviceUnits(100));
            if ((TextureNameColumnHeader.Width == name) && (TextureSizeColumnHeader.Width == size))
            {
                return;
            }
            ColumnsAdjusting = true;
            TextureNameColumnHeader.Width = name;
            TextureSizeColumnHeader.Width = size;
            ColumnsAdjusting = false;
        }

        private void TexturesListView_ColumnWidthChanging(object? sender, ColumnWidthChangingEventArgs e)
        {
            if (!ColumnsAdjusting)
            {
                ColumnsAutoFit = false;
            }
        }

        //a tab in the header strip; a button, so that it can be reached and pressed by keyboard
        private sealed class HeaderTab : Button
        {
            private Theme? theme;
            private bool active;
            private bool hovered;

            public Theme Theme { set { theme = value; Invalidate(); } }
            public bool Active { set { active = value; Invalidate(); } get => active; }

            protected override void OnMouseEnter(EventArgs e)
            {
                hovered = true;
                base.OnMouseEnter(e);
                Invalidate();
            }
            protected override void OnMouseLeave(EventArgs e)
            {
                hovered = false;
                base.OnMouseLeave(e);
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (theme == null)
                {
                    base.OnPaint(e);
                    return;
                }
                using (var back = new SolidBrush(hovered ? theme.HeaderHover : theme.HeaderBack))
                {
                    e.Graphics.FillRectangle(back, ClientRectangle);
                }
                if (active)
                {
                    var line = LogicalToDeviceUnits(2);
                    if (theme.FlatToolStrip)
                    {
                        line = LogicalToDeviceUnits(3);
                        var side = LogicalToDeviceUnits(6);
                        ThemeShapes.Fill(e.Graphics, theme.Accent, new Rectangle(side, Height - line, Width - side * 2, line), line / 2.0f);
                    }
                    else
                    {
                        using var accent = new SolidBrush(theme.Accent);
                        e.Graphics.FillRectangle(accent, 0, Height - line, Width, line);
                    }
                }
                if (Focused && ShowFocusCues)
                {
                    var inset = LogicalToDeviceUnits(3);
                    var radius = theme.FlatToolStrip ? LogicalToDeviceUnits(ThemeShapes.ControlRadius) : 0;
                    ThemeShapes.Stroke(e.Graphics, theme.TextDim, new Rectangle(inset, inset, Width - inset * 2, Height - inset * 2), radius);
                }
                TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, active ? theme.Fore : theme.TextDim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }
    }
}
