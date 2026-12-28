using CodeWalker.GameFiles;
using CodeWalker.Properties;
using CodeWalker.WinForms.Themes;
using System.Drawing;
using System.IO;

namespace CodeWalker
{
    //the look of the explorer: layout, theme, column widths and the texts that follow the list
    public partial class ExploreForm
    {
        private bool ColumnsAutoFit = true; //false once the user drags a column divider
        private bool ColumnsAdjusting = false;

        private ToolStripStatusLabel CountLabel = null!;
        private Panel FoldersHeader = null!;
        private Label FoldersLabel = null!;
        private Button FoldersCollapseButton = null!;

        //one time rearrangement of the designer layout: flat toolbar, mode toggle in the menu row, folder list header
        private void InitExplorerStyle()
        {
            FileGlyphs.AppIcon = Icon;

            MainTreeView.Dock = DockStyle.Fill;
            MainListView.Dock = DockStyle.Fill;
            EditModeModsWarningPanel.Visible = false;
            EditModeBaseWarningPanel.Visible = false;
            foreach (var panel in new Control[] { EditModeBaseWarningPanel, EditModeModsWarningPanel })
            {
                panel.Dock = DockStyle.Top;
                Controls.Add(panel); //over the whole window, so the folder and column headers stay level
                Controls.SetChildIndex(panel, Controls.GetChildIndex(MainSplitContainer) + 1);
            }
            label1.Font = new Font("Segoe UI Semibold", 9F);
            label2.Font = new Font("Segoe UI Semibold", 9F);

            MainToolbar.SuspendLayout();
            MainToolbar.Items.Remove(RefreshButton);
            MainToolbar.Items.Insert(MainToolbar.Items.IndexOf(LocationTextBox), RefreshButton);
            MainToolbar.Items.Remove(EditModeButton);
            GoButton.Visible = false; //Enter in the location box navigates
            toolStripSeparator10.Visible = false;
            toolStripSeparator1.Visible = false;
            MainToolbar.GripStyle = ToolStripGripStyle.Hidden;
            MainToolbar.ResumeLayout(false);

            EditModeButton.Alignment = ToolStripItemAlignment.Right;
            MainMenu.Items.Add(EditModeButton);
            MainMenu.ShowItemToolTips = true;

            SetupHistoryButton(BackButton, "Back (right-click for history)");
            SetupHistoryButton(ForwardButton, "Forward (right-click for history)");
            SetupHistoryButton(UpButton, "Up (right-click for parent folders)");

            MainToolbar.MouseDown += (s, e) =>
            {
                if (LocationBoxBounds().Contains(e.Location))
                {
                    LocationTextBox.Focus();
                }
                else if (SearchBoxBounds().Contains(e.Location) && !SearchButton.Bounds.Contains(e.Location))
                {
                    SearchTextBox.Focus();
                }
            };
            MainToolbar.Layout += (s, e) => MainToolbar.Invalidate();

            CountLabel = new ToolStripStatusLabel();
            MainStatusBar.Items.Add(CountLabel);
            MainStatusBar.SizingGrip = false;

            FoldersHeader = new Panel { Dock = DockStyle.Top };
            FoldersLabel = new Label { Dock = DockStyle.Fill, Text = "Folders", TextAlign = ContentAlignment.MiddleLeft };
            FoldersCollapseButton = new Button { Dock = DockStyle.Right, TabStop = false };
            FoldersCollapseButton.Click += (s, e) => TreeContextCollapseAllMenu_Click(FoldersCollapseButton, e);
            new ToolTip(components).SetToolTip(FoldersCollapseButton, "Collapse all folders");
            FoldersHeader.Controls.Add(FoldersLabel);
            FoldersHeader.Controls.Add(FoldersCollapseButton);
            MainSplitContainer.Panel1.Controls.Add(FoldersHeader);
            FoldersHeader.SendToBack();
            MainTreeView.BringToFront();

            MainTreeView.NodeImage = (n) =>
            {
                if (n.Tag is not MainTreeFolder f)
                {
                    return null;
                }
                //not n.ImageIndex: that is clamped to the tree's blank image list
                var icon = FileGlyphs.FromImageIndex(GetTreeImageIndex(f));
                if ((icon == FileTypeIcon.Folder) && n.IsExpanded)
                {
                    icon = FileTypeIcon.FolderOpen;
                }
                return FileGlyphs.Get(icon, LogicalToDeviceUnits(16));
            };
            MainListView.RowImage = (i) => (i.Tag is MainListItem f) ? FileGlyphs.Get(FileGlyphs.FromImageIndex(f.ImageIndex), LogicalToDeviceUnits(16)) : null;
            MainListView.DimColumns = new HashSet<int> { MainAttrColumnHeader.Index, MainPathColumnHeader.Index };
            MainListView.ViewIcons = CreateViewIcons(16);
            MainListView.LargeImageList = CreateViewIcons(32);
            MainListView.FlatRows = true;

            ScaleColumnsForDpi();
            MainListView.ColumnWidthChanging += MainListView_ColumnWidthChanging;
            //after the resize: widths set during it leave the horizontal scroll bar behind
            MainListView.Resize += (s, e) =>
            {
                if (IsHandleCreated)
                {
                    BeginInvoke(new Action(FitMainListColumns));
                }
                else
                {
                    FitMainListColumns();
                }
            };
            Shown += (s, e) => MainToolbar.PerformLayout();
            FormClosed += (s, e) => UnhookToolbarPainting();
            Disposed += (s, e) => UnhookToolbarPainting();
        }

