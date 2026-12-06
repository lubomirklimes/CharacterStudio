using System.Collections.ObjectModel;
using System.Globalization;
using CharacterRuntime.Core;
using CharacterRuntime.Script;
using CharacterRuntime.Script.Syntax;

namespace CharacterStudio.App;

/// <summary>What an event-log row is about (the Events panel filters by it).</summary>
public enum ScriptEventCategory
{
    /// <summary>Session and execution lifecycle: started, ended, session notes.</summary>
    Lifecycle,
    /// <summary>Character requests the script submitted and their ends.</summary>
    Request,
    /// <summary><c>RaiseEvent</c> and object events (queued, taken, dropped, removed).</summary>
    Raised,
    /// <summary>Handled and unhandled run-time errors.</summary>
    Error,
    /// <summary>Debugger suspensions and continuations.</summary>
    Debugger,
    /// <summary>Host calls of host objects.</summary>
    HostCall,
    /// <summary>Runtime (agent) events and presentation/audio problems reported by the stage.</summary>
    Runtime,
}

/// <summary>One row of the Events panel: plain data (no SDK object is kept). <see cref="Run"/> is the number of the run the row belongs
/// to (0 before the first run); <see cref="IsRunStart"/> marks the row that starts a run (the panel shows it as a separator).</summary>
public sealed record ScriptEventItem(long Sequence, double TimeMs, ScriptEventCategory Category, string Kind, string Text, bool IsError,
    bool IsRuntime, int? ExecutionId = null, int? Line = null, SourceSpan? Span = null, int? SnapshotVersion = null, ScriptDocument? Document = null)
{
    public int Run { get; init; }
    public bool IsRunStart { get; init; }
    public string Time => TimeMs.ToString("0.###", CultureInfo.InvariantCulture) + " ms";
    public string Origin => IsRunStart ? Invariant($"Run {Run}") : IsRuntime ? "Runtime" : "Script";
    static string Invariant(FormattableString text) => FormattableString.Invariant(text);
    public string LineText => Line is { } l ? l.ToString(CultureInfo.InvariantCulture) : "";
    public override string ToString() => $"{Time} [{Category}] {Kind}: {Text}";
}

/// <summary>
/// The bounded, filterable list of script and runtime events of the Script editor (CharacterScript.md §16.4 script events and the
/// runtime's agent events): lifecycle, requests, raised events, handled and unhandled errors, debugger suspension and continuation, and
/// runtime events (high-rate frame, mouth, word, position and balloon events are not listed). At most <see cref="Capacity"/> rows are
/// kept; the oldest are dropped first. The rows of several runs are kept: each run is numbered (<see cref="BeginRun"/>) and its first row
/// is a run-start row that every filter shows, so the runs stay distinguishable; <see cref="ShowLatestRunOnly"/> narrows the list to the
/// latest run.
/// </summary>
public sealed class ScriptEventLog : ScriptObservable
{
    public const int DefaultCapacity = 1000;
    readonly LinkedList<ScriptEventItem> all = new();
    long sequence;
    int dropped, run;
    bool showLifecycle = true, showRequests = true, showRaised = true, showErrors = true, showDebugger = true, showHostCalls = true, showRuntime = true;
    bool latestRunOnly;

    public ScriptEventLog(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        Capacity = capacity;
        ClearCommand = new RelayCommand(Clear, () => all.Count > 0 || dropped > 0);
    }

    public int Capacity { get; }
    /// <summary>The rows that pass the filters, oldest first.</summary>
    public ObservableCollection<ScriptEventItem> Items { get; } = [];
    /// <summary>All kept rows (unfiltered), oldest first.</summary>
    public IReadOnlyCollection<ScriptEventItem> All => all;
    public int Count => all.Count;
    /// <summary>Rows dropped because the log was full.</summary>
    public int DroppedCount { get => dropped; private set { if (Set(ref dropped, value)) Changed(nameof(Summary)); } }
    /// <summary>"96 events", or "34 of 96 events shown" while filters hide some.</summary>
    public string Summary => (Items.Count == all.Count ? Invariant($"{all.Count} event{(all.Count == 1 ? "" : "s")}") : Invariant($"{Items.Count} of {all.Count} events shown"))
        + (dropped > 0 ? Invariant($" ({dropped} older dropped)") : "");
    public RelayCommand ClearCommand { get; }

