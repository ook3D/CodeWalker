namespace CodeWalker.Forms
{
    partial class YtdForm
    {
        /// <summary>
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(YtdForm));
            this.menuStrip1 = new System.Windows.Forms.MenuStrip();
            this.FileMenu = new System.Windows.Forms.ToolStripMenuItem();
            this.FileSaveMenu = new System.Windows.Forms.ToolStripMenuItem();
            this.FileSaveAsMenu = new System.Windows.Forms.ToolStripMenuItem();
            this.FileSaveTextureAsMenu = new System.Windows.Forms.ToolStripMenuItem();
            this.FileSaveAllTexturesMenu = new System.Windows.Forms.ToolStripMenuItem();
            this.EditMenu = new System.Windows.Forms.ToolStripMenuItem();
            this.ViewMenu = new System.Windows.Forms.ToolStripMenuItem();
            this.toolStrip1 = new System.Windows.Forms.ToolStrip();
            this.NewButton = new System.Windows.Forms.ToolStripSplitButton();
            this.OpenButton = new System.Windows.Forms.ToolStripSplitButton();
            this.SaveButton = new System.Windows.Forms.ToolStripSplitButton();
            this.ToolbarSaveMenu = new System.Windows.Forms.ToolStripMenuItem();
            this.ToolbarSaveAsMenu = new System.Windows.Forms.ToolStripMenuItem();
            this.ToolbarSaveTextureAsMenu = new System.Windows.Forms.ToolStripMenuItem();
            this.ToolbarSaveAllTexturesMenu = new System.Windows.Forms.ToolStripMenuItem();
            this.MainToolbar = new System.Windows.Forms.StatusStrip();
            this.StatusLabel = new System.Windows.Forms.ToolStripStatusLabel();
            this.MainSplitContainer = new System.Windows.Forms.SplitContainer();
            this.ToolbarSeparator = new System.Windows.Forms.ToolStripSeparator();
            this.AddTextureButton = new System.Windows.Forms.ToolStripButton();
            this.RemoveTextureButton = new System.Windows.Forms.ToolStripButton();
            this.ReplaceTextureButton = new System.Windows.Forms.ToolStripButton();
            this.TexturesListView = new CodeWalker.WinForms.Themes.ThemeListView();
            this.TextureNameColumnHeader = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.TextureSizeColumnHeader = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.HeaderPanel = new System.Windows.Forms.Panel();
            this.NameLabel = new System.Windows.Forms.Label();
            this.NameFieldPanel = new System.Windows.Forms.Panel();
            this.SelTextureNameTextBox = new System.Windows.Forms.TextBox();
            this.TextureViewPanel = new System.Windows.Forms.Panel();
            this.SelTexturePanel = new System.Windows.Forms.Panel();
            this.SelTexturePictureBox = new System.Windows.Forms.PictureBox();
            this.BottomBarPanel = new System.Windows.Forms.Panel();
            this.MipLabel = new System.Windows.Forms.Label();
            this.SelTextureMipCombo = new System.Windows.Forms.ComboBox();
            this.ZoomLabel = new System.Windows.Forms.Label();
            this.SelTextureZoomCombo = new System.Windows.Forms.ComboBox();
            this.DetailsViewPanel = new System.Windows.Forms.Panel();
            this.DetailsPropertyGrid = new CodeWalker.WinForms.PropertyGridFix();
            this.SaveDDSFileDialog = new System.Windows.Forms.SaveFileDialog();
            this.FolderBrowserDialog = new System.Windows.Forms.FolderBrowserDialog();
            this.OpenDDSFileDialog = new System.Windows.Forms.OpenFileDialog();
            this.SaveYTDFileDialog = new System.Windows.Forms.SaveFileDialog();
            this.menuStrip1.SuspendLayout();
            this.toolStrip1.SuspendLayout();
            this.MainToolbar.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.MainSplitContainer)).BeginInit();
            this.MainSplitContainer.Panel1.SuspendLayout();
            this.MainSplitContainer.Panel2.SuspendLayout();
            this.MainSplitContainer.SuspendLayout();
            this.HeaderPanel.SuspendLayout();
            this.NameFieldPanel.SuspendLayout();
            this.TextureViewPanel.SuspendLayout();
            this.SelTexturePanel.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.SelTexturePictureBox)).BeginInit();
            this.BottomBarPanel.SuspendLayout();
            this.DetailsViewPanel.SuspendLayout();
            this.SuspendLayout();
            // 
            // menuStrip1
            // 
            this.menuStrip1.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {
            this.FileMenu,
            this.EditMenu,
            this.ViewMenu});
            this.menuStrip1.Location = new System.Drawing.Point(0, 0);
            this.menuStrip1.Name = "menuStrip1";
            this.menuStrip1.Size = new System.Drawing.Size(845, 24);
            this.menuStrip1.TabIndex = 0;
            this.menuStrip1.Text = "menuStrip1";
            // 
            // FileMenu
            // 
            this.FileMenu.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] {
            this.FileSaveMenu,
            this.FileSaveAsMenu,
            this.FileSaveTextureAsMenu,
            this.FileSaveAllTexturesMenu});
            this.FileMenu.Name = "FileMenu";
            this.FileMenu.Size = new System.Drawing.Size(37, 20);
            this.FileMenu.Text = "File";
            // 
            // FileSaveMenu
            // 
            this.FileSaveMenu.Image = ((System.Drawing.Image)(resources.GetObject("FileSaveMenu.Image")));
            this.FileSaveMenu.Name = "FileSaveMenu";
            this.FileSaveMenu.ShortcutKeys = ((System.Windows.Forms.Keys)((System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.S)));
            this.FileSaveMenu.Size = new System.Drawing.Size(242, 22);
            this.FileSaveMenu.Text = "Save YTD";
            this.FileSaveMenu.Click += new System.EventHandler(this.FileSaveMenu_Click);
            // 
            // FileSaveAsMenu
            // 
            this.FileSaveAsMenu.Name = "FileSaveAsMenu";
            this.FileSaveAsMenu.Size = new System.Drawing.Size(242, 22);
            this.FileSaveAsMenu.Text = "Save YTD As...";
            this.FileSaveAsMenu.Click += new System.EventHandler(this.FileSaveAsMenu_Click);
            // 
            // FileSaveTextureAsMenu
            // 
            this.FileSaveTextureAsMenu.Name = "FileSaveTextureAsMenu";
            this.FileSaveTextureAsMenu.Size = new System.Drawing.Size(242, 22);
            this.FileSaveTextureAsMenu.Text = "Save Texture As...";
            this.FileSaveTextureAsMenu.Click += new System.EventHandler(this.FileSaveTextureAsMenu_Click);
            // 
            // FileSaveAllTexturesMenu
            // 
            this.FileSaveAllTexturesMenu.Image = ((System.Drawing.Image)(resources.GetObject("FileSaveAllTexturesMenu.Image")));
            this.FileSaveAllTexturesMenu.Name = "FileSaveAllTexturesMenu";
            this.FileSaveAllTexturesMenu.ShortcutKeys = ((System.Windows.Forms.Keys)(((System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Shift) 
            | System.Windows.Forms.Keys.S)));
            this.FileSaveAllTexturesMenu.Size = new System.Drawing.Size(242, 22);
            this.FileSaveAllTexturesMenu.Text = "Save All Textures...";
            this.FileSaveAllTexturesMenu.Click += new System.EventHandler(this.FileSaveAllTexturesMenu_Click);
            // 
            // EditMenu
            // 
            this.EditMenu.Enabled = false;
            this.EditMenu.Name = "EditMenu";
            this.EditMenu.Visible = false;
            this.EditMenu.Size = new System.Drawing.Size(39, 20);
            this.EditMenu.Text = "Edit";
            // 
            // ViewMenu
            // 
            this.ViewMenu.Enabled = false;
            this.ViewMenu.Name = "ViewMenu";
            this.ViewMenu.Visible = false;
            this.ViewMenu.Size = new System.Drawing.Size(44, 20);
            this.ViewMenu.Text = "View";
            // 
            // toolStrip1
            // 
            this.toolStrip1.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {
            this.NewButton,
            this.OpenButton,
            this.SaveButton,
            this.ToolbarSeparator,
            this.AddTextureButton,
            this.RemoveTextureButton,
            this.ReplaceTextureButton});
            this.toolStrip1.Location = new System.Drawing.Point(0, 24);
            this.toolStrip1.Name = "toolStrip1";
            this.toolStrip1.Size = new System.Drawing.Size(845, 25);
            this.toolStrip1.TabIndex = 1;
            this.toolStrip1.Text = "toolStrip1";
            // 
            // NewButton
            // 
            this.NewButton.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
            this.NewButton.Enabled = false;
            this.NewButton.Image = ((System.Drawing.Image)(resources.GetObject("NewButton.Image")));
            this.NewButton.ImageTransparentColor = System.Drawing.Color.Magenta;
            this.NewButton.Name = "NewButton";
            this.NewButton.Visible = false;
            this.NewButton.Size = new System.Drawing.Size(32, 22);
            this.NewButton.Text = "New YTD...";
            // 
            // OpenButton
            // 
            this.OpenButton.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
            this.OpenButton.Enabled = false;
            this.OpenButton.Image = ((System.Drawing.Image)(resources.GetObject("OpenButton.Image")));
            this.OpenButton.ImageTransparentColor = System.Drawing.Color.Magenta;
            this.OpenButton.Name = "OpenButton";
            this.OpenButton.Visible = false;
            this.OpenButton.Size = new System.Drawing.Size(32, 22);
            this.OpenButton.Text = "Open YTD...";
            // 
            // SaveButton
            // 
            this.SaveButton.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
            this.SaveButton.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] {
            this.ToolbarSaveMenu,
            this.ToolbarSaveAsMenu,
            this.ToolbarSaveTextureAsMenu,
            this.ToolbarSaveAllTexturesMenu});
            this.SaveButton.Image = ((System.Drawing.Image)(resources.GetObject("SaveButton.Image")));
            this.SaveButton.ImageTransparentColor = System.Drawing.Color.Magenta;
            this.SaveButton.Name = "SaveButton";
            this.SaveButton.Size = new System.Drawing.Size(32, 22);
            this.SaveButton.Text = "Save YTD...";
            this.SaveButton.ButtonClick += new System.EventHandler(this.SaveButton_ButtonClick);
            // 
            // ToolbarSaveMenu
            // 
            this.ToolbarSaveMenu.Image = ((System.Drawing.Image)(resources.GetObject("ToolbarSaveMenu.Image")));
            this.ToolbarSaveMenu.Name = "ToolbarSaveMenu";
            this.ToolbarSaveMenu.Size = new System.Drawing.Size(170, 22);
            this.ToolbarSaveMenu.Text = "Save YTD";
            this.ToolbarSaveMenu.Click += new System.EventHandler(this.ToolbarSaveMenu_Click);
            // 
            // ToolbarSaveAsMenu
            // 
            this.ToolbarSaveAsMenu.Name = "ToolbarSaveAsMenu";
            this.ToolbarSaveAsMenu.Size = new System.Drawing.Size(170, 22);
            this.ToolbarSaveAsMenu.Text = "Save YTD As...";
            this.ToolbarSaveAsMenu.Click += new System.EventHandler(this.ToolbarSaveAsMenu_Click);
            // 
            // ToolbarSaveTextureAsMenu
            // 
            this.ToolbarSaveTextureAsMenu.Name = "ToolbarSaveTextureAsMenu";
            this.ToolbarSaveTextureAsMenu.Size = new System.Drawing.Size(170, 22);
            this.ToolbarSaveTextureAsMenu.Text = "Save Texture As...";
            this.ToolbarSaveTextureAsMenu.Click += new System.EventHandler(this.ToolbarSaveTextureAsMenu_Click);
            // 
            // ToolbarSaveAllTexturesMenu
            // 
            this.ToolbarSaveAllTexturesMenu.Image = ((System.Drawing.Image)(resources.GetObject("ToolbarSaveAllTexturesMenu.Image")));
            this.ToolbarSaveAllTexturesMenu.Name = "ToolbarSaveAllTexturesMenu";
            this.ToolbarSaveAllTexturesMenu.Size = new System.Drawing.Size(170, 22);
            this.ToolbarSaveAllTexturesMenu.Text = "Save All Textures...";
            this.ToolbarSaveAllTexturesMenu.Click += new System.EventHandler(this.ToolbarSaveAllTexturesMenu_Click);
            // 
            // ToolbarSeparator
            // 
            this.ToolbarSeparator.Name = "ToolbarSeparator";
            this.ToolbarSeparator.Size = new System.Drawing.Size(6, 25);
            // 
            // AddTextureButton
            // 
            this.AddTextureButton.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
            this.AddTextureButton.Name = "AddTextureButton";
            this.AddTextureButton.Size = new System.Drawing.Size(23, 22);
            this.AddTextureButton.Text = "Add texture...";
            this.AddTextureButton.Click += new System.EventHandler(this.AddTextureButton_Click);
            // 
            // RemoveTextureButton
            // 
            this.RemoveTextureButton.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
            this.RemoveTextureButton.Enabled = false;
            this.RemoveTextureButton.Name = "RemoveTextureButton";
            this.RemoveTextureButton.Size = new System.Drawing.Size(23, 22);
            this.RemoveTextureButton.Text = "Remove texture";
            this.RemoveTextureButton.Click += new System.EventHandler(this.RemoveTextureButton_Click);
            // 
            // ReplaceTextureButton
            // 
            this.ReplaceTextureButton.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
            this.ReplaceTextureButton.Enabled = false;
            this.ReplaceTextureButton.Name = "ReplaceTextureButton";
            this.ReplaceTextureButton.Size = new System.Drawing.Size(23, 22);
            this.ReplaceTextureButton.Text = "Replace texture...";
            this.ReplaceTextureButton.Click += new System.EventHandler(this.ReplaceTextureButton_Click);
            // 
            // MainToolbar
            // 
            this.MainToolbar.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {
            this.StatusLabel});
            this.MainToolbar.Location = new System.Drawing.Point(0, 538);
            this.MainToolbar.Name = "MainToolbar";
            this.MainToolbar.Size = new System.Drawing.Size(845, 22);
            this.MainToolbar.TabIndex = 2;
            this.MainToolbar.Text = "Toolbar";
            // 
            // StatusLabel
            // 
            this.StatusLabel.Name = "StatusLabel";
            this.StatusLabel.Size = new System.Drawing.Size(830, 17);
            this.StatusLabel.Spring = true;
            this.StatusLabel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            // 
            // MainSplitContainer
            // 
            this.MainSplitContainer.Dock = System.Windows.Forms.DockStyle.Fill;
            this.MainSplitContainer.Location = new System.Drawing.Point(0, 49);
            this.MainSplitContainer.Name = "MainSplitContainer";
            // 
            // MainSplitContainer.Panel1
            // 
            this.MainSplitContainer.Panel1.Controls.Add(this.TexturesListView);
            // 
            // MainSplitContainer.Panel2
            // 
            this.MainSplitContainer.Panel2.Controls.Add(this.TextureViewPanel);
            this.MainSplitContainer.Panel2.Controls.Add(this.DetailsViewPanel);
            this.MainSplitContainer.Panel2.Controls.Add(this.HeaderPanel);
            this.MainSplitContainer.Size = new System.Drawing.Size(845, 489);
            this.MainSplitContainer.SplitterDistance = 257;
            this.MainSplitContainer.TabIndex = 3;
            // 
            // TexturesListView
            // 
            this.TexturesListView.AllowDrop = true;
            this.TexturesListView.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] {
            this.TextureNameColumnHeader,
            this.TextureSizeColumnHeader});
            this.TexturesListView.FullRowSelect = true;
            this.TexturesListView.HideSelection = false;
            this.TexturesListView.BorderStyle = System.Windows.Forms.BorderStyle.None;
            this.TexturesListView.Dock = System.Windows.Forms.DockStyle.Fill;
            this.TexturesListView.Location = new System.Drawing.Point(0, 0);
            this.TexturesListView.Name = "TexturesListView";
            this.TexturesListView.ShowItemToolTips = true;
            this.TexturesListView.Size = new System.Drawing.Size(257, 489);
            this.TexturesListView.TabIndex = 0;
            this.TexturesListView.UseCompatibleStateImageBehavior = false;
            this.TexturesListView.View = System.Windows.Forms.View.Details;
            this.TexturesListView.SelectedIndexChanged += new System.EventHandler(this.TexturesListView_SelectedIndexChanged);
            this.TexturesListView.DragDrop += new System.Windows.Forms.DragEventHandler(this.TexturesListView_DragDrop);
            this.TexturesListView.DragEnter += new System.Windows.Forms.DragEventHandler(this.TexturesListView_DragEnter);
            // 
            // TextureNameColumnHeader
            // 
            this.TextureNameColumnHeader.Text = "Name";
            this.TextureNameColumnHeader.Width = 153;
            // 
            // TextureSizeColumnHeader
            // 
            this.TextureSizeColumnHeader.Text = "Size";
            this.TextureSizeColumnHeader.Width = 72;
            // 
            // HeaderPanel
            // 
            this.HeaderPanel.Controls.Add(this.NameLabel);
            this.HeaderPanel.Controls.Add(this.NameFieldPanel);
            this.HeaderPanel.Dock = System.Windows.Forms.DockStyle.Top;
            this.HeaderPanel.Name = "HeaderPanel";
            this.HeaderPanel.Size = new System.Drawing.Size(584, 24);
            // 
            // NameLabel
            // 
            this.NameLabel.AutoSize = true;
            this.NameLabel.Name = "NameLabel";
            this.NameLabel.Size = new System.Drawing.Size(38, 13);
            this.NameLabel.TabIndex = 0;
            this.NameLabel.Text = "Name";
            // 
            // NameFieldPanel
            // 
            this.NameFieldPanel.Controls.Add(this.SelTextureNameTextBox);
            this.NameFieldPanel.Name = "NameFieldPanel";
            this.NameFieldPanel.Size = new System.Drawing.Size(260, 20);
            // 
            // SelTextureNameTextBox
            // 
            this.SelTextureNameTextBox.BorderStyle = System.Windows.Forms.BorderStyle.None;
            this.SelTextureNameTextBox.Name = "SelTextureNameTextBox";
            this.SelTextureNameTextBox.Size = new System.Drawing.Size(250, 13);
            this.SelTextureNameTextBox.TabIndex = 0;
            this.SelTextureNameTextBox.TextChanged += new System.EventHandler(this.SelTextureNameTextBox_TextChanged);
            // 
            // TextureViewPanel
            // 
            this.TextureViewPanel.Controls.Add(this.SelTexturePanel);
            this.TextureViewPanel.Controls.Add(this.BottomBarPanel);
            this.TextureViewPanel.Dock = System.Windows.Forms.DockStyle.Fill;
            this.TextureViewPanel.Name = "TextureViewPanel";
            this.TextureViewPanel.Size = new System.Drawing.Size(584, 465);
            // 
            // SelTexturePanel
            // 
            this.SelTexturePanel.AutoScroll = true;
            this.SelTexturePanel.Controls.Add(this.SelTexturePictureBox);
            this.SelTexturePanel.Dock = System.Windows.Forms.DockStyle.Fill;
            this.SelTexturePanel.Name = "SelTexturePanel";
            this.SelTexturePanel.Size = new System.Drawing.Size(584, 429);
            this.SelTexturePanel.TabIndex = 0;
            // 
            // SelTexturePictureBox
            // 
            this.SelTexturePictureBox.BackColor = System.Drawing.Color.Transparent;
            this.SelTexturePictureBox.Location = new System.Drawing.Point(0, 0);
            this.SelTexturePictureBox.Name = "SelTexturePictureBox";
            this.SelTexturePictureBox.Size = new System.Drawing.Size(133, 96);
            this.SelTexturePictureBox.SizeMode = System.Windows.Forms.PictureBoxSizeMode.AutoSize;
            this.SelTexturePictureBox.TabIndex = 45;
            this.SelTexturePictureBox.TabStop = false;
            // 
            // BottomBarPanel
            // 
            this.BottomBarPanel.Controls.Add(this.MipLabel);
            this.BottomBarPanel.Controls.Add(this.SelTextureMipCombo);
            this.BottomBarPanel.Controls.Add(this.ZoomLabel);
            this.BottomBarPanel.Controls.Add(this.SelTextureZoomCombo);
            this.BottomBarPanel.Dock = System.Windows.Forms.DockStyle.Bottom;
            this.BottomBarPanel.Name = "BottomBarPanel";
            this.BottomBarPanel.Size = new System.Drawing.Size(584, 36);
            // 
            // MipLabel
            // 
            this.MipLabel.AutoSize = true;
            this.MipLabel.Name = "MipLabel";
            this.MipLabel.Size = new System.Drawing.Size(38, 13);
            this.MipLabel.TabIndex = 0;
            this.MipLabel.Text = "Mip";
            // 
            // SelTextureMipCombo
            // 
            this.SelTextureMipCombo.FormattingEnabled = true;
            this.SelTextureMipCombo.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.SelTextureMipCombo.SelectedIndexChanged += new System.EventHandler(this.SelTextureMipCombo_SelectedIndexChanged);
            this.SelTextureMipCombo.Name = "SelTextureMipCombo";
            this.SelTextureMipCombo.Size = new System.Drawing.Size(140, 21);
            this.SelTextureMipCombo.TabIndex = 1;
            // 
            // ZoomLabel
            // 
            this.ZoomLabel.AutoSize = true;
            this.ZoomLabel.Name = "ZoomLabel";
            this.ZoomLabel.Size = new System.Drawing.Size(38, 13);
            this.ZoomLabel.TabIndex = 2;
            this.ZoomLabel.Text = "Zoom";
            // 
            // SelTextureZoomCombo
            // 
            this.SelTextureZoomCombo.FormattingEnabled = true;
            this.SelTextureZoomCombo.Items.AddRange(new object[] {
            "Fill",
            "100%",
            "200%"});
            this.SelTextureZoomCombo.Text = "Fill";
            this.SelTextureZoomCombo.TextChanged += new System.EventHandler(this.SelTextureZoomCombo_TextChanged);
            this.SelTextureZoomCombo.Name = "SelTextureZoomCombo";
            this.SelTextureZoomCombo.Size = new System.Drawing.Size(80, 21);
            this.SelTextureZoomCombo.TabIndex = 3;
            // 
            // DetailsViewPanel
            // 
            this.DetailsViewPanel.Controls.Add(this.DetailsPropertyGrid);
            this.DetailsViewPanel.Dock = System.Windows.Forms.DockStyle.Fill;
            this.DetailsViewPanel.Visible = false;
            this.DetailsViewPanel.Name = "DetailsViewPanel";
            this.DetailsViewPanel.Size = new System.Drawing.Size(584, 465);
            // 
            // DetailsPropertyGrid
            // 
            this.DetailsPropertyGrid.Dock = System.Windows.Forms.DockStyle.Fill;
            this.DetailsPropertyGrid.HelpVisible = false;
            this.DetailsPropertyGrid.Name = "DetailsPropertyGrid";
            this.DetailsPropertyGrid.Size = new System.Drawing.Size(584, 465);
            this.DetailsPropertyGrid.TabIndex = 0;
            // 
            // SaveDDSFileDialog
            // 
            this.SaveDDSFileDialog.Filter = "DDS files|*.dds|All files|*.*";
            //
            // OpenDDSFileDialog
            //
            this.OpenDDSFileDialog.Filter = "Image Files|*.dds;*.png;*.jpg;*.jpeg;*.bmp;*.tga;*.gif;*.tiff|DDS Files|*.dds|PNG Files|*.png|JPEG Files|*.jpg;*.jpeg|All Files|*.*";
            this.OpenDDSFileDialog.Multiselect = true;
            // 
            // SaveYTDFileDialog
            // 
            this.SaveYTDFileDialog.Filter = "YTD files|*.ytd|All files|*.*";
            // 
            // YtdForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(845, 560);
            this.Controls.Add(this.MainSplitContainer);
            this.Controls.Add(this.MainToolbar);
            this.Controls.Add(this.toolStrip1);
            this.Controls.Add(this.menuStrip1);
            this.Icon = ((System.Drawing.Icon)(resources.GetObject("$this.Icon")));
            this.MainMenuStrip = this.menuStrip1;
            this.Name = "YtdForm";
            this.Text = "Texture Dictionary - CodeWalker by dexyfex";
            this.menuStrip1.ResumeLayout(false);
            this.menuStrip1.PerformLayout();
            this.toolStrip1.ResumeLayout(false);
            this.toolStrip1.PerformLayout();
            this.MainToolbar.ResumeLayout(false);
            this.MainToolbar.PerformLayout();
            this.MainSplitContainer.Panel1.ResumeLayout(false);
            this.MainSplitContainer.Panel2.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)(this.MainSplitContainer)).EndInit();
            this.MainSplitContainer.ResumeLayout(false);
            this.HeaderPanel.ResumeLayout(false);
            this.HeaderPanel.PerformLayout();
            this.NameFieldPanel.ResumeLayout(false);
            this.NameFieldPanel.PerformLayout();
            this.TextureViewPanel.ResumeLayout(false);
            this.SelTexturePanel.ResumeLayout(false);
            this.SelTexturePanel.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.SelTexturePictureBox)).EndInit();
            this.BottomBarPanel.ResumeLayout(false);
            this.BottomBarPanel.PerformLayout();
            this.DetailsViewPanel.ResumeLayout(false);
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.MenuStrip menuStrip1;
        private System.Windows.Forms.ToolStripMenuItem FileMenu;
        private System.Windows.Forms.ToolStripMenuItem EditMenu;
        private System.Windows.Forms.ToolStripMenuItem ViewMenu;
        private System.Windows.Forms.ToolStrip toolStrip1;
        private System.Windows.Forms.ToolStripSplitButton NewButton;
        private System.Windows.Forms.ToolStripSplitButton OpenButton;
        private System.Windows.Forms.ToolStripSplitButton SaveButton;
        private System.Windows.Forms.StatusStrip MainToolbar;
        private System.Windows.Forms.ToolStripStatusLabel StatusLabel;
        private System.Windows.Forms.SplitContainer MainSplitContainer;
        private System.Windows.Forms.Panel HeaderPanel;
        private System.Windows.Forms.Label NameLabel;
        private System.Windows.Forms.Panel NameFieldPanel;
        private System.Windows.Forms.TextBox SelTextureNameTextBox;
        private System.Windows.Forms.Panel TextureViewPanel;
        private System.Windows.Forms.Panel BottomBarPanel;
        private System.Windows.Forms.Label MipLabel;
        private System.Windows.Forms.ComboBox SelTextureMipCombo;
        private System.Windows.Forms.PictureBox SelTexturePictureBox;
        private System.Windows.Forms.Panel DetailsViewPanel;
        private WinForms.PropertyGridFix DetailsPropertyGrid;
        private CodeWalker.WinForms.Themes.ThemeListView TexturesListView;
        private System.Windows.Forms.ColumnHeader TextureNameColumnHeader;
        private System.Windows.Forms.ColumnHeader TextureSizeColumnHeader;
        private System.Windows.Forms.Panel SelTexturePanel;
        private System.Windows.Forms.Label ZoomLabel;
        private System.Windows.Forms.ComboBox SelTextureZoomCombo;
        private System.Windows.Forms.ToolStripMenuItem FileSaveAllTexturesMenu;
        private System.Windows.Forms.SaveFileDialog SaveDDSFileDialog;
        private System.Windows.Forms.FolderBrowserDialog FolderBrowserDialog;
        private System.Windows.Forms.ToolStripMenuItem FileSaveMenu;
        private System.Windows.Forms.ToolStripMenuItem ToolbarSaveMenu;
        private System.Windows.Forms.ToolStripMenuItem ToolbarSaveAllTexturesMenu;
        private System.Windows.Forms.ToolStripButton ReplaceTextureButton;
        private System.Windows.Forms.ToolStripButton RemoveTextureButton;
        private System.Windows.Forms.ToolStripButton AddTextureButton;
        private System.Windows.Forms.OpenFileDialog OpenDDSFileDialog;
        private System.Windows.Forms.ToolStripMenuItem FileSaveAsMenu;
        private System.Windows.Forms.ToolStripMenuItem FileSaveTextureAsMenu;
        private System.Windows.Forms.ToolStripMenuItem ToolbarSaveAsMenu;
        private System.Windows.Forms.ToolStripMenuItem ToolbarSaveTextureAsMenu;
        private System.Windows.Forms.SaveFileDialog SaveYTDFileDialog;
        private System.Windows.Forms.ToolStripSeparator ToolbarSeparator;
    }
}