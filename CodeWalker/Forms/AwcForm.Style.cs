using CodeWalker.WinForms.Themes;
using System;
using System.Drawing;
using System.Windows.Forms;

namespace CodeWalker.Forms
{
    //the look of the audio player: the track list above the transport controls
    public partial class AwcForm
    {
        private void ApplyViewerStyle(Theme theme)
        {
            ThemeStyle.Apply(this, theme);
            contextMenuStrip.Renderer = theme.ToolStripRenderer ?? contextMenuStrip.Renderer;
            //the transport controls are anchored within the page's padding: losing it would push them past the edge
            var padding = PlayerTabPage.Padding;
            ViewerStyle.Tabs(MainTabControl);
            PlayerTabPage.Padding = padding;
            ViewerStyle.Fill(DetailsPropertyGrid);
            LabelInfo.ForeColor = theme.TextDim;
            LabelTime.ForeColor = theme.TextDim;

            ViewerStyle.List((ThemeListView)PlayListView, theme, '\uE8D6');
            var widths = new[] { 0, 110, 80, 80 };
            for (var i = 1; i < widths.Length; i++)
            {
                PlayListView.Columns[i].Width = LogicalToDeviceUnits(widths[i]);
            }
            var rest = PlayListView.Columns[1].Width + PlayListView.Columns[2].Width + PlayListView.Columns[3].Width;
            var name = PlayerTabPage.ClientSize.Width - rest - SystemInformation.VerticalScrollBarWidth;
            PlaylistNameHeader.Width = Math.Max(name, LogicalToDeviceUnits(150));
            //not docked: a padding for the controls below would move them, they are anchored inside it
            PlayListView.BorderStyle = BorderStyle.None;
            PlayListView.Bounds = new Rectangle(0, 0, PlayerTabPage.ClientSize.Width, LabelInfo.Top - LogicalToDeviceUnits(4));
        }
    }
}