        //in image index order, for the views other than details
        private ImageList CreateViewIcons(int logicalSize)
        {
            var size = LogicalToDeviceUnits(logicalSize);
            var icons = new ImageList(components) { ImageSize = new Size(size, size), ColorDepth = ColorDepth.Depth32Bit };
            for (int i = 0; i < (int)FileTypeIcon.AudioPlayback; i++)
            {
                icons.Images.Add(FileGlyphs.Get(FileGlyphs.FromImageIndex(i), size)); //the list keeps a copy
            }
            return icons;
        }

        private static void SetupHistoryButton(ToolStripSplitButton button, string tooltip)
        {
            button.DropDownButtonWidth = 0;
            button.ToolTipText = tooltip;
            button.MouseUp += (s, e) =>
            {
                if (e.Button == MouseButtons.Right)
                {
                    button.ShowDropDown();
                }
            };
        }

        //applies the theme from the settings, also when switching
        private void ApplyExplorerTheme()
        {
            var theme = Theme.Get(Settings.Default.RPFExplorerTheme);
            ViewThemeDarkMenu.Checked = theme is DarkTheme;
            ViewThemeWindowsMenu.Checked = theme is WindowsTheme;
            UnhookToolbarPainting(); //the renderers are shared by all explorer windows
            Theme.Apply(this, theme);
            ApplyExplorerStyle(theme);
        }

