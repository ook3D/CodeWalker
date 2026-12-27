using CodeWalker.Properties;
using CodeWalker.WinForms.Themes;
using FastColoredTextBoxNS;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace CodeWalker
{
    //the one theme setting of the app, and the styling of the control types only this project has
    public static class AppTheme
    {
        public static Theme Current => Theme.Get(Settings.Default.RPFExplorerTheme);

        public static void Apply(Control root)
        {
            ThemeStyle.Apply(root, Current);
        }

#pragma warning disable CA2255 //so that ThemeStyle.Apply alone is enough
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void Register()
        {
            ThemeStyle.AddStyler(StyleTextEditor);
            Prompt.ThemeSource = () => Current;
        }

        private sealed class EditorState
        {
            public Theme Theme = null!;
            public (Color Back, Color Fore, Color Indent, Color Numbers, Color Selection, Color Caret, Color Lines, Color Padding, Color Disabled) Native;
        }

        private static readonly ConditionalWeakTable<FastColoredTextBox, EditorState> Editors = new ConditionalWeakTable<FastColoredTextBox, EditorState>();
        private static readonly ConditionalWeakTable<TextStyle, Brush> NativeBrushes = new ConditionalWeakTable<TextStyle, Brush>();

        //the built in syntax colours, and what reads on a dark ground
        private static readonly Dictionary<int, SolidBrush> SyntaxColours = new Dictionary<int, SolidBrush>
        {
            { Color.Blue.ToArgb(), new SolidBrush(Color.FromArgb(108, 159, 214)) },
            { Color.Red.ToArgb(), new SolidBrush(Color.FromArgb(156, 220, 254)) },
            { Color.Brown.ToArgb(), new SolidBrush(Color.FromArgb(214, 157, 133)) },
            { Color.Maroon.ToArgb(), new SolidBrush(Color.FromArgb(214, 157, 133)) },
            { Color.Green.ToArgb(), new SolidBrush(Color.FromArgb(124, 196, 138)) },
            { Color.Magenta.ToArgb(), new SolidBrush(Color.FromArgb(197, 134, 192)) },
            { Color.Black.ToArgb(), new SolidBrush(Color.FromArgb(228, 228, 228)) },
        };

        private static bool StyleTextEditor(Control control, Theme theme)
        {
            if (!(control is FastColoredTextBox box)) return false;
            if (!Editors.TryGetValue(box, out var state))
            {
                if (!(theme is DarkTheme)) return true; //as designed
                state = new EditorState { Native = (box.BackColor, box.ForeColor, box.IndentBackColor, box.LineNumberColor, box.SelectionColor, box.CaretColor, box.ServiceLinesColor, box.PaddingBackColor, box.DisabledColor) };
                Editors.Add(box, state);
                box.Paint += Editor_Paint;
            }
            state.Theme = theme;
            ThemeNative.Apply(box, theme); //scroll bars
            if (theme is DarkTheme)
            {
                box.BackColor = theme.RowBack;
                box.ForeColor = theme.Fore;
                box.IndentBackColor = theme.RowBack;
                box.LineNumberColor = theme.TextDim;
                box.SelectionColor = Color.FromArgb(150, theme.Accent);
                box.CaretColor = theme.Fore;
                box.ServiceLinesColor = theme.ButtonBorder;
                box.PaddingBackColor = theme.RowBack;
                box.DisabledColor = Color.FromArgb(100, theme.RowBack); //a veil, the designed light one washes out dark
            }
            else
            {
                (box.BackColor, box.ForeColor, box.IndentBackColor, box.LineNumberColor, box.SelectionColor, box.CaretColor, box.ServiceLinesColor, box.PaddingBackColor, box.DisabledColor) = state.Native;
            }
            StyleSyntax(box, theme);
            box.Invalidate();
            return true;
        }

        //highlighting adds its styles as text arrives
        private static void Editor_Paint(object? sender, PaintEventArgs e)
        {
            var box = (FastColoredTextBox)sender!;
            if (Editors.TryGetValue(box, out var state) && StyleSyntax(box, state.Theme)) box.Invalidate();
        }

        private static bool StyleSyntax(FastColoredTextBox box, Theme theme)
        {
            var changed = false;
            foreach (var style in box.Styles)
            {
                if (!(style is TextStyle text)) continue;
                var styled = NativeBrushes.TryGetValue(text, out var native);
                if (theme is DarkTheme)
                {
                    if (styled || !(text.ForeBrush is SolidBrush solid) || !SyntaxColours.TryGetValue(solid.Color.ToArgb(), out var brush)) continue;
                    NativeBrushes.Add(text, solid);
                    text.ForeBrush = brush;
                    changed = true;
                }
                else if (styled)
                {
                    text.ForeBrush = native!;
                    NativeBrushes.Remove(text);
                    changed = true;
                }
            }
            return changed;
        }
    }
}
