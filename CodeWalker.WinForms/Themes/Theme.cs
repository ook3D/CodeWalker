using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace CodeWalker.WinForms.Themes
{
    public class Theme
    {
        public Color Back;
        public Color Fore;
        public Color TextBack;
        public Color WindowBack;
        public Color DisabledBack;
        public Color DisabledFore;
        public Color ButtonBack;
        public Color ButtonBackHovered;
        public Color ButtonBackPressed;
        public Color ButtonBackChecked;
        public Color ButtonBorder;
        public FlatStyle ButtonStyle;
        public bool ButtonUseWindowsStyle;

        public Color StatusText;
        public Color StatusBack;
        public Color StatusGrip;
        public Color StatusGripAccent;
        public Color ToolbarBack;
        public Color ToolbarGrip;
        public Color ToolbarAccent;
        public Color ToolbarShadow;
        public Color ToolbarBorder;
        public Color MenuText;
        public Color MenuTextDisabled;
        public Color MenuTextHovered;
        public Color MenuTextPressed;
        public Color MenuTextChecked;
        public Color MenuTextCheckedHovered;
        public Color MenuBack;
        public Color MenuHovered;
        public Color MenuBorder;
        public Color PopupBack;
        public Color PopupHovered;
        public Color PopupBorder;
        public Color PopupCheckBack;
        public Color PopupCheckHover;
        public Color PopupCheckBorder;

        public Color BarBack;
        public Color RowBack;
        public Color RowAltBack;
        public Color RowHover;
        public Color Selection;
        public Color SelectionIdle;
        public Color SelectionText;
        public Color HeaderBack;
        public Color HeaderHover;
        public Color HeaderLine;
        public Color ColumnLine;
        public Color TextDim;
        public bool FlatToolStrip; //borderless rounded toolbar buttons

        public Color Field; //text and value boxes on a list or panel body; the ones on a bar use TextBack
        public Color FieldBorder;
        public Color Accent;
        public Color AccentText; //on an accent fill
        public Color AccentHover; //an accent fill under the pointer
        public Color CheckBorder; //unchecked check boxes and radio buttons
        public Color CheckBorderHover;
        public Color CheckDisabled; //the fill of a disabled check box that is on
        public Color FieldHover;
        public Color FieldHoverBorder;
        public Color ButtonEdge; //the outline of a button
        public Color Edited;
        public Color Warn;
        public Color Good;
        public Color Icon;
        public Color IconAdd;
        public Color IconDelete;
        public Color IconFolder;

        public ThemeToolStripRenderer? ToolStripRenderer;

        private static readonly Theme DarkInstance = new DarkTheme();
        private static readonly Theme WindowsInstance = new WindowsTheme();

        //"Dark" or "Windows" in any case, anything else is Dark
        public static Theme Get(string? name)
        {
            return string.Equals(name, "Windows", StringComparison.OrdinalIgnoreCase) ? WindowsInstance : DarkInstance;
        }

        public static void Apply(Control control, Theme theme)
        {
            control.BackColor = theme.Back;
            if (control is Form) ThemeNative.Apply(control, theme);

            var allcontrols = new List<Control>();
            RecurseControls(control, allcontrols);

            foreach (var c in allcontrols)
            {
                if (c is ThemeListView)
                { }
                else if (c is ThemeTreeView)
                { }
                else if ((c is CheckedListBox) || (c is ListBox))
                {
                    c.ForeColor = theme.Fore;
                    c.BackColor = theme.TextBack;
                    ThemeNative.Apply(c, theme);
                }
                else if ((c is ListView))
                {
                    c.ForeColor = theme.Fore;
                    c.BackColor = theme.WindowBack;
                    ThemeNative.Apply(c, theme);
                }
                else if (c is ComboBox)
                {
                    c.ForeColor = theme.Fore;
                    c.BackColor = theme.TextBack;
                    ThemeNative.Apply(c, theme);
                }
                else if (c is TextBox txtbox)
                {
                    //txtbox.BorderStyle = BorderStyle.Fixed3D;
                    c.ForeColor = txtbox.ReadOnly ? theme.DisabledFore : theme.Fore;
                    c.BackColor = txtbox.ReadOnly ? theme.DisabledBack : txtbox.Multiline ? theme.WindowBack : theme.TextBack;
                    if (txtbox.Multiline) ThemeNative.Apply(c, theme);
                }
                else if (c is Button btn)
                {
                    c.ForeColor = theme.Fore;
                    c.BackColor = theme.ButtonBack;
                    btn.FlatAppearance.BorderColor = theme.ButtonBorder;
                    btn.FlatAppearance.CheckedBackColor = theme.ButtonBackChecked;
                    btn.FlatAppearance.MouseDownBackColor = theme.ButtonBackPressed;
                    btn.FlatAppearance.MouseOverBackColor = theme.ButtonBackHovered;
                    btn.FlatStyle = theme.ButtonStyle;
                    btn.UseVisualStyleBackColor = theme.ButtonUseWindowsStyle;
                }
                else if ((c is CheckBox) || (c is RadioButton))
                {
                    c.ForeColor = theme.Fore;
                    c.BackColor = theme.Back;
                    //WinForms draws the text of a disabled check box / radio button from its back colour (dark on dark), ignoring ForeColor
                    c.Paint -= DisabledButtonText_Paint;
                    if (theme is DarkTheme)
                    {
                        c.Paint += DisabledButtonText_Paint;
                    }
                }
                else if (c is GroupBox)
                {
                    c.ForeColor = theme.Fore;
                    c.BackColor = theme.ButtonBack;
                }
                else if (c is TreeView)
                {
                    c.ForeColor = theme.Fore;
                    c.BackColor = theme.WindowBack;
                    ((TreeView)c).LineColor = theme.ButtonBorder;
                    ThemeNative.Apply(c, theme);
                }
                else if (c is TabControl tabc)
                { //TODO: themes for TabControl?
                    //c.ForeColor = theme.Fore;//this doesn't seem to do anything?
                }
                else if (c is TabPage tabp)
                { //TODO: themes for TabControl?
                    ////tabp.UseVisualStyleBackColor = false;
                }
                else if (c is PropertyGrid pg)
                {
                    //pg.ForeColor = Color.Black;
                    pg.BackColor = theme.Back;
                    pg.HelpForeColor = theme.Fore;
                    pg.HelpBackColor = theme.ButtonBack;
                    pg.HelpBorderColor = theme.ButtonBorder;
                    pg.SelectedItemWithFocusBackColor = theme.TextBack;
                    pg.SelectedItemWithFocusForeColor = theme.Fore;
                    pg.CategoryForeColor = theme.Fore;
                    pg.CategorySplitterColor = theme.ButtonBorder;
                    pg.ViewForeColor = theme.Fore;
                    pg.ViewBackColor = theme.Back;
                    pg.ViewBorderColor = theme.ButtonBorder;
                    pg.DisabledItemForeColor = theme.DisabledFore;
                    pg.LineColor = theme.ButtonBorder;
                    pg.CommandsBackColor = theme.ButtonBack;
                    pg.CommandsForeColor = theme.Fore;
                    pg.CommandsBorderColor = theme.ButtonBorder;
                    //pg.CommandsLinkColor = Color.Red;
                    //pg.CommandsActiveLinkColor = Color.Red;
                    //pg.CommandsDisabledLinkColor = Color.Red;
                }
                else if (c.Parent is PropertyGrid)
                {
                    if (c is ToolStrip pgts)
                    {
                        c.ForeColor = theme.Fore;
                        c.BackColor = theme.Back;
                        pgts.Renderer = theme.ToolStripRenderer;
                    }
                }
                else if (c is ToolStrip ts)
                {
                    c.ForeColor = theme.Fore;
                    c.BackColor = theme.Back;
                    ts.Renderer = theme.ToolStripRenderer;

                    foreach (var sbf in ts.Items.OfType<ToolStripSplitButtonFix>())
                    {
                        sbf.CheckedBorderColor = theme.FlatToolStrip ? Color.Transparent : theme.PopupCheckBorder;
                    }
                }
                else
                {
                    c.ForeColor = theme.Fore;
                    c.BackColor = theme.Back;
                }
            }

            foreach (var c in allcontrols)
            {
                if (c is ThemeListView tlv)
                {
                    tlv.SetTheme(theme);
                }
                else if (c is ThemeTreeView ttv)
                {
                    ttv.SetTheme(theme);
                }
            }
        }

        //drop downs and context menus are not in the control tree, so Apply misses them
        public static void ApplyDropDown(ToolStripDropDown menu, Theme theme)
        {
            menu.Renderer = theme.ToolStripRenderer;
            menu.ForeColor = theme.Fore;
            menu.BackColor = theme.Back;
            foreach (var item in menu.Items.OfType<ToolStripDropDownItem>())
            {
                if (item.HasDropDownItems)
                {
                    ApplyDropDown(item.DropDown, theme);
                }
            }
        }

        //repaints the text of a disabled check box / radio button in DisabledFore (runs after the native paint, dark theme only)
        private static void DisabledButtonText_Paint(object? sender, PaintEventArgs e)
        {
            var c = (ButtonBase)sender!;
            if (c.Enabled || string.IsNullOrEmpty(c.Text))
            {
                return;
            }
            var cbox = c as CheckBox;
            var rbtn = c as RadioButton;
            bool check = cbox != null;
            if ((check ? cbox!.Appearance : rbtn!.Appearance) != Appearance.Normal)
            {
                return;
            }
            var align = check ? cbox!.CheckAlign : rbtn!.CheckAlign;
            if ((c.RightToLeft == RightToLeft.Yes) || ((align != ContentAlignment.MiddleLeft) && (align != ContentAlignment.TopLeft) && (align != ContentAlignment.BottomLeft)))
            {
                return;
            }
            var glyph = check ? CheckBoxRenderer.GetGlyphSize(e.Graphics, System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedDisabled)
                              : RadioButtonRenderer.GetGlyphSize(e.Graphics, System.Windows.Forms.VisualStyles.RadioButtonState.UncheckedDisabled);
            var rect = new Rectangle(glyph.Width + c.Padding.Left + 1, 0, c.ClientSize.Width - glyph.Width - c.Padding.Left - 1, c.ClientSize.Height);
            using (var back = new SolidBrush(c.BackColor))
            {
                e.Graphics.FillRectangle(back, rect);
            }
            TextRenderer.DrawText(e.Graphics, c.Text, c.Font, rect, DarkInstance.DisabledFore, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.HidePrefix);
        }

        private static void RecurseControls(Control c, List<Control> l)
        {
            var ispropgrid = (c is PropertyGrid);
            if (ispropgrid)
            {
                l.Add(c);
            }
            foreach (Control cc in c.Controls)
            {
                if (cc is TabControl) continue;//TODO: themes for TabControl?
                if (cc is ThemeIgnorePanel) continue;
                l.Add(cc);
                if (ispropgrid == false)
                {
                    RecurseControls(cc, l);
                }
            }
        }
    }

    public class WindowsTheme : Theme
    {
        public WindowsTheme()
        {
            Back = SystemColors.Control;
            Fore = SystemColors.ControlText;
            TextBack = SystemColors.Window;
            WindowBack = SystemColors.Window;
            DisabledBack = SystemColors.Control;
            DisabledFore = SystemColors.ControlText;
            ButtonBack = SystemColors.Control;
            ButtonBackHovered = Color.White;
            ButtonBackPressed = Color.White;
            ButtonBackChecked = Color.White;
            ButtonBorder = Color.White;
            ButtonStyle = FlatStyle.Standard;
            ButtonUseWindowsStyle = true;

            StatusText = SystemColors.ControlText;
            StatusBack = SystemColors.Control;
            StatusGrip = SystemColors.ControlLightLight;
            StatusGripAccent = SystemColors.ControlDark;
            ToolbarBack = SystemColors.Control;
            ToolbarGrip = SystemColors.ControlLightLight;
            ToolbarAccent = SystemColors.ControlLight;
            ToolbarShadow = SystemColors.ControlDark;
            ToolbarBorder = SystemColors.ControlDark;
            MenuText = SystemColors.ControlText;
            MenuTextDisabled = SystemColors.GrayText;
            MenuTextHovered = SystemColors.ControlText;
            MenuTextPressed = SystemColors.ControlText;
            MenuTextChecked = SystemColors.ControlText;
            MenuTextCheckedHovered = SystemColors.ControlText;
            MenuBack = SystemColors.Menu;
            MenuHovered = SystemColors.ControlLightLight;
            MenuBorder = SystemColors.ControlDark;
            PopupBack = SystemColors.ControlLightLight;
            PopupHovered = SystemColors.MenuBar;
            PopupBorder = SystemColors.MenuBar;
            PopupCheckBack = SystemColors.MenuHighlight;
            PopupCheckHover = SystemColors.MenuHighlight;
            PopupCheckBorder = SystemColors.MenuBar;

            BarBack = SystemColors.Control;
            RowBack = SystemColors.Window;
            RowAltBack = SystemColors.Control;
            RowHover = SystemColors.GradientInactiveCaption;
            Selection = SystemColors.Highlight;
            SelectionIdle = Color.FromArgb(217, 217, 217);
            SelectionText = SystemColors.HighlightText;
            HeaderBack = SystemColors.Control;
            HeaderHover = SystemColors.GradientInactiveCaption;
            HeaderLine = SystemColors.ControlDark;
            ColumnLine = SystemColors.ControlLight;
            TextDim = SystemColors.GrayText;

            Field = SystemColors.Window;
            FieldBorder = Color.FromArgb(190, 190, 190);
            Accent = SystemColors.Highlight;
            AccentText = SystemColors.HighlightText;
            AccentHover = SystemColors.HotTrack;
            CheckBorder = SystemColors.ControlDark;
            CheckBorderHover = SystemColors.ControlDarkDark;
            CheckDisabled = SystemColors.Control;
            FieldHover = SystemColors.Window;
            FieldHoverBorder = SystemColors.ControlDark;
            ButtonEdge = SystemColors.ControlDark;
            Edited = Color.FromArgb(176, 100, 0);
            Warn = Color.FromArgb(192, 48, 32);
            Good = Color.FromArgb(32, 128, 64);
            Icon = Color.FromArgb(64, 64, 64);
            IconAdd = Color.FromArgb(32, 144, 72);
            IconDelete = Color.FromArgb(200, 56, 56);
            IconFolder = Color.FromArgb(208, 150, 32);
        }
    }

    //the flat neutral grey palette (see DESIGN.md)
    public class DarkTheme : Theme
    {
        public DarkTheme()
        {
            var bar = Color.FromArgb(45, 45, 45);
            var surface = Color.FromArgb(32, 32, 32);
            var header = Color.FromArgb(53, 53, 53);
            var line = Color.FromArgb(69, 69, 69);
            var hover = Color.FromArgb(51, 51, 51);
            var barHover = Color.FromArgb(61, 61, 61);
            var selection = Color.FromArgb(47, 79, 115);
            var selectionHover = Color.FromArgb(56, 92, 132);
            var text = Color.FromArgb(228, 228, 228);
            var dim = Color.FromArgb(160, 160, 160);
            var disabled = Color.FromArgb(106, 106, 106);

            Back = bar;
            Fore = text;
            TextBack = surface;
            WindowBack = surface;
            DisabledBack = bar;
            DisabledFore = dim;
            ButtonBack = header;
            ButtonBackHovered = barHover;
            ButtonBackPressed = hover;
            ButtonBackChecked = selection;
            ButtonBorder = line;
            ButtonStyle = FlatStyle.Flat;
            ButtonUseWindowsStyle = false;

            StatusText = dim;
            StatusBack = bar;
            StatusGrip = disabled;
            StatusGripAccent = bar;
            ToolbarBack = bar;
            ToolbarGrip = bar;
            ToolbarAccent = bar;
            ToolbarShadow = line;
            ToolbarBorder = bar;
            MenuText = text;
            MenuTextDisabled = disabled;
            MenuTextHovered = Color.White;
            MenuTextPressed = Color.White;
            MenuTextChecked = text;
            MenuTextCheckedHovered = Color.White;
            MenuBack = bar;
            MenuHovered = barHover;
            MenuBorder = line;
            PopupBack = bar;
            PopupHovered = barHover;
            PopupBorder = line;
            PopupCheckBack = selection;
            PopupCheckHover = selectionHover;
            PopupCheckBorder = selection;

            BarBack = bar;
            RowBack = surface;
            RowAltBack = Color.FromArgb(40, 40, 40);
            RowHover = hover;
            Selection = selection;
            SelectionIdle = barHover;
            SelectionText = text;
            HeaderBack = header;
            HeaderHover = barHover;
            HeaderLine = line;
            ColumnLine = Color.FromArgb(42, 42, 42);
            TextDim = dim;
            FlatToolStrip = true;

            Field = Color.FromArgb(42, 42, 42);
            FieldBorder = Color.FromArgb(58, 58, 58);
            Accent = Color.FromArgb(108, 159, 214);
            AccentText = Color.FromArgb(32, 32, 32);
            AccentHover = Color.FromArgb(134, 179, 227);
            CheckBorder = Color.FromArgb(112, 112, 112);
            CheckBorderHover = Color.FromArgb(150, 150, 150);
            CheckDisabled = Color.FromArgb(74, 74, 74);
            FieldHover = Color.FromArgb(50, 50, 50);
            FieldHoverBorder = Color.FromArgb(86, 86, 86);
            ButtonEdge = Color.FromArgb(70, 70, 70);
            Edited = Color.FromArgb(255, 184, 64);
            Warn = Color.FromArgb(255, 143, 117);
            Good = Color.FromArgb(124, 196, 138);
            Icon = Color.FromArgb(208, 208, 208);
            IconAdd = Color.FromArgb(124, 196, 138);
            IconDelete = Color.FromArgb(224, 122, 122);
            IconFolder = Color.FromArgb(244, 198, 96);

            ToolStripRenderer = new ThemeToolStripRenderer(this);
        }
    }

    public class ThemeColorTable : ProfessionalColorTable
    {
        private Theme _theme;

        public Color ButtonCheckedHoveredBorder => _theme.PopupCheckBorder;
        public Color ButtonCheckedHoveredBackground => _theme.PopupCheckHover;
        public Color ButtonCheckedBorder => _theme.PopupCheckBorder;
        public override Color ButtonCheckedGradientBegin => _theme.PopupCheckBack;
        public override Color ButtonCheckedGradientMiddle => _theme.PopupCheckBack;
        public override Color ButtonCheckedGradientEnd => _theme.PopupCheckBack;
        public override Color CheckBackground => _theme.PopupCheckBack;
        public override Color CheckPressedBackground => _theme.PopupCheckHover;
        public override Color CheckSelectedBackground => _theme.PopupCheckHover;
        public override Color ButtonPressedBorder => _theme.MenuBorder;
        public override Color ButtonPressedGradientBegin => _theme.PopupBack;
        public override Color ButtonPressedGradientMiddle => _theme.PopupBack;
        public override Color ButtonPressedGradientEnd => _theme.PopupBack;
        public override Color ButtonSelectedBorder => _theme.PopupCheckBorder;
        public override Color ButtonSelectedGradientBegin => _theme.MenuHovered;
        public override Color ButtonSelectedGradientMiddle => _theme.MenuHovered;
        public override Color ButtonSelectedGradientEnd => _theme.MenuHovered;
        public override Color MenuItemPressedGradientBegin => _theme.PopupBack;
        public override Color MenuItemPressedGradientMiddle => _theme.PopupBack;
        public override Color MenuItemPressedGradientEnd => _theme.PopupBack;
        public override Color MenuItemSelected => _theme.PopupHovered;
        public override Color MenuItemSelectedGradientBegin => _theme.MenuHovered;
        public override Color MenuItemSelectedGradientEnd => _theme.MenuHovered;
        public override Color GripDark => _theme.ToolbarGrip;
        public override Color GripLight => _theme.ToolbarGrip;
        public override Color ImageMarginGradientBegin => _theme.MenuBack;
        public override Color ImageMarginGradientMiddle => _theme.MenuBack;
        public override Color ImageMarginGradientEnd => _theme.MenuBack;
        public override Color MenuStripGradientBegin => _theme.MenuBack;
        public override Color MenuStripGradientEnd => _theme.MenuBack;
        public override Color MenuItemBorder => _theme.MenuBorder;
        public override Color MenuBorder => _theme.MenuBorder;
        public override Color SeparatorDark => _theme.ToolbarShadow;
        public override Color SeparatorLight => _theme.ToolbarAccent;
        public override Color StatusStripGradientBegin => _theme.StatusBack;
        public override Color StatusStripGradientEnd => _theme.StatusBack;
        public override Color ToolStripBorder => _theme.ToolbarBorder;
        public override Color ToolStripDropDownBackground => _theme.PopupBack;
        public override Color ToolStripGradientBegin => _theme.ToolbarBack;
        public override Color ToolStripGradientMiddle => _theme.ToolbarBack;
        public override Color ToolStripGradientEnd => _theme.ToolbarBack;
        public override Color OverflowButtonGradientBegin => _theme.ToolbarBack;
        public override Color OverflowButtonGradientMiddle => _theme.ToolbarBack;
        public override Color OverflowButtonGradientEnd => _theme.ToolbarBack;

        public ThemeColorTable(Theme theme)
        {
            _theme = theme;
            UseSystemColors = (theme is WindowsTheme);
        }
    }
}
