using System;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CodeWalker.WinForms.Themes
{
    public static class ThemeNative
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        public static extern int SetWindowTheme(IntPtr hwnd, string? app, string? id);
        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wparam, IntPtr lparam);
        [DllImport("gdi32.dll")]
        public static extern int SetTextColor(IntPtr hdc, int color);

        //Windows 11: small round corners and a border of this colour on a popup window, or the defaults back for null.
        //false where DWM does not know the attributes (Windows 10), the popup then stays square
        public static bool RoundPopup(IntPtr hwnd, Color? border)
        {
            int corner = border.HasValue ? 3 : 0; //DWMWCP_ROUNDSMALL, DWMWCP_DEFAULT
            int colour = border.HasValue ? ColorTranslator.ToWin32(border.Value) : -1; //DWMWA_COLOR_DEFAULT
            if (DwmSetWindowAttribute(hwnd, 33, ref corner, 4) != 0) { return false; } //DWMWA_WINDOW_CORNER_PREFERENCE
            DwmSetWindowAttribute(hwnd, 34, ref colour, 4); //DWMWA_BORDER_COLOR
            return true;
        }

        //the last theme applied to each control, for when its handle is (re)created
        private static readonly ConditionalWeakTable<Control, Theme> Applied = new ConditionalWeakTable<Control, Theme>();

        public static void Apply(Control c, Theme theme)
        {
            if (c == null) return;
            if (!Applied.TryGetValue(c, out _))
            {
                c.HandleCreated += (s, e) => ApplyNow((Control)s!);
            }
            Applied.AddOrUpdate(c, theme);
            if (c.IsHandleCreated) ApplyNow(c);
        }

        private static void ApplyNow(Control c)
        {
            var dark = Applied.TryGetValue(c, out var theme) && (theme is DarkTheme);
            try
            {
                if (c is Form)
                {
                    int v = dark ? 1 : 0;
                    if (DwmSetWindowAttribute(c.Handle, 20, ref v, 4) != 0)
                    {
                        DwmSetWindowAttribute(c.Handle, 19, ref v, 4);
                    }
                    if (((Form)c).AutoScroll) SetWindowTheme(c.Handle, dark ? "DarkMode_Explorer" : "Explorer", null);
                }
                else if (c is ComboBox)
                {
                    SetWindowTheme(c.Handle, dark ? "DarkMode_CFD" : "CFD", null);
                }
                else
                {
                    SetWindowTheme(c.Handle, dark ? "DarkMode_Explorer" : "Explorer", null);
                }
            }
            catch
            {
            }
        }
    }
}
