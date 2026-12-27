using CodeWalker.WinForms.Themes;

namespace CodeWalker.Forms
{
    //the look of the meta editor
    public partial class MetaForm
    {
        private void ApplyViewerStyle(Theme theme)
        {
            ThemeStyle.Apply(this, theme);
            ViewerStyle.Menu(MainMenu);
            ViewerStyle.FileToolbar(MainToolbar, theme, NewButton, OpenButton, SaveButton);
            ViewerStyle.StatusBar(MainStatusStrip, theme);
            ViewerStyle.Tabs(tabControl1);
            ViewerStyle.Fill(RawPropertyGrid);
        }
    }
}
