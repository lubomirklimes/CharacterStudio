# A character that moves between animations and talks

A character in a program does more than play animations. When it has nothing to do, it plays idle animations; when the
program interrupts it, it should "tidy up" sensibly; and when it talks, it opens its mouth and makes a sound. In this
tutorial, you set up this behavior for the panda and try it out directly in the Character Editor, without writing a
script. Finally, you add a sound effect to the panda and compile the result.

This tutorial takes about 60 minutes. It assumes you are familiar with [Tutorial 1](01-character-tutorial.md)
and [Tutorial 4](04-edit-character-tutorial.md).

## What you need

- CharacterStudio.
- [`doc/examples/completed/Panda.acs`](../examples/completed/Panda.acs).
- From the [`doc/examples/character`](../examples/character/) folder:
  - `mouths\` – a set of seven mouth images (`Closed.png`, `Wide1.png` to `Wide4.png`, `Medium.png`, `Narrow.png`).
    It is a simple schematic set prepared only for this tutorial, not production panda artwork. Each image is the size
    of the whole canvas (512 × 512) and contains a small patch in the face color that covers the drawn smile, with the
    mouth shape on top of it.
  - `pop.wav` and `chime.wav` – two short synthetic sounds (16-bit PCM, mono, 22,050 Hz).
- A working folder, for example `D:\Tutorial`. Copy `Panda.acs`, both sounds and the `mouths` folder into it.

Open `Panda.acs` and decompile it to a `Panda-talk` project (**Decompile**, see
[Tutorial 4](04-edit-character-tutorial.md#2-decompiling-to-a-project)). At the end of the tutorial, you compile
`Panda-talk.acs` from it.

You will try most of the behavior on the **Playback** tab. Its sections:

- **Animation requests** – animation requests like the ones a program sends: immediately, with an interruption or as a
  prepared sequence. Includes the **Live queue** (what is playing and what is waiting) and **History** (what actually
  happened) sections.
- **Character runtime** – showing and hiding, idle, speaking, the balloon, gestures and movement.
- **Lip-sync preview** – showing mouth shapes manually.
- **Branch & exit** – a preview of branching and exit routes of the selected animation.

## 1. States and multiple animations per state

A state tells the character what to do in a particular situation
([Tutorial 1](01-character-tutorial.md#6-states-what-the-panda-does-when-shown-and-hidden)). One state can have several
animations. The runtime then picks one of the usable animations at random each time, so the character doesn't seem
mechanical.

1. On the **States** tab, select the `IdlingLevel1` state. The **Mapped animations** section contains only `Idle` so
   far.
2. In the drop-down list below it, select `Wave` and click **Add mapping** (+). The state now has two animations:
   `1. Idle, plays` and `2. Wave`.
3. Play the state with **Play state**. **Play state** always plays the first usable animation in the list (that's why
   it is marked *plays*); change the order with **Move mapping up** and **Move mapping down**. At actual run time
   (idle, **Show**, a state request from a script), the runtime picks among the usable animations at random.

When idle, the runtime uses the `IdlingLevel1`, `IdlingLevel2` and `IdlingLevel3` states: first the first-level
animations, then after several plays the next level, if the character has it.

4. On the **Playback** tab, in the **Character runtime** section, select **Idle**. The panda is shown in the preview
   and does nothing. After about 4 seconds, it starts playing `Idle` on its own or occasionally waves; the next idle
   animation always comes about 4 seconds after the previous one ends. In the **History** section and the **Runtime
   events** list, you see which animation idle started and when (for example `#7 IdlingLevel1 started` and
   `animation Wave from frame 1`).
5. Clear **Idle** so that idle doesn't interfere with the next steps.

Prepare another state right away; you will need it later:

6. On the **States** tab, click the **+** button (*Create a state with no mappings (editable projects)*), create the
   `GesturingRight` state in the **New state** dialog and map the `Wave` animation to it.

The names of gesture and movement states are from the point of view of the character facing you: its right side is on
the left of the screen. So the character plays `GesturingRight` when it points to a spot on the left of the screen, and
`MovingLeft` when it walks to the right across the screen.

## 2. A frame branch: a wave that repeats

A *frame branch* is a random jump: after a frame plays, the animation continues with a different frame with a certain
probability. This way, part of the animation repeats without you having to copy it.

The `Wave` animation has three parts: raising the paw (frames 1–8), two waves (frames 9–24) and lowering the paw
(frames 25–33). Make the panda occasionally wave once more:

1. Select the `Wave` animation and **Frame 24** in the timeline.
2. On the **Frame Editor** tab, expand the **Transitions** section. The **In order** row tells you what happens after
   the frame when no branch is taken.
