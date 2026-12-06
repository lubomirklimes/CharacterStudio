# Files and settings

This chapter describes the files CharacterStudio works with, what is stored where, and how the application behaves when
writing or saving fails. For step-by-step instructions, see the [tutorials](../README.md).

## Document types

| Document | Extension | Editor | Editing |
| --- | --- | --- | --- |
| Compiled character | `.acs` | Character Editor | read-only; you can edit it after decompiling it to a project |
| Character project | folder with an `agentstudio.project.json` file | Character Editor | yes |
| Script | `.charscript` | Script Editor | yes |
| Package | `.charpack` | Package Editor | yes |

The **Open…** command in the **Start Window** and in the **Open ▾** menu of each editor opens any of these documents in
the right editor. To open a project, select the `agentstudio.project.json` file in the project folder.

## ACS file

An ACS file is a finished character in the Microsoft Agent 2.x format: images, palette, animations, states, sounds,
balloon data and metadata. The Character Editor opens it read-only (the status bar shows **Original ACS**). You can
browse it, play animations, try states and speech on the **Playback** tab and export frames, but you cannot change
anything in it.

To edit an ACS file, **decompile** it (the **Decompile** button) to a new project folder. The original stays unchanged.
[Tutorial 4](../04-edit-character-tutorial.md) shows how.

### Older ACS 1.5 files

CharacterStudio recognizes and opens characters in the older ACS 1.5 format and can decompile them to a project. A
project created this way always compiles to ACS 2.1; the application never writes ACS 1.5 files. If some animations in
the file are damaged, decompiling would produce an incomplete character. The application reports this in advance and
creates the project only with your consent (on the command line, with the `--allow-partial` option; see the
[CLI reference](cli.md)). The **Report…** button on the **Properties** tab then shows what was loaded, skipped or
converted during the import.

## Character project

A project is an ordinary folder. You create one in three ways: as a new character (**New Character…**), by decompiling an
ACS file (**Decompile**) or with **Save As…** from another project. Typical contents:

```text
Panda\
    agentstudio.project.json   character description: metadata, palette, animations, frames, states, file references
    images\                    character images (indexed bitmaps)
    sounds\                    sounds (WAV files), if the character has any
    opaque\                    unchanged parts of the original ACS file (decompiled projects only)
    decompile-report.json      decompilation report (decompiled projects only)
```

Do not edit files in the project folder by hand or add your own files to it. When saving, CharacterStudio checks that the
folder contains only files that belong to the project. If it finds a foreign file or a change made outside the
application, it refuses to save and offers **Save As** to a new folder. It never overwrites an existing file in the
process.

To back up or move a project, copy the whole folder.

### Source and generated files

A project stores images only in the format the character uses: indexed bitmaps with the character's palette. When you
import a GIF or PNG, its colors are converted to the palette and the original file is not copied into the project. Keep
your source artwork (GIFs, high-resolution PNGs, sound recordings) outside the project folder.

An ACS file, GIF or sprite sheet exported from a project is output that can be recreated at any time. Do not save it in
the project folder.

### Save and Save As

- **Save** (Ctrl+S) saves your edits to the folder the project was opened from. If the project has no unsaved changes,
  the status bar reports *Project is already saved.*
- **Save As…** saves a complete copy of the project to a new folder. After a successful save, CharacterStudio reloads
  and checks the new copy (*Saved and standalone-validated: …*) and you continue working with it. The original folder
  stays unchanged.

A value typed into a field is confirmed with Enter or when focus leaves the field. Pending changes in sections with
**Apply** and **Revert** buttons (for example frame transitions, mouth overlays or the return animation) must be
committed with **Apply** or discarded with **Revert**. Until you do, the project cannot be saved or compiled.

When you close a window with unsaved changes, the application asks: **Yes** saves, **No** discards the changes,
**Cancel** keeps the window open.

### Safe saving and recovery

A project is never saved by overwriting files in place. CharacterStudio first writes the complete new version next to
the project, verifies it, and only then swaps it with the original. During a save, you may therefore briefly see helper
items starting with `.agentstudio-save-` in the folder that contains the project (the version being prepared, the
previous version and a record of the save in progress). They disappear after a successful save.

If an application crash or a shutdown interrupts a save, the helper items remain on disk. The next time the project is
opened or saved, CharacterStudio uses them to restore the project to the last complete version: either the save that was
just completed or the state before it. The status bar reports what happened (for example *Restored the previous project
after an interrupted save.*). If the project has also changed in another way in the meantime and recovery cannot be done
safely, the application overwrites nothing and reports where it left both versions. Do not delete such items until you
have checked their contents.

Similar short-lived items are created during compilation (`.agentstudio-compile-…`), ACD export (`.agentstudio-acd-…`)
and other exports. The resulting file appears only after it is completely written, so unfinished output never looks like
a finished file.

## Character metadata

The **Properties** tab in the Character Editor shows information about the whole character:

- **Name** and **Description** – the name and description that applications using the character see. A character can
  have a name and description in several languages; add a language with **Add language** and select it in the
  **Language** field (a numeric language code, such as `1029`, or a language tag, such as `cs-CZ`). The first language is
  shown by default.
- **Canvas** – the canvas size in pixels. It is set when the character is created, and all images are relative to it. In
  an existing project, only batch import changes it (**Import Animations from Folder…**, **Canvas** field); see
  [Tutorial 5](../05-animation-repair-tutorial.md).
- **Palette** – the character's palette (at most 256 colors). In a project, you can click a color to change it for all
  images.
