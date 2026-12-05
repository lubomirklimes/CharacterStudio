using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.App;

/// <summary>One configured step of the reusable test sequence. The configuration (name, interrupt, delay) is what the
/// user edits; <see cref="RunStatus"/> reports what happened to this step in the latest run.</summary>
/// <remarks>Earlier versions carried a <c>Queue</c> flag that was never honored. It could not be: the scheduler's
/// Request and "queue" submissions are the same FIFO, non-interrupting call. The real alternative the scheduler offers is an
/// interrupting request, so a step either plays after the previous one or interrupts it after <see cref="DelayMs"/>.</remarks>
public sealed class RequestStep(string name, bool interrupt = false, int delayMs = 500) : INotifyPropertyChanged
{
    bool isInterrupt = interrupt;
    int delay = Math.Clamp(delayMs, 0, MaxDelayMs);
    string runStatus = "";
    public const int MaxDelayMs = 60_000;
    public string Name { get; } = name;
    public bool Interrupt { get => isInterrupt; set { if (isInterrupt != value) { isInterrupt = value; Raise(); Raise(nameof(ModeText)); Raise(nameof(ToolTip)); } } }
    public int DelayMs { get => delay; set { int v = Math.Clamp(value, 0, MaxDelayMs); if (delay != v) { delay = v; Raise(); Raise(nameof(ModeText)); Raise(nameof(ToolTip)); } } }
    public string ModeText => Interrupt ? $"interrupts after {DelayMs} ms" : "plays after previous";
    public string ToolTip => Interrupt
        ? $"Interrupt: once the previous step has played for {DelayMs} ms, stop it (and anything waiting), play its exit route, then play {Name}."
        : $"Play after previous: {Name} waits in the scheduler queue; returns of the previous animation play first.";
    /// <summary>Latest run outcome: Waiting, Playing, Done, Interrupted, Cancelled, Failed or Stopped; empty before any run.</summary>
    public string RunStatus { get => runStatus; internal set { if (runStatus != value) { runStatus = value; Raise(); } } }
    internal long RequestId { get; set; }
    internal bool InterruptedByLaterStep { get; set; }
    public event PropertyChangedEventHandler? PropertyChanged;
    void Raise([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new(property));
}

/// <summary>One plain-language line of what the scheduler actually did.</summary>
public sealed record PlaybackLogEntry(string Time, string Text, string Kind);

public sealed partial class CharacterEditorViewModel
{
    int sequenceIndex = -1;
    bool playingSequence, sequenceSubmitting;
    RequestStep[] runSteps = [];
    int runCursor;
    double historyOrigin = double.NaN;
    readonly Dictionary<long, double> requestStartedAt = new();
    string requestError = "";
    string[] liveQueueRows = [];
    public ObservableCollection<RequestStep> RequestSequence { get; } = new();
    public ObservableCollection<PlaybackLogEntry> RequestHistory { get; } = new();
    public int SelectedSequenceIndex { get => sequenceIndex; set { if (Set(ref sequenceIndex, value)) { Changed(nameof(SelectedSequenceStep)); RefreshSequenceCommands(); } } }
    public RequestStep? SelectedSequenceStep => RequestSequence.ElementAtOrDefault(sequenceIndex);
    public bool IsSequencePlaying => playingSequence;
    public bool CanEditSequenceSteps => !playingSequence;
    /// <summary>Scheduler requests that are running or waiting right now, including ones not started by the sequence.</summary>
    public string[] LiveQueueRows { get => liveQueueRows; private set { if (!liveQueueRows.SequenceEqual(value)) { liveQueueRows = value; Changed(); } } }
    public string RequestErrorText { get => requestError; private set => Set(ref requestError, value); }
    public RelayCommand AddRequestStepCommand { get; private set; } = null!;
    public RelayCommand AddInterruptStepCommand { get; private set; } = null!;
    public RelayCommand RemoveStepCommand { get; private set; } = null!;
    public RelayCommand MoveStepUpCommand { get; private set; } = null!;
    public RelayCommand MoveStepDownCommand { get; private set; } = null!;
    public RelayCommand ClearSequenceCommand { get; private set; } = null!;
    public RelayCommand PlaySequenceCommand { get; private set; } = null!;
    public RelayCommand ReplaySequenceCommand { get; private set; } = null!;
    public RelayCommand StopRequestsCommand { get; private set; } = null!;
    public RelayCommand ClearHistoryCommand { get; private set; } = null!;

