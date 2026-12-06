# Automating work from the command line

Many of the things you did in the editors in the previous tutorials can also be done by `characterstudio.exe`,
without the app window. In this tutorial you install it and use it to inspect the panda, decompile and recompile it,
export frames, validate scripts and build a bilingual package. Finally, you hand the whole package build over to the
PowerShell script `build-pack.ps1`, which you can run repeatedly or in an automated build.

This tutorial takes about 40 minutes. It assumes basic PowerShell knowledge: you can open a PowerShell window, change
to a folder and run a command. All commands and options are described in full in the [command-line reference](reference/cli.md).
The command line has no windows, so instead of screenshots this tutorial shows command output as text.

## What you need

- A computer with Windows 10 or later (x64) and Windows PowerShell 5.1, which ships with Windows, or PowerShell 7.
- The `CharacterStudio.Cli-1.0.0-win-x64.zip` archive and the `SHA256SUMS.txt` file from the CharacterStudio release page.
- Sample files from the [`doc/examples`](../examples/README.md) folder:

  | File | Used for |
  | --- | --- |
  | [`completed/Panda.acs`](../examples/completed/Panda.acs) | the character for all steps |
  | [`completed/hello-panda.charscript`](../examples/completed/hello-panda.charscript) | script validation (step 6) |
  | [`completed/two-pandas.charscript`](../examples/completed/two-pandas.charscript) | script validation against a package (step 7) |
  | [`cli/hello-pack`](../examples/cli/hello-pack/) | package source folder: manifest and English and Czech script variants (step 7) |
  | [`cli/build-pack.ps1`](../examples/cli/build-pack.ps1) | package build script (step 10) |

Copy the files and the `hello-pack` folder to a working folder. In this tutorial it is `D:\Tutorial`; all commands are
run in it (`Set-Location D:\Tutorial`). The listings in this tutorial are real program output, shortened in places (`…`).

## 1. Installation

The command line is a standalone program: it needs no installer or additional runtime and does not depend on the
CharacterStudio app.

1. Download `CharacterStudio.Cli-1.0.0-win-x64.zip` and `SHA256SUMS.txt` to the same folder and, in that folder, verify
   that the archive was not corrupted during download. The hash printed by the command must match the archive's line in
   `SHA256SUMS.txt`:

   ```powershell
   (Get-FileHash .\CharacterStudio.Cli-1.0.0-win-x64.zip -Algorithm SHA256).Hash.ToLower()
   Select-String CharacterStudio.Cli SHA256SUMS.txt
   ```

2. Unblock the downloaded archive and extract it to its own folder, for example `C:\Tools\CharacterStudio.Cli`:

   ```powershell
   Unblock-File .\CharacterStudio.Cli-1.0.0-win-x64.zip
   Expand-Archive .\CharacterStudio.Cli-1.0.0-win-x64.zip C:\Tools\CharacterStudio.Cli
   ```

   The folder contains `characterstudio.exe`, the libraries it needs and the license files (`THIRD-PARTY-NOTICES.txt`,
   the `licenses` folder). Do not move individual files; the program needs the whole folder.

3. Add the folder to the `Path` variable so that you can type just `characterstudio`. For the current PowerShell window:

   ```powershell
   $env:Path = "C:\Tools\CharacterStudio.Cli;$env:Path"
   ```

   To add it permanently, use Windows settings (**Edit environment variables for your account** › `Path`). Without
   changing `Path`, you can also run the program by its full path: `& C:\Tools\CharacterStudio.Cli\characterstudio.exe`.

4. Verify that the program runs:

   ```
   PS D:\Tutorial> characterstudio --version
   1.0.0
   ```

> **Tip:** If you want to capture the program's output in a variable, set
> `[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)` at the start of your session. The script and package
> commands write UTF-8, and without this setting Czech characters could be read incorrectly.

## 2. Help

`characterstudio --help` lists all 19 commands, the common rules, the exit codes and the error codes:

```
PS D:\Tutorial> characterstudio --help
characterstudio 1.0.0 - CharacterStudio command-line tool

Usage:
  characterstudio <command> <input> [options]
  characterstudio <command> --help        help for one command (stdout, exit code 0)
  characterstudio --help | --version

ACS and project commands (JSON or a summary line on stdout; …):
  inspect <file.acs>
  scan <directory> --json <report.json> [--recursive] [--overwrite]
  export-frames <file.acs> --animation <name> --out <directory> [--overwrite]
  …
```

