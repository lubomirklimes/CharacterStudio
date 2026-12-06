# Editing an existing character and its animations

In this tutorial, you take the finished panda from [Tutorial 1](01-character-tutorial.md), create an editable project
from it and add a new `WaveWink` animation: the panda waves and winks at the end. Along the way, you work with frames,
layers and images, add a Czech name and description for the character, check the project and compile a new ACS file
without changing the original one.

This tutorial takes about 45 minutes.

## What you need

- CharacterStudio.
- The finished panda [`doc/examples/completed/Panda.acs`](../examples/completed/Panda.acs) (or `Panda.acs` from
  Tutorial 1).
- Two small eyelid images for the wink from the [`doc/examples/character`](../examples/character/) folder:
  `wink-half.png` (half-closed eye) and `wink-closed.png` (closed eye). Both are 36 × 43 pixels and use only colors from
  the panda palette.
- A working folder, for example `D:\Tutorial`. Copy `Panda.acs` and both images into it.

At the end of the tutorial, the working folder contains a `Panda-v2` project and a `Panda-v2.acs` file. The original
`Panda.acs` stays unchanged.

## 1. Opening an ACS file read-only

1. In the **Start Window**, click **Open…** (or in the Character Editor use **Open ▾** › **Open File…**, Ctrl+O) and
   select `Panda.acs`.
2. The character opens read-only. You can tell by several things:
   - the status bar starts with **Original ACS**,
   - the switch above the canvas offers **Inspect** instead of **Edit**, with a lock icon next to it (**Read-only ACS**;
     in a wide window also with text),
   - the **Frame Editor** tab shows only information about the selected frame (**Sound**, **Exit route**,
     **Branches**), the sentence *Original ACS files are read-only.* and a **Decompile…** button,
   - there is no bar with frame editing buttons above the timeline.

You can still examine the ACS file thoroughly: play animations, browse frames, check frame durations and read the
character information on the **Properties** tab. **Inspect** mode offers the **Tools** (selection tools only),
**Compare** and **Diagnostics** tabs, so you can compare and analyze frames too; the drawing tools and the **Transform**
and **Repair** tabs are disabled. None of this changes the file.

## 2. Decompiling to a project

To edit the character, you need to create a project from it, that is, a folder with editable data. This step is called
*decompiling*.

1. On the toolbar, click **Decompile**.
2. The **New project folder** dialog opens. Leave the working folder as the **Parent folder**, and in the **Project
   folder name** box keep the suggested name `Panda-project`. Click **Create project**.
3. CharacterStudio creates a new folder, saves the project to it, loads it again and reports
   *Decompiled and independently loaded: …* in the status bar. The status bar now starts with **Editable project**, and
   a bar with frame editing buttons has appeared above the timeline.

Decompiling never overwrites an existing folder and does not change the `Panda.acs` file. If you need the project
again, you can recreate it from the original file at any time.

## 3. Save and Save As

You keep the `Panda-project` folder as a faithful copy of the original character and edit a copy of it instead:

1. Click **Save As…** (Ctrl+Shift+S).
2. In the **New project folder** dialog, replace the suggested name `Panda-project-edited` with `Panda-v2` and click
   **Create project**.
3. The status bar reports *Saved and standalone-validated: …*. From now on, you work with the `Panda-v2` project; the
   `Panda-project` folder stays unchanged.

