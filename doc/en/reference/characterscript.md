# CharacterScript

This reference summarizes the CharacterScript 1.0 language used by CharacterStudio 1.0. Use it to quickly look up a
rule or syntax; the workflow in the Script Editor is covered in Tutorials [2](../02-script-tutorial.md) and
[7](../07-interactive-script-tutorial.md).

The authoritative language definition is the CharacterScript 1.0 specification, the `specifications/CharacterScript.md`
file in the
[CharacterRuntime.Conformance](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterScript.md)
repository. It doesn't ship with CharacterStudio. Diagnostic messages refer to it in the form
`(CharacterScript.md §8.3)`, where the number after `§` is the specification section. This reference doesn't replace
the specification: for edge cases (exact rounding, event order, limits) the specification always applies.

All script examples in this reference are complete scripts. They were validated with `characterstudio script-validate`
and run with the `Panda.acs` character. Bind the `panda` and `buddy` identifiers
in the **Bindings** section to the [`Panda.acs`](../../examples/completed/Panda.acs) file; the
[resource](#resources) and [host object](#hostcharacter-and-hostobject) examples require the environment described in
the corresponding section.

## What the language can do and what CharacterStudio provides

The language also defines things that the application the script runs in (the host) must provide. CharacterStudio is
a host with limited capabilities:

| Language capability | Standalone script in the Script Editor | Package script run in the Script Editor |
| --- | --- | --- |
| `LoadCharacter("id")` | you bind the identifier in the **Bindings** section to an ACS file or to a character open in the Character Editor | character from the package |
| `HostCharacter("name")` | **HostCharacter** row in the **Bindings** section, bound the same way as `LoadCharacter` | same as a standalone script |
| `LoadResource`, `LoadResString` | not available: the row reports *Not available — needs a package host* and the script can't run | resources from the package, language variant chosen by the package |
| `HostObject("name")` | not available: the row reports *Not provided by CharacterStudio* and the script can't run | not available |
| Entry procedure with parameters | can't run; only `Public Sub` without required parameters is offered | same |
| `Click`, `DoubleClick` events | mouse click on the visible part of the character on the stage | same |
| `RaiseEvent` | the event is logged on the **Events** tab | same |
| Initial seed of the `Rnd` generator | always 0 (every run produces the same numbers until the script calls `Randomize` with a different number) | same |
| Limits (§17) | default values | default values |

The command line (CLI) validates scripts even without character bindings; with the `--package` option it validates
them against the package's characters and resources, and with the `--interface` option against a host interface
description. See [Command line (CLI)](cli.md).

## Script structure

```vb
Version 1.0
Option Explicit

Const Greeting As String = "Hello"
Dim Panda As Character
Dim Visits As Long

Public Sub Main()
    Set Panda = LoadCharacter("panda")
    Visits = Visits + 1
    Panda.Show
    Panda.Speak Greeting & ", this is visit number " & Visits & "."
End Sub

Public Sub Goodbye()
    Panda.Hide
End Sub
```

- The first line that is neither empty nor a comment must be `Version 1.0` (otherwise `missing-version`). Validation
  rejects a higher language version (`Version 1.1`, `Version 2.0`) with an `unsupported-version` error.
- At module level (outside procedures), only `Option Explicit`, `Const`, `Dim`, `Dim WithEvents`, `Type`, `Event`
  and procedures are allowed. Executable statements belong only in procedures. `Option Explicit` is optional;
  declarations are always required.
- One file is one module. A script can't load or call another script.
- An entry procedure is a `Public Sub`. A `Sub` without `Public` is private (in VB6 it would be public).
  `Public Function` isn't allowed (`invalid-entry`); a script passes results to the host through events.
- Module variables keep their values for the whole lifetime of the script instance. In the example above, the host
  could run `Main`, later `Goodbye`, and `Panda` would still refer to the same character. The Script Editor, however,
  always runs only one entry procedure per run; the others are ordinary procedures the script can call.

In the entry procedure list on the toolbar, CharacterStudio offers only `Public Sub` procedures without required
parameters (`Optional` parameters are fine) and preselects `Main`.

## Lexical rules

- The language is case-insensitive (`panda.show` = `Panda.Show`); the editor keeps your spelling as you type it.
- Text is UTF-8. Outside strings and comments, only ASCII characters are allowed: identifiers can't contain
  diacritics, strings and comments can.
- A comment starts with an apostrophe `'` (or the `Rem` statement) and ends at the end of the line.
- A colon `:` separates statements on one line. A space and underscore ` _` at the end of a line continue onto the next
  line (at most 24 times). A physical line may have at most 1,000 bytes.
- An identifier starts with an ASCII letter and continues with letters, digits or `_` (at most 255 characters).
- An integer without a decimal point is `Integer` (up to 32,767), otherwise `Long`, and beyond the `Long` range
  `Double`. A number with a decimal point or exponent (`1.5`, `2E3`) is `Double`. `&HFF` and `&O17` are always `Long`.
- A string is enclosed in quotation marks; a quotation mark inside is doubled: `"Say ""hi"""`. A string must end on the
  same line.
- Type suffixes (`x%`, `n&`, `s$`) don't exist: the type is always written after `As`. The `$` character is only part
  of the names of string functions (`Left$`, `Mid$`, `String$` …).
- Line numbers don't exist. Labels (`Failed:` on a line of its own) are used only by `On Error GoTo` and `Resume`.
- Keywords can't be used as identifiers (`reserved-word`). Some VB6 words are reserved but have no meaning
  (`Variant`, `New`, `GoSub`, `Stop`, `Each`, `Like`, `Property` …); using them reports `not-supported` with a hint
  about what to use instead.

## Data types

| Type | Values | Default value |
| --- | --- | --- |
| `Byte` | 0 … 255 | `0` |
| `Integer` | −32,768 … 32,767 | `0` |
| `Long` | −2,147,483,648 … 2,147,483,647 | `0` |
| `Single` | 32-bit floating-point number, finite values only | `0` |
| `Double` | 64-bit floating-point number, finite values only | `0` |
| `Boolean` | `True`, `False` | `False` |
| `String` | 0 … 65,536 Unicode characters | `""` |
| `Character` | reference to a character | `Nothing` |
| `Resource` | reference to a package resource (properties `Name`, `MediaType`) | `Nothing` |
| host interface | reference to a host object, for example `CodeEditor` | `Nothing` |

The language has no `Variant`, `Currency`, `Decimal`, `Date`, `LongLong` or `Object` types and no classes. A result
that would be infinite or NaN is runtime error 6 (*Overflow*); such values don't exist in the language.

## Constants and variables

| Declaration | Where | Meaning |
| --- | --- | --- |
| `Dim x As T` | module and procedure | variable; the type is required (`Dim a, b As Long` is a `missing-type` error for `a`) |
| `Dim x As Long, y As Long` | module and procedure | several variables, each with its own type |
| `Static x As T` | procedure | local variable that keeps its value between calls |
| `Const N As T = expression` | module and procedure | constant of a scalar type; the expression must be evaluable in advance |
| `Dim WithEvents x As T` | module only | variable whose events the script handles (`T` is `Character` or a host interface) |

- Module variables are visible in all procedures, procedure variables only in that procedure. There is no block scope
  (inside `If`, `For`).
- A local name must not match a module-level name (`shadowed-name`). In VB6 it would hide the module variable.
- Every variable starts with the default value of its type; local variables do so again on every call.

## Operators and conversions

```vb
Version 1.0

Public Sub Main()
    Dim small As Integer
    Dim big As Long
    Dim ratio As Double
    Dim label As String
    Dim ok As Boolean

    small = 7.5                     ' Banker's rounding: 8
    big = small * 1000              ' Integer * Integer is Integer: 8000 still fits
    ratio = 7 / 2                   ' / always divides in floating point: 3.5
    label = "Ratio: " & ratio       ' & converts numbers with CStr: "Ratio: 3.5"
    big = big + CLng("42")          ' a String needs an explicit conversion
    ok = big > 0 And Len(label) > 0 ' conditions must be Boolean
    If ok Then label = label & vbCrLf & Hex$(255)
End Sub
```

Operator precedence from highest: `^`; unary `-`; `*` `/`; `\`; `Mod`; `+` `-`; `&`; comparisons `=` `<>` `<` `>` `<=`
`>=` `Is`; `Not`; `And`; `Or`; `Xor`; `Eqv`; `Imp`.

- `/` always divides in floating point (`7 / 2` = 3.5). `\` is integer division; `Mod` is the remainder with the sign
  of the dividend. `^` computes in `Double`.
- An integer result outside the range of its type is error 6, even for an intermediate result: `Integer * Integer` is
  `Integer`, so `200 * 200` assigned to an `Integer` fails at run time.
- Division by zero is error 11 (`0 / 0` is error 6).
- `&` concatenates strings and also converts numbers and Boolean values to text. `+` joins only two strings; a string
  with a number is a `type-mismatch` error.
- `And`, `Or`, `Xor`, `Not` are logical for `Boolean` and bitwise for integers. Both sides are always evaluated (no
  short-circuit evaluation).
- A condition in `If`, `Do`, `While` must be of type `Boolean`. `If n Then` is an error; write `If n <> 0 Then`.
- `Is` compares object references (`If a Is b Then`, `If p Is Nothing Then`); `=` on objects is an error.

Conversions:

- Numeric types convert automatically on assignment and when passing arguments. Conversion to an integer rounds to the
  nearest even number (`CInt(2.5)` = 2, `CInt(3.5)` = 4); a value out of range is error 6.
- There is no automatic conversion between strings and numbers or between `Boolean` and numbers. Use `CLng`, `CDbl`,
  `Val`, `CStr`, `Str$`, `CBool`. `CInt(True)` is −1.
- Numbers are always formatted with a decimal point regardless of Windows settings (`CStr(3.5)` = `"3.5"`).

## Procedures and functions

```vb
Version 1.0

Dim Panda As Character

Public Sub Main()
    Dim x As Long, y As Long
    x = 1: y = 2
    Swap x, y                       ' ByRef is the default: x = 2, y = 1
    Swap (x), y                     ' (x) is a temporary copy: only y changes
    Set Panda = LoadCharacter("panda")
    Panda.Show
    Greet Panda, Text:="Hi!"        ' a named argument
    Call Greet(Panda)               ' Call needs parentheses; Text takes its default
    Panda.Speak "Sum: " & Sum(x, y)
End Sub

Private Sub Swap(A As Long, B As Long)
    Dim t As Long
    t = A: A = B: B = t
End Sub

Private Sub Greet(ByVal Who As Character, Optional ByVal Text As String = "Hello!")
    Who.Speak Text
End Sub

Private Function Sum(ByVal A As Long, ByVal B As Long) As Long
    Sum = A + B
End Function
```

- A procedure is called without parentheses (`Swap x, y`) or with the `Call` keyword and parentheses
  (`Call Swap(x, y)`). Writing `Swap(x, y)` as a statement is a `call-parentheses` error. A function in an expression
  is called with parentheses: `Sum(x, y)`.
- A function returns a value by assigning to its own name (`Sum = A + B`). The result starts with the default value of
  its type.
- A parameter without `ByVal` is `ByRef`: the procedure works directly with the caller's variable. A variable passed
  `ByRef` must have exactly the parameter's type (`byref-type-mismatch`). An expression, a constant or an argument in
  parentheses is passed as a temporary copy.
- An `Optional` parameter must have a default value and come after the required ones. `IsMissing` doesn't exist.
- Named arguments (`Text:="Hi!"`) work for script procedures and for character and host methods, not for built-in
  functions.
- Procedures can be called before their definition and recursively (at most 64 levels, otherwise error 28). There is
  no overloading.
- `Exit Sub` and `Exit Function` end the procedure.

## Arrays and records

```vb
Version 1.0

Private Type Spot
    X As Double
    Y As Double
End Type

Dim Route(1 To 4) As Spot
Dim Names() As String

Public Sub Main()
    Dim i As Long
    For i = LBound(Route) To UBound(Route)
        Route(i).X = i * 50
        Route(i).Y = 20
    Next i
    ReDim Names(0 To 1)
    Names(0) = "Panda"
    Names(1) = "Buddy"
    ReDim Preserve Names(0 To 2)    ' keeps Names(0) and Names(1)
    Names(2) = "Guest"
    Shout Names
End Sub

Private Sub Shout(Items() As String)  ' array parameters are always by reference
    Dim k As Long
    For k = LBound(Items) To UBound(Items)
        Items(k) = UCase$(Items(k))
    Next k
End Sub
```

### Arrays

- `Dim a(10) As Long` has bounds 0 … 10 (`Option Base` doesn't exist); `Dim m(1 To 3, 1 To 4) As Single` has two
  dimensions. At most 8 dimensions and 1,000,000 elements.
- `Dim a() As T` is a dynamic array with no elements; elements are created only by the `ReDim` statement.
  `ReDim Preserve` keeps the elements but may change only the upper bound of the last dimension.
- `Erase` resets a fixed array and frees a dynamic array. `LBound(a[, d])` and `UBound(a[, d])` return the bounds.
- An index out of bounds is error 9. An array is always passed by reference; a function can't return an array. There
  are no arrays of arrays.
- `a = b` copies the whole array into the dynamic array `a`.

### Records (user-defined types)

- `[Private] Type … End Type` only at module level; `Public Type` isn't allowed. Fields can be scalars, `Character`,
  `Resource`, other records and arrays with fixed bounds.
- The assignment `p = q` copies the values of all fields. Records can't be compared with the `=` operator.
- A record is always passed to procedures by reference (`ByVal` is a `record-byval` error). It must not be a parameter
  of an entry procedure or an event.

## Conditions and loops

```vb
Version 1.0

Dim Panda As Character

Public Sub Main()
    Dim n As Long
    Set Panda = LoadCharacter("panda")
    Panda.Show
    For n = 1 To 3
        Select Case n
            Case 1
                Panda.Play "Wave"
            Case 2, 3
                Panda.Speak "Round " & n
            Case Else
                Panda.Speak "Never here"
        End Select
    Next n
    Do While n > 0                  ' after the For loop n is 4
        n = n - 1
        If n Mod 2 = 0 Then Panda.Play "Greet" Else Panda.Speak CStr(n)
    Loop
    While Panda.Visible
        Panda.Hide
    Wend
End Sub
```

| Construct | Note |
| --- | --- |
| `If c Then … Else …` on one line | statements separated by `:` |
| `If c Then` … `ElseIf c Then` … `Else` … `End If` | |
| `Select Case e` … `Case 1, 2` … `Case 3 To 5` … `Case Is > 10` … `Case Else` … `End Select` | the first matching `Case` runs |
| `For v = a To b [Step s]` … `Next [v]` | `v` must be a local numeric variable; it can't be assigned inside the loop (`loop-variable-assigned`); a step of 0 is error 5 |
| `Do [While c \| Until c]` … `Loop` or `Do` … `Loop [While c \| Until c]` | |
| `While c` … `Wend` | |
| `Exit For`, `Exit Do` | leaves the innermost loop of that kind |
| `With object` … `.Member` … `End With` | object or record (variable, element, field) |
| `End` | ends the whole script instance, including handling of further events |

`For Each`, `GoTo` (except `On Error GoTo`), `GoSub` and `Stop` aren't in the language. Use a breakpoint instead of
`Stop`.

## Error handling

```vb
Version 1.0

Dim Panda As Character

Public Sub Main()
    On Error GoTo Failed
    Set Panda = LoadCharacter("panda")
    Panda.Show
    On Error Resume Next
    Panda.Speak "Ratio: " & Ratio(0)  ' error 11 inside Ratio: this statement is skipped
    If Err.Number = 11 Then Panda.Speak "Nothing to divide yet."
    On Error GoTo Failed
    Err.Raise 20001, "demo", "Something went wrong"
    Panda.Speak "Done."
    Exit Sub
Failed:
    Panda.Speak "Error " & Err.Number & ": " & Err.Description
    Resume Next                       ' continues after the failed statement
End Sub

Private Function Ratio(ByVal d As Long) As Double
    Ratio = 10 / d
End Function
```

- A single rule applies: an error that the procedure doesn't handle stops the procedure and propagates to the calling
  procedure (just like in VB6). An unhandled error ends the whole execution (state *Failed* in the Script Editor).
- `On Error GoTo label`, `On Error Resume Next` and `On Error GoTo 0` apply to the current procedure. `Resume Next`
  continues after the statement that caused the error (for an error inside a called procedure, after the calling
  statement); `Resume label` continues at the label. A bare `Resume` (retrying the statement) isn't allowed because it
  would send the request to the character again.
- An error in a block header (an `If` condition, `For` bounds, a `Select Case` expression) applies to the whole block:
  `Resume Next` continues only after `End If`, `Next`, `End Select`.
- `Err.Number`, `Err.Description`, `Err.Source`, `Err.Raise number[, source[, description]]` (numbers 1 … 65,535),
  `Err.Clear`. `Erl` doesn't exist.
- Cancellation isn't an error: when you stop the script with the **Stop** button or when a `Parallel Any` branch loses,
  the `On Error` handler doesn't run.
- Every error, handled or unhandled, appears in the Script Editor on the **Events** tab (*handled* / *unhandled*).

The most common runtime errors:

| Number | Meaning |
| --- | --- |
| 5 | invalid argument (for example `Sleep` over 600,000 ms, a negative length in `Left$`, `Unload` of a host character) |
| 6 | overflow (*Overflow*) |
| 9 | index out of array bounds, array with no elements |
| 11 | division by zero |
| 13 | string isn't a number (`CLng("abc")`) |
| 91 | object variable is `Nothing` |
| 1001 | the character has no such animation (for an animation that couldn't be checked in advance) |
| 1004 | the character has no such state |
| 1020 | the character request was canceled by someone else (the host, another execution) |
| 1030 | the character is already used by another `Parallel` branch |
| 1031 | the character can't be loaded |
| 1040 – 1042 | the resource doesn't exist, has a different type or is corrupted |
| 1050 | limit exceeded (for example an infinite loop without waiting: 100,000 statements in one instant of logical time) |

The complete list is in section §12.3 of the specification.

## Events

Both characters and host objects can raise events. A script receives them in two ways: with an event handler or with
the **`Wait For`** statement. The script may receive one kind of event (variable and event) in only one of these ways
(`event-observed-twice`).

```vb
Version 1.0

Dim WithEvents Panda As Character
Dim Clicks As Long
Event Greeted(ByVal Total As Long)

Public Sub Main()
    Set Panda = LoadCharacter("panda")
    Panda.Show
    Panda.Speak "Click me!"
End Sub

Private Sub Panda_Click()
    Clicks = Clicks + 1
    Panda.Play "Wave"
    RaiseEvent Greeted(Clicks)
End Sub
```

- `Dim WithEvents` is at module level. An event handler is named *variable*`_`*event*, is `Private`, is a `Sub` and
  has the event's parameters declared `ByVal` (otherwise `handler-signature`).
- A character has the `Click()` and `DoubleClick()` events. In the Script Editor they are raised by clicking the
  visible (non-transparent) part of the character on the stage. A double-click sends `Click` first, then `DoubleClick`.
- Only one execution runs in an instance at a time. An event handler therefore runs only after the entry procedure (or
  the previous event handler) finishes; until then the event waits in the queue (at most 64 events). Events aren't
  lost even when they arrive before the script starts waiting for them.
- A script with event handlers keeps waiting for events after the entry procedure finishes. The Script Editor then
  shows the state *Completed — handling events (Stop to end)*; end the run with the **Stop** button or with the `End`
  statement in the script.
- `DoEvents` inside the entry procedure runs the handlers for the events currently in the queue and then continues.
  It isn't allowed inside an event handler or a `Parallel` branch.
- Every `Set` of a `WithEvents` variable (even to the same object) discards the events of that variable that are still
  waiting in the queue.
- `Event Name(ByVal …)` and `RaiseEvent Name(…)` send an event to the host. CharacterStudio only logs it on the
  **Events** tab (**Events** filter).

`Wait For` waits for the oldest event of the given kind in the queue. The event's parameter values can be stored in
variables of exactly the same type: `Wait For Editor.RunFinished(success)`. A timeout is written as a race with `Sleep`
in a `Parallel Any` block:

```vb
Version 1.0

Dim WithEvents Panda As Character

Public Sub Main()
    Dim clicked As Boolean
    Set Panda = LoadCharacter("panda")
    Panda.Show
    Panda.Speak "Click me within five seconds."
    Parallel Any
    Branch
        Wait For Panda.Click
        clicked = True
    Branch
        Sleep 5000
    End Parallel
    If clicked Then Panda.Play "Wave" Else Panda.Speak "Never mind."
    Panda.Hide
End Sub
```

## Characters

A script gets a character in two ways: `Set Panda = LoadCharacter("panda")` loads it and the script owns it;
`Set Guide = HostCharacter("guide")` borrows it from the host (see [HostCharacter and HostObject](#hostcharacter-and-hostobject)).

- The argument of `LoadCharacter` and `HostCharacter` must be a constant string (`dynamic-name`) so that tools can
  determine the required characters without running the script. The identifier isn't a file name: the host maps it
  to an ACS file (the Script Editor does so in the **Bindings** section, a package through its entries).
- Calling `LoadCharacter` again with the same identifier returns the same character. A loaded character is hidden and
  stands at position (0, 0).
- `Unload Panda` releases a character loaded by the script and sets all variables that refer to it to `Nothing`.
  `Set Panda = Nothing` clears only the variable. A host character can't be released (error 5).
- At the end of the run, characters loaded by the script are released automatically.

### Methods that wait for the character

These methods send a request and wait until the character completes it:

| Method | Parameters | The script continues when |
| --- | --- | --- |
| `Show` | `[Fast As Boolean = False]` | the character is shown (plays the `Showing` state animation) |
| `Hide` | `[Fast As Boolean = False]` | the character is hidden (`Hiding` state) |
| `Play` | `Animation As String`, `[Interrupt As Boolean = False]` | the animation ends; a looping animation must be ended another way (`Stop`, `Parallel Any`) |
| `PlayState` | `State As String`, `[Interrupt As Boolean = False]` | the state animation starts |
| `Speak` | `Text As String`, `[Audio As Resource]`, `[Balloon As Boolean]`, `[Interrupt As Boolean = False]` | the character finishes speaking |
| `Think` | `Text As String`, `[Interrupt As Boolean = False]` | the thought balloon ends |
| `MoveTo` | `X As Double`, `Y As Double`, `[Speed As Double]` | the move ends |
| `GestureAt` | `X As Double`, `Y As Double` | the gesture ends |
| `Wait` | `Milliseconds As Long` (0 … 600,000) | the given time elapses; the character is busy the whole time |

`Interrupt:=True` interrupts whatever the character is doing. Text for `Speak` and `Think` may have at most 4,096
characters. Validation catches an unknown animation or state name in quotes in advance (`unknown-animation`,
`unknown-state`) if the identifier is bound to a character. Validation can't check a name built at run time
(`unchecked-name` warning), and the error appears only at run time (1001, 1004).

`PlayState` continues right after the state animation starts, and the next request to the same character interrupts the
state. Validation flags this with a `state-preempted` warning.

### Methods that don't wait

`Stop` (stops the character's requests except `Show` and `Hide`), `StopAll` (stops all of them),
`DismissBalloon` (closes the speech balloon).

### Properties

| Property | Type | Access |
| --- | --- | --- |
| `Name` | `String` | read: the identifier from `LoadCharacter` or the name from `HostCharacter` |
| `Left`, `Top` | `Double` | read and write: position of the top-left corner in stage pixels; writing moves the character immediately |
| `Width`, `Height` | `Double` | read: frame size times `Scale` |
| `Scale` | `Double` | read and write (greater than 0) |
| `Visible` | `Boolean` | read (the character can be shown or hidden only with the `Show` and `Hide` methods) |
| `IdleEnabled`, `SoundEffectsEnabled`, `SpeechEnabled`, `BalloonEnabled` | `Boolean` | read and write |

## Logical time

A script doesn't run by the computer clock but by logical time T, which the host owns. In the Script Editor, T is
shown on the left of the stage header (`T = 12345 ms`) and in the **Time** column of the **Events** tab.

```vb
Version 1.0

Dim Panda As Character

Public Sub Main()
    Set Panda = LoadCharacter("panda")
    Panda.Show                      ' waits until the Showing animation has ended
    Sleep 1000                      ' the script pauses; Panda may start idling
    Panda.Wait 1000                 ' Panda stays busy for one second
    Panda.MoveTo 120, 40            ' waits until the move ends
    Panda.Left = 0                  ' a property write takes no time
End Sub
```

- Statements execute one after another. Calculations, assignments and property writes take zero logical time. Time
  passes only where the script waits: for a character request to complete, on `Sleep`, on `Wait For`, for `Parallel`
  branches to finish and on host calls.
- `Sleep ms` pauses the script (the character may go idle in the meantime); `Panda.Wait ms` is a pause in the
  character's queue (the character is busy).
- The host advances logical time exactly to the moments when something can finish. With the same inputs (the same
  script, characters and identically timed clicks), a run therefore produces the same result every time, on every computer.
- In the Script Editor, T advances together with real time unless the debugger pauses the script. When paused, logical
  time stops for all characters and resumes where it left off when you continue; the pause duration doesn't exist in
  logical time.
- A computation that never waits (for example an infinite loop without `Sleep`) is terminated with error 1050 after
  100,000 statements in one instant of logical time. This error can't be handled with `On Error`.

## Parallel and Parallel Any

```vb
Version 1.0

Dim Panda As Character
Dim Buddy As Character

Public Sub Main()
    Set Panda = LoadCharacter("panda")
    Set Buddy = LoadCharacter("buddy")
    Buddy.Left = 180
    Parallel
    Branch
        Panda.Show
        Panda.Play "Wave"
    Branch
        Buddy.Show
        Buddy.Speak "Hello, Panda!"
    End Parallel
    Parallel Any
    Branch
        Panda.Play "Idle"
        Panda.Play "Idle"
    Branch
        Buddy.Wait 2000             ' the first branch to finish cancels the other one
    End Parallel
End Sub
```

- A block has 2 to 8 `Branch` branches; blocks can be nested at most four times. Nothing may stand between `Parallel`
  and the first `Branch`.
- `Parallel` ends when all branches have finished. `Parallel Any` ends as soon as one branch finishes normally; the
  other branches are canceled (their character requests are canceled; cancellation isn't an error). Whatever the
  canceled branches managed to write stays.
- Branches don't run in threads. They take turns in a fixed order, always at the points where they wait, so the result
  is predictable.
- Within a block, only one branch may use a given character for requests and property writes (`character-conflict`,
  runtime error 1030). Reading properties and `Stop` are allowed from anywhere.
- Two branches must not write to the same variable declared outside the block (`branch-assignment`). Reading is
  allowed.
- `DoEvents` and `End` must not appear in a branch or in procedures the branch calls (`invalid-in-branch`).
- An unhandled error in a branch cancels the other branches and is raised on the `Parallel` line, where it can be
  handled.

In the Script Editor, each branch is a separate execution context; when debugging, you select them on the
**Call Stack** tab (see [Tutorial 7](../07-interactive-script-tutorial.md#breakpoints-in-branches-and-execution-contexts)).

## Resources

Resources (texts, images, sounds) are supplied to the script by a CharacterPack. The script knows them only by
identifier; the package chooses the language variant.

```vb
Version 1.0

Dim Panda As Character

Public Sub Main()
    Dim words As String
    Set Panda = LoadCharacter("panda")
    words = LoadResString("greeting")       ' a text/plain resource of the package
    Panda.Show
    Panda.Speak words
End Sub
```

- `LoadResString("id")` returns the text of a `text/plain` or `text/markdown` resource.
- `LoadResource("id")` returns a `Resource` object; `Panda.Speak text, Audio:=resource` plays an `audio/wav` or
  `audio/mpeg` sound. For MP3, the speech duration is determined by the duration stored in the package.
- The identifier must be a constant string. A missing resource is error 1040, a wrong type 1041.

In the Script Editor, resources work only for a script opened from a package in the Package Editor. For a standalone
script, validation reports `resource-unresolved` and the resource row in the **Bindings** section reports
*Not available — needs a package host*. The workflow is shown in Tutorials [3](../03-package-tutorial.md) and
[8](../08-advanced-package-tutorial.md); the package format is described in [CharacterPack](characterpack.md).

## HostCharacter and HostObject

The application the script runs in can lend it its own character (`HostCharacter`) and expose its functions as host
objects (`HostObject`). A host object has an interface (type) that the host describes in a JSON file: methods,
properties and events with parameter types.

```vb
Version 1.0

Dim Guide As Character
Dim WithEvents Editor As CodeEditor

Public Sub Main()
    Dim success As Boolean
    Set Guide = HostCharacter("guide")      ' a character the host application binds
    Set Editor = HostObject("editor")       ' an object of the host's CodeEditor interface
    Guide.Speak "Your program has " & Editor.LineCount() & " lines."
    Wait For Editor.RunFinished(success)
    If success Then Guide.Speak "It works!"
End Sub
```

The `CodeEditor` interface description used to validate the example:

```json
{
  "interface": "CodeEditor",
  "members": [
    { "name": "LineCount", "kind": "function", "parameters": [], "returns": "Long" }
  ],
  "events": [
    { "name": "RunFinished", "parameters": [ { "name": "Success", "type": "Boolean" } ] }
  ]
}
```

- `HostObject` is used only in the form `Set x = HostObject("name")`; the variable type determines the interface.
  Calling a host method is a waiting point: the script continues when the host completes the call.
- Parameters and results are scalar values only. The host can't return an object to the script, and the script can't
  call anything the host hasn't described.
- Without an interface description, validation doesn't check the object's members (`unchecked-member` warning).

In CharacterStudio: a name from `HostCharacter` gets a row of kind **HostCharacter** in the **Bindings** section, and you
bind it to an ACS file or to a character from the Character Editor just like `LoadCharacter`. CharacterStudio doesn't
provide host objects: the **HostObject** row reports *Not provided by CharacterStudio*, validation reports
`host-object-missing` and the script can't run. You can write a script with host objects in CharacterStudio and
validate it with `characterstudio script-validate script.charscript --interface description.json`, but it must be run
by an application that provides those objects.

## Built-in functions and constants

Built-in functions accept only positional arguments. Positions in strings are counted from 1, in Unicode
characters.

| Group | Functions |
| --- | --- |
| Strings | `Len`, `Left$`, `Right$`, `Mid$`, `InStr([start,] s, search)`, `InStrRev`, `UCase$`, `LCase$`, `Trim$`, `LTrim$`, `RTrim$`, `Space$`, `String$(n, char)`, `Replace(s, find, replacement[, start[, count]])`, `Asc`, `Chr$` |
| Conversions | `CByte`, `CInt`, `CLng`, `CSng`, `CDbl`, `CBool`, `CStr`, `Str$`, `Val`, `Hex$`, `Oct$` |
| Math | `Abs`, `Sgn`, `Int`, `Fix`, `Round(x[, digits])`, `Sqr`, `Sin`, `Cos`, `Tan`, `Atn`, `Log`, `Exp` |
| Random numbers | `Rnd` (no argument), `Randomize [seed]` |
| Arrays | `LBound`, `UBound` |
| Objects | `LoadCharacter`, `HostCharacter`, `HostObject`, `LoadResource`, `LoadResString` |
| Constants | `True`, `False`, `Nothing`, `vbCrLf`, `vbLf`, `vbTab`, `Pi` |
| Errors | `Err` object |

Functions with `$` can also be written without it (`Left` = `Left$`), except `String$`. Not available: `Format$`,
`Split`, `Join`, `StrComp`, `StrReverse`, `Like`, `MsgBox`, `InputBox`, `Timer`, `Now`, `Date` or file operations.
`Rnd` returns a `Single` in the range 0 to 1; `Int(Rnd * 6) + 1` is a die roll. `Randomize` without a number resets
the generator to its initial seed; `Randomize 7` sets it to 7: the same seed always produces the same sequence of
numbers. `UCase$`, `LCase$` and number conversions don't depend on the Windows language.

## Diagnostics

The Script Editor validates the script continuously as you type (the **Diagnostics** tab, underlines in the code), the
Package Editor validates it during package validation, and the command line validates it with `script-validate`. Each
message has a code, a severity (error or warning) and a line:column position. A script with an error can't run;
warnings don't prevent running.

| Kind | When it occurs | Example codes |
| --- | --- | --- |
| syntax | the text can't be parsed | `missing-version`, `unexpected-token`, `unterminated-string`, `call-parentheses`, `block-mismatch`, `not-supported`, `type-suffix` |
| static check | names, types, language rules | `unknown-name`, `missing-type`, `type-mismatch`, `set-required`, `set-not-allowed`, `byref-type-mismatch`, `missing-argument`, `handler-signature`, `event-observed-twice`, `character-conflict`, `branch-assignment`, `invalid-entry`, `dynamic-name` |
| static warnings | suspicious but valid code | `unused-variable`, `unreachable-code`, `state-preempted`, `unchecked-member` |
| binding | characters, animations, resources, host objects | `character-unresolved`, `unknown-animation`, `unknown-state`, `resource-unresolved`, `host-object-missing`; warning `unchecked-name` |
| runtime | error at run time | error numbers (see [Error handling](#error-handling)) |

Animations and states are checked only for identifiers bound to a character. A script validated without characters
(for example `script-validate` without `--package`) can therefore pass validation and still fail at run time with
error 1001.

The Script Editor shows runtime errors in red on the **Events** tab and in the run status (*Failed: error 11: Division
by zero (line 22)*). Double-click an event row with a line number to move the cursor to the corresponding statement.

## Main differences from VB6

CharacterScript is based on VB6 but isn't source-compatible with it. The most common surprises:

| In VB6 | In CharacterScript |
| --- | --- |
| `Sub Main()` without `Public` is public | it is private; an entry procedure must be `Public Sub` |
| `Dim x` without a type is `Variant` | the type is required; `Variant` doesn't exist |
| `Dim a, b As Long`: `a` is `Variant` | `missing-type` error |
| `"5" + 1` = 6, `"a" & 1` | `+` with a string and a number is an error; concatenate with `&`, convert with `CLng`, `CStr` |
| `If n Then`, `b = 1` for `Boolean` | both the condition and assignment to `Boolean` require `Boolean` (`If n <> 0 Then`, `CBool`) |
| `x%`, `n&`, `s$` | no type suffixes; `$` only in the names of string functions |
| `GoTo`, `GoSub`, line numbers, `Stop` | don't exist; `GoTo` only in `On Error GoTo` |
| `Resume` (retry the statement) | doesn't exist; only `Resume Next` and `Resume label` |
| `For Each`, collections, classes, `New`, `Property` | don't exist |
| `&HFFFF` = −1 (`Integer`) | `&HFFFF` = 65,535 (always `Long`) |
| a local variable may hide a module variable | `shadowed-name` error |
| `DoEvents` runs handlers at any time, even nested | runs only pending events; not allowed in a handler or a `Parallel` branch |
| `Rnd` and `Randomize` without a number use the clock | fixed generator; the same seed produces the same sequence |
| number format follows Windows settings | always a decimal point |
| `Asc`, `Chr$` use the ANSI code page | Unicode code points |
| `End` ends the program | ends the script instance |
| `MsgBox`, files, `Declare`, COM, `CreateObject` | don't exist; a script affects only characters and host objects |

Additions compared to VB6: the `Version` line, the `Character` and `Resource` types, `LoadCharacter`, `HostCharacter`,
`HostObject`, `LoadResource`, `LoadResString`, `Parallel` / `Branch` / `Parallel Any`, `Wait For`, `Sleep` and the
`Pi` constant.

## Limits

| Limit | Default value |
| --- | --- |
| script size | 1 MiB |
| physical line length | 1,000 bytes |
| block nesting | 32 (`Parallel` 4) |
| procedures / module variables / statements | 500 / 1,000 / 10,000 |
| procedure parameters | 16 |
| elements of one array | 1,000,000 |
| string length | 65,536 characters |
| call depth | 64 |
| `Sleep`, `Wait` | 600,000 ms |
| characters loaded at once | 16 |
| `Parallel` branches | 8 |
| queued events | 64 (further events are dropped and *dropped* appears on the **Events** tab) |
| statements in one instant of logical time | 100,000 (error 1050) |

## Related topics

- [Tutorial 2: Bringing a character to life with CharacterScript](../02-script-tutorial.md)
- [Tutorial 7: An interactive character and advanced debugging](../07-interactive-script-tutorial.md)
- [Keyboard shortcuts](keyboard-shortcuts.md)
- [Command line (CLI)](cli.md): `script-validate`, `script-inspect`
- [CharacterPack](characterpack.md)