For help on a single command, use `characterstudio <command> --help` or `characterstudio help <command>`:

```
PS D:\Tutorial> characterstudio help export-frames
characterstudio export-frames <file.acs> --animation <name> --out <directory> [--overwrite]

Composes every frame of one animation (names are case-sensitive) as a color-key sequential preview and writes frame-0000.png,
…
```

All commands have the same form: the command name, one input (a file or a folder) and options in any order. A typo in
an option is never silently ignored – the command fails and does nothing.

## 3. Inspecting an ACS file

The `inspect` command prints the entire contents of an ACS file as JSON. The listing is long, but PowerShell can convert
it to an object and pick out what you need:

```
PS D:\Tutorial> $acs = characterstudio inspect Panda.acs | ConvertFrom-Json
PS D:\Tutorial> $acs.animations | ForEach-Object { '{0}: {1} frames' -f $_.name, $_.frames.Count }
Idle: 25 frames
Wave: 33 frames
Greet: 17 frames
Goodbye: 27 frames
PS D:\Tutorial> $acs.states

Showing Hiding    IdlingLevel1
------- ------    ------------
{Greet} {Goodbye} {Idle}
```

The panda has four animations and three states, just as in [Tutorial 1](01-character-tutorial.md). `inspect` only
reads the file; it writes nothing.

## 4. Decompiling, compiling and verifying

1. Decompile `Panda.acs` to a new character project:

   ```
   PS D:\Tutorial> characterstudio decompile Panda.acs --out PandaProject
   {
     "project": "D:\\Tutorial\\PandaProject",
     "sourceSha256": "8770B75EF0A0FF9B76244D6755E07D5E3630ED87A94A5C6659E2BDBB9504652D",
     "images": 48,
     "sounds": 0,
     "animations": 4
   }
   ```

   This creates the same project folder that the Character Editor creates; you can open it there.

2. Show a summary of the project:

   ```
   PS D:\Tutorial> characterstudio project-inspect PandaProject
   {
     "schemaVersion": 1,
     "sourceSha256": "8770B75EF0A0FF9B76244D6755E07D5E3630ED87A94A5C6659E2BDBB9504652D",
     "images": 48,
     "sounds": 0,
     "animations": [
       "Idle",
       "Wave",
       "Greet",
       "Goodbye"
     ],
     "warnings": [ … ]
   }
   ```

   Here `schemaVersion` is the version of the project format, not the version of the command output.

3. Compile the project to a new ACS file and compare the result with the project:

   ```
   PS D:\Tutorial> characterstudio compile-project PandaProject --out PandaRebuilt.acs
   {
     "output": "D:\\Tutorial\\PandaRebuilt.acs",
     "sha256": "8770B75EF0A0FF9B76244D6755E07D5E3630ED87A94A5C6659E2BDBB9504652D",
     "bytes": 1761768,
     …
   }
   PS D:\Tutorial> characterstudio verify-compiled PandaProject --acs PandaRebuilt.acs | Select-Object -First 6
   {
     "acs": {
       "equal": true,
       "differenceCount": 0,
       "differences": [],
       "images": 48,
   PS D:\Tutorial> (Get-FileHash Panda.acs).Hash -eq (Get-FileHash PandaRebuilt.acs).Hash
   True
   ```

   The unchanged project compiled to a byte-identical file. If you had edited the project in the meantime, for example
   changed a frame duration in the Character Editor, `verify-compiled` would return `"equal": false` against the old ACS,
   a list of differences and exit code 2.

4. Try decompiling to the same folder again:

   ```
   PS D:\Tutorial> characterstudio decompile Panda.acs --out PandaProject
   {
     "error": "output-exists",
     "message": "The output exists: D:\\Tutorial\\PandaProject. This command never replaces existing files or folders; choose a new path."
   }
   PS D:\Tutorial> $LASTEXITCODE
   1
   ```

   `decompile`, `compile-project` and `export-acd` never overwrite anything and have no `--overwrite` option. The error
   message goes to stderr as JSON, and exit code 1 tells you that the command did nothing.

## 5. Exporting frames and a sprite sheet

