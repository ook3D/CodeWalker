using System;
using System.Drawing;
using System.Windows.Forms;
using Point = System.Drawing.Point;

namespace CodeWalker
{
    //WindowsDefaultLocation leaves the monitor up to Windows, which can pick one the opener isn't on,
    //and CenterParent only applies to ShowDialog.
    public static class FormPlacement
    {
        public static void ShowOver(this Form form, Form owner)
        {
            form.CentreOn(owner);
            form.Show(owner);
        }

        //call before the form is shown
        public static void CentreOn(this Form form, Control opener)
        {
            form.StartPosition = FormStartPosition.Manual;
            //the size is only final (autoscaled) once loading
            form.Load += (_, _) =>
            {
                var window = opener.TopLevelControl ?? opener;
                form.Location = CentreOver(window.Bounds, form.Size, Screen.FromControl(window).WorkingArea);
            };
        }

        //a window bigger than the working area is aligned to its top left
        public static Point CentreOver(Rectangle opener, Size window, Rectangle workingArea)
        {
            var x = opener.X + (opener.Width - window.Width) / 2;
            var y = opener.Y + (opener.Height - window.Height) / 2;
            x = Math.Max(workingArea.Left, Math.Min(x, workingArea.Right - window.Width));
            y = Math.Max(workingArea.Top, Math.Min(y, workingArea.Bottom - window.Height));
            return new Point(x, y);
        }
    }
}
