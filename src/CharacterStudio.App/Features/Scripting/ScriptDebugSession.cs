using System.Collections.ObjectModel;
using System.Globalization;
using CharacterRuntime.Script;
using CharacterRuntime.Script.Syntax;

namespace CharacterStudio.App;

/// <summary>The state of a script session, derived from the SDK's instance and execution state (never tracked separately).</summary>
public enum ScriptSessionState
{
    /// <summary>No run yet.</summary>
    Idle,
    /// <summary>The entry execution was created; its first statement runs in the next advance.</summary>
    Starting,
    /// <summary>An execution of the instance is active (running or waiting at a blocking point).</summary>
    Running,
    /// <summary>The debugger suspended the instance (breakpoint, step or pause): logical time is frozen.</summary>
    Suspended,
    Completed,
    /// <summary>The entry ended with an unhandled run-time error.</summary>
    Failed,
    /// <summary>Stopped by the user (executions cancelled, instance disposed).</summary>
    Cancelled,
    /// <summary>The script ran <c>End</c>.</summary>
    Ended,
}

/// <summary>Why the session asks the workspace to show a location.</summary>
public enum ScriptNavigationKind { ExecutionPoint, CallerFrame, Breakpoint, Event }

/// <summary>A location the workspace should reveal in the editor: the document, the 1-based line and (when known) the span in the
/// snapshot text of <see cref="SnapshotVersion"/>. Use the span only when the editor shows that document at that version; otherwise the
/// line.</summary>
public sealed record ScriptNavigationRequest(ScriptDocument? Document, int Line, SourceSpan? Span, int? SnapshotVersion, ScriptNavigationKind Kind);

/// <summary>
/// One script run (CharacterScript.md §10.1, §16.2) on the workspace's <see cref="IScriptRunHost.ScriptHost"/>: creates the instance
/// for an immutable analysis snapshot, sets breakpoints, runs the entry, consumes the instance's script events from
/// <see cref="IScriptRunHost.Advanced"/>, and offers Pause/Continue/Step Into/Over/Out/Stop/Restart with the call stack, locals,
/// globals and watches while suspended. Everything shown is derived from the SDK's state; nothing evaluates script expressions.
/// The object can run several sessions in a row (Restart, Run again); callbacks of a previous run are ignored.
/// </summary>
public sealed class ScriptDebugSession : ScriptObservable, IDisposable
{
    readonly IScriptRunHost host;
    int generation;
    EventHandler<ScriptAdvanceResult>? advanced;
    ScriptHostInstance? instance;
    ScriptHostExecution? entryExecution, pausedExecution;
    ScriptAnalysisResult? snapshot;
    ScriptSourceMap? map;
    ScriptBreakpointSet? sessionBreakpoints, breakpoints;
    string? entry, pauseReason, lastRefusal, failureText;
    bool debug, entryStarted, suspensionShown, stoppedByUser, keepsListening, disposed, finishing, restarting;
    ScriptSessionState? finalState;
    ScriptExecutionError? finalError;
    IReadOnlyList<ScriptDebugVariable>? moduleData;
    ScriptStackFrameItem? selectedFrame;
    ScriptContextItem? selectedContext;
    /// <summary>The innermost frame of the context the instance is suspended in (whatever context is inspected).</summary>
    ScriptStackFrameItem? suspensionFrame;
    ScriptElementPager? pager;
    string? lastTracedBranch;
    string newWatchText = "";
    /// <summary>The package snapshot of a package script's runs (null for a standalone script); opened for each run, closed when it ends.</summary>
    ScriptPackageRun? packageRun;
    /// <summary>The latest traced statement of each running execution (lines of events without a statement of their own).</summary>
    readonly Dictionary<int, int> tracedStatements = [];

    public ScriptDebugSession(IScriptRunHost host, ScriptEventLog? events = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        this.host = host;
        Events = events ?? new ScriptEventLog();
        PauseCommand = new RelayCommand(() => { if (IsPauseRequested) CancelPause(); else Pause(); }, () => CanPause || IsPauseRequested);
        CancelPauseCommand = new RelayCommand(CancelPause, () => IsPauseRequested);
        ContinueCommand = new RelayCommand(Continue, () => IsSuspended);
        StepIntoCommand = new RelayCommand(StepInto, () => IsSuspended);
        StepOverCommand = new RelayCommand(StepOver, () => IsSuspended);
        StepOutCommand = new RelayCommand(StepOut, () => IsSuspended);
        StopCommand = new RelayCommand(Stop, () => IsActive);
        RestartCommand = new RelayCommand(() => Restart(), () => snapshot is not null && !disposed);
        AddWatchCommand = new RelayCommand<string>(text => AddWatch(text), text => !string.IsNullOrWhiteSpace(text));
        AddNewWatchCommand = new RelayCommand(() => { if (AddWatch(newWatchText) is not null) NewWatchText = ""; }, () => !string.IsNullOrWhiteSpace(newWatchText));
        RemoveWatchCommand = new RelayCommand<ScriptWatchItem>(w => RemoveWatch(w));
        RemoveBreakpointCommand = new RelayCommand<ScriptBreakpoint>(b => breakpoints?.Remove(b), _ => breakpoints is not null);
        RemoveAllBreakpointsCommand = new RelayCommand(() => breakpoints?.Clear(), () => breakpoints is { Items.Count: > 0 });
    }

