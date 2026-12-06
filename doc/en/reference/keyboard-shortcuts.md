# Keyboard shortcuts

CharacterStudio keyboard shortcuts, grouped by editor and situation. Many shortcuts work only in a specific context, for
example only in **Edit** mode, only when the timeline is active, or only outside text fields. Each group states its
context.

General rules:

- When the cursor is in a text field, keys belong to the field: Ctrl+Z undoes typing, letters are typed, and Enter or Esc
  confirms or cancels the field's value. Tool shortcuts and project history do not apply at that moment.
- Fields that are confirmed with a key (frame duration, layer offset **X** and **Y**, character name and description,
  balloon settings) accept the value on Enter or when focus leaves the field; Esc restores the original value.
- Buttons with an underlined letter in their label can also be pressed with Alt + the underlined letter (access key; for
  example Alt+S for **Save**).
- Plus and minus work on both the main keyboard and the numeric keypad.

## Common document operations

These apply in the Character Editor, Script Editor and Package Editor, always to that editor's document.

| Shortcut | Action |
| --- | --- |
| Ctrl+N | new document (in the Character Editor, **New Character…**) |
| Ctrl+O | open a file; a character opens in the Character Editor, a script in the Script Editor, a package in the Package Editor |
| Ctrl+S | **Save** |
| Ctrl+Shift+S | **Save As…** – save to a new location |
| Esc | in the **Start Window**: close the window (the editors stay open) |

Undo and redo work differently in each editor; see the section for each editor.

## Character Editor

### Window and document

| Shortcut | Action |
| --- | --- |
| Ctrl+Z | **Undo** – undoes the last committed project edit (outside text fields) |
| Ctrl+Y, Ctrl+Shift+Z | **Redo** – reapplies an undone edit (outside text fields) |
| Alt+O | opens the **Open ▾** menu |
| Alt+D | **Decompile** |
| Alt+S | **Save** |
| Alt+A | **Save As…** |
| Alt+C | **Compile** |
| Alt+E | **Sheet** (sprite sheet export) |
| Alt+G | **GIF** (animated GIF export) |
| arrow keys | on a focused panel splitter: resize the **Animations** panel or the inspector |

Access keys work only with Alt. A letter alone never triggers a toolbar button, whatever element is active (an inspector
tab, a list, a button or the canvas). The exception is an open menu: there, pressing an item's underlined letter is
enough.

Undo and redo cover only committed edits. Pending drafts (for example unapplied frame transitions or mouth overlays) are
committed with **Apply** or discarded with **Revert**.

### Inspector tabs

| Where | Shortcut | Action |
| --- | --- | --- |
| **Playback** › **Animation requests**, animation field | Enter | selects the animation matching the typed text (or the first filtered one) |
| same place | Esc | closes the drop-down list |
| **Playback** › **Sequence**, step list | Delete | **Remove step** – removes the selected step |
| **States** › **Mapped animations** | Delete | **Remove mapping** – removes the selected mapping |

## Animation timeline

These apply when the timeline is active (click a frame). Editing the frame structure is available only in an editable
project.

| Shortcut | Action |
| --- | --- |
| ← → | previous / next frame |
| Ctrl+click, Shift+click | select multiple frames (for example for **Set ticks**) |
| Ctrl+D | **Duplicate Frame** – copy of the selected frame placed after it; image and sound assets stay shared |
| Delete | **Delete Frame** – delete the frame (at least one frame always remains; a frame targeted by a branch or exit route cannot be deleted) |
| Alt+← | **Move Earlier** – move the frame one position earlier |
| Alt+→ | **Move Later** – move the frame one position later |
| drag the right edge of a frame | change the frame duration (2 px = 10 ms) |
| right mouse button | frame context menu (add, copy, delete and move frames, set duration, comparison reference, transform and propagate a repair) |

Playback is controlled by the buttons below the timeline; they have no keyboard shortcuts.

## Canvas navigation

These apply to the Character Editor canvas in both **Preview** and **Edit** mode, including the reference panel in
**Side by side** comparison.

| Shortcut | Action |
| --- | --- |
| Ctrl+Plus | zoom in one step |
| Ctrl+Minus | zoom out one step |
| Ctrl+0 | **Actual size** – 1:1 view |
| Ctrl+9 | **Fit to view** – the largest zoom at which the whole canvas is visible |
| Ctrl+mouse wheel | zoom in or out at the pointer |
| mouse wheel | scroll up and down |
| Shift+mouse wheel | scroll left and right |
| middle-button drag | pan the canvas |
| Esc | while panning with the middle button: cancel the pan and return to the original position |

The zoom is shared by the canvas and the reference panel, and scrolling of both panels is synchronized.

## Image editing