1. Export the frames of the `Wave` animation:

   ```
   PS D:\Tutorial> characterstudio export-frames Panda.acs --animation Wave --out frames\preview
   Exported 33 frames of Wave; source unchanged=True; D:\Tutorial\frames\preview
   PS D:\Tutorial> (Get-ChildItem frames\preview).Count
   35
   ```

   The folder contains 33 frames, `frame-0000.png` through `frame-0032.png`, the contact sheet `contact-sheet.png` and
   the description `frames.json` with the duration and other details of each frame:

   ```
   PS D:\Tutorial> (Get-Content frames\preview\frames.json -Raw | ConvertFrom-Json).frames | Select-Object -First 3 index, filename, durationMs, opaque

   index filename       durationMs opaque
   ----- --------       ---------- ------
       0 frame-0000.png        150  61635
       1 frame-0001.png         60  62221
       2 frame-0002.png         50  62545
   ```

   The animation name is case-sensitive: `--animation wave` fails with `not-found`.

2. Run the same export again. The folder is no longer empty, so the command refuses to write to it:

   ```
   PS D:\Tutorial> characterstudio export-frames Panda.acs --animation Wave --out frames\preview
   {
     "error": "destination-not-empty",
     "message": "The destination folder is not empty: D:\\Tutorial\\frames\\preview. Pass --overwrite to replace the files this command writes there (other files are kept)."
   }
   ```

