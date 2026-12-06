# Batch import, alignment and frame repair

Animations for a character are often not created all at once, and they are not always flawless: one is drawn at a
different size, in another the character jumps on one frame, or a speck appears on several frames. In this tutorial,
you import such an animation, align it with the others and repair its frames.

The tutorial has two separate parts:

1. [Import and alignment](#part-1-import-and-alignment) – batch import of GIFs, the master animation, scale and
   baseline.
2. [Frame review and repair](#part-2-frame-review-and-repair) – comparing frames, diagnostics, transforms, repairing a
   region from a reference frame, propagating the repair to other frames, drawing tools and repairs from findings.

This tutorial takes about 60 minutes. It assumes you are familiar with [Tutorial 4](04-edit-character-tutorial.md).

## What you need

- CharacterStudio.
- [`doc/examples/completed/Panda.acs`](../examples/completed/Panda.acs).
- [`doc/examples/gif/Idle-ClosedMouth.gif`](../examples/gif/Idle-ClosedMouth.gif) – the source GIF of the panda's idle
  animation.
- [`doc/examples/character/Breathe.gif`](../examples/character/Breathe.gif) – a new "breathe" animation prepared by
  someone else. It is an intentionally flawed file created for this tutorial:
  - the panda is drawn 20% larger and stands lower than in the other animations,
  - frame 6 is shifted to the right,
  - frames 9 to 11 have a light speck on the left ear,
  - frame 13 has three dark dots to the left of the panda.
- A working folder, for example `D:\Tutorial`. Copy `Panda.acs` into it and create an `Import05` subfolder in it; copy
  both GIFs into the subfolder.

At the end of the tutorial, you will have a `Panda05` project with a repaired `Breathe` animation.

> **Important:** The review and repair tools work with rules and estimates. They help you find defects and suggest
> repairs, but they don't guarantee that an animation is free of errors. They miss some defects, and some findings are
> not defects. Review every suggested repair before you apply it.

## Part 1: Import and alignment

### 1. A project for the import

Open `Panda.acs`, click **Decompile** and in the **New project folder** dialog name the project `Panda05` (see
[Tutorial 4](04-edit-character-tutorial.md#2-decompiling-to-a-project)). Batch import works only with an editable
project; if you have the `Panda-v2` project from Tutorial 4, you can use that one too.

### 2. Selecting animations

1. In the **Animations** panel, click the **Import Animations from Folder…** icon (the second icon in the second row;
   hover over it to see its tooltip). The **Import Animations from Folder** wizard opens with four steps.
2. In step 1, **Select animations**, click **Choose folder…** and select the `Import05` folder.
3. The list contains two GIFs. The animation name is derived from the file name (letters and digits only):
   - `Breathe` – a new animation,
   - `IdleClosedMouth` – change the name to `Idle`. Because the `Idle` animation already exists, the **Action** column
     shows **Replace** selected: the frames of the existing animation are replaced and no copy is created.

Why import `Idle` when the character already has it? The wizard aligns all animations to a single *master animation*,
and the master must be among the imported files. `Idle-ClosedMouth.gif` is the GIF that `Idle` was created from, so
importing it does not change `Idle`.

The wizard doesn't import PNG files; it only lists them. Images are imported in the **Image assets** window
([Tutorial 4](04-edit-character-tutorial.md#6-importing-the-eyelid-images)).

### 3. Master animation, scale and baseline

Click **Next**. Step 2, **Alignment**, sets how big the character will be and where it stands.

1. Clear **Keep GIF size and placement (no scaling)**. The wizard preselected this option because both GIFs have the
   same canvas size as the panda (512 × 512). It is the right choice for animations already drawn exactly for the
   character canvas. `Breathe.gif`, however, doesn't meet that assumption.
2. In the **Character** section, set the following (after you clear the option, the boxes contain generic defaults,
   such as **Height** 200, which you need to overwrite):
   - **Master** `Idle` (the wizard may have preselected `Breathe`) and **Master frame** 1 – the size and position of the
     panda on the first frame of `Idle` is the template for the other animations,
   - **Height** `340` px – the height of the panda on the template frame,
   - **Canvas** `512` × `512` – the character canvas stays the same,
   - **Anchor** `256` and `426` – the horizontal center of the panda and the *baseline* the panda stands on (the bottom
     edge of the feet),
   - **Scaling** **Nearest**.

   With these values, `Idle` stays exactly where it was, with a scale of 1.00.
3. On the right, select the `Breathe` animation. **Match by** is **Auto**: the scale is derived from the visible height
   of the panda on the reference frame (**Reference frame** 1). The preview shows `Breathe` over a translucent outline
   of the template frame, and the two pandas overlap. Below the options is a summary, for example
   *Scale 0.833 (VisibleHeight)*. Click ▶ to play the whole aligned animation.
4. Click **Compare all**. The preview shows the reference frames of all imported animations side by side on a common
   baseline. This way you quickly spot an animation whose size or position is off.

![Alignment step with the Breathe animation](../images/character/batch-alignment.png)

**Nearest** or **Smooth**? The **Nearest** method keeps hard pixels and suits artwork that someone enlarged by doubling
pixels – which is the case with `Breathe.gif`, so scaling it down restores the original pixels and colors. **Smooth**
averages colors when scaling down, which is better for artwork scaled down from a high resolution; the **Keep dark
outline on edges** option then makes sure the dark outline is not lost at the edges. You will see the difference in the
**Colors** column in the last step.

If an animation needs fine-tuning, use the **Scale** box (an adjustment in percent on top of the automatic scale) and
**Offset** (shifts the whole animation). All frames of an animation are moved and scaled together, so the motion within
the animation is preserved.

### 4. Image processing and palette

Click **Next**. Step 3, **Image processing**, cleans the background and converts colors to the palette.

1. Leave **Remove the solid background** turned off; both GIFs already have a transparent background. Turn it on for
   GIFs with a solid-color background; with **Tolerance**, **Defringe rings** and **Remove specks up to**, you get rid
   of the background, a light fringe and small leftovers.
2. In the **Palette** section, choose **Keep the current palette**. The colors of the new images are converted to the
   nearest colors of the current panda palette, and the existing images don't change. The default option, **Rebuild
   the character palette**, would build a new palette from all animations and convert all existing images to it too.
3. In the preview, select `Breathe` and look at the frame on a black background (**After, on black**). A light fringe
   around the character is easiest to see on a dark background.

### 5. Review and import

Click **Next**. Step 4, **Review & import**, summarizes what will happen:

- For each animation, the table shows the action (`New` or `Replace`), number of frames, timing, scale (`0.83x` for
  `Breathe`, `1.00x` for `Idle`), the share of exactly converted colors (`100% exact` with the **Nearest** method) and
  the check results (`OK`).
- **Suggested states (applied only when checked)**: based on the name, the wizard suggests adding `Breathe` to the idle
  animation state (*Name suggests idle/breathing animation*). Because the character already has an `IdlingLevel1`
  state, the wizard shows it under that name and adds the mapping to it. Leave the suggestion selected; the panda will
  then choose between `Idle` and `Breathe` when idle. The wizard only makes suggestions based on clear names and never
  suggests the `Showing` and `Hiding` states.
- **Remove images no longer used** removes images that no animation uses after the import (here, the old `Idle`
  images).

Below the table is a summary, for example *1 new, 1 replaced animations · canvas 512×512 → 512×512 · current palette
kept · 1 state mapping(s). One Undo step.* Click **Import**. The whole import is a single undo step (Ctrl+Z). The wizard
settings are saved in the project (not in the compiled ACS file), so the next time you import into the same character,
you find them prefilled.

Select `Breathe` and play it. The panda is the same size as in `Idle` and stands in the same place. The defects inside
the animation remain, though: frame 6 jumps, the ear on frames 9 to 11 is smudged and the dots flash on the left at the
end. You repair them in the second part.

## Part 2: Frame review and repair

All tools in this part are available in **Edit** mode (the switch above the canvas). Below the switch are the
**Tools**, **Compare**, **Transform**, **Repair** and **Diagnostics** tabs; diagnostics results are shown on the
**Findings** tab in the inspector on the right.

Zoom helps with detailed work: Ctrl+mouse wheel zooms the canvas in and out at the pointer, Ctrl+0 shows the canvas at
1:1 and Ctrl+9 shows all of it. To scroll, use the mouse wheel (with Shift horizontally) or drag with the middle mouse
button. More shortcuts are in the [keyboard shortcut reference](reference/keyboard-shortcuts.md).

### 6. Comparing frames

1. Select the `Breathe` animation, click **Frame 1** and switch to **Edit** mode. Open the **Compare** tab.
2. The default view is **Onion skin** against the **Previous frame** reference: the current frame is drawn over the
   previous one, the current one in red and the reference in blue (the **Tint** option). Where the two drawings overlap,
   you see normal colors.
3. Click an empty part of the canvas (keys then go to the canvas) and step through the frames with Page Down (Page Up
   goes back). At frame 6, the panda's outline doubles:
   the whole figure is shifted. At frame 9, you see a speck on the left ear that isn't on the previous frame.
4. Try the other views in the **Comparison view** box too:
   - **Side by side** – the reference appears in a separate panel next to the canvas; zoom and scrolling are shared.
   - **Pixel difference** – highlights only the pixels that differ. The **Tol** box sets how large a color difference
     still counts as a match.
   - **Blink** – alternates the current frame and the reference, so even a small shift "jumps".
5. Go back to frame 1 and click **Set current frame as reference**. Frame 1 is now the fixed reference and stays the
   reference even when you move between frames (the **Lock reference** icon is on, and a pin marks frame 1 on the
   timeline). With a fixed reference, **Pixel difference** shows the difference from the starting position on every
   frame.

![Onion skin on the shifted frame 6](../images/character/compare-onion.png)

### 7. Diagnostics

Diagnostics looks for typical defects automatically:

1. Open the **Diagnostics** tab. Leave the **Diagnostic scope** at **Current animation** and the profile at **General
   artwork review**. Leave the selected categories (**Structure**, **Regions**, **Spatial**, **Temporal**,
   **Continuity**) as they are.
2. Click **Analyze**. The analysis doesn't change the project. The inspector switches to the **Findings** tab with the
   findings, and colored dots appear on the timeline at the affected frames.

For `Breathe`, you see these findings:

| Finding | Frame | What it means |
| --- | --- | --- |
| **Position jitter** (`dx +5`) | 6 | the figure briefly jumps on one frame while the neighboring frames agree |
| **Small disconnected component** (3×) | 13 | small isolated groups of pixels outside the artwork |

Each finding has a severity (Errors, Warnings, Suggestions, Info) and a confidence. Deterministic confidence means an
exact measurement against an explicit expectation; High, Medium and Low are verbal estimates of a heuristic, not
probabilities. With the **Confidence** filter, you can hide less certain findings; with the grouping box, you can
organize them by rule, animation, frame or severity.

Notice what diagnostics didn't find: the speck on the ear. The rules don't know that the ear shouldn't change during
the breath, and the speck lasts three frames, so they don't treat it as a brief flicker. You'll see how to "explain"
this to diagnostics in section 11.

Selecting a finding switches the canvas to the relevant frame and highlights the affected pixels (**Show evidence**).
The buttons in the finding details can select the pixels (**Select pixels**), open a comparison (**Compare**) or go to
the repair tab (**Repair tab**).

### 8. The shifted frame: transform

You fix the shift on the **Transform** tab. The quickest way there is from the finding:

1. On the **Findings** tab, select the **Position jitter** finding. The **Repair** section has a single method,
   **Open Transform**.
2. Click **Preview…**. The **Transform** tab opens with the **Current frame** scope and the suggested correction; the
   status bar reports *Transform: the suggested correction -5, 0 px is previewed…*. On the canvas, you see the shifted
   artwork with transform handles.
3. Click **Apply**. The transform is a single undo step. Because it is a pure shift, CharacterStudio only changes the
   layer offset and doesn't resample the pixels (*1 moved without resampling*).

Step through the frames again in **Onion skin**: frame 6 no longer jumps.

You can make the same correction manually: on the **Transform** tab, choose **Current frame** in the scope box and type
`-5` in the **X** offset box, or move the artwork with the arrow keys (with Shift by 10 pixels) or by dragging on the
canvas. In a narrower window, the **Scale**, **X** and **Y** boxes and other options are hidden under the ▾ arrow at the
end of the bar.

The **Transform** tab can do more than shift: scaling (**Scale**), mirroring and aligning to the canvas or to the
reference, for example **Reference baseline** (bottom edge level with the reference) or **Match height** (same height as
the reference). With the **Entire animation** or **Selected animations** scope, you can also align whole animations that
didn't go through batch import. A warning tells you if part of the artwork would end up outside the canvas. Esc resets
an in-progress transform to its default values.

### 9. The speck on the ear: repair from a reference

The ear doesn't move during the breath, so its correct appearance is on frame 1.

#### A manual attempt

First, try the drawing tools:

1. Select **Frame 9** and open the **Tools** tab.
2. Choose **Eyedropper** (I) and click the dark part of the ear next to the speck. The active color box (**Active
   palette index**) shows the picked color and its number in the palette. Drawing tools always write a palette color,
   so a color the palette doesn't have can never be added to the character.
3. Choose **Brush** (B), adjust the brush size with the `[` and `]` keys and paint over the speck. The status bar shows
   the coordinates and palette index of the pixel under the pointer.

The result is a dark patch, but the ear has subtle shading that is hard to imitate with a brush. Undo the edit (Ctrl+Z;
each stroke is one step) and repair the ear more precisely by copying it from frame 1.

The **Edit all uses** option on the tools bar determines what happens to a shared image. By default (off), the edited
frame gets its own copy of the image and the other frames don't change. With the option on, the image changes
everywhere it is used. Each `Breathe` frame has its own image, so the option doesn't matter here; for `Idle`, where the
images repeat in the second half of the animation, it does.

#### A named region

Save the ear region so you can use it on all frames:

4. On the **Tools** tab, choose **Rectangle selection** (M) and drag a selection around the left ear (roughly from
   point 158, 90 to 192, 118; the status bar shows the coordinates). The selection controls are on the bar below the
   tools; in a narrower window, you find them under the ▾ arrow at its end. Click the selection coordinates there to
   enter exact **X**, **Y**, **W** and **H** values.
5. In the named region menu (the button next to the region list), choose **Save Selection as New Region…** and in the
   **Save Region Preset** window name the region `Left ear`. Regions are saved with the project, and choosing a region
   selects it on all tabs.

#### Repairing one frame from the reference

6. Open the **Repair** tab. The reference is still fixed to frame 1, which you set in section 6 (Comparing frames).
7. Click **Copy Region**. The preview shows frame 9 with the region copied from the reference; the status bar reports
   the extent of the change, for example *125 px change on layer 1*. The **Changes** switch
   shows what changes compared to the current frame, and the **Remaining** switch shows what will still differ from the
   reference afterward. The **All pixels (incl. transparent)** option copies transparent pixels too, so it also removes
   protrusions over the edge of the artwork.
8. Click **Apply**.

#### Propagating the repair to other frames

9. In the repair propagation section, click **Copy repair**. CharacterStudio remembers the last completed edit as a
   repair that can be reused.
10. Click **Propagate…**. The **Propagate Repair** window shows the repair on all frames in the scope (**Frames**,
    default **Entire animation**). The summary at the top reads *12 target frame(s): 2 compatible, 10 already repaired,
    0 with conflicts*; the list contains frames 10 and 11 with the status **Compatible**. Review them and click
    **Apply to selected**. Both frames are repaired in a single undo step.

![Reviewing the repair propagation](../images/character/repair-propagate.png)

#### Verification

11. With the `Left ear` region selected, click **Analyze region** on the **Repair** tab. The region is compared with the
    reference on every frame in the scope, and the result appears on the timeline as a colored strip below the frame
    thumbnail. The status bar reports *12 frames analyzed…: 12 match, 0 differ*, and the strips are green.
    **Previous different frame** and **Next different frame** would jump between frames that differ.

When more frames are damaged, another approach is more convenient: after **Analyze region**, click **Review…**. The
**Repair Region in Frames** window shows all differing frames at once with the suggested repair and a risk warning, for
example when a difference continues past the edge of the region and the artwork probably moves there. **Skip risky
frames** leaves such frames out, **Apply to selected** repairs the selected frames in a single undo step and **Review
each changed frame** takes you through the frames one by one (**Apply**, **& Next**, **Skip**).

For small manual repairs, use the brushes on the **Repair** tab: **Restore brush** paints the reference pixels in the
same place, and **Clone brush** copies artwork from a spot you choose with Alt+click.

A different kind of defect – for example a light fringe or a wrong shade across the whole animation – is fixed by
replacing colors on the **Tools** tab: set which pixels to select (**Color matching**: exact index, exact color, similar
color with a tolerance, or transparency), where (**Color selection limit**: the whole canvas, the selection or a named
region) and what to replace them with (**Replace with**: the active palette color, transparency or the reference
pixels). Use **Replace scope** to choose the frames and **Replace…** to show a preview; for multiple frames, a review
window appears first. Only **Apply** makes the change.

### 10. The dots: repair from a finding

1. On the **Findings** tab, select the first **Small disconnected component** finding and Ctrl+click the other two.
2. In the **Repair** section, choose the **Remove (transparent)** method and click **Preview…**. The canvas shows
   frame 13 without the dots, and the status bar reports *Repair preview: Remove (transparent): 12 px on frame 13.*
3. Click **Apply**. The animation is analyzed again after the repair, and the findings list is empty.

You could also remove the same dots manually with the **Eraser** tool (E), which writes the transparent palette color.

You don't have to repair a finding that isn't a defect. **Suppress finding** saves it as suppressed; it reappears only
if the pixels at that spot change. **Ignore** hides the finding until you finish working with the project, and
**Suppress rule** turns off the whole rule for the given animation (turn it back on in **Diagnostics** ›
**Settings…** › **Suppressions**).

Try the **Entire character** scope. Diagnostics reports findings in the panda's other animations too, for example small
transparent holes in the paw of the `Greet` animation (**Transparent hole**) or a few stray pixels near the paw in
`Wave`. For each finding, look at the frame and decide for yourself whether it is a defect you want to fix.

### 11. Region expectations and the final check

To make diagnostics catch the ear speck on its own next time, tell it that the ear shouldn't change in this animation:

1. On the **Diagnostics** tab, open the display and expectation options with the ▾ arrow at the end of the second bar.
   Choose the `Left ear` region and the **Static** mode, and click **Expect**. The expectation is saved in the
   diagnostics profile in the project; the built-in profile is first copied as a custom one, and the profile box shows
   **General artwork review (custom)**.
2. Set the scope back to **Current animation** and click **Analyze**. `Breathe` should now have no findings. If a speck
   got into the ear again, the **Static region inconsistency** rule would report it with Deterministic confidence.

You configure rules, thresholds, expected regions, poses and loops in detail with **Settings…** on the **Diagnostics**
tab (the **Diagnostic Profile** window). Diagnostics settings are saved with the project and are not compiled into the
ACS file.

Save the project (Ctrl+S). To see the result in a running character, compile it (**Compile**, for example to
`Panda05.acs`) and watch the panda alternate between `Idle` and `Breathe` when idle
([Tutorial 6](06-character-behavior-tutorial.md#1-states-and-multiple-animations-per-state)).

## What's next

- [Tutorial 4](04-edit-character-tutorial.md): editing frames, layers and images in an existing character.
- [Tutorial 6](06-character-behavior-tutorial.md): states, transitions, speaking and sounds.
- [Keyboard shortcuts](reference/keyboard-shortcuts.md): drawing tools, selection and canvas navigation.
- [Files and settings](reference/files-and-settings.md): project, palette, transparent index and canvas size.
