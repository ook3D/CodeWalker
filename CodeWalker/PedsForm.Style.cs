using CodeWalker.WinForms.Themes;
using System.Windows.Forms;

namespace CodeWalker
{
    //the look of the ped viewer
    public partial class PedsForm
    {
        private void ApplyPedsStyle(Theme theme)
        {
            ViewPanelStyle.Apply(this, theme, ToolsPanel, ToolsPanelShowButton, StatusStrip);
            if (theme is DarkTheme)
            {
                ViewPanelStyle.LayOutTools(ToolsPanel, ToolsTabControl, ToolsDragPanel, new Control[] { ToolsPanelHideButton }, new Control[0]);
                ViewPanelStyle.Round(ConsolePanel, theme, ThemeShapes.PanelRadius);
            }
        }
    }
}