    public IScriptRunHost Host => host;
    /// <summary>Script and runtime events of the runs (kept across runs until cleared).</summary>
    public ScriptEventLog Events { get; }

    // ─────────────────────────────── state ───────────────────────────────

    /// <summary>The state derived from the SDK: the live instance and entry execution, or the outcome of the last run.</summary>
    public ScriptSessionState State
    {
        get
        {
            if (instance is { IsDisposed: false } i)
            {
                if (i.IsSuspended) return ScriptSessionState.Suspended;
                if (!i.IsIdle) return entryStarted || entryExecution is not { State: ScriptExecutionState.Running } ? ScriptSessionState.Running : ScriptSessionState.Starting;
                return Outcome(i, entryExecution);
            }
            return finalState ?? ScriptSessionState.Idle;
        }
    }

    /// <summary>A run's instance exists (the workspace keeps the editor read-only while this is true).</summary>
    public bool IsActive => instance is { IsDisposed: false };
    public bool IsSuspended => instance is { IsDisposed: false, IsSuspended: true };
    /// <summary>The live instance of the run (host input such as clicks on its characters), or null.</summary>
    public ScriptHostInstance? Instance => instance is { IsDisposed: false } ? instance : null;
    /// <summary>The instance finished its entry but stays alive for its event handlers (until Stop).</summary>
    public bool IsListening => IsActive && instance!.IsIdle && entryExecution is { State: not ScriptExecutionState.Running };
    public bool IsDebugging => IsActive && debug;
    public bool CanPause => IsActive && !instance!.IsSuspended && !instance.IsIdle && !instance.IsSuspendPending;
    /// <summary>A pause was requested and takes effect before the next statement any execution runs (the SDK's pending pause, CharacterScript.md
    /// §16.6: it also outlives an execution that ends first). Withdraw it with <see cref="CancelPauseCommand"/>.</summary>
    public bool IsPauseRequested => instance is { IsDisposed: false } i && !i.IsSuspended && i.IsSuspendPending;

    public string StateText => State switch
    {
        ScriptSessionState.Idle => "Ready",
        ScriptSessionState.Starting => "Starting " + entry + "…",
        ScriptSessionState.Running => "Running " + (instance?.Executions.LastOrDefault()?.Entry ?? entry)
            + (IsPauseRequested ? " — pause requested (takes effect before the next statement)" : "")
            + (lastTracedBranch is { } b ? " [" + b + "]" : ""),
        ScriptSessionState.Suspended => SuspendedText(),
        ScriptSessionState.Completed => IsListening ? "Completed — handling events (Stop to end)" : "Completed",
        ScriptSessionState.Failed => (failureText ?? "Failed") + (IsListening ? " — handling events (Stop to end)" : ""),
        ScriptSessionState.Cancelled => "Stopped",
        ScriptSessionState.Ended => "Ended (End statement)",
        _ => "",
    };

    string SuspendedText()
    {
        string where = suspensionFrame is { } top ? (top.Line > 0 ? Invariant($" at line {top.Line}") : "") + " in " + top.Procedure : "";
        string reason = pauseReason switch { "breakpoint" => "breakpoint", "pause" => "paused by the user", "step" => "step", _ => "suspended" };
        string branch = Contexts.FirstOrDefault(c => c.IsSuspension) is { Branch: { } b } ? " [" + b + "]" : "";
        return "Paused" + where + " (" + reason + ")" + branch;
    }

    /// <summary>The refusal of the last <see cref="Start"/> or <see cref="Restart"/>, or null.</summary>
    public string? LastRefusal { get => lastRefusal; private set => Set(ref lastRefusal, value); }
    /// <summary>"Failed: error N: description (line L)" for an entry that failed, or null.</summary>
    public string? FailureText => failureText;
    /// <summary>The error of the failed entry (plain data), or null.</summary>
    public ScriptExecutionError? Error => entryExecution?.Error ?? finalError;

    public ScriptAnalysisResult? Snapshot => snapshot;
    public string? SnapshotText => snapshot?.Text;
    public ScriptSyntaxTree? SnapshotTree => snapshot?.Tree;
    public int? SnapshotVersion => snapshot?.Version;
    public ScriptSourceMap? Map => map;
    public ScriptDocument? Document => snapshot?.Document;
    public string? Entry => entry;
    /// <summary>The package snapshot of the current or last run, or null for a standalone script.</summary>
    public ScriptPackageRun? PackageRun => packageRun;

