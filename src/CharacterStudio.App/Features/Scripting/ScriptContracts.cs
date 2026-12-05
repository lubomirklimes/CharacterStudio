using CharacterRuntime.Script;
using CharacterRuntime.Script.Syntax;

namespace CharacterStudio.App;

/// <summary>
/// One analysis of a script document: the exact text snapshot it was made from (its <see cref="Version"/>), the SDK parse tree (null when
/// the text could not be read as a script), the SDK diagnostics (parse, static and resolution against the workspace's environment), the
/// script facts, whether the snapshot can run, and the SDK semantic model of the tree (CharacterScript.md §16.7: symbols, scopes and
/// resolutions; incomplete when the text has parse errors). Offsets of every span are UTF-16 code units of <see cref="Text"/>.
/// </summary>
public sealed record ScriptAnalysisResult(ScriptDocument Document, int Version, string Text, ScriptSyntaxTree? Tree, IReadOnlyList<ScriptDiagnostic> Diagnostics,
    ScriptFacts? Facts, bool IsValid, TimeSpan Elapsed, ScriptSemanticModel? Semantic = null);

/// <summary>What the editor's breakpoint gutter shows on one line.</summary>
public readonly record struct ScriptBreakpointMarker(int Line, ScriptBreakpointGlyph Glyph, string ToolTip);

/// <summary>A breakpoint that suspends execution, one that is switched off, and one on a line without an executable statement.</summary>
public enum ScriptBreakpointGlyph { Bound, Disabled, Unbound }

/// <summary>What code completion may offer beyond the document itself: the characters the workspace can resolve (by script id, with
/// their animation and state names) and the host interfaces it describes; for a package script also the package's resources (with the
/// languages of their variants) and the package languages.</summary>
public sealed record ScriptCompletionContext(IReadOnlyList<ScriptCharacterDescription> Characters, IReadOnlyList<ScriptInterfaceDescription> Interfaces,
    IReadOnlyList<ScriptCompletionResource>? Resources = null, IReadOnlyList<string>? Languages = null, bool IsPackage = false);

/// <summary>A package resource id for completion: its media type and the languages of its variants ("neutral" for the language-neutral one).</summary>
public sealed record ScriptCompletionResource(string Id, string Type, IReadOnlyList<string> Languages);

/// <summary>Real-time frames for the script stage: the elapsed real milliseconds since the previous frame (WPF render frames in the
/// application, explicit calls in tests). Real time only extends the target; logical time moves only in <c>ScriptHost.Advance</c>.</summary>
public interface IScriptFrameSource
{
    event Action<double>? Frame;
}

/// <summary>The host side of a script run: the one <see cref="CharacterRuntime.Script.ScriptHost"/> of the workspace (it owns the logical
/// clock), the bindings a run gets, the matching validation environment, and every advance of the clock.</summary>
public interface IScriptRunHost
{
    ScriptHost ScriptHost { get; }
    /// <summary>Bindings for a run from the current binding rows; null with the reason when a required binding is missing or invalid.</summary>
    ScriptBindings? CreateBindings(ScriptFacts facts, out string? problem);
    /// <summary>The validation environment that matches <see cref="CreateBindings"/>.</summary>
    ScriptEnvironment Environment(ScriptFacts? facts);
    /// <summary>Raised on the UI thread after every <c>ScriptHost.Advance</c> (also an empty one).</summary>
    event EventHandler<ScriptAdvanceResult>? Advanced;
    /// <summary>The processed logical time T.</summary>
    double LogicalTimeMs { get; }
}
