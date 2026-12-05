using System.IO;
using CharacterStudio.Core;
using CharacterStudio.Core.Packaging;

namespace CharacterStudio.App;

/// <summary>The kinds of document CharacterStudio opens. Characters and projects open in a Character editor, scripts in the Script
/// editor and packages in the Package editor.</summary>
public enum DocumentKind { Character, Project, Script, Package }

/// <summary>The three editor windows.</summary>
public enum EditorKind { Character, Script, Package }

/// <summary>Recognizes documents by file name: the single place that maps a path to its kind and editor.</summary>
public static class DocumentKinds
{
    /// <summary>The Open dialog filter for every supported document.</summary>
    public const string OpenFilter =
        "All supported documents|*.acs;agentstudio.project.json;*.charscript;*.charpack" +
        "|ACS characters (*.acs)|*.acs" +
        "|CharacterStudio projects (agentstudio.project.json)|agentstudio.project.json" +
        "|CharacterScript (*.charscript)|*.charscript" +
        "|CharacterPack (*.charpack)|*.charpack";

    /// <summary>The kind of the document at <paramref name="path"/>, or null when CharacterStudio does not open it.</summary>
    public static DocumentKind? Classify(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string name = Path.GetFileName(path), extension = Path.GetExtension(path);
        if (name.Equals(ProjectStore.ManifestName, StringComparison.OrdinalIgnoreCase)) return DocumentKind.Project;
        if (extension.Equals(".acs", StringComparison.OrdinalIgnoreCase)) return DocumentKind.Character;
        if (extension.Equals(ScriptDocument.Extension, StringComparison.OrdinalIgnoreCase)) return DocumentKind.Script;
        if (extension.Equals(PackageFiles.Extension, StringComparison.OrdinalIgnoreCase)) return DocumentKind.Package;
        return null;
    }

    public static EditorKind EditorFor(DocumentKind kind) => kind switch
    {
        DocumentKind.Script => EditorKind.Script,
        DocumentKind.Package => EditorKind.Package,
        _ => EditorKind.Character,
    };

    /// <summary>The label shown for a document kind ("Character" for an ACS file and for an editable project).</summary>
    public static string Label(DocumentKind kind) => kind switch
    {
        DocumentKind.Project => "Project",
        DocumentKind.Script => "Script",
        DocumentKind.Package => "Package",
        _ => "Character",
    };

    /// <summary>A full, comparable form of a Windows path (absolute, without a trailing separator), or null when it is not a valid path.</summary>
    public static string? Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Trim())); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException) { return null; }
    }

    /// <summary>Two paths name the same file (Windows paths compare without case).</summary>
    public static bool SamePath(string? a, string? b) =>
        Normalize(a) is { } x && Normalize(b) is { } y && string.Equals(x, y, StringComparison.OrdinalIgnoreCase);

    /// <summary>Temporary copies of package characters (written for the Character editor) are not recent documents.</summary>
    public static bool IsTemporaryCopy(string path) =>
        Normalize(path) is { } full && Normalize(Path.Combine(Path.GetTempPath(), "CharacterStudio")) is { } temp &&
        full.StartsWith(temp + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