        //sizes, colours and glyphs
        private void ApplyExplorerStyle(Theme theme)
        {
            var glyphSize = LogicalToDeviceUnits(16);
            Bitmap Glyph(char c) => FileGlyphs.Glyph(c, glyphSize, theme.MenuText);

            SuspendLayout();
            MainMenu.AutoSize = false;
            MainMenu.Height = LogicalToDeviceUnits(29);
            MainMenu.Padding = new Padding(LogicalToDeviceUnits(4), LogicalToDeviceUnits(2), LogicalToDeviceUnits(6), LogicalToDeviceUnits(2));
            MainToolbar.AutoSize = false;
            MainToolbar.Height = LogicalToDeviceUnits(40);
            MainToolbar.Padding = new Padding(LogicalToDeviceUnits(6), 0, LogicalToDeviceUnits(6), 0);
            MainStatusBar.AutoSize = false;
            MainStatusBar.Height = LogicalToDeviceUnits(26);
            MainStatusBar.Padding = new Padding(LogicalToDeviceUnits(9), 0, LogicalToDeviceUnits(9), 0);

            var buttons = new (ToolStripItem, char)[] { (BackButton, FileGlyphs.Back), (ForwardButton, FileGlyphs.Forward), (UpButton, FileGlyphs.Up), (RefreshButton, FileGlyphs.Refresh) };
            foreach (var (button, glyph) in buttons)
            {
                button.AutoSize = false;
                button.Size = new Size(LogicalToDeviceUnits(30), LogicalToDeviceUnits(28));
                button.Margin = Padding.Empty;
                button.ImageScaling = ToolStripItemImageScaling.None;
                button.Image = Glyph(glyph);
            }
            EditModeButton.Padding = new Padding(LogicalToDeviceUnits(6), 0, LogicalToDeviceUnits(6), 0);
            EditModeButton.Margin = new Padding(LogicalToDeviceUnits(2), 0, LogicalToDeviceUnits(2), 0);
            EditModeButton.Image = Glyph(FileGlyphs.Edit);
            SearchGlobalButton.Image = Glyph(FileGlyphs.Search);
            SearchFilterButton.Image = Glyph(FileGlyphs.Filter);
            SearchButton.ImageScaling = ToolStripItemImageScaling.None;
            SearchButton.Image = SearchGlobalButton.Checked ? SearchGlobalButton.Image : SearchFilterButton.Image;

            var inset = LogicalToDeviceUnits(10);
            var border = theme.FlatToolStrip ? BorderStyle.None : BorderStyle.Fixed3D;
            LocationTextBox.BorderStyle = border;
            SearchTextBox.BorderStyle = border;
            LocationTextBox.Margin = new Padding(inset + LogicalToDeviceUnits(6), 0, inset + LogicalToDeviceUnits(5), 0);
            SearchTextBox.Margin = new Padding(inset + LogicalToDeviceUnits(5), 0, 0, 0);
            SearchButton.AutoSize = false;
            SearchButton.Size = new Size(LogicalToDeviceUnits(40), LogicalToDeviceUnits(24));
            SearchButton.Margin = new Padding(0, 0, LogicalToDeviceUnits(2), 0);
            SearchTextBox.AutoSize = false;
            SearchTextBox.Width = LogicalToDeviceUnits(325 - 10 - 40 - 2); //the box around it is 325 wide
            UpdateSearchPlaceholder();
            if (theme.ToolStripRenderer == null)
            {
                MainToolbar.Renderer = new NoZeroArrowToolStripRenderer();
            }
            else
            {
                theme.ToolStripRenderer.ToolbarBackground += PaintToolbarBoxes;
            }

            StyleMenuIcons(theme, glyphSize);

            //drop downs and context menus are not in the control tree, so Theme.Apply misses them
            Theme.ApplyDropDown(ListContextMenu, theme);
            Theme.ApplyDropDown(TreeContextMenu, theme);
            foreach (var strip in new ToolStrip[] { MainMenu, MainToolbar })
            {
                foreach (var item in strip.Items.OfType<ToolStripDropDownItem>())
                {
                    Theme.ApplyDropDown(item.DropDown, theme);
                }
            }

            CountLabel.ForeColor = theme.Fore;
            StatusLabel.ForeColor = theme.TextDim;

            MainSplitContainer.SplitterWidth = LogicalToDeviceUnits(4);
            MainSplitContainer.BackColor = theme.BarBack;
            MainSplitContainer.Panel1.BackColor = theme.RowBack;
            MainSplitContainer.Panel2.BackColor = theme.RowBack;

            FoldersHeader.BackColor = theme.HeaderBack;
            FoldersLabel.BackColor = theme.HeaderBack;
            FoldersLabel.ForeColor = theme.Fore;
            FoldersLabel.Padding = new Padding(LogicalToDeviceUnits(8), 0, 0, 0);
            FoldersCollapseButton.Width = LogicalToDeviceUnits(30);
            FoldersCollapseButton.BackColor = theme.HeaderBack;
            FoldersCollapseButton.FlatStyle = FlatStyle.Flat;
            FoldersCollapseButton.FlatAppearance.BorderSize = 0;
            FoldersCollapseButton.FlatAppearance.MouseOverBackColor = theme.HeaderHover;
            FoldersCollapseButton.Image = FileGlyphs.Glyph(FileGlyphs.CollapseAll, LogicalToDeviceUnits(12), theme.Fore);
            UpdateFoldersHeaderHeight();

            StyleWarningPanel(EditModeBaseWarningPanel, pictureBox1, label1, CopyToModsFolderButton, Color.FromArgb(124, 28, 28), Color.FromArgb(255, 196, 61));
            StyleWarningPanel(EditModeModsWarningPanel, pictureBox2, label2, null, Color.FromArgb(24, 92, 48), Color.White);
            CopyToModsFolderButton.FlatStyle = FlatStyle.Flat;
            CopyToModsFolderButton.FlatAppearance.BorderSize = 0;
            CopyToModsFolderButton.FlatAppearance.MouseOverBackColor = theme.HeaderHover;
            CopyToModsFolderButton.BackColor = theme.HeaderBack;
            CopyToModsFolderButton.ForeColor = theme.Fore;
            ResumeLayout(true);
            MainToolbar.PerformLayout();
            MainToolbar.Invalidate();
        }

