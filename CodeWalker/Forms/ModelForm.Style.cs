using CodeWalker.WinForms.Themes;
using System;
using System.Drawing;
using System.Windows.Forms;

namespace CodeWalker.Forms
{
    //the look of the model viewer: a flat tools panel over the 3D view, whose own colour is left alone
    public partial class ModelForm
    {
        private void ApplyModelStyle(Theme theme)
        {
            SuspendLayout();
            var dark = theme is DarkTheme;
            if (dark) ToolsPanelShowButton.KeepColours(); //it floats on the 3D view, so has no surround to blend into

            ThemeStyle.Apply(this, theme); //before the trees are filled

            ToolsPanel.BackColor = theme.BarBack;
            ToolsDragPanel.BackColor = theme.BarBack;
            MainToolbarPanel.BackColor = theme.BarBack;
            if (dark)
            {
                ToolsPanelShowButton.FlatStyle = FlatStyle.Flat;
                ToolsPanelShowButton.FlatAppearance.BorderColor = theme.FieldBorder;
                ToolsPanelShowButton.BackColor = theme.BarBack;
                ToolsPanelShowButton.ForeColor = theme.Fore;
            }

            StyleModelToolbar(theme);

            ViewerStyle.StatusBar(StatusStrip, theme);

            KeepBottomChecksOnPage();

            StyleModelTree(ModelsTreeView);
            StyleModelTree(TexturesTreeView);
            ResumeLayout(true);
        }

        //the designer puts these two just past the bottom of their page
        private void KeepBottomChecksOnPage()
        {
            var designTop = StatusBarCheckBox.Top;
            OptionsRenderTabPage.Layout += (s, e) =>
            {
                var top = Math.Min(designTop, OptionsRenderTabPage.ClientSize.Height - StatusBarCheckBox.Height);
                StatusBarCheckBox.Top = top;
                ErrorConsoleCheckBox.Top = top;
            };
        }

        private void StyleModelToolbar(Theme theme)
        {
            var height = LogicalToDeviceUnits(30);
            MainToolbarPanel.Height = height;
            MainToolbar.AutoSize = false;
            MainToolbar.Height = height;
            MainToolbar.Padding = Padding.Empty;
            ToolsPanelHideButton.SetBounds(ToolsPanelHideButton.Left, MainToolbarPanel.Top + LogicalToDeviceUnits(1), ToolsPanelHideButton.Width, LogicalToDeviceUnits(28));

            var glyphSize = LogicalToDeviceUnits(16);
            var buttons = new (ToolStripItem Button, int Width, char Glyph)[]
            {
                (ToolbarMaterialEditorButton, 28, '\uE790'), //palette
                (ToolbarTextureEditorButton, 28, '\uEB9F'), //picture
                (ToolbarLightEditorButton, 28, '\uEA80'), //bulb
                (ToolbarMoveButton, 28, '\uE7C2'),
                (ToolbarRotateButton, 28, '\uE7AD'),
                (ToolbarScaleButton, 28, '\uE740'),
                (SaveButton, 42, '\uE74E'),
            };
            foreach (var (button, width, glyph) in buttons)
            {
                button.AutoSize = false;
                button.Size = new Size(LogicalToDeviceUnits(width), LogicalToDeviceUnits(28));
                button.Margin = Padding.Empty;
                SetGlyph(button, FileGlyphs.Glyph(glyph, glyphSize, theme.Icon));
            }
            SaveButton.DropDownButtonWidth = LogicalToDeviceUnits(14);
            SetGlyph(SaveMenuButton, FileGlyphs.Glyph('\uE74E', glyphSize, theme.Icon));
            foreach (var separator in new[] { toolStripSeparator1, toolStripSeparator2 })
            {
                separator.AutoSize = false;
                separator.Size = new Size(LogicalToDeviceUnits(9), LogicalToDeviceUnits(24));
            }
        }

        private static void SetGlyph(ToolStripItem item, Image glyph)
        {
            item.ImageTransparentColor = Color.Empty; //otherwise the cached glyph would be rewritten
            item.ImageScaling = ToolStripItemImageScaling.None;
            item.Image = glyph;
        }

        private void StyleModelTree(TreeView tree)
        {
            tree.BorderStyle = BorderStyle.None;
            tree.ItemHeight = LogicalToDeviceUnits(25);
        }
    }
}