    /// <summary>The breakpoints the Breakpoints panel shows (the current document's set). During a debug session a change of the
    /// session's set is applied to the instance at once (<see cref="UpdateBreakpoints"/>).</summary>
    public ScriptBreakpointSet? Breakpoints
    {
        get => breakpoints;
        set
        {
            var old = breakpoints;
            if (!Set(ref breakpoints, value)) return;
            if (old is not null) old.Changed -= OnShownBreakpointsChanged;
            if (value is not null) value.Changed += OnShownBreakpointsChanged;
            RemoveBreakpointCommand.Refresh(); RemoveAllBreakpointsCommand.Refresh();
        }
    }

    void OnShownBreakpointsChanged(object? sender, EventArgs e) => RemoveAllBreakpointsCommand.Refresh();

    // ─────────────────────────────── inspection ───────────────────────────────

    /// <summary>The statement the instance is suspended before (header line of a block), or null.</summary>
    public SourceSpan? CurrentSpan => suspensionFrame?.Span;
    public int? CurrentLine => suspensionFrame is { Line: > 0 } f ? f.Line : null;
    /// <summary>The execution contexts of the suspended instance (CharacterScript.md §16.6): the executions and the branches of running
    /// <c>Parallel</c> blocks, with their states. Empty when not suspended.</summary>
    public ObservableCollection<ScriptContextItem> Contexts { get; } = [];
    /// <summary>More than one context exists (a <c>Parallel</c> or a handler run by <c>DoEvents</c>): the context selector is shown.</summary>
    public bool ShowsContexts => Contexts.Count > 1;
    /// <summary>The context whose call stack and variables are shown. Selecting another context only changes what is inspected: the
    /// instance stays suspended in <see cref="ScriptContextItem.IsSuspension"/>'s context and stepping continues there.</summary>
    public ScriptContextItem? SelectedContext
    {
        get => selectedContext;
        set
        {
            if (value is not null && !Contexts.Contains(value)) return;
            if (!Set(ref selectedContext, value) || value is null || instance is not { IsDisposed: false, IsSuspended: true } i) return;
            ShowContext(i, value);
            if (selectedFrame is { Line: > 0 } f) Navigate(new ScriptNavigationRequest(Document, f.Line, f.Span, SnapshotVersion, value.IsSuspension ? ScriptNavigationKind.ExecutionPoint : ScriptNavigationKind.CallerFrame));
            Changed(nameof(StateText));
        }
    }
    public ObservableCollection<ScriptStackFrameItem> CallStack { get; } = [];
    /// <summary>The frame whose variables Locals shows; selecting another frame requests navigation to it.</summary>
    public ScriptStackFrameItem? SelectedFrame
    {
        get => selectedFrame;
        set
        {
            if (value is not null && !CallStack.Contains(value)) return;
            if (!Set(ref selectedFrame, value)) return;
            ShowFrame();
            Changed(nameof(SelectedSpan));
            if (value is { Line: > 0 }) Navigate(new ScriptNavigationRequest(Document, value.Line, value.Span, SnapshotVersion, value.IsTop ? ScriptNavigationKind.ExecutionPoint : ScriptNavigationKind.CallerFrame));
        }
    }
    public SourceSpan? SelectedSpan => selectedFrame?.Span;
    public ObservableCollection<ScriptVariableNode> Locals { get; } = [];
    public ObservableCollection<ScriptVariableNode> Globals { get; } = [];
    public ObservableCollection<ScriptWatchItem> Watches { get; } = [];
    /// <summary>The branch path of the latest <c>script-statement</c> event (for example "Branch 2"), or null.</summary>
    public string? LastTracedBranch => lastTracedBranch;
    public string NewWatchText { get => newWatchText; set { if (Set(ref newWatchText, value ?? "")) AddNewWatchCommand.Refresh(); } }

    // ─────────────────────────────── events and commands ───────────────────────────────

    /// <summary>The instance was suspended: the inspection views are filled; the workspace reveals <see cref="CurrentSpan"/>.</summary>
    public event EventHandler? Suspended;
    /// <summary>The instance continued (Continue or a step): the inspection views were cleared.</summary>
    public event EventHandler? Resumed;
    /// <summary>The run ended (completed, failed, stopped, End) and its instance was disposed.</summary>
    public event EventHandler? Ended;
    /// <summary>A location to reveal (stack frame selection, breakpoint or event activation).</summary>
    public event EventHandler<ScriptNavigationRequest>? NavigationRequested;

    /// <summary>Pause; while a pause is pending the same command withdraws it (the toolbar's Pause button toggles).</summary>
    public RelayCommand PauseCommand { get; }
    /// <summary>Withdraws a pause that has not taken effect yet (the SDK's <c>CancelSuspend</c>).</summary>
    public RelayCommand CancelPauseCommand { get; }
    public RelayCommand ContinueCommand { get; }
    public RelayCommand StepIntoCommand { get; }
    public RelayCommand StepOverCommand { get; }
    public RelayCommand StepOutCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand RestartCommand { get; }
    public RelayCommand<string> AddWatchCommand { get; }
    public RelayCommand AddNewWatchCommand { get; }
    public RelayCommand<ScriptWatchItem> RemoveWatchCommand { get; }
    public RelayCommand<ScriptBreakpoint> RemoveBreakpointCommand { get; }
    public RelayCommand RemoveAllBreakpointsCommand { get; }

