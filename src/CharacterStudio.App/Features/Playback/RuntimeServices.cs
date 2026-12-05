using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Wpf;

namespace CharacterStudio.App;

/// <summary>A speech choice of the Playback tab's runtime section (session-only; never written to the character).</summary>
public sealed record RuntimeVoiceOption(string? VoiceId, string Name, bool Audio)
{
    public override string ToString() => Name;
}

/// <summary>
/// Playback › Character runtime: the runtime services of the shared <see cref="CharacterAgent"/> (Show/Hide, idle, Speak/Think with
/// lip-sync and the balloon, MoveTo/GestureAt, typed events). Every action goes through the same agent and scheduler as the animation
/// requests above; the view model only prepares frames and sounds, submits, and shows what the runtime reports. Voice, idle and balloon
/// choices are session settings: they never edit the character's Style, TTS or balloon metadata.
/// </summary>
public sealed partial class CharacterEditorViewModel
{
    /// <summary>Test hook: the speech audio output (null = a new <see cref="WindowsAudioSink"/> per agent session).</summary>
    internal Func<IAudioSink>? SpeechAudioSinkOverride { get; init; }
    string speechBackendStatus = "";
    /// <summary>The one place the editor creates its runtime agent: the document's shared presenter, the effect audio session, the playback
    /// clock and — since AP-FIX-0 — the speech audio output (a second Windows voice; before, none was configured and speech was silent).</summary>
    Agent<System.Windows.Media.Imaging.BitmapSource> CreateAgent(PreviewSource doc) => new(doc.Frames, audio)
    {
        Clock = new DelegateClock(now), RandomSource = RandomSource,
        SpeechAudio = () => SpeechAudioSinkOverride?.Invoke() ?? new WindowsAudioSink(status => speechBackendStatus = status),
    };
    /// <summary>Test hook: the speech provider (null = Windows SAPI 5 through System.Speech).</summary>
    internal ISpeechProvider? SpeechProviderOverride { get; init; }
    ISpeechProvider? speechProvider;
    ISpeechProvider RuntimeSpeech => speechProvider ??= SpeechProviderOverride ?? new SystemSpeechProvider();
    string runtimeText = "Hello! Nice to meet you.", runtimeStatus = "Runtime: Show, Hide, Speak, Think, Move and Gesture use the same request queue as Request above.", voiceDecision = "";
    RuntimeVoiceOption[] runtimeVoices = [];
    int runtimeVoiceIndex;
    bool runtimeIdle, runtimeBalloon = true, runtimeBalloonVisible, runtimeBalloonThought;
    string runtimeBalloonText = "";
    BalloonState? shownBalloon;
    Brush runtimeBalloonBack = Brushes.White, runtimeBalloonFore = Brushes.Black, runtimeBalloonBorder = Brushes.Black;
    FontFamily runtimeBalloonFont = new("Tahoma");
    double runtimeBalloonFontSize = 13;
    FontWeight runtimeBalloonWeight = FontWeights.Normal;