    void RefreshSequenceCommands()
    {
        Changed(nameof(IsSequencePlaying)); Changed(nameof(CanEditSequenceSteps));
        foreach (var command in new[] { AddRequestStepCommand, AddInterruptStepCommand, RemoveStepCommand, MoveStepUpCommand, MoveStepDownCommand,
            ClearSequenceCommand, PlaySequenceCommand, ReplaySequenceCommand, StopRequestsCommand, ClearHistoryCommand }) command?.Refresh();
    }
    bool CanEditSequence => !playingSequence;
    void InitializeSequence()
    {
        bool CanAdd() => !disposed && document != null && requestIndex >= 0 && requestIndex < names.Length && RequestSequence.Count < 32 && CanEditSequence;
        bool Selected() => CanEditSequence && sequenceIndex >= 0 && sequenceIndex < RequestSequence.Count;
        void Add(bool interrupt) { RequestSequence.Add(new(names[requestIndex], interrupt)); SelectedSequenceIndex = RequestSequence.Count - 1; RefreshSequenceCommands(); }
        AddRequestStepCommand = new(() => Add(false), CanAdd);
        AddInterruptStepCommand = new(() => Add(true), CanAdd);
        RemoveStepCommand = new(() => { int i = sequenceIndex; RequestSequence.RemoveAt(i); SelectedSequenceIndex = Math.Min(i, RequestSequence.Count - 1); Changed(nameof(SelectedSequenceStep)); RefreshSequenceCommands(); }, Selected);
        MoveStepUpCommand = new(() => MoveSequenceStep(sequenceIndex, sequenceIndex - 1), () => Selected() && sequenceIndex > 0);
        MoveStepDownCommand = new(() => MoveSequenceStep(sequenceIndex, sequenceIndex + 1), () => Selected() && sequenceIndex < RequestSequence.Count - 1);
        ClearSequenceCommand = new(() => { RequestSequence.Clear(); SelectedSequenceIndex = -1; RefreshSequenceCommands(); }, () => CanEditSequence && RequestSequence.Count > 0);
        PlaySequenceCommand = new(StartSequenceRun, () => !disposed && document != null && !playingSequence && RequestSequence.Count > 0);
        ReplaySequenceCommand = new(StartSequenceRun, () => !disposed && document != null && RequestSequence.Count > 0 && runSteps.Length > 0);
        StopRequestsCommand = new(() => { ResetRequests(); drawn = -1; timeline?.Stop(); Render(); RefreshCommands(); }, () => !disposed && (playingSequence || requestPresentation));
        ClearHistoryCommand = new(() => { RequestHistory.Clear(); historyOrigin = double.NaN; RefreshSequenceCommands(); }, () => RequestHistory.Count > 0);
    }
    /// <summary>Reorders the configured sequence (toolbar buttons and drag-and-drop). Not allowed while a run is in progress.</summary>
    public bool MoveSequenceStep(int from, int to)
    {
        if (!CanEditSequence || from < 0 || from >= RequestSequence.Count || to < 0 || to >= RequestSequence.Count || from == to) return false;
        RequestSequence.Move(from, to); SelectedSequenceIndex = to; Changed(nameof(SelectedSequenceStep)); RefreshSequenceCommands(); return true;
    }
    void PruneSequence()
    {
        for (int i = RequestSequence.Count - 1; i >= 0; i--)
            if (!names.Any(n => n.Equals(RequestSequence[i].Name, StringComparison.OrdinalIgnoreCase))) RequestSequence.RemoveAt(i);
        if (sequenceIndex >= RequestSequence.Count) SelectedSequenceIndex = RequestSequence.Count - 1;
        RefreshSequenceCommands();
    }