**Save** (Ctrl+S) then saves changes to the currently open project. You can recognize unsaved changes by the asterisk in
the window title and the text *\* (unsaved)* in the status bar. For details about saving, see
[Files and settings](reference/files-and-settings.md#save-and-save-as).

## 4. A new animation as a copy of an existing one

You won't change the `Wave` animation. Make a copy of it and edit that instead:

1. In the **Animations** list, select `Wave`.
2. Click the **Duplicate animation** button (the second button in the top row). The **Duplicate animation** dialog
   suggests the name `Wave copy`; confirm it with **Duplicate**. The copy has the same frames and shares images and
   sounds with the original.
3. With the copy selected, click **Rename animation**, type `WaveWink` and confirm with **Rename**.

The result of the last action appears below the list, for example *Renamed to 'WaveWink'.* Animation names must be
unique regardless of capitalization. The list is always sorted alphabetically; this does not change the order of the
animations in the file.

Try deleting too: select `Greet` and click **Delete animation**. Nothing is deleted, because the `Showing` state uses
the animation. The message *Cannot delete animation 'Greet': mapping 1 of state
'Showing' references it.* appears below the list. An animation that nothing refers to
is deleted; you can bring it back with undo (Ctrl+Z).

## 5. Frames: adding, copying, moving and deleting

You add the wink at the end of the animation. The result will be five final frames: open eye, half-closed, closed,
half-closed and open again.

1. Select the `WaveWink` animation, scroll the timeline to the right and click the last frame, **Frame 33**.
2. Press Ctrl+D (**Duplicate frame**). Its copy, **Frame 34**, is added after frame 33. The same action is available on
   the bar above the timeline and in the frame's context menu (right-click, **Duplicate Frame**).
3. Try an empty frame too: in the context menu of frame 34, choose **Add Frame After**. The new frame 35 has no layers,
   so according to the **Frame Editor** tab it keeps showing the previous image (*No layers — this frame keeps showing
   the previous image.*). You don't need this frame: with frame 35 selected, press Delete (**Delete Frame**).

Ctrl+D, Delete, Alt+← and Alt+→ work when the timeline is active (just click a frame). The Left and Right arrow keys
move between frames. You cannot delete the last remaining frame of an animation or a frame targeted by a branch or exit
route of another frame ([Tutorial 6](06-character-behavior-tutorial.md)).

## 6. Importing the eyelid images

The eyelids are separate small images. You import them into the character in the **Image assets** window:

1. On the **Frame Editor** tab, in the **Layers** section, click **Image Assets…**.
2. In the **Import PNG files as new images** section, click **Choose PNG files…** and select both files,
   `wink-half.png` and `wink-closed.png`.
3. Check the conversion options:
   - **Exact palette colors only** – every opaque color of the PNG must already exist in the character palette. Both
     images were prepared from the panda colors, so the conversion is exact. For your own images, you can choose
     **Convert to nearest palette color**; the palette never changes.
   - **Refuse partial alpha** – an ACS file knows only fully transparent and fully opaque pixels. Images with
     semi-transparent edges are refused; with **Opaque when alpha ≥** you convert them based on a threshold.
   - Leave **Trim transparent margins** turned off. Trimming the transparent margins would move the image origin, and
     you would have to adjust the layer offset.
4. In the **PNG samples** and **Indexed conversion** preview, check that nothing appears in magenta (magenta marks pixels
   the conversion would refuse), and click **Apply import**.

![Image assets window importing two PNGs](../images/character/image-assets.png)

Two new images named after the files are added to the library: `wink-half` and `wink-closed`. The import does not
change any frame or the palette, and the whole import is a single undo step. Close the window.

Every image in the library is shared: any number of layers and frames can use it. That's why the window offers
**Duplicate** (a copy you can edit without changing the other uses) and **Edit Pixels…** (an edit that takes effect
everywhere the image is used). In the **New blank image** section, you create an empty transparent image of a given
size; **Use on selected layer** displays the selected image in the selected layer of the frame, and **Use for mouth
shape** offers it for a mouth shape ([Tutorial 6](06-character-behavior-tutorial.md#8-mouths-animations-for-speaking)).
The pixel editor is described in [Tutorial 5](05-animation-repair-tutorial.md); for keyboard shortcuts, see the
[shortcut reference](reference/keyboard-shortcuts.md#indexed-pixel-editor).

## 7. Layers: an eyelid over the face

A frame can compose its picture from several *layers*. Each layer displays one image from the library at a given
position (**X**, **Y** in canvas pixels). Each panda frame has one layer with the whole figure; you add the eyelid as a
second layer above it.

1. In the timeline, select **Frame 34**.
2. In the **Layers** section, click the first icon (**Add layer**, tooltip *Add a layer showing a chosen image*) and in
   the **Add layer showing…** menu choose `wink-half`. The new layer is inserted on the first row, that is, in front,
   and starts at coordinates 0, 0 – for now, the eyelid is in the top-left corner of the canvas.
3. With the new layer selected, type `277` in the **X** box, but don't confirm yet. Notice that **Save** and
   **Compile** are grayed out: the value you are typing is only a *draft* so far and has not been written to the
   project. Press Esc to discard the draft; the box returns to its original value.
4. Type `277` in the **X** box again and `180` in the **Y** box, and confirm with Enter. The eyelid now exactly covers
   the panda's right eye.

![Eyelid layer in the Layers section](../images/character/edit-layers.png)

Try the layer order: **Draw layer later** (down arrow) moves the eyelid below the panda's body, and the eyelid
disappears because the body covers it. **Draw layer earlier** (up arrow) brings it back to the front. The first row in
the list is always in front.

You can also move layers directly on the canvas: in **Edit** mode, choose the **Move layer** tool (V) and drag the
layer or move it with the arrow keys (with Shift by 10 pixels). Other buttons in the **Layers** section copy the selected
layer (**Duplicate layer**) or remove it (**Remove layer**); removing a layer does not delete the image from the
library.

### Undo, redo and drafts

Every confirmed edit is one step in the project history:

- Ctrl+Z moves the layer offset back to 0, 0, and Ctrl+Y (or Ctrl+Shift+Z) redoes it. The arrow buttons on the toolbar
  do the same. The keyboard shortcuts don't work while the cursor is in a text box; there, Ctrl+Z undoes typing.
- Values confirmed with Enter (frame duration, **X** and **Y**, character name) are also confirmed when you leave the
  box. Esc discards the value you are typing.
- Some parts of the inspector collect several changes at once and have their own **Apply** and **Revert** buttons:
  frame transitions, mouths and animation return ([Tutorial 6](06-character-behavior-tutorial.md)). Until you apply or
  discard the draft, you cannot save or compile the project (**Save** and **Compile** are grayed out). An orange note
  below the sections of the **Frame Editor** tab tells you what to do, for example *Layer draft - Apply or
  reselect the layer before saving.*

## 8. Replacing an image and moving a frame

You create the closed eye from a copy of the frame with the half-closed eye:

1. With frame 34 selected, press Ctrl+D. Frame 35 is created with the same two layers.
2. In frame 35, select the eyelid layer (first row) in the **Layers** section and choose `wink-closed` in the
   **Replace image** box. The replacement takes effect immediately and is a single undo step. The **X**, **Y** offset
   stays, because both eyelid images have the same size.
3. Select frame 34 again and press Ctrl+D. The copy of the half-closed eye is inserted right after frame 34, that is,
   before the closed eye. Move it one position to the right with Alt+→ (**Move Later**). The order is now: 34
   half-closed, 35 closed, 36 half-closed.
4. Finally, select frame 33 (open eye), press Ctrl+D and move the new copy (frame 34) to the very end: press Alt+→ three
   times. The animation ends with frame 37 with an open eye.

Moving frames changes only their order; the images, sounds and other frame settings stay. If another frame refers to
the moved frame with a branch or exit route, CharacterStudio updates the reference.

## 9. Frame duration

The wink should be fast, with the closed eye a bit longer:

1. Click frame 34 to select it, and Ctrl+click frame 36. The bar above the timeline shows **2 selected**.
2. Type `6` in the box next to it and click **Set ticks**. Both frames now last 60 ms.
3. Select frame 35. On the **Frame Editor** tab, type `30` in the duration box in the header and press Enter (300 ms).
4. Select frame 37. This time, set the duration by dragging the right edge of the frame in the timeline: dragging left
   shortens the frame, dragging right lengthens it (about 10 ms per 2 screen points). Set about 200 ms, then type the
   exact value `20` in the box in the header.

Start playback. The panda waves, stands for a moment and winks. The time on the timeline (for example
`2970 ms + 60 ms`) and the line below the playback buttons show where you are in the animation.

## 10. Exporting an animation as a GIF and a sprite sheet

You can save the finished animation as an image, for example for the web or for review in another program:

1. With the `WaveWink` animation selected, click **GIF** on the toolbar. The dialog suggests a name based on the project
   and animation (`Panda-v2-WaveWink.gif`); save the file to the working folder. The status bar reports
   *Exported GIF WaveWink: … frames → …*. If the export had to adapt something to the GIF format, it adds a note, for
   example that it lengthened frames shorter than 20 ms to 20 ms or skipped frames with zero duration.
2. Click **Sheet** (suggested name `Panda-v2-WaveWink.png`). This creates a single PNG with all frames of the animation
   side by side in a grid (a sprite sheet). The status bar reports *Exported WaveWink: 37 frames → …*.

Exports use the standard save dialog: if you choose an existing file, the dialog asks whether to overwrite it. To export
individual frames as separate PNGs, use the `export-frames` command on the command line ([CLI](reference/cli.md)).

## 11. A Czech name and description

An ACS file can contain the character name and description in several languages. Applications that use the character
choose the language based on their settings.

1. Open the **Properties** tab and expand the **Character** section. The **Language** box contains only
   `English (United States) (1033)` so far.
2. In the box next to **Add language**, type `cs-CZ` (or the numeric code `1029`) and click **Add language**. The
   language `Czech (Czechia) (1029)` is added with a copy of the current name.
3. With Czech selected, keep `Panda` as the **Name** and type `Přátelská panda
   z návodů CharacterStudia.` in the **Description** box. Confirm with Enter.
4. Switch **Language** back to English and type `A friendly panda from the CharacterStudio
   tutorials.` as the **Description**.

To remove a language, click **Remove**; a character always keeps at least one.

## 12. Checking the project before compiling

CharacterStudio checks the project continuously. You find the result on the **Properties** tab in the last, collapsed
section. Its heading shows a summary, for example **Checks · No problems found**.

See how the checks react to an error:

1. On the **States** tab, select the `Hiding` state, select `Goodbye` in the **Mapped animations** section and press
   Delete (**Remove mapping**).
2. Go back to the **Properties** tab. The checks heading changes to **Checks · 1 warning**. When you expand it, you see
   the row *No Hiding state maps to an animation; Hide removes the character without an animation.* and below it the
   explanation *The character compiles. Click a row to go to it.*
3. Click the row. CharacterStudio switches to the **States** tab, where the problem needs to be fixed.
4. Restore the mapping by pressing Ctrl+Z.

Checks have three levels. Errors prevent compilation, because the resulting file would not be valid. Warnings and
runtime notes do not prevent compilation; they point out something that will probably behave differently than you
expect. The checks cover the structure of the character (states, animations, references, sounds, palette), not the
quality of the artwork. The artwork is checked by the **Diagnostics** tab in **Edit** mode
([Tutorial 5](05-animation-repair-tutorial.md)).

## 13. Saving and compiling a new ACS file

1. Click **Save** (Ctrl+S).
2. Click **Compile**. The *Compile current project to a NEW ACS file* dialog suggests the name `Panda-v2-compiled.acs`;
   change it to `Panda-v2.acs` and save it to the working folder.
3. When it finishes, the status bar reports *Compiled and ACS-reader validated: …*. During longer operations
   (compiling, saving, exporting), the status bar shows a **Cancel** button that cancels the operation; incomplete output
   is not written.

If you accidentally choose `Panda.acs`, CharacterStudio refuses to compile and reopens the dialog with a free name
(`Panda-2.acs`); compilation never overwrites an existing file
([Tutorial 1](01-character-tutorial.md#8-compiling-to-an-acs-file)). Compilation includes all confirmed edits, even if
the project is not saved yet.

## 14. Checking the result

1. Open `Panda-v2.acs` (**Open ▾** › **Open File…**). If the project has unsaved changes, CharacterStudio first asks
   whether to save them.
2. In the **Animations** list, select `WaveWink` and play it.
3. For a file opened read-only, the **Properties** tab shows the name and description of the first language (English).
   Both language versions are stored in the file; when you open the `Panda-v2` project, you switch between them with the
   **Language** box. On the command line, `characterstudio inspect Panda-v2.acs` lists them (the `names` field).

Done: `Panda-v2.acs` contains five animations, the wink, and the name and description in two languages. You can keep
editing the `Panda-v2` project and compile another version from it at any time.

## What's next

- [Tutorial 5](05-animation-repair-tutorial.md): batch import of animations, alignment and frame repair.
- [Tutorial 6](06-character-behavior-tutorial.md): transitions between animations, speaking, mouths and sounds.
- [Keyboard shortcuts](reference/keyboard-shortcuts.md) and [Files and settings](reference/files-and-settings.md).
- Validation and compilation from the command line: [Tutorial 9](09-cli-tutorial.md).
