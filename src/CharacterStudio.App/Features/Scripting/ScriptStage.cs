using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows.Media;
using CharacterRuntime.Core;
using CharacterRuntime.Script;
using CharacterRuntime.Wpf;

namespace CharacterStudio.App;

/// <summary>Host options of the script stage (session settings; nothing is written into a character).</summary>
public sealed record ScriptStageOptions
{
    /// <summary>Effect and speech audio outputs of the stage's characters (null = a <see cref="WindowsAudioSink"/> per voice). Tests inject
    /// a silent sink so no audio device is needed. Audio is driven by runtime events; it never moves logical time.</summary>
    public Func<IAudioSink>? Audio { get; init; }
    /// <summary>The speech provider (null = SAPI 5 through <see cref="SystemSpeechProvider"/>).</summary>
    public ISpeechProvider? Speech { get; init; }
    /// <summary>Idle animations of the stage's characters.</summary>
    public bool Idle { get; init; } = true;
    /// <summary>The work units one frame's <c>ScriptHost.Advance</c> may run (see <see cref="ScriptStage.DefaultAdvanceBudget"/>).</summary>
    public int AdvanceBudget { get; init; } = ScriptStage.DefaultAdvanceBudget;
    /// <summary>The most real time one frame adds to the target (a stalled UI thread or a debugger break does not make a jump).</summary>
    public double MaxFrameMs { get; init; } = 250;
}

/// <summary>Who owns a character on the script stage: the script (<c>LoadCharacter</c>; the script host unloads it) or the stage
/// (<c>HostCharacter</c> bindings of a run; the stage unloads it when the run ends).</summary>
public enum ScriptStageCharacterOrigin { Script, Host }

/// <summary>One character on the script stage, for display (name, id, owner, visibility, position).</summary>
public sealed class ScriptStageCharacter : ScriptObservable
{
    bool visible;
    double x, y;
    string visibility = "";

    internal ScriptStageCharacter(CharacterAgent agent, string id, ScriptStageCharacterOrigin origin)
    {
        Agent = agent; Id = id; Origin = origin;
        Update();
    }
    public CharacterAgent Agent { get; }
    /// <summary>The character's own name (from the character data).</summary>
    public string Name => Agent.Character.Names.FirstOrDefault()?.Name is { Length: > 0 } n ? n : Agent.Name;
    /// <summary>The LoadCharacter id or HostCharacter name.</summary>
    public string Id { get; }
    public ScriptStageCharacterOrigin Origin { get; }
    public string OriginText => Origin == ScriptStageCharacterOrigin.Script ? $"LoadCharacter(\"{Id}\")" : $"HostCharacter(\"{Id}\")";
    public bool IsVisible { get => visible; private set => Set(ref visible, value); }
    public string Visibility { get => visibility; private set => Set(ref visibility, value); }
    public double X { get => x; private set => Set(ref x, value); }
    public double Y { get => y; private set => Set(ref y, value); }

    internal void Update()
    {
        var v = Agent.Visibility;
        IsVisible = v != AgentVisibility.Hidden;
        Visibility = v.ToString();
        var p = Agent.Position;
        X = p.X; Y = p.Y;
    }
}

