using CodeWalker.WinForms.Themes;
using System.Drawing;
using System.Windows.Forms;

namespace CodeWalker.Forms
{
    //the look of the vehicle record viewer: the list above a bar with the buttons
    public partial class YvrForm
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
            ViewerStyle.List(MainListView, theme, '\uE804');
            var widths = new[] { 120, 90, 90, 70, 80, 80, 80, 76, 76, 76, 76, 76, 76, 90, 84, 92, 84 };
            for (var i = 0; i < widths.Length; i++)
            {
                MainListView.Columns[i].Width = LogicalToDeviceUnits(widths[i]);
            }
            ViewerStyle.Fill(MainListView);
        }
    }
}
