# Creating your own animated character

In this tutorial, you create a panda character with four animations in the **Character Editor**. You change the duration
of one frame, set what the panda does when it is shown, hidden and idle, and finally compile it to a `Panda.acs` file.
You will use this file in [Tutorial 2](02-script-tutorial.md) and [Tutorial 3](03-package-tutorial.md).

This tutorial takes about 20 minutes.

## What an animated character is

An animated character is a small cartoon figure that appears on the screen, waves, says something in a speech balloon
and disappears again. Everything it can do is stored in an **ACS** file:

- **Images** – the individual drawings of the character.
- **Animations** – named sequences of frames, for example `Wave`. Each frame displays one or more images for a set
  amount of time.
- **States** – named situations, for example `Showing` (the character is appearing) or `Hiding` (the character is
  disappearing). You assign each state the animation the character plays in that situation.
- **Palette** – a list of up to 256 colors that all of the character's images are made of.

### Project and ACS file

CharacterStudio works with two forms of a character:

- A **project** is a folder with an `agentstudio.project.json` file and images. You edit and save the project and can
  come back to it at any time.
- An **ACS file** is a finished, compiled character used by scripts and packages. The Character Editor opens it
  read-only; to change the character, you edit the project and compile the ACS file again.

It is similar to a word processor document and the PDF you create from it: you edit the project, but you hand out the
ACS file.

## What you need

- CharacterStudio.
- Four animated panda GIFs from the [`doc/examples/gif`](../examples/README.md) folder: `Idle-ClosedMouth.gif`,
  `Greet.gif`, `Wave.gif` and `Goodbye.gif`. All of them are 512 × 512 pixels with a transparent background.
- An empty working folder, for example `D:\Tutorial`. Copy the four GIFs into it. The `Panda` project folder and the
  `Panda.acs` file will be created in it.

The finished result of this tutorial is available for comparison in
[`doc/examples/completed/Panda.acs`](../examples/completed/Panda.acs).

## 1. Creating a new character

1. Start CharacterStudio. The **Start Window** appears.
2. In the **Quick Actions** section, click **New Character…**. The **Character Editor** window opens with the
   **New character** dialog on top of it.

![New character dialog](../images/character/new-character.png)

3. Fill in the dialog as shown in the picture:
   1. In the **Name** box, type `Panda`. The **Description** box is optional; you can type a short description in it.
   2. In the **Project folder** row, enter the working folder (left box) and the name of the new project folder (right
      box), that is `Panda`. The resulting path appears below. The project folder must not exist yet; CharacterStudio
      creates it.
   3. In the **First animation** section, type `Idle` in the **Name** box. Click **Choose GIF…** and select the
      `Idle-ClosedMouth.gif` file. A summary of the GIF appears below the button: size, number of frames and number of
      colors.
   4. Leave **Make the GIF background transparent** cleared: the panda GIFs already have a transparent background.
      Select **Keep the GIF's full canvas and placement**. This sets the character canvas (**Size**) to the full
      512 × 512 pixels. Without this option, the canvas would shrink to just the area the standing panda occupies, and
      wider animations, such as the wave, would not fit.
   5. In the **Palette** section, keep **Colors of the GIF**. The character palette is then built directly from the
      colors of the first GIF. The **Transparent index** box sets which palette color behaves as transparent; keep the
      default value `0`.
4. Click **Create character**.

CharacterStudio creates the project folder and immediately opens the **Import animated GIF** window with
**Replace frames of "Idle"** preselected, so the frames from the GIF replace the empty first animation. Click
**Import**.

> **Common mistake:** If the project folder already exists, the dialog shows the warning *That folder already exists*
> and **Create character** stays disabled. Choose a different folder name or a different parent folder.

## 2. A tour of the Character Editor

![Character Editor](../images/character/editor-overview.png)

1. **Toolbar** – opening files and exporting to the ACD format (**Open ▾**), creating an editable project from an ACS
   file (**Decompile**), saving the project (**Save**, **Save As…**), compiling to ACS (**Compile**), exporting an
   animation (**Sheet**, **GIF**) and the undo (Ctrl+Z) and redo (Ctrl+Y or Ctrl+Shift+Z) buttons. The house icon on
   the left shows the **Start Window**. On the right are a speaker icon that turns preview sounds on and off and the
   application menu (☰), which contains **Settings…** among other items.