3. Add a file of your own to the folder and export the shorter `Greet` animation to it with the `--overwrite` option:

   ```
   PS D:\Tutorial> Set-Content frames\preview\notes.txt 'My notes'
   PS D:\Tutorial> characterstudio export-frames Panda.acs --animation Greet --out frames\preview --overwrite
   Exported 17 frames of Greet; source unchanged=True; D:\Tutorial\frames\preview
   PS D:\Tutorial> Get-ChildItem frames\preview -Name | Select-Object -Last 4
   frame-0015.png
   frame-0016.png
   frames.json
   notes.txt
   ```

   With `--overwrite`, the command replaced only its own files and deleted the frames `frame-0017.png` through
   `frame-0032.png` left over from the longer animation. The `notes.txt` file remained. The command neither changes
   nor deletes any other files; remove the ones you no longer need yourself. The exact rules are in the
   [reference](reference/cli.md#export-frames).

4. Compose the `Wave` animation into a single image with eight frames per row:

   ```
   PS D:\Tutorial> characterstudio export-sprite-sheet Panda.acs --animation Wave --out wave-sheet.png --columns 8
   Exported 33 frames of Wave: 4096x2560; D:\Tutorial\wave-sheet.png
   PS D:\Tutorial> characterstudio export-sprite-sheet Panda.acs --animation Wave --out wave-sheet.png --columns 11
   {
     "error": "output-exists",
     "message": "The output exists: D:\\Tutorial\\wave-sheet.png. Pass --overwrite to replace it."
   }
   PS D:\Tutorial> characterstudio export-sprite-sheet Panda.acs --animation Wave --out wave-sheet.png --columns 11 --overwrite
   Exported 33 frames of Wave: 5632x1536; D:\Tutorial\wave-sheet.png
   ```

   An existing file is replaced only with `--overwrite`. The new image is written to a temporary file first, so an
   interrupted export does not damage the original image.

> **Common mistake:** A typo in an option, for example `--colums 11`, fails with a usage error and exit code 64
> (`Unknown option --colums for export-sprite-sheet`). In that case the command writes nothing.

## 6. Validating a script

1. Validate the script from [Tutorial 2](02-script-tutorial.md):

   ```
   PS D:\Tutorial> characterstudio script-validate hello-panda.charscript
   D:\Tutorial\hello-panda.charscript: valid (0 error(s), 0 warning(s))
   ```

2. Create a copy of the script with an error – leave out the `Next i` line – and validate it:

   ```
   PS D:\Tutorial> (Get-Content hello-panda.charscript) | Where-Object { $_ -notmatch 'Next i' } | Set-Content broken.charscript
   PS D:\Tutorial> characterstudio script-validate broken.charscript
   D:\Tutorial\broken.charscript:20:1: error block-mismatch: 'Next' expected.
   D:\Tutorial\broken.charscript: invalid (1 error(s), 0 warning(s))
   PS D:\Tutorial> $LASTEXITCODE
   2
   ```

   Each error has a file, line, column and code, just like on the **Diagnostics** tab in the Script Editor. Exit code 2
   means "the input is invalid"; the message about it is on stdout, not stderr.

3. See what static analysis reveals about the script:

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

A standalone script does not know which character it will get, so without a package `script-validate` does not check
character or animation names. You will see that in the next step.

## 7. A package from the command line

The `hello-pack` folder contains the `characterpack.json` manifest and two variants of the `hello` script: English
and Czech. The manifest lists only what you choose – the identifier, version, names, languages and file paths:

```json
"characters": [
  { "id": "panda", "path": "characters/panda.acs" }
],
"scripts": [
  { "id": "hello", "language": "en", "path": "scripts/en/hello.charscript", "title": "Hello" },
  { "id": "hello", "language": "cs", "path": "scripts/cs/hello.charscript", "title": "Pozdrav" }
]
```

`pack-create` fills in the sizes, SHA-256 hashes and script entry procedures itself. The manifest format is described
in the [CharacterPack reference](reference/characterpack.md).

1. Copy the panda into the source folder at the location the manifest specifies:

   ```
   PS D:\Tutorial> New-Item -ItemType Directory hello-pack\characters | Out-Null
   PS D:\Tutorial> Copy-Item Panda.acs hello-pack\characters\panda.acs
   ```

2. Build the package:

   ```
   PS D:\Tutorial> characterstudio pack-create hello-pack --out dist\hello-panda-1.0.0.charpack
   Built D:\Tutorial\dist\hello-panda-1.0.0.charpack: 1 character(s), 2 script(s), 0 resource(s), 1.67 MiB; valid
     digest ee0bd9245880e04c53f680ea4512c83f523a879656eee036c626e7a68054680a
     derived /scripts/0/entries, /scripts/1/entries, /requires/characterScript
   ```

   The package is built into a temporary file, validated at the Structure, Content and Deep levels, and only then
   saved. The `digest` line is the package digest: it identifies the package contents regardless of how the file is
   compressed. The `derived` line lists the values that the command added to the manifest.

3. Repeat the command. Without `--overwrite`, an existing package is not overwritten (`output-exists`, code 1); with
   `--overwrite`, it is replaced only after a successful build.

4. Inspect and validate the finished package:

   ```
   PS D:\Tutorial> characterstudio pack-inspect dist\hello-panda-1.0.0.charpack
   org.example.hello-panda-cli 1.0.0  "Hello Panda"  (CharacterPack 1.0)
     file     D:\Tutorial\dist\hello-panda-1.0.0.charpack  1.67 MiB
     digest   ee0bd9245880e04c53f680ea4512c83f523a879656eee036c626e7a68054680a
     languages en, cs; default character panda; default script hello; requires CharacterScript 1.0
     character panda                Acs2 512x512, 4 animations  characters/panda.acs  1761768 B  8770b75e…
     script    hello [en]           entries Main  scripts/en/hello.charscript  281 B  c2dd9866…
     script    hello [cs]           entries Main  scripts/cs/hello.charscript  278 B  40d28f93…
   PS D:\Tutorial> characterstudio pack-validate dist\hello-panda-1.0.0.charpack
   D:\Tutorial\dist\hello-panda-1.0.0.charpack: valid at deep level (0 error(s), 0 warning(s))
   ```

   By default, `pack-validate` validates at the Deep level; `--level structure` or `--level content` corresponds to the
   **Structure** and **Content** levels in the Package Editor.

5. Select a script variant by language. Without the `--language` option, the package's language order (`en`, `cs`)
   applies:

   ```
   PS D:\Tutorial> characterstudio script-validate dist\hello-panda-1.0.0.charpack
   D:\Tutorial\dist\hello-panda-1.0.0.charpack!scripts/en/hello.charscript: valid (0 error(s), 0 warning(s), package-aware)
   PS D:\Tutorial> characterstudio script-validate dist\hello-panda-1.0.0.charpack --language cs-CZ
   D:\Tutorial\dist\hello-panda-1.0.0.charpack!scripts/cs/hello.charscript: valid (0 error(s), 0 warning(s), package-aware)
   PS D:\Tutorial> (characterstudio script-validate dist\hello-panda-1.0.0.charpack --language de --json | ConvertFrom-Json).source

   kind     : package
   path     : D:\Tutorial\dist\hello-panda-1.0.0.charpack
   script   : hello
   language : en
   entry    : scripts/en/hello.charscript
   ```

   For `cs-CZ`, the Czech variant was found through the shortened language tag `cs`. The package has no German, and
   there is no neutral script variant, so the variant in the package's first language was used. The host the package
   runs in selects the variant the same way; [Tutorial 8](08-advanced-package-tutorial.md#3-how-the-language-is-selected)
   explains this in detail.

6. Validate standalone scripts against the package. With the `--package` option, characters and animations are checked
   too:

   ```
   PS D:\Tutorial> characterstudio script-validate hello-panda.charscript --package dist\hello-panda-1.0.0.charpack
   D:\Tutorial\hello-panda.charscript: valid (0 error(s), 0 warning(s), package-aware)
   PS D:\Tutorial> characterstudio script-validate two-pandas.charscript --package dist\hello-panda-1.0.0.charpack
   D:\Tutorial\two-pandas.charscript:8:31: error character-unresolved: There is no character "buddy" (CharacterScript.md §8.1).
   D:\Tutorial\two-pandas.charscript: invalid (1 error(s), 0 warning(s), package-aware)
   ```

   The two-panda script needs the `buddy` character, which the package does not have.

7. Extract the package and build it again:

   ```
   PS D:\Tutorial> characterstudio pack-extract dist\hello-panda-1.0.0.charpack --out extracted
   Extracted 4 file(s) to D:\Tutorial\extracted; hashes verified.
   PS D:\Tutorial> $a = characterstudio pack-create hello-pack --out dist\a.charpack --json | ConvertFrom-Json
   PS D:\Tutorial> $b = characterstudio pack-create extracted --out dist\b.charpack --json | ConvertFrom-Json
   PS D:\Tutorial> $a.digest -eq $b.digest
   True
   ```

   `pack-extract` writes only to a new or empty folder and never overwrites anything. The extracted folder is a valid
   source folder for `pack-create` and, unchanged, produces a package with the same digest.

## 8. Output for programs

With the `--json` switch, the `script-*` and `pack-*` commands print a single JSON document. Together with the exit
code, it lets a script determine the result without parsing text:

```
PS D:\Tutorial> $report = characterstudio pack-validate dist\hello-panda-1.0.0.charpack --json | ConvertFrom-Json
PS D:\Tutorial> if ($LASTEXITCODE -ne 0) { throw "The package is not valid: $($report.result)" }
PS D:\Tutorial> '{0} {1}' -f $report.result, $report.digest
valid ee0bd9245880e04c53f680ea4512c83f523a879656eee036c626e7a68054680a
```

Errors (codes 1, 64 and 130) go to stderr as a JSON object with a stable code in the `error` member:

```
PS D:\Tutorial> characterstudio pack-extract dist\hello-panda-1.0.0.charpack --out extracted 2> error.json
PS D:\Tutorial> $LASTEXITCODE
1
PS D:\Tutorial> (Get-Content error.json -Raw | ConvertFrom-Json).error
destination-not-empty
```

The `2>` redirection works like this in PowerShell 7. Windows PowerShell 5.1 wraps each line of stderr in its own
error text, so the file is no longer clean JSON; there, read stderr the way `build-pack.ps1` does (step 10).

Not every command has a `--json` switch. The ACS and project commands always write JSON (or a single summary line),
and for the `scan` command `--json` is the path to the report file. The conventions are summarized in the
[reference](reference/cli.md#json-output).

## 9. Protected directories

CharacterStudio never writes anything to a protected directory – neither the app nor the command line does. You edit the
list of protected directories in the app (☰ › **Settings…**), and the command line loads it every time it runs. For a
single PowerShell window or a single automated run, the `AGENTSTUDIO_PROTECTED_ROOTS` environment variable is enough:

```
PS D:\Tutorial> New-Item -ItemType Directory Approved | Out-Null
PS D:\Tutorial> Copy-Item Panda.acs Approved\
PS D:\Tutorial> $env:AGENTSTUDIO_PROTECTED_ROOTS = "$PWD\Approved"
PS D:\Tutorial> characterstudio export-sprite-sheet Approved\Panda.acs --animation Wave --out Approved\wave.png
{
  "error": "protected-directory",
  "message": "D:\\Tutorial\\Approved\\wave.png is inside a protected directory; nothing was written."
}
PS D:\Tutorial> characterstudio export-sprite-sheet Approved\Panda.acs --animation Wave --out wave-approved.png
Exported 33 frames of Wave: 3072x3072; D:\Tutorial\wave-approved.png
PS D:\Tutorial> Remove-Item Env:\AGENTSTUDIO_PROTECTED_ROOTS
```

You can read from a protected directory, but not write to it. Likewise, no command writes output through a symbolic
link or directory junction, or to its own input. For details, see
[Files and settings](reference/files-and-settings.md#protected-directories) and the
[command-line reference](reference/cli.md#protected-directories-links-and-inputs).

## 10. Building a package with a script

The [`build-pack.ps1`](../examples/cli/build-pack.ps1) script combines the previous steps into a single repeatable
procedure:

1. checks its parameters, the source folder, the manifest and the output path,
2. validates every script listed in the manifest (`script-validate`),
3. builds the package (`pack-create`),
4. validates the finished file at the Deep level (`pack-validate --level deep`),
5. prints the package digest, the size and the file's SHA-256.

It stops at the first error. It does not overwrite an existing package unless you specify `-Overwrite`. It resolves
relative paths against the working folder from the `-WorkingDirectory` parameter (the default is the current folder).
The default output is `dist\<name>-<version>.charpack`, where the name is the last part of the package identifier – the
same name the Package Editor suggests when you build (**Build…**). It looks for `characterstudio.exe` in the
`-CharacterStudio` parameter, in the `CHARACTERSTUDIO_CLI` environment variable or in `Path`. The script works in both
Windows PowerShell 5.1 and PowerShell 7.

1. Run the script in the `D:\Tutorial` folder:

   ```
   PS D:\Tutorial> .\build-pack.ps1 -Source hello-pack
   CharacterStudio CLI 1.0.0: C:\Tools\CharacterStudio.Cli\characterstudio.exe
   Package org.example.hello-panda-cli 1.0.0 from D:\Tutorial\hello-pack\characterpack.json
     script hello [en]       valid (0 error(s), 0 warning(s))
     script hello [cs]       valid (0 error(s), 0 warning(s))
     built   D:\Tutorial\dist\hello-panda-cli-1.0.0.charpack (1 character(s), 2 script(s), 0 resource(s))
     deep    valid (0 error(s), 0 warning(s))
     digest  ee0bd9245880e04c53f680ea4512c83f523a879656eee036c626e7a68054680a

   Package : D:\Tutorial\dist\hello-panda-cli-1.0.0.charpack
   Id      : org.example.hello-panda-cli
   Version : 1.0.0
   Result  : valid
   Digest  : ee0bd9245880e04c53f680ea4512c83f523a879656eee036c626e7a68054680a
   Size    : 1752728
   Sha256  : 246d019ce15413cd4054233ae67173027c17b80c48e8c737ff895f8561465743
   ```

   At the end, the script returns an object with the result, so you can use it in another script as well:
   `$r = .\build-pack.ps1 -Source hello-pack -Output dist\next.charpack; $r.Digest`.

   If PowerShell refuses to run the script because of the execution policy, run it once like this:
   `powershell -ExecutionPolicy Bypass -File .\build-pack.ps1 -Source hello-pack`. You do not need to change the
   computer's policy for this.

2. Run the script again. The package already exists, so the script stops before building anything:

   ```
   PS D:\Tutorial> .\build-pack.ps1 -Source hello-pack
   build-pack: The output exists: D:\Tutorial\dist\hello-panda-cli-1.0.0.charpack. Use -Overwrite to replace it, or choose another -Output.
   PS D:\Tutorial> $LASTEXITCODE
   1
   ```

   With `-Overwrite`, the package is built again and the old file is replaced only after successful validation.

3. Try a content error. Copy the source folder to `hello-pack-test` and, in the file
   `hello-pack-test\scripts\cs\hello.charscript`, change the animation name in the second `Panda.Play "Wave"` command
   (line 12) to `"Dance"`:

   ```
   PS D:\Tutorial> Copy-Item hello-pack hello-pack-test -Recurse
   PS D:\Tutorial> notepad hello-pack-test\scripts\cs\hello.charscript
   PS D:\Tutorial> .\build-pack.ps1 -Source hello-pack-test -Output dist\test.charpack
   CharacterStudio CLI 1.0.0: C:\Tools\CharacterStudio.Cli\characterstudio.exe
   Package org.example.hello-panda-cli 1.0.0 from D:\Tutorial\hello-pack-test\characterpack.json
     script hello [en]       valid (0 error(s), 0 warning(s))
     script hello [cs]       valid (0 error(s), 0 warning(s))
     scripts/cs/hello.charscript:12:16 error script-invalid (unknown-animation): CharacterScript unknown-animation at 12:16: "panda" has no animation "Dance" (CharacterScript.md §8.3).
   build-pack: pack-create refused the package: The package is not valid (see Diagnostics): nothing was written.
   PS D:\Tutorial> $LASTEXITCODE
   2
   PS D:\Tutorial> Test-Path dist\test.charpack
   False
   ```

   The standalone script validation did not find the error, because without a package it does not know which
   animations the panda has. Only the Deep validation during the build caught it, and the package was not written. An
   error in the script itself (for example a missing `End Sub`) would be caught by the script as early as the second
   step, and it would not run `pack-create` at all.

4. You can run the script from anywhere; specify the working folder with a parameter:

   ```
   PS D:\> powershell -NoProfile -ExecutionPolicy Bypass -File D:\Tutorial\build-pack.ps1 -Source hello-pack -WorkingDirectory D:\Tutorial -Output dist\hello-ps51.charpack
   …
     built   D:\Tutorial\dist\hello-ps51.charpack (1 character(s), 2 script(s), 0 resource(s))
     deep    valid (0 error(s), 0 warning(s))
     digest  ee0bd9245880e04c53f680ea4512c83f523a879656eee036c626e7a68054680a
   ```

Script exit codes: 0 the package is built and valid; 1 operational error (program missing, output exists, a file cannot
be read or written, protected directory); 2 invalid script or package; 64 invalid script parameters; 130 canceled with
Ctrl+C.

## 11. Automated builds and AI agents

The command line is designed so that a program can use it safely: a build server (CI) as well as an AI agent working
with your files. A few rules worth following:

- Rely on the exit code, not the text. 0 is success, 2 means invalid input (fix the content), 1 an operational problem
  (path, existing output, permissions), 64 a malformed command (fix the call, do not retry). Message text may change;
  error codes (`output-exists`, `protected-directory`…) and diagnostic codes (`unknown-animation`…) are stable.
- Read the structured output. For `script-*` and `pack-*`, use `--json`; read stdout for codes 0, 2 and 3, and stderr
  as JSON for codes 1 and 130 (the meaning of all codes is in the [reference](reference/cli.md#exit-codes)). Do not
  assume that every command has `--json`.
- Do not pass `--overwrite` automatically. Give each run a new output folder (for example based on the build number).
  If the output exists, the command stops with `output-exists` and damages nothing. Outputs are written through a
  temporary file or a staging folder, so an interrupted run does not leave a half-written file.
- Protect the originals. List folders with finished characters and approved assets in `AGENTSTUDIO_PROTECTED_ROOTS`
  for the process in which the agent or build runs. CharacterStudio then writes nothing to them, even if it gets a
  wrong path. This is a safeguard for CharacterStudio commands, not isolation: the protection does not restrict other
  tools (copying, deleting).
- Start with help and read-only commands. `--help` and command help go to stdout with code 0 and change nothing.
  `inspect`, `project-inspect`, `verify-*`, `mouth-anchors`, `script-validate`, `script-inspect`, `pack-inspect` and
  `pack-validate` write nothing and are safe to run.
- Identify a package by its digest. Store the `digest` in the build record; it does not change until the contents
  change, and two packages with the same digest are interchangeable.
- The program never prompts. It never waits for user input; Ctrl+C or terminating the job returns code 130 and removes
  the partial output.
- Check the version. At the start of a run, verify `characterstudio --version`, and when downloading the archive, verify
  its hash against `SHA256SUMS.txt`.

On a build server, just run `build-pack.ps1` as a step, for example
`pwsh -NoProfile -File build-pack.ps1 -Source hello-pack -WorkingDirectory <build folder> -CharacterStudio <path to characterstudio.exe>`.
A nonzero exit code stops the step, and the diagnostics are in the log.

## What's next

- [Command-line reference](reference/cli.md) – all 19 commands, options, outputs and overwrite rules.
- [CharacterPack reference](reference/characterpack.md) – the manifest, language variants, validation levels and the
  package digest.
- [Files and settings](reference/files-and-settings.md) – the character project, protected directories and environment
  variables.
- [Tutorial 8](08-advanced-package-tutorial.md) – the same kind of package in the Package Editor, with resources, sounds
  and maintenance.
