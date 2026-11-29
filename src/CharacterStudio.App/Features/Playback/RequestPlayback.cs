using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterRuntime.Wpf;

namespace CharacterStudio.App;

public sealed partial class MainWindowViewModel
{
    /// <summary>The runtime agent of the current request session (created by the first request, released by <see cref="ResetRequests"/>).</summary>
    Agent<BitmapSource>? agent;
    AnimationScheduler? RequestScheduler => agent?.Scheduler;
    bool requestPresentation, preparingRequest;
    int requestIndex;
    CancellationTokenSource requestWork = new();
    string requestStatus = "Requests: select a target, then Request, Queue or Interrupt. Browsing animations keeps a running session; Stop, edits and opening another character end it.";
    string rawFeatures = "";
    StateCatalog? stateCatalog;
    int stateIndex;
    string[] stateNames = [];
    string stateStatus = "Explicit state preview; no automatic idle timer or host visibility/speech changes.";
    public string[] StateNames { get => stateNames; private set => Set(ref stateNames,value); }
    public int SelectedStateIndex { get => stateIndex; set { if (Set(ref stateIndex,value)) { Changed(nameof(SelectedStateMappingText)); SyncEditableState(); RefreshStateMappingRows(); StateCommand?.Refresh(); } } }
    /// <summary>The selected state's animation list in source order, naming the one Play state uses (first usable).</summary>
    public string SelectedStateMappingText
    {
        get
        {
            if (stateCatalog == null || stateIndex < 0 || stateIndex >= StateNames.Length) return "";
            var selection = stateCatalog.Select(StateNames[stateIndex]);
            if (selection.AnimationName == null) return selection.Diagnostic;
            string list = string.Join(", ", selection.Candidates);
            return $"Plays {selection.AnimationName}" + (selection.Candidates.Count > 1 ? $" · mapped: {list}" : "") + (selection.Diagnostic.Length > 0 ? $" · {selection.Diagnostic}" : "");
        }
    }
    public string StateStatusText { get => stateStatus; private set => Set(ref stateStatus,value); }
    public RelayCommand StateCommand { get; private set; } = null!;
    public string RequestStatusText { get => requestStatus; private set => Set(ref requestStatus, value); }
    public int RequestAnimationIndex { get => requestIndex; set { if (Set(ref requestIndex, value)) RefreshRequestCommands(); } }
    public Task RequestTask { get; private set; } = Task.CompletedTask;
    public RelayCommand RequestCommand { get; private set; } = null!;
    public RelayCommand QueueCommand { get; private set; } = null!;
    public RelayCommand InterruptCommand { get; private set; } = null!;
    void InitializeRequests()
    {
        InitializeAudio();
        bool CanRequest() => !disposed && document != null && !preparingRequest && requestIndex >= 0 && requestIndex < names.Length;
        RequestCommand = new(() => RequestTask = SubmitRequestAsync(false), CanRequest);
        // Queue is kept for compatibility only: AnimationScheduler.Request(interrupt:false) already appends FIFO and
        // starts at once when idle, so a separate "queue" submission is behaviorally identical to Request.
        QueueCommand = new(() => RequestTask = SubmitRequestAsync(false), CanRequest);
        InterruptCommand = new(() => RequestTask = SubmitRequestAsync(true), CanRequest);
        InitializeSequence();
        StateCommand = new(()=>
        {
            var selection=stateCatalog!.Select(StateNames[stateIndex]);
            StateStatusText=selection.AnimationName==null?$"{selection.StateName}: {selection.Diagnostic}":$"{selection.StateName} → {selection.AnimationName}";
            if(selection.AnimationName!=null) RequestTask=SubmitRequestAsync(true,Array.IndexOf(names,selection.AnimationName),selection);
            else StateStatusText=RequestErrorText=$"Cannot play state {selection.StateName}: {selection.Diagnostic}";
        },()=>!disposed&&!preparingRequest&&stateCatalog!=null&&stateIndex>=0&&stateIndex<StateNames.Length);
    }
    void RefreshRequestCommands() { RequestCommand?.Refresh(); QueueCommand?.Refresh(); InterruptCommand?.Refresh(); StateCommand?.Refresh(); RefreshSequenceCommands(); }
    /// <summary>True while the runtime session has work in progress: a request is running, paused or queued, a request is being
    /// prepared, or a sequence run is in progress (DI-SELECTION-RESET).</summary>
    /// <remarks>When the session is reset: Stop (raw Stop/Restart while requests are presented, Stop requests), starting a sequence run,
    /// edits that change the project (they invalidate the frames, sounds and scheduler the agent was built from), Undo/Redo, opening or
    /// replacing the character, and closing. Not reset: choosing another animation or frame in the editor, or switching between sequential
    /// and branching preview — those only rebuild the raw preview, which is shown again when the session ends. A session that has
    /// finished all its work is idle; browsing then returns the canvas to the raw preview as before.</remarks>
    bool RequestSessionActive => preparingRequest || playingSequence || agent?.Scheduler is { } scheduler && (scheduler.IsRunning || scheduler.IsPaused || scheduler.QueueCount > 0);
    void LoadStates(Character c)
    {
        // Keep the user's state selection across edits and refreshes; an edited state keeps its own (possibly renamed) entry.
        string? keep=ControlStateName??StateNames.ElementAtOrDefault(stateIndex);
        stateCatalog=new(c.States,c.Animations.Select(a=>a.Name));StateNames=stateCatalog.Names.ToArray();
        int found=keep==null?-1:Array.FindIndex(StateNames,n=>n.Equals(keep,StringComparison.OrdinalIgnoreCase));
        stateIndex=-2;SelectedStateIndex=StateNames.Length==0?-1:Math.Max(0,found);Changed(nameof(SelectedStateMappingText));
        PruneSequence();
        LoadRuntimeVoices(c);
        StateStatusText="Explicit first-usable state preview; source ordering retained. No automatic idle/visibility/speech host behavior.";
    }
    void ResetRequests()
    {
        EndSequenceRun(stopped: true);
        ClearVisemes();
        if (requestPresentation) Features = rawFeatures;
        requestWork.Cancel(); requestWork.Dispose(); requestWork = new();
        agent?.Reset(now()); agent?.Dispose(); agent = null; requestPresentation = preparingRequest = false; agentTransitionCause = "";
        ResetAudio();
        RequestStatusText = "Requests cancelled / ready. Select a request target independently of the raw animation list.";
        shownBalloon = null; RuntimeBalloonVisible = false; RefreshRuntimeCommands();
        StateStatusText = "No active state request.";
        LiveQueueRows = [];
    }
    /// <summary>Prepares frames/audio and submits one scheduler request. Returns the scheduler request id, or 0 when nothing was submitted.</summary>
    async Task<long> SubmitRequestAsync(bool interrupt, int? selectedTarget = null, StateSelection? stateSelection = null)
    {
        var doc = document; int target = selectedTarget ?? requestIndex; var token = requestWork.Token;
        if (disposed || doc == null || target < 0 || target >= doc.Character.Animations.Length || preparingRequest) return 0;
        long id = 0;
        preparingRequest = true; RefreshRequestCommands();
        try
        {
            // The agent presents through the document's shared presenter (one bounded set of frames for previews and requests).
            agent ??= CreateAgent(doc);
            agent.EnsureScheduler();
            var required = agent.RequiredAnimations(target);
            var animation = doc.Character.Animations[target];
            if (!await agent.PrepareFramesAsync(required, () => ReferenceEquals(document, doc), token)) return 0;
            if (token.IsCancellationRequested) return 0;
            await PrepareAudioAsync(doc,required,token);
            if(token.IsCancellationRequested)return 0;
            timeline?.Stop(); branchTimeline?.Cancel();
            if (!requestPresentation) rawFeatures = Features;
            requestPresentation = true;
            Features = "Request playback uses a bounded Double Agent-informed streaming policy. Named/exit returns and explicit states are supported. Effects: PCM and Microsoft/IMA ADPCM, one voice, latest catch-up cue within 250 ms; interrupt exits are silent. Completion waits for supported nominal sound duration when enabled; native overlap resynchronization is not emulated. Auxiliary masks and mouth overlays are not applied.";
            id=stateSelection!=null?agent.Dispatch(stateSelection,now()):agent.Request(animation.Name, now(), interrupt);
            RequestErrorText = "";
            ClearVisemes();
            RenderRequests(); RefreshCommands();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (IsExpected(ex)) { if (!token.IsCancellationRequested) RequestStatusText = RequestErrorText = "Cannot request: " + ex.Message; }
        finally { if (!token.IsCancellationRequested) { preparingRequest = false; RefreshRequestCommands(); } }
        return id;
    }
    bool HandleRequestControl(string action)
    {
        if (!requestPresentation || RequestScheduler is not { } scheduler) return false;
        ClearVisemes();
        if (action == "stop") { ResetRequests(); drawn = -1; timeline?.Stop(); Render(); RefreshCommands(); return true; }
        if (action == "restart") { ResetRequests(); RequestTask = SubmitRequestAsync(false); return true; }
        if (action == "pause") { if (scheduler.IsPaused) scheduler.Resume(now()); else scheduler.Pause(now()); }
        if (action == "play") { if (scheduler.IsPaused) scheduler.Resume(now()); else if (!scheduler.IsRunning) RequestTask = SubmitRequestAsync(false); }
        RenderRequests(); return true;
    }
    void RenderRequests()
    {
        if (agent?.Scheduler is not { } scheduler) return;
        var entries = agent.Advance(now());
        if(entries.Any(e=>e.Kind is "started" or "cancelled" or "paused"))ClearVisemes();
        agent.ProcessAudio(entries,now());
        if(SoundEnabled&&entries.Count>0)AudioStatusText=audio.Player!.Status+" "+backendStatus;
        // Only the last frame event of a batch is presented (the earlier ones would be replaced in the same tick); frames are composed on
        // demand, so presenting skipped frames would only cost work. Logical timing and the event trace are unaffected.
        AnimationEvent? presented = null;
        foreach (var e in entries)
        {
            if (agent.Presents(e)) presented = e;
            if (e.Kind == "transition") agentTransitionCause = e.Detail;
            if (e.Kind == "started") requestStartedAt[e.RequestId] = e.TimeMs;
            RecordRequestEvent(e);
            if (trace.Count < 5000 && Environment.GetEnvironmentVariable("AGENTSTUDIO_TRACE") != null) trace.Add(e);
        }
        // Request mode follows the native blank-sample rule for positive-duration image-less frames (Agent.TryPresent).
        if (presented != null)
        {
            try { if (agent.TryPresent(presented, out var image)) CurrentImage = image; }
            catch (Exception ex) when (IsExpected(ex)) { RequestErrorText = "Cannot present frame: " + ex.Message; }
        }
        renderedPreviewState = PlaybackState.Stopped;
        if (entries.Count > 0) RequestStatusText = string.Join(" · ", entries.TakeLast(6).Select(e => $"#{e.RequestId} {e.Kind} {e.Detail}"));
        string name = scheduler.AnimationIndex < 0 ? "none" : document!.Character.Animations[scheduler.AnimationIndex].Name;
        var stateRequest=scheduler.Requests.LastOrDefault(r=>r.StateName!=null);
        if(stateRequest!=null)StateStatusText=$"{stateRequest.StateName} → {stateRequest.Name} · {stateRequest.Status}";
        Position = $"Requests · #{scheduler.ActiveRequestId} · {name} · source frame {scheduler.FrameIndex + 1} · queued {scheduler.QueueCount} · {(scheduler.IsPaused ? "Paused" : scheduler.IsRunning ? "Playing" : "Idle")}";
        Status = "Request scheduler: immediate exit on interruption; returns before the next request. Stop cancels all. Raw export uses the left selection.";
        RefreshLiveQueue();
        UpdateSequenceStatuses();
        AdvanceSequence();
        RenderRuntime();
    }
}
