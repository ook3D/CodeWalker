using CodeWalker.WinForms.Themes;
using FastColoredTextBoxNS;
using System.Drawing;
using System.Windows.Forms;

namespace CodeWalker.Forms
{
    //the look of the shader viewer
    public partial class FxcForm
    {
        private void ApplyViewerStyle(Theme theme)
        {
            ThemeStyle.Apply(this, theme);
            ViewerStyle.StatusBar(statusStrip1, theme);
            ViewerStyle.Tabs(MainTabControl);
            ViewerStyle.Fill(MainTabControl);
            ViewerStyle.Fill(splitContainer1);
            ViewerStyle.Fill(splitContainer2);
            ViewerStyle.Fill(DetailsPropertyGrid);

            var lists = new[] { (List: (ThemeListView)ShadersListView, Column: ShadersNameColumn, Split: splitContainer1), (List: (ThemeListView)TechniquesListView, Column: TechniquesNameColumn, Split: splitContainer2) };
            foreach (var (list, column, split) in lists)
            {
                ViewerStyle.List(list, theme, '\uE943');
                column.Width = split.SplitterDistance - SystemInformation.VerticalScrollBarWidth;
            }
            foreach (var box in new FastColoredTextBox[] { ShaderTextBox, TechniqueTextBox })
            {
                ViewerStyle.Fill(box);
                //the panels are disabled until something is selected: the native wash is light
                box.DisabledColor = (theme is DarkTheme) ? Color.FromArgb(100, theme.RowBack) : Color.FromArgb(100, 180, 180, 180);
            }
        }
    }
}
