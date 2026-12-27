using CodeWalker.WinForms.Themes;
using System.Drawing;
using System.Windows.Forms;

namespace CodeWalker.Project
{
    //the look of the project window: menu, toolbar and glyphs, sized as in the explorer
    public partial class ProjectForm
    {
        private void ApplyProjectStyle(CodeWalker.WinForms.Themes.Theme theme)
        {
            SuspendLayout();
            ThemeStyle.Apply(this, theme);

            MainMenu.AutoSize = false;
            MainMenu.Height = LogicalToDeviceUnits(29);
            MainMenu.Padding = new Padding(LogicalToDeviceUnits(4), LogicalToDeviceUnits(2), LogicalToDeviceUnits(6), LogicalToDeviceUnits(2));
            MainToolbar.AutoSize = false;
            MainToolbar.Height = LogicalToDeviceUnits(40);
            MainToolbar.Padding = new Padding(LogicalToDeviceUnits(6), 0, LogicalToDeviceUnits(6), 0);
            MainToolbar.GripStyle = ToolStripGripStyle.Hidden;

            var glyphSize = LogicalToDeviceUnits(16);
            var buttons = new (ToolStripItem Button, int Width, char Glyph, Color Color)[]
            {
                (ToolbarNewButton, 44, '\uE710', theme.IconAdd),
                (ToolbarOpenButton, 44, '\uE8E5', theme.IconFolder),
                (ToolbarSaveButton, 30, '\uE74E', theme.MenuText),
                (ToolbarSaveAllButton, 30, '\uEA35', theme.MenuText), //save copy
            };
            foreach (var (button, width, glyph, color) in buttons)
            {
                button.AutoSize = false;
                button.Size = new Size(LogicalToDeviceUnits(width), LogicalToDeviceUnits(28));
                button.Margin = Padding.Empty;
                button.ImageScaling = ToolStripItemImageScaling.None;
                button.Image = FileGlyphs.Glyph(glyph, glyphSize, color);
            }
            ToolbarNewButton.DropDownButtonWidth = LogicalToDeviceUnits(14);
            ToolbarOpenButton.DropDownButtonWidth = LogicalToDeviceUnits(14);
            toolStripSeparator5.AutoSize = false;
            toolStripSeparator5.Size = new Size(LogicalToDeviceUnits(13), LogicalToDeviceUnits(24));
            ResumeLayout(true);
        }
    }
}