        //line icons from the same font as the toolbar; only Delete has a colour of its own
        private void StyleMenuIcons(Theme theme, int size)
        {
            var icons = new (char Glyph, ToolStripMenuItem[] Items)[]
            {
                (FileGlyphs.Preview, [EditViewMenu, ListContextViewMenu]),
                ('\uE943', [EditViewHexMenu, ListContextViewHexMenu]), //code
                ('\uEDE1', [EditExportXmlMenu, ListContextExportXmlMenu]), //export
                ('\uE896', [EditExtractRawMenu, ListContextExtractRawMenu]), //download
                ('\uE8B5', [EditImportXmlMenu, ListContextImportXmlMenu]), //import
                ('\uE898', [EditImportRawMenu, ListContextImportRawMenu]), //upload
                ('\uE8C8', [EditCopyMenu, ListContextCopyMenu, TreeContextCopyPathMenu]), //copy
                ('\uE77F', [EditPasteMenu, ListContextPasteMenu]), //paste
                ('\uE8AC', [EditRenameMenu, ListContextRenameMenu]), //rename
                ('\uE74D', [EditDeleteMenu, ListContextDeleteMenu]), //delete
                ('\uE838', [TreeContextWinExplorerMenu]), //open folder
            };
            foreach (var (glyph, items) in icons)
            {
                var color = (glyph == '\uE74D') ? theme.IconDelete : theme.Icon;
                foreach (var item in items)
                {
                    item.Image = FileGlyphs.Glyph(glyph, size, color);
                    item.ImageScaling = ToolStripItemImageScaling.None;
                }
            }
        }

        //icon and text in the columns of the row icons and names; the colours are set here so they survive a theme switch
        private void StyleWarningPanel(Panel panel, PictureBox icon, Label label, Button? button, Color back, Color iconColor)
        {
            var size = LogicalToDeviceUnits(16);
            panel.BackColor = back;
            panel.Height = LogicalToDeviceUnits(26);
            icon.BackColor = back;
            icon.SizeMode = PictureBoxSizeMode.CenterImage;
            icon.Image = FileGlyphs.Glyph(FileGlyphs.Warning, size, iconColor);
            icon.SetBounds(LogicalToDeviceUnits(11), (panel.Height - size + 1) / 2, size, size);
            var right = panel.Width - LogicalToDeviceUnits(8);
            if (button != null)
            {
                var width = LogicalToDeviceUnits(140);
                var height = LogicalToDeviceUnits(22);
                button.SetBounds(panel.Width - width - LogicalToDeviceUnits(4), (panel.Height - height) / 2, width, height);
                right = button.Left - LogicalToDeviceUnits(8);
            }
            var left = LogicalToDeviceUnits(38) - (int)Math.Ceiling(label.Font.Height / 6.0f); //less the label's own text margin
            label.AutoSize = false;
            label.AutoEllipsis = true;
            label.BackColor = back;
            label.ForeColor = Color.White;
            //one line high: a label with an ellipsis no longer centres its text vertically
            var line = label.Font.Height;
            label.SetBounds(left, (panel.Height - line) / 2, right - left, line);
            label.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        }

        private void UpdateFoldersHeaderHeight()
        {
            var h = MainListView.IsHandleCreated ? MainListView.HeaderHeight : 0;
            FoldersHeader.Height = (h > 0) ? h : LogicalToDeviceUnits(21);
        }

        private Rectangle ToolbarBox(int left, int right)
        {
            var h = LogicalToDeviceUnits(26);
            return Rectangle.FromLTRB(left, (MainToolbar.Height - h) / 2, right, (MainToolbar.Height + h) / 2);
        }
        private Rectangle LocationBoxBounds()
        {
            var inset = LogicalToDeviceUnits(10);
            return ToolbarBox(LocationTextBox.Bounds.Left - inset, LocationTextBox.Bounds.Right + inset);
        }
        private Rectangle SearchBoxBounds()
        {
            return ToolbarBox(SearchTextBox.Bounds.Left - LogicalToDeviceUnits(10), SearchButton.Bounds.Right + LogicalToDeviceUnits(2));
        }
        private void PaintToolbarBoxes(Graphics g, ToolStrip strip)
        {
            if (strip != MainToolbar)
            {
                return;
            }
            var back = Theme.Get("Dark").TextBack; //only the dark renderer raises this
            var radius = LogicalToDeviceUnits(ThemeShapes.ControlRadius);
            ThemeShapes.Fill(g, back, LocationBoxBounds(), radius);
            ThemeShapes.Fill(g, back, SearchBoxBounds(), radius);
        }
        private void UnhookToolbarPainting()
        {
            var renderer = Theme.Get("Dark").ToolStripRenderer;
            if (renderer != null)
            {
                renderer.ToolbarBackground -= PaintToolbarBoxes;
            }
        }

