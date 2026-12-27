using CodeWalker.WinForms.Themes;
using System.Drawing;
using System.Windows.Forms;

namespace CodeWalker
{
    //what the world, ped and vehicle views share: the tools panel floating over the 3D view and the bars around it
    internal static class ViewPanelStyle
    {
        //root first gets the layer, then what it cannot know
        public static void Apply(Form form, Theme theme, Panel tools, Button showTools, StatusStrip status)
        {
            if (theme is DarkTheme)
            {
                //alone on the 3D view: rounded corners would show the form colour around it
                showTools.KeepColours();
                showTools.FlatStyle = FlatStyle.Flat;
                showTools.FlatAppearance.BorderSize = 0;
                showTools.BackColor = theme.HeaderBack;
                showTools.ForeColor = theme.Fore;
                showTools.UseVisualStyleBackColor = false;
            }

            ThemeStyle.Apply(form, theme);

            tools.BackColor = theme.BarBack;

            status.AutoSize = false;
            status.Height = status.LogicalToDeviceUnits(26);
            status.Padding = new Padding(status.LogicalToDeviceUnits(9), 0, status.LogicalToDeviceUnits(9), 0);
            status.SizingGrip = false;
            status.BackColor = theme.BarBack; //or the form's 3D colour comes through
            foreach (ToolStripItem item in status.Items)
            {
                item.ForeColor = theme.TextDim;
            }
        }
    }
}