These apply in **Edit** mode (for an ACS file opened read-only, in **Inspect** mode). Tool letters work anywhere in the
window, but not while a text field or drop-down list is active, and not with Ctrl or Alt. The
[indexed pixel editor](#indexed-pixel-editor) uses the same letters.

### Tools

| Shortcut | Tool |
| --- | --- |
| V | **Move layer** – move a layer by dragging |
| M | **Rectangle selection** – rectangular selection |
| W | **Select by color** – select by color |
| Shift+W | **Magic wand** – select a contiguous area of the same color |
| O | **Lasso** – freehand selection |
| P | **Pencil** – individual pixels |
| B | **Brush** |
| E | **Eraser** (writes the palette's transparent index) |
| I | **Eyedropper** – pick a palette color |
| G | **Flood fill** – fill a contiguous area |
| L | **Line** |
| U | **Rectangle** – rectangle outline |
| Shift+U | **Filled rectangle** |

For an ACS file opened read-only, only the selection tools work (M, W, Shift+W, O).

### Selection and brushes

| Shortcut | Action |
| --- | --- |
| Ctrl+A | **Select all** – select the whole canvas (when the canvas is active) |
| Ctrl+Shift+A | **Clear selection** |
| Ctrl+Shift+I | **Invert selection** |
| Shift+drag, Alt+drag | **Rectangle selection**: add to the selection, subtract from the selection |
| Shift+click, Alt+click, Shift+Alt+click | **Magic wand**: add, subtract, intersect with the selection |
| arrow keys (10 px with Shift) | move the selection when the canvas is active |
| `[` and `]` | decrease and increase the stroke size of the brush, the eraser and the brushes on the **Repair** tab |
| Alt+click | with the pencil, brush and other drawing tools: pick a color from the visible frame |
| Alt+click | with the **Clone brush** tool (**Repair** tab): set the clone source |
| Esc | cancel the stroke or drag in progress |

In the stroke size slider, the arrow keys change the size by 1 px and Page Up / Page Down by 8 px.

### Layers, comparison and transforms

| Where | Shortcut | Action |
| --- | --- | --- |
| **Move layer** tool, canvas active | arrow keys (10 px with Shift) | move the selected layer |
| **Move layer** while dragging | Esc | cancel the move |
| **Compare** tab, canvas active (click into it) | Page Up / Page Down | previous / next frame; the reference stays |
| **Transform** tab, canvas active | arrow keys (10 px with Shift) | move the transformed artwork |
| **Transform** tab | Esc | **Reset** – resets scale, offset and mirroring |
| **Frame Editor** › **Mouth overlays**, **Position on preview** | arrow keys (10 px with Shift) | move the whole mouth set |
| same place, buttons next to **Move set** | Shift+click | move by 10 px |

## Indexed pixel editor

Open the **Indexed pixel editor** window with **Edit Pixels…** (on the **Frame Editor** tab or in the **Image assets**
window) or by double-clicking a layer. It edits the shared image asset, so the change appears everywhere the image is
used. The **?** button in the window shows the same list of shortcuts.

| Shortcut | Action |
| --- | --- |
| P | **Pencil** |
| E | **Eraser** (the palette's transparent index) |
| G | **Fill** – fill a contiguous area (4 neighbors) |
| L | **Line** |
| U | **Rect** – rectangle outline |
| Shift+U | **Filled** – filled rectangle |
| M | **Select** – rectangular selection |
| V | **Move** – move the selection |
| Ctrl+A | select the whole image |
| Ctrl+Shift+A | clear the selection |
| Ctrl+C, Ctrl+X, Ctrl+V | copy, cut and paste the selection (within this image only) |
| Delete | erase the selection |
| arrow keys | move the pending preview (of a move or paste) by 1 px |
| Enter | confirm the pending move or paste (**Apply ↵**) |
| Esc | cancel the edit in progress or clear the selection (**Cancel Esc**) |
| Ctrl+Z | undo (history of the whole project) |
| Ctrl+Y, Ctrl+Shift+Z | redo (history of the whole project) |
| middle-button drag | pan the image |

The pixel editor has no brush; the B key does nothing there. Paste overwrites all indices, including the transparent one,
and is clipped at the image edges.

## Script Editor

Script Editor shortcuts work anywhere in its window (in the code, on the toolbar, in the lists on the left, in the
bottom panels and on the stage). Code editor shortcuts (Ctrl+F, Ctrl+H, Ctrl+G, F12, Ctrl+Space) pressed outside the
code first move focus to the code. Most code commands are also in the code context menu (right mouse button), each with
its shortcut; a right-click first moves the caret to the clicked position unless you click inside the selection.

### Files

| Shortcut | Command |
| --- | --- |
| Ctrl+N | new empty script (**New ▾** › **Empty script**) |
| Ctrl+O | open a script (**Open ▾** › **Open Script…**) |
| Ctrl+S | save (**Save**); for a script from a package, applies the text to the package in the Package Editor |
| Ctrl+Shift+S | save as (**As…**) |
| Ctrl+F4 | close the active script |
| Ctrl+Shift+O | go to the **Procedures** list (only when the script has a procedure); the arrow keys move through procedures, Enter or Esc returns focus to the code |

Toolbar buttons have access keys based on the underlined letter: Alt+N (**New ▾**), Alt+O (**Open ▾**), Alt+S
(**Save**), Alt+A (**As…**), Alt+R (**Run**), Alt+D (**Debug**), and while paused Alt+C (**Continue**).

### Writing code

| Shortcut | Command |
| --- | --- |
| Ctrl+Space | code completion (**Complete Word**); the list also opens automatically after a period and after a quotation mark in an animation or state name |
| Ctrl+Shift+Space | parameter information (**Parameter Info**); also opens automatically after `(`, `,` and after a space following the name of a called procedure |
| F12 | go to the definition of the name under the caret (**Go to Definition**) |
| Ctrl+G | go to a line (**Go to Line…**) |
| Ctrl+F | find (**Find…**); in the search panel, F3 finds the next match, Shift+F3 the previous one, Esc closes the panel |
| Ctrl+H | replace (**Replace…**); in the replace row, Enter in the **Find** field finds the next match, Enter in the **Replace** field replaces and finds the next one, Esc closes the row |
| Ctrl+/ | comment or uncomment the selected lines (**Toggle Comment**) |
| Ctrl+K, Ctrl+C | comment the selection (**Comment Selection**) |
| Ctrl+K, Ctrl+U | uncomment the selection (**Uncomment Selection**) |
| Ctrl+Z / Ctrl+Y | undo / redo (unlike the image editors, Ctrl+Shift+Z does not work in the code editor) |
| Ctrl+X, Ctrl+C, Ctrl+V | cut, copy, paste |
| Tab / Shift+Tab | indent / unindent (inserts spaces) |
| Alt+Shift+arrow keys, Alt+mouse drag | rectangular selection |
| Ctrl+Plus, Ctrl+Minus, Ctrl+mouse wheel | increase / decrease the editor font size (the size is remembered) |

While a script is running, the code is read-only; commands that change the text (replace, completion, comments) are
unavailable.


### Running and debugging

| Shortcut | Command |
| --- | --- |
| Ctrl+F5 | **Run**: run the selected entry procedure without breakpoints |
| F5 | **Debug**: run with breakpoints; when the script is paused, **Continue** |
| Shift+F5 | **Stop**: end the run |
| Ctrl+Shift+F5 | **Restart**: run the same copy of the script again as the last **Run** or **Debug** |
| F9 | breakpoint on the caret line (**Toggle Breakpoint**); clicking the left margin toggles a breakpoint on any line |
| F10 | **Step Over** (only when the script is paused) |
| F11 | **Step Into** (only when the script is paused) |
| Shift+F11 | **Step Out** (only when the script is paused) |

**Pause** has no keyboard shortcut. It is available only while the script is executing or waiting inside a procedure;
when a pause is pending, clicking **Pause** again cancels it.

In the bottom panels: on the **Watch** tab, Enter in the field below the list adds a new watch; on the **Breakpoints**
and **Events** tabs, double-clicking a row shows the corresponding line in the code.

## Package Editor

Document shortcuts work anywhere in the Package Editor window, even when the cursor is in a text field.

| Shortcut | Command |
| --- | --- |
| Ctrl+N | **New** – new package |
| Ctrl+O | **Open ▾ › Open Package…** |
| Ctrl+S | **Save** |
| Ctrl+Shift+S | **Save As…** |
| Ctrl+B | **Build…** – build the package |
| F7 | **Validate ▾ › Deep** – full validation |

| Where | Key | What it does |
| --- | --- | --- |
| Package contents tree | Delete | removes the selected item (like the trash icon; first lists the scripts that use it) |
| Package contents tree | Enter | opens the selected script in the Script Editor (**Open in Script editor**) |
| **Diagnostics** tab | Enter | goes to the item of the selected message; for a script error, opens the script at the error line (like a double-click) |
| Single-line field in the properties panel | Enter | applies the typed value (otherwise it is applied when focus leaves the field) |

Toolbar buttons have Alt access keys: Alt+N **New**, Alt+O **Open ▾**, Alt+S **Save**, Alt+A **Save As…**, Alt+D
**Add ▾**, Alt+V **Validate ▾**, Alt+B **Build…**. In an open menu, select an item by its underlined letter, for example
S, C, D in the **Validate ▾** menu (**Structure**, **Content**, **Deep**) or R (**Resource files…**) and T (**New text
resource**) in the **Add ▾** menu.

The Package Editor has no Undo command. A rejected edit (for example a second variant in the same language) is never
applied, and to keep a copy of the current state, use **Save As…**.