- **Speech Balloon** – the balloon's appearance: font, colors, number of lines and characters per line.
- **Text-to-Speech** – legacy voice settings (SAPI 4) stored in the file. CharacterStudio only preserves this data and
  never changes it.

[Tutorial 4](../04-edit-character-tutorial.md) shows how to work with metadata, and
[Tutorial 6](../06-character-behavior-tutorial.md) covers the balloon and speech.

### Palette and transparent index

All images of a character share one palette. An image pixel does not store a color but the number of a color in the
palette (an index). One index is transparent: pixels with this index are not drawn. You choose which one in the
**Transparent index** field when you create the character (usually `0`).

This has several practical consequences:

- Changing a color in the palette affects every image that uses that index.
- When you import a GIF or PNG, each color is replaced by the nearest palette color. The import dialog shows in advance
  how many pixels will change.
- A color the palette does not contain cannot get into the character until you add it to the palette or change an
  existing color.

### Sounds

A character can have sounds assigned to individual frames. You can add a new sound from a WAV file that meets these
requirements:

- 8-bit or 16-bit PCM, Microsoft ADPCM or IMA ADPCM encoding,
- mono or stereo,
- PCM sample rate from 8 to 192 kHz and a duration of at most 60 seconds,
- size of at most 1 MiB,
- a single valid RIFF container (the file must not contain anything after the end of the WAV data).

The application refuses other formats (for example MP3, A-law, µ-law or floating-point WAV) when you add or replace a
sound. Sounds already present in a decompiled ACS file are preserved unchanged, even if the application cannot play
them. [Tutorial 6](../06-character-behavior-tutorial.md) shows how to add, replace and remove sounds.

## ACD export

The **Export ACD…** command in the **Open ▾** menu saves a project or ACS file in the ACD format: a text description of
the character with BMP images and WAV sounds, as used by the original Microsoft Agent Character Editor. The export
creates a new folder and never writes into an existing one.

ACD cannot capture everything an ACS file contains. The output therefore includes an `export-report.json` report that
lists every piece of information that was not transferred to ACD exactly. CharacterStudio cannot open or import ACD
files; the export is meant for handing a character over to other tools.

## Scripts

A script is a UTF-8 text file with the `.charscript` extension. It contains nothing but the source text: character
bindings (**Bindings**), breakpoints and run results are not saved in it. The Script Editor remembers character bindings
only for the current session. The language is described in the [CharacterScript reference](characterscript.md).

## Packages

A `.charpack` package is a single file that is also the Package Editor document: there is no separate project folder
for it. **Save** writes the package, including unfinished content, as long as its structure is valid. **Build…** creates
a release package only when full validation finds no errors. For details, see the
[CharacterPack reference](characterpack.md).

## Protected directories

A protected directory is a folder CharacterStudio never writes into: it does not save a project there, compile an ACS
file into it, export images into it or build a package into it. Use it for collections of original characters,
reference data or source code that you don't want to change by accident. The protection also covers all subfolders.

On a new computer, no folder is protected. Edit the list under ☰ › **Settings…** in the **Protected directories**
section with **Add…** and **Remove**. The list is stored for the signed-in user, and the command line uses the same
list.

In addition, folders named in these environment variables are always protected:

| Variable | Meaning |
| --- | --- |
| `AGENTSTUDIO_PROTECTED_ROOTS` | one or more protected folders separated by semicolons |
| `AGENTSTUDIO_CORPUS` | a folder with a collection of characters; always protected |

Apart from protected directories, CharacterStudio refuses to write through symbolic links and directory junctions, and
never writes output over its own input file. How the protection works on the command line is described in the
[CLI reference](cli.md#protected-directories-links-and-inputs).

## Other environment variables

| Variable | Meaning |
| --- | --- |
| `AGENTSTUDIO_RECENT_FILE` | a file path; the folder that contains it is used instead of the default folder for the recent documents list and application settings. Useful for a portable installation or a separate test environment. The protected directories list always stays in the default folder, and the command line does not use this variable. |

## Settings and recent documents

CharacterStudio stores settings per user in the `%LOCALAPPDATA%\CharacterStudio` folder:

| File | Contents |
| --- | --- |
| `recent-documents.json` | recently opened and saved documents of all editors |
| `app-settings.json` | application settings, for example the **Open the last project on startup** option in the **Start Window** |
| `script-workspace.json` | font size and tab width in the Script Editor, panel layout of the Script and Package Editors |
| `protected-directories.json` | the list of protected directories from the **Settings** dialog |

The files are plain JSON and the application manages them itself. If one is missing or damaged, the default settings
are used. The only exception is a damaged protected directories list: it is never overwritten, and the error is
reported so that the protection does not silently disappear.

The **Recent Projects** list in the **Start Window** shows documents of all three editors with the document type and the
time it was last opened. A file that has since disappeared is marked **Missing**. To remove an entry, use **Remove from
list** in the context menu; this does not delete the file on disk.

## Known limitations

- The application user interface is available in English only.
- Speech is not stored in the character. In the preview, the text is shown in the balloon and mouth movement is
  estimated from the text; the preview reads it aloud only with a Windows voice you choose on the **Playback** tab (see
  [Tutorial 6](../06-character-behavior-tutorial.md)).
- Compilation supports a documented subset of the ACS format. Parts of the original file the application does not
  understand (for example image region masks) are preserved unchanged but not used.
- ACD export is not lossless, and ACD files cannot be opened or imported.
- A new sound can be added only from a WAV file as described in [Sounds](#sounds).
- Animation quality checks and suggested repairs are heuristic. Always judge the result yourself.
- CharacterStudio does not run host objects (`HostObject`) in packages; see the
  [CharacterPack reference](characterpack.md).
