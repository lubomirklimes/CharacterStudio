# CharacterStudio: getting started

English | [Čeština](../cs/README.md)

CharacterStudio is a Windows application in which you create an animated character, teach it what to do with a short
program and finally pack it together with the program into a single file that you can pass on.

When it starts, the **Start Window** appears. From there you open one of the three editors: **Character**, **Script** or
**Package**. **Recent Projects** lists recently opened files, and **Quick Actions** contains commands for creating a new
document.

![The Start Window](../images/common/start-window.png)

## Three basic concepts

- **ACS** is a file with an animated character (extension `.acs`). It contains the images of individual frames,
  animations made of these frames and states that determine what the character does, for example when it is shown or
  hidden. The format comes from Microsoft Agent, and CharacterStudio can open, edit and create it.
- **CharacterScript** is a simple programming language similar to Visual Basic. A script (extension `.charscript`)
  tells the character when to appear, which animation to play, what to say and when to disappear.
- **CharacterPack** is a package (extension `.charpack`) that combines characters, scripts and other files, such as
  texts in several languages, into one file. A package is self-contained: it keeps working after you copy it to another
  location or another computer.

## Basic tutorials

| Tutorial | What you learn | Result |
| --- | --- | --- |
| [1. Creating your own animated character](01-character-tutorial.md) | Character Editor: a new character from GIFs, preview, frame durations, states, compilation | `Panda.acs` |
| [2. Bringing a character to life with CharacterScript](02-script-tutorial.md) | Script Editor: your first script, running it, step-by-step debugging | `hello-panda.charscript` |
| [3. Creating your own CharacterPack](03-package-tutorial.md) | Package Editor: a package with a character, a script and Czech and English text | `panda-tutorial-1.0.0.charpack` |

Work through the basic tutorials in this order, because each one builds on the result of the previous one.

## Advanced tutorials

| Tutorial | What you learn | Result |
| --- | --- | --- |
| [4. Editing an existing character and its animations](04-edit-character-tutorial.md) | decompiling an ACS file, editing animations, frames, layers and images, GIF and sprite sheet export, metadata, checks, recompilation | `Panda-v2.acs` |
| [5. Batch import, alignment and frame repair](05-animation-repair-tutorial.md) | importing a folder of GIFs with alignment, comparing frames, diagnostics, drawing, repairs and propagating them to other frames | `Panda05` project |
| [6. A character that moves between animations and talks](06-character-behavior-tutorial.md) | states and idle, frame branches and exit routes, animation requests, balloon, mouth overlays and lip-sync, sounds | `Panda-talk.acs` |
| [7. An interactive character and advanced debugging](07-interactive-script-tutorial.md) | events, conditions, functions, `Wait For`, `Parallel Any`, movement, debugging concurrent branches | `interactive-panda.charscript` |
| [8. A bilingual package with images and sound, and its maintenance](08-advanced-package-tutorial.md) | localized metadata, images and sounds, script variants, language order, renaming and maintenance, package version and digest | `panda-tutorial-1.1.0.charpack` |
| [9. Automating work from the command line](09-cli-tutorial.md) | the CharacterStudio command line, JSON output, safe overwriting, the `build-pack.ps1` script | `hello-panda-cli-1.0.0.charpack` |

The advanced tutorials do not depend on each other. Each one starts from the finished result of a basic tutorial or from
the example files.

## Reference

| Reference | Contents |
| --- | --- |
| [CharacterScript](reference/characterscript.md) | the CharacterScript language: types, statements, procedures, events, character methods, logical time, differences from VB6 |
| [CharacterPack](reference/characterpack.md) | the package format: identifiers, language variants, language selection, host requirements, validation levels, digest |
| [Command line](reference/cli.md) | all 19 commands, exit codes, error codes, JSON output, overwrite rules |
| [Keyboard shortcuts](reference/keyboard-shortcuts.md) | shortcuts of all three editors, the canvas, the pixel editor and the debugger |
| [Files and settings](reference/files-and-settings.md) | projects and files, saving and recovery, protected directories, settings, known limitations |

## What you need

- A computer with Windows 10 or later and the CharacterStudio application. For Tutorial 9, also the CharacterStudio
  command line, which ships as a separate archive.
- The example files from the [`doc/examples`](../examples/README.md) folder. Its overview also shows which file belongs
  to which tutorial.

The tutorials save all files to one working folder. In the screenshots it is `D:\Tutorial`; you can use any folder, for
example one in your Documents folder. Copy the example files into it and leave the originals in `doc/examples`
unchanged.

The tutorials give the names of buttons, menus and other controls exactly as they appear in the application.