2. **Animations** – the list of the character's animations (sorted alphabetically) with buttons above it for creating,
   copying, renaming, deleting and importing animations.
3. **Canvas** – a preview of the selected animation. The **Preview** / **Edit** switch toggles between viewing and
   editing images.
4. **Timeline** – the frames of the selected animation. For each frame, you see its start and duration, for example
   `360 ms + 50 ms`.
5. **Playback controls** – play, pause, stop, play from the start and step by one frame. The zoom controls are on the
   right. Below the buttons is a line with the animation name, frame number and time.
6. **Inspector** – the **Playback**, **Frame Editor**, **States**, **Findings** and **Properties** tabs with details
   about the character, the selected animation and the selected frame.

At the very bottom is the status bar. On the left, it shows whether you are working with a project
(**Editable project**) or an ACS file (**Original ACS**); on the right, the result of the last operation.

## 3. Importing more animations

So far, the panda can only stand. Add three more animations:

1. In the **Animations** panel, click the **Import animated GIF** icon (the first icon in the second row; hovering over
   it shows the tooltip *Import an animated GIF as a new animation or as the frames of the selected one (editable
   projects)*).
2. Select the `Wave.gif` file. The **Import animated GIF** window opens.

![Import animated GIF window](../images/character/import-gif.png)

3. Check the settings:
   1. **New animation** is selected, and the box below it contains the name `Wave`, taken from the file name. You can
      change the name; it must be unique within a character.
   2. In the **Result** section, read the conversion summary. The **Colors** line tells you what share of pixels had to
      be replaced with the nearest palette color. The panda GIFs use practically the same colors, so the line reads
      *Colors: 0% of visible pixels use the nearest palette color (largest channel difference 1)*. If the colors matched
      exactly, you would see *Colors: every visible pixel matches the character palette.* The **Placement** line
      confirms that the GIF is drawn at full size, 1:1.
   3. Click **Import**.
4. In the same way, import `Greet.gif` (animation `Greet`) and `Goodbye.gif` (animation `Goodbye`).

The **Animations** list now shows four animations: `Goodbye`, `Greet`, `Idle` and `Wave`.

> **Why the palette matters:** The colors of each additional GIF are converted to the palette the character already
> has. If a GIF contained different colors, CharacterStudio would replace them with the nearest palette colors and the
> image could look different. The **Colors** line in the **Result** section warns you about this before you import.

The **Import Animations from Folder…** icon next to the import icon can import several GIFs from one folder at once.
For four files, importing them one by one is enough; batch import is covered in
[Tutorial 5](05-animation-repair-tutorial.md).

## 4. Selecting and playing an animation

1. In the **Animations** list, click `Wave`.
2. Below the canvas, click the play button. The panda waves.
3. Click the pause button to pause the animation. Click a frame in the timeline to display that frame.

The line below the playback buttons shows what you are looking at, for example
`Wave · Frame 6 / 33 · 360 / 2670 ms · Paused`.

## 5. Frames and their duration

An animation consists of **frames**. Each frame specifies which images are displayed and for how long. Frame duration
is entered in units called *ticks*: one tick is 10 milliseconds, so 50 ticks is half a second.

Make the last frame of the wave longer so that the panda stands still for a moment after waving:

1. Make sure the `Wave` animation is selected.
2. Scroll the timeline all the way to the right and click the last frame, **Frame 33**. Its duration is 200 ms.
3. In the bar above the timeline, next to the **1 selected** text, there is a duration box. Type `50` in it and click
   **Set ticks**.

![Changing the frame duration](../images/character/frame-duration.png)

The frame now lasts 500 ms. You see the same value on the **Frame Editor** tab in the inspector (**Frame 33 of 33**,
**50 ticks · 500 ms**), and the whole animation is 300 ms longer, from 2670 to 2970 ms. If you select several frames at
once, **Set ticks** sets the same duration for all of them.

The **Frame Editor** tab also shows other frame properties. The **Layers** section lists the images the frame is made
of and their offset (**X**, **Y**). A frame can have several layers, for example the body and a separate mouth. You can
undo any change with the undo button on the toolbar (Ctrl+Z).