3. Click **Add branch**. In the new row, set the probability to `50` % and choose **Frame 9** in the **Jump to** box.
4. Click **Apply**. The branches are written as a single undo step. Until you clicked **Apply**, the change was only a
   draft and the project could not be saved; **Revert** would have discarded it.

A frame can have at most three branches, and their probabilities together must not exceed 100%. A frame with a branch
is marked with an icon on the timeline.

## 3. An exit route: a quick ending on interruption

When a program requests another animation, the currently playing animation is not cut off in mid-motion. It leaves
along its *exit route* so that the character ends in a resting position. By default (**Continue in order
(default)**), the animation continues normally to the end after an interruption, so the panda would finish both waves.

Make it lower its paw right away when interrupted:

1. In `Wave`, select **Frame 16** (the end of the first wave).
2. In the **Transitions** section, choose **Frame 27** in the **Exit route** box and click **Apply**.
3. Set the same for **Frame 24**.

If you interrupt the animation anywhere during the waving, it plays only to the end of the wave in progress (to frame
16 or 24) and then jumps to frame 27, where it lowers the paw. The **End the animation** option would end the animation
immediately.

![Transitions of frame 24 and markers on the timeline](../images/character/transitions.png)

## 4. Previewing branching and exit routes

1. On the **Playback** tab, in the **Branch & exit** section, switch from **Sequential** to **Preview with branching**.
   **Sequential** plays frames only in order and ignores branches.
2. Start playback below the canvas. The panda now repeats some waves. The preview uses a fixed random seed (seed 0), so
   it behaves the same every time you start it and you can check the result repeatedly.
3. During the waving, click **Test exit route**. The animation leaves the current frame along the exit routes; the rows
   below the button confirm it, for example *Finished at frame 33 (via exit routes)* and *Exit finished at frame 33; the
   animation ended.*

Below that, you see the transitions of the frame selected in the timeline (**In order**, **Branches**, **Exit route**).
Click a frame number to go to that frame; **Edit transitions…** opens its settings on the **Frame Editor** tab.

## 5. What plays after an animation ends

In addition to the transitions of individual frames, each animation has a return – what plays when it ends:

1. Select `Wave` and on the **Properties** tab, in the **Selected animation** section, find **After it finishes**.
2. Choose **Named animation**, type or select `Idle` in the box below it and click **Apply**.

After waving, the panda "takes a breath" before the next requested animation starts. The other options are **Exit
path** (the animation leaves along its exit routes) and **None** (the character stays on the last frame). On the
**Playback** tab, the return is shown in the **Branch & exit** section as **After the animation**.

## 6. Animation requests, interruptions and sequences

A program usually doesn't play animations directly; it sends requests to a queue. That's how you try it here too:

1. On the **Playback** tab, in the **Animation requests** section, select the `Wave` animation in the box and click
   **Request animation now** (▶). The panda waves, and when it finishes, the `Idle` return animation plays.
2. Request `Wave` again, and right after that select `Goodbye` and click **Interrupt with animation**. The wave is
   interrupted, the panda lowers its paw along the exit route and plays `Goodbye`.

The **History** section records what actually happened, for example `#2 Wave started`,
`#2 exit route of Wave (interrupted)` and `#3 Goodbye started`. **Live queue** shows what is playing and what is
waiting.

Prepare a longer scenario as a sequence:

3. Select `Greet` and click **Add**. Add `Wave` the same way.
4. Select `Goodbye` and click **Interrupt**. The step is added with **Interrupt previous step after** selected and the
   default value 500 ms; change it to `1500`. `Goodbye` then interrupts `Wave` one and a half seconds after it starts.
5. Click **Play sequence**. Watch **Live queue** and **History**.

![Sequence, queue and history](../images/character/playback-sequence.png)

While requests are playing, the preview is in **Agent playback** mode (the label above the canvas) and character
editing is disabled. To return to the normal preview, click **Stop preview** (the square) below the canvas.

The sequence stays in the window until you change it: **Replay** plays it again, you can drag steps or move them with
the buttons, and Delete removes the selected step. The sequence is only for trying out behavior and is not saved in the
character.

## 7. Balloon, speaking and thinking

The panda doesn't have the balloon turned on yet. The balloon settings are stored directly in the character:

1. On the **Properties** tab, in the **Character Style** section, select **Word balloon**. This gives the character
   balloon settings and makes the **Speech Balloon** section available.
2. The **Speech Balloon** section now shows the default settings: **Lines · chars** 2 lines of 28 characters, colors
   and font. You can change the values; confirm them with Enter. The sample below the settings is only a rough sketch;
   the actual balloon is drawn by the application that uses the character.

