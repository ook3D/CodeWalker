using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;

namespace CodeWalker.WinForms.Themes
{
    //the DESIGN.md look for ordinary forms and controls: colours and painting only, never bounds, parents or order.
    //the Windows theme puts back what each control had, so it looks native
    public static partial class ThemeStyle
    {
        //one property set by a dark theme, and how to take it back
        private sealed class Change
        {
            public Func<object?> Get = null!;
            public Action Restore = null!;
            public object? Applied;
        }

        private sealed class State
        {
            public Theme Theme = null!;
            public bool Hooked;
            public bool ItemsHooked;
            public readonly Dictionary<string, Change> Changes = new Dictionary<string, Change>();
            public ControlHook? Hook;
        }

        private static readonly ConditionalWeakTable<Control, State> States = new ConditionalWeakTable<Control, State>();
        private static readonly ConditionalWeakTable<Control, object> Kept = new ConditionalWeakTable<Control, object>();
        private static readonly ConditionalWeakTable<ToolStripItem, State> ItemStates = new ConditionalWeakTable<ToolStripItem, State>();
        private static readonly List<Func<Control, Theme, bool>> Stylers = new List<Func<Control, Theme, bool>>();

        //styles the root and everything in it, now and as controls are added; call again to change theme
        public static void Apply(Control root, Theme theme)
        {
            Style(root, theme, true);
        }

        //the code that owns this control sets its colours, leave them alone (its children are still styled)
        public static T KeepColours<T>(this T control) where T : Control
        {
            Kept.AddOrUpdate(control, control);
            return control;
        }

        //for control types of other libraries; return true when the control and its children are done with
        public static void AddStyler(Func<Control, Theme, bool> styler)
        {
            Stylers.Add(styler);
        }

        private static bool IsDark(Theme theme) => theme is DarkTheme;

        //the theme of a styled control, when it is a dark one
        private static Theme? DarkThemeOf(Control c) => (States.TryGetValue(c, out var s) && IsDark(s.Theme)) ? s.Theme : null;

        private static State GetState(Control c, Theme theme)
        {
            var state = States.GetValue(c, (k) => new State());
            state.Theme = theme;
            return state;
        }

        private static void Style(Control c, Theme theme, bool root)
        {
            if ((c is ThemeIgnorePanel) || (c is DockPanel) || (c is MdiClient)) return;
            var state = GetState(c, theme);
            var dark = IsDark(theme);
            if (!dark) Restore(state);

            foreach (var styler in Stylers)
            {
                if (styler(c, theme)) return;
            }

            if (!state.Hooked)
            {
                state.Hooked = true;
                if (!(c is PropertyGrid) && !(c is UpDownBase) && !(c is ToolStrip))
                {
                    c.ControlAdded += Control_Added;
                }
                c.ContextMenuStripChanged += Control_ContextMenuChanged;
                Hook(c, state);
            }
            if (c.ContextMenuStrip != null) Style(c.ContextMenuStrip, theme, false);

            if (c is ToolStrip strip)
            {
                StyleStrip(strip, state, theme);
                return;
            }
            if (c is Form)
            {
                ThemeNative.Apply(c, theme);
            }
            else if (c is ScrollableControl)
            {
                ThemeNative.Apply(c, theme); //scroll bars
            }

            if (dark) Paint(c, state, theme, root);
            state.Hook?.ThemeChanged(theme);

            if (c is ThemeListView listview)
            {
                listview.SetTheme(theme);
            }
            else if (c is ThemeTreeView treeview)
            {
                treeview.SetTheme(theme);
            }
            else if (c is ComboBox combo)
            {
                ThemeNative.Apply(combo, theme);
                if ((combo.DropDownStyle != ComboBoxStyle.Simple) && !Kept.TryGetValue(combo, out _))
                {
                    ThemeComboPainter.Attach(combo, theme, true);
                }
            }
            else if (c is PropertyGrid grid)
            {
                if (dark) StyleGrid(grid, theme);
            }
            else if (!(c is UpDownBase))
            {
                foreach (var child in c.Controls.Cast<Control>().ToArray())
                {
                    Style(child, theme, false);
                }
            }
            c.Invalidate();
        }

        private static void Control_Added(object? sender, ControlEventArgs e)
        {
            if ((e.Control != null) && States.TryGetValue((Control)sender!, out var state))
            {
                Style(e.Control, state.Theme, false);
            }
        }

