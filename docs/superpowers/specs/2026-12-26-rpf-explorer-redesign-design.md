# RPF Explorer redesign - design

Date: 2026-12-26. Status: awaiting review.

## Goal

The CodeWalker RPF Explorer gets the styling and theme of the CodeX explorer (`VI_Stuff/CodeX`, contract in its `DESIGN.md`).
Behaviour does not change.

Decided by the user: styling and theme only, no preview panel.

Success:

- Next to CodeX at the same scaling, the explorer has the same palette, row heights, toolbar, tree and header layout.
- Every menu item, context menu item, shortcut and drag and drop path that exists today still works.

## Scope

In scope: the look of `ExploreForm` and the themed controls it needs.

Out of scope:

- The CodeX preview panel, background search, and remembered window size and pane widths.
- The look of the viewer windows (model, texture, meta, hex) and of the main CodeWalker app.
- CodeX-only tools, and any change to RPF reading, import, export, search or defragment logic.

## Approach

Port the CodeX themed controls into `CodeWalker.WinForms` and restyle the existing `ExploreForm`.

Rejected: copying the CodeX form (pulls in its engine and loses CodeWalker features) and rebuilding in Avalonia (much larger,
and cannot reuse the CodeX controls).

## 1. Theme layer

New folder `CodeWalker.WinForms/Themes/`, namespace `CodeWalker.WinForms.Themes`, ported from CodeX:

| File | Role |
|---|---|
| `Theme.cs` | palette tokens, `DarkTheme`, `WindowsTheme`, `Theme.Apply` |
| `ThemeNative.cs` | dark title bar and native scroll bars |
| `ThemeListView.cs` | owner-drawn virtual file list |
| `ThemeTreeView.cs` | owner-drawn folder tree |
| `ThemeToolStripRenderer.cs` | menus, toolbar, status bar |
| `FileGlyphs.cs` | file type icons and toolbar glyphs, drawn at the current scaling |

Adaptations:

- `Theme` takes the theme name from its caller. It does not read settings, so `CodeWalker.WinForms` keeps no dependency on
  the main project.
- `FileTypeIcon` is copied next to `FileGlyphs`. The current image index N maps to icon N+1, except 0, which is the
  CodeWalker icon.
- The tree is ported without multi-select and check boxes, which the explorer does not use. The existing `TreeViewFix` is left
  alone because other forms use it.
- `ToolStripSpringTextBox` gains the CodeX width fixes and keeps CodeWalker's own null guard.

A `DESIGN.md` in the CodeWalker root records the palette, type, sizes and explorer sections of the CodeX contract, and states
that it currently covers the RPF Explorer only.

### Theme choice

- View > Theme offers **Dark** and **Windows**. Blue and Light are removed from the explorer.
- Dark is the default. The choice moves to a new setting, `RPFExplorerTheme`. The old default was `Windows`, so a saved
  `Windows` may never have been chosen on purpose; with the new setting everyone starts on Dark once.
- `ExplorerWindowTheme` stays declared so that old settings files still load. The explorer stops using it.
- Switching applies immediately, with no "please reopen" message.

## 2. Explorer window

Lengths are logical pixels at 96 dpi and always go through `LogicalToDeviceUnits`.

- **Menu row**, 29 high. Edit mode toggle at the right end.
- **Toolbar**, 40 high. Back, Forward, Up and Refresh glyph buttons, then the location box, then the search box, 325 wide with
  its mode button (global search or filter) at the right end. Right-clicking Back, Forward or Up opens the history list.
- **Folder tree.** Header strip "Folders" with a collapse-all button, the same height as the file list header. 25 high rows,
  chevrons, open and closed folder icons, hover and selection fills. No horizontal scroll bar; clipped names show in a tooltip.
- **File list.** 25 high striped rows, Attributes and Path dimmed. Columns fit the available width until the user drags one.
  Large icons, small icons and list views stay.
- **Empty states**, in dim text where the first row would be: loading, empty folder, no matches.
- **Edit mode bars**, 26 high, above the file list: a warning for base game files, a notice for the mods folder. The
  base game bar keeps the "Copy to mods folder" button.
- **Status bar**, 26 high: messages at the left; item count, selected count and size at the right.

These CodeWalker-only features stay where they are in the menus: Extract All, Import FBX, New YTD, Defragment, JenkGen, JenkInd,
Asset Converter, Old RPF Browser, Audio Explorer, Weapon Viewer, Configure Game and the FiveM resource folders.

### Scaling

`CodeWalker.RPFExplorer/Program.cs` sets `HighDpiMode.SystemAware`, so text is sharp at 150 %. This also applies to viewer windows
opened from that exe, so those are checked at 150 % for clipped controls. `CodeWalker.exe` is unchanged: the same call is commented
out there, and switching it on would affect every window in the app.

## 3. Testing

Automated, in `CodeWalker.WinForms.Tests` (xUnit, STA). New tests come before the code they cover:

- theme lookup, including unknown names; every file type maps to an icon
- column fitting
- the existing explorer tests still pass unchanged

By hand, against a real game folder:

- side by side with CodeX at 100 % and 150 %, in the Dark and Windows themes, including switching between them
- each menu, context menu, shortcut and drag and drop path; edit mode in base and mods folders
- opened from `CodeWalker RPF Explorer.exe`, `CodeWalker.exe explorer`, the menu form and the world view

## Order of work

1. Theme layer and `DESIGN.md`
2. Explorer window restyle
3. Full check

## Risks

- **Scaling.** `SystemAware` can expose layout faults in old viewer windows. If they are bad, the call is removed and the explorer
  is left as sharp as it is today.