Now let the panda speak:

3. On the **Playback** tab, in the **Character runtime** section, select **Balloon**. The option applies only to the
   preview in the editor (its default comes from the character style when the character is opened).
4. Type `Ahoj! Já jsem panda.` in the text box and click **Speak**. A balloon preview with the text appears below the
   buttons, and the status line shows that the character is speaking (*speaking (Approximate, no audio, …)*).
5. Click **Think**: the text appears in a thought balloon, without voice and without mouth movement. **Stop speech**
   ends speaking and closes the balloon.

Besides the default **No audio (balloon and mouth only)**, the **Voice** box offers **Automatic voice (character
language)** and the voices installed in Windows; the selected voice is used only for the preview in the editor.
CharacterStudio neither uses nor changes the legacy voice stored in the character (the **Text-to-Speech** section).

The panda doesn't open its mouth yet: it has no mouth shapes. You fix that in the next step.

## 8. Mouths: animations for speaking

While speaking, the character alternates *mouth overlays*: seven mouth shapes drawn over the frame depending on which
sound is being pronounced. The shapes are named `Closed`, `Wide1` to `Wide4`, `Medium` and `Narrow`. Overlays belong to
individual frames. Usually they are in one simple animation that the character plays in the `Speaking` state.

### An animation for speaking

1. In the **Animations** panel, click **New animation** and create a `Speak` animation. The new animation has one empty
   frame with no layers.
2. On the **Frame Editor** tab, in the **Layers** section, click **Add layer…** and choose `image-000000` (the first
   image of the idle animation). Set the layer's **X** to `141` and **Y** to `86` and confirm with Enter. The frame now
   looks like the first frame of `Idle`.

### Importing the mouth set

3. Expand the **Mouth overlays** section and click **Import Set…**. The **Import mouth overlays** window opens.
4. Click **Add PNG files…** and select all seven files from the `mouths` folder. Each table row gets a shape based on
   the file name (the window warns that it didn't find the `MouthOverlays.json` placement file and derived the shapes
   from the names; check them).
5. Check the placement. The images are the size of the whole canvas, so **Source canvas origin** is `0`, `0`. Thanks to
   the **Trim transparent margins** option, only the visible part of each image is saved and its offset is added to the
   placement: the **X** and **Y** columns show `226` and `229`.
6. Leave the conversion options at their defaults (**Exact palette colors only**, **Refuse partial alpha**). Leave the
   **Replace** column cleared: the mouths are drawn over the frame. (The **Replace body** option would hide the first
   layer of the frame when a shape is shown, which is useful only for mouths drawn as part of the whole figure.)
7. In the **Preview on the current frame** preview, check that the mouth sits below the nose, and click **Apply**. The
   summary states beforehand that seven images will be created and that everything is a single undo step.

![Importing the mouth set](../images/character/mouth-import.png)

The **Mouth overlays** section now shows **7 of 7 shapes**. Click a shape to see its image and offset; **Preview
shape** shows it on the canvas. You move all shapes at once with the arrows next to **Move set** or by dragging on the
canvas (**Position on preview**). You edit a shape's image like any other image (**Image Assets…**, the pixel editing
icon).

### Checks and the `Speaking` state

8. On the **Properties** tab, the checks show the warning *Frames define mouth overlays but no Speaking state maps to
   an animation, so lip-sync has nothing to play on.*
9. On the **States** tab, create the `Speaking` state and map the `Speak` animation to it. The warning disappears.

### Trying it out

10. On the **Playback** tab, expand the **Lip-sync preview** section. With the `Speak` animation selected, it shows
    buttons for all seven shapes; click a shape to show it on the frame, **Cycle** shows all shapes in turn (each for
    300 ms) and **Reset** removes the mouth. For an animation whose frame has no mouth, the section offers a **Find
    mouth frame** button that selects the nearest frame with a mouth.
11. Select, for example, the `Greet` animation and click **Speak** in the **Character runtime** section. The panda
    switches to the `Speak` animation (the `Speaking` state), the balloon preview shows the text and the mouths
    alternate. Without a selected voice, the mouth movement is only roughly estimated from the text; the status line
    shows the current shape (for example *mouth Wide4*).

![The panda speaking](../images/character/lip-sync.png)

The character uses the `Speaking` state animation only when the frame it is currently on has no mouth. If you want it
to speak during another animation too, add mouths to that animation's frames as well: **Copy overlay set** copies the
set from one frame, and **Paste overlay set** or **Apply overlay set to frames** applies it to other frames (the
**Apply mouth overlay set** window shows for each target frame whether the set fits it geometrically). Frames with
mouths are marked with an icon on the timeline.

