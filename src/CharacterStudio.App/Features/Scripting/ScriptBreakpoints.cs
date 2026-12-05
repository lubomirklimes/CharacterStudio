using System.Collections.ObjectModel;
using System.Globalization;

namespace CharacterStudio.App;

/// <summary>
/// A source breakpoint anchored to a 1-based line of a document. It binds to a statement id only through a <see cref="ScriptSourceMap"/>
/// of one snapshot (<see cref="ScriptBreakpointSet.Rebind"/>); statement ids are never persisted or carried across snapshots.
/// </summary>
public sealed class ScriptBreakpoint : ScriptObservable
{
    readonly ScriptBreakpointSet owner;
    int line;
    bool isEnabled = true;
    int? statementId;
    string? procedure;

    internal ScriptBreakpoint(ScriptBreakpointSet owner, int line) { this.owner = owner; this.line = line; }

    /// <summary>The 1-based source line.</summary>
    public int Line
    {
        get => line;
        internal set { if (Set(ref line, value)) { Changed(nameof(Location)); } }
    }

    public bool IsEnabled
    {
        get => isEnabled;
        set { if (Set(ref isEnabled, value)) { Changed(nameof(Status)); Changed(nameof(Glyph)); owner.OnBreakpointChanged(); } }
    }

    /// <summary>The statement the breakpoint is bound to in the current map, or null (unbound or no map).</summary>
    public int? StatementId
    {
        get => statementId;
        internal set { if (Set(ref statementId, value)) { Changed(nameof(IsBound)); Changed(nameof(Status)); Changed(nameof(Glyph)); } }
    }

    public bool IsBound => statementId is not null;
    /// <summary>"Line 12" or "Line 12 (Main)".</summary>
    public string Location => "Line " + line.ToString(CultureInfo.InvariantCulture) + (procedure is null ? "" : " (" + procedure + ")");
    /// <summary>The procedure of the bound statement, or null.</summary>
    public string? Procedure
    {
        get => procedure;
        internal set { if (Set(ref procedure, value)) Changed(nameof(Location)); }
    }

    public ScriptBreakpointGlyph Glyph => !isEnabled ? ScriptBreakpointGlyph.Disabled : IsBound ? ScriptBreakpointGlyph.Bound : ScriptBreakpointGlyph.Unbound;

    public string Status => Glyph switch
    {
        ScriptBreakpointGlyph.Bound => "Bound",
        ScriptBreakpointGlyph.Disabled => "Disabled",
        _ => owner.Map is null ? "Not bound: the script has errors or has not been analyzed" : "Not bound: no executable statement on this line",
    };

    /// <summary>Sets the enabled state without notifying the owner (the owner raises one change for a batch).</summary>
    internal void SetEnabledSilently(bool enabled) { if (Set(ref isEnabled, enabled, nameof(IsEnabled))) { Changed(nameof(Status)); Changed(nameof(Glyph)); } }

    internal void RefreshStatus() { Changed(nameof(Status)); Changed(nameof(Glyph)); }
    public override string ToString() => Location + " — " + Status;
}

/// <summary>
/// The source breakpoints of one document, anchored to lines. <see cref="Rebind"/> after every analysis maps them to statement ids of that
/// snapshot (null map: all unbound); <see cref="ApplyTextChange"/> keeps lines stable across line inserts and deletes. During an active
/// debug session the set is bound to the session's snapshot map and the workspace keeps the editor read-only.
/// </summary>
public sealed class ScriptBreakpointSet
{
    public ScriptBreakpointSet(ScriptDocument? document = null) => Document = document;

    /// <summary>The document the breakpoints belong to (navigation compares it with the editor's document).</summary>
    public ScriptDocument? Document { get; }
    /// <summary>Breakpoints ordered by line.</summary>
    public ObservableCollection<ScriptBreakpoint> Items { get; } = [];
    /// <summary>The map of the last <see cref="Rebind"/>, or null.</summary>
    public ScriptSourceMap? Map { get; private set; }
    /// <summary>The text changed since the last <see cref="Rebind"/>: the statement ids belong to an older snapshot.</summary>
    public bool IsStale { get; private set; }
    /// <summary>Raised after any change of the breakpoints, their enabled state or their binding.</summary>
    public event EventHandler? Changed;

