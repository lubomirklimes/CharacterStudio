# Bringing a character to life with CharacterScript

In this tutorial you write a short program in the **Script Editor** that shows the panda, has it greet you, wave twice
and hide again. You run the program, step through it in debug mode and save it. At the end you see how to make two
characters work at the same time.

This tutorial takes about 25 minutes.

## What CharacterScript is

A character does nothing on its own. A script tells it what to do and when: "appear, wave, say hello, disappear".
CharacterScript is a simple programming language with Visual Basic-style syntax. A script is a plain text file with
the `.charscript` extension.

A script refers to a character by a short identifier, for example `panda`. Which ACS file stands behind that
identifier is determined separately:

- Standalone script (this tutorial): you connect the identifier to an ACS file in the **Bindings** section of the
  Script Editor. This connection is called a character binding.
- Script in a CharacterPack ([Tutorial 3](03-package-tutorial.md)): the package itself contains a character with the
  same identifier, so there is nothing to bind.
- Host character: instead of its own character, a script can use a character provided by the application it runs in
  (`HostCharacter`). You don't need it in this tutorial.

## What you need

- CharacterStudio.
- The `Panda.acs` file from [Tutorial 1](01-character-tutorial.md). If you skipped Tutorial 1, copy the finished file
  [`doc/examples/completed/Panda.acs`](../examples/completed/Panda.acs) to your working folder. Any other ACS file
  with a `Wave` animation and `Showing` and `Hiding` states works too.

The finished scripts from this tutorial are in the [`doc/examples/completed`](../examples/README.md) folder for
comparison (`hello-panda.charscript` and `two-pandas.charscript`).

## 1. Opening the Script Editor

In the **Start Window**, click **New Script…** in the **Quick Actions** section. The **Script Editor** opens with a new
script, `Untitled.charscript`. You can also open the Script Editor from the **Script** tab at the top of the
**Start Window**.

## 2. A tour of the Script Editor

![Script Editor](../images/script/editor-overview.png)

1. **Toolbar** – create, open and save a script (**New ▾**, **Open ▾**, **Save**, **As…**), validate the script
   (checkmark icon, *Validate*), choose the entry procedure, run (**Run**), debug (**Debug**) and the buttons for
   controlling execution and stepping.
2. **Scripts** and **Procedures** – open scripts and the procedures of the current script. Click a procedure to jump
   to it.
3. **Bindings** and **Characters** – bindings between character identifiers and ACS files.
4. **Code editor** – syntax highlighting, line numbers and block folding. Right-click to open a context menu with the
   most common commands and their keyboard shortcuts: find and replace, **Go to Definition** (F12), code completion
   (Ctrl+Space), commenting lines and breakpoints.
5. **Stage** – where the characters perform while the script runs. The stage header shows the logical time `T` and the
   run status (for example **Ready** or **Running Main**) on the left and the zoom on the right.
6. **Bottom panels** – **Diagnostics** (errors and warnings), **Call Stack**, **Locals**, **Globals**, **Watch**,
   **Breakpoints** and **Events** (a log of everything that happened during the run).
7. **Status bar** – script name, result of the last operation, run status and cursor position.

## 3. Your first script

A new script contains only the bare skeleton: the `Version 1.0` declaration and an empty `Main` procedure. Such a
script is valid and can run; it just doesn't do anything yet. Replace all the text in the editor with this script:

```vb
Version 1.0

' My first CharacterScript program.
Dim Panda As Character

Public Sub Main()
    Set Panda = LoadCharacter("panda")
    Panda.Scale = 0.6
    Panda.Show
    Panda.Speak "Hello! I am Panda."
    Sleep 500
    WaveTimes 2
    Panda.Hide
End Sub

Sub WaveTimes(ByVal count As Long)
    Dim i As Long
    For i = 1 To count
        Panda.Play "Wave"
    Next i
End Sub
```

What the individual lines do:

- `Version 1.0` – every script must start with a line stating the language version. It tells CharacterStudio how to
  read the text.
- A line starting with an apostrophe `'` is a comment. The program ignores it.
- `Dim Panda As Character` – declares the variable `Panda`. A variable is a named place for a value, here a
  character. The type after `As` is required.
- `Public Sub Main()` … `End Sub` – the `Main` procedure. A procedure is a named block of statements. Public procedures
  (`Public Sub`) can be started from outside; `Main` is the usual entry point of a program.
- `Set Panda = LoadCharacter("panda")` – loads the character with the identifier `panda` and stores it in the variable.
  A character is assigned to a variable with the `Set` keyword.
- `Panda.Scale = 0.6` – shrinks the panda to 60% of its original size so it fits the stage better.
- `Panda.Show` – shows the panda. Because the `Showing` state has the `Greet` animation assigned, the panda greets you
  as it appears.
