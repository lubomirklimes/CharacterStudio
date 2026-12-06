# CharacterStudio

CharacterStudio is a Windows desktop editor for animated characters in the Microsoft Agent ACS format. It has three
editors:

- **Character editor**: opens ACS files, imports and edits animations, frames, states, sounds and mouth overlays, and
  compiles editable projects to ACS 2.1 (ACS 1.5 files can be opened and imported).
- **Script editor**: edits, runs and debugs CharacterScript programs (`.charscript`) that animate the characters.
- **Package editor**: authors, validates and builds CharacterPack packages (`.charpack`) with characters, scripts,
  resources and translations.

A separate command-line tool, `characterstudio.exe`, inspects and exports ACS files, compiles projects, validates
scripts and builds, inspects, validates and extracts packages.

CharacterStudio runs on Windows 10 or later, x64.

## Download

Releases are published on [GitHub Releases](https://github.com/lubomirklimes/CharacterStudio/releases):

- `CharacterStudio-<version>-win-x64.zip`: the application; run `CharacterStudio.App.exe`.
- `CharacterStudio.Cli-<version>-win-x64.zip`: the command-line tool; run `characterstudio.exe`.
- `SHA256SUMS.txt`: checksums of both archives.

Both archives are self-contained: extract one to its own folder and run the program from there. No installer and no
.NET installation are needed. The command-line tool works on its own, without the application. Keep the extracted
folder together; it also contains `THIRD-PARTY-NOTICES.txt` and the `licenses` folder.

## Documentation

The user guide has nine tutorials and a reference (CharacterScript, CharacterPack, command line, keyboard shortcuts,
files and settings):

- [English](doc/en/README.md)
- [Čeština](doc/cs/README.md)

Installing and using the command-line tool is covered in Tutorial 9 and the command-line reference
([English](doc/en/reference/cli.md), [Čeština](doc/cs/reference/cli.md)). Settings, protected directories and known
limitations are in Files and settings ([English](doc/en/reference/files-and-settings.md),
[Čeština](doc/cs/reference/files-and-settings.md)).

## Building from source

Requirements: Windows and the .NET SDK version given in `global.json`.

```
dotnet build CharacterStudio.slnx -c Release
dotnet test CharacterStudio.slnx -c Release
```

Tests that need external characters or fixtures run only when their environment variable names the folder
(`AGENTSTUDIO_CORPUS`, `AGENTSTUDIO_GATE_K_FIXTURES`, `AGENTSTUDIO_VECERNICEK`, `AGENTSTUDIO_PANDA_SPRITES`,
`AGENTSTUDIO_PANDA_DEMO`) and are skipped otherwise. The WPF window and canvas tests need an active, unlocked desktop;
run them in a console or connected Remote Desktop session.

The release archives are built and checked with the scripts used by the GitHub workflows (PowerShell 7):

```
./.github/scripts/New-ReleaseAssets.ps1 -Output artifacts/release
./.github/scripts/Test-ReleaseAssets.ps1 -Directory artifacts/release -Version 1.0.0
```

The version is the `Version` property in `Directory.Build.props`. Pushing a tag `v<Version>` runs the release workflow,
which builds, tests and validates that revision and creates a draft GitHub release for review.

CharacterStudio uses [CharacterRuntime.NET](https://github.com/lubomirklimes/CharacterRuntime.NET) 1.1.0 through its
NuGet packages from NuGet.org (`CharacterRuntime.Acs`, `.Core`, `.Wpf`, `.Script`, `.Pack` and `.ScriptPack`); the
version is set once in `Directory.Build.props`. The script editor uses AvalonEdit. Third-party notices are in
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
