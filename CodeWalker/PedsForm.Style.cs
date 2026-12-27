using CodeWalker.WinForms.Themes;

namespace CodeWalker
{
    //the look of the ped viewer
    public partial class PedsForm
    {
        private void ApplyPedsStyle(Theme theme)
        {
            ViewPanelStyle.Apply(this, theme, ToolsPanel, ToolsPanelShowButton, StatusStrip);
        }
    }
}