    public string RuntimeSpeechText { get => runtimeText; set { if (Set(ref runtimeText, value)) RefreshRuntimeCommands(); } }
    public string RuntimeStatusText { get => runtimeStatus; private set => Set(ref runtimeStatus, value); }
    /// <summary>The full voice decision (tooltip): requested legacy engine and mode, the chosen installed voice and why.</summary>
    public string RuntimeVoiceDecisionText { get => voiceDecision; private set { if (Set(ref voiceDecision, value)) Changed(nameof(RuntimeVoiceSummaryText)); } }
    /// <summary>One line: the voice this session uses.</summary>
    public string RuntimeVoiceSummaryText => agent?.Runtime?.VoiceDecision is { } d
        ? d.Voice is { } v ? $"Voice: {v.Name}{(d.LegacyVoiceReproduced ? "" : " · the character's own TTS voice is not available")}" : "No audio: balloon and approximate mouth movement."
        : runtimeVoices.ElementAtOrDefault(runtimeVoiceIndex) is { Audio: false } ? "No audio: balloon and approximate mouth movement." : "";
    public RuntimeVoiceOption[] RuntimeVoices { get => runtimeVoices; private set => Set(ref runtimeVoices, value); }
    public int SelectedRuntimeVoiceIndex { get => runtimeVoiceIndex; set { if (Set(ref runtimeVoiceIndex, value)) { ConfigureRuntime(); Changed(nameof(RuntimeVoiceSummaryText)); } } }
    public bool RuntimeIdleEnabled { get => runtimeIdle; set { if (Set(ref runtimeIdle, value)) { if (value) RequestTask = SubmitRuntimeAsync(null, IdleStates); else ConfigureRuntime(); } } }
    public bool RuntimeBalloonEnabled { get => runtimeBalloon; set { if (Set(ref runtimeBalloon, value)) ConfigureRuntime(); } }
    /// <summary>Typed runtime events (newest last, bounded).</summary>
    public ObservableCollection<string> RuntimeEvents { get; } = [];
    public bool RuntimeBalloonVisible { get => runtimeBalloonVisible; private set => Set(ref runtimeBalloonVisible, value); }
    public bool RuntimeBalloonThought { get => runtimeBalloonThought; private set => Set(ref runtimeBalloonThought, value); }
    public string RuntimeBalloonText { get => runtimeBalloonText; private set => Set(ref runtimeBalloonText, value); }
    public Brush RuntimeBalloonBackground { get => runtimeBalloonBack; private set => Set(ref runtimeBalloonBack, value); }
    public Brush RuntimeBalloonForeground { get => runtimeBalloonFore; private set => Set(ref runtimeBalloonFore, value); }
    public Brush RuntimeBalloonBorder { get => runtimeBalloonBorder; private set => Set(ref runtimeBalloonBorder, value); }
    public FontFamily RuntimeBalloonFont { get => runtimeBalloonFont; private set => Set(ref runtimeBalloonFont, value); }
    public double RuntimeBalloonFontSize { get => runtimeBalloonFontSize; private set => Set(ref runtimeBalloonFontSize, value); }
    public FontWeight RuntimeBalloonWeight { get => runtimeBalloonWeight; private set => Set(ref runtimeBalloonWeight, value); }
    /// <summary>The runtime agent of the current session (for tests and probes).</summary>
    internal CharacterAgent? RuntimeAgent => agent?.Runtime;

    public RelayCommand RuntimeShowCommand { get; private set; } = null!;
    public RelayCommand RuntimeHideCommand { get; private set; } = null!;
    public RelayCommand RuntimeSpeakCommand { get; private set; } = null!;
    public RelayCommand RuntimeThinkCommand { get; private set; } = null!;
    public RelayCommand RuntimeStopSpeechCommand { get; private set; } = null!;
    public RelayCommand RuntimeGestureLeftCommand { get; private set; } = null!;
    public RelayCommand RuntimeGestureRightCommand { get; private set; } = null!;
    public RelayCommand RuntimeGestureUpCommand { get; private set; } = null!;
    public RelayCommand RuntimeGestureDownCommand { get; private set; } = null!;
    public RelayCommand RuntimeMoveLeftCommand { get; private set; } = null!;
    public RelayCommand RuntimeMoveRightCommand { get; private set; } = null!;
    public RelayCommand ClearRuntimeEventsCommand { get; private set; } = null!;

    static readonly string[] IdleStates = ["IdlingLevel1", "IdlingLevel2", "IdlingLevel3"];
    static readonly string[] GestureStates = ["GesturingLeft", "GesturingRight", "GesturingUp", "GesturingDown", "GestureLeft", "GestureRight", "GestureUp", "GestureDown"];