- `Panda.Speak "Hello! I am Panda."` – the panda "says" the text in a speech balloon.
- `Sleep 500` – the script waits 500 milliseconds.
- `WaveTimes 2` – calls your own `WaveTimes` procedure with the value 2. Note that the argument is not enclosed in
  parentheses in the call.
- `For i = 1 To count` … `Next i` – a loop: the statement inside repeats for `i` = 1, 2, … up to `count`.
  So `Panda.Play "Wave"` makes the panda wave twice.
- `Panda.Hide` – hides the panda; the animation of the `Hiding` state, `Goodbye`, plays.

Character commands such as `Show`, `Play`, `Speak` or `Hide` wait until the character finishes the request. The next
line therefore runs only after the animation has finished playing.

As you type, `Sub Main` and `Sub WaveTimes` appear in the **Procedures** list. The texts in the examples are in English
so that the same images can be used in the English version of the tutorial; you can also put Czech text in the quotes,
for example `Panda.Speak "Ahoj, já jsem Panda."`.

## 4. Binding the character

In the **Bindings** section, a `panda` row of kind **LoadCharacter** appears. If the Character Editor isn't open, the
row warns that the identifier isn't bound (*Missing — choose a character*): the script doesn't know yet which
character "panda" is.

![Bindings](../images/script/bindings.png)

1. In the **Characters** section, click **Add ACS…** (2) and select the `Panda.acs` file.
2. If the `panda` row didn't bind by itself, or `Panda.acs` isn't selected in its drop-down list (1), select it.
3. The green text **Bound to an opened ACS** appears below the list.

An identifier in the script binds automatically when the ACS file name or the character name matches it (ignoring
case) and only one offered character matches. That's why `panda` usually binds to `Panda.acs` by itself.

> **Tip:** If the Character Editor is open with the Panda character at the same time (for example after Tutorial 1),
> the list also offers a `Panda.acs (editable)` or `Panda (editable)` item, and the `panda` row may bind to it right away
> (*Bound to the editable character*). This item uses the current, not yet saved state of the character in the editor.
> For this tutorial, choose the plain `Panda.acs` in the list.

## 5. Validating the script

The Script Editor validates the script continuously as you type. You see the result on the **Diagnostics** tab. You can
also run the validation manually with the checkmark icon on the toolbar (**Validate**); the status bar then shows
*Valid (0 warnings)*.

See what an error looks like. On the line with `Panda.Play`, change `"Wave"` to `"Dance"`:

![Error on the Diagnostics tab](../images/script/diagnostics.png)

The text `"Dance"` gets a red squiggly underline and the **Diagnostics** tab shows an `unknown-animation` error
explaining that the `panda` character has no such animation. The **Line:Col** column gives the line and column of the
error. The **Run** button is now disabled: a script with an error can't run.

Click a row on the **Diagnostics** tab to go straight to the error in the editor: the faulty text is selected and the
cursor stays in the editor, so you can fix it right away. When you hover over the underlined text, a tooltip shows the
error code, its location (line:column) and an explanation. Change the text back to `"Wave"`.

Common beginner errors:

| Code | Cause |
| --- | --- |
| `set-required` | A character is assigned without the `Set` keyword (`Panda = LoadCharacter(...)`). |
| `unknown-animation` | The ACS file has no animation with this name. The exact name matters. |
| `character-unresolved` | The character identifier isn't bound to an ACS file (see step 4). |
| `missing-version` | `Version 1.0` is missing on the first line. |

## 6. Saving the script

Click **Save** (Ctrl+S) and save the script to your working folder as `hello-panda.charscript`. The name in the window
title changes from `Untitled.charscript` to `hello-panda.charscript`.

## 7. Running the script

Click **Run** (Ctrl+F5). To the left of the button is the list of entry procedures; leave `Main` selected.

![Running script](../images/script/run.png)

The panda appears on the stage, greets you, says *Hello! I am Panda.* in a speech balloon, waves twice and says
goodbye. While the script runs, the editor is read-only (the status bar shows **Read-only**), and the run status in the
stage header and in the status bar shows **Running Main**. When the script finishes, the status changes to
**Completed**.