        private static void Control_ContextMenuChanged(object? sender, EventArgs e)
        {
            var c = (Control)sender!;
            if ((c.ContextMenuStrip != null) && States.TryGetValue(c, out var state))
            {
                Style(c.ContextMenuStrip, state.Theme, false);
            }
        }

        private static void Restore(State state)
        {
            foreach (var change in state.Changes.Values)
            {
                if (Equals(change.Get(), change.Applied)) change.Restore(); //unless code has set it since
            }
            state.Changes.Clear();
        }

        private static void Set<T>(State state, string key, Func<T> get, Action<T> set, T value, Action? reset = null)
        {
            if (!state.Changes.TryGetValue(key, out var change))
            {
                var original = get();
                change = new Change { Get = () => get(), Restore = reset ?? (() => set(original)) };
                state.Changes.Add(key, change);
            }
            else if (!Equals(get(), change.Applied))
            {
                return; //set by code since
            }
            set(value);
            change.Applied = get();
        }

        private static bool IsExplicit(object c, string property) => TypeDescriptor.GetProperties(c)[property]?.ShouldSerializeValue(c) ?? false;

        //a colour of its own that is not a system colour was chosen on purpose: a swatch or a warning
        private static bool IsDeliberate(Control c, State state, string key, string property, Color color)
        {
            if (Kept.TryGetValue(c, out _)) return true;
            if (state.Changes.ContainsKey(key)) return false;
            return IsExplicit(c, property) && !color.IsSystemColor && (color != Color.Transparent);
        }

        private static void Back(Control c, State state, Color color)
        {
            if (IsDeliberate(c, state, "Back", "BackColor", c.BackColor)) return;
            Set(state, "Back", () => c.BackColor, v => c.BackColor = v, color, IsExplicit(c, "BackColor") ? null : c.ResetBackColor);
        }

        private static void Fore(Control c, State state, Color color)
        {
            if (IsDeliberate(c, state, "Fore", "ForeColor", c.ForeColor)) return;
            Set(state, "Fore", () => c.ForeColor, v => c.ForeColor = v, color, IsExplicit(c, "ForeColor") ? null : c.ResetForeColor);
        }

        //dark themes only
        private static void Paint(Control c, State state, Theme theme, bool root)
        {
            switch (c)
            {
                case Button button:
                    StyleButton(button, state, theme);
                    return;
                case TextBoxBase text:
                    Back(text, state, text.ReadOnly ? theme.RowBack : theme.Field);
                    Fore(text, state, text.ReadOnly ? theme.TextDim : theme.Fore);
                    if (text.Multiline) ThemeNative.Apply(text, theme); //scroll bars
                    return;
                case UpDownBase number:
                    Back(number, state, number.ReadOnly ? theme.RowBack : theme.Field);
                    Fore(number, state, number.ReadOnly ? theme.TextDim : theme.Fore);
                    return;
                case ListBox list:
                    StyleList(list, state, theme);
                    return;
                case ListView listview:
                    if (!(listview is ThemeListView))
                    {
                        Back(listview, state, theme.RowBack);
                        Fore(listview, state, theme.Fore);
                        ThemeNative.Apply(listview, theme);
                    }
                    return;
                case TreeView tree:
                    if (!(tree is ThemeTreeView))
                    {
                        Back(tree, state, theme.RowBack);
                        Fore(tree, state, theme.Fore);
                        Set(state, "Line", () => tree.LineColor, v => tree.LineColor = v, theme.HeaderLine);
                        ThemeNative.Apply(tree, theme);
                    }
                    return;
                case ComboBox:
                case PropertyGrid:
                    return;
                case TabPage page:
                    Back(page, state, theme.RowBack);
                    Fore(page, state, theme.Fore);
                    Set(state, "VisualBack", () => page.UseVisualStyleBackColor, v => page.UseVisualStyleBackColor = v, false);
                    return;
                case ProgressBar bar:
                    Back(bar, state, theme.Field);
                    Fore(bar, state, theme.Accent);
                    Set(state, "Classic", () => Classic.TryGetValue(bar, out var on) && on.Value, v => SetClassic(bar, v), true);
                    if (bar.Style != ProgressBarStyle.Marquee) Set(state, "Style", () => bar.Style, v => bar.Style = v, ProgressBarStyle.Continuous); //no blocks
                    return;
                case TrackBar track:
                    Back(track, state, theme.RowBack);
                    return;
                case SplitContainer split:
                    Back(split, state, theme.BarBack);
                    foreach (var panel in new[] { split.Panel1, split.Panel2 })
                    {
                        Back(panel, GetState(panel, theme), theme.RowBack);
                    }
                    return;
                case LinkLabel link:
                    Set(state, "Link", () => link.LinkColor, v => link.LinkColor = v, theme.Accent);
                    Set(state, "Visited", () => link.VisitedLinkColor, v => link.VisitedLinkColor = v, theme.Accent);
                    Set(state, "Active", () => link.ActiveLinkColor, v => link.ActiveLinkColor = v, theme.Fore);
                    Set(state, "DisabledLink", () => link.DisabledLinkColor, v => link.DisabledLinkColor = v, theme.MenuTextDisabled);
                    break;
                case CheckBox { Appearance: Appearance.Button } toggle:
                    StyleButton(toggle, state, theme);
                    return;
                case RadioButton { Appearance: Appearance.Button } toggle:
                    StyleButton(toggle, state, theme);
                    return;
            }
            if (c is SplitterPanel) return; //by its container
            if (root)
            {
                Back(c, state, theme.RowBack);
                Fore(c, state, theme.Fore);
                return;
            }
            //the rest takes its colours from the parent, unless a system colour was written into it
            if (IsExplicit(c, "BackColor") && c.BackColor.IsSystemColor) Back(c, state, theme.RowBack);
            if (IsExplicit(c, "ForeColor") && c.ForeColor.IsSystemColor) Fore(c, state, theme.Fore);
        }