    public bool ShowLifecycle { get => showLifecycle; set { if (Set(ref showLifecycle, value)) Refilter(); } }
    public bool ShowRequests { get => showRequests; set { if (Set(ref showRequests, value)) Refilter(); } }
    public bool ShowRaised { get => showRaised; set { if (Set(ref showRaised, value)) Refilter(); } }
    public bool ShowErrors { get => showErrors; set { if (Set(ref showErrors, value)) Refilter(); } }
    public bool ShowDebugger { get => showDebugger; set { if (Set(ref showDebugger, value)) Refilter(); } }
    public bool ShowHostCalls { get => showHostCalls; set { if (Set(ref showHostCalls, value)) Refilter(); } }
    public bool ShowRuntime { get => showRuntime; set { if (Set(ref showRuntime, value)) Refilter(); } }
    /// <summary>Only the rows of the latest run (<see cref="CurrentRun"/>) are listed.</summary>
    public bool ShowLatestRunOnly { get => latestRunOnly; set { if (Set(ref latestRunOnly, value)) Refilter(); } }

    /// <summary>The number of the latest run (0 before the first one); new rows belong to it.</summary>
    public int CurrentRun => run;

    /// <summary>Starts the next run: rows added from now on carry its number. Returns the number.</summary>
    public int BeginRun()
    {
        run++;
        Changed(nameof(CurrentRun));
        if (latestRunOnly) Refilter();
        return run;
    }

    /// <summary>Adds the row that starts the current run (shown as a separator, whatever the category filters).</summary>
    public ScriptEventItem AddRunStart(double timeMs, string kind, string text, int? executionId = null) =>
        Add(new ScriptEventItem(0, timeMs, ScriptEventCategory.Lifecycle, kind, text, false, false, executionId) { IsRunStart = true });

    public bool Passes(ScriptEventItem item) => (!latestRunOnly || item.Run == run) && (item.IsRunStart || PassesCategory(item));

    bool PassesCategory(ScriptEventItem item) => item.Category switch
    {
        ScriptEventCategory.Lifecycle => showLifecycle,
        ScriptEventCategory.Request => showRequests,
        ScriptEventCategory.Raised => showRaised,
        ScriptEventCategory.Error => showErrors,
        ScriptEventCategory.Debugger => showDebugger,
        ScriptEventCategory.HostCall => showHostCalls,
        _ => showRuntime,
    };

    public void Clear()
    {
        all.Clear();
        Items.Clear();
        DroppedCount = 0;
        Changed(nameof(Count)); Changed(nameof(Summary));
        ClearCommand.Refresh();
    }

    /// <summary>Adds a session note (a refusal, a stop by the user, a continuation).</summary>
    public ScriptEventItem AddNote(double timeMs, ScriptEventCategory category, string kind, string text, bool isError = false, int? executionId = null) =>
        Add(new ScriptEventItem(0, timeMs, category, kind, text, isError, false, executionId));

    /// <summary>Adds a problem the stage reported (audio output, presentation), shown as a runtime error.</summary>
    public ScriptEventItem AddRuntimeProblem(double timeMs, string source, string message) =>
        Add(new ScriptEventItem(0, timeMs, ScriptEventCategory.Runtime, source, message, true, true));

