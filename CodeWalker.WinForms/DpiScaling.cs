using System.Drawing;
using System.Windows.Forms;

namespace CodeWalker
{
    public static class DpiScaling
    {
        //for layout built by hand in 96 DPI pixels, which the form's autoscaling never sees.
        //Call once, on a tree that hasn't been autoscaled already.
        public static void ScaleFromLogicalUnits(this Control control)
        {
            var scale = control.DeviceDpi / 96.0f;
            control.Scale(new SizeF(scale, scale));
        }
    }
}