    public ScriptBreakpoint? Find(int line) => Items.FirstOrDefault(b => b.Line == line);

    /// <summary>Adds a breakpoint on the line, or removes the one there. Returns the added breakpoint, or null when one was removed.</summary>
    public ScriptBreakpoint? Toggle(int line)
    {
        if (Find(line) is { } existing) { Remove(existing); return null; }
        return Add(line);
    }

    /// <summary>Adds an enabled breakpoint on the line (or returns the one already there).</summary>
    public ScriptBreakpoint Add(int line, bool enabled = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(line, 1);
        if (Find(line) is { } existing) return existing;
        var b = new ScriptBreakpoint(this, line);
        if (!enabled) b.SetEnabledSilently(false);
        Bind(b);
        int index = 0;
        while (index < Items.Count && Items[index].Line < line) index++;
        Items.Insert(index, b);
        Raise();
        return b;
    }

    public void Remove(ScriptBreakpoint breakpoint)
    {
        if (Items.Remove(breakpoint)) Raise();
    }

    public void Clear()
    {
        if (Items.Count == 0) return;
        Items.Clear();
        Raise();
    }

    /// <summary>Enables or disables every breakpoint.</summary>
    public void SetAllEnabled(bool enabled)
    {
        bool any = false;
        foreach (var b in Items) if (b.IsEnabled != enabled) { b.SetEnabledSilently(enabled); any = true; }
        if (any) Raise();
    }

    /// <summary>Binds every breakpoint to the first executable statement starting on its line in <paramref name="map"/>
    /// (null = the source has no valid tree: every breakpoint is unbound).</summary>
    public void Rebind(ScriptSourceMap? map)
    {
        Map = map;
        IsStale = false;
        foreach (var b in Items) { Bind(b); b.RefreshStatus(); }
        Raise();
    }

    /// <summary>Lines changed in the editor: <paramref name="lineDelta"/> lines were inserted (positive) or removed (negative) after the
    /// 1-based <paramref name="line"/> (the line where the change starts). Breakpoints below it move with the text; breakpoints on removed
    /// lines (<paramref name="line"/>+1 … <paramref name="line"/>+|delta|) are removed. The glyphs keep the last binding until the next
    /// <see cref="Rebind"/> (<see cref="IsStale"/>); a session always rebinds to its own snapshot before using statement ids.</summary>
    public void ApplyTextChange(int line, int lineDelta)
    {
        if (lineDelta == 0 || Items.Count == 0) return;
        bool any = false;
        if (lineDelta < 0)
        {
            int lastRemoved = line - lineDelta;
            foreach (var b in Items.Where(b => b.Line > line && b.Line <= lastRemoved).ToList()) { Items.Remove(b); any = true; }
        }
        foreach (var b in Items) if (b.Line > line) { b.Line += lineDelta; any = true; }
        if (!any) return;
        IsStale = true;
        Raise();
    }

    /// <summary>The gutter markers of every breakpoint.</summary>
    public IReadOnlyList<ScriptBreakpointMarker> Markers() =>
        [.. Items.Select(b => new ScriptBreakpointMarker(b.Line, b.Glyph, b.Location + ": " + b.Status))];

    /// <summary>The statement ids of the enabled, bound breakpoints (for <c>SetBreakpoints</c> of an instance running the map's tree).</summary>
    public IEnumerable<int> BoundEnabledStatements() => IsStale ? [] : Items.Where(b => b.IsEnabled && b.StatementId is not null).Select(b => b.StatementId!.Value).Distinct();

    internal void OnBreakpointChanged() => Raise();

    void Bind(ScriptBreakpoint b)
    {
        b.StatementId = Map?.BindLine(b.Line);
        b.Procedure = b.StatementId is { } id ? Map!.ProcedureOf(id) : null;
    }

    void Raise() => Changed?.Invoke(this, EventArgs.Empty);
}
