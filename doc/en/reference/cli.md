# Command line (CLI)

The `characterstudio.exe` program makes part of CharacterStudio's functionality available on the command line and in
scripts: it inspects and decompiles ACS files, compiles and verifies character projects, exports frames, validates
scripts, and builds, validates and extracts packages. This chapter describes all 19 commands and the common rules. For
installation and a step-by-step walkthrough, see [Tutorial 9](../09-cli-tutorial.md).

This description applies to version 1.0.0 (`characterstudio --version`). Paths in the examples are relative to the
working folder `D:\Tutorial`; output is shortened (`…`).

## Running and help

```
characterstudio <command> <input> [options]
characterstudio <command> --help
characterstudio help <command>
characterstudio --help
characterstudio --version
```

- `--help` (or `-h`) prints help to stdout and exits with code 0. For a command, it works anywhere after the command
  name, even if the rest of the line is invalid: `characterstudio pack-create work --out x.charpack --help` only shows
  help.
- `--version` prints just the version number, for example `1.0.0`.
- Running without arguments or with an unknown command is a usage error (code 64): an error JSON and the list of
  commands are printed to stderr.

## Command line rules

The rules are the same for all commands. Except where noted for individual commands, they are checked before the
command opens any file:

- Each command has exactly one input (a file or a folder), given without an option name.
- Options can appear in any order after the command name, before or after the input.
- `--` ends the options: every following argument is the input, even if it starts with a hyphen.
- The following are usage errors (code 64, error code `usage`): an unknown option (including a typo such as
  `--colums`), an option of another command, a missing required option, a missing option value, a value starting with
  `--`, a repeated option (except the repeatable `--interface`), an invalid value (`--columns 0`, `--level full`,
  `--shape 3`), a missing input and an extra argument.
- An output file with the wrong extension is also a usage error: `--out` must end with `.acs` for `compile-project`,
  with `.png` for PNG exports and with `.charpack` for `pack-create`.

> **PowerShell:** Put an argument that starts with a hyphen in quotes and precede it with `'--'`:
> `characterstudio script-validate '--' '-test.charscript'`. Without quotes, PowerShell splits it into two arguments.

## Standard output and standard error

| Stream | Contents |
| --- | --- |
| standard output (stdout) | the result: a JSON document, text or a single summary line; for codes 2 and 3, the message about the problem |
| standard error (stderr) | for codes 1, 64 and 130, a single JSON object `{"error": <code>, "message": <text>}`; for code 64 it is followed by a `Usage: …` line and a pointer to help |

