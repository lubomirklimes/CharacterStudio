using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterRuntime.Wpf;

namespace CharacterStudio.App;

public sealed partial class CharacterEditorViewModel : INotifyPropertyChanged, IDisposable, IAnimationCatalogSession, IDocumentInspectionSession
{
    readonly Func<string, CancellationToken, Task<AcsDocument>> load;
    readonly Func<double> now;
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly CancellationTokenSource lifetime = new();
    readonly List<object> trace = [];
    CancellationTokenSource work = new();
    PreviewSource? document;
    DecodedAnimation? decoded;
    /// <summary>The animation the raw preview shows and its frame count. Frames are composed and presented on demand through the
    /// document's shared presenter; nothing is precomposed.</summary>
    int previewAnimation = -1, previewFrames;
    SequentialTimeline? timeline;
    BranchTimeline? branchTimeline;
    bool semanticPreview;
    int selectedIndex = -1, drawn = -1;
    /// <summary>Preview magnification (canvas pixel to DIPs): one of <see cref="CanvasNavigation.Levels"/>, 10 % to 3200 %.</summary>
    double zoom = 2;
    bool loop, checkerboard = true, exporting, disposed;
    string[] names = [];
    string details = "", status = "Ready", position = "No animation", features = "", exportStatus = "";
    BitmapSource? currentImage;

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? OpenRequested;
    public event Action? ExportRequested;
    public RelayCommand OpenCommand { get; }
    public RelayCommand ExportCommand { get; }
    public RelayCommand PlayCommand { get; }
    public RelayCommand PauseCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand RestartCommand { get; }
    public RelayCommand StepCommand { get; }
    public RelayCommand ExitCommand { get; }
    public bool SemanticPreview
    {
        get => semanticPreview;
        set { if (Set(ref semanticPreview, value)) SelectionTask = PrepareSelectionAsync(keepActiveSession: true); }
    }
    public string? SourcePath { get; private set; }
    public string[] AnimationNames { get => names; private set => Set(ref names, value); }
    /// <summary>The discrete zoom levels (<see cref="CanvasNavigation.Levels"/>); the slider moves between them.</summary>
    public double[] ZoomOptions => CanvasNavigation.Levels;
    public string Details { get => details; private set => Set(ref details, value); }
    public string Status { get => status; private set => Set(ref status, value); }
    public string Position { get => position; private set => Set(ref position, value); }
    public string Features { get => features; private set => Set(ref features, value); }
    public string ExportStatus { get => exportStatus; private set => Set(ref exportStatus, value); }
    public BitmapSource? CurrentImage { get => currentImage; private set => Set(ref currentImage, value); }
    public double PreviewWidth => (document?.Character.Width ?? 128) * Zoom;
    public double PreviewHeight => (document?.Character.Height ?? 128) * Zoom;
    public bool CanPreview => !disposed && timeline != null && previewFrames > 0 && (requestPresentation || !SemanticPreview || branchTimeline != null);
    public bool CanExport => !disposed && !IsFileBusy && !exporting && decoded is { Frames.Count: > 0 };
    public Task SelectionTask { get; private set; } = Task.CompletedTask;
    public int SelectedAnimationIndex
    {
        get => selectedIndex;
        set { if(refreshingStructure)return; using var _ = Notifications(); if (Set(ref selectedIndex, value)) SelectionTask = PrepareSelectionAsync(keepActiveSession: true); }
    }
    public double Zoom
    {
        get => zoom;
        set { if (CanvasNavigation.IsValidZoom(value) && Set(ref zoom, value)) { Changed(nameof(PreviewWidth)); Changed(nameof(PreviewHeight)); OnZoomChanged(); } }
    }
    public bool IsCheckerboard { get => checkerboard; set => Set(ref checkerboard, value); }
    public bool Loop
    {
        get => loop;
        set { if (Set(ref loop, value) && timeline != null) timeline.Loop = value; }
    }

