using CodeWalker.WinForms.Themes;
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace CodeWalker
{
    //the look of the world view: tools panel, toolbar and the panels over the 3D view
    public partial class WorldForm
    {
        private void ApplyWorldStyle(Theme theme)
        {
            //these have a white of their own, which would count as chosen on purpose
            SelectionNameTextBox.BackColor = SystemColors.Window;
            SelectedMarkerPanel.BackColor = SystemColors.Window;
            SelectedMarkerNameTextBox.BackColor = SystemColors.Window;
            SelectedMarkerPositionTextBox.BackColor = SystemColors.Window;

            ViewPanelStyle.Apply(this, theme, ToolsPanel, ToolsPanelShowButton, StatusStrip);
            ThemeStyle.Apply(ToolsMenu, theme); //not assigned to a control

            SelectedMarkerPanel.BorderStyle = BorderStyle.None;
            if (theme is not DarkTheme)
            {
                SelectedMarkerPanel.Paint += (s, e) =>
                {
                    using var pen = new Pen(theme.HeaderLine);
                    e.Graphics.DrawRectangle(pen, 0, 0, SelectedMarkerPanel.Width - 1, SelectedMarkerPanel.Height - 1);
                };
            }
            SelectedMarkerNameTextBox.ForeColor = theme.Fore;

            //an opaque ground of its own: readable over anything in the 3D view
            SubtitleLabel.BorderStyle = BorderStyle.None;
            SubtitleLabel.Font = new Font("Segoe UI", 9.75f);
            SubtitleLabel.Padding = new Padding(LogicalToDeviceUnits(8), LogicalToDeviceUnits(3), LogicalToDeviceUnits(8), LogicalToDeviceUnits(3));
            SubtitleLabel.BackColor = theme.RowBack;
            SubtitleLabel.ForeColor = theme.Fore;

            StyleToolbar(theme);

            if (theme is DarkTheme)
            {
                ViewPanelStyle.LayOutTools(ToolsPanel, ToolsTabControl, ToolsDragPanel,
                    new Control[] { ToolsButton, AboutButton }, new Control[] { ToolsPanelHideButton, ToolsPanelExpandButton });
                ViewPanelStyle.Round(ToolbarPanel, theme, ThemeShapes.PanelRadius);
                ViewPanelStyle.Round(ConsolePanel, theme, ThemeShapes.PanelRadius);
                ViewPanelStyle.Round(SelectedMarkerPanel, theme, ThemeShapes.ControlRadius);
                ViewPanelStyle.Round(SubtitleLabel, theme, ThemeShapes.ControlRadius);
                CloseHelpersGap();
                LayOutViewChecks();
            }
            LayOutWorldTab();
        }

        //view > world: rows on one pitch, groups a little further apart. The LOD distance controls are never shown
        private void LayOutWorldTab()
        {
            var pitch = LogicalToDeviceUnits(26);
            var groupGap = LogicalToDeviceUnits(10);
            var left = LogicalToDeviceUnits(6);
            var labelLeft = left - LogicalToDeviceUnits(2); //a label draws its text a little inside itself
            var right = WorldMaxLodComboBox.Right;
            var comboLeft = labelLeft + Math.Max(label15.Width, label30.Width) + LogicalToDeviceUnits(4);
            var y = LogicalToDeviceUnits(4);

            void Place(Control control, int x) => control.Location = new Point(x, y + (pitch - control.Height) / 2);
            void Combo(Label label, ComboBox combo)
            {
                Place(label, labelLeft);
                Place(combo, comboLeft);
                combo.Width = right - comboLeft;
                combo.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                y += pitch;
            }
            void Group(params Control[] rows)
            {
                foreach (var control in rows)
                {
                    Place(control, left);
                    y += pitch;
                }
                y += groupGap;
            }

            Combo(label15, WorldMaxLodComboBox);
            Place(label18, labelLeft);
            Place(WorldDetailDistLabel, label18.Right + LogicalToDeviceUnits(4));
            y += pitch;
            WorldDetailDistTrackBar.AutoSize = false;
            WorldDetailDistTrackBar.SetBounds(0, y, right + LogicalToDeviceUnits(4), LogicalToDeviceUnits(32));
            y = WorldDetailDistTrackBar.Bottom + groupGap;

            Group(WorldScriptedYmapsCheckBox, WorldYmapTimeFilterCheckBox, WorldYmapWeatherFilterCheckBox);
            Place(EnableModsCheckBox, left);
            y += pitch;
            Place(EnableFiveMResourcesCheckBox, left);
            y += pitch;
            Place(EnableDlcCheckBox, left);
            y += pitch;
            Combo(label30, DlcLevelComboBox);
            y += groupGap;
            Group(HideNorthYanktonCheckBox, HideCayoPericoCheckBox, InfiniteOceanCheckBox);
            Group(ReloadGameFileCacheButton);
        }

        //the boxes under the view tabs line up with the ones on the World tab
        private void LayOutViewChecks()
        {
            var pitch = LogicalToDeviceUnits(22);
            var y = ViewTabPage.Height - LogicalToDeviceUnits(6) - ShowToolbarCheckBox.Height;
            var boxes = new[] { ShowToolbarCheckBox, ErrorConsoleCheckBox, StatusBarCheckBox };
            foreach (var box in boxes)
            {
                box.Top = y;
                y -= pitch;
            }
            ViewTabControl.Height = StatusBarCheckBox.Top - LogicalToDeviceUnits(4) - ViewTabControl.Top;

            void Align()
            {
                foreach (var box in boxes)
                {
                    box.Left = ViewTabControl.Left + ViewWorldTabPage.Left + LogicalToDeviceUnits(6);
                }
            }
            ViewWorldTabPage.LocationChanged += (s, e) => Align(); //the tab control places its pages late
            Align();
        }

        //options > helpers: the marker depth clip box is never shown, the rows below move up over its place
        private void CloseHelpersGap()
        {
            var top = MarkerDepthClipCheckBox.Top;
            var shift = BoundsStyleComboBox.Top - top;
            foreach (Control control in OptionsHelpersTabPage.Controls)
            {
                if (control.Top > top)
                {
                    control.Top -= shift;
                }
            }
        }

        private void StyleToolbar(Theme theme)
        {
            var glyphSize = LogicalToDeviceUnits(16);
            Bitmap Glyph(char c, Color color) => FileGlyphs.Glyph(c, glyphSize, color);
            Bitmap Drawn(WorldIcon icon) => WorldIcons.Get(icon, glyphSize, theme);

            var images = new (ToolStripItem Item, Bitmap Image)[]
            {
                (ToolbarNewButton, Glyph('\uE710', theme.IconAdd)),
                (ToolbarOpenButton, Glyph('\uE8E5', theme.IconFolder)),
                (ToolbarSaveButton, Glyph('\uE74E', theme.MenuText)),
                (ToolbarSaveAllButton, Glyph('\uEA35', theme.MenuText)), //save copy
                (ToolbarSelectButton, Drawn(WorldIcon.Pointer)),
                (ToolbarMoveButton, Glyph('\uE7C2', theme.Icon)),
                (ToolbarRotateButton, Glyph('\uE7AD', theme.Icon)),
                (ToolbarScaleButton, Drawn(WorldIcon.Scale)),
                (ToolbarTransformSpaceButton, Drawn(WorldIcon.ObjectSpace)),
                (ToolbarObjectSpaceButton, Drawn(WorldIcon.ObjectSpace)),
                (ToolbarWorldSpaceButton, Glyph('\uE774', theme.Icon)), //globe
                (ToolbarSnapButton, Drawn(WorldIcon.SnapGround)),
                (ToolbarSnapToGroundButton, Drawn(WorldIcon.SnapGround)),
                (ToolbarSnapToGridButton, Drawn(WorldIcon.SnapGrid)),
                (ToolbarSnapToGroundGridButton, Drawn(WorldIcon.SnapGroundGrid)),
                (ToolbarUndoButton, Glyph('\uE7A7', theme.Icon)),
                (ToolbarRedoButton, Glyph('\uE7A6', theme.Icon)),
                (ToolbarInfoWindowButton, Glyph('\uE946', theme.Icon)),
                (ToolbarProjectWindowButton, Drawn(WorldIcon.ProjectWindow)),
                (ToolbarAddItemButton, Drawn(WorldIcon.AddEntity)),
                (ToolbarDeleteItemButton, Drawn(WorldIcon.DeleteEntity)),
                (ToolbarCopyButton, Glyph('\uE8C8', theme.Icon)),
                (ToolbarPasteButton, Glyph('\uE77F', theme.Icon)),
                (ToolbarCameraModeButton, Drawn(WorldIcon.Perspective)),
                (ToolbarCameraPerspectiveButton, Drawn(WorldIcon.Perspective)),
                (ToolbarCameraMapViewButton, Drawn(WorldIcon.MapView)),
                (ToolbarCameraOrthographicButton, Drawn(WorldIcon.Orthographic)),
            };
            foreach (var (item, image) in images)
            {
                item.ImageScaling = ToolStripItemImageScaling.None;
                item.Image = image; //the mode buttons later copy the image of the chosen menu item
            }

            //dark: the toolbar sits inside the panel, clear of its rounded edge
            var inset = (theme is DarkTheme) ? LogicalToDeviceUnits(4) : 0;
            Toolbar.AutoSize = false;
            Toolbar.Padding = new Padding(LogicalToDeviceUnits(4) - inset, 0, LogicalToDeviceUnits(4) - inset, 0);
            var width = Toolbar.Padding.Horizontal;
            foreach (ToolStripItem item in Toolbar.Items)
            {
                item.AutoSize = false;
                item.Margin = Padding.Empty;
                if (item is ToolStripSeparator)
                {
                    item.Size = new Size(LogicalToDeviceUnits(9), LogicalToDeviceUnits(24));
                }
                else if (item is ToolStripSplitButton split)
                {
                    split.DropDownButtonWidth = LogicalToDeviceUnits(14);
                    split.Size = new Size(LogicalToDeviceUnits(44), LogicalToDeviceUnits(28));
                }
                else
                {
                    item.Size = new Size(LogicalToDeviceUnits(30), LogicalToDeviceUnits(28));
                }
                width += item.Width;
            }
            Toolbar.Location = new Point(inset, inset);
            Toolbar.Size = new Size(width, LogicalToDeviceUnits(40) - 2 * inset);
            ToolbarPanel.BorderStyle = BorderStyle.None;
            ToolbarPanel.BackColor = theme.BarBack;
            ToolbarPanel.Size = new Size(Toolbar.Width + 2 * inset, Toolbar.Height + 2 * inset);
        }
    }
}
