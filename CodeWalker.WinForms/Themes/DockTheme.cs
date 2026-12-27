using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Resources;
using System.Text;
using System.Windows.Forms;
using System.Xml.Linq;
using WeifenLuo.WinFormsUI.Docking;
using WeifenLuo.WinFormsUI.ThemeVS2015;

namespace CodeWalker.WinForms.Themes
{
    //the DockPanel chrome in the Theme colours: a VS2015 theme with its palette rewritten
    public static class DockTheme
    {
        public static ThemeBase Create(Theme theme)
        {
            var dock = new Chrome(Palette(theme));
            dock.Measures.SplitterSize = Scale(4);
            dock.Measures.AutoHideSplitterSize = Scale(4);
            dock.Extender.DockPaneStripFactory = new AccentStripFactory(dock.Extender.DockPaneStripFactory, theme);
            return dock;
        }

        private sealed class Chrome : VS2015ThemeBase
        {
            public Chrome(byte[] palette) : base(palette) { }
        }

        private static int Scale(int value)
        {
            using var control = new Control();
            return control.LogicalToDeviceUnits(value);
        }

        private static byte[] Palette(Theme theme)
        {
            var assembly = typeof(VS2015DarkTheme).Assembly;
            var resources = new ResourceManager("WeifenLuo.WinFormsUI.ThemeVS2015.Resources", assembly);
            var name = (theme is DarkTheme) ? "vs2015dark_vstheme" : "vs2015light_vstheme";
            using var zip = new GZipStream(new MemoryStream((byte[])resources.GetObject(name)!), CompressionMode.Decompress);
            var document = XDocument.Load(zip);
            var environment = document.Descendants("Category").First(c => (string?)c.Attribute("Name") == "Environment");
            var colours = Colours(theme);
            foreach (var colour in environment.Elements("Color"))
            {
                var background = colour.Element("Background");
                if ((background == null) || !colours.TryGetValue((string?)colour.Attribute("Name") ?? "", out var value)) continue;
                background.SetAttributeValue("Type", "CT_RAW");
                background.SetAttributeValue("Source", value.ToArgb().ToString("X8"));
            }
            return Encoding.UTF8.GetBytes(document.ToString(SaveOptions.DisableFormatting));
        }

        private static Dictionary<string, Color> Colours(Theme theme)
        {
            var colours = new Dictionary<string, Color>();
            void Set(Color colour, params string[] names)
            {
                foreach (var name in names)
                {
                    colours[name] = colour;
                }
            }

            Set(theme.BarBack, "EnvironmentBackground", "FileTabBackground", "ToolWindowTabGradientBegin", "AutoHideTabBackgroundBegin",
                "ToolWindowBorder", "ToolWindowTabSeparator");
            //the active document tab, the captions and the selected tool window tab
            Set(theme.HeaderBack, "FileTabSelectedBorder", "FileTabInactiveBorder", "TitleBarActiveBorder", "TitleBarInactive", "ToolWindowTabSelectedTab",
                "AutoHideTabBorder", "TitleBarDragHandle", "TitleBarDragHandleActive");
            Set(theme.HeaderHover, "FileTabHotBorder", "ToolWindowTabMouseOverBackgroundBegin", "AutoHideTabMouseOverBackgroundBegin");
            Set(theme.Accent, "AutoHideTabMouseOverBorder");
            Set(theme.Fore, "FileTabSelectedText", "FileTabInactiveText", "FileTabHotText", "TitleBarActiveText", "ToolWindowTabSelectedActiveText",
                "ToolWindowTabSelectedText", "ToolWindowTabMouseOverText", "AutoHideTabMouseOverText");
            Set(theme.TextDim, "FileTabText", "TitleBarInactiveText", "ToolWindowTabText", "AutoHideTabText");

            //the small close, pin and list buttons
            foreach (var button in new[] { "FileTabButtonHoverSelectedActive", "FileTabButtonDownSelectedActive", "FileTabButtonHoverSelectedInactive",
                "FileTabButtonDownSelectedInactive", "FileTabButtonHoverInactive", "FileTabButtonDownInactive" })
            {
                Set(theme.ButtonBackHovered, button, button + "Border");
                Set(theme.Fore, button + "Glyph");
            }
            Set(theme.ButtonBackHovered, "ToolWindowButtonHoverActive", "ToolWindowButtonHoverActiveBorder", "ToolWindowButtonDown", "ToolWindowButtonDownBorder",
                "ToolWindowButtonHoverInactive", "ToolWindowButtonHoverInactiveBorder", "DocWellOverflowButtonMouseOverBackground", "DocWellOverflowButtonMouseOverBorder",
                "DocWellOverflowButtonMouseDownBackground", "DocWellOverflowButtonMouseDownBorder");
            Set(theme.Fore, "FileTabButtonSelectedActiveGlyph", "FileTabButtonSelectedInactiveGlyph", "FileTabHotGlyph", "ToolWindowButtonActiveGlyph",
                "ToolWindowButtonInactiveGlyph", "ToolWindowButtonHoverActiveGlyph", "ToolWindowButtonDownActiveGlyph", "ToolWindowButtonHoverInactiveGlyph",
                "DocWellOverflowButtonGlyph", "DocWellOverflowButtonMouseOverGlyph", "DocWellOverflowButtonMouseDownGlyph");
            return colours;
        }

