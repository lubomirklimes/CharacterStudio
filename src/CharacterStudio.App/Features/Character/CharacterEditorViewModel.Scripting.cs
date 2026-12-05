using CharacterRuntime.Core;

namespace CharacterStudio.App;

/// <summary>What the Script and Package editors may read from a Character editor: the runtime source of the opened character (an editable
/// project's in-memory source or a directly opened ACS) and its display name. The Script editor takes its own frozen snapshot of it
/// for each run and never uses the Playback tab's agent.</summary>
public sealed partial class CharacterEditorViewModel
{
    /// <summary>The opened character's runtime source (the project as edited, applied edits included), or null.</summary>
    internal ICharacterSource? ScriptCharacterSource => disposed ? null : document?.Runtime;
    /// <summary>
    /// The opened character as ACS bytes for a package (CharacterPack.md §7): an editable project is compiled into a snapshot of its
    /// current state by the existing compiler (nothing is saved or written beside the project); a directly opened ACS file is read as it is
    /// on disk. Null with the reason when no character is open or it cannot be compiled.
    /// </summary>
    internal byte[]? PackageCharacterSnapshot(out string name, out string? problem)
    {
        name = ScriptCharacterName; problem = null;
        if (disposed || document is not { } d) { problem = "No character is open in a Character editor."; return null; }
        try
        {
            if (d.Project is { } project) return CharacterStudio.Core.Packaging.PackageAssets.CompileSnapshot(project);
            if (SourcePath is { } path) return System.IO.File.ReadAllBytes(path);
            problem = "The opened character has no ACS file or project.";
            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { problem = "The character cannot be compiled: " + ex.Message; return null; }
    }

    /// <summary>The opened character's name for binding lists: its file or project name.</summary>
    internal string ScriptCharacterName => document is { } d ? (d.Project != null && ProjectDirectory != null ? System.IO.Path.GetFileName(ProjectDirectory) : DocumentNameText) : "";
}