For codes 1 and 130, stdout is empty and stderr contains only the JSON object, so it can be processed directly. The
exception is the warning about an unreadable list of protected directories (see
[Protected directories](#protected-directories-links-and-inputs)), which is printed as the first line of stderr before
anything else.

```
PS D:\Tutorial> characterstudio decompile Panda.acs --out PandaProject
{
  "error": "output-exists",
  "message": "The output exists: D:\\Tutorial\\PandaProject. This command never replaces existing files or folders; choose a new path."
}
```

Output encoding differs by command group:

- The `script-*` and `pack-*` commands write both text and JSON in UTF-8 without escaping, so Czech text stays readable.
- The ACS and project commands write JSON with ASCII characters only; other characters are written as `\uXXXX` (for
  example `\u0022` instead of quotation marks in a message). After parsing with a JSON parser, the text is correct.
- Error JSON is always ASCII only.
- The ACS and project commands write SHA-256 hashes in uppercase, the package commands in lowercase. Compare them
  case-insensitively.

When capturing output in PowerShell, set `[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)` beforehand;
otherwise Czech text from the `script-*` and `pack-*` commands may be read in the wrong encoding.

## Exit codes

| Code | Meaning | Where the message is |
| --- | --- | --- |
| 0 | success: done, valid, identical | stdout |
| 1 | operational error: the input cannot be read, the output already exists or is in a protected directory, ACS read error, disk error | stderr (JSON), stdout is empty |
| 2 | invalid content or failed verification: invalid script or package, a difference during verification, `scan` with failed files, source changed during `export-frames` | stdout (message or JSON document) |
| 3 | a damaged ACS 1.5 file would be imported only partially (`decompile`, `export-acd`); nothing was written, repeat the command with `--allow-partial` | stdout (JSON) |
| 64 | usage error (malformed command) | stderr (JSON + help) |
| 130 | canceled with Ctrl+C; partial output was removed and nothing was published | stderr (JSON) |

## Error codes

The `error` member of the error JSON has one of these stable values:

| Code | When |
| --- | --- |
| `usage` | malformed command (code 64) |
| `not-found` | the input does not exist, is a folder instead of a file (or vice versa), no animation with the given name exists (names are case-sensitive), the frame does not exist, the package does not have the given script or has no script at all, `characterpack.json` is missing from the folder |
| `access-denied` | the system denied access to the file |
| `output-exists` | the output already exists and the command must not replace it, or cannot replace it without `--overwrite`; or the output has the name of an existing folder (or file) |
| `destination-not-empty` | the destination folder of `export-frames` (without `--overwrite`) or `pack-extract` is not empty |
| `protected-directory` | the output would be in a protected directory |
| `invalid-destination` | the output goes through a symbolic link or directory junction, is the input file, is inside the input folder or would overwrite the input |
| `invalid-argument` | an invalid value detected only during processing |
| `invalid-json` | an invalid JSON file (for example a project) |
| `not-supported` | the operation is not possible for the given input, for example a frame without a mouth overlay for the given shape, or mouth anchors in an ACS 1.5 file |
| `io-error` | read or write error |
| `cancelled` | canceled (code 130) |
| `internal-error` | unexpected program error |

ACS file read errors have their own ACS reader code, for example `signature` (the file is not an ACS file) or
`animation-limit`. The code is always a short stable string, independent of the message text.

## JSON output

Each command group has its own convention. Do not assume that all commands accept the same `--json` option.

The ACS and project commands (`inspect`, `export-mouth`, `verify-compiled`, `compile-project`, `decompile`,
`export-acd`, `project-inspect`, `verify-project`, `mouth-anchors`) always write JSON and have no `--json` option (it is
a usage error). Enumeration values are numbers. The `scan`, `export-frames`, `export-sprite-sheet` and
`project-export-sprite-sheet` commands write only a single summary line to stdout; `scan` and `export-frames` write the
details to a JSON file.

The `script-*` and `pack-*` commands write text without the option and a single JSON document with the `--json` switch.
The document always has the members `schemaVersion` (value 1) and `command` (the command name). Members are never
omitted: a missing value is `null`, so the set of keys is stable. Member names are camelCase, enumeration values
kebab-case (`valid-unchecked`, `deep`).

Special cases:

- `scan --json <report.json>`: for the `scan` command, `--json` is not a switch but the path to the report file. The
  same option can also be written as `--out <report.json>`; using both at once is a usage error. The report has
  `schemaVersion` 2.
- `export-frames` writes `frames.json` with `schemaVersion` 1.
- `project-inspect` prints the `schemaVersion` of the project format (`agentstudio.project.json`), not the output
  version. The other JSON output of the ACS and project commands has no `schemaVersion`.

## Output files and overwriting

No command overwrites existing output without explicit consent, and no command writes to its own input.

| Command | Output | Existing output |
| --- | --- | --- |
| `export-sprite-sheet`, `project-export-sprite-sheet`, `export-mouth` | PNG file | replaced only with `--overwrite` |
| `scan` | JSON report file | replaced only with `--overwrite` |
| `pack-create` | `.charpack` file | replaced only with `--overwrite`, and only after a successful build and validation |
| `export-frames` | folder with frames | a new or empty folder; a non-empty one only with `--overwrite` (see [export-frames](#export-frames)) |
| `compile-project` | new `.acs` file | never replaced; no `--overwrite` option |
| `decompile`, `export-acd` | new folder | never replaced; no `--overwrite` option |
| `pack-extract` | new or empty folder | never writes to a non-empty folder |

Files are first written to a temporary file `.characterstudio-<id>.tmp` in the same folder and moved into place only
when complete. Folders are prepared in an adjacent staging folder `.characterstudio-staging-<id>` and published only as
a whole. If the command fails or you cancel it, the temporary file and the staging folder disappear and the previous
output remains unchanged. Missing parent folders of the output are created.

## Protected directories, links and inputs

No command writes anything to a protected directory or its subfolders (error `protected-directory`, code 1). Reading
from it is allowed. The following are protected:

- the folders from the `AGENTSTUDIO_PROTECTED_ROOTS` environment variable (separate multiple folders with semicolons),
- the folder from the `AGENTSTUDIO_CORPUS` environment variable,
- the folders from the list that you edit in the app in the ☰ › **Settings…** menu and that is stored in
  `%LOCALAPPDATA%\CharacterStudio\protected-directories.json`.

Without any setting, no folder is protected. The command line loads the list every time it runs. If the list file cannot
be read, it prints the line `Warning: … Only folders from environment variables are protected.` to stderr and continues
with protection from the environment variables only; this does not change the exit code. Details about the setting are
in [Files and settings](files-and-settings.md#protected-directories).

You can set the environment variable for a single process only (one PowerShell window or one automated run); see the
example in [Tutorial 9](../09-cli-tutorial.md#9-protected-directories).

Additional rules apply to all outputs:

- The output path must not go through a symbolic link or directory junction – not even through any parent folder. Such
  output fails with `invalid-destination`, because the link could lead into a protected directory. `pack-create`
  likewise rejects input files that are behind a link (the `symlink` diagnostic).
- The output must not be the input file and must not be inside the input folder (the project for `compile-project`,
  `project-export-sprite-sheet` and `export-acd`, the scanned folder for `scan`).

## Command overview

| Command | Purpose | Writes |
| --- | --- | --- |
| [`inspect`](#inspect) | contents of an ACS file as JSON | nothing |
| [`scan`](#scan) | check of all ACS files in a folder | JSON report |
| [`export-frames`](#export-frames) | frames of one animation as PNG | folder |
| [`export-sprite-sheet`](#export-sprite-sheet) | an animation as a single sprite sheet | PNG |
| [`export-mouth`](#export-mouth) | a frame with a mouth overlay | PNG |
| [`verify-compiled`](#verify-compiled) | comparison of a project with a compiled ACS | nothing |
| [`compile-project`](#compile-project) | compilation of a project to a new ACS | ACS |
| [`decompile`](#decompile) | decompilation of an ACS to a new project | folder |
| [`export-acd`](#export-acd) | source files for the Microsoft Agent Character Editor | folder |
| [`project-inspect`](#project-inspect) | summary of a character project | nothing |
| [`project-export-sprite-sheet`](#project-export-sprite-sheet) | sprite sheet from a project without compiling | PNG |
| [`verify-project`](#verify-project) | comparison of an ACS with a project | nothing |
| [`mouth-anchors`](#mouth-anchors) | mouth anchor diagnostics | nothing |
| [`script-validate`](#script-validate) | script validation | nothing |
| [`script-inspect`](#script-inspect) | static description of a script | nothing |
| [`pack-create`](#pack-create) | package build | `.charpack` |
| [`pack-inspect`](#pack-inspect) | package contents | nothing |
| [`pack-validate`](#pack-validate) | package validation | nothing |
| [`pack-extract`](#pack-extract) | package extraction | folder |

The ACS commands (`inspect`, `scan`, `decompile`, `export-acd`, `export-frames`, `export-sprite-sheet`,
`export-mouth`, `verify-project`) also recognize older ACS 1.5 files by their signature.

## Commands for ACS files and projects

### `inspect`

Prints the contents of an ACS file as JSON. Writes nothing.

```
characterstudio inspect <file.acs>
```

- Output: for ACS 2.x, the model from the ACS reader – the header (`major`, `minor`, `id`, `width`, `height`,
  `transparentIndex`), localized names (`names`), the palette, states (`states`), animations with frames, image and
  sound locations, and warnings (`warnings`). For ACS 1.5, an object with `"format": "acs15"`, the version, a
  description of the container, the header, the `isPartial` flag, the list of unavailable (damaged) animations
  `unavailable`, findings `findings`, conventions `conventions` and the converted character `character`.
- Exit codes: 0, 1 (the file cannot be read or is not an ACS file; reader code, for example `signature`), 64.

```
PS D:\Tutorial> characterstudio inspect Panda.acs | ConvertFrom-Json | Select-Object major, minor, width, height, transparentIndex

major            : 2
minor            : 1
width            : 512
height           : 512
transparentIndex : 0
```

### `scan`

Checks all `*.acs` files in a folder and writes a JSON report. It does not decode images or sounds; it is useful for a
quick check of a larger collection of characters.

```
characterstudio scan <directory> --json <report.json> [--recursive] [--overwrite]
characterstudio scan <directory> --out <report.json> [--recursive] [--overwrite]
```

- Options: `--json` or `--out` – the report path (required, only once); `--recursive` – include subfolders;
  `--overwrite` – replace an existing report.
- Output: a single line `total=N parsed=N unsupported=N failed=N` on stdout. The report has `schemaVersion` 2, the
  totals `total`, `parsed`, `unsupported`, `failed` and a `files` array with, for each file: `path` (relative), `size`,
  `sha256`, `signature`, `candidateVersion`, `major`, `minor`, `outcome` (`parsed`, `unsupported` or `failed`),
  `reason` (for an error in the form `<code>: <message>`), `warnings` (for ACS 1.5 also damaged animations),
  `animationCount`, `frameCount`, `scope` and `parsed`.
- Exit codes: 0 (everything read or unsupported version), 2 (at least one file failed; the report is written),
  1 (`output-exists`, `protected-directory`, `invalid-destination`, `not-found`), 64, 130.
- Overwriting: the report must not be in the scanned folder or its subfolders; an existing report is replaced only
  with `--overwrite`.

```
PS D:\Tutorial> characterstudio scan . --recursive --out ..\Reports\scan.json
total=7 parsed=7 unsupported=0 failed=0
```

### `export-frames`

Renders each frame of one animation to a separate PNG and adds a contact sheet and a `frames.json` description. Useful
for reviewing an animation in another program or comparing two versions.

```
characterstudio export-frames <file.acs> --animation <name> --out <directory> [--overwrite]
```

- Options: `--animation` – the animation name (case-sensitive); `--out` – the destination folder; `--overwrite` – see
  below.
- Output: the files `frame-0000.png`, `frame-0001.png`, …, `contact-sheet.png` (up to 12 evenly selected frames in
  four columns) and `frames.json` (`schemaVersion` 1: `source`, `sourceSha256Before`, `sourceSha256After`,
  `sourceUnchanged`, `animation`, `scope`, `warnings` and `frames` with `index`, `filename`, `durationMs`, `width`,
  `height`, `sha256` of the RGBA pixels, the number of opaque pixels `opaque` and the bounding box `bounds`). A single
  line `Exported N frames of <name>; source unchanged=True; <folder>` on stdout. The frames are a preview with
  color-key transparency; frame branches, returns, sounds and mouth overlays are not applied.
- Exit codes: 0; 2 (the export completed, but the source file changed during it – `sourceUnchanged` is `false`);
  1 (`not-found`, `output-exists`, `destination-not-empty`, `protected-directory`, `invalid-destination`, ACS reader
  codes); 64; 130 (nothing was published).

Rules for the destination folder:

1. A new folder or an existing empty folder is used directly.
2. Without `--overwrite`, the command does not write to a non-empty folder (`destination-not-empty`).
3. With `--overwrite`, it replaces only the files it writes itself: `frame-NNNN.png` (four or more digits),
   `contact-sheet.png` and `frames.json`. It deletes `frame-NNNN.png` files left over from a longer earlier export. It
   keeps all other files and subfolders; it never deletes anything recursively.
4. The command treats any file whose name matches the `frame-NNNN.png` pattern as its own, even if you created it. The
   command neither changes nor deletes any other files; remove the ones you no longer need yourself.
5. A subfolder named like an output file, or the input file stored in the destination folder under such a name, causes
   an `invalid-destination` error.
6. The frames are prepared in a staging folder next to the destination and published only when complete; `frames.json`
   is written last. A folder containing `frames.json` is therefore always complete.

```
PS D:\Tutorial> characterstudio export-frames Panda.acs --animation Idle --out frames\idle
Exported 25 frames of Idle; source unchanged=True; D:\Tutorial\frames\idle
```

### `export-sprite-sheet`

Composes all frames of one animation into a single PNG image (sprite sheet).

```
characterstudio export-sprite-sheet <file.acs> --animation <name> --out <file.png> [--columns <1-1024>] [--overwrite]
```

- Options: `--animation` (case-sensitive); `--out` (must end with `.png`); `--columns` – the number of frames per row,
  an integer 1–1024, default 6; `--overwrite`.
- Output: `Exported N frames of <name>: WxH; <file>` on stdout.
- Exit codes: 0, 1 (`not-found`, `output-exists`, `protected-directory`, `invalid-destination`, ACS reader codes), 64.
- Overwriting: an existing PNG is replaced only with `--overwrite`, through a temporary file.

```
PS D:\Tutorial> characterstudio export-sprite-sheet Panda.acs --animation Wave --out wave-sheet.png --columns 8
Exported 33 frames of Wave: 4096x2560; D:\Tutorial\wave-sheet.png
```

### `export-mouth`

Renders a single frame with the mouth overlay for the given mouth shape.

```
characterstudio export-mouth <file.acs> --animation <name> --frame <index> --shape <shape> --out <file.png> [--overwrite]
```

- Options: `--animation`; `--frame` – the frame index, starting at 0; `--shape` – `Closed`, `Wide1`, `Wide2`, `Wide3`,
  `Wide4`, `Medium` or `Narrow` (case-insensitive; numbers are not accepted); `--out` (`.png`); `--overwrite`.
- Output: JSON `{animation, frame, shape, output, warnings}`.
- Exit codes: 0; 1 (`not-found` for an unknown animation or frame, `not-supported` when the frame does not have exactly
  one renderable overlay for the shape, `output-exists`, `protected-directory`, `invalid-destination`, ACS reader
  codes); 64.
- Overwriting: like `export-sprite-sheet`. ACS 1.5 files do not store mouth overlays.

The sample `Panda.acs` has no mouth overlays, so the command fails with `not-supported` for it. The `Panda-talk.acs`
character from [Tutorial 6](../06-character-behavior-tutorial.md) has mouth overlays in the `Speak` animation:

```
PS D:\Tutorial> characterstudio export-mouth Panda-talk.acs --animation Speak --frame 0 --shape Wide2 --out speak-wide2.png
{
  "animation": "Speak",
  "frame": 0,
  "shape": "Wide2",
  "output": "D:\\Tutorial\\speak-wide2.png",
  "warnings": [
    "Auxiliary image regions/masks are not applied; preview uses palette color-key transparency only (fidelity unverified)."
  ]
}
```

### `verify-compiled`

Compares a compiled ACS file with the project it was built from and, optionally, with a project reloaded from that
ACS. Writes nothing.

```
characterstudio verify-compiled <project-directory> --acs <file.acs> [--reloaded-project <directory>]
```

- Output: JSON `{acs, reloadedProject}`. Each part has `equal`, `differenceCount` and `differences` (a list of
  `{path, detail}`, for example `character.animations[0].frames[0].durationTicks`) and the counts of compared items;
  `reloadedProject` is `null` if you did not specify the project.
- Exit codes: 0 (identical), 2 (difference; the report is on stdout), 1 (`not-found`, ACS reader codes), 64.

```
PS D:\Tutorial> characterstudio verify-compiled PandaProject --acs PandaRebuilt.acs
{
  "acs": {
    "equal": true,
    "differenceCount": 0,
    "differences": [],
    "images": 48,
    …
  },
  "reloadedProject": null
}
```

### `compile-project`

Checks a character project and compiles it to a new ACS 2.x file. The result is written to a temporary file, read
back with the ACS reader and only then moved into place.

```
characterstudio compile-project <project-directory> --out <new-file.acs>
```

- Output: JSON `{output, sha256, bytes, images, sounds, animations, notices}`.
- Exit codes: 0; 1 (`not-found`, `output-exists`, `protected-directory`, `invalid-destination`, project and ACS
  reader errors); 64 (also when `--out` does not end with `.acs`); 130.
- Overwriting: never replaces an existing file; there is no `--overwrite` option. The output must not be in the
  project folder.

```
PS D:\Tutorial> characterstudio compile-project PandaProject --out PandaRebuilt.acs
{
  "output": "D:\\Tutorial\\PandaRebuilt.acs",
  "sha256": "8770B75EF0A0FF9B76244D6755E07D5E3630ED87A94A5C6659E2BDBB9504652D",
  "bytes": 1761768,
  "images": 48,
  "sounds": 0,
  "animations": 4,
  "notices": [ … ]
}
```

### `decompile`

Converts an ACS file to a new character project that you can open in the Character Editor.

```
characterstudio decompile <file.acs> --out <new-directory> [--allow-partial]
```

- Options: `--out` – the new project folder; `--allow-partial` – for a damaged ACS 1.5 file, imports only the
  undamaged animations.
- Output: JSON `{project, sourceSha256, images, sounds, animations}`; for ACS 1.5, additionally `sourceFormat` and the
  import report `report`.
- Exit codes: 0; 3 (the ACS 1.5 file contains damaged animations and `--allow-partial` is missing: stdout contains
  `{"error": "legacy-partial", "message", "report"}` with the list of importable and skipped animations; nothing was
  written); 1 (`not-found`, `output-exists`, `protected-directory`, `invalid-destination`, ACS reader codes); 64; 130.
- Overwriting: never uses an existing folder. The project is prepared separately and published as a whole.

```
PS D:\Tutorial> characterstudio decompile Panda.acs --out PandaCopy
{
  "project": "D:\\Tutorial\\PandaCopy",
  "sourceSha256": "8770B75EF0A0FF9B76244D6755E07D5E3630ED87A94A5C6659E2BDBB9504652D",
  "images": 48,
  "sounds": 0,
  "animations": 4
}
```

### `export-acd`

Creates source files for the Microsoft Agent Character Editor: a `<name>.acd` file and the images and sounds it
references (images in the `Images` folder as BMP). The input is a project or an ACS file; an ACS file is first
decompiled to a temporary project, which is then deleted.

```
characterstudio export-acd <project-directory | file.acs> --out <new-directory> [--name <stem>] [--allow-partial]
```

- Options: `--out` – the new folder; `--name` – the `.acd` file name without the extension (the default is the
  character name; characters not allowed in file names are replaced with an underscore); `--allow-partial` – as for
  `decompile`.
- Output: JSON `{source, result}`; `result` contains `format`, `directory`, `acd`, `sha256`, counts and the list of
  written files `files`.
- Exit codes: 0, 3 (as for `decompile`), 1 (`not-found`, `output-exists`, `protected-directory`,
  `invalid-destination`, `invalid-argument`, ACS reader codes), 64, 130.
- Overwriting: the destination folder must be new and must not be inside the input project.

```
PS D:\Tutorial> characterstudio export-acd Panda.acs --out PandaAcd --name panda
{
  "source": "D:\\Tutorial\\Panda.acs",
  "result": {
    "format": "Microsoft Agent Character Description 2.1",
    "directory": "D:\\Tutorial\\PandaAcd",
    "acd": "D:\\Tutorial\\PandaAcd\\panda.acd",
    …
```

### `project-inspect`

Opens a character project and prints its summary. Writes nothing.

```
characterstudio project-inspect <project-directory>
```

- Output: JSON `{schemaVersion, sourceSha256, images, sounds, animations, warnings}`. `schemaVersion` is the version of
  the project format (`agentstudio.project.json`), not the version of this output; `animations` is a list of names.
- Exit codes: 0, 1 (`not-found`, project errors), 64.

```
PS D:\Tutorial> characterstudio project-inspect PandaProject
{
  "schemaVersion": 1,
  "sourceSha256": "8770B75EF0A0FF9B76244D6755E07D5E3630ED87A94A5C6659E2BDBB9504652D",
  "images": 48,
  "sounds": 0,
  "animations": [ "Idle", "Wave", "Greet", "Goodbye" ],
  "warnings": [ … ]
}
```

### `project-export-sprite-sheet`

Composes a project animation into a sprite sheet without compiling to ACS. Useful for checking a project in progress.

```
characterstudio project-export-sprite-sheet <project-directory> --animation <name> --out <file.png> [--columns <1-1024>] [--overwrite]
```

- Options and overwriting: like `export-sprite-sheet`; in addition, the output must not be in the project folder.
- Output: `Exported N project frames without ACS access.` on stdout.
- Exit codes: 0, 1 (`not-found`, `output-exists`, `protected-directory`, `invalid-destination`), 64.

```
PS D:\Tutorial> characterstudio project-export-sprite-sheet PandaProject --animation Greet --out greet-sheet.png
Exported 17 project frames without ACS access.
```

### `verify-project`

Compares an ACS file with a character project, typically with the project decompiled from it. Writes nothing.

```
characterstudio verify-project <file.acs> --project <directory>
```

- Output: JSON `{equal, differenceCount, differences, imageCount, soundCount, animationCount, comparedFrames,
  comparedMouths, traceCount, sourceSha256}`.
- Exit codes: 0 (identical), 2 (difference), 1 (`not-found`, ACS reader codes), 64.

```
PS D:\Tutorial> characterstudio verify-project Panda.acs --project PandaProject
{
  "equal": true,
  "differenceCount": 0,
  "differences": [],
  …
  "comparedFrames": 102,
  …
}
```

### `mouth-anchors`

Diagnostics of stored mouth anchors: for each frame with a mouth overlay, compares the stored coordinates with the
center of the overlay's opaque pixels. The result is only an approximate estimate. Writes nothing.

```
characterstudio mouth-anchors <file.acs | project-directory>
```

- Output: JSON with a summary (`frames`, `zero`, `stored`, `consistentAcrossShapes`, `inside`, `within1px`,
  `within3px`, `maxAbsDelta`) and a measurement for each frame (`measurements`).
- Exit codes: 0, 1 (`not-found`; `not-supported` for ACS 1.5 – decompile it and check the project), 64.

```
PS D:\Tutorial> characterstudio mouth-anchors Panda-talk.acs
{
  "scope": "stored mouth anchor words vs the geometric center … read-only",
  "frames": 1,
  "zero": 1,
  "stored": 0,
  …
  "measurements": [
    {
      "animationName": "Speak",
      "frame": 0,
      "stored": [ 0, 0 ],
      "center": [ 257.5, 242.5 ],
      …
}
```

## Commands for CharacterScript

Both commands analyze the script only statically, according to the CharacterScript 1.0 rules: they run nothing and
write nothing. The input is a standalone `.charscript` script or a `.charpack` package from which one script variant
is selected.

| Option | Meaning |
| --- | --- |
| `--package <file.charpack>` | standalone script only: also checks character and resource identifiers (`LoadCharacter`, `LoadResource`, `LoadResString`) and animation and state names against the given package |
| `--script <id>` | package only: which script; the default is the package's `defaultScript`, or its only script |
| `--language <tag>` | package only: the language tag of the preferred language used to select the script variant (see below) |
| `--interface <description.json>` | description of a host object interface (`HostObject`); can be specified multiple times |
| `--json` | output as a single JSON document |

Without `--package`, character, resource, animation and state names are not checked, because the script does not know
which character it will run with. A script inside a package is always checked against its own package. Without
`--interface`, host object members are not checked and are reported as `unchecked-member` warnings.

The command selects the script variant the same way as the host the package runs in: the variant in the given
language, otherwise the variant in the language with the shortened language tag (`cs-CZ` → `cs`), otherwise the
language-neutral variant, otherwise the variant in the package's first language. Without `--language`, the package's
language order applies. The output always states the language of the selected variant (`null` means the neutral
variant). The language selection rules are described in detail in the
[CharacterPack reference](characterpack.md#language-selection).

### `script-validate`

Validates the syntax and static semantics of a script.

```
characterstudio script-validate <file.charscript> [--package <file.charpack>] [--interface <description.json>]... [--json]
characterstudio script-validate <file.charpack> [--script <id>] [--language <tag>] [--interface <description.json>]... [--json]
```

- Text output: for each diagnostic, a line `<file>:<line>:<column>: <error|warning> <code>: <message>`, and at the
  end a summary `<file>: valid|invalid (N error(s), M warning(s)[, package-aware])`. A script from a package is
  labeled `<package>!<path in package>`.
- JSON: `schemaVersion`, `command`, `source` (`kind` – `file` or `package`, `path`, `script`, `language`, `entry`),
  `packageAware`, `valid`, `errors`, `warnings`, `packageError` (the package cannot be opened) and `diagnostics`
  (`code`, `category`, `severity`, `message`, `line`, `column`, `endLine`, `endColumn`).
- Exit codes: 0 (no errors; warnings are allowed), 2 (the script has errors), 1 (`not-found`: missing file, unknown
  `--script`, package without scripts), 64 (also `--script` or `--language` with a `.charscript`, `--package` with a
  `.charpack`, and a package with multiple scripts and no `defaultScript` when `--script` is missing).

```
PS D:\Tutorial> characterstudio script-validate two-pandas.charscript --package dist\hello-panda-1.0.0.charpack
D:\Tutorial\two-pandas.charscript:8:31: error character-unresolved: There is no character "buddy" (CharacterScript.md §8.1).
D:\Tutorial\two-pandas.charscript: invalid (1 error(s), 0 warning(s), package-aware)
PS D:\Tutorial> characterstudio script-validate dist\hello-panda-1.0.0.charpack --language cs-CZ
D:\Tutorial\dist\hello-panda-1.0.0.charpack!scripts/cs/hello.charscript: valid (0 error(s), 0 warning(s), package-aware)
```

A host interface description is a JSON file as defined by the CharacterScript specification (§10.2). An example is in
the [`examples/cli/host-object`](../../examples/cli/host-object/) folder:

```
PS D:\Tutorial> characterstudio script-validate host-object\editor-hint.charscript
D:\Tutorial\host-object\editor-hint.charscript:8:12: warning unchecked-member: The interface 'CodeEditor' is not described: 'HighlightLine' is not checked (CharacterScript.md §10.2).
…
D:\Tutorial\host-object\editor-hint.charscript: valid (0 error(s), 3 warning(s))
PS D:\Tutorial> characterstudio script-validate host-object\editor-hint.charscript --interface host-object\code-editor.json
D:\Tutorial\host-object\editor-hint.charscript: valid (0 error(s), 0 warning(s))
```

### `script-inspect`

Prints what static analysis knows about a script: the version, entry procedures, procedures and functions with their
signatures, module variables, constants, user-defined types, arrays, events, required characters and host objects, and
the characters and resources the script references.

```
characterstudio script-inspect <file.charscript | file.charpack> [same options as script-validate]
```

- Output: text, or with `--json` a document with the members `sha256`, `size`, `version` (`declared`, `supported`),
  `complete` (`false` when the script cannot be fully parsed), `valid`, `entryPoints`, `procedures`, `variables`,
  `constants`, `types`, `events`, `observedEvents`, `host` (`characters`, `objects`), `references` (`characters`,
  `resources` with the `resolved` flag – `null` without a package – and `dynamic` for names computed only at run time)
  and `diagnostics`.
- Exit codes: 0 (even if the script contains errors – see `valid` and `diagnostics`), 1 (`not-found`), 64 (as for
  `script-validate`).

```
PS D:\Tutorial> characterstudio script-inspect hello-panda.charscript
D:\Tutorial\hello-panda.charscript
  version 1.0 (SDK supports 1.0); complete; valid
  entry  Main()
  public  Sub Main()
  private Sub WaveTimes(ByVal count As Long)
  dim    Panda As Character
  LoadCharacter("panda")
```

## Commands for CharacterPack

### `pack-create`

Builds a package from the `characterpack.json` manifest and the files the manifest names. The input is the manifest or
the folder containing it. Item paths in the manifest are relative to the manifest folder and separated with `/` (the
same layout `pack-extract` writes).

```
characterstudio pack-create <characterpack.json | source-folder> --out <file.charpack> [--overwrite] [--interface <description.json>]... [--json]
```

- What is filled in: `size` and `sha256` are always computed from the files. If the manifest does not specify them,
  the scripts' `entries`, `hostCharacters` and `hostObjects`, the `durationMs` of MP3 resources and
  `requires.characterScript` are filled in. Files the manifest does not name are not included in the package. Input
  files are only read.
- Validation: the package is written to a temporary file next to the output and replaces the output only if it passes
  Structure, Content and Deep validation. The same input built with the same program version produces a byte-identical
  file.
- Text output: diagnostics, a `Built <file>: … ; valid` line, the package digest `digest` and the list of filled-in
  members `derived`.
- JSON: on success, `manifest`, `output`, `built: true`, `size`, `sha256` (of the file), `digest` (the package digest),
  `result`, counts, `derived`, `entries` (`path`, `size`, `sha256`) and `diagnostics`; when refused, `built: false`,
  `failure`, `derived` and `diagnostics` (`code`, `severity`, `check`, `path`, `message`, `detail`, `line`, `column`,
  `item`).
- Exit codes: 0; 2 (the package is invalid; nothing was written); 1 (`not-found` – the manifest is missing,
  `output-exists`, `protected-directory`, `invalid-destination`, `io-error`); 64 (also when `--out` does not end with
  `.charpack`).
- Overwriting: an existing file is replaced only with `--overwrite`, and only after successful validation; a failed
  build leaves it unchanged.

```
PS D:\Tutorial> characterstudio pack-create hello-pack --out dist\hello-panda-1.0.0.charpack
Built D:\Tutorial\dist\hello-panda-1.0.0.charpack: 1 character(s), 2 script(s), 0 resource(s), 1.67 MiB; valid
  digest ee0bd9245880e04c53f680ea4512c83f523a879656eee036c626e7a68054680a
  derived /scripts/0/entries, /scripts/1/entries, /requires/characterScript
```

The manifest format and the meaning of its members are described in the [CharacterPack reference](characterpack.md).

### `pack-inspect`

Prints the package identity, format version, package digest, metadata, characters (including what the ACS reader
reports about them), scripts with their entry procedures, resources with their type and size, languages and language
variants, host requirements, and the size and SHA-256 of each item verified against the archive contents.

```
characterstudio pack-inspect <file.charpack> [--json]
```

- JSON: among other members, `fileSize`, `fileSha256`, `formatVersion`, `newerMinorVersion`, `id`, `version`, `digest`,
  `name`, `description`, `languages`, `characters`, `scripts`, `resources` (each item has an `entry` with the
  `verified` flag), `localization`, `hostRequirements` and `warnings`. A package that cannot be opened has
  `opened: false` and `error`.
- Exit codes: 0, 2 (the package cannot be opened; the reason is in the output), 1 (the file cannot be read), 64.

```
PS D:\Tutorial> characterstudio pack-inspect dist\hello-panda-1.0.0.charpack
org.example.hello-panda-cli 1.0.0  "Hello Panda"  (CharacterPack 1.0)
  file     D:\Tutorial\dist\hello-panda-1.0.0.charpack  1.67 MiB
  digest   ee0bd9245880e04c53f680ea4512c83f523a879656eee036c626e7a68054680a
  languages en, cs; default character panda; default script hello; requires CharacterScript 1.0
  character panda                Acs2 512x512, 4 animations  characters/panda.acs  1761768 B  8770b75e…
  script    hello [en]           entries Main  scripts/en/hello.charscript  281 B  c2dd9866…
  script    hello [cs]           entries Main  scripts/cs/hello.charscript  278 B  40d28f93…
```

### `pack-validate`

Validates a package at the selected level.

```
characterstudio pack-validate <file.charpack> [--level structure|content|deep] [--interface <description.json>]... [--json]
```

- Levels: `structure` – the archive and the manifest; `content` – additionally item bytes, hashes, media types,
  characters and script syntax; `deep` (default) – additionally scripts against the package, references, host
  requirements, variants and MP3 durations. They correspond to the **Structure**, **Content** and **Deep** levels in
  the Package Editor.
- Result: `valid`, `valid-unchecked` (no errors, but something could not be checked, for example host object members
  without `--interface`) or `invalid`.
- Text output: diagnostics in the form `<file> <entry path>:<line>:<column>: <severity> <code>
  (<detail>): <message>` and a summary `<file>: valid at deep level (…)`.
- JSON: `path`, `level`, `result`, `digest`, `errors`, `warnings`, `totalDiagnostics`, `truncated` and `diagnostics`
  (`code`, `severity`, `check`, `path` – the item path or a JSON pointer into the manifest, `message`, `detail`,
  `line`, `column`, `item` with `kind`, `id`, `path`, `language`).
- Exit codes: 0 (`valid` or `valid-unchecked`), 2 (`invalid`), 1 (the file cannot be read), 64.

```
PS D:\Tutorial> characterstudio pack-validate dist\hello-panda-1.0.0.charpack
D:\Tutorial\dist\hello-panda-1.0.0.charpack: valid at deep level (0 error(s), 0 warning(s))
PS D:\Tutorial> characterstudio pack-validate Panda.acs --level structure
D:\Tutorial\Panda.acs: error archive-structure: No end-of-central-directory record in the last 65,557 bytes.
D:\Tutorial\Panda.acs: invalid at structure level (1 error(s), 0 warning(s))
```

### `pack-extract`

Extracts the manifest (`characterpack.json` with its original bytes) and all declared items to a folder from which
`pack-create` can rebuild the package.

```
characterstudio pack-extract <file.charpack> --out <new-folder> [--json]
```

- Checks: the package must pass Structure validation; item hashes are verified before and after writing. Unsafe paths,
  links and protected directories are rejected.
- JSON: `path`, `output`, `extracted`, `failure`, `digest`, `manifest`, `entries` (`path`, `size`, `sha256`,
  `verified`) and `diagnostics`.
- Exit codes: 0; 2 (invalid package; nothing was written); 1 (`output-exists` – a file with the name of the
  destination folder, `destination-not-empty`, `protected-directory`, `io-error`); 64.
- Overwriting: the destination folder must not exist or must be empty; nothing is overwritten. The files are prepared
  in a staging folder that becomes the destination only on success.

```
PS D:\Tutorial> characterstudio pack-extract dist\hello-panda-1.0.0.charpack --out work
Extracted 4 file(s) to D:\Tutorial\work; hashes verified.
PS D:\Tutorial> characterstudio pack-create work --out dist\rebuilt.charpack
Built D:\Tutorial\dist\rebuilt.charpack: 1 character(s), 2 script(s), 0 resource(s), 1.67 MiB; valid
  digest ee0bd9245880e04c53f680ea4512c83f523a879656eee036c626e7a68054680a
```

An unchanged extracted folder builds into a package with the same `digest`. The file bytes match if the original
package was built by CharacterStudio; for a package from another tool, the file may differ, but the digest does not.
To compare package contents, use `digest`, not the file's SHA-256.
