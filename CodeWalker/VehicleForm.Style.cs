using CodeWalker.WinForms.Themes;

namespace CodeWalker
{
    //the look of the vehicle viewer
    public partial class VehicleForm
    {
        private void ApplyVehicleStyle(Theme theme)
        {
            ViewPanelStyle.Apply(this, theme, ToolsPanel, ToolsPanelShowButton, StatusStrip);
        }
    }
}