/// <summary>
/// The Script workspace's stage: one <see cref="ManualClock"/>, one <see cref="AgentHost"/> on it, the one <see cref="ScriptHost"/> that
/// owns that clock, and an <see cref="AgentStage"/> that only presents (<c>drivesHost: false</c>). It never shares the Playback tab's agent.
/// </summary>
/// <remarks>
/// <para>Scheduling (CharacterScript.md §9.3): per real-time frame the elapsed real milliseconds (at most
/// <see cref="ScriptStageOptions.MaxFrameMs"/>) extend the target — not while <see cref="CharacterRuntime.Script.ScriptHost.IsSuspended"/>,
/// so a suspended script freezes logical time for every character — then <c>ScriptHost.Advance(max(target, T))</c> moves the clock and
/// the agent host within <see cref="CharacterRuntime.Script.ScriptHost.AdvanceBudget"/> (when the budget runs out the target is kept and
/// the next frame continues exactly there), then <see cref="AgentStage.Present"/> redraws from the agents' state. Nothing else in the
/// stage calls <c>AgentHost.Advance</c> or moves the clock: no <c>WpfAgentHost</c> (its render tick advances the host) and no
/// <c>AgentStage.Tick</c>. Audio sinks only follow runtime events.</para>
/// <para>Characters: script-owned characters (<c>LoadCharacter</c>) are added to the stage when the script host reports them loaded and
/// removed (not unloaded: the script host unloads them) when it reports them unloaded. Host characters (<c>HostCharacter</c>) are made by
/// <see cref="CreateBindings"/> for one run from the bound (frozen) source, as new agents of the stage's host, and unloaded by
/// <see cref="ReleaseRunCharacters"/> — called automatically after a frame in which no instance of the script host is alive, at the next
/// <see cref="CreateBindings"/> without a live instance, and on <see cref="Dispose"/>.</para>
/// </remarks>
public sealed class ScriptStage : ScriptObservable, IScriptRunHost, IDisposable
{
    /// <summary>
    /// The work units one frame's <c>ScriptHost.Advance</c> may run (CharacterScript.md §9.3 <i>Partial advance</i>, §17). The cost of a
    /// unit depends on the statements: measured in Release, x64, .NET 10, CharacterRuntime.Script 0.2.0-local.a433a2a, 16 ms frames, a
    /// bare counting loop costs about 0.16 µs per unit (30,000 units ≈ 4.7 ms per advance), but a loop that writes a large array and calls
    /// <c>Mod</c> through the whole workspace costs about 0.8 µs per unit (30,000 units: median 24 ms per frame; 1.4 µs with statement
    /// tracing of a debug run). 10,000 units keep such a frame near 8 ms, the frame share the UI can give a computing script, and match
    /// the reference player. Scripts that wait for requests use far fewer units per frame. Outcomes never depend on the budget: the next
    /// advance continues exactly where one stopped.
    /// </summary>
    public const int DefaultAdvanceBudget = 10_000;

    readonly IScriptFrameSource frames;
    readonly ScriptStageOptions options;
    ISpeechProvider? speech;
    readonly List<CharacterAgent> runAgents = [];
    double target;
    long seed;
    bool disposed, reachedTarget = true, creating;
    string audioStatus = "", problem = "";

    public ScriptStage(IScriptFrameSource frames, ScriptStageOptions? options = null)
    {
        this.frames = frames ?? throw new ArgumentNullException(nameof(frames));
        this.options = options ?? new ScriptStageOptions();

        Clock = new ManualClock();
        AgentHost = new AgentHost(Clock);
        ScriptHost = new ScriptHost(AgentHost, Clock)
        {
            AdvanceBudget = this.options.AdvanceBudget,
            // script-owned characters get the stage's options; the script host makes them start hidden at (0, 0) named by their id
            CharacterOptions = _ => CharacterOptions(),
        };
        ScriptHost.CharacterLoaded += OnCharacterLoaded;
        ScriptHost.CharacterUnloaded += OnCharacterUnloaded;
        Stage = new AgentStage(AgentHost, drivesHost: false) { Background = Brushes.Transparent };
        Bindings = new ScriptCharacterBindings();
        target = ScriptHost.ProcessedTime;
        frames.Frame += Frame;
    }

    public ManualClock Clock { get; }
    public AgentHost AgentHost { get; }
    /// <summary>The script host of the workspace: it owns <see cref="Clock"/>; only <see cref="Frame"/> advances it.</summary>
    public ScriptHost ScriptHost { get; }
    /// <summary>The presentation surface (presentation only; it never advances the host).</summary>
    public AgentStage Stage { get; }
    public ScriptCharacterBindings Bindings { get; }
    /// <summary>The characters on the stage (script-owned and host-provided).</summary>
    public ObservableCollection<ScriptStageCharacter> Characters { get; } = [];
    /// <summary>The processed logical time T.</summary>
    public double LogicalTimeMs => ScriptHost.ProcessedTime;
    public string LogicalTimeText => string.Create(CultureInfo.InvariantCulture, $"T = {ScriptHost.ProcessedTime:0} ms");
    /// <summary>The target the frames have accumulated (T ≤ target).</summary>
    public double TargetMs => target;
    /// <summary>Whether the last advance reached its target (false: the budget ran out or a script is suspended).</summary>
    public bool ReachedTarget { get => reachedTarget; private set => Set(ref reachedTarget, value); }
    /// <summary>No script instance is alive.</summary>
    public bool IsIdle => ScriptHost.Instances.Count == 0;
    /// <summary>The latest Windows audio backend status, or empty.</summary>
    public string AudioStatus { get => audioStatus; private set => Set(ref audioStatus, value); }
    /// <summary>The latest stage failure (an exception of an advance), or empty.</summary>
    public string Problem { get => problem; private set => Set(ref problem, value); }
    /// <summary>The host-provided agents of the current run.</summary>
    public IReadOnlyList<CharacterAgent> RunCharacters => runAgents;

