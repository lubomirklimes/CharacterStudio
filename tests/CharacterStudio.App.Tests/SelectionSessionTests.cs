using System.IO;
using CharacterStudio.App;
using CharacterStudio.Tests.Baseline;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

/// <summary>Editor browsing (animation, frame, preview mode) no longer ends an active runtime request session;
/// Stop, edits that change the project and character replacement still do. Uses the original synthetic regression character.</summary>
public sealed class SelectionSessionTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-selection-session-" + Guid.NewGuid().ToString("N"));
    readonly string acs, project;
    double time;
    public SelectionSessionTests()
    {
        Directory.CreateDirectory(root); acs = Path.Combine(root, "Baseline.acs"); project = Path.Combine(root, "project");
        File.WriteAllBytes(acs, SyntheticAcs.Character()); ProjectStore.Decompile(acs, project);
    }
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    sealed class Sink : IAudioSink
    {
        public int Plays, Stops;
        public void Play(WaveAudio clip, double offsetMs) => Plays++;
        public void Stop() => Stops++;
        public void Dispose() { }
    }

    async Task<CharacterEditorViewModel> Open(bool editable, IAudioSink? sink = null)
    {
        time = 0; var vm = new CharacterEditorViewModel(milliseconds: () => time, audioSink: sink);
        if (editable) await vm.OpenProjectAsync(project); else await vm.OpenAsync(acs);
        await vm.SelectionTask; return vm;
    }
    static async Task Settle(CharacterEditorViewModel vm)
    { Task current; do { current = vm.RequestTask; await current; } while (!ReferenceEquals(current, vm.RequestTask)); await vm.MouthTask; await vm.PreviewAudioTask; }
    static int Index(CharacterEditorViewModel vm, string name) => Array.IndexOf(vm.AnimationNames, name);
    static async Task Request(CharacterEditorViewModel vm, string name, bool interrupt = false)
    { vm.RequestAnimationIndex = Index(vm, name); (interrupt ? vm.InterruptCommand : vm.RequestCommand).Execute(null); await Settle(vm); }
    async Task Run(CharacterEditorViewModel vm, double until) { for (; time <= until; time += 5) { vm.Tick(); await Settle(vm); } }
    static bool Presenting(CharacterEditorViewModel vm) => vm.Position.StartsWith("Requests ·", StringComparison.Ordinal);

    [UiTheory] [InlineData(false)] [InlineData(true)]
    public async Task BrowsingAnimationsFramesAndModesKeepsAnActiveSessionRunning(bool editable)
    {
        using var vm = await Open(editable);
        await Request(vm, "Sounds"); await Request(vm, "Layers"); // Sounds runs (4 × 100 ms), Layers waits in the queue
        await Run(vm, 150);
        Assert.True(Presenting(vm)); Assert.Contains("queued 1", vm.Position);
        var frame = vm.CurrentImage; Assert.NotNull(frame); string request = vm.Position[..vm.Position.IndexOf(" · source", StringComparison.Ordinal)];

        // Another animation, the branching preview mode and a frame of the new animation are chosen while the session runs.
        vm.SelectedAnimationIndex = Index(vm, "Hold"); await vm.SelectionTask;
        Assert.True(Presenting(vm)); Assert.StartsWith(request, vm.Position); Assert.Contains("queued 1", vm.Position);
        Assert.Same(frame, vm.CurrentImage); // no blank or raw frame over the running agent
        Assert.DoesNotContain("cancelled", vm.RequestStatusText); Assert.NotEmpty(vm.LiveQueueRows);
        Assert.StartsWith("Request playback", vm.Features); // the request features stay; the raw text waits for the session to end
        vm.SemanticPreview = true; await vm.SelectionTask; Assert.True(Presenting(vm));
        vm.SelectedFrameIndex = 1; Assert.True(Presenting(vm)); Assert.Equal(1, vm.SelectedFrameIndex);
        Assert.Equal("Hold", vm.AnimationNames[vm.SelectedAnimationIndex]); Assert.Equal(5, vm.FrameRows.Length); // editor shows the selection

        // Play while requests are presented controls the session; it does not start a raw preview over it.
        vm.PlayCommand.Execute(null); await Settle(vm); Assert.True(Presenting(vm));

        // The session completes its queue: both requests finish and the history records them.
        await Run(vm, 1200);
        Assert.Contains("Idle", vm.Position);
        Assert.Equal(2, vm.RequestHistory.Count(h => h.Kind == "completed"));
        Assert.DoesNotContain(vm.RequestHistory, h => h.Kind == "cancelled");

        // An idle session is not active: browsing returns to the raw preview of the selection, exactly as before.
        vm.SelectedAnimationIndex = Index(vm, "Layers"); await vm.SelectionTask;
        Assert.False(Presenting(vm)); Assert.Contains("Layers", vm.Position); Assert.StartsWith("Partial sequential preview", vm.Features); // choosing a frame switched the raw preview to sequential
    }

    [UiFact] public async Task StopAndCharacterReplacementStillEndTheSession()
    {
        using var vm = await Open(editable: false);
        await Request(vm, "Sounds"); await Run(vm, 50);
        vm.SelectedAnimationIndex = Index(vm, "Rest"); await vm.SelectionTask; Assert.True(Presenting(vm));
        vm.StopCommand.Execute(null);
        Assert.False(Presenting(vm)); Assert.Contains("cancelled", vm.RequestStatusText); Assert.Contains("Rest", vm.Position); // raw preview of the selection

        await Request(vm, "Sounds"); await Run(vm, 120); Assert.True(Presenting(vm));
        await vm.OpenProjectAsync(project); await vm.SelectionTask;
        Assert.False(Presenting(vm)); Assert.Contains("cancelled", vm.RequestStatusText);
    }

    [UiFact] public async Task ProjectEditsDuringPlaybackEndTheSessionBecauseTheyInvalidateItsResources()
    {
        using var vm = await Open(editable: true);
        // Duration edit (timing path).
        await Request(vm, "Sounds"); await Run(vm, 50); Assert.True(Presenting(vm));
        vm.SelectedAnimationIndex = Index(vm, "Layers"); await vm.SelectionTask; Assert.True(Presenting(vm));
        vm.DurationTicksText = "7"; vm.ApplyDurationCommand.Execute(null); await Settle(vm);
        Assert.False(Presenting(vm)); Assert.Contains("cancelled", vm.RequestStatusText);
        Assert.Equal(7, vm.FrameRows[vm.SelectedFrameIndex].Ticks);
        // Undo (history path) also ends a session started afterwards.
        await Request(vm, "Sounds"); await Run(vm, time + 50); Assert.True(Presenting(vm));
        vm.UndoCommand.Execute(null); await vm.EditorTask; await vm.SelectionTask; await Settle(vm);
        Assert.False(Presenting(vm));
        // A structural edit (renaming the selected animation) ends it too.
        await Request(vm, "Sounds"); await Run(vm, time + 50); Assert.True(Presenting(vm));
        Assert.True(await vm.RenameAnimationAsync("Renamed")); Assert.False(Presenting(vm));
    }

    /// <summary>The Branch &amp; Exit panel explains the shared CharacterRuntime rule for a first branch of 0 %, and the branching
    /// preview follows it.</summary>
    [UiFact] public async Task BranchPanelAndBranchingPreviewFollowTheRuntimeFirstWeightRule()
    {
        using var vm = await Open(editable: false);
        vm.SelectedAnimationIndex = Index(vm, "Branchy"); await vm.SelectionTask; // frame 1: (→3, 0 %), (→2, 40 %)
        vm.SelectedFrameIndex = 0;
        Assert.Equal("Never branches: the first branch is 0% (CharacterRuntime rule)", vm.SelectedFrameBranchRemainderText);
        var link = Assert.Single(vm.SelectedFrameBranchLinks); Assert.Equal("40% → Frame 2", link.Text);
        Assert.Contains("never branches", link.ToolTip); Assert.Contains("not verified Microsoft Agent behavior", link.ToolTip);
        vm.SelectedFrameIndex = 1; // (→1, 50 %), (→3, 25 %)
        Assert.Equal("25% continues in order", vm.SelectedFrameBranchRemainderText);
        Assert.All(vm.SelectedFrameBranchLinks, l => Assert.Contains("of the time playback jumps", l.ToolTip));

        vm.SemanticPreview = true; await vm.SelectionTask; vm.PlayCommand.Execute(null);
        time = 45; vm.Tick(); // frame 1 lasts 40 ms and draws no sample; it continues in order to frame 2
        Assert.Contains("Frame 2 / 4", vm.Position);
    }

    [UiFact] public async Task SoundAndMouthPosesContinueAcrossSelectionChanges()
    {
        var sink = new Sink(); using var vm = await Open(editable: false, sink);
        vm.SoundEnabled = true; await Settle(vm);
        await Request(vm, "Sounds"); await Run(vm, 20);
        Assert.Equal(1, sink.Plays); int stops = sink.Stops;
        vm.SelectedAnimationIndex = Index(vm, "Hold"); await vm.SelectionTask;
        Assert.Equal(stops, sink.Stops); // selection does not stop the running effect
        await Run(vm, 450); Assert.True(sink.Plays >= 3, $"later cues keep playing ({sink.Plays})");

        await Request(vm, "Rest", interrupt: true); await Run(vm, time + 10);
        await vm.LoadVisemeEventsAsync([new(time, MouthShape.Wide1)]); vm.Tick();
        Assert.Equal(MouthShape.Wide1, vm.ActiveMouthShape); var mouth = vm.CurrentImage;
        vm.SelectedAnimationIndex = Index(vm, "Layers"); await vm.SelectionTask; vm.Tick();
        Assert.Equal(MouthShape.Wide1, vm.ActiveMouthShape); Assert.Same(mouth, vm.CurrentImage);
    }
}