    /// <summary>Plays the configured sequence from its first step. Any running requests are stopped first so that every run starts
    /// from the same state; the configured steps are never consumed and can be replayed.</summary>
    void StartSequenceRun()
    {
        if (disposed || document == null || RequestSequence.Count == 0) return;
        ResetRequests();
        runSteps = RequestSequence.ToArray(); runCursor = 0; requestStartedAt.Clear(); RequestErrorText = "";
        foreach (var step in RequestSequence) { step.RunStatus = "Waiting"; step.RequestId = 0; step.InterruptedByLaterStep = false; }
        playingSequence = true; Changed(nameof(IsSequencePlaying)); RefreshSequenceCommands();
        Log("Sequence started · " + runSteps.Length + (runSteps.Length == 1 ? " step" : " steps"), "sequence");
        AdvanceSequence();
    }
    /// <summary>Submits the next configured step when the scheduler state allows it. Play-after-previous steps are submitted
    /// immediately and wait in the scheduler's FIFO queue. An interrupt step waits until the previous step has been running for its
    /// delay, then submits an interrupting request, which the scheduler resolves by cancelling pending work and taking the exit route.</summary>
    void AdvanceSequence()
    {
        if (!playingSequence || preparingRequest || sequenceSubmitting || disposed) return;
        if (runCursor >= runSteps.Length) { FinishSequenceIfDone(); return; }
        var step = runSteps[runCursor];
        bool interrupt = step.Interrupt && runCursor > 0;
        if (interrupt)
        {
            var previous = runSteps[runCursor - 1];
            var request = FindRequest(previous.RequestId);
            if (request == null || request.Status == RequestStatus.Queued) return;
            if (request.Status == RequestStatus.Running && (!requestStartedAt.TryGetValue(request.Id, out double started) || now() - started < step.DelayMs)) return;
            foreach (var earlier in runSteps.Take(runCursor))
                if (FindRequest(earlier.RequestId)?.Status is RequestStatus.Queued or RequestStatus.Running) earlier.InterruptedByLaterStep = true;
        }
        int target = Array.FindIndex(names, n => n.Equals(step.Name, StringComparison.OrdinalIgnoreCase));
        if (target < 0) { step.RunStatus = "Failed"; RequestErrorText = $"Sequence stopped: step {runCursor + 1} animation '{step.Name}' no longer exists."; EndSequenceRun(stopped: true); return; }
        sequenceSubmitting = true;
        RequestTask = SubmitSequenceStepAsync(step, target, interrupt);
    }
    async Task SubmitSequenceStepAsync(RequestStep step, int target, bool interrupt)
    {
        var token = requestWork.Token; long id;
        try { id = await SubmitRequestAsync(interrupt, target); }
        finally { sequenceSubmitting = false; }
        if (token.IsCancellationRequested || !playingSequence || !runSteps.Contains(step)) return;
        if (id == 0)
        {
            step.RunStatus = "Failed";
            if (RequestErrorText.Length == 0) RequestErrorText = $"Sequence stopped: step {runCursor + 1} ({step.Name}) could not be requested.";
            EndSequenceRun(stopped: true); return;
        }
        step.RequestId = id; runCursor++;
        UpdateSequenceStatuses(); AdvanceSequence();
    }
    AnimationRequest? FindRequest(long id) => id == 0 || RequestScheduler == null ? null : RequestScheduler.Requests.FirstOrDefault(r => r.Id == id);
    void UpdateSequenceStatuses()
    {
        foreach (var step in runSteps)
        {
            if (step.RequestId == 0 || FindRequest(step.RequestId) is not { } request) continue;
            step.RunStatus = request.Status switch
            {
                RequestStatus.Queued => "Waiting",
                RequestStatus.Running => "Playing",
                RequestStatus.Completed => "Done",
                RequestStatus.Cancelled => step.InterruptedByLaterStep ? "Interrupted" : "Cancelled",
                _ => "Failed"
            };
        }
    }
    void FinishSequenceIfDone()
    {
        if (runSteps.Any(s => FindRequest(s.RequestId)?.Status is RequestStatus.Queued or RequestStatus.Running)) return;
        Log(runSteps.Any(s => s.RunStatus == "Failed") ? "Sequence finished with failures" : "Sequence finished", "sequence");
        playingSequence = false; Changed(nameof(IsSequencePlaying)); RefreshSequenceCommands();
    }
    /// <summary>Ends the current run, keeping the configured steps. Steps that had not finished are marked Stopped.</summary>
    void EndSequenceRun(bool stopped)
    {
        if (!playingSequence) return;
        UpdateSequenceStatuses();
        foreach (var step in runSteps) if (step.RunStatus is "Waiting" or "Playing") step.RunStatus = "Stopped";
        playingSequence = false; sequenceSubmitting = false;
        if (stopped) Log("Sequence stopped", "sequence");
        Changed(nameof(IsSequencePlaying)); RefreshSequenceCommands();
    }

