using CodeWalker.WinForms.Themes;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace CodeWalker
{
    public enum WorldIcon
    {
        Pointer,
        Scale,
        ObjectSpace,
        SnapGround,
        SnapGrid,
        SnapGroundGrid,
        ProjectWindow,
        AddEntity,
        DeleteEntity,
        Perspective,
        MapView,
        Orthographic,
    }

    //world view toolbar icons the icon font has no glyph for, drawn like FileGlyphs: on a 16 x 16 grid, cached
    internal static class WorldIcons
    {
        //per thread: a GDI+ bitmap cannot be used by two threads at once
        [ThreadStatic] private static Dictionary<(WorldIcon, int, int), Bitmap>? Cache;

        public static Bitmap Get(WorldIcon icon, int size, Theme theme)
        {
            Cache ??= new Dictionary<(WorldIcon, int, int), Bitmap>();
            var key = (icon, size, theme.Icon.ToArgb());
            if (Cache.TryGetValue(key, out var bmp)) return bmp;
            bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.ScaleTransform(size / 16.0f, size / 16.0f);
                Draw(g, icon, theme);
            }
            Cache[key] = bmp;
            return bmp;
        }

        private static void Draw(Graphics g, WorldIcon icon, Theme theme)
        {
            using var pen = new Pen(theme.Icon, 1.2f) { LineJoin = LineJoin.Round };
            using var fill = new SolidBrush(theme.Icon);
            switch (icon)
            {
                case WorldIcon.Pointer:
                    g.FillPolygon(fill, new[] { new PointF(3.5f, 1), new PointF(3.5f, 13), new PointF(6.5f, 10.2f), new PointF(8.6f, 14.8f), new PointF(10.8f, 13.8f), new PointF(8.8f, 9.4f), new PointF(12.8f, 9.4f) });
                    break;
                case WorldIcon.Scale: //a small box growing to a corner
                    g.DrawRectangle(pen, 2, 8, 6, 6);
                    g.DrawLine(pen, 7, 9, 13, 3);
                    g.DrawLines(pen, new[] { new PointF(8.5f, 2.5f), new PointF(13.5f, 2.5f), new PointF(13.5f, 7.5f) });
                    break;
                case WorldIcon.ObjectSpace:
                    DrawCube(g, pen, 8, 8, 6);
                    break;
                case WorldIcon.SnapGround:
                    g.DrawLine(pen, 2, 14, 14, 14);
                    g.DrawLine(pen, 8, 2, 8, 11);
                    g.DrawLines(pen, new[] { new PointF(4.5f, 7.5f), new PointF(8, 11.2f), new PointF(11.5f, 7.5f) });
                    break;
                case WorldIcon.SnapGrid:
                    DrawGrid(g, pen, 2, 2, 12, 12);
                    break;
                case WorldIcon.SnapGroundGrid: //a grid resting on the ground
                    DrawGrid(g, pen, 3, 2, 10, 9);
                    g.DrawLine(pen, 1.5f, 14.5f, 14.5f, 14.5f);
                    break;
                case WorldIcon.ProjectWindow: //a window holding a tree
                    g.DrawRectangle(pen, 1.5f, 2.5f, 13, 11);
                    g.FillRectangle(fill, 1.5f, 2.5f, 13, 2.5f);
                    g.DrawLines(pen, new[] { new PointF(4.5f, 6.5f), new PointF(4.5f, 11), new PointF(7, 11) });
                    g.DrawLine(pen, 4.5f, 8, 7, 8);
                    g.DrawLine(pen, 8.5f, 8, 12, 8);
                    g.DrawLine(pen, 8.5f, 11, 12, 11);
                    break;
                case WorldIcon.AddEntity:
                case WorldIcon.DeleteEntity:
                    {
                        DrawCube(g, pen, 9, 9.5f, 5.2f);
                        var add = icon == WorldIcon.AddEntity;
                        using var mark = new Pen(add ? theme.IconAdd : theme.IconDelete, 1.8f);
                        if (add)
                        {
                            g.DrawLine(mark, 0.5f, 3.5f, 6.5f, 3.5f);
                            g.DrawLine(mark, 3.5f, 0.5f, 3.5f, 6.5f);
                        }
                        else
                        {
                            g.DrawLine(mark, 1, 1, 6, 6);
                            g.DrawLine(mark, 6, 1, 1, 6);
                        }
                        break;
                    }
                case WorldIcon.Perspective:
                    DrawText(g, fill, "3D");
                    break;
                case WorldIcon.MapView:
                    DrawText(g, fill, "2D");
                    break;
                case WorldIcon.Orthographic:
                    DrawText(g, fill, "Or");
                    break;
            }
        }

        private static void DrawCube(Graphics g, Pen pen, float x, float y, float r)
        {
            var side = r * 0.87f;
            var half = r * 0.5f;
            g.DrawPolygon(pen, new[] { new PointF(x, y - r), new PointF(x + side, y - half), new PointF(x + side, y + half), new PointF(x, y + r), new PointF(x - side, y + half), new PointF(x - side, y - half) });
            g.DrawLines(pen, new[] { new PointF(x - side, y - half), new PointF(x, y), new PointF(x + side, y - half) });
            g.DrawLine(pen, x, y, x, y + r);
        }

        private static void DrawGrid(Graphics g, Pen pen, float x, float y, float w, float h)
        {
            g.DrawRectangle(pen, x, y, w, h);
            for (int i = 1; i < 3; i++)
            {
                g.DrawLine(pen, x + w * i / 3, y, x + w * i / 3, y + h);
                g.DrawLine(pen, x, y + h * i / 3, x + w, y + h * i / 3);
            }
        }

        private static void DrawText(Graphics g, Brush brush, string text)
        {
            using var font = new Font("Segoe UI", 10.5f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var format = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            format.FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
            g.DrawString(text, font, brush, new RectangleF(0, 0, 16, 16), format);
        }
    }
}