    /// <summary>Test hook: the random source of request playback and of the branch/exit diagnostic (null = the runtime default,
    /// <c>AgentRandom(0)</c>). The regression tests inject the pre-6A generator to reproduce the committed Playback-tab baseline.</summary>
    internal Func<IRandomSource>? RandomSource { get; init; }
    public CharacterEditorViewModel(Func<string, CancellationToken, Task<AcsDocument>>? loader = null, Func<double>? milliseconds = null, IAudioSink? audioSink = null,
        Func<string,CancellationToken,Task<ProjectDocument>>? projectLoader=null,Func<string,string,CancellationToken,Task>? decompiler=null)
    {
        load = loader ?? ((path, token) => Task.Run(() => AcsDocument.Open(path), token));
        now = milliseconds ?? (() => clock.Elapsed.TotalMilliseconds);
        injectedAudioSink=audioSink;
        OpenCommand = new(() => OpenRequested?.Invoke(), () => !disposed&&!IsFileBusy);
        ExportCommand = new(() => ExportRequested?.Invoke(), () => CanExport);
        InitializeGif();
        PlayCommand = new(() =>
        {
            if (HandleRequestControl("play")) return; ClearVisemes();
            // With Sound on, the selected animation's PCM clips are prepared before the first frame so it is not skipped.
            if (SoundEnabled && !SelectionAudioReady()) { PreviewAudioTask = WithPreviewAudioAsync(StartPreview); return; }
            StartPreview();
        }, () => CanPreview);
        PauseCommand = new(() =>
        {
            if (HandleRequestControl("pause")) return;
            ClearVisemes(); audio.Player?.Stop();
            if (SemanticPreview) ApplyEntries(branchTimeline!.State == PlaybackState.Playing ? branchTimeline.Pause(now()) : branchTimeline.State == PlaybackState.Paused ? branchTimeline.Play(now()) : []);
            else if (timeline!.State == PlaybackState.Playing) timeline.Pause(now()); else if (timeline.State == PlaybackState.Paused) timeline.Play(now());
            Render();
        }, () => CanPreview);
        StopCommand = new(() => { using var _ = Notifications(); if (HandleRequestControl("stop")) return; ClearVisemes(); audio.Player?.Stop(); timeline!.Stop(); branchTimeline?.Cancel(); drawn = -1; ShowPreviewFrame(0); Render(); FollowPreviewFrame(0); }, () => CanPreview);
        RestartCommand = new(() =>
        {
            if (HandleRequestControl("restart")) return;
            ClearVisemes(); audio.Player?.Stop();
            void Restart() { if (!CanPreview) return; if (SemanticPreview) { branchTimeline!.Cancel(); ApplyEntries(branchTimeline.Play(now())); } else { drawn = -1; timeline!.Restart(now()); } Render(); }
            if (SoundEnabled && !SelectionAudioReady()) { PreviewAudioTask = WithPreviewAudioAsync(Restart); return; }
            Restart();
        }, () => CanPreview);
        StepCommand = new(Step, () => CanPreview && !SemanticPreview && !requestPresentation);
        ExitCommand = new(() => { ClearVisemes(); ApplyEntries(branchTimeline!.Update(now())); branchTimeline.RequestExit(); LastTransitionText = $"Exit requested at frame {branchTimeline.FrameIndex + 1}; the next step follows its exit route."; Render(); }, () => CanTestExit);
        InitializeRequests();
        InitializeRuntime();
        InitializeMouth();
        InitializeProjectWorkflow(projectLoader,decompiler);
        InitializeDurationEditing();InitializeLayerEditing();InitializeControlEditing();InitializeAssetEditing();InitializeStructureEditing();InitializeStateEditing();InitializeFrameEditorWorkflow();InitializeMouthOverlayAuthoring();InitializeCharacterAuthoring();InitializeVisualEditing();InitializeCharacterEditing();InitializeMetadataEditing();InitializeComparison();InitializeRepairSelection();InitializeAnimationTransform();InitializeRegionRepair();InitializeMultiFrameRepair();InitializeRegionPresets();InitializeBitmapTools();InitializeEditingWorkspace();InitializeRepairPropagation();InitializeColorSelection();InitializeCanvasStatus();InitializeDiagnostics();InitializeDiagnosticQuickConfig();InitializeCanvasZoom();InitializeLegacy();
        Animations=new(this);Properties=new(this);
    }

    /// <summary>Resource counters of the open character (diagnostics and probes only; not bound to the UI).</summary>
    internal (ResourceStatistics Resources, PresentationStatistics Presented)? ResourceCounters => document == null ? null : (document.Resources.Statistics, document.Frames.Statistics);
    public AnimationsViewModel Animations { get; }
    public PropertiesViewModel Properties { get; }
    public Character? LoadedCharacter => document?.Character;

    public async Task OpenAsync(string path)
    {
        await OpenSourceAsync(path,false);
    }