## 9. Gestures and movement

1. In the **Character runtime** section, click the ← arrow next to **Gesture**. The panda points to a spot on the left of the
   screen, that is, to its right side, and plays the `GesturingRight` state you mapped to `Wave`.
2. Next to **Move**, click the → arrow. The panda moves to the right by the character's width (`MoveTo 512,0` in the
   history). The preview stays centered; the status line below the buttons shows the new position
   (*position (512, 0)*). Moving right across the screen would play the `MovingLeft` state (left from the character's
   point of view); the panda doesn't have it, so it just moves.

You map the gesture states (`GesturingLeft`, `GesturingRight`, `GesturingUp`, `GesturingDown`) and movement states
(`MovingLeft`, `MovingRight`, `MovingUp`, `MovingDown`) the same way as other states. A script uses them through the
`GestureAt` and `MoveTo` commands ([Tutorial 7](07-interactive-script-tutorial.md)).

## 10. Sounds

You can assign a frame a sound that plays when the frame is displayed. You add a new sound from a WAV file (8/16-bit PCM
or Microsoft/IMA ADPCM, mono or stereo, at most 1 MiB); CharacterStudio refuses other files and explains why. The exact
requirements are in [Files and settings](reference/files-and-settings.md#sounds).

### Adding a sound to a frame

1. Select the `Greet` animation and **Frame 1**.
2. On the **Frame Editor** tab, in the **Sound** section, click the **+** button next to the sound list and select
   `pop.wav`. The sound is added to the character as `pop` and assigned to the frame right away; both are a single undo
   step. A speaker icon appears at the frame on the timeline.
3. Play the sound with the ▶ button (**Preview frame sound**). The button always plays, even when the preview sound is
   turned off.
4. Turn on the speaker icon on the right of the toolbar (**Sound**) and play `Greet`: the sound plays at the start of
   the animation.

### A shared sound

5. Select the `Goodbye` animation and its last frame (**Frame 27**). In the **Sound** section, select `pop` in the
   drop-down list. The selection takes effect immediately.
6. On the **Properties** tab, in the **Assets** section, select `pop` in the sound box. Below it, you see **Used by 2
   frames**: both frames refer to the same sound.

![Shared sound in the Assets section](../images/character/sound-assets.png)

### Replacing a sound

7. With `pop` selected, click **Replace with WAV…** and select `chime.wav`. The sound keeps the name `pop`, but both
   frames now play the new sound. The replacement is a single undo step.

### Removing an unused sound and undo

8. Click **Add WAV…** and select `chime.wav` again. A `chime` sound that no frame uses yet is added to the character
   (**Not used by any frame**).
9. With `chime` selected, click **Remove**. The sound disappears.
10. Try selecting `pop`: **Remove** is disabled and its tooltip explains *Sound 'pop' is used by 2 frames
    (Greet frame 1, Goodbye frame 27). Choose another sound or No sound for those frames first.* A sound that a frame
    uses cannot be removed; first, assign that frame a different sound or **No sound** in the **Sound** section.
11. Press Ctrl+Z: the removed `chime` comes back. Ctrl+Y removes it again.

Besides **No sound**, the frame's sound list also offers **Silent marker (stops sound)**, which stops the playing sound
on that frame.

## 11. Saving, reopening and compiling

1. Save the project (Ctrl+S) and close the Character Editor window. If it was the last open window, CharacterStudio
   exits.
2. Start CharacterStudio again and in the **Start Window** open the project from the **Recent Projects** list
   (`Panda-talk (Panda)`). Check that `Greet` has a sound on its
   first frame and that `Speak` has mouths.
3. Click **Compile** and save the character as `Panda-talk.acs`.
4. Open `Panda-talk.acs`. On the **Properties** tab, the **Assets** section lists **1 sound**. On the **Playback** tab,
   try **Speak**, **Gesture** and idle with **Idle** – everything works in the finished ACS file too, which is open
   read-only.

You can also verify the contents of the finished file on the command line: `characterstudio inspect Panda-talk.acs`
lists, among other things, the sounds and, for each frame, its sound and mouth data ([CLI](reference/cli.md)).

Done: `Panda-talk.acs` waves once or more, tidies up quickly when interrupted, keeps itself busy when idle, speaks with
a balloon and mouth movement, and greets you with a sound.

## What's next

- [Tutorial 7](07-interactive-script-tutorial.md): a script controls the character, responds to clicks and uses
  requests, interruptions and speaking.
- [Tutorial 8](08-advanced-package-tutorial.md): the character in a package together with sounds and texts in several
  languages.
- [Files and settings](reference/files-and-settings.md): states, sounds, palette and ACS format limitations.