        //progress bars only take their own colours without a visual style
        private static readonly ConditionalWeakTable<ProgressBar, StrongBox<bool>> Classic = new ConditionalWeakTable<ProgressBar, StrongBox<bool>>();

        private static void SetClassic(ProgressBar bar, bool classic)
        {
            if (!Classic.TryGetValue(bar, out var box))
            {
                Classic.Add(bar, box = new StrongBox<bool>());
                bar.HandleCreated += (s, e) => ApplyClassic((ProgressBar)s!);
            }
            box.Value = classic;
            if (bar.IsHandleCreated) ApplyClassic(bar);
        }

        private static void ApplyClassic(ProgressBar bar)
        {
            var classic = Classic.TryGetValue(bar, out var box) && box.Value;
            var name = classic ? "" : null;
            ThemeNative.SetWindowTheme(bar.Handle, name, name);
            ThemeNative.SetStaticEdge(bar.Handle, !classic);
        }

        private static void StyleButton(ButtonBase button, State state, Theme theme)
        {
            if (IsDeliberate(button, state, "Back", "BackColor", button.BackColor)) return;
            var visual = button.UseVisualStyleBackColor;
            Back(button, state, theme.ButtonBack);
            Fore(button, state, theme.Fore);
            Set(state, "VisualBack", () => button.UseVisualStyleBackColor, v => button.UseVisualStyleBackColor = v, false,
                state.Changes.ContainsKey("VisualBack") ? null : () => button.UseVisualStyleBackColor = visual);
            Set(state, "Flat", () => button.FlatStyle, v => button.FlatStyle = v, FlatStyle.Flat);
            Set(state, "Border", () => button.FlatAppearance.BorderSize, v => button.FlatAppearance.BorderSize = v, 0);
        }

        private static void StyleList(ListBox list, State state, Theme theme)
        {
            Back(list, state, theme.Field);
            Fore(list, state, theme.Fore);
            ThemeNative.Apply(list, theme);
            //drawn rows, for the selection; a checked list draws its own already, and so may code
            if ((list is CheckedListBox) || ((list.DrawMode != DrawMode.Normal) && !state.Changes.ContainsKey("DrawMode"))) { return; }
            if (list.DrawMode == DrawMode.Normal) { list.ItemHeight = RowHeight(list); }
            Set(state, "DrawMode", () => list.DrawMode, v => SetDrawMode(list, v), DrawMode.OwnerDrawFixed);
        }

        //as high as the native rows: a line of the font
        private static int RowHeight(ListBox list) => TextRenderer.MeasureText("Ag", list.Font, Size.Empty, TextFormatFlags.NoPadding).Height;

        //this makes a new handle: the selection, the scroll position and the place among the siblings stay
        private static void SetDrawMode(ListBox list, DrawMode mode)
        {
            if (!list.IsHandleCreated)
            {
                list.DrawMode = mode;
                return;
            }
            var top = list.TopIndex;
            var parent = list.Parent;
            var index = parent?.Controls.GetChildIndex(list) ?? 0;
            var selected = list.SelectedIndices.Cast<int>().ToArray();
            list.DrawMode = mode;
            foreach (var i in selected)
            {
                if (!list.GetSelected(i)) { list.SetSelected(i, true); }
            }
            list.TopIndex = top;
            parent?.Controls.SetChildIndex(list, index);
        }

