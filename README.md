# CharacterStudio

CharacterStudio is a Windows desktop editor for animated characters in the Microsoft Agent ACS format. It opens,
previews, edits and compiles characters, edits, runs and debugs CharacterScript programs that animate them, authors and
builds CharacterPack packages, and includes a command-line tool for inspection, export, compilation, script validation
and package builds.

## Platform and format support

- Windows 10 or later, x64.
- Opens ACS 2.1 characters and imports ACS 1.5 characters.
- Saves characters as editable projects (`agentstudio.project.json` with their image and sound assets).
- Compiles projects to ACS 2.1 and exports Microsoft Agent Character Editor (ACD) sources.
- Edits, runs and debugs CharacterScript 1.0 source files (`.charscript`).
- Opens, edits, validates and builds CharacterPack 1.0 packages (`.charpack`) and runs their scripts.

## Windows

CharacterStudio starts with the **Start window**: open the Character, Script or Package editor, create a new document, open a
file, or reopen one of the five most recent documents of any editor. Each editor is its own window, and the Home button of an
editor shows the Start window again; documents open in their editor whichever window you open them from.

- **Character editor**: one window per character (an ACS file, read-only, or an editable project).
- **Script editor**: one window with every open CharacterScript document, the stage and the debugger.
- **Package editor**: one window with one CharacterPack document.

"Open the last project on startup" in the Start window reopens the most recent document instead (off by default). Recent
documents and preferences are stored per user under `%LOCALAPPDATA%\CharacterStudio`.

## Script editor

- Editor (AvalonEdit): syntax highlighting from the SDK's tokens, line numbers, folding of procedures and blocks, Find (Ctrl+F),
  Replace (Ctrl+H), Go to Line (Ctrl+G), comment toggling (Ctrl+K Ctrl+C / Ctrl+K Ctrl+U), bracket matching, zoom (Ctrl+wheel).
- Validation with the CharacterRuntime.Script SDK while you type and on Validate; diagnostics appear as squiggles and in the
  Diagnostics list. Completion (Ctrl+Space), parameter information, procedure list and Go to Definition (F12) use the SDK syntax
  tree; animation and state names are offered for characters that are bound.
- Bindings map the script's `LoadCharacter` ids and `HostCharacter` names to the character of the active Character editor (a
  snapshot taken when the run starts: later edits apply to the next run), to ACS files added with Add ACS…, or to another ACS
  file. Resources and host objects need a package host and are reported as not available.
- Run (Ctrl+F5) or Debug (F5) on the stage, with Pause, Continue (F5), Stop (Shift+F5), Restart (Ctrl+Shift+F5), Step Into (F11),
  Step Over (F10) and Step Out (Shift+F11). Breakpoints (F9 or the editor margin) bind to executable statements; the Call Stack,
  Locals, Globals, Watch, Breakpoints and Events panels show what the SDK reports. The running text is read-only until the run ends.
- New ▾ offers examples from CharacterRuntime.Conformance; bind their character ids before running them.

## Package editor

- The document is the `.charpack` itself: New, Open (a package is never run when it is opened), Save, Save As and Close, with
  unsaved-changes questions and recent packages. Save writes a package that the SDK opens again; content and deep problems are
  allowed in a saved package and reported. No separate project format is used: an opened package is edited from its own
  entries, without the original source files.
- Left: package contents (characters, scripts, resources, localization). Centre: package properties, a character's ACS
  information and animation preview, a script's entries and references, a resource's text, image or audio, or the localization
  table. Right: properties of the selection. Bottom: diagnostics and build output.
- Characters come from ACS files or, compiled into an ACS snapshot, from the active Character editor; scripts from files, new, or
  the Script editor; resources from PNG, JPEG, WAV, MP3, text, Markdown and JSON files, added unchanged. Removing or renaming
  an item lists the scripts that use it; script text is never rewritten.
- Package scripts open in the Script editor: Save there applies the text to the package. Run and Debug use an immutable
  snapshot of the package (its characters, localized strings and audio resolved by the SDK); host characters are bound as for
  standalone scripts, and scripts that need host objects cannot run in CharacterStudio. Completion offers the package's
  character and resource ids.
- Validate ▾ runs the SDK's structure, content and deep validation (structure also after every edit). Build CharacterPack
  (Ctrl+B) writes a release package to a chosen file: the archive is written to a temporary file, validated at all three levels
  and only then replaces the output, so a failed build leaves an existing file unchanged. Entries are written in a fixed order
  with fixed timestamps, so the same content gives the same bytes with the same .NET runtime.
- Package construction lives in `CharacterStudio.Core` (`CharacterStudio.Core.Packaging`), independent of WPF.

## Building from source

