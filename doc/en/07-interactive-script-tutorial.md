# An interactive character and advanced debugging

In this tutorial you write a script with two pandas that react to mouse clicks: one waits to see whether you click it
in time, the other answers each click with a different sentence. You then use this script to try out the Script Editor
tools that [Tutorial 2](02-script-tutorial.md) didn't need: code completion, find and replace, the **Events** tab,
breakpoints in `Parallel` branches, pausing a running script, stepping into a function, watching variables and arrays,
and running with a character that is still being edited in the Character Editor.

This tutorial takes about 45 minutes. It assumes you are familiar with the steps from Tutorial 2 (binding a character, running,
breakpoints and stepping).

## What you need

- CharacterStudio.
- The `Panda.acs` file from [Tutorial 1](01-character-tutorial.md) or the finished
  [`doc/examples/completed/Panda.acs`](../examples/completed/Panda.acs) copied to your working folder
  (for example `D:\Tutorial`). The tutorial uses only what the panda has: the `Idle`, `Greet`, `Wave` and `Goodbye`
  animations and the `Showing`, `Hiding` and `IdlingLevel1` states.
- For the last part, the `Panda-v2` project from [Tutorial 4](04-edit-character-tutorial.md) (or the `Panda` project
  from [Tutorial 1](01-character-tutorial.md)). Without a project you can skip the last part.

The finished script is in [`doc/examples/script/interactive-panda.charscript`](../examples/script/interactive-panda.charscript).
The individual language statements are described in [CharacterScript](reference/characterscript.md).

## 1. The script

In the **Script Editor**, create an empty script (**New ▾** › **Empty script**, Ctrl+N), replace all its text with the
following script and save it as `interactive-panda.charscript` in your working folder.

```vb
Version 1.0
' Interactive Panda: two characters, mouse events, a function and a race between a click and a timeout.

Private Type Spot
    X As Double
    Y As Double
End Type

Dim WithEvents Panda As Character
Dim WithEvents Buddy As Character
Dim Spots(1 To 3) As Spot
Dim Clicks As Long

Public Sub Main()
    Dim answered As Boolean

    Set Panda = LoadCharacter("panda")
    Set Buddy = LoadCharacter("buddy")
    Panda.Scale = 0.3
    Buddy.Scale = 0.3
    PlanSpots
    Panda.Left = Spots(1).X: Panda.Top = Spots(1).Y
    Buddy.Left = Spots(3).X: Buddy.Top = Spots(3).Y

    Parallel
    Branch
        Panda.Show
    Branch
        Buddy.Show
        Buddy.Speak "Click Panda before I count to ten!"
    End Parallel

    Parallel Any
    Branch
        Wait For Panda.Click
        answered = True
    Branch
        Sleep 10000
    End Parallel

    If answered Then
        Panda.Speak "Hello! Let me show you around."
        Panda.MoveTo Spots(2).X, Spots(2).Y
        Panda.Play "Wave"
        Panda.MoveTo Spots(1).X, Spots(1).Y
    Else
        Buddy.Speak "Too slow! Panda fell asleep."
    End If
    Buddy.Speak "Now click me, or double-click Panda."
End Sub

Private Sub PlanSpots()
    Dim i As Long
    For i = 1 To 3
        Spots(i).X = (i - 1) * 100
        Spots(i).Y = 10
    Next i
End Sub

Private Function Reply(ByVal count As Long) As String
    Select Case count
        Case 1
            Reply = "Hi there!"
        Case 2 To 3
            Reply = "Again? That tickles."
        Case Else
            Reply = "Enough clicking. Goodbye!"
    End Select
End Function

Private Sub Buddy_Click()
    Clicks = Clicks + 1
    Buddy.Speak Reply(Clicks)
    If Clicks >= 4 Then
        Parallel
        Branch
            Buddy.Hide
        Branch
            Panda.Hide
        End Parallel
        End
    End If
End Sub

Private Sub Panda_DoubleClick()
    Panda.Play "Wave"
    Panda.Speak "A double click! You found my secret."
End Sub
```

What the script does:

- `Private Type Spot` is a record with two fields. The `Spots(1 To 3)` array holds three places on the stage, filled in
  by the `PlanSpots` procedure.
- `Dim WithEvents Panda As Character` says that the script wants to receive events of the `Panda` character (click
  and double-click).
- The first `Parallel` block shows both pandas at the same time; the second panda (`Buddy`) meanwhile asks you to
  click.
