# CharacterStudio

CharacterStudio is a Windows desktop editor for animated characters. It opens, previews, edits and compiles
characters in the Microsoft Agent ACS format, and includes a command-line tool for inspection, export and compilation.

## ACS format support

- Opens ACS 2.1 characters and imports ACS 1.5 characters.
- Saves characters as editable projects (`agentstudio.project.json` with their image and sound assets).
- Compiles projects to ACS 2.1 and exports Microsoft Agent Character Editor (ACD) sources.

## Requirements

- Windows 10 or later
- .NET SDK 10.0 (see `global.json`)
- A checkout of [CharacterRuntime.NET](https://github.com/lubomirklimes/CharacterRuntime.NET) next to this repository

## Build and run

```
git clone https://github.com/lubomirklimes/CharacterRuntime.NET.git
git clone https://github.com/lubomirklimes/CharacterStudio.git
cd CharacterStudio
dotnet build CharacterStudio.slnx -c Release
dotnet test CharacterStudio.slnx -c Release
dotnet run --project src/CharacterStudio.App -c Release -- [file.acs | path/to/agentstudio.project.json]
dotnet run --project src/CharacterStudio.Cli -c Release -- inspect <file.acs>
```

The command-line tool is built as `characterstudio`; run it without arguments to list its commands.
Tests that need a local character corpus run when `AGENTSTUDIO_CORPUS` names that folder, and skip otherwise.

## Runtime dependency

CharacterStudio uses the public API of [CharacterRuntime.NET](https://github.com/lubomirklimes/CharacterRuntime.NET).
It currently references the runtime projects by relative path from the sibling `../CharacterRuntime.NET` checkout;
this will be replaced by the CharacterRuntime NuGet packages.