    void Log(string text, string kind)
    {
        double at = now();
        if (double.IsNaN(historyOrigin)) historyOrigin = at;
        RequestHistory.Add(new($"{(at - historyOrigin) / 1000:0.00} s", text, kind));
        while (RequestHistory.Count > 80) RequestHistory.RemoveAt(0);
        ClearHistoryCommand?.Refresh();
    }
    string RequestName(long id) => FindRequest(id)?.Name ?? "";
    void RecordRequestEvent(AnimationEvent e)
    {
        string name = RequestName(e.RequestId), animation = e.AnimationIndex >= 0 ? AnimationName(e.AnimationIndex) : "";
        string? text = e.Kind switch
        {
            "queued" => $"#{e.RequestId} {name} requested",
            "state" => $"#{e.RequestId} state {e.Detail} → {name}",
            "started" => $"#{e.RequestId} {name} started",
            "transition" => e.Detail switch
            {
                "interrupt-exit" => $"#{e.RequestId} exit route of {animation} (interrupted)",
                "exit-return" => $"#{e.RequestId} exit route of {animation} (return)",
                "named-return" => $"#{e.RequestId} return animation {animation}",
                "release-exit" => $"#{e.RequestId} exit route of {animation} (runtime action finished)",
                _ => null
            },
            "completed" => $"#{e.RequestId} {name} completed",
            "cancelled" => $"#{e.RequestId} {name} cancelled",
            "failed" => $"#{e.RequestId} {name} failed: {e.Detail}",
            "paused" => "Paused",
            "resumed" => "Resumed",
            _ => null
        };
        if (text == null) return;
        if (double.IsNaN(historyOrigin)) historyOrigin = e.TimeMs;
        RequestHistory.Add(new($"{(e.TimeMs - historyOrigin) / 1000:0.00} s", text, e.Kind));
        while (RequestHistory.Count > 80) RequestHistory.RemoveAt(0);
        if (e.Kind == "failed") RequestErrorText = $"Request #{e.RequestId} {name} failed: {e.Detail}";
        ClearHistoryCommand?.Refresh();
    }
    void RefreshLiveQueue()
    {
        if (RequestScheduler == null) { LiveQueueRows = []; return; }
        var rows = new List<string>();
        foreach (var r in RequestScheduler.Requests.Where(r => r.Status is RequestStatus.Running or RequestStatus.Queued).OrderBy(r => r.Id))
        {
            if (r.Status == RequestStatus.Running)
            {
                string shown = DisplayedAnimationName;
                string via = agentTransitionCause is "" or "animation" || shown.Equals(r.Name, StringComparison.OrdinalIgnoreCase) ? ""
                    : agentTransitionCause == "named-return" ? $" · after return animation {shown}" : $" · after exit route of {shown}";
                rows.Add($"▶  #{r.Id} {r.Name}{(r.StateName != null ? $" (state {r.StateName})" : "")} · playing{via}{(RequestScheduler.IsPaused ? " · paused" : "")}");
            }
            else rows.Add($"…  #{r.Id} {r.Name} · waiting");
        }
        LiveQueueRows = rows.ToArray();
    }
}
