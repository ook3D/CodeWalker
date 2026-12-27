using CodeWalker.WinForms.Themes;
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
            SelectedMarkerPanel.Paint += (s, e) =>
            {
                using var pen = new Pen(theme.HeaderLine);
                e.Graphics.DrawRectangle(pen, 0, 0, SelectedMarkerPanel.Width - 1, SelectedMarkerPanel.Height - 1);
            };
            SelectedMarkerNameTextBox.ForeColor = theme.Fore;

            //an opaque ground of its own: readable over anything in the 3D view
            SubtitleLabel.BorderStyle = BorderStyle.None;
            SubtitleLabel.Font = new Font("Segoe UI", 9.75f);
            SubtitleLabel.Padding = new Padding(LogicalToDeviceUnits(8), LogicalToDeviceUnits(3), LogicalToDeviceUnits(8), LogicalToDeviceUnits(3));
            SubtitleLabel.BackColor = theme.RowBack;
            SubtitleLabel.ForeColor = theme.Fore;

            StyleToolbar(theme);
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

            Toolbar.AutoSize = false;
            Toolbar.Padding = new Padding(LogicalToDeviceUnits(4), 0, LogicalToDeviceUnits(4), 0);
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
            Toolbar.Location = Point.Empty;
            Toolbar.Size = new Size(width, LogicalToDeviceUnits(40));
            ToolbarPanel.BorderStyle = BorderStyle.None;
            ToolbarPanel.BackColor = theme.BarBack;
            ToolbarPanel.Size = Toolbar.Size;
        }
    }
}