    void InitializeRuntime()
    {
        bool Can() => !disposed && document != null && !preparingRequest;
        bool CanText() => Can() && runtimeText.Trim().Length > 0 && runtimeText.Length <= 4096;
        RuntimeShowCommand = new(() => RequestTask = SubmitRuntimeAsync(r => r.Show(), "Showing"), Can);
        RuntimeHideCommand = new(() => RequestTask = SubmitRuntimeAsync(r => r.Hide(), "Hiding"), Can);
        RuntimeSpeakCommand = new(() => { string text = runtimeText; RequestTask = SubmitRuntimeAsync(r => r.Speak(text), "Speaking"); }, CanText);
        RuntimeThinkCommand = new(() => { string text = runtimeText; RequestTask = SubmitRuntimeAsync(r => r.Think(text)); }, CanText);
        RuntimeStopSpeechCommand = new(() =>
        {
            if (agent?.Runtime is not { } runtime) return;
            int stopped = runtime.StopAll(RequestKind.Speak | RequestKind.Think); runtime.DismissBalloon();
            RuntimeStatusText = stopped == 0 ? "Nothing to stop." : $"Stopped {stopped} speech request(s).";
            RenderRequests();
        }, () => !disposed && agent?.Runtime != null);
        // Directions are relative to the character's centre in the preview (logical units = character pixels at scale 1).
        RelayCommand Gesture(double dx, double dy) => new(() => RequestTask = SubmitRuntimeAsync(r =>
        {
            var p = r.Position; var c = r.Character;
            return r.GestureAt(p.X + c.Width / 2.0 + dx * c.Width, p.Y + c.Height / 2.0 + dy * c.Height);
        }, GestureStates), Can);
        RuntimeGestureLeftCommand = Gesture(-1, 0); RuntimeGestureRightCommand = Gesture(1, 0);
        RuntimeGestureUpCommand = Gesture(0, -1); RuntimeGestureDownCommand = Gesture(0, 1);
        RelayCommand Move(double dx) => new(() => RequestTask = SubmitRuntimeAsync(r => r.MoveTo(r.Position.X + dx * r.Character.Width, r.Position.Y, r.Character.Width), "MovingLeft", "MovingRight"), Can);
        RuntimeMoveLeftCommand = Move(-1); RuntimeMoveRightCommand = Move(1);
        ClearRuntimeEventsCommand = new(() => { RuntimeEvents.Clear(); ClearRuntimeEventsCommand?.Refresh(); }, () => RuntimeEvents.Count > 0);
    }
    void RefreshRuntimeCommands()
    {
        RuntimeShowCommand?.Refresh(); RuntimeHideCommand?.Refresh(); RuntimeSpeakCommand?.Refresh(); RuntimeThinkCommand?.Refresh(); RuntimeStopSpeechCommand?.Refresh();
        RuntimeGestureLeftCommand?.Refresh(); RuntimeGestureRightCommand?.Refresh(); RuntimeGestureUpCommand?.Refresh(); RuntimeGestureDownCommand?.Refresh();
        RuntimeMoveLeftCommand?.Refresh(); RuntimeMoveRightCommand?.Refresh();
    }

    /// <summary>Voices for a newly opened character: no audio, automatic (by the character's legacy language and gender), then the installed
    /// voices. The default follows the character's Style (TTS on → automatic voice; off → balloon only). Session-only.</summary>
    object? runtimeVoiceDocument;
    void LoadRuntimeVoices(Character c)
    {
        if (ReferenceEquals(runtimeVoiceDocument, document)) return; // edits keep the session's choices
        runtimeVoiceDocument = document;
        var options = new List<RuntimeVoiceOption> { new(null, "No audio (balloon and mouth only)", false), new(null, "Automatic voice (character language)", true) };
        try { options.AddRange(RuntimeSpeech.GetVoices().Select(v => new RuntimeVoiceOption(v.Id, $"{v.Name} ({v.Language})", true))); }
        catch (Exception ex) when (IsExpected(ex) || ex is System.Runtime.InteropServices.COMException or PlatformNotSupportedException) { RuntimeVoiceDecisionText = "Installed voices unavailable: " + ex.Message; }
        RuntimeVoices = options.ToArray();
        runtimeVoiceIndex = -1; SelectedRuntimeVoiceIndex = CharacterStyle.HasTts(c.Style) ? 1 : 0;
        RuntimeBalloonEnabled = CharacterStyle.HasBalloon(c.Style);
    }

    /// <summary>Applies the session settings to the runtime agent (if one exists).</summary>
    void ConfigureRuntime()
    {
        if (agent?.Runtime is not { } runtime) return;
        var option = runtimeVoices.ElementAtOrDefault(runtimeVoiceIndex);
        runtime.SpeechProvider = option?.Audio == true ? RuntimeSpeech : null;
        runtime.SpeechEnabled = option?.Audio == true;
        runtime.VoiceId = option?.VoiceId;
        runtime.BalloonEnabled = runtimeBalloon;
        runtime.IdleEnabled = runtimeIdle;
        RuntimeVoiceDecisionText = runtime.VoiceDecision.Reason;
    }

