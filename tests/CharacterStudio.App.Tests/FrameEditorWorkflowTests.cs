using System.IO;
using System.Text.Json;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

// The redesigned Frame Editor workflows: header, add-layer-with-image, sound assign/clear/preview, the branch list and mouth shape buttons.
public sealed class FrameEditorWorkflowTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-frame-editor-" + Guid.NewGuid().ToString("N"));
    sealed class Sink : IAudioSink
    {
        public int Plays;
        public void Play(WaveAudio clip, double offsetMs) => Plays++;
        public void Stop() { }
        public void Dispose() { }
    }
    static byte[] Wave()
    {
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream);
        byte[] data = new byte[800];
        w.Write("RIFF"u8.ToArray()); w.Write(36 + data.Length); w.Write("WAVE"u8.ToArray()); w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(8000); w.Write(8000); w.Write((short)1); w.Write((short)8); w.Write("data"u8.ToArray()); w.Write(data.Length); w.Write(data);
        return stream.ToArray();
    }

    public FrameEditorWorkflowTests()
    {
        Directory.CreateDirectory(root);
        ProjectBlob Blob(string path, byte[] bytes) { File.WriteAllBytes(Path.Combine(root, path), bytes); return new() { Path = path, Bytes = bytes.Length, Sha256 = ProjectStore.Hash(bytes) }; }
        var model = new CharacterProject
        {
            SourceSha256 = new string('0', 64), SourceBytes = 96,
            Metadata = new() { Major = 2, Minor = 1, Width = 2, Height = 1, TransparentIndex = 0, Palette = [0, 0x00ff0000] },
            Animations =
            [
                new() { Name = "Speak", StoredName = "SPEAK", ReturnType = 2, Frames =
                [
                    new() { DurationTicks = 10, ExitFrame = -2, Layers = [new() { ImageId = "image" }, new() { ImageId = "second", X = 1 }] },
                    new() { DurationTicks = 10, ExitFrame = -2 },
                    new() { DurationTicks = 10, ExitFrame = -2, SoundId = "sound", Layers = [new() { ImageId = "image" }], MouthRecords = [(byte)MouthShape.Closed, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0] },
                ] },
            ]
        };
        byte[] original = [1, 2, 0, 1, 0, 0, 4, 0, 0, 0, 1, 0, 0, 0];
        model.Images.Add(new() { Id = "image", Width = 2, Height = 1, Original = Blob("original.bin", original), Indices = Blob("indices.bin", [1, 0, 0, 0]) });
        model.Images.Add(new() { Id = "second", Width = 2, Height = 1, Original = Blob("original2.bin", original), Indices = Blob("indices2.bin", [1, 1, 0, 0]) });
        model.Sounds.Add(new() { Id = "sound", Checksum = 1, Original = Blob("sound.bin", Wave()) });
        File.WriteAllBytes(Path.Combine(root, ProjectStore.ManifestName), JsonSerializer.SerializeToUtf8Bytes(model, ProjectStore.Json));
    }
    public void Dispose() => Directory.Delete(root, true);

    async Task<(MainWindowViewModel Vm, Sink Sink)> Open()
    {
        var sink = new Sink(); double time = 0;
        var vm = new MainWindowViewModel(milliseconds: () => time, audioSink: sink); await vm.OpenProjectAsync(root);
        vm.SelectedAnimationIndex = 0; await vm.SelectionTask; return (vm, sink);
    }

    [UiFact] public async Task HeaderNamesTheFrameAndAddingALayerKeepsTheSelectedLayersImage()
    {
        var (vm, _) = await Open(); using var _vm = vm;
        Assert.Equal("Frame 1 of 3", vm.FrameHeaderText); Assert.Equal("10", vm.DurationTicksText);
        vm.SelectedLayerIndex = 0; Assert.Equal("image", vm.LayerImageId);
        Assert.True(vm.CanAddLayer); Assert.True(vm.AddLayerWithImage("second")); await vm.EditorTask;
        // Gate L: layer 0 is drawn in front natively, so a new layer is inserted first and selected.
        Assert.Equal(new[] { "second", "image", "second" }, vm.LayerRows.Select(r => r.ImageId));
        Assert.Equal(0, vm.SelectedLayerIndex); Assert.False(vm.HasPendingLayerEdit);
        vm.UndoCommand.Execute(null); await vm.EditorTask; Assert.Equal(2, vm.LayerRows.Length);
        // An empty frame offers Add layer only; nothing to place or replace.
        vm.SelectedFrameIndex = 1; Assert.Empty(vm.LayerRows); Assert.False(vm.HasSelectedLayer); Assert.True(vm.CanAddLayer);
        Assert.False(vm.AddLayerWithImage("missing"));
        Assert.True(vm.AddLayerWithImage("image")); await vm.EditorTask; Assert.Equal("image", Assert.Single(vm.LayerRows).ImageId);
    }

    [UiFact] public async Task SoundAppliesWhenChosenCanBeClearedAndPreviewed()
    {
        var (vm, sink) = await Open(); using var _vm = vm;
        Assert.False(vm.HasFrameSound); Assert.False(vm.PreviewFrameSoundCommand.CanExecute(null)); Assert.False(vm.ClearFrameSoundCommand.CanExecute(null));
        vm.FrameSoundChoice = vm.FrameSoundChoices.Single(s => s.Id == "sound"); await vm.EditorTask;
        Assert.True(vm.IsDirty); Assert.False(vm.HasPendingControlEdit); Assert.Equal("sound", vm.SoundSectionSummary);
        Assert.Equal(0, vm.FrameRows[0].Markers.HasSound ? 0 : 1);
        vm.PreviewFrameSoundCommand.Execute(null); await vm.PreviewAudioTask; Assert.Equal(1, sink.Plays); Assert.Contains("Playing sound", vm.SoundStatusText);
        vm.ClearFrameSoundCommand.Execute(null); await vm.EditorTask; Assert.False(vm.HasFrameSound); Assert.False(vm.FrameRows[0].Markers.HasSound);
        vm.UndoCommand.Execute(null); await vm.EditorTask; Assert.True(vm.HasFrameSound);

        // With unapplied transition changes the sound waits and is applied together with them.
        vm.ControlExitTarget = 2; Assert.True(vm.HasPendingTransitionEdit);
        vm.FrameSoundChoice = vm.FrameSoundChoices.Single(s => s.Id == null && s.Sentinel == -1);
        Assert.True(vm.SoundWaitsForTransitions); Assert.True(vm.HasPendingControlEdit); vm.ApplyFrameControlsCommand.Execute(null); await vm.EditorTask;
        Assert.False(vm.HasFrameSound); Assert.Equal(2, vm.ControlExitTarget); Assert.False(vm.HasPendingControlEdit);
    }

    [UiFact] public async Task BranchListAddsRemovesInOrderAndKeepsAcsLimits()
    {
        var (vm, _) = await Open(); using var _vm = vm;
        Assert.False(vm.HasConfiguredBranches); Assert.Equal("Playback continues to frame 2.", vm.ContinuationText);
        vm.AddBranchCommand.Execute(null);
        Assert.True(vm.BranchDrafts[0].Enabled); Assert.Equal(1, vm.BranchDrafts[0].Target); Assert.Equal("50", vm.BranchDrafts[0].Probability);
        Assert.Equal("The remaining 50% continues to frame 2.", vm.ContinuationText);
        vm.AddBranchCommand.Execute(null); Assert.Equal("50", vm.BranchDrafts[1].Probability); vm.BranchDrafts[1].Target = 2;
        Assert.Contains("nothing continues", vm.ContinuationText);
        vm.AddBranchCommand.Execute(null); Assert.Equal("0", vm.BranchDrafts[2].Probability);
        Assert.False(vm.AddBranchCommand.CanExecute(null)); Assert.Contains("at most three", vm.AddBranchHint);
        vm.BranchDrafts[2].Probability = "1"; Assert.Contains("100 percent", vm.FrameControlError); Assert.False(vm.ApplyFrameControlsCommand.CanExecute(null));
        // Removing the first branch moves the later ones up, keeping their order.
        vm.BranchDrafts[0].RemoveCommand!.Execute(null);
        Assert.Equal(new[] { true, true, false }, vm.BranchDrafts.Select(b => b.Enabled));
        Assert.Equal(2, vm.BranchDrafts[0].Target); Assert.Equal("50", vm.BranchDrafts[0].Probability); Assert.Equal("1", vm.BranchDrafts[1].Probability);
        vm.ApplyFrameControlsCommand.Execute(null); await vm.EditorTask;
        Assert.Equal("2 branches", vm.TransitionsSummary); Assert.True(vm.FrameRows[0].Markers.HasBranch);
        vm.RevertControlDraftsCommand.Execute(null); Assert.False(vm.HasPendingControlEdit);
        vm.UndoCommand.Execute(null); await vm.EditorTask; Assert.False(vm.HasConfiguredBranches); Assert.Equal("", vm.TransitionsSummary);
    }

    [UiFact] public async Task MouthShapeButtonsShowDefinedShapesAndEditTheSelectedOne()
    {
        var (vm, _) = await Open(); using var _vm = vm;
        // Gate L: a two-layer frame is editable too (overlays compose in native layer order).
        Assert.False(vm.MouthOverlaysReadOnly); Assert.True(vm.CanEditMouthOverlays);
        vm.SelectedFrameIndex = 2;
        Assert.False(vm.MouthOverlaysReadOnly); Assert.Equal(1, vm.DefinedMouthShapeCount);
        Assert.True(vm.MouthShapeOptions.Single(o => o.Shape == MouthShape.Closed).Defined);
        vm.MouthEditorShape = MouthShape.Wide1;
        Assert.True(vm.MouthShapeOptions.Single(o => o.Shape == MouthShape.Wide1).Selected); Assert.False(vm.MouthRecordExists);
        Assert.False(vm.PreviewMouthShapeCommand.CanExecute(null)); Assert.Contains("Add a Wide1 overlay", vm.PreviewMouthHint);
        vm.MouthEditorX = "1"; vm.ApplyMouthEditorCommand.Execute(null); await vm.EditorTask;
        Assert.Equal(2, vm.DefinedMouthShapeCount); Assert.True(vm.MouthRecordExists);
        Assert.True(vm.PreviewMouthShapeCommand.CanExecute(null)); vm.PreviewMouthShapeCommand.Execute(null); await vm.MouthTask; vm.Tick();
        Assert.Equal(MouthShape.Wide1, vm.ActiveMouthShape);
        vm.MouthEditorX = "x"; Assert.NotEmpty(vm.MouthDraftError); vm.RevertMouthEditorCommand.Execute(null); Assert.Equal("1", vm.MouthEditorX);
        vm.RemoveMouthEditorCommand.Execute(null); await vm.EditorTask; Assert.Equal(1, vm.DefinedMouthShapeCount);
        vm.UndoCommand.Execute(null); await vm.EditorTask; Assert.Equal(2, vm.DefinedMouthShapeCount);

        // Save and reopen keep the edits.
        string saved = Path.Combine(root, "saved"); Assert.True(await vm.SaveAsAsync(saved));
        var reopened = ProjectDocument.Open(saved).Model.Animations[0].Frames[2];
        Assert.Equal(new[] { (byte)MouthShape.Closed, (byte)MouthShape.Wide1 }, MouthOverlayRecords.Read(reopened.MouthRecords).Select(r => r.Type).Order());
    }
}