        //adds the accent line under the selected document tab
        private sealed class AccentStripFactory : DockPanelExtender.IDockPaneStripFactory
        {
            private readonly DockPanelExtender.IDockPaneStripFactory Inner;
            private readonly Theme Theme;

            public AccentStripFactory(DockPanelExtender.IDockPaneStripFactory inner, Theme theme)
            {
                Inner = inner;
                Theme = theme;
            }

            public DockPaneStripBase CreateDockPaneStrip(DockPane pane)
            {
                var strip = Inner.CreateDockPaneStrip(pane);
                _ = new AccentLine(strip, Theme);
                return strip;
            }
        }

        private sealed class AccentLine : NativeWindow
        {
            private readonly DockPaneStripBase Strip;
            private readonly Theme Theme;

            public AccentLine(DockPaneStripBase strip, Theme theme)
            {
                Strip = strip;
                Theme = theme;
                strip.HandleCreated += (s, e) => AssignHandle(strip.Handle);
                strip.HandleDestroyed += (s, e) => ReleaseHandle();
                if (strip.IsHandleCreated) AssignHandle(strip.Handle);
            }

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (m.Msg == 0x000F) //WM_PAINT
                {
                    using var g = Graphics.FromHwnd(Handle);
                    Draw(g);
                }
                else if ((m.Msg == 0x0317) && (m.WParam != IntPtr.Zero)) //WM_PRINT
                {
                    using var g = Graphics.FromHdc(m.WParam);
                    Draw(g);
                }
            }

            private void Draw(Graphics g)
            {
                if (!(Strip.Parent is DockPane pane)) return;
                if (!pane.DockState.ToString().Contains("Document") || (pane.ActiveContent == null)) return;
                var tab = TabRectangle(pane, pane.ActiveContent);
                if (tab.Width <= 0) return;
                using var brush = new SolidBrush(Theme.Accent);
                var line = Strip.LogicalToDeviceUnits(2);
                g.FillRectangle(brush, tab.X, Strip.Height - line, tab.Width, line);
            }

            //the library keeps the tab rectangles internal
            private Rectangle TabRectangle(DockPane pane, IDockContent content)
            {
                var index = 0;
                foreach (var other in pane.Contents.Where(c => !c.DockHandler.IsHidden))
                {
                    if (other == content) break;
                    index++;
                }
                var method = Strip.GetType().GetMethod("GetTabRectangle", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                return (method?.Invoke(Strip, new object[] { index }) is Rectangle r) ? r : Rectangle.Empty;
            }
        }
    }
}