    /// <summary>Raised on the UI thread after every <c>ScriptHost.Advance</c> (also an empty one), after the stage was presented.</summary>
    public event EventHandler<ScriptAdvanceResult>? Advanced;

    /// <summary>The character opened in the Character workspace; a frozen snapshot of it is taken when a run starts.</summary>
    public void SetEditableCharacter(Func<ICharacterSource?> current, Func<string> displayName) => Bindings.SetEditableCharacter(current, displayName);
    public void SetEditableCharacter(Func<ICharacterSource?> current, string displayName) => Bindings.SetEditableCharacter(current, () => displayName);

    /// <summary>Agent options of the stage's characters: the stage's audio and speech, idle per <see cref="ScriptStageOptions.Idle"/>, a
    /// new seed per character.</summary>
    AgentOptions CharacterOptions()
    {
        var audio = options.Audio ?? (() => new WindowsAudioSink(status => AudioStatus = status));
        return AgentHost.Options(new AgentOptions
        {
            Seed = ++seed, Audio = audio, SpeechAudio = audio, Speech = speech ??= options.Speech ?? new SystemSpeechProvider(),
            Idle = new IdleOptions(Enabled: options.Idle),
        });
    }

    // ─────────────────────────────── run bindings ───────────────────────────────

    /// <summary>Bindings for a run from the current binding rows (see <see cref="ScriptCharacterBindings.CreateBindings"/>): host
    /// characters are created here as new agents of the stage's host (hidden at (0, 0), named by their binding name) and presented; they
    /// stay until the run ends. Host agents of a previous run are released first when no instance is alive.</summary>
    public ScriptBindings? CreateBindings(ScriptFacts facts, out string? problem)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (IsIdle) ReleaseRunCharacters();
        var made = new List<CharacterAgent>();
        creating = true;
        try
        {
            var bindings = Bindings.CreateBindings(facts, (name, source) => { var a = CreateHostAgent(name, source); made.Add(a); return a; }, out problem);
            if (bindings is null) { foreach (var a in made) Unload(a); return null; }
            return bindings;
        }
        finally { creating = false; }
    }

    CharacterAgent CreateHostAgent(string name, ICharacterSource source)
    {
        var agent = AgentHost.Create(source, CharacterOptions() with { Name = name, InitialVisibility = AgentVisibility.Hidden, InitialPosition = new AgentPoint(0, 0) });
        agent.BalloonEnabled = true;
        runAgents.Add(agent);
        Stage.Add(agent);
        Characters.Add(new ScriptStageCharacter(agent, name, ScriptStageCharacterOrigin.Host));
        return agent;
    }

    void Unload(CharacterAgent agent)
    {
        runAgents.Remove(agent);
        if (Characters.FirstOrDefault(c => ReferenceEquals(c.Agent, agent)) is { } c) Characters.Remove(c);
        if (!Stage.Remove(agent, unload: true)) AgentHost.Unload(agent);
    }

    /// <summary>Unloads the host-provided agents of the run (script-owned characters belong to their instance).</summary>
    public void ReleaseRunCharacters()
    {
        foreach (var agent in runAgents.ToArray()) Unload(agent);
    }

    /// <summary>Prepares for a new run: releases the previous run's host characters.</summary>
    public void ResetForRun() => ReleaseRunCharacters();

    public ScriptEnvironment Environment(ScriptFacts? facts) => Bindings.Environment(facts);
    public ScriptCompletionContext CompletionContext() => Bindings.CompletionContext();

    // ─────────────────────────────── characters ───────────────────────────────

    void OnCharacterLoaded(object? sender, ScriptCharacterLoadedEventArgs e)
    {
        if (disposed) return;
        e.Agent.BalloonEnabled = true;
        Stage.Add(e.Agent);
        Characters.Add(new ScriptStageCharacter(e.Agent, e.Id, ScriptStageCharacterOrigin.Script));
    }

    /// <summary>The script host already removed and unloaded the agent: only its view and list entry go.</summary>
    void OnCharacterUnloaded(object? sender, ScriptCharacterLoadedEventArgs e)
    {
        Stage.Remove(e.Agent, unload: false);
        if (Characters.FirstOrDefault(c => ReferenceEquals(c.Agent, e.Agent)) is { } c) Characters.Remove(c);
    }

    // ─────────────────────────────── frames ───────────────────────────────

    /// <summary>One real-time frame (see the class remarks). Public so that tests and hosts without a frame source can drive the stage.</summary>
    public void Frame(double elapsedMs)
    {
        if (disposed) return;
        if (!ScriptHost.IsSuspended && double.IsFinite(elapsedMs) && elapsedMs > 0) target += Math.Min(elapsedMs, options.MaxFrameMs);
        ScriptAdvanceResult result;
        try { result = ScriptHost.Advance(Math.Max(target, ScriptHost.ProcessedTime)); }
        catch (Exception ex) when (ex is not OutOfMemoryException && !disposed)
        {
            // a listener failure (rethrown by the script host after the advance completed) must not stop the render loop
            Problem = ex.Message;
            target = Math.Max(target, ScriptHost.ProcessedTime);
            return;
        }
        if (disposed) return;
        Stage.Present(result.RuntimeEvents);
        foreach (var c in Characters) c.Update();
        ReachedTarget = result.ReachedTarget;
        Changed(nameof(LogicalTimeMs)); Changed(nameof(LogicalTimeText)); Changed(nameof(TargetMs)); Changed(nameof(IsIdle));
        if (runAgents.Count > 0 && IsIdle && !creating) ReleaseRunCharacters();
        Advanced?.Invoke(this, result);
    }

    /// <summary>Disposes the script host first (its instances end and their characters are unloaded), then the run's host characters,
    /// the stage and the agent host. Disposing twice is harmless.</summary>
    public void Dispose()
    {
        if (disposed) return;
        frames.Frame -= Frame;
        try { ScriptHost.Dispose(); }
        finally
        {
            disposed = true;
            ScriptHost.CharacterLoaded -= OnCharacterLoaded; ScriptHost.CharacterUnloaded -= OnCharacterUnloaded;
            foreach (var agent in runAgents.ToArray()) { runAgents.Remove(agent); Stage.Remove(agent, unload: true); }
            Characters.Clear();
            Stage.Dispose();
            AgentHost.Dispose();
        }
    }
}

