using CodeWalker.WinForms.Themes;

namespace CodeWalker.Forms
{
    //the look of the XML editor
    public partial class XmlForm
    {
        private void ApplyViewerStyle(Theme theme)
        {
            ThemeStyle.Apply(this, theme);
            ViewerStyle.Menu(MainMenu);
            ViewerStyle.FileToolbar(MainToolbar, theme, NewButton, OpenButton, SaveButton);
            ViewerStyle.StatusBar(MainStatusStrip, theme);
            ViewerStyle.Fill(XmlTextBox);
        }
    }
}