    /// <summary>Prepares the frames and sounds of the states an action may play (bounded checks, as for animation requests), then submits
    /// the action to the shared runtime agent. <paramref name="submit"/> null only applies the settings (enabling idle).</summary>
    async Task SubmitRuntimeAsync(Func<CharacterAgent, AgentRequest>? submit, params string[] states)
    {
        var doc = document; var token = requestWork.Token;
        if (disposed || doc == null || preparingRequest) return;
        preparingRequest = true; RefreshRequestCommands(); RefreshRuntimeCommands();
        try
        {
            agent ??= CreateAgent(doc);
            agent.EnsureScheduler();
            var runtime = agent.Runtime!;
            ConfigureRuntime();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (state, list) in doc.Character.States)
                if (states.Any(s => s.Equals(state, StringComparison.OrdinalIgnoreCase))) foreach (string n in list) names.Add(n);
            var required = doc.Character.Animations.Select((a, i) => (a.Name, i)).Where(p => names.Contains(p.Name)).Select(p => p.i).ToArray();
            if (!await agent.PrepareFramesAsync(required, () => ReferenceEquals(document, doc), token)) return;
            await PrepareAudioAsync(doc, required, token);
            if (token.IsCancellationRequested) return;
            timeline?.Stop(); branchTimeline?.Cancel();
            if (!requestPresentation) rawFeatures = Features;
            requestPresentation = true;
            if (submit != null)
            {
                var request = submit(runtime);
                RuntimeStatusText = $"#{request.Id} {request.Name} · {request.Status}{(request.Detail.Length > 0 ? " · " + request.Detail : "")}";
            }
            RequestErrorText = "";
            ClearVisemes();
            RenderRequests(); RefreshCommands();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (IsExpected(ex)) { if (!token.IsCancellationRequested) RuntimeStatusText = RequestErrorText = "Runtime action failed: " + ex.Message; }
        finally { if (!token.IsCancellationRequested) { preparingRequest = false; RefreshRequestCommands(); RefreshRuntimeCommands(); } }
    }

    /// <summary>Called after every request-presentation update: runtime presentation overrides, the event log, the balloon preview.</summary>
    void RenderRuntime()
    {
        if (agent?.Runtime is not { } runtime) { RuntimeBalloonVisible = false; return; }
        try { if (agent.TryPresentRuntime(out var image)) CurrentImage = image; }
        catch (Exception ex) when (IsExpected(ex)) { RequestErrorText = "Cannot present runtime frame: " + ex.Message; }
        bool added = false;
        foreach (var e in agent.LastEvents)
        {
            if (e is FrameChangedEvent or SoundCueEvent) continue; // per-frame records stay in the request history and trace
            RuntimeEvents.Add(e.Describe()); added = true;
        }
        while (RuntimeEvents.Count > 200) RuntimeEvents.RemoveAt(0);
        if (added) ClearRuntimeEventsCommand?.Refresh();
        var balloon = runtime.Balloon;
        if (!ReferenceEquals(balloon, shownBalloon))
        {
            shownBalloon = balloon;
            RuntimeBalloonVisible = balloon.Visible;
            if (balloon.Visible)
            {
                var s = balloon.Style;
                RuntimeBalloonText = string.Join("\n", balloon.VisibleLines); RuntimeBalloonThought = balloon.Kind == BalloonKind.Thought;
                RuntimeBalloonBackground = Brush(s.BackColor); RuntimeBalloonForeground = Brush(s.ForeColor); RuntimeBalloonBorder = Brush(s.BorderColor);
                RuntimeBalloonFont = new FontFamily(s.FontName); RuntimeBalloonFontSize = Math.Clamp(Math.Abs(s.FontHeight), 6, 48);
                RuntimeBalloonWeight = FontWeight.FromOpenTypeWeight(Math.Clamp((int)s.FontWeight, 1, 999));
            }
        }
        var speech = runtime.SpeechState;
        RuntimeStatusText = $"{runtime.Visibility} · position {runtime.Position} · idle {(runtime.IdleEnabled ? $"on, level {runtime.IdleLevel}" : "off")}"
            + (speech != null ? $" · speaking ({speech.LipSync}{(speech.HasAudio ? ", audio" : ", no audio")}{(speech.Mouth is MouthShape m ? ", mouth " + m : "")})" : "")
            + (speech is { HasAudio: true } ? $" · {runtime.SpeechAudioStatus}{(speechBackendStatus.Length > 0 ? " " + speechBackendStatus : "")}" : "")
            + (runtime.ActiveRequest is { } active ? $" · #{active.Id} {active.Name}" : "");
        RefreshRuntimeCommands();
    }
    static SolidColorBrush Brush(uint colorRef)
    { var b = new SolidColorBrush(Color.FromRgb((byte)colorRef, (byte)(colorRef >> 8), (byte)(colorRef >> 16))); b.Freeze(); return b; }
}