    // ─────────────────────────────── session control ───────────────────────────────

    /// <summary>
    /// Starts a run of <paramref name="entry"/> on the snapshot of a valid analysis (its tree and text are the immutable execution
    /// snapshot): bindings from the run host, <c>CreateInstance</c>, breakpoints of <paramref name="breakpoints"/> bound to the snapshot
    /// (none unless <paramref name="debug"/>), tracing, <c>Run</c>. A previous run of this session is stopped first. False with the
    /// reason when the run cannot start.
    /// </summary>
    public bool Start(ScriptAnalysisResult snapshot, string entry, ScriptBreakpointSet? breakpoints, bool debug, out string? refusal, ScriptPackageRun? package = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot); ArgumentNullException.ThrowIfNull(entry);
        ObjectDisposedException.ThrowIf(disposed, this);
        if (IsActive) Stop();
        if (!ReferenceEquals(packageRun, package)) { packageRun?.Dispose(); packageRun = package; }
        refusal = Validate(snapshot);
        if (refusal is null && package is not null)
        {
            if (package.ScriptText != snapshot.Text) refusal = "The package snapshot does not contain the analyzed text: validate again before running.";
            else if (!package.Open(out var problem)) refusal = problem;
            else if (package.Script!.Tree!.Text != snapshot.Text) refusal = "The package snapshot does not contain the analyzed text.";
        }
        ScriptBindings? bindings = null;
        if (refusal is null)
        {
            bindings = host.CreateBindings(snapshot.Facts!, out var problem);
            if (bindings is null) refusal = problem is { Length: > 0 } ? problem : "A character or object the script needs is not bound.";
        }
        ScriptHostInstance? created = null;
        if (refusal is null)
        {
            try
            {
                // a package script: the SDK bridge checks the manifest's host requirements and resolves the package's characters and
                // resources; the snapshot text is the analyzed text, so statement ids, spans and breakpoints are the same
                var result = package is { Script: { } loaded }
                    ? loaded.CreateInstance(host.ScriptHost, bindings, new ScriptInstanceOptions())
                    : host.ScriptHost.CreateInstance(snapshot.Tree!, bindings, new ScriptInstanceOptions());
                if (result.Instance is null)
                    refusal = (result.Refusals.Contains(CharacterRuntime.Pack.PackCodes.ScriptRequirements)
                        ? "The package script declares host requirements that are not bound (" : "The script host refused the script (") + string.Join(", ", result.Refusals) + ")"
                        + (result.Diagnostics.FirstOrDefault(d => d.IsError) is { } d ? ": " + d.Message : ".");
                created = result.Instance;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { refusal = "The script host refused the bindings: " + ex.Message; }
        }
        if (refusal is not null) { package?.Close(); return Refuse(refusal); }

        // a new run: forget the previous one
        Reset();
        int run = ++generation;
        this.snapshot = snapshot; this.entry = entry; this.debug = debug;
        map = new ScriptSourceMap(snapshot.Tree!);
        keepsListening = snapshot.Facts!.ObservedEvents.Any(o => o.HasHandler);
        instance = created!;
        // script-statement events (the running branch, the line of a RaiseEvent) only while debugging: tracing every statement
        // roughly doubles the cost of a computing script
        instance.Tracing = debug;
        sessionBreakpoints = breakpoints;
        breakpoints?.Rebind(map);
        instance.SetBreakpoints(debug && breakpoints is not null ? [.. breakpoints.BoundEnabledStatements()] : []);
        if (breakpoints is not null) breakpoints.Changed += OnSessionBreakpointsChanged;
        advanced = (_, r) => OnAdvanced(run, r);
        host.Advanced += advanced;

        var started = instance.Run(entry);
        if (started.Execution is null)
        {
            string reason = "The run was refused (" + string.Join(", ", started.Refusals) + ").";
            Detach();
            instance.Dispose();
            instance = null;
            finalState = null;
            packageRun?.Close();
            refusal = reason;
            return Refuse(reason);
        }
        entryExecution = started.Execution;
        LastRefusal = null;
        int number = Events.BeginRun();
        Events.AddRunStart(host.LogicalTimeMs, "session-started",
            Invariant($"Run {number}: ") + (restarting ? "Restart (same snapshot) — " : "") + (debug ? "Debugging " : "Running ") + entry + " of " + (snapshot.Document.Title)
            + Invariant($" (execution #{entryExecution.Id})") + (package is not null ? " from the package snapshot " + package.Description : ""), executionId: entryExecution.Id);
        Refresh();
        return true;

        bool Refuse(string reason) { LastRefusal = reason; Events.AddNote(host.LogicalTimeMs, ScriptEventCategory.Lifecycle, "session-refused", reason, isError: true); Refresh(); return false; }
    }

