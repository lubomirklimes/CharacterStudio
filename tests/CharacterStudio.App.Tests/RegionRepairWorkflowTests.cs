using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.App.Tests;

public sealed class RegionRepairWorkflowTests
{
    static readonly string[] Good = ["..55..", ".5115.", "511115", "511115"];
    static readonly string[] Neck = ["..55..", ".5135.", "511335", "511115"];   // wrong outline pixels at canvas (5,3), (5,4), (6,4)
    static readonly string[] Spur = ["..555.", ".5115.", "511115", "511115"];   // an unwanted opaque protrusion at canvas (6,2)

    static RepairProject Project(Action<ProjectDocument, ProjectEditHistory>? customize = null) =>
        new(12, 8, [(Good, 2, 2), (Neck, 2, 2), (Spur, 2, 2), (Good, 2, 2)], null, customize);

    static async Task<CharacterEditorViewModel> Open(RepairProject p)
    {
        var vm = new CharacterEditorViewModel(); await vm.OpenProjectAsync(p.Directory); await vm.SelectionTask;
        vm.CompareMode = true; vm.SetReferenceFrame(0, 0); return vm;
    }

    [UiFact] public async Task CopyRegionPreviewsExactlyThenAppliesAsOneUndoStep()
    {
        using var p = Project(); using var vm = await Open(p);
        vm.SelectedFrameIndex = 1; vm.SelectRectangle(4, 3, 4, 2); vm.CompareView = CompareView.PixelDifference;
        Assert.Equal(3, vm.LastComparison!.Different);
        Assert.True(vm.CopyRegionCommand.CanExecute(null)); var proposal = vm.ProposeRegionRepair()!;
        Assert.Equal(3, proposal.ChangedPixels); Assert.True(vm.IsRepairPreviewActive); Assert.False(vm.IsDirty);
        Assert.Equal(3, vm.LastComparison!.Different); // "Changes": proposal against the current frame
        vm.RepairShowsChanges = false; Assert.True(vm.LastComparison!.Identical); // "Remaining": nothing left against the reference
        var before = vm.FrameCanvasOf(0, 1)!.Raster.CopyIndices();
        Assert.True(await vm.ApplyRepairPreviewAsync()); Assert.False(vm.IsRepairPreviewActive); Assert.True(vm.IsDirty);
        Assert.Equal(vm.FrameCanvasOf(0, 0)!.Raster.CopyIndices(), vm.FrameCanvasOf(0, 1)!.Raster.CopyIndices());
        Assert.True(vm.HasSelection); Assert.Equal((0, 0), vm.ResolveReference()); // selection and reference persist
        vm.UndoCommand.Execute(null); await vm.EditorTask; Assert.Equal(before, vm.FrameCanvasOf(0, 1)!.Raster.CopyIndices());
        vm.RedoCommand.Execute(null); await vm.EditorTask; Assert.Equal(vm.FrameCanvasOf(0, 0)!.Raster.CopyIndices(), vm.FrameCanvasOf(0, 1)!.Raster.CopyIndices());
    }

    [UiFact] public async Task OpaqueOnlyKeepsProtrusionsAndCancelLeavesTheProjectUnchanged()
    {
        using var p = Project(); using var vm = await Open(p);
        vm.SelectedFrameIndex = 2; vm.SelectRectangle(5, 1, 3, 3);
        vm.RepairMode = RepairCopyMode.OpaqueOnly; Assert.False(vm.ProposeRegionRepair()!.IsApplicable); // only a transparent pixel would fix it
        vm.RepairMode = RepairCopyMode.AllPixels; Assert.Equal(1, vm.RepairPreview!.ChangedPixels); // settings recompute the preview
        vm.CancelRepairCommand.Execute(null); Assert.False(vm.IsRepairPreviewActive); Assert.False(vm.IsDirty);
        // Navigating away also discards a preview.
        vm.ProposeRegionRepair(); vm.SelectedFrameIndex = 3; Assert.False(vm.IsRepairPreviewActive);
    }

    [UiFact] public async Task RestoreBrushStrokeIsOneUndoStepAndRespectsTheSelection()
    {
        using var p = Project(); using var vm = await Open(p);
        vm.SelectedFrameIndex = 1; vm.CanvasTool = CanvasTool.RestoreBrush; vm.BrushSize = 1;
        vm.SelectRectangle(5, 3, 1, 2); // only column 5 may change
        Assert.True(vm.BeginCanvasGesture(5, 3)); vm.UpdateCanvasGesture(5, 4); vm.UpdateCanvasGesture(6, 4); Assert.NotNull(vm.StrokePreview);
        vm.EndCanvasGesture(6, 4); await vm.EditorTask; Assert.Null(vm.StrokePreview);
        var after = vm.FrameCanvasOf(0, 1)!.Raster;
        Assert.Equal(1, after.IndexAt(3 * 12 + 5)); Assert.Equal(1, after.IndexAt(4 * 12 + 5)); Assert.Equal(3, after.IndexAt(4 * 12 + 6)); // outside the selection
        vm.UndoCommand.Execute(null); await vm.EditorTask; Assert.Equal(3, vm.FrameCanvasOf(0, 1)!.Raster.IndexAt(3 * 12 + 5));
        Assert.False(vm.IsDirty);
    }

    [UiFact] public async Task CloneBrushUsesTheSourceOffsetFromTheCurrentFrame()
    {
        using var p = Project(); using var vm = await Open(p);
        vm.SelectedFrameIndex = 1; vm.CanvasTool = CanvasTool.CloneBrush; vm.BrushSize = 1;
        Assert.False(vm.BeginCanvasGesture(6, 4)); Assert.Contains("clone source", vm.ActivityText, StringComparison.OrdinalIgnoreCase);
        Assert.False(vm.BeginCanvasGesture(4, 4, subtract: true)); Assert.Equal((4, 4), vm.CloneSource); // Alt+click sets the source
        Assert.True(vm.BeginCanvasGesture(6, 4)); vm.EndCanvasGesture(6, 4); await vm.EditorTask; // (6,4) takes (4,4)
        Assert.Equal(1, vm.FrameCanvasOf(0, 1)!.Raster.IndexAt(4 * 12 + 6));
        Assert.True(vm.BeginCanvasGesture(5, 4)); vm.EndCanvasGesture(5, 4); await vm.EditorTask; // the same offset: (5,4) takes (3,4)
        Assert.Equal(1, vm.FrameCanvasOf(0, 1)!.Raster.IndexAt(4 * 12 + 5));
    }

    [UiFact] public async Task RepairSurvivesSaveReopenAndLeavesOtherFramesUntouched()
    {
        using var p = Project(); using var vm = await Open(p);
        vm.SelectedFrameIndex = 1; vm.SelectRectangle(2, 2, 6, 4); vm.ProposeRegionRepair();
        Assert.Contains("layer 1", vm.RepairInfo);
        Assert.True(await vm.ApplyRepairPreviewAsync()); Assert.True(await vm.SaveAsync());
        var reopened = ProjectDocument.Open(p.Directory); var renderer = new ProjectCanvasRenderer(reopened);
        Assert.Equal(renderer.Render(0, 0).Raster.CopyIndices(), renderer.Render(0, 1).Raster.CopyIndices());
        Assert.NotEqual(renderer.Render(0, 0).Raster.CopyIndices(), renderer.Render(0, 2).Raster.CopyIndices()); // other frames untouched
    }
}
