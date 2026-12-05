using CharacterRuntime.Pack;
using CharacterRuntime.Script;
using CharacterRuntime.ScriptPack;

namespace CharacterStudio.App;

/// <summary>
/// What a package offers a script variant (CharacterPack.md §12.1–§12.2): its characters with their animation and state names (from the
/// ACS headers), the resources this variant sees (for a variant in language L the variant of each id that §9 selects for L; for a
/// language-neutral variant every resource variant) and the package languages. Taken from the package's current authoring state.
/// </summary>
public sealed record ScriptPackageContext(string PackageTitle, IReadOnlyList<ScriptCharacterDescription> Characters, IReadOnlyList<ScriptResourceDescription> Resources,
    IReadOnlyList<string> Languages)
{
    public bool HasCharacter(string id) => Characters.Any(c => c.Id == id);
    public bool HasResource(string id) => Resources.Any(r => r.Id == id);
}

/// <summary>
/// An immutable run snapshot of a package script (CP §12.2): the bytes of the package built from the authoring state with the document's
/// text, and how to load the script variant from them. Each run opens the snapshot with the SDK (<see cref="CharacterPack.Open(byte[], PackOptions?)"/>)
/// and loads the variant through <see cref="PackScripts.LoadScript(CharacterPack, string, IReadOnlyList{string}?, CharacterRuntime.Script.Syntax.ScriptLimits?)"/>;
/// the instance is created with <see cref="PackScriptLoadResult.CreateInstance"/> (the SDK checks the manifest's host requirements and
/// resolves <c>LoadCharacter</c>, <c>LoadResource</c> and <c>LoadResString</c> from the snapshot). Editing the package afterwards never
/// changes the snapshot; Restart runs the same snapshot again. <see cref="Close"/> (at the end of each run) closes the opened pack.
/// </summary>
public sealed class ScriptPackageRun(string scriptText, string description, Func<(CharacterPack Pack, PackScriptLoadResult Script)?> open, Func<string?> openProblem) : IDisposable
{
    /// <summary>The script text of the snapshot (the analyzed text the debugger maps).</summary>
    public string ScriptText { get; } = scriptText;
    /// <summary>"org.example.pack 1.0.0 · script intro (en) · languages cs, en".</summary>
    public string Description { get; } = description;
    public CharacterPack? Pack { get; private set; }
    public PackScriptLoadResult? Script { get; private set; }

    /// <summary>Opens the snapshot for a run (closing a previous opening). False with the reason when the SDK refuses it.</summary>
    public bool Open(out string? problem)
    {
        Close();
        var opened = open();
        if (opened is not { } o) { problem = openProblem() ?? "The package snapshot cannot be opened."; return false; }
        if (!o.Script.Succeeded) { o.Pack.Dispose(); problem = "The package script cannot be loaded: " + o.Script.Error; return false; }
        (Pack, Script) = (o.Pack, o.Script);
        problem = null;
        return true;
    }

    /// <summary>Closes the opened pack (resources a running script has not read yet are no longer available; CP §12).</summary>
    public void Close() { Pack?.Dispose(); Pack = null; Script = null; }
    public void Dispose() => Close();
}

/// <summary>
/// The link of a Script workspace document to a script entry of the package open in the Package workspace. The document's Save applies
/// its text to the package authoring state (the package itself is saved in the Package workspace); the document never writes a file.
/// </summary>
public interface IScriptPackageLink
{
    /// <summary>The script's package id and language, for titles ("intro (en)").</summary>
    string ItemTitle { get; }
    /// <summary>The package's display title.</summary>
    string PackageTitle { get; }
    /// <summary>False once the script entry was removed from the package or the package was closed.</summary>
    bool IsAlive { get; }
    /// <summary>The validation and completion context of the package (current authoring state).</summary>
    ScriptPackageContext Context();
    /// <summary>Applies the edited text to the package's script entry. False with the reason when the package cannot take it.</summary>
    bool Apply(string text, out string? problem);
    /// <summary>A run snapshot of the package with <paramref name="text"/> as this script's text. Null with the reason when the package
    /// cannot be opened or the script cannot be loaded.</summary>
    ScriptPackageRun? CreateRun(string text, out string? problem);
    /// <summary>The package's characters or resources changed (validation and completion context).</summary>
    event EventHandler? ContextChanged;
}