The **Events** tab shows exactly what happened: the start and end of the script, every request to the character,
visibility changes and the animations played. The entries are sorted by time and can help when the script doesn't
behave as expected. Each run begins with a highlighted row that shows **Run 1**, **Run 2** and so on in the **Origin**
column; events from earlier runs stay above it. The list follows the newest events. Select **Latest run only** to show
only the events of the last run; the check boxes to its left filter event kinds (described in detail in
[Tutorial 7](07-interactive-script-tutorial.md#6-the-events-tab)), and the **Clear** button clears the list.

## 8. Debugging step by step

Debug mode lets you stop the script on a chosen line and execute it one statement at a time.

### Breakpoint

A breakpoint is a marker on a line where the script should stop while debugging. Place the cursor on the
`WaveTimes 2` line and press F9, or click in the left margin of the editor next to the line number. A red dot appears.

![Breakpoint on line 12](../images/script/breakpoint.png)

A breakpoint must be on a line with a statement. A breakpoint on an empty line, a comment or a declaration doesn't
bind; the **Breakpoints** tab then shows the status *Not bound: no executable statement on this line*.

### Starting debugging and stepping

1. Click **Debug** (F5). The script runs as usual but stops on line 12. A yellow arrow marks the statement that will
   run next, and the status bar reports *Paused at line 12 in Main (breakpoint)*.
2. Click **Step Into** (F11). The script enters the `WaveTimes` procedure and stops on the `For` line.
3. Click **Step Into** again. The arrow moves to the `Panda.Play "Wave"` line.

![Debugging: buttons and call stack](../images/script/debugging.png)

Debug control buttons (numbered in the image):

1. **Continue** (F5) – continue to the next breakpoint or to the end. While the script is paused, the **Continue**
   button replaces the **Debug** button.
2. **Pause**, **Stop** (Shift+F5) and **Restart** (Ctrl+Shift+F5) – pause, stop and start again from the beginning.
   **Pause** stops the script before its next statement; when the script is waiting, for example for the panda to
   finish waving, the pause waits, and clicking **Pause** a second time cancels it (see
   [Tutorial 7](07-interactive-script-tutorial.md#pause-requests-and-canceling-them)). **Restart** repeats the last
   **Run** or **Debug** with the same script text (details in
   [Tutorial 7](07-interactive-script-tutorial.md#8-restart-and-a-new-script-version)).
3. **Step Into** (F11), **Step Over** (F10) and **Step Out** (Shift+F11) – execute one statement and enter the called
   procedure, execute one statement including the entire called procedure, or finish the current procedure and stop
   in the one that called it.

### Call stack and variables

The **Call Stack** tab (4) shows how the script got to the current location: the `WaveTimes` procedure on line 19 was
called from `Main` on line 12.

Open the **Locals** tab. It shows the variables of the current procedure: the `count` parameter with the value 2 and
the loop variable `i` with the value 1.

![Locals tab](../images/script/locals.png)

Click **Step Over** (F10). The panda waves and the script stops on line 19 again, this time in the second pass through
the loop: on the **Locals** tab, `i` has the value 2. The **Globals** tab shows the variables of the whole script, here
`Panda`.

To end debugging, click either **Continue** (the script runs to the end) or **Stop** (the script stops immediately,
status **Stopped**). Remove the breakpoint again with F9 or on the **Breakpoints** tab.

> **Common mistake:** The **Run** button ignores breakpoints. To stop at a breakpoint, start the script with the
> **Debug** button.

## 9. Bonus: two characters at once

A `Parallel` block runs several branches at the same time. The following script shows two pandas side by side: while
one waves, the other speaks.

```vb
Version 1.0

Dim Panda As Character
Dim Buddy As Character

Public Sub Main()
    Set Panda = LoadCharacter("panda")
    Set Buddy = LoadCharacter("buddy")
    Panda.Scale = 0.4
    Buddy.Scale = 0.4
    Buddy.Left = 170

    Parallel
    Branch
        Panda.Show
        Panda.Play "Wave"
    Branch
        Buddy.Show
        Buddy.Speak "Hi, Panda!"
    End Parallel

    Parallel
    Branch
        Panda.Hide
    Branch
        Buddy.Hide
    End Parallel
End Sub
```

1. On the toolbar, click **New ▾** and choose **Empty script**. A new script opens that contains only `Version 1.0` and
   an empty `Main` procedure; replace all its text with the script above.
2. The **Bindings** section now has two rows, `panda` and `buddy`. The `panda` row binds by itself. For the `buddy` row,
   also select `Panda.acs` in the drop-down list. Both characters then use the same ACS file, but there are two separate
   pandas on the stage.
3. Click **Run** and save the script as `two-pandas.charscript`.

![Two pandas at once](../images/script/parallel.png)

The `Left` property moves a character horizontally, so `Buddy` stands to the right of `Panda`. A `Parallel` block ends
when all its branches have finished. Within a block, a character may be used in only one branch.

You'll find more language examples in the **New ▾** menu under *Examples (CharacterRuntime.Conformance)*. Each example
opens as a new, unsaved script (for example `10-character-events.charscript`). Before running it, bind the character
identifiers it uses. The examples rely on animations that the panda from Tutorial 1 doesn't have (for example `Bow`);
with the panda, validation therefore reports an `unknown-animation` error and the script won't run. Use a character
with matching animations, or change the animation names in the example.

## What's next

- [Tutorial 3: Creating your own CharacterPack](03-package-tutorial.md) – package the character and the script.
- [Tutorial 7: An interactive character and advanced debugging](07-interactive-script-tutorial.md) – events,
  conditions, functions and advanced debugging.
- [CharacterScript](reference/characterscript.md) – language overview.
- [Keyboard shortcuts](reference/keyboard-shortcuts.md)