    /// <summary>Adds a script event of §16.4; <paramref name="map"/> (the run's snapshot) gives statement lines (from the event, its
    /// error, or <paramref name="statement"/> for events without one). Returns null for event types the log does not list
    /// (<c>script-statement</c>).</summary>
    public ScriptEventItem? AddScript(ScriptEvent e, ScriptSourceMap? map, int? snapshotVersion = null, ScriptDocument? document = null, int? statement = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.Type == "script-statement") return null;
        statement = e.Statement ?? e.Error?.Statement ?? statement;
        int? line = null; SourceSpan? span = null;
        if (statement is { } id && map is not null && map.Contains(id)) { line = map.LineOf(id); span = map.HeaderSpanOf(id); }
        string exec = e.Execution is { } x ? Invariant($"#{x.Id} {x.Entry}") : "";
        var (category, text, isError) = e.Type switch
        {
            "script-started" => (ScriptEventCategory.Lifecycle, $"{exec} started{Args(e.Arguments)}", false),
            "script-ended" => (ScriptEventCategory.Lifecycle, $"{exec} ended: {e.Status}{(e.Error is { } err ? " — " + ErrorText(err, map) : "")}", e.Status == "failed"),
            "script-submitted" => (ScriptEventCategory.Request, $"{exec} submitted {RequestText(e.Request)} to {e.Agent?.Name}", false),
            "script-request-ended" => (ScriptEventCategory.Request, $"{exec} {RequestText(e.Request)} of {e.Agent?.Name} {e.Status}{(e.Code is { } c ? " (" + c + ")" : "")}", e.Status == "failed"),
            "script-raised" => (ScriptEventCategory.Raised, $"{exec} RaiseEvent {e.Event}{Args(e.Arguments)}", false),
            "script-event-queued" => (ScriptEventCategory.Raised, $"{SourceText(e.Source)}.{e.Event} queued{Args(e.Arguments)}", false),
            "script-event-dropped" => (ScriptEventCategory.Raised, $"{SourceText(e.Source)}.{e.Event} dropped (queue full){Args(e.Arguments)}", true),
            "script-event-taken" => (ScriptEventCategory.Raised, $"{SourceText(e.Source)}.{e.Event} taken by {e.By} ({exec})", false),
            "script-event-removed" => (ScriptEventCategory.Raised, $"{SourceText(e.Source)}.{e.Event} removed ({e.By})", false),
            "script-host-call" => (ScriptEventCategory.HostCall, Invariant($"{exec} call {e.Call} {e.Object}.{e.Member}{Args(e.Arguments)}"), false),
            "script-host-result" => (ScriptEventCategory.HostCall, Invariant($"call {e.Call} ") + (e.ErrorNumber is { } n ? Invariant($"failed with error {n}") : e.Result is { } r ? "returned " + ScriptVariableNode.Format(r) : "returned"), e.ErrorNumber is not null),
            "script-error" => (ScriptEventCategory.Error, $"{exec} {(e.Handled == true ? "handled" : "unhandled")} {(e.Error is { } err2 ? ErrorText(err2, map) : "error")}", e.Handled != true),
            "script-paused" => (ScriptEventCategory.Debugger, $"{exec} paused ({e.Reason}){(line is { } l ? Invariant($" before line {l}") : "")}", false),
            _ => (ScriptEventCategory.Lifecycle, exec, false),
        };
        return Add(new ScriptEventItem(0, e.TimeMs, category, e.Type, text, isError, false, e.Execution?.Id, line, span, snapshotVersion, document));
    }

    /// <summary>Adds a runtime event; high-rate presentation events (frames, mouth shapes, words, positions, balloon reveal) are not
    /// listed and return null.</summary>
    public ScriptEventItem? AddRuntime(AgentEvent e, string? agentName)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e is FrameChangedEvent or MouthChangedEvent or SpeechWordEvent or PositionChangedEvent or BalloonChangedEvent) return null;
        string kind = e.GetType().Name.Replace("Event", "", StringComparison.Ordinal);
        bool isError = e is RequestFailedEvent or RuntimeErrorEvent;
        string description = e.Describe();
        // Describe starts with the time; the Time column shows it
        int space = description.IndexOf(' ');
        if (space > 0 && double.TryParse(description[..space], NumberStyles.Float, CultureInfo.InvariantCulture, out _)) description = description[(space + 1)..];
        string text = (agentName is { Length: > 0 } ? agentName + ": " : "") + description;
        return Add(new ScriptEventItem(0, e.TimeMs, ScriptEventCategory.Runtime, kind, text, isError, true));
    }

    ScriptEventItem Add(ScriptEventItem item)
    {
        item = item with { Sequence = ++sequence, Run = run };
        all.AddLast(item);
        if (Passes(item)) Items.Add(item);
        while (all.Count > Capacity)
        {
            var oldest = all.First!.Value;
            all.RemoveFirst();
            if (Items.Count > 0 && ReferenceEquals(Items[0], oldest)) Items.RemoveAt(0);
            DroppedCount++;
        }
        Changed(nameof(Count)); Changed(nameof(Summary));
        if (all.Count == 1) ClearCommand.Refresh();
        return item;
    }

    void Refilter()
    {
        Items.Clear();
        foreach (var item in all) if (Passes(item)) Items.Add(item);
        Changed(nameof(Summary));
    }

    /// <summary>"error 11: Division by zero (line 7)".</summary>
    public static string ErrorText(ScriptExecutionError error, ScriptSourceMap? map) =>
        Invariant($"error {error.Number}: {error.Description}") +
        (error.Statement is { } s && map is not null && map.Contains(s) ? Invariant($" (line {map.LineOf(s)})") : "");

    static string RequestText(AgentRequest? request) => request is null ? "request" : Invariant($"#{request.Id} {request.Kind} {request.Name}").TrimEnd();

    static string SourceText(ScriptEventSource? source) => source?.Agent?.Name ?? source?.Binding ?? "?";

    static string Args(IReadOnlyList<ScriptValue>? args) => args is { Count: > 0 } ? "(" + string.Join(", ", args.Select(ScriptVariableNode.Format)) + ")" : "";

    static string Invariant(FormattableString text) => FormattableString.Invariant(text);
}