        //the property grid look, usable on its own
        public static void StyleGrid(PropertyGrid grid, Theme theme)
        {
            var state = GetState(grid, theme);
            void Colour(string key, Func<Color> get, Action<Color> set, Color value) => Set(state, key, get, set, value);

            Back(grid, state, theme.RowBack);
            Colour("ViewBack", () => grid.ViewBackColor, v => grid.ViewBackColor = v, theme.RowBack);
            Colour("ViewFore", () => grid.ViewForeColor, v => grid.ViewForeColor = v, theme.Fore);
            Colour("ViewBorder", () => grid.ViewBorderColor, v => grid.ViewBorderColor = v, theme.RowBack);
            Colour("Line", () => grid.LineColor, v => grid.LineColor = v, theme.BarBack);
            Colour("Category", () => grid.CategoryForeColor, v => grid.CategoryForeColor = v, theme.Fore);
            Colour("Splitter", () => grid.CategorySplitterColor, v => grid.CategorySplitterColor = v, theme.BarBack);
            Colour("HelpBack", () => grid.HelpBackColor, v => grid.HelpBackColor = v, theme.RowBack);
            Colour("HelpFore", () => grid.HelpForeColor, v => grid.HelpForeColor = v, theme.Fore);
            Colour("HelpBorder", () => grid.HelpBorderColor, v => grid.HelpBorderColor = v, theme.BarBack);
            Colour("Selected", () => grid.SelectedItemWithFocusBackColor, v => grid.SelectedItemWithFocusBackColor = v, theme.Selection);
            Colour("SelectedFore", () => grid.SelectedItemWithFocusForeColor, v => grid.SelectedItemWithFocusForeColor = v, theme.SelectionText);
            Colour("Disabled", () => grid.DisabledItemForeColor, v => grid.DisabledItemForeColor = v, theme.TextDim);
            Colour("CommandsBack", () => grid.CommandsBackColor, v => grid.CommandsBackColor = v, theme.RowBack);
            Colour("CommandsFore", () => grid.CommandsForeColor, v => grid.CommandsForeColor = v, theme.Fore);
            Colour("CommandsBorder", () => grid.CommandsBorderColor, v => grid.CommandsBorderColor = v, theme.BarBack);
            Colour("Link", () => grid.CommandsLinkColor, v => grid.CommandsLinkColor = v, theme.Accent);
            Colour("ActiveLink", () => grid.CommandsActiveLinkColor, v => grid.CommandsActiveLinkColor = v, theme.Fore);
            Colour("DisabledLink", () => grid.CommandsDisabledLinkColor, v => grid.CommandsDisabledLinkColor = v, theme.MenuTextDisabled);

            var glyphSize = grid.LogicalToDeviceUnits(16);
            foreach (Control child in grid.Controls)
            {
                ThemeNative.Apply(child, theme);
                if (child.GetType().Name == "PropertyGridView") HookGridButtons(grid, child, theme);
                foreach (var scroll in child.Controls.OfType<ScrollBar>())
                {
                    ThemeNative.Apply(scroll, theme);
                }
                if (IsDark(theme) && (child is ToolStrip strip))
                {
                    StyleStrip(strip, GetState(strip, theme), theme);
                    //the grid's own button images are dark on dark: categorised, alphabetical, property tab (hidden), property pages
                    var images = strip.Items.OfType<ToolStripButton>().Zip(new[] { '\uE8FD', '\uE8CB', '\uE7C3', '\uE7C3' });
                    foreach (var (button, glyph) in images)
                    {
                        var item = ItemStates.GetValue(button, (k) => new State());
                        Set(item, "Scaling", () => button.ImageScaling, v => button.ImageScaling = v, ToolStripItemImageScaling.None);
                        Set(item, "Image", () => button.Image, v => button.Image = v, FileGlyphs.Glyph(glyph, glyphSize, theme.Icon));
                    }
                }
                else if (child is ToolStrip native)
                {
                    var nativeState = GetState(native, theme);
                    Restore(nativeState);
                    foreach (ToolStripItem item in native.Items)
                    {
                        if (ItemStates.TryGetValue(item, out var itemState)) Restore(itemState);
                    }
                }
            }
        }

