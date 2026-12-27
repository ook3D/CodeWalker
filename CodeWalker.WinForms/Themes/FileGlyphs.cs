using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace CodeWalker.WinForms.Themes
{
    public enum FileTypeIcon : int
    {
        App = 0,
        Cowboy = 1,
        Folder = 2,
        FolderOpen = 3,
        Archive = 4,
        File = 5,
        TextFile = 6,
        XmlFile = 7,
        ImageFile = 8,
        LinkFile = 9,
        SystemFile = 10,
        Application = 11,
        Piece = 12,
        Level = 13,
        Script = 14,
        Manifest = 15,
        Movie = 16,
        Image = 17,
        Canvas = 18,
        Animation = 19,
        Collisions = 20,
        Library = 21,
        Process = 22,
        Audio = 23,
        AudioPlayback = 24,
    }

    //vector file icons and icon font glyphs, rendered at the requested pixel size
    public static class FileGlyphs
    {
        public const char Back = '\uE72B';
        public const char Forward = '\uE72A';
        public const char Up = '\uE74A';
        public const char Refresh = '\uE72C';
        public const char Search = '\uE721';
        public const char Filter = '\uE71C';
        public const char Edit = '\uE70F';
        public const char Preview = '\uE890';
        public const char ChevronRight = '\uE76C';
        public const char ChevronDown = '\uE70D';
        public const char ChevronUp = '\uE70E';
        public const char CollapseAll = '\uE73F';
        public const char Warning = '\uE7BA';
        public const char Close = '\uE711';

        public static Icon? AppIcon; //used for FileTypeIcon.App

        //per thread: a GDI+ bitmap cannot be used by two threads at once
        [ThreadStatic] private static Dictionary<(FileTypeIcon, int), Bitmap>? IconCache;
        [ThreadStatic] private static Dictionary<(char, int, int), Bitmap>? GlyphCache;
        private static Dictionary<(FileTypeIcon, int), Bitmap> Icons => IconCache ??= new Dictionary<(FileTypeIcon, int), Bitmap>();
        private static Dictionary<(char, int, int), Bitmap> Glyphs => GlyphCache ??= new Dictionary<(char, int, int), Bitmap>();
        private static string? GlyphFontName;

        public static Bitmap Glyph(char c, int size, Color color)
        {
            var key = (c, size, color.ToArgb());
            if (Glyphs.TryGetValue(key, out var bmp)) return bmp;
            GlyphFontName ??= HasFont("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
            bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            using (var font = new Font(GlyphFontName, size, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(color))
            using (var format = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                format.FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip; //the typographic default drops a line taller than the box
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.DrawString(c.ToString(), font, brush, new RectangleF(0, 0, size, size), format);
            }
            Glyphs[key] = bmp;
            return bmp;
        }

        private static bool HasFont(string name)
        {
            using var font = new Font(name, 10);
            return font.Name == name;
        }

        //index into the explorer's file image list: 0 is the app icon, N is the enum value N + 1
        public static FileTypeIcon FromImageIndex(int index)
        {
            if (index == 0) return FileTypeIcon.App;
            if ((index < 0) || (index >= (int)FileTypeIcon.AudioPlayback)) return FileTypeIcon.File;
            return (FileTypeIcon)(index + 1);
        }

        public static Bitmap Get(FileTypeIcon icon, int size)
        {
            if (Icons.TryGetValue((icon, size), out var bmp)) return bmp;
            bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                if ((icon == FileTypeIcon.App) && (AppIcon != null))
                {
                    using var ico = new Icon(AppIcon, size, size);
                    using var img = ico.ToBitmap();
                    g.DrawImage(img, 0, 0, size, size);
                }
                else
                {
                    g.ScaleTransform(size / 16.0f, size / 16.0f); //everything below is drawn on a 16 x 16 grid
                    Draw(g, icon);
                }
            }
            Icons[(icon, size)] = bmp;
            return bmp;
        }

        private static void Draw(Graphics g, FileTypeIcon icon)
        {
            if ((icon == FileTypeIcon.Folder) || (icon == FileTypeIcon.FolderOpen))
            {
                DrawFolder(g, icon == FileTypeIcon.FolderOpen);
                return;
            }
            Color tint;
            switch (icon)
            {
                case FileTypeIcon.Archive: tint = Color.FromArgb(140, 169, 201); break;
                case FileTypeIcon.XmlFile: tint = Color.FromArgb(178, 190, 150); break;
                case FileTypeIcon.ImageFile:
                case FileTypeIcon.Image:
                case FileTypeIcon.Canvas: tint = Color.FromArgb(150, 186, 162); break;
                case FileTypeIcon.Audio:
                case FileTypeIcon.AudioPlayback: tint = Color.FromArgb(184, 164, 196); break;
                case FileTypeIcon.Movie: tint = Color.FromArgb(198, 160, 152); break;
                case FileTypeIcon.Piece:
                case FileTypeIcon.Level: tint = Color.FromArgb(148, 186, 192); break;
                case FileTypeIcon.Collisions: tint = Color.FromArgb(196, 170, 140); break;
                case FileTypeIcon.Animation: tint = Color.FromArgb(198, 160, 180); break;
                case FileTypeIcon.Script: tint = Color.FromArgb(192, 186, 140); break;
                case FileTypeIcon.Manifest: tint = Color.FromArgb(158, 170, 196); break;
                default: tint = Color.FromArgb(181, 181, 181); break;
            }
            using (var page = RoundRect(2.5f, 1, 11, 14, 1.5f))
            using (var brush = new SolidBrush(tint))
            {
                g.FillPath(brush, page);
            }

            var ink = Color.FromArgb(45, 45, 45);
            using var pen = new Pen(ink, 1.2f);
            using var fill = new SolidBrush(ink);
            switch (icon)
            {
                case FileTypeIcon.Archive:
                    for (int i = 0; i < 5; i++) g.FillRectangle(fill, ((i & 1) == 0) ? 6.5f : 8, 2.5f + i * 1.5f, 1.5f, 1.5f);
                    g.DrawRectangle(pen, 6.5f, 10.5f, 3, 2.5f);
                    break;
                case FileTypeIcon.TextFile:
                    g.DrawLine(pen, 4.5f, 5, 11.5f, 5);
                    g.DrawLine(pen, 4.5f, 8, 11.5f, 8);
                    g.DrawLine(pen, 4.5f, 11, 9, 11);
                    break;
                case FileTypeIcon.XmlFile:
                    g.DrawLines(pen, new[] { new PointF(6.5f, 6), new PointF(4.5f, 8.5f), new PointF(6.5f, 11) });
                    g.DrawLines(pen, new[] { new PointF(9.5f, 6), new PointF(11.5f, 8.5f), new PointF(9.5f, 11) });
                    break;
                case FileTypeIcon.ImageFile:
                case FileTypeIcon.Image:
                    g.FillEllipse(fill, 9, 4, 2.5f, 2.5f);
                    g.FillPolygon(fill, new[] { new PointF(4, 12.5f), new PointF(6.8f, 7.5f), new PointF(8.6f, 10.5f), new PointF(10, 9), new PointF(12, 12.5f) });
                    break;
                case FileTypeIcon.Canvas:
                    g.DrawRectangle(pen, 4.5f, 5, 7, 6);
                    break;
                case FileTypeIcon.Audio:
                case FileTypeIcon.AudioPlayback:
                    g.FillEllipse(fill, 4.5f, 9.5f, 3.5f, 3);
                    g.DrawLine(pen, 7.5f, 11, 7.5f, 4.5f);
                    g.DrawLine(pen, 7.5f, 4.5f, 11, 6);
                    break;
                case FileTypeIcon.Movie:
                    g.FillPolygon(fill, new[] { new PointF(5.5f, 5), new PointF(11.5f, 8.5f), new PointF(5.5f, 12) });
                    break;
                case FileTypeIcon.Piece: //cube
                    g.DrawPolygon(pen, new[] { new PointF(8, 4), new PointF(11.5f, 6), new PointF(11.5f, 10.5f), new PointF(8, 12.5f), new PointF(4.5f, 10.5f), new PointF(4.5f, 6) });
                    g.DrawLines(pen, new[] { new PointF(4.5f, 6), new PointF(8, 8), new PointF(11.5f, 6) });
                    g.DrawLine(pen, 8, 8, 8, 12.5f);
                    break;
                case FileTypeIcon.Level:
                    g.DrawRectangle(pen, 4.5f, 5, 7, 7);
                    g.DrawLine(pen, 8, 5, 8, 12);
                    g.DrawLine(pen, 4.5f, 8.5f, 11.5f, 8.5f);
                    break;
                case FileTypeIcon.Collisions: //triangle mesh
                    g.DrawPolygon(pen, new[] { new PointF(8, 4), new PointF(12, 12), new PointF(4, 12) });
                    g.DrawLine(pen, 8, 4, 8, 12);
                    break;
                case FileTypeIcon.Animation:
                    g.DrawBezier(pen, 4.5f, 11.5f, 6, 3, 9.5f, 3.5f, 11.5f, 9);
                    g.FillEllipse(fill, 3.5f, 10.5f, 2.5f, 2.5f);
                    g.FillEllipse(fill, 10, 8, 2.5f, 2.5f);
                    break;
                case FileTypeIcon.Script:
                    g.DrawLines(pen, new[] { new PointF(4.5f, 5.5f), new PointF(7, 8), new PointF(4.5f, 10.5f) });
                    g.DrawLine(pen, 8, 11, 11.5f, 11);
                    break;
                case FileTypeIcon.Manifest:
                    for (int i = 0; i < 3; i++)
                    {
                        g.FillRectangle(fill, 4.5f, 4.5f + i * 3, 1.5f, 1.5f);
                        g.DrawLine(pen, 7.5f, 5.25f + i * 3, 11.5f, 5.25f + i * 3);
                    }
                    break;
                case FileTypeIcon.LinkFile:
                    g.DrawLine(pen, 5, 11.5f, 10.5f, 6);
                    g.DrawLines(pen, new[] { new PointF(7, 5.5f), new PointF(11, 5.5f), new PointF(11, 9.5f) });
                    break;
                case FileTypeIcon.SystemFile: //gear
                    g.DrawEllipse(pen, 5.5f, 6, 5, 5);
                    for (int i = 0; i < 8; i++)
                    {
                        var a = i * MathF.PI / 4;
                        g.DrawLine(pen, 8 + MathF.Cos(a) * 2.5f, 8.5f + MathF.Sin(a) * 2.5f, 8 + MathF.Cos(a) * 4, 8.5f + MathF.Sin(a) * 4);
                    }
                    break;
                case FileTypeIcon.Application: //window
                    g.DrawRectangle(pen, 4.5f, 5, 7, 7);
                    g.FillRectangle(fill, 4.5f, 5, 7, 2);
                    break;
                case FileTypeIcon.Library:
                    g.DrawLine(pen, 5.5f, 4.5f, 5.5f, 12);
                    g.DrawLine(pen, 8, 4.5f, 8, 12);
                    g.DrawLine(pen, 9.8f, 5, 11.5f, 12);
                    break;
                case FileTypeIcon.Process:
                    g.DrawEllipse(pen, 4.5f, 5, 7, 7);
                    g.DrawLines(pen, new[] { new PointF(8, 6.5f), new PointF(8, 8.5f), new PointF(10, 8.5f) });
                    break;
                default:
                    g.DrawLine(pen, 5, 6, 11, 6);
                    break;
            }
        }

        private static void DrawFolder(Graphics g, bool open)
        {
            using var back = new SolidBrush(Color.FromArgb(217, 169, 63));
            using var front = new SolidBrush(Color.FromArgb(244, 198, 96));
            using (var tab = RoundRect(1, 2, 7, 5, 1))
            {
                g.FillPath(open ? back : front, tab);
            }
            using (var body = RoundRect(1, 3.8f, 14, 10.2f, 1))
            {
                g.FillPath(open ? back : front, body);
            }
            if (open)
            {
                g.FillPolygon(front, new[] { new PointF(3.5f, 7), new PointF(16, 7), new PointF(13.5f, 14), new PointF(1, 14) });
            }
        }

        private static GraphicsPath RoundRect(float x, float y, float w, float h, float r)
        {
            var path = new GraphicsPath();
            var d = r * 2;
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
