namespace CodeWalker.Utils
{
    //the theme, and the captions and buttons pulled up under the palette
    public partial class ColourPickerForm
    {
        private void ApplyPickerStyle()
        {
            SuspendLayout();
            AppTheme.Apply(this);

            Picker.Height = Picker.ArrangeCaptions() + LogicalToDeviceUnits(2);
            ButtonOk.Top = ButtonCancel.Top = Picker.Bottom + LogicalToDeviceUnits(4);
            ClientSize = new System.Drawing.Size(ClientSize.Width, ButtonOk.Bottom + LogicalToDeviceUnits(9));
            ResumeLayout(true);
        }
    }
}
