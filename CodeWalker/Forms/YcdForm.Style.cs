using CodeWalker.WinForms.Themes;
using System.Windows.Forms;

namespace CodeWalker.Forms
{
    //the look of the clip dictionary inspector
    public partial class YcdForm
    {
        private void ApplyViewerStyle(Theme theme)
        {
            ThemeStyle.Apply(this, theme);
            ViewerStyle.Tabs(MainTabControl);
            ViewerStyle.Fill(MainTabControl);
            ViewerStyle.List(MainListView, theme, '\uE8B2');
            ((GroupedListView)MainListView).GroupTheme = theme;
            columnHeader1.Width = splitContainer1.SplitterDistance - SystemInformation.VerticalScrollBarWidth;
            ViewerStyle.Fill(MainListView);
            ViewerStyle.Fill(MainPropertyGrid);
        }
    }
}