    static string? Validate(ScriptAnalysisResult s)
    {
        if (!s.IsValid || s.Tree is null || s.Facts is null) return "The script has errors: fix them and validate before running.";
        if (s.Version != s.Document.Version) return "The script changed since it was validated: validate it again before running.";
        if (s.Tree.HasErrors) return "The script has syntax errors.";
        return null;
    }

    /// <summary>Requests a pause: the instance suspends before the next statement any of its executions runs (an execution waiting in
    /// <c>Sleep</c> or for a request pauses when it continues). The SDK reports this pause with reason <c>pause</c>.</summary>
    public void Pause()
    {
        if (!CanPause) return;
        instance!.Suspend();
        Events.AddNote(host.LogicalTimeMs, ScriptEventCategory.Debugger, "pause-requested", "Pause requested");
        Refresh();
    }

    /// <summary>Withdraws a pending pause. Nothing else changes; when the pause took effect meanwhile, the instance stays suspended and
    /// the suspension is shown as usual.</summary>
    public void CancelPause()
    {
        if (instance is not { IsDisposed: false } i) return;
        if (i.CancelSuspend()) Events.AddNote(host.LogicalTimeMs, ScriptEventCategory.Debugger, "pause-withdrawn", "Pause request withdrawn");
        Refresh();
    }

    public void Continue() => Release("continue", "Continued", i => i.Resume());
    public void StepInto() => Release("step-into", "Step Into", i => i.StepInto());
    public void StepOver() => Release("step-over", "Step Over", i => i.StepOver());
    public void StepOut() => Release("step-out", "Step Out", i => i.StepOut());

