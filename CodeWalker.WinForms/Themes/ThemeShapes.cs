using System;
using System.Drawing;
using System.Drawing.Drawing2D;


namespace CodeWalker.WinForms.Themes
{
    //the rounded shapes of DESIGN.md. All sizes here are device pixels: scale the radii with LogicalToDeviceUnits
    public static class ThemeShapes
    {
        public const int ControlRadius = 4; //buttons, boxes, highlights
        public const int CheckRadius = 3; //check boxes
        public const int PanelRadius = 8; //panels floating over the 3D view

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        //fills exactly the pixels of r, smooth at the corners
        public static void Fill(Graphics g, Color color, RectangleF r, float radius)
        {
            if ((r.Width <= 0) || (r.Height <= 0)) { return; }
            using var path = Round(r, radius);
            using var brush = new SolidBrush(color);
            Smooth(g, () => g.FillPath(brush, path));
        }

        //an outline inside r
        public static void Stroke(Graphics g, Color color, RectangleF r, float radius, float width = 1)
        {
            r.Inflate(-width / 2, -width / 2);
            if ((r.Width <= 0) || (r.Height <= 0)) { return; }
            using var path = Round(r, Math.Max(radius - (width / 2), 0));
            using var pen = new Pen(color, width);
            Smooth(g, () => g.DrawPath(pen, path));
        }

        private static void Smooth(Graphics g, Action draw)
        {
            var smoothing = g.SmoothingMode;
            var offset = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half; //whole coordinates are pixel edges, so straight sides stay sharp
            draw();
            g.SmoothingMode = smoothing;
            g.PixelOffsetMode = offset;
        }
    }
}