/// <summary>WPF render frames as the stage's real time: once per rendered frame (<see cref="CompositionTarget.Rendering"/>, deduplicated by
/// its rendering time) the real milliseconds since the previous frame. Subscribes to rendering only while someone listens.</summary>
public sealed class CompositionTargetFrameSource : IScriptFrameSource, IDisposable
{
    readonly Stopwatch watch = new();
    Action<double>? handlers;
    TimeSpan last, lastRendering = TimeSpan.MinValue;
    bool subscribed, disposed;

    public event Action<double>? Frame
    {
        add { handlers += value; Subscribe(); }
        remove { handlers -= value; if (handlers is null) Unsubscribe(); }
    }

    void Subscribe()
    {
        if (subscribed || disposed || handlers is null) return;
        subscribed = true;
        watch.Restart(); last = TimeSpan.Zero;
        CompositionTarget.Rendering += OnRendering;
    }
    void Unsubscribe()
    {
        if (!subscribed) return;
        subscribed = false;
        CompositionTarget.Rendering -= OnRendering;
    }
    void OnRendering(object? sender, EventArgs e)
    {
        if (e is RenderingEventArgs r)
        {
            if (r.RenderingTime == lastRendering) return;   // Rendering can be raised more than once per frame
            lastRendering = r.RenderingTime;
        }
        var now = watch.Elapsed;
        double elapsed = (now - last).TotalMilliseconds;
        last = now;
        handlers?.Invoke(elapsed);
    }
    public void Dispose() { if (disposed) return; disposed = true; Unsubscribe(); handlers = null; }
}

/// <summary>Explicit frames (tests, recordings): <see cref="Tick"/> raises one frame with the given real milliseconds.</summary>
public sealed class ManualFrameSource : IScriptFrameSource
{
    public event Action<double>? Frame;
    public void Tick(double elapsedMs) => Frame?.Invoke(elapsedMs);
    /// <summary>Something listens to the frames (a stage that was not disposed).</summary>
    public bool HasSubscribers => Frame is not null;
    /// <summary>Raises <paramref name="count"/> frames of <paramref name="elapsedMs"/> each.</summary>
    public void Tick(double elapsedMs, int count) { for (int i = 0; i < count; i++) Tick(elapsedMs); }
}
