using CodeWalker.WinForms.Themes;
using System.Drawing;
using System.Windows.Forms;

namespace CodeWalker.Forms
{
    //the look of the light editor. The colour swatches keep the light's colours
    public partial class ModelLightForm
    {
        private void ApplyLightStyle(Theme theme)
        {
            SuspendLayout();
            ThemeStyle.Apply(this, theme);
            ViewerStyle.Menu(MainMenu);

            var glyphSize = LogicalToDeviceUnits(16);
            var tools = new (ToolStripMenuItem Item, char Glyph)[]
            {
                (MoveMenuItem, '\uE7C2'),
                (RotateMenuItem, '\uE7AD'),
                (ScaleMenuItem, '\uE740'),
            };
            foreach (var (item, glyph) in tools)
            {
                item.ImageScaling = ToolStripItemImageScaling.None;
                item.Image = FileGlyphs.Glyph(glyph, glyphSize, theme.Icon);
            }
            if (theme is DarkTheme) MainMenu.Renderer = new CheckedToolRenderer(theme);

            LightsTreeView.BorderStyle = BorderStyle.None;
            LightsTreeView.ItemHeight = LogicalToDeviceUnits(25);
            StackLightButtons();
            ResumeLayout(true);
        }

        //side by side, "New Light" and "Delete Light" do not fit the list's width
        private void StackLightButtons()
        {
            var extra = LightTablePanel1.Height / 2;
            LightsTreeView.Height -= extra;
            LightTablePanel1.SetBounds(0, LightTablePanel1.Top - extra, 0, extra * 3, BoundsSpecified.Y | BoundsSpecified.Height);
            LightTablePanel1.RowCount = 3;
            LightTablePanel1.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
            LightTablePanel1.SetCellPosition(DuplicateLightButton, new TableLayoutPanelCellPosition(0, 2));
            LightTablePanel1.SetCellPosition(DeleteLightButton, new TableLayoutPanelCellPosition(0, 1));
            LightTablePanel1.SetColumnSpan(NewLightButton, 2);
            LightTablePanel1.SetColumnSpan(DeleteLightButton, 2);
        }

        //the flat menu renderer has no checked look for the tools on the menu row
        private sealed class CheckedToolRenderer : ThemeToolStripRenderer
        {
            private readonly Color Selection;

            public CheckedToolRenderer(Theme theme) : base(theme)
            {
                Selection = theme.Selection;
            }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                if (e.Item is ToolStripMenuItem { Checked: true, Owner: MenuStrip })
                {
                    using var brush = new SolidBrush(Selection);
                    e.Graphics.FillRectangle(brush, new Rectangle(Point.Empty, e.Item.Size));
                    return;
                }
                base.OnRenderMenuItemBackground(e);
            }
        }
    }
}
