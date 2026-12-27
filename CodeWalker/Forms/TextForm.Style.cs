using CodeWalker.WinForms.Themes;

namespace CodeWalker.Forms
{
    //the look of the text editor
    public partial class TextForm
    {
        private void ApplyViewerStyle(Theme theme)
        {
            ThemeStyle.Apply(this, theme);
            ViewerStyle.Menu(MainMenu);
            ViewerStyle.FileToolbar(MainToolbar, theme, NewButton, OpenButton, SaveButton);
            ViewerStyle.StatusBar(MainStatusStrip, theme);
            ViewerStyle.Fill(MainTextBox);
        }
    }
}