        private void UpdateSearchPlaceholder()
        {
            SearchTextBox.TextBox.PlaceholderText = SearchGlobalButton.Checked ? "Search files" : "Filter this folder";
        }

        private void UpdateCountText()
        {
            var ic = MainListView.VirtualListSize;
            var sc = MainListView.SelectedIndices.Count;
            var str = ic.ToString() + " item" + ((ic != 1) ? "s" : "");
            if (sc != 0)
            {
                long bc = 0;
                foreach (int idx in MainListView.SelectedIndices)
                {
                    if ((idx < 0) || (idx >= CurrentFiles.Count))
                    {
                        continue;
                    }
                    var file = CurrentFiles[idx];
                    if ((file.Folder == null) || (file.Folder.RpfFile != null))
                    {
                        bc += file.FileSize;
                    }
                }
                str += ", " + sc.ToString() + " selected";
                if (bc > 0)
                {
                    str += ", " + TextUtil.GetBytesReadable(bc);
                }
            }
            CountLabel.Text = str;
        }

        private void UpdateEmptyText()
        {
            string text;
            if (!Ready)
            {
                text = "Loading game files...";
            }
            else if (CurrentFolder == null)
            {
                text = "";
            }
            else if (CurrentFolder.IsSearchResults)
            {
                text = Searching ? "Searching..." : "No files match \"" + CurrentFolder.SearchTerm + "\"";
            }
            else if (SearchFilterButton.Checked && !string.IsNullOrEmpty(SearchTextBox.Text))
            {
                text = "No files match \"" + SearchTextBox.Text + "\"";
            }
            else
            {
                text = "This folder is empty";
            }
            MainListView.EmptyText = text;
        }

        private void ScaleColumnsForDpi()
        {
            ColumnsAdjusting = true;
            MainTypeColumnHeader.Width = LogicalToDeviceUnits(170);
            MainSizeColumnHeader.Width = LogicalToDeviceUnits(80);
            MainAttrColumnHeader.Width = LogicalToDeviceUnits(150);
            if (MainPathColumnHeader.Width > 0)
            {
                MainPathColumnHeader.Width = LogicalToDeviceUnits(320);
            }
            PreviousPathColumnWidth = LogicalToDeviceUnits(320);
            ColumnsAdjusting = false;
            FitMainListColumns();
        }

        private void FitMainListColumns()
        {
            if (!ColumnsAutoFit || ColumnsAdjusting)
            {
                return;
            }
            var avail = MainListView.ClientSize.Width;
            if (avail <= 0)
            {
                return;
            }
            avail -= SystemInformation.VerticalScrollBarWidth; //always reserve room for the vertical scrollbar
            var pathShown = MainPathColumnHeader.Width > 0;
            var w = ExplorerColumns.Fit(avail, MainSizeColumnHeader.Width, pathShown, LogicalToDeviceUnits);
            if ((MainNameColumnHeader.Width == w.Name) && (MainTypeColumnHeader.Width == w.Type) && (MainAttrColumnHeader.Width == w.Attributes) && (MainPathColumnHeader.Width == w.Path))
            {
                return;
            }
            ColumnsAdjusting = true;
            MainNameColumnHeader.Width = w.Name;
            MainTypeColumnHeader.Width = w.Type;
            MainAttrColumnHeader.Width = w.Attributes;
            if (pathShown)
            {
                MainPathColumnHeader.Width = w.Path;
            }
            ColumnsAdjusting = false;
        }

        private void MainListView_ColumnWidthChanging(object? sender, ColumnWidthChangingEventArgs e)
        {
            if (!ColumnsAdjusting)
            {
                ColumnsAutoFit = false;
            }
        }
    }
}
