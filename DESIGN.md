# CodeWalker - design contract

This contract covers the RPF Explorer, the texture dictionary window, the project window with its panels, and the shared
layer for ordinary forms. The viewers (model, meta, hex), tools and world view keep their own look until they use that layer.

It is adapted from the CodeX contract: flat, neutral grey, no preview panel.

All lengths below are logical pixels at 96 dpi: always go through `LogicalToDeviceUnits`, never raw pixels.

## Palette

Neutral greys only: R = G = B for every surface. Colour is reserved for icons, selection, the accent and warnings.
Controls read these from `Theme` (`CodeWalker.WinForms/Themes/Theme.cs`, the dark theme). No colour literals in controls:
add a token instead. The Windows theme fills the same tokens with system colours.

| Token | Hex | Where |
|---|---|---|
| bar | `#2D2D2D` | menu row, toolbar, status bar, splitter |
| surface | `#202020` | lists, trees, odd rows |
| field | `#2A2A2A` | text boxes and value boxes on a surface; 1 px border `#3A3A3A` |
| row-alt | `#282828` | every second row of a file list |
| header | `#353535` | column headers, list headers, buttons on a surface |
| line | `#2A2A2A` | column lines in rows; `#454545` between header cells and toolbar groups |
| row-hover | `#333333` | hovered row; `#3D3D3D` for a hovered button or toolbar item |
| selection | `#2F4F73` | selected rows with focus, checked toggles |
| selection-idle | `#3D3D3D` | selected rows without focus |
| accent | `#6C9FD6` | links, focus border, slider fill, checked check box; `#86B3E3` under the pointer |
| check-border | `#707070` | outline of an unchecked check box or radio button; `#969696` hovered |
| check-disabled | `#4A4A4A` | fill of a disabled check box that is on, disabled slider fill |
| field-hover | `#323232` | hovered check box, radio button or drop-down; its border `#565656` |
| button-edge | `#464646` | outline of a button, slider channel |
| text | `#E4E4E4` | names, values, menus |
| text-dim | `#A0A0A0` | labels next to values, secondary columns, status messages, empty states |
| text-hint | system grey | placeholder text (`TextBox.PlaceholderText` has no colour of its own) |
| text-disabled | `#6A6A6A` | disabled menu items, buttons and glyphs |
| edited | `#FFB840` | a value or file with unsaved edits |
| warn | `#FF8F75` | errors and destructive actions |

Icon colours: folder `#F4C660`, archive `#8CA9C9`, plain file `#B5B5B5`; the other file kinds are the same page shape in a
muted tint plus a simple mark (`CodeWalker.WinForms/Themes/FileGlyphs.cs`). Toolbar and tree icons are drawn in `#D0D0D0`;
a second colour only where it carries meaning (add green `#7CC48A`, delete red `#E07A7A`, folder yellow, accent for the
active part).

## Type

Segoe UI 9 pt everywhere, regular weight; semibold only for the name of the selected item and for section titles. Numbers and
hashes use the same face, not a monospace one. Toolbar glyphs come from Segoe Fluent Icons, falling back to Segoe MDL2
Assets.

## Shared sizes

| Element | Value |
|---|---|
| toolbar | 40 high; glyph buttons 30 x 28, glyph 16 to 18; text boxes 26 high with 10 inset |
| header strip (columns, lists) | same height everywhere, about 29 |
| rows (lists and trees) | 25 high |
| row icon | 16 to 18 wide, starts 11 from the left edge; the name starts at 38 |
| status bar | 26 high, text starts 11 from the left edge |
| buttons on a surface | 26 high, header fill, 1 px button-edge outline, 10 side padding |
| radius | 4 on buttons, boxes, drop-downs and highlights; 3 on check boxes; 8 on panels over the 3D view (`ThemeShapes`) |
| popups | menus and open drop-downs take the small Windows 11 corners; square on Windows 10 |

Panels run edge to edge: no padding or borders around lists. No etched or bevelled lines anywhere. Corners show what is
behind the control and are always anti-aliased.

## Explorer window

| Element | Value |
|---|---|
| menu row | 29 high |
| search box | 325 wide, includes the search mode button at its right end |
| edit mode warning bar | 26 high, full width above both lists, dark red for base game files; icon 16 at 11, text at 38, both centred vertically |

Folder list: same rows, icons, hover and selection as the file list, without stripes. A header strip in the header colour
lines up with the column header of the file list. Expand arrows are chevrons; an expanded folder shows the open folder icon.
No horizontal scroll bar: long names end in an ellipsis and show in full in a tooltip.

## Texture window

Same palette, type and sizes; the theme is the explorer's, read when the window opens.

| Element | Value |
|---|---|
| menu row, toolbar, status bar | as in the explorer; toolbar: save (split), then add, remove, replace |
| texture list | flat rows with the image icon, size column dimmed; name takes the free width until a column is dragged |
| header strip on the right | header colour, as high as the list's column header; tabs Texture and Details at the left, Name and its field at the right, the field as high as the strip allows |
| tabs | active: text and a rounded 3 high accent bar at the bottom, 6 in from the sides; others text-dim; header-hover fill under the pointer |
| bottom bar | 40 high, bar colour: Mip drop-down ("0: 1024 x 1024") at the left, Zoom at the right |
| preview | checkerboard of surface and header colour, 8 squares |
| minimum size | 660 x 420 client; list at least 220, preview side at least 420 |

## Forms and panels

`ThemeStyle.Apply(root, theme)` styles an existing form from the outside; the app calls it as `AppTheme.Apply(form)`, which
also carries the one theme setting. It paints and recolours, and never moves, resizes or re-parents a control. A colour set
by code on purpose stays (swatches, warnings); `KeepColours()` marks a control whose colours the layer must not touch.
Controls added later are styled too. A context menu that is not assigned to a control needs its own `Apply`.

| Element | Value |
|---|---|
| surface | forms, pages, lists and trees use surface; boxes use field; read-only boxes surface with text-dim |
| buttons | header fill, radius 4, button-edge outline; hover, pressed, disabled and focus differ |
| check boxes, radio buttons | accent fill with a dark tick or dot when on; keyboard focus is an accent ring, not the hover look |
| drop-downs | rows 24 high, inset rounded highlight, a 3 wide accent bar on the current value |
| list boxes | inset rounded selection, selection-idle without focus |
| sliders | channel 4 high, accent up to a round 16 thumb, no tick marks |
| tabs | as in the texture window; the focus rectangle shows only with keyboard cues |
| project window | menu row 29, toolbar 40 with glyphs, tree rows as in the explorer |
| dock chrome | neutral greys; the active document tab has a 2 high accent line |

Sizes set in code go through `LogicalToDeviceUnits`; designer sizes are left to autoscaling. A custom canvas draws in 96
dpi units under one scale transform.

A panel docked below its design size scrolls instead of squashing its anchored controls; one that is a single docked
fill control overrides `ScrollsWhenSmall`. Layouts assume `AnchorLayoutV2`, which the exes and the WinForms tests set.

## Panels over the 3D view

The tools panel, toolbar, console, marker panel and subtitle float over the picture with rounded corners
(`ViewPanelStyle.Round`): a region cuts them and a 1 px line just inside hides its steps. Nothing inside may lie over that
line. The World tab sets its rows in code: 26 apart, groups 10 further.

## States

A list with no rows says why, in text-dim, where the first row would be: loading, searching, empty folder, no matches.
Hover, pressed, focused, disabled and checked are all visible and all different.