- The `Parallel Any` block is a race between two branches: the first waits for a click on the panda
  (`Wait For Panda.Click`), the second sleeps for ten seconds. Whichever branch finishes first wins and cancels the
  other.
- `If answered Then` decides based on the outcome of the race. On a click, the panda greets you, walks (`MoveTo`) to
  the middle spot, waves and returns.
- The `Reply` function returns a text based on the number of clicks; `Select Case` picks it.
- `Buddy_Click` and `Panda_DoubleClick` are event handlers: they run after a click on the `Buddy` character and after
  a double-click on the `Panda` character, respectively. After the fourth click, both pandas hide and the `End`
  statement ends the script.

What you'll see while playing: a click on the right panda during the `Main` procedure isn't lost; `Buddy_Click` runs
only after `Main` finishes. A click on the left panda after `Main` has finished is no longer taken by anyone and stays
on the **Events** tab as a queued event (*queued*). The event queue rules are described in the
[Events](reference/characterscript.md#events) section of the CharacterScript reference.

## 2. Binding two characters

The **Bindings** section has two rows of kind **LoadCharacter**: `panda` and `buddy`. If `Panda.acs` isn't in the
**Characters** section yet, add it with the **Add ACS…** button. The `panda` row binds by itself; for the `buddy` row,
select `Panda.acs` in the drop-down list. If you did the bonus of Tutorial 2 in the same window, `buddy` is already
bound: the Script Editor remembers identifier bindings for other scripts too. Both rows must show *Bound to an opened
ACS*.

Until a row is bound, the **Diagnostics** tab reports a `character-unresolved` error, the red text
*Cannot run: LoadCharacter "buddy" is not bound.* appears below the rows and the **Run** button is disabled.

## 3. Editing helpers

Before you run the script, try out the editor tools. You'll also find all of them in the code context menu (right
mouse button), which lists the keyboard shortcut for each command. Right-clicking first moves the cursor to the clicked
location, so **Go to Definition**, **Parameter Info** and **Toggle Breakpoint** act on the place you clicked.

**Code completion.** On an empty line inside `Main`, type `Panda.`. After the dot, a list of the character's methods
and properties opens (`Show`, `Play`, `MoveTo`, `Left` …). Choose `Play`, type a space and a quotation mark: the list
now offers the animation names of the bound character (`Idle`, `Greet`, `Wave`, `Goodbye`). Open the list at any time
with Ctrl+Space. The editor knows animation names only for a bound identifier.

**Parameter info.** Delete the test line and type `Panda.MoveTo ` (with a trailing space). The hint
`MoveTo(X As Double, Y As Double, [Speed As Double])` appears with a short description; the current parameter is bold
and optional parameters are in square brackets. The hint also opens after `(` and `,`; open it manually with
Ctrl+Shift+Space. Delete the test line again.

![Completing animation names](../images/script/completion.png)

**Go to definition.** Click the word `Reply` in the `Buddy.Speak Reply(Clicks)` line and press F12. The cursor jumps to
the function declaration and selects its name. For names that belong to the language (for example `LoadCharacter`),
the status bar reports that they have no declaration in the script.

**Procedure list.** Ctrl+Shift+O moves the focus to the **Procedures** list. Use the arrow keys to move through the
procedures, and the editor shows each one; Enter or a click returns the focus to the code. Jump to a specific line with
Ctrl+G (**Go to Line**).

**Find and replace.** Ctrl+F opens the search panel in the editor (F3 and Shift+F3 find the next and previous
occurrence, Esc closes the panel). Ctrl+H opens the replace row:

1. Type `answered` in the **Find** box and `pandaClicked` in the **Replace** box, and select **Whole word**.
2. Click **Replace all**. The status bar reports *3 occurrence(s) replaced.* and the variable is renamed in all three
   places.
3. Click in the code and press Ctrl+Z. The entire replacement is undone in one step, and the variable is named
   `answered` again.
4. Close the replace row with Esc or the **✕** button.

**Find next** and **Replace** go through the occurrences one at a time; **Match case** makes the search case-sensitive.

**Comments and zoom.** Ctrl+/ comments or uncomments the selected lines; Ctrl+K, Ctrl+C and Ctrl+K, Ctrl+U explicitly
comment and uncomment them. Ctrl+mouse wheel, Ctrl+Plus and Ctrl+Minus change the editor font size.

The complete list of shortcuts is in [Keyboard shortcuts](reference/keyboard-shortcuts.md).

## 4. Running and playing

