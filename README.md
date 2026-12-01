# CharacterStudio

CharacterStudio is a Windows desktop editor for animated characters in the Microsoft Agent ACS format. It opens,
previews, edits and compiles characters, and includes a command-line tool for inspection, export and compilation.

## Platform and format support

- Windows 10 or later, x64.
- Opens ACS 2.1 characters and imports ACS 1.5 characters.
- Saves characters as editable projects (`agentstudio.project.json` with their image and sound assets).
- Compiles projects to ACS 2.1 and exports Microsoft Agent Character Editor (ACD) sources.

## Building from source

Requirements: Windows and the .NET SDK 10.0 (see `global.json`). Runtime packages are restored from NuGet.org.

```
dotnet build CharacterStudio.slnx -c Release
dotnet test CharacterStudio.slnx -c Release
dotnet run --project src/CharacterStudio.App -c Release -- [file.acs | path/to/agentstudio.project.json]
```

Tests that need external characters or fixtures run only when their environment variable names the folder
(`AGENTSTUDIO_CORPUS`, `AGENTSTUDIO_GATE_K_FIXTURES`, `AGENTSTUDIO_VECERNICEK`, `AGENTSTUDIO_PANDA_SPRITES`) and are skipped otherwise.

To produce a self-contained application that does not require an installed .NET runtime:

```
dotnet publish src/CharacterStudio.App -c Release -r win-x64 --self-contained true -o publish/CharacterStudio
```

## Protected directories

Save, compile and export never write into protected directories or their subfolders. Nothing is protected by default:
add folders under Open ▾ › Settings… (stored per user in `%LOCALAPPDATA%\CharacterStudio\protected-directories.json`,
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

## Runtime

CharacterStudio uses the public API of [CharacterRuntime.NET](https://github.com/lubomirklimes/CharacterRuntime.NET)
through its NuGet packages `CharacterRuntime.Acs`, `CharacterRuntime.Core` and `CharacterRuntime.Wpf`.