## 6. States: what the panda does when shown and hidden

When a program asks the character to show itself, it does not just appear on the screen. It plays the animation
assigned to the `Showing` state. A new character has no states yet, so add them:

| State | When it occurs | Animation |
| --- | --- | --- |
| `Showing` | the character is appearing | `Greet` |
| `Hiding` | the character is hiding | `Goodbye` |
| `IdlingLevel1` | the character has nothing to do | `Idle` |

The state names must be written exactly like this, including capitalization. They are the standard names the character
runtime uses to look up states.

![States tab](../images/character/states.png)

1. In the inspector, open the **States** tab and click the **+** button (*Create a state with no mappings (editable
   projects)*). In the **New state** dialog, type `Showing` in the **Name** box and click **Create**.
2. The new state appears in the list and is selected.
3. In the **Mapped animations** section, select the `Greet` animation in the drop-down list and click the **+** button
   next to it (*Add mapping*). The animation appears in the list below, marked **plays**.
4. In the same way, create the `Hiding` state with the `Goodbye` animation and the `IdlingLevel1` state with the `Idle`
   animation.

You can try a state right away with the **Play state** button (4): it plays the animation the runtime would use in that
state.

## 7. Saving the project

Click **Save** on the toolbar (Ctrl+S). The asterisk disappears from the character name in the window title, and
**Save** is grayed out because there is nothing left to save.

The `Panda` project folder now contains the `agentstudio.project.json` file describing the character, an `images`
folder with the images and a `decompile-report.json` file. What each file contains is described in the
[files and settings reference](reference/files-and-settings.md#character-project). You can reopen the project at any
time from the **Start Window** (the **Recent Projects** section) or with **Open ▾**.

## 8. Compiling to an ACS file

![Save and Compile buttons and the successful compilation message](../images/character/save-compile.png)

1. Click **Compile** on the toolbar.
2. A save dialog titled *Compile current project to a NEW ACS file* opens. The dialog suggests the name
   `Panda-compiled.acs`. Change it to `Panda.acs`, save the file to the working folder and confirm.
3. Compilation takes a few seconds. Then the status bar shows the message *Compiled and ACS-reader validated: …*.
   CharacterStudio reloaded and checked the file after writing it.

> **Common mistake:** Compilation never overwrites an existing file. If you choose a file that already exists,
> CharacterStudio reports *Panda.acs already exists. Compile never replaces an existing file; choose a new file name.*
> in the **Compile ACS** window and reopens the dialog with a free name (for example `Panda-2.acs`). Compilation does
> not start until you choose a new name. To replace the old file, delete or move it first.

## 9. Checking the finished character

Finally, verify that the ACS file really works:

1. Click **Open ▾** and choose **Open File…**. Select the `Panda.acs` file.
2. The Character Editor shows the ACS file read-only: the status bar starts with **Original ACS**, and the **Edit**
   switch is replaced by **Inspect**.
3. On the **Playback** tab, expand the **Character runtime** section. Here you can control the character the same way a
   script will later.

![Verifying the character in the Character runtime section](../images/character/verify-acs.png)

The character is already shown in the preview at the start, so clicking **Show** would have no visible effect. Start
with **Hide** instead.

4. Click **Hide** (1). The panda plays the `Goodbye` animation and disappears.
5. Click **Show**. The panda appears with the `Greet` animation. In the **History** section (2), you can see when the
   individual requests started and finished.

Done: the `Panda.acs` file contains four animations and three states, and you can use it in scripts. To return to the
project, use **Open ▾** and the **Panda (Project)** item in the list of recent files.

## What's next

- [Tutorial 2](02-script-tutorial.md): control the panda with a short CharacterScript program.
- [Tutorial 4](04-edit-character-tutorial.md): edit a finished character – frames, layers, images, metadata and
  export.
- [Tutorial 5](05-animation-repair-tutorial.md): batch import, animation alignment, drawing and frame repair.
- [Tutorial 6](06-character-behavior-tutorial.md): transitions between animations, speech and mouths, sounds.
- [Files and settings](reference/files-and-settings.md): what a project contains, how it is saved and what the palette
  means.
- [Keyboard shortcuts](reference/keyboard-shortcuts.md).
