using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using CharacterRuntime.Script;

namespace CharacterStudio.App;

/// <summary>
/// Analysis of script documents with the SDK (<see cref="CharacterScript.Parse(string, CharacterRuntime.Script.Syntax.ScriptLimits?)"/>,
/// <see cref="CharacterScript.Inspect"/>, <see cref="CharacterScript.Analyze"/>): explicit and synchronous (<see cref="AnalyzeNow"/>), or
/// debounced on a worker thread (<see cref="Schedule"/>). A scheduled analysis works on a snapshot of the text and version and on the
/// environment captured on the UI thread when it was scheduled; a newer schedule, an explicit analysis or an edit makes it outdated, and
/// an outdated result is never published. <see cref="Analyzed"/> is raised on the UI thread, only for results whose version is the
/// document's current version.
/// </summary>
public sealed class ScriptAnalyzer : IDisposable
{
    sealed class State
    {
        public CancellationTokenSource? Pending;
        public Task Work = Task.CompletedTask;
        public int Generation;
        public ScriptAnalysisResult? Latest;
    }

    readonly Func<ScriptEnvironment?> environment;
    readonly Dispatcher dispatcher;
    readonly ConditionalWeakTable<ScriptDocument, State> states = new();
    bool disposed;

    /// <param name="environment">The validation environment; called on the UI thread when an analysis is scheduled or run.</param>
    /// <param name="debounce">The quiet time after the last <see cref="Schedule"/> before a background analysis starts.</param>
    public ScriptAnalyzer(Func<ScriptEnvironment?> environment, TimeSpan debounce)
    {
        this.environment = environment ?? throw new ArgumentNullException(nameof(environment));
        Debounce = debounce < TimeSpan.Zero ? TimeSpan.Zero : debounce;
        dispatcher = Dispatcher.CurrentDispatcher;
    }

    public TimeSpan Debounce { get; set; }

    /// <summary>Raised on the UI thread for every published result (its version is the document's version at publication).</summary>
    public event EventHandler<ScriptAnalysisResult>? Analyzed;

    /// <summary>Schedules a background analysis of the document's current text; replaces (cancels) any pending one.</summary>
    public void Schedule(ScriptDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        ObjectDisposedException.ThrowIf(disposed, this);
        dispatcher.VerifyAccess();
        // The environment is taken first: its callback may itself schedule (a binding change), and that nested request must not
        // dispose the token source of this one.
        var env = environment();
        var state = states.GetOrCreateValue(document);
        Cancel(state);
        var cancellation = new CancellationTokenSource();
        state.Pending = cancellation;
        int generation = ++state.Generation;
        string text = document.Text;
        int version = document.Version;
        var token = cancellation.Token;
        var delay = Debounce;
        state.Work = Task.Run(async () =>
        {
            if (delay > TimeSpan.Zero) await Task.Delay(delay, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var result = Analyze(document, version, text, env, token);
            await dispatcher.InvokeAsync(() => Publish(document, state, generation, result, token));
        }, token).ContinueWith(static t => _ = t.Exception, TaskScheduler.Default); // cancellation is the normal outcome of a superseded run
    }

    /// <summary>Analyzes the document's current text now on the calling (UI) thread; cancels any pending background analysis and
    /// publishes the result (<see cref="Analyzed"/>).</summary>
    public ScriptAnalysisResult AnalyzeNow(ScriptDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        ObjectDisposedException.ThrowIf(disposed, this);
        dispatcher.VerifyAccess();
        var env = environment();   // first, as in Schedule: a nested request from the callback must not supersede this one
        var state = states.GetOrCreateValue(document);
        Cancel(state);
        int generation = ++state.Generation;
        var result = Analyze(document, document.Version, document.Text, env, CancellationToken.None);
        Publish(document, state, generation, result, CancellationToken.None);
        return result;
    }

    /// <summary>The latest published result of the document (compare its <see cref="ScriptAnalysisResult.Version"/> with the document's).</summary>
    public ScriptAnalysisResult? Latest(ScriptDocument document) => states.TryGetValue(document, out var state) ? state.Latest : null;

    /// <summary>Completes when the document's scheduled analysis (if any) has been published or dropped.</summary>
    public Task Pending(ScriptDocument document) => states.TryGetValue(document, out var state) ? state.Work : Task.CompletedTask;

    /// <summary>Cancels the document's pending analysis and drops its results (the document was closed).</summary>
    public void Forget(ScriptDocument document)
    {
        if (states.TryGetValue(document, out var state)) { Cancel(state); states.Remove(document); }
    }

    void Publish(ScriptDocument document, State state, int generation, ScriptAnalysisResult result, CancellationToken token)
    {
        if (disposed || token.IsCancellationRequested || generation != state.Generation || result.Version != document.Version) return;
        state.Latest = result;
        Analyzed?.Invoke(this, result);
    }

    static void Cancel(State state)
    {
        state.Pending?.Cancel();
        state.Pending?.Dispose();
        state.Pending = null;
        state.Generation++;
    }

    /// <summary>One analysis of a text snapshot: parse; for a tree, the facts and the semantic model, with the validation against <paramref name="environment"/>.
    /// Thread-safe (no UI objects).</summary>
    public static ScriptAnalysisResult Analyze(ScriptDocument document, int version, string text, ScriptEnvironment? environment, CancellationToken cancellation = default)
    {
        var clock = Stopwatch.StartNew();
        var parse = CharacterScript.Parse(text);
        var tree = parse.Tree;
        cancellation.ThrowIfCancellationRequested();
        ScriptFacts? facts = null;
        ScriptSemanticModel? semantic = null;
        IReadOnlyList<ScriptDiagnostic> diagnostics = parse.Diagnostics;
        if (tree is not null)
        {
            facts = CharacterScript.Inspect(tree);
            cancellation.ThrowIfCancellationRequested();
            // the semantic model is bound with the same binder and environment as validation; its diagnostics are Validate's
            semantic = CharacterScript.Analyze(tree, environment);
            diagnostics = semantic.Diagnostics;
        }
        bool valid = tree is not null && !diagnostics.Any(d => d.IsError);
        return new ScriptAnalysisResult(document, version, text, tree, diagnostics, facts, valid, clock.Elapsed, semantic);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var (_, state) in states) Cancel(state);
        states.Clear();
    }
}
