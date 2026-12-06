# CharacterStudio

CharacterStudio is a Windows desktop editor for animated characters in the Microsoft Agent ACS format. It opens,
previews, edits and compiles characters, edits, runs and debugs CharacterScript programs that animate them, authors and
builds CharacterPack packages, and includes a command-line tool for inspection, export, compilation, script validation
and package builds.

## Documentation

User guide with tutorials and reference: [English](doc/en/README.md) | [Čeština](doc/cs/README.md).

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
add folders under ☰ › Settings… in any editor (stored per user in `%LOCALAPPDATA%\CharacterStudio\protected-directories.json`,
also read by the CLI), or list them in `AGENTSTUDIO_PROTECTED_ROOTS` separated by `;`. `AGENTSTUDIO_CORPUS` is always protected.

## Downloads

Pushing a version tag (`v<major>.<minor>.<patch>[-<prerelease>]`) builds a GitHub Release with
`CharacterStudio-<version>-win-x64.zip`, `CharacterStudio.Cli-<version>-win-x64.zip` and `SHA256SUMS.txt`.
Extract an archive and run `CharacterStudio.App.exe` or `characterstudio.exe`; no installer is needed.

## Command-line tool

`characterstudio` inspects, scans and decompiles ACS files, exports frames, sprite sheets and mouth overlays, compiles and
verifies editable projects, exports ACD sources, validates and inspects CharacterScript, and builds, inspects, validates and
extracts CharacterPack packages. `characterstudio --help` lists every command; `characterstudio <command> --help` describes
one (both on stdout, exit code 0). From source: `dotnet run --project src/CharacterStudio.Cli -c Release -- <command> ...`.

| Command | Purpose |
| --- | --- |
| `inspect <file.acs>` | The character as JSON (ACS 2.x reader model; ACS 1.5 with its loading report). |
| `scan <directory> --json <report.json> [--recursive] [--overwrite]` | Parses every `*.acs`; writes a report file (`schemaVersion` 2). Here `--json` names the report file (`--out` is a synonym). |
| `export-frames <file.acs> --animation <name> --out <directory> [--overwrite]` | `frame-NNNN.png`, `contact-sheet.png` and `frames.json` of one animation. |
| `export-sprite-sheet <file.acs> --animation <name> --out <file.png> [--columns 6] [--overwrite]` | One animation as a PNG sprite sheet. |
| `export-mouth <file.acs> --animation <name> --frame <index> --shape <shape> --out <file.png> [--overwrite]` | One frame with its mouth overlay; shapes `Closed`, `Wide1`–`Wide4`, `Medium`, `Narrow` (case-insensitive). |
| `decompile <file.acs> --out <new-directory> [--allow-partial]` | An editable project from an ACS file. |
| `compile-project <project-directory> --out <new-file.acs>` | An ACS file from an editable project. |
| `verify-compiled <project-directory> --acs <file.acs> [--reloaded-project <directory>]` / `verify-project <file.acs> --project <directory>` | Compare a compiled file with its project (exit code 2 when different). |
| `export-acd <project-directory \| file.acs> --out <new-directory> [--name <stem>] [--allow-partial]` | Microsoft Agent Character Editor sources. |
| `project-inspect <project-directory>` / `project-export-sprite-sheet <project-directory> --animation <name> --out <file.png> [--columns 6] [--overwrite]` | Project summary (its `schemaVersion` is the project format's) and a sprite sheet without compiling. |
| `mouth-anchors <file.acs \| project-directory>` | Read-only mouth anchor diagnostics. |
| `script-validate <file.charscript \| file.charpack>` | Syntax and semantic validation with source locations; `--package <file.charpack>` also checks character, resource, animation and state names. |
| `script-inspect <file.charscript \| file.charpack>` | Version, entry points, procedures and signatures, variables, constants, types, arrays, events, host bindings, static and dynamic references. |
| `pack-create <characterpack.json \| folder> --out <file.charpack> [--overwrite]` | Builds a package from a manifest and the files it names; computes sizes and hashes; validates at all levels before writing. |
| `pack-inspect <file.charpack>` | Identity, digest, characters, scripts, resources, languages, host requirements and verified entry hashes. |
| `pack-validate <file.charpack> [--level structure\|content\|deep]` | SDK validation (default deep) with entry paths, items and script line/column. |
| `pack-extract <file.charpack> --out <new-folder>` | Writes the manifest and the original entries; the folder rebuilds with `pack-create`. |

In a package, `--script <id>` chooses the script (default: the package's `defaultScript`) and `--language <tag>` is a preferred
language from which the variant is selected as CharacterPack §9 does (the tag or a shorter prefix such as `cs` for `cs-CZ`, else the
language-neutral variant, else the first package language); the output names the selected variant's language.
`--interface <file.json>` (repeatable) adds a host interface description. The script and package commands print text or, with
`--json`, one JSON document (`schemaVersion` 1); the ACS and project commands always print JSON or a one-line summary.

**Arguments.** Every command takes one input and its options in any order; `--` ends the options. Unknown options, options of
another command, missing required options, repeated options (except `--interface`), options without a value, invalid values
(such as `--columns 0` or `--shape 3`) and extra arguments are usage errors, reported before any file is read.

**Exit codes and errors.** `0` success (valid, equal); `1` operational failure; `2` invalid content or failed verification
(invalid script or package, verification difference, scan with failed files, source changed during `export-frames`; the report is
on stdout); `3` a damaged ACS 1.5 file would be imported partially by `decompile` or `export-acd` (report on stdout, nothing
written; rerun with `--allow-partial`); `64` usage error; `130` cancelled with Ctrl+C. Results go to stdout; errors (exit codes 1,
64 and 130) are one JSON object on stderr, `{"error": <code>, "message": <text>}`, with the codes `usage`, `not-found`,
`access-denied`, `output-exists`, `destination-not-empty`, `protected-directory`, `invalid-destination`, `invalid-argument`,
`invalid-json`, `not-supported`, `io-error`, `cancelled`, `internal-error`, or the ACS reader's own code (such as `signature` or
`animation-limit`).

**Outputs are never overwritten silently.** `export-sprite-sheet`, `export-mouth`, `project-export-sprite-sheet`, `scan` and
`pack-create` replace an existing file only with `--overwrite`, through a temporary file, so a failed or interrupted command leaves
it unchanged. `export-frames` writes into a new or empty folder; a folder that is not empty needs `--overwrite`, which replaces only
the files the command writes (`frame-NNNN.png`, `contact-sheet.png`, `frames.json`), deletes stale `frame-NNNN.png` files and keeps
every other file and subfolder; the files are staged next to the folder and published when complete, `frames.json` last.
`compile-project`, `decompile` and `export-acd` never replace anything; `pack-extract` needs a new or empty folder. No command writes
into a protected directory, through a symbolic link or junction, or onto its input.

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
through its NuGet packages, version 1.1.0: `CharacterRuntime.Acs`, `CharacterRuntime.Core`, `CharacterRuntime.Wpf`,
`CharacterRuntime.Script`, `CharacterRuntime.Pack` and `CharacterRuntime.ScriptPack`.
