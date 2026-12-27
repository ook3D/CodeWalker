using CodeWalker.WinForms.Themes;
using System.Drawing;
using System.Windows.Forms;

namespace CodeWalker.Forms
{
    //the look of the waypoint record viewer: the list above a bar with the buttons
    public partial class YwrForm
    {
        private void ApplyViewerStyle(Theme theme)
        {
            ThemeStyle.Apply(this, theme);
            var bar = LogicalToDeviceUnits(40);
            var height = LogicalToDeviceUnits(26);
            BackColor = theme.BarBack;
            Padding = new Padding(0, 0, 0, bar);
            foreach (var button in new[] { CopyClipboardButton, ExportButton, CloseButton })
            {
                button.Bounds = new Rectangle(button.Left, ClientSize.Height - bar + (bar - height) / 2, button.Width, height);
            }
            ViewerStyle.List(MainListView, theme, '\uE707');
            var widths = new[] { 112, 80, 80, 52, 52, 52, 52 };
            for (var i = 0; i < widths.Length; i++)
            {
                MainListView.Columns[i].Width = LogicalToDeviceUnits(widths[i]);
            }
            ViewerStyle.Fill(MainListView);
        }
    }
}
