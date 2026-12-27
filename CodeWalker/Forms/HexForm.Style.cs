using CodeWalker.WinForms.Themes;
using System.Drawing;
using System.Windows.Forms;

namespace CodeWalker.Forms
{
    //the look of the hex viewer: the line size on a bar above the text
    public partial class HexForm
    {
        private void ApplyViewerStyle(Theme theme)
        {
            ThemeStyle.Apply(this, theme);
            var bar = LogicalToDeviceUnits(40);
            BackColor = theme.BarBack;
            Padding = new Padding(0, bar, 0, 0);
            label1.ForeColor = theme.TextDim;
            label1.Location = new Point(LogicalToDeviceUnits(11), (bar - label1.Height) / 2);
            LineSizeDropDown.Width = LogicalToDeviceUnits(64); //wide enough for "Text" beside the arrow
            LineSizeDropDown.Location = new Point(label1.Right + LogicalToDeviceUnits(8), (bar - LineSizeDropDown.Height) / 2);
            ViewerStyle.StatusBar(statusStrip1, theme);
            ViewerStyle.TextArea(HexTextBox, theme);
        }
    }
}