        //the drop down and "..." buttons of the selected row paint white by themselves
        private static void HookGridButtons(PropertyGrid grid, Control view, Theme theme)
        {
            var state = GetState(view, theme);
            if (state.Hooked) return;
            state.Hooked = true;
            void Hook(Control? c)
            {
                if (c is Button button) _ = new GridButtonHook(grid, button); //it lives as long as the button
            }
            foreach (Control child in view.Controls)
            {
                Hook(child);
            }
            view.ControlAdded += (s, e) => Hook(e.Control);
        }

        private static void PaintGridButton(Button button, Graphics g, Theme theme)
        {
            var r = button.ClientRectangle;
            Fill(g, theme.HeaderBack, r);
            if (button.GetType().Name != "DropDownButton")
            {
                TextRenderer.DrawText(g, "...", button.Font, r, theme.Fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }
            var half = button.LogicalToDeviceUnits(4);
            var x = r.Width / 2;
            var y = (r.Height - half) / 2;
            var smoothing = g.SmoothingMode;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var pen = new Pen(theme.Fore, Math.Max(1.0f, half / 3.0f));
            g.DrawLines(pen, new[] { new Point(x - half, y), new Point(x, y + half), new Point(x + half, y) });
            g.SmoothingMode = smoothing;
        }

        //menus, toolbars, status bars, drop downs and context menus
        private static void StyleStrip(ToolStrip strip, State state, Theme theme)
        {
            if (!state.ItemsHooked)
            {
                state.ItemsHooked = true;
                strip.ItemAdded += Strip_ItemAdded;
            }
            if (IsDark(theme))
            {
                var mode = strip.RenderMode;
                var renderer = strip.Renderer;
                Set(state, "Renderer", () => strip.Renderer, v => strip.Renderer = v, (ToolStripRenderer)theme.ToolStripRenderer!,
                    () =>
                    {
                        if (mode == ToolStripRenderMode.Custom)
                        {
                            strip.Renderer = renderer;
                        }
                        else
                        {
                            strip.RenderMode = mode;
                        }
                    });
                Back(strip, state, theme.BarBack);
                Fore(strip, state, theme.Fore);
            }
            else
            {
                Restore(state);
            }
            foreach (ToolStripItem item in strip.Items)
            {
                StyleItem(item, theme);
            }
            strip.Invalidate();
        }

        private static void Strip_ItemAdded(object? sender, ToolStripItemEventArgs e)
        {
            if ((e.Item != null) && States.TryGetValue((Control)sender!, out var state))
            {
                StyleItem(e.Item, state.Theme);
            }
        }

        private static void StyleItem(ToolStripItem item, Theme theme)
        {
            var state = ItemStates.GetValue(item, (k) => new State());
            state.Theme = theme;
            if (!IsDark(theme)) Restore(state);
            if (item is ToolStripControlHost host)
            {
                if (IsDark(theme))
                {
                    Set(state, "Back", () => host.BackColor, v => host.BackColor = v, theme.Field);
                    Set(state, "Fore", () => host.ForeColor, v => host.ForeColor = v, theme.Fore);
                }
                if (host.Control is ComboBox combo) ThemeComboPainter.Attach(combo, theme, true);
            }
            else if (IsDark(theme) && item.BackColor.IsSystemColor && IsExplicit(item, "BackColor"))
            {
                //a light box on the dark strip: unset, so it takes the strip's colour whatever that becomes
                var designed = item.BackColor;
                Set(state, "Back", () => IsExplicit(item, "BackColor"), _ => item.BackColor = Color.Empty, false, () => item.BackColor = designed);
            }
            if (IsDark(theme) && (item is ToolStripSplitButtonFix split))
            {
                //the renderer fills a checked button, the system coloured outline only jars
                Set(state, "CheckedBorder", () => split.CheckedBorderColor, v => split.CheckedBorderColor = v, Color.Transparent);
            }
            if (item is ToolStripDropDownItem drop)
            {
                if (!state.Hooked)
                {
                    state.Hooked = true;
                    drop.DropDownOpening += Item_DropDownOpening;
                }
                if (drop.HasDropDownItems) Style(drop.DropDown, theme, false);
            }
        }

        private static void Item_DropDownOpening(object? sender, EventArgs e)
        {
            var item = (ToolStripDropDownItem)sender!;
            if (ItemStates.TryGetValue(item, out var state) && item.HasDropDownItems)
            {
                Style(item.DropDown, state.Theme, false);
            }
        }
    }
}