    void Release(string kind, string text, Action<ScriptHostInstance> action)
    {
        if (!IsSuspended) return;
        var i = instance!;
        ClearInspection();
        action(i);
        Events.AddNote(host.LogicalTimeMs, ScriptEventCategory.Debugger, kind, text);
        Refresh();
        Resumed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Stops the run: cancels every execution (their requests are cancelled through the runtime), then disposes the instance
    /// (which also unloads the characters the script loaded).</summary>
    public void Stop()
    {
        if (instance is null) return;
        stoppedByUser = true;
        if (!instance.IsDisposed)
        {
            var running = instance.Executions;
            foreach (var x in running) x.Cancel();
            if (running.Count > 0)
                Events.AddNote(host.LogicalTimeMs, ScriptEventCategory.Lifecycle, "stopped",
                    "Stopped by the user: " + string.Join(", ", running.Select(x => Invariant($"#{x.Id} {x.Entry}"))) + " cancelled");
        }
        Finish();
    }

    /// <summary>Stops the run and starts the same snapshot and entry again (with the current breakpoints).</summary>
    public bool Restart() => Restart(out _);

    /// <summary>
    /// Stops the run and starts the immutable snapshot of the last run again: the same analyzed text, entry and mode (Run or Debug, with the
    /// current breakpoints) and, for a package script, the same package snapshot (later package edits are not part of it). The restart is
    /// refused, with the reason, when the script text changed since that run (it would not be the text in the editor): a fresh Run or
    /// Debug runs the current text. <see cref="RestartAttempted"/> reports the outcome.
    /// </summary>
    public bool Restart(out string? refusal)
    {
        if (snapshot is not { } s || entry is not { } e) { refusal = "Nothing to restart: Run or Debug the script first."; RestartAttempted?.Invoke(this, refusal); return false; }
        if (s.Version != s.Document.Version)
        {
            refusal = "the script text changed since the last run, and Restart repeats that run's snapshot. Use Run (Ctrl+F5) or Debug (F5) to run the current text.";
            LastRefusal = "Restart refused: " + refusal;
            Events.AddNote(host.LogicalTimeMs, ScriptEventCategory.Lifecycle, "session-refused", LastRefusal, isError: true);
            RestartAttempted?.Invoke(this, refusal);
            return false;
        }
        var b = sessionBreakpoints; bool d = debug;
        Stop();
        restarting = true;
        bool started;
        try { started = Start(s, e, b, d, out refusal, packageRun); }
        finally { restarting = false; }
        RestartAttempted?.Invoke(this, started ? null : refusal);
        return started;
    }

    /// <summary>A Restart was attempted: null when the snapshot runs again, else the reason it was refused.</summary>
    public event EventHandler<string?>? RestartAttempted;

    /// <summary>Applies the breakpoints of <paramref name="set"/> (bound to the session's snapshot) to the running instance.</summary>
    public void UpdateBreakpoints(ScriptBreakpointSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        if (instance is not { IsDisposed: false } i || map is null) return;
        if (!ReferenceEquals(set.Map, map)) set.Rebind(map);   // raises Changed → back here with the map in place
        if (debug) i.SetBreakpoints([.. set.BoundEnabledStatements()]);
    }

    void OnSessionBreakpointsChanged(object? sender, EventArgs e) { if (sender is ScriptBreakpointSet set && ReferenceEquals(set, sessionBreakpoints)) UpdateBreakpoints(set); }

    // ─────────────────────────────── watches and navigation ───────────────────────────────

    public ScriptWatchItem? AddWatch(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression)) return null;
        var w = new ScriptWatchItem(expression, Resolve);
        Watches.Add(w);
        Resolve(w);
        return w;
    }

    public void RemoveWatch(ScriptWatchItem? watch) { if (watch is not null) Watches.Remove(watch); }

    void Resolve(ScriptWatchItem w) => w.Resolve(moduleData is null ? null : selectedFrame?.Variables ?? [], moduleData, pager);

    /// <summary>Requests navigation to a breakpoint's line.</summary>
    public void Navigate(ScriptBreakpoint breakpoint)
    {
        ArgumentNullException.ThrowIfNull(breakpoint);
        SourceSpan? span = breakpoint.StatementId is { } id && breakpoints?.Map is { } m && m.Contains(id) ? m.HeaderSpanOf(id) : null;
        Navigate(new ScriptNavigationRequest(breakpoints?.Document ?? Document, breakpoint.Line, span, null, ScriptNavigationKind.Breakpoint));
    }

    /// <summary>Requests navigation to the statement of an event row (rows without a statement are ignored).</summary>
    public void Navigate(ScriptEventItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Line is not { } line) return;
        Navigate(new ScriptNavigationRequest(item.Document, line, item.Span, item.SnapshotVersion, ScriptNavigationKind.Event));
    }

    void Navigate(ScriptNavigationRequest request) => NavigationRequested?.Invoke(this, request);

    // ─────────────────────────────── SDK events ───────────────────────────────

    void OnAdvanced(int run, ScriptAdvanceResult result)
    {
        if (run != generation || instance is not { } i || finishing) return;
        foreach (var item in result.Trace)
        {
            if (item.ScriptEvent is { } e)
            {
                if (!ReferenceEquals(e.Instance, i)) continue;   // other instances of the script host
                Handle(e);
            }
            else if (item.RuntimeEvent is { } r)
                Events.AddRuntime(r, host.ScriptHost.AgentHost.Agents.FirstOrDefault(a => a.Id == r.AgentId)?.Name);
            if (run != generation) return;
        }
        Update();
    }

    void Handle(ScriptEvent e)
    {
        switch (e.Type)
        {
            case "script-statement":
                if (e.Execution is { } x && e.Statement is { } traced) tracedStatements[x.Id] = traced;
                if (e.Execution is not null && e.Branch is { } path)
                {
                    string? label = path.Count == 0 ? null : BranchText(path);
                    if (label != lastTracedBranch) { lastTracedBranch = label; Changed(nameof(LastTracedBranch)); }
                }
                return;
            case "script-started":
                if (ReferenceEquals(e.Execution, entryExecution)) entryStarted = true;
                break;
            case "script-paused":
                pausedExecution = e.Execution;
                pauseReason = e.Reason;   // breakpoint, step or pause (CharacterScript.md §16.6)
                suspensionShown = false;
                break;
            case "script-ended":
                if (e.Execution is { } ended) tracedStatements.Remove(ended.Id);
                break;
        }
        // script-raised has no statement of its own: it is raised by the execution's current (latest traced) statement
        int? statement = e.Type == "script-raised" && e.Execution is { } r && tracedStatements.TryGetValue(r.Id, out int s) ? s : null;
        Events.AddScript(e, map, snapshot?.Version, snapshot?.Document, statement);
    }

    /// <summary>After the events of an advance: show a suspension, or finish a run whose entry is over (unless its handlers keep it
    /// alive).</summary>
    void Update()
    {
        if (instance is not { } i) return;
        if (i.IsDisposed) { Finish(); return; }
        if (i.IsSuspended && !suspensionShown) ShowSuspension(i);
        else if (i.IsIdle && entryExecution is { State: not ScriptExecutionState.Running } && (i.IsEnded || !keepsListening || entryExecution.State == ScriptExecutionState.Ended))
        {
            Finish();
            return;
        }
        Refresh();
    }

    void ShowSuspension(ScriptHostInstance i)
    {
        suspensionShown = true;
        // array elements are read on demand from the SDK while this suspension lasts (CharacterScript.md §16.6 elements)
        pager = (array, start, count) => i.GetArrayElements(array, start, count);
        Contexts.Clear();
        foreach (var c in i.GetExecutionContexts()) Contexts.Add(new ScriptContextItem(c, map));
        var suspended = Contexts.FirstOrDefault(c => c.IsSuspension)
            ?? Contexts.FirstOrDefault(c => pausedExecution is { } p && ReferenceEquals(c.Context.Execution, p)) ?? Contexts.FirstOrDefault();
        selectedContext = suspended;
        moduleData = i.ModuleVariables(includeElements: false);
        Globals.Clear();
        foreach (var v in moduleData) Globals.Add(ScriptVariableNode.From(v, "Module", pager: pager));
        if (suspended is not null) ShowContext(i, suspended);
        else { CallStack.Clear(); Locals.Clear(); selectedFrame = null; }
        suspensionFrame = CallStack.FirstOrDefault(f => f.IsTop);
        Changed(nameof(SelectedContext)); Changed(nameof(ShowsContexts));
        Changed(nameof(SelectedFrame)); Changed(nameof(SelectedSpan)); Changed(nameof(CurrentSpan)); Changed(nameof(CurrentLine));
        Refresh();
        Suspended?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Shows the call stack and the variables of one execution context (read-only: the suspension does not change).</summary>
    void ShowContext(ScriptHostInstance i, ScriptContextItem context)
    {
        CallStack.Clear();
        if (map is not null)
        {
            var frames = i.Frames(context.Context);
            // the branch path of a frame: the Branch clauses around its statement and around the call sites of the frames outside it
            var paths = new List<int>[frames.Count];
            var outer = new List<int>();
            for (int k = frames.Count - 1; k >= 0; k--)
            {
                outer.AddRange(BranchIds(frames[k].Statement));
                paths[k] = [.. outer];
            }
            for (int k = 0; k < frames.Count; k++)
                CallStack.Add(new ScriptStackFrameItem(k, frames[k], map, paths[k].Count == 0 ? null : BranchText(paths[k]), context.IsSuspension));
        }
        selectedFrame = CallStack.FirstOrDefault();
        Changed(nameof(SelectedFrame)); Changed(nameof(SelectedSpan));
        ShowFrame();
    }

    void ShowFrame()
    {
        Locals.Clear();
        if (selectedFrame is { } f) foreach (var v in f.Variables) Locals.Add(ScriptVariableNode.From(v, "Local", pager: pager));
        foreach (var w in Watches) Resolve(w);
    }

    void ClearInspection()
    {
        suspensionShown = false;
        CallStack.Clear(); Locals.Clear(); Globals.Clear(); Contexts.Clear();
        moduleData = null;
        selectedFrame = null;
        selectedContext = null;
        suspensionFrame = null;
        pager = null;
        Changed(nameof(SelectedFrame)); Changed(nameof(SelectedSpan)); Changed(nameof(CurrentSpan)); Changed(nameof(CurrentLine));
        Changed(nameof(SelectedContext)); Changed(nameof(ShowsContexts));
        foreach (var w in Watches) Resolve(w);
    }

    /// <summary>The <c>Branch</c> clause ids around a statement, outermost first (the SDK's branch paths are such ids).</summary>
    IEnumerable<int> BranchIds(int statement)
    {
        if (map is null || !map.Contains(statement)) yield break;
        var ids = new List<int>();
        for (ScriptNode? n = map.Tree.Statements[statement]; n is not null; n = n.Parent) if (n is BranchClause b) ids.Insert(0, b.StatementId);
        foreach (int id in ids) yield return id;
    }

    /// <summary>"Branch 2" (nested: "Branch 2 › Branch 1") from Branch clause ids.</summary>
    string BranchText(IReadOnlyList<int> path) => string.Join(" › ", path.Select(id =>
        map is not null && map.Contains(id) && map.Tree.Statements[id] is BranchClause b && b.Parent is ParallelBlock p
            ? Invariant($"Branch {IndexOf(p, b) + 1}") : Invariant($"Branch @{id}")));

    static int IndexOf(ParallelBlock p, BranchClause b) { for (int k = 0; k < p.Branches.Count; k++) if (ReferenceEquals(p.Branches[k], b)) return k; return -1; }

    static ScriptSessionState Outcome(ScriptHostInstance i, ScriptHostExecution? entry) => entry?.State switch
    {
        ScriptExecutionState.Failed => ScriptSessionState.Failed,
        ScriptExecutionState.Cancelled => ScriptSessionState.Cancelled,
        ScriptExecutionState.Ended => ScriptSessionState.Ended,
        _ when i.IsEnded => ScriptSessionState.Ended,
        _ => ScriptSessionState.Completed,
    };

    /// <summary>Ends the run: records its outcome as plain data, stops listening, disposes the instance and drops every SDK reference.</summary>
    void Finish()
    {
        if (instance is not { } i || finishing) return;
        finishing = true;
        try
        {
            var state = stoppedByUser ? ScriptSessionState.Cancelled : i.IsDisposed ? ScriptSessionState.Cancelled : Outcome(i, entryExecution);
            finalError = entryExecution?.Error;
            failureText = state == ScriptSessionState.Failed && finalError is { } err ? "Failed: " + ScriptEventLog.ErrorText(err, map) : null;
            finalState = state;
            Detach();
            ClearInspection();
            if (!i.IsDisposed) i.Dispose();
            instance = null; entryExecution = null; pausedExecution = null;
            packageRun?.Close();   // the run's characters were unloaded with the instance; the snapshot pack closes too
            Events.AddNote(host.LogicalTimeMs, ScriptEventCategory.Lifecycle, "session-ended", "Session ended: " + StateText, isError: state == ScriptSessionState.Failed);
        }
        finally { finishing = false; }
        Refresh();
        Ended?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Stops listening to the host and to the session's breakpoints; later callbacks of this run are ignored.</summary>
    void Detach()
    {
        generation++;
        if (advanced is not null) { host.Advanced -= advanced; advanced = null; }
        if (sessionBreakpoints is not null) sessionBreakpoints.Changed -= OnSessionBreakpointsChanged;
    }

    void Reset()
    {
        finalState = null; finalError = null; failureText = null;
        entryStarted = false; suspensionShown = false; stoppedByUser = false; pauseReason = null;
        lastTracedBranch = null; tracedStatements.Clear();
        ClearInspection();
    }

    void Refresh()
    {
        Changed(nameof(State)); Changed(nameof(StateText)); Changed(nameof(IsActive)); Changed(nameof(IsSuspended)); Changed(nameof(IsListening));
        Changed(nameof(IsDebugging)); Changed(nameof(CanPause)); Changed(nameof(IsPauseRequested)); Changed(nameof(Error)); Changed(nameof(FailureText));
        Changed(nameof(Snapshot)); Changed(nameof(SnapshotText)); Changed(nameof(SnapshotTree)); Changed(nameof(SnapshotVersion)); Changed(nameof(Map));
        Changed(nameof(Document)); Changed(nameof(Entry)); Changed(nameof(LastTracedBranch));
        Changed(nameof(ShowsContexts));
        PauseCommand.Refresh(); CancelPauseCommand.Refresh(); ContinueCommand.Refresh(); StepIntoCommand.Refresh(); StepOverCommand.Refresh(); StepOutCommand.Refresh();
        StopCommand.Refresh(); RestartCommand.Refresh();
    }

    public void Dispose()
    {
        if (disposed) return;
        Stop();
        Detach();
        packageRun?.Dispose(); packageRun = null;
        disposed = true;
        Breakpoints = null;
        snapshot = null; map = null; sessionBreakpoints = null;
        Refresh();
    }

    static string Invariant(FormattableString text) => FormattableString.Invariant(text);
}
/// <summary>One execution context of a suspended instance (CharacterScript.md §16.6) as the Call Stack selector shows it: the execution
/// or <c>Branch</c>, its state and blocking point, and whether the instance is suspended in it. Plain data of one suspension.</summary>
public sealed class ScriptContextItem
{
    public ScriptContextItem(ScriptExecutionContext context, ScriptSourceMap? map)
    {
        Context = context;
        IsSuspension = context.IsSuspension;
        Branch = context.Branch.Count == 0 ? null : BranchText(context.Branch, map);
        Name = context.Kind switch
        {
            ScriptContextKind.Handler => context.Execution.Entry + " (handler)",
            ScriptContextKind.Branch => Branch!,
            _ => context.Execution.Entry,
        };
        int line = context.Statement is int s && map is not null && map.Contains(s) ? map.LineOf(s) : 0;
        State = context.State switch
        {
            ScriptContextState.Suspended => "suspended here",
            ScriptContextState.NotStarted => "not started",
            ScriptContextState.Running => "running",
            ScriptContextState.Completed => "finished",
            ScriptContextState.Failed => "failed",
            ScriptContextState.Cancelled => "cancelled",
            ScriptContextState.Runnable when context.Wait == ScriptContextWait.Budget => "continues in the next frame",
            ScriptContextState.Runnable => "ready to continue",
            _ => context.Wait switch
            {
                ScriptContextWait.Request => "waiting for a character request",
                ScriptContextWait.HostCall => "waiting for a host call",
                ScriptContextWait.Sleep => context.WakeTimeMs is double t ? string.Create(CultureInfo.InvariantCulture, $"sleeping until {t / 1000:0.###} s") : "sleeping",
                ScriptContextWait.Event => "waiting for an event",
                ScriptContextWait.Branches => "waiting for its branches",
                ScriptContextWait.Handlers => "running event handlers (DoEvents)",
                _ => "waiting",
            },
        };
        Location = line > 0 ? string.Create(CultureInfo.InvariantCulture, $"{context.Procedure}, line {line}") : context.Procedure ?? "";
    }

    public ScriptExecutionContext Context { get; }
    /// <summary>The instance is suspended in this context (stepping continues here).</summary>
    public bool IsSuspension { get; }
    /// <summary>"Branch 2 › Branch 1", or null for the implicit branch of an execution.</summary>
    public string? Branch { get; }
    public string Name { get; }
    public string State { get; }
    public string Location { get; }
    public string Display => (IsSuspension ? "⏸ " : "") + Name + (Location.Length > 0 ? " — " + Location : "") + " — " + State;
    public override string ToString() => Display;

    /// <summary>"Branch 2 › Branch 1" from the statement ids of the <c>Branch</c> clauses.</summary>
    public static string BranchText(IReadOnlyList<int> path, ScriptSourceMap? map) => string.Join(" › ", path.Select(id =>
        map is not null && map.Contains(id) && map.Tree.Statements[id] is BranchClause b && b.Parent is ParallelBlock p
            ? string.Create(CultureInfo.InvariantCulture, $"Branch {p.Branches.ToList().IndexOf(b) + 1}") : string.Create(CultureInfo.InvariantCulture, $"Branch @{id}")));
}
