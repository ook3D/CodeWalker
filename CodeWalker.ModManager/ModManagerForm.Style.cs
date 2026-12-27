using CodeWalker.WinForms.Themes;
using System.Drawing;
using System.Windows.Forms;

namespace CodeWalker.ModManager
{
    //the manager has no theme setting of its own, so takes the default one
    public partial class ModManagerForm
    {
        private static Theme Theme => CodeWalker.WinForms.Themes.Theme.Get(null);

        private void ApplyManagerStyle(Theme theme)
        {
            SuspendLayout();
            ThemeStyle.Apply(this, theme);
            TopPanel.BackColor = theme.BarBack;
            MainSplitContainer.SplitterWidth = LogicalToDeviceUnits(4);
            MainStatusStrip.AutoSize = false;
            MainStatusStrip.Height = LogicalToDeviceUnits(26);
            MainStatusStrip.SizingGrip = false;
            StatusLabel.ForeColor = theme.TextDim;
            InstalledModsListView.BorderStyle = BorderStyle.None;
            ModFilesListBox.BorderStyle = BorderStyle.FixedSingle;
            foreach (ColumnHeader column in InstalledModsListView.Columns)
            {
                column.Width = LogicalToDeviceUnits(column.Width); //column widths are not autoscaled
            }
            var title = new Font("Segoe UI Semibold", 10F);
            ModNameLabel.Font = title;
            SplashLabel1.Font = title;
            Disposed += (_, _) => title.Dispose();
            ResumeLayout(true);
        }
    }
}
