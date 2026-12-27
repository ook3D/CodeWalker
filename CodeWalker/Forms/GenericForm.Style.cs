using CodeWalker.WinForms.Themes;

namespace CodeWalker.Forms
{
    //the look of the file inspector
    public partial class GenericForm
    {
        private void ApplyViewerStyle(Theme theme)
        {
            ThemeStyle.Apply(this, theme);
        }
    }
}