Requirements: Windows and the .NET SDK 10.0 (see `global.json`). The CharacterRuntime packages are restored from NuGet.org;
their version is set once in `Directory.Build.props`.

```
dotnet build CharacterStudio.slnx -c Release
dotnet test CharacterStudio.slnx -c Release
dotnet run --project src/CharacterStudio.App -c Release -- [file.acs | agentstudio.project.json | file.charscript | file.charpack ...]
```

Tests that need external characters or fixtures run only when their environment variable names the folder
(`AGENTSTUDIO_CORPUS`, `AGENTSTUDIO_GATE_K_FIXTURES`, `AGENTSTUDIO_VECERNICEK`, `AGENTSTUDIO_PANDA_SPRITES`,
`AGENTSTUDIO_PANDA_DEMO`) and are skipped otherwise.

To produce a self-contained application that does not require an installed .NET runtime:

```
dotnet publish src/CharacterStudio.App -c Release -r win-x64 --self-contained true -o publish/CharacterStudio
```

## Protected directories

Save, compile, export and package builds never write into protected directories or their subfolders. Nothing is protected by default:
add folders under Open ▾ › Settings… in the Character editor (stored per user in `%LOCALAPPDATA%\CharacterStudio\protected-directories.json`,
also read by the CLI), or list them in `AGENTSTUDIO_PROTECTED_ROOTS` separated by `;`. `AGENTSTUDIO_CORPUS` is always protected.

## Downloads

Pushing a version tag (`v<major>.<minor>.<patch>[-<prerelease>]`) builds a GitHub Release with
`CharacterStudio-<version>-win-x64.zip`, `CharacterStudio.Cli-<version>-win-x64.zip` and `SHA256SUMS.txt`.
Extract an archive and run `CharacterStudio.App.exe` or `characterstudio.exe`; no installer is needed.

## Command-line tool

`characterstudio` inspects, scans and decompiles ACS files, exports frames, sprite sheets and mouth overlays,
compiles and verifies editable projects and exports ACD sources. Run it without arguments to list its commands.

```
dotnet run --project src/CharacterStudio.Cli -c Release -- inspect <file.acs>
```

### CharacterScript and CharacterPack commands

| Command | Purpose |
| --- | --- |
| `script-validate <file.charscript \| file.charpack>` | Syntax and semantic validation with source locations; `--package <file.charpack>` also checks character, resource, animation and state names. |
| `script-inspect <file.charscript \| file.charpack>` | Version, entry points, procedures and signatures, variables, constants, types, arrays, events, host bindings, static and dynamic references. |
| `pack-create <characterpack.json \| folder> --out <file.charpack>` | Builds a package from a manifest and the files it names; computes sizes and hashes; validates at all levels before writing. |
| `pack-inspect <file.charpack>` | Identity, digest, characters, scripts, resources, languages, host requirements and verified entry hashes. |
| `pack-validate <file.charpack> [--level structure\|content\|deep]` | SDK validation (default deep) with entry paths, items and script line/column. |
| `pack-extract <file.charpack> --out <new-folder>` | Writes the manifest and the original entries; the folder rebuilds with `pack-create`. |

In a package, `--script <id>` chooses the script (default: the package's `defaultScript`) and `--language <tag>` is a preferred
language from which the variant is selected as CharacterPack §9 does (the tag or a shorter prefix such as `cs` for `cs-CZ`, else the
language-neutral variant, else the first package language); the output names the selected variant's language.
`--interface <file.json>` (repeatable) adds a host interface description. Every command accepts `--help`, works
non-interactively and, with `--json`, prints one JSON document (`schemaVersion` 1) on stdout; errors are JSON on stderr.
Exit codes: `0` success (valid), `1` operational failure (missing file, existing output, protected directory, I/O),
`2` invalid script or package (nothing is written), `64` usage error. Outputs are never overwritten without
`--overwrite` (`pack-create` only); `pack-extract` needs a new or empty folder.

Extract, edit, validate and rebuild a package:

```
characterstudio pack-extract demo.charpack --out work
characterstudio script-validate work/scripts/demo.charscript --package demo.charpack --json
characterstudio pack-create work --out rebuilt.charpack --json
characterstudio pack-validate rebuilt.charpack --level deep --json
```

`pack-create` builds the same bytes from the same folder with the same .NET runtime; an unchanged extracted folder rebuilds
a package with the same digest and entry hashes.

## Runtime

CharacterStudio uses the public API of [CharacterRuntime.NET](https://github.com/lubomirklimes/CharacterRuntime.NET)
through its NuGet packages, version 1.0.0: `CharacterRuntime.Acs`, `CharacterRuntime.Core`, `CharacterRuntime.Wpf`,
`CharacterRuntime.Script`, `CharacterRuntime.Pack` and `CharacterRuntime.ScriptPack`.