1. Click **Run** (Ctrl+F5). Two pandas appear on the stage and the right one asks you to click.
2. Within ten seconds after the prompt ends, click the left panda. The panda greets you, walks to the right, waves and
   returns. If you don't click, the right panda says *Too slow! Panda fell asleep.*
3. The right panda asks you to click it. The run status (in the stage header and in the status bar) changes to
   *Completed — handling events (Stop to end)*: the `Main` procedure has finished, but the script keeps waiting for
   events. The editor stays read-only (**Read-only**).
4. Double-click the left panda: it waves and reveals the double-click secret.
5. Click the right panda. Each click runs `Buddy_Click`, and the panda answers based on the number of clicks. After the
   fourth click, both pandas hide and the run status is *Ended (End statement)*.

![Two pandas react to clicks](../images/script/interactive-run.png)

Clicks work only on the visible part of a character; clicks on the transparent area around it are ignored. If you
don't want to finish the game, end the run with the **Stop** button (Shift+F5); the status will be *Stopped*.

## 5. Logical time

The left side of the stage header shows the logical time `T` that the script runs by. While playing, notice that it
advances together with real time and that the **Time** column on the **Events** tab shows the same time. When you
pause the script in part 7, `T` stops and so do both pandas: animations freeze and the ten-second sleep doesn't
elapse. What advances logical time and why execution is predictable is explained in the
[Logical time](reference/characterscript.md#logical-time) section of the CharacterScript reference.

## 6. The Events tab

Run the script once more (**Run**) and open the **Events** tab.

- Each run begins with a highlighted row; its **Origin** column shows **Run 1**, **Run 2** and so on, and its
  **Details** column describes the run (*Run 2: Running Main of interactive-panda.charscript (execution #…)*). Older
  runs stay in the list one below another until you clear them with the **Clear** button.
- Select **Latest run only** to show only the events of the last run. This doesn't delete older runs. Run numbering
  continues even after you clear the list, until you close the Script Editor.
- The **Lifecycle**, **Requests**, **Events**, **Errors**, **Debugger**, **Host calls** and **Runtime** check boxes
  filter event kinds: execution starts and ends, character requests, events (queued clicks, clicks taken by an event
  handler or a `Wait For` statement, `RaiseEvent`), errors, debugger actions, host calls and character runtime events.
  Run start rows are always shown. A summary on the right reads, for example, *34 of 96 events shown*.
- The list follows the newest events. When you scroll up to older ones, following stops; a new run turns it back on.
- The **Origin** column shows `Script` (script events) or `Runtime` (character events), and the **Line** column shows
  the script line. Double-click a row with a line number to move the cursor to the corresponding statement. Errors are
  red.

During the second run, click the left panda while the right panda is still giving its prompt. On the **Events** tab
you'll see that the click was first queued (`script-event-queued`) and that the `Wait For` statement took it
(`script-event-taken`, line 35) once the script reached it. In the image, the **Requests** and **Runtime** filters are
turned off and **Latest run only** is turned on, so only the relevant rows remain.

![Events tab with two runs](../images/script/events.png)

End the run with the **Stop** button.

## 7. Debugging

In this part, start the script with the **Debug** button (F5). Breakpoints apply only in debug mode, and the run status
shows which branch the script is currently running in.

### Breakpoints in branches and execution contexts

1. Place a breakpoint (F9) on line 30, `Buddy.Speak "Click Panda before I count to ten!"`. It lies in the second branch
   of the first `Parallel` block.
2. Click **Debug**. Both pandas appear and the script stops on line 30. The run status is
   *Paused at line 30 in Main (breakpoint) [Branch 2]*.
3. On the **Call Stack** tab, there is a **Context** drop-down list above the list. It appears only when the run has
   more than one execution context, that is, concurrent "threads" of one script: the `Main` procedure waiting for its
   branches, and both branches of the `Parallel` block. The context the script is paused in is marked with ⏸.
4. Select **Branch 1** in the **Context** list. It is done (*finished*) because `Panda.Show` has already completed, so
   its call stack is empty. Selecting another context only shows its call stack and variables; the script stays paused
   in branch 2 and stepping continues there.
5. The **Branch** column in the call stack shows which branch a frame belongs to.
6. Remove the breakpoint (F9 on line 30) and click **Continue** (F5).

![Execution contexts on the Call Stack tab](../images/script/call-stack-contexts.png)

### Pause requests and canceling them

The **Pause** button (the icon with two vertical bars) doesn't stop the script immediately but only before the next
statement that any context executes. When the script is waiting for something, the pause becomes pending.

1. Start the script with the **Debug** button, without breakpoints.
2. After the right panda finishes its prompt, the script waits in the `Parallel Any` block for a click or for the end
   of the ten-second sleep. Click **Pause**. The button changes color and the run status is *Running Main — pause
   requested (takes effect before the next statement) [Branch 2]* (in the stage header the long text is shortened;
   the tooltip shows it in full). Logical time keeps running: no statement is executing yet, so there is nowhere to
   stop.
3. Click **Pause** again. The pause request is canceled (the **Events** tab shows *Pause request withdrawn*) and the
   script runs as if nothing had happened.
4. Before the ten seconds are up, click **Pause** a third time and immediately afterward click the left panda.
   `Wait For` takes the click, branch 1 wants to execute its next statement and the pending pause takes effect: the
   script stops on line 36 (`answered = True`) with the status
   *Paused at line 36 in Main (paused by the user) [Branch 1]*. If the ten seconds ran out in the meantime and the
   right panda has already said *Too slow!*, end the run with the **Stop** button and try steps 1 to 4 again, faster.
5. Select **Branch 2** in the **Context** list: the *sleeping until …* branch shows when it would wake up. Because
   logical time is stopped, it doesn't expire.
6. Click **Step Over** (F10). Branch 1 finishes and wins the race, branch 2 is canceled and the script stops on line
   41 (`If answered Then`). On the **Locals** tab, `answered` has the value `True`.
7. Click **Continue**.

![Pending pause](../images/script/pause-pending.png)

A pending pause belongs to the whole run, not to a single procedure. If `Main` finishes before the pause takes effect,
the script stops on the first statement of the next event handler. In the *Completed — handling events* state the
script isn't executing any statement, so the **Pause** button isn't available.

### Stepping into a function, call stack and variables

1. Place a breakpoint on line 73, `Buddy.Speak Reply(Clicks)`, and start the script with the **Debug** button.
2. Play through the intro (click the left panda) and after the prompt click the right panda. The `Buddy_Click` event
   handler runs and stops at the breakpoint. An event handler is a separate execution with a single context, so this
   time the **Context** list is hidden.
3. Click **Step Into** (F11). The script enters the `Reply` function and stops on line 61 (`Select Case count`).
   The **Call Stack** tab shows `Reply` (line 61) above `Buddy_Click` (line 73).
4. Open the **Locals** tab. Above the list is *Variables of Reply, line 61*. The `count` parameter has the value `1`
   and the scope **Parameter (ByVal)**; the result of the `Reply` function is still an empty string `""` with the scope
   **Result**.
5. Click **Step Over** (F10) twice. The script goes through `Case 1` and stops on line 63
   (`Reply = "Hi there!"`).
6. Click **Step Out** (Shift+F11). The function finishes and so does the statement that called it: the right panda says
   *Hi there!* and only then does the script stop on line 74. Stepping over a statement with a character request thus
   lets logical time run until the request finishes.
7. On the **Call Stack** tab, click the frame you want to inspect: the editor shows its line (the calling line in the
   calling procedure in green) and the **Locals** tab shows its variables.

### Module variables and arrays

Open the **Globals** tab. It lists the module variables: `Panda` and `Buddy` with the scope **Module (WithEvents)**,
`Clicks` and the `Spots` array with the value *3 elements (1 To 3)*. Expand `Spots` and then the `(2)` element: the
`X` and `Y` fields have the values `100` and `10`.

Large arrays load a hundred elements at a time. The last row of an expanded array then offers the next page
(*Show 101–200 of …*); click it to load the page. Values are read only while the script is paused.

### Watch

The **Watch** tab shows selected variables in one place. Type a name in the box below the list and press Enter (or
click **Add watch**). Add the following one by one:

| Entry | Result |
| --- | --- |
| `Clicks` | `1` |
| `Spots(2).X` | `100` |
| `Spots(2)` | a record you can expand |
| `count` | *not available*: the script is no longer in the `Reply` function |
| `Clicks + 1` | *not available* |

Watches don't evaluate expressions. They accept only a variable path: a variable name, a record field (`A.B`) and an
array element with integer indexes (`A(1, 2)`), also combined (`Spots(2).X`). An index can't be a variable
(`Spots(i)`), and watches support neither operators nor function calls: nothing in the script runs because of them.
The name is looked up first in the frame selected on the **Call Stack** tab, then among the module variables. Values
are available only while the script is paused; after you continue, the value column clears and fills in again at the
next pause. You can edit a watch name directly in the list; the **✕** button removes it.

![Variables and watches while paused](../images/script/watch.png)

### Managing breakpoints

The **Breakpoints** tab lists the breakpoints of the current script. The **On** check box temporarily disables a
breakpoint, the **Remove** and **Remove all** buttons delete breakpoints, and double-clicking a row shows the
breakpoint in the code. The **Status** column flags a breakpoint that can't take effect:
*Not bound: no executable statement on this line* (empty line, comment, `Dim` declaration) or
*Not bound: the script has errors or has not been analyzed*. You can add and disable breakpoints during debugging too;
the change takes effect immediately.

Remove all breakpoints and end the run with the **Stop** button.

## 8. Restart and a new script version

The **Restart** button (Ctrl+Shift+F5) stops the run and starts the same copy of the script as the last **Run** or
**Debug** again: the same text, the same entry procedure and the same mode (**Debug** with the current breakpoints).
It also works after the run has ended. On the **Events** tab, the new run begins with the row
*Run N: Restart (same snapshot) — …*.

1. Click **Restart**. The game starts again.
2. Click **Stop**, change the text of one of the sentences in the code and click **Restart** again. Restart doesn't
   start, and the status bar explains why: *Restart refused: the script text changed since the last run, and Restart
   repeats that run's snapshot. Use Run (Ctrl+F5) or Debug (F5) to run the current text.*
3. Click **Run**: the current text runs.

During a run (including the *handling events* state), the editor is read-only, so you can't change the text of the
running script; stop the run to make changes. For a script from a package, the run also remembers the package content
at the moment it started: package changes made in the Package Editor take effect only after a new **Run** or **Debug**,
not after **Restart** (see [Tutorial 8](08-advanced-package-tutorial.md)).

## 9. A character from the Character Editor

An identifier doesn't have to point only to a finished ACS file. If you have a character open in the Character Editor,
the drop-down list in the **Bindings** section offers it as an editable character, including unsaved changes. This
lets you check how the character behaves in a script before you compile it.

1. In the Character Editor, open the Panda project from [Tutorial 4](04-edit-character-tutorial.md). You can also do
   this directly from the Script Editor: **Open ▾** › **Open Script…** (Ctrl+O), choose *All supported documents* in
   the file type list, select the `agentstudio.project.json` file in the project folder, and the project opens in a new
   Character Editor window.
2. Switch to the Script Editor. The drop-down list of the `panda` row now has an item named after the project folder,
   `Panda-v2 (editable)` (the `Panda` project in the image); for an open ACS file it would be named
   `Panda.acs (editable)`. Select it. *Bound to the editable character* appears below the row.
3. Click **Run**. The left panda is now played by the character from the Character Editor.
4. While the script runs, rename the `Wave` animation in the Character Editor, for example to `Wave2` (the
   **Rename animation** button above the animation list). The running script isn't affected: every **Run** and
   **Debug** takes an immutable snapshot of the editable character, and the run uses that snapshot.
5. Stop the run and click the validation icon (**Validate**) in the Script Editor. Validation uses the current state of
   the character, so the **Diagnostics** tab now reports `unknown-animation` on the lines with `Panda.Play "Wave"`.
6. Undo the change in the Character Editor (Ctrl+Z) and validate the script again: the errors disappear.

![Binding to the editable character](../images/script/bindings-editable.png)

The character offered is always the one from the most recently active Character Editor window. When you close the
Character Editor, the row loses its binding to the editable character. If exactly one file in the **Characters**
section matches the identifier, the row binds to it automatically (here `Panda.acs`); otherwise it reports
*Missing — choose a character*. If both an editable character and an ACS file in the **Characters** section match the
identifier of a new row by name, the row doesn't bind automatically to either of them and you choose one yourself.

Done: the `interactive-panda.charscript` script reacts to clicks and double-clicks, and you've used it to try out all
the debugging tools of the Script Editor.

## What's next

- [CharacterScript](reference/characterscript.md) – statements, types and language rules.
- [Keyboard shortcuts](reference/keyboard-shortcuts.md) – Script Editor and debugging.
- [Tutorial 8](08-advanced-package-tutorial.md) – scripts and resources in a CharacterPack.
- [Tutorial 9](09-cli-tutorial.md) – validating scripts from the command line (`script-validate`, `script-inspect`).
