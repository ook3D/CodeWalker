using CodeWalker.WinForms.Themes;
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace CodeWalker
{
    //what the world, ped and vehicle views share: the tools panel floating over the 3D view and the bars around it
    internal static class ViewPanelStyle
    {
        //root first gets the layer, then what it cannot know
        public static void Apply(Form form, Theme theme, Panel tools, Button showTools, StatusStrip status)
        {
            if (theme is DarkTheme)
            {
                //alone on the 3D view: the layer's rounded button would show the form colour around it
                showTools.KeepColours();
                showTools.FlatStyle = FlatStyle.Flat;
                showTools.FlatAppearance.BorderSize = 0;
                showTools.BackColor = theme.HeaderBack;
                showTools.ForeColor = theme.Fore;
                showTools.UseVisualStyleBackColor = false;
            }

            ThemeStyle.Apply(form, theme);

            tools.BackColor = theme.BarBack;
            //the panel covers the button that opens it, also when its window is only made on opening
            tools.VisibleChanged += (s, e) =>
            {
                if (tools.Visible)
                {
                    showTools.SendToBack();
                }
            };
            if (theme is DarkTheme)
            {
                Round(tools, theme, ThemeShapes.PanelRadius);
                Round(showTools, theme, ThemeShapes.ControlRadius);
            }

            status.AutoSize = false;
            status.Height = status.LogicalToDeviceUnits(26);
            status.Padding = new Padding(status.LogicalToDeviceUnits(9), 0, status.LogicalToDeviceUnits(9), 0);
            status.SizingGrip = false;
            status.BackColor = theme.BarBack; //or the form's 3D colour comes through
            foreach (ToolStripItem item in status.Items)
            {
                item.ForeColor = theme.TextDim;
            }
        }

        //for what floats over the 3D view: a region cuts with a hard edge, the line just inside it hides the steps
        public static void Round(Control control, Theme theme, int radius)
        {
            void Cut()
            {
                var old = control.Region;
                using (var path = ThemeShapes.Round(new RectangleF(0, 0, control.Width, control.Height), control.LogicalToDeviceUnits(radius)))
                {
                    control.Region = new Region(path);
                }
                old?.Dispose();
                control.Invalidate();
            }
            control.SizeChanged += (s, e) => Cut();
            control.Paint += (s, e) => ThemeShapes.Stroke(e.Graphics, theme.HeaderLine, control.ClientRectangle, control.LogicalToDeviceUnits(radius));
            Cut();
        }

        //one inset for the top buttons and the tab strip, and nothing lying over the border
        public static void LayOutTools(Panel tools, TabControl tabs, Panel drag, Control[] leftButtons, Control[] rightButtons)
        {
            var edge = Math.Max(tools.LogicalToDeviceUnits(4), drag.Width + 1); //room for the drag strip inside the border
            var inset = edge + tools.LogicalToDeviceUnits(2); //the tab strip starts this far in too
            var gap = tools.LogicalToDeviceUnits(6);

            //the panel grows instead of the tabs shrinking, the pages are designed for their width
            var width = tabs.Width + 2 * edge;
            if ((tools.Anchor & AnchorStyles.Right) != 0)
            {
                tools.Left -= width - tools.Width;
            }
            tools.Width = width;

            var x = inset;
            foreach (var button in leftButtons)
            {
                button.Location = new Point(x, inset);
                x = button.Right + gap;
            }
            x = tools.ClientSize.Width - inset;
            foreach (var button in rightButtons)
            {
                button.Location = new Point(x - button.Width, inset);
                x = button.Left - gap;
            }

            var top = inset + tools.Controls.OfType<Button>().Max(b => b.Height) + edge;
            tabs.SetBounds(edge, top, width - 2 * edge, tools.ClientSize.Height - top - edge);

            var radius = tools.LogicalToDeviceUnits(ThemeShapes.PanelRadius);
            var dragLeft = (drag.Left < width / 2) ? 1 : width - 1 - drag.Width;
            drag.SetBounds(dragLeft, radius, drag.Width, tools.ClientSize.Height - 2 * radius);

            ShortenSliders(tools);
        }

        //without tick marks the lower part of a slider is empty and reaches into the row below
        private static void ShortenSliders(Control root)
        {
            foreach (Control control in root.Controls)
            {
                if ((control is TrackBar slider) && slider.AutoSize)
                {
                    slider.AutoSize = false;
                    slider.Height = slider.LogicalToDeviceUnits(32);
                }
                ShortenSliders(control);
            }
        }
    }
}