    /// <summary>Rebuilds the raw (sequential or branching) preview of the selected animation.</summary>
    /// <param name="keepActiveSession">True for editor browsing (animation selection, preview mode): an active runtime request session keeps
    /// running and stays on screen. False after edits and character changes, which end the session.</param>
    async Task PrepareSelectionAsync(bool keepActiveSession = false)
    {
        var doc = document; int index = selectedIndex;
        if (disposed) return;
        if (doc == null || index < 0 || index >= doc.Character.Animations.Length)
        {
            if (doc != null) ReplaceWork();
            ClearPreview(keepActiveSession); return;
        }
        var token = ReplaceWork(); ClearPreview(keepActiveSession); Status = "Decoding original images and composing frames…"; ExportStatus = "";
        try
        {
            // Checked like the former whole-animation decode (same refusals and warnings), but only the first frame is composed;
            // the rest is composed on demand and prepared ahead in the background (bounded caches, shared with request playback).
            var prepared = await Task.Run(() =>
            {
                var animation = doc.Resources.OpenAnimation(index, token);
                if (animation.Frames.Count > 0) doc.Frames.Frame(index, doc.Resources.SequentialSource(index, 0), token);
                return animation;
            }, token);
            if (token.IsCancellationRequested) return;
            using var notifications = Notifications();
            decoded = prepared; previewAnimation = index; previewFrames = prepared.Frames.Count; doc.Frames.Prefetch(index, 0);
            timeline = new(decoded.DurationsMs) { Loop = Loop };
            string features = "Partial sequential preview: branches, returns, states, audio and mouth overlays are not executed.\n" + string.Join("\n", decoded.Warnings);
            if (SemanticPreview)
            {
                features = "Branch/exit diagnostic · seed 0 · exact zero durations · bounded loops. Exit is explicit; selection cancels immediately. Named returns, automatic transitions, states, audio and mouth overlays are unsupported. Loop/Next apply to sequential preview only.\n" +
                    string.Join("\n", decoded.Warnings.Where(w => !w.StartsWith("Branches and exit-frame") && !w.StartsWith("Return/exit") && !w.StartsWith("Zero-duration")));
                try { branchTimeline = RandomSource is { } random ? AcsBranchPlayback.Create(doc.Character.Animations[index], random) : AcsBranchPlayback.Create(doc.Character.Animations[index]); }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
                { Status = "Diagnostic unavailable: " + ex.Message; features += "\n" + Status; }
                features += "\nExit paths use Double Agent reference rules (-1 ends, -2 continues); native request timing is unverified.";
                if (doc.Character.Animations[index].Frames.Any(f => f.ExitFrame < ExitFrameValues.Continue))
                    features += "\nExit values below -2 present: they end the exit path like -1 (Microsoft Agent 6.1 and CharacterRuntime).";
            }
            SetRawFeatures(features);
            RefreshCommands();
            LoadFrameRows();
            if (previewFrames == 0) Status = "Animation has no frames to preview or export."; else Render();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (IsExpected(ex)) { if (!token.IsCancellationRequested) { Status = "Cannot preview: " + ex.Message; SetRawFeatures("Select another animation or open another ACS."); } }
    }
    /// <summary>The raw preview's feature text; while request playback is presented it is kept for when the session ends.</summary>
    void SetRawFeatures(string text) { if (requestPresentation) rawFeatures = text; else Features = text; }

    public string SuggestedExportName => PngExport.SuggestedName(SourcePath ?? ProjectDirectory ?? "character.acs", decoded?.Name ?? "animation");

    public async Task ExportAsync(string destination)
    {
        if (!CanExport) { ExportStatus = "Select a nonempty animation before exporting."; return; }
        var animation = decoded!; string? original = SourcePath;
        exporting = true; ExportStatus = "Exporting " + animation.Name + "…"; RefreshCommands();
        try
        {
            await Task.Run(() =>
            {
                PngExport.ValidateDestination(destination, original);
                var sheet = SpriteSheet.Create(animation.Frames, cancellation: lifetime.Token);
                PngExport.Write(destination, sheet, lifetime.Token, original);
            }, lifetime.Token);
            if (!disposed && ReferenceEquals(decoded, animation)) ExportStatus = $"Exported {animation.Name}: {animation.Frames.Count} frames → {destination}";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (IsExpected(ex)) { if (!disposed && ReferenceEquals(decoded, animation)) ExportStatus = "Cannot export: " + ex.Message; }
        finally { exporting = false; RefreshCommands(); }
    }

    public void Tick() { if (visemes.HasCues || requestPresentation || (SemanticPreview ? branchTimeline?.State : timeline?.State) == PlaybackState.Playing) { using var _ = Notifications(); Render(); } }
    void ApplyEntries(IReadOnlyList<FrameEntry> entries)
    {
        foreach (var entry in entries)
        {
            // Empty source frames hold the actual preceding path pose, not their sequential predecessor.
            if (entry.Cause == "start") ShowPreviewFrame(0);
            if (document!.Character.Animations[selectedIndex].Frames[entry.FrameIndex].Layers.Length > 0)
                ShowPreviewFrame(entry.FrameIndex);
            if (entry.Cause != "start") RecordTransition(drawn, entry);
            drawn = entry.FrameIndex;
            if (branchTimeline?.State == PlaybackState.Playing) PlayPreviewSound(entry.FrameIndex);
            if (trace.Count < 5000 && Environment.GetEnvironmentVariable("AGENTSTUDIO_TRACE") != null)
                trace.Add(new { source = SourcePath, animation = decoded!.Name, frame = entry.FrameIndex, deadlineMs = entry.DeadlineMs, cause = entry.Cause, mode = "branch-diagnostic" });
        }
    }
    void Render()
    {
        if(mouthApplied){CurrentImage=mouthBaseImage;mouthApplied=false;}
        RenderBase();mouthBaseImage=CurrentImage;RenderMouth();
    }
    void RenderBase()
    {
        if (requestPresentation) { RenderRequests(); return; }
        if (!CanPreview) return;
        if (SemanticPreview)
        {
            ApplyEntries(branchTimeline!.Update(now()));
            if (drawn < 0) { ShowPreviewFrame(0); drawn = 0; }
            FollowWhenPreviewRests(branchTimeline.State, branchTimeline.FrameIndex);
            ObserveBranchState();
            Position = $"{decoded!.Name} · Frame {branchTimeline.FrameIndex + 1} / {previewFrames} · {branchTimeline.ElapsedMs:0} ms · {branchTimeline.State} · {branchTimeline.Termination}";
            // Exit values below -2 end the exit path like -1 (BranchTimeline no longer stops with UnsupportedExit).
            Status = $"Branch/exit diagnostic (seed 0) · {(branchTimeline.IsExiting ? "exit requested" : "normal branching")} · limits 1,024/update, 100,000 total. Not verified native fidelity.";
            return;
        }
        int index = timeline!.Update(now());
        if (drawn != index)
        {
            ShowPreviewFrame(index); drawn = index;
            if (timeline.State == PlaybackState.Playing) PlayPreviewSound(index);
            if (trace.Count < 5000 && Environment.GetEnvironmentVariable("AGENTSTUDIO_TRACE") != null)
                trace.Add(new { source = SourcePath, animation = decoded!.Name, frame = index, clockMs = now(), elapsedMs = timeline.ElapsedMs, frameStartMs = timeline.FrameStartMs, latenessMs = timeline.ElapsedMs - timeline.FrameStartMs, state = timeline.State.ToString() });
        }
        FollowWhenPreviewRests(timeline.State, index);
        Position = $"{decoded!.Name} · Frame {index + 1} / {previewFrames} · {timeline.ElapsedMs:0} / {timeline.TotalMs:0} ms · {timeline.State}";
        Status = timeline.State switch { PlaybackState.Playing => "Playing sequential preview.", PlaybackState.Paused => "Paused — resume to continue.", PlaybackState.Ended => "End of sequential preview.", _ => "Ready — press Play." };
    }
    /// <summary>Presents raw-preview frame <paramref name="frame"/> of the previewed animation with the sequential preview's hold rule
    /// (an image-less frame shows the previous drawn frame; <see cref="CharacterResources.SequentialSource"/>). The frame is taken from the
    /// shared presenter: normally prepared ahead in the background; on a miss this one frame is composed now. The following frames are
    /// then prepared ahead. The branch/exit diagnostic only presents frames with layers and keeps the actual path pose otherwise.</summary>
    void ShowPreviewFrame(int frame)
    {
        var doc = document; if (doc == null || previewAnimation < 0 || frame < 0 || frame >= previewFrames) return;
        try
        {
            CurrentImage = doc.Frames.Frame(previewAnimation, doc.Resources.SequentialSource(previewAnimation, frame));
            doc.Frames.Prefetch(previewAnimation, frame + 1);
        }
        catch (Exception ex) when (IsExpected(ex)) { Status = "Cannot preview: " + ex.Message; }
    }
    void StartPreview()
    {
        if (!CanPreview) return;
        if (SemanticPreview) ApplyEntries(branchTimeline!.Play(now()));
        else
        {
            // A play that starts from frame 1 (not a resume) presents frame 1 anew, so its sound cue plays even
            // when frame 1 was already displayed (the cue is played when the drawn frame changes).
            if (timeline!.State != PlaybackState.Paused) drawn = -1;
            timeline.Play(now());
        }
        Render();
    }
    void Step()
    {
        using var _ = Notifications();
        ClearVisemes();
        int next = Math.Min(timeline!.FrameIndex + 1, decoded!.Frames.Count - 1);
        double elapsed = decoded.DurationsMs.Take(next).Sum(d => Math.Max(1, d));
        timeline.Restart(0); timeline.Pause(elapsed); Render();
        FollowPreviewFrame(next);
    }
    PlaybackState renderedPreviewState = PlaybackState.Stopped;
    /// <summary>When the sequential or branch preview stops advancing (pause, end, stop), the shared
    /// timeline/Frame Editor selection moves to the frame on screen. Running playback never rewrites it.</summary>
    void FollowWhenPreviewRests(PlaybackState state, int frame)
    {
        if (renderedPreviewState == PlaybackState.Playing && state != PlaybackState.Playing) FollowPreviewFrame(frame);
        renderedPreviewState = state;
    }
    CancellationToken ReplaceWork() { work.Cancel(); work.Dispose(); work = new(); return work.Token; }
    /// <summary>Clears the raw preview. Unless <paramref name="keepRequestSession"/> is set and the runtime session is active, the session
    /// is reset as well; a kept session keeps its presented frame, mouth pose, sound, queue and history.</summary>
    void ClearPreview(bool keepRequestSession = false)
    {
        bool keep = keepRequestSession && RequestSessionActive;
        if (!keep) { ClearVisemes(); ResetRequests(); }
        else if (!requestPresentation) ClearVisemes(); // the raw preview owned the pose: a first request is still being prepared
        renderedPreviewState = PlaybackState.Stopped; timeline = null; branchTimeline = null; decoded = null; previewAnimation = -1; previewFrames = 0; drawn = -1;
        document?.Frames.CancelPrefetch();
        if (requestPresentation) rawFeatures = "";
        else { CurrentImage = null; Features = ""; Position = "No animation"; }
        RefreshCommands();
    }
    void RefreshCommands() { Changed(nameof(CanPreview)); Changed(nameof(CanExport)); foreach (var command in new[] { OpenCommand, ExportCommand, ExportGifCommand, PlayCommand, PauseCommand, StopCommand, RestartCommand, StepCommand, ExitCommand }) command.Refresh(); RefreshRequestCommands(); RefreshMouthCommands(); RefreshProjectCommands(); }
    static bool IsExpected(Exception ex) => ex is AcsFormatException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or JsonException;
    bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null) { if (EqualityComparer<T>.Default.Equals(field, value)) return false; field = value; Changed(name); return true; }
    void Changed([CallerMemberName] string? name = null)
    {
        if (name != null && DeferNotification(name, true)) return;
        ChangedCore(name);
    }
    void ChangedCore(string? name)
    {
        RaiseCore(name);
        if(name is nameof(HasPendingDurationEdit) or nameof(HasPendingLayerEdit) or nameof(HasPendingControlEdit) or nameof(HasPendingMouthEdit))
            foreach(var command in new[]{ApplyDurationCommand,ApplyLayerCommand,AddLayerCommand,DuplicateLayerCommand,RemoveLayerCommand,LayerUpCommand,LayerDownCommand,ApplyFrameControlsCommand,ApplyReturnCommand,ApplyStatesCommand,AddStateCommand,RemoveStateCommand,StateUpCommand,StateDownCommand})command?.Refresh();
        RefreshWorkspaceStatus(name);
        RefreshWorkspacePresentation(name);
        RefreshBranchDiagnostics(name);
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true; fileWork.Cancel(); work.Cancel(); work.Dispose(); lifetime.Cancel(); var closing = document; document = null; ClearPreview(); closing?.Dispose(); audio.Dispose(); if (previewSink != null && !ReferenceEquals(previewSink, injectedAudioSink)) previewSink.Dispose(); SaveTrace();
        Animations.Dispose(); Properties.Dispose();
        // Do not dispose the lifetime CTS while an export worker may still read its token.
    }
    /// <summary>Opt-in timing trace (AGENTSTUDIO_TRACE = a .json file path), written on close. The destination gets the export rules
    /// (.json extension, never a protected location or a path through a link, atomic replace); it no longer has to lie inside the
    /// development tree's artifacts folder, which does not exist for a published application.</summary>
    void SaveTrace()
    {
        string? destination = Environment.GetEnvironmentVariable("AGENTSTUDIO_TRACE"); if (destination == null) return;
        try
        {
            string file = PngExport.ValidateDestination(destination, SourcePath, null, ".json");
            byte[] json = JsonSerializer.SerializeToUtf8Bytes(trace, new JsonSerializerOptions { WriteIndented = true });
            AtomicFile.Write(file, stream => stream.Write(json));
        }
        catch (Exception ex) when (IsExpected(ex)) { Debug.WriteLine(ex); }
    }
}
