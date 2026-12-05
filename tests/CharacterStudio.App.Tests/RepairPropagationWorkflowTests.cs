using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.App.Tests;

/// <summary>In the Edit workspace: capture of several Restore Brush strokes, copy, paste to the next frame with conflict detection,
/// Repeat Last Edit, propagation through the bulk review as one Undo step, and safety rules (document scope, previews never commit).</summary>
public sealed class RepairPropagationWorkflowTests
{
    static readonly string[] Good = ["..55..", ".5115.", "511115", "511115"];
    static readonly string[] Defect = ["..55..", ".5335.", "511135", "511115"];
    static readonly string[] Edited = ["..55..", ".5325.", "511135", "511115"];   // (6,3) intentionally green: a conflict

    static RepairProject Project() => new(12, 8, [(Good, 3, 2), (Defect, 3, 2), (Defect, 3, 2), (Edited, 3, 2), (Defect, 3, 2), (Good, 3, 2)], [(Defect, 3, 2)]);

    static async Task<CharacterEditorViewModel> Open(RepairProject p)
    {
        var vm = new CharacterEditorViewModel(); await vm.OpenProjectAsync(p.Directory); await vm.SelectionTask;
        vm.EditMode = true; vm.EditTab = EditTab.Repair; vm.SetReferenceFrame(0, 0); return vm;
    }

    static async Task Stroke(CharacterEditorViewModel vm, int x0, int y0, int x1, int y1)
    {
        Assert.True(vm.BeginCanvasGesture(x0, y0)); vm.UpdateCanvasGesture(x1, y1); vm.EndCanvasGesture(x1, y1); await vm.EditorTask;
    }

    static string Canvas(CharacterEditorViewModel vm, int a, int f) => RepairProject.Canvas(vm.FrameCanvasOf(a, f)!.Raster);

    [UiFact] public async Task CapturedRestoreStrokesArePastedToTheNextFrameWithConflictsAndOneUndoStepEach()
    {
        using var p = Project(); using var vm = await Open(p);
        vm.SelectedFrameIndex = 1; vm.CanvasTool = CanvasTool.RestoreBrush; vm.BrushSize = 1;
        Assert.True(vm.ToggleCaptureCommand.CanExecute(null)); vm.ToggleCaptureCommand.Execute(null); Assert.True(vm.IsCapturingRepair);
        await Stroke(vm, 5, 3, 6, 3); await Stroke(vm, 7, 4, 7, 4);
        Assert.Equal(Canvas(vm, 0, 0), Canvas(vm, 0, 1)); Assert.Contains("2 operation", vm.CaptureText);
        vm.ToggleCaptureCommand.Execute(null); Assert.False(vm.IsCapturingRepair);
        var copied = vm.CopiedRepair!; Assert.Equal(3, copied.Changes.ChangedCount); Assert.Equal(2, copied.Operations.Count); Assert.False(copied.CanReplay);
        Assert.Contains("frame 2", vm.CopiedRepairText); Assert.Contains("2 operations", vm.CopiedRepairText);
        // Paste to the next frame: a preview (nothing committed), then Apply as one Undo step.
        string before = Canvas(vm, 0, 2);
        await vm.PasteRepairToAsync(1); Assert.Equal(2, vm.SelectedFrameIndex); Assert.True(vm.IsRepairPreviewActive); Assert.Equal(before, Canvas(vm, 0, 2));
        Assert.Equal(PatchTargetState.Compatible, vm.PatchPreview!.State); Assert.True(vm.HasHighlightOverlay);
        Assert.True(await vm.ApplyRepairPreviewAsync()); Assert.Equal(Canvas(vm, 0, 0), Canvas(vm, 0, 2)); Assert.False(vm.HasHighlightOverlay);
        Assert.Equal((0, 0), vm.ResolveReference()); // the locked reference stays
        // Next frame (3) has an intentional change: conservative paste leaves it, reports 1 conflict and highlights it.
        var conflict = await vm.PasteRepairToAsync(1);
        Assert.Equal(PatchTargetState.PartlyConflicting, conflict!.State); Assert.Equal(1, conflict.Classification!.Conflicts); Assert.True(vm.HasHighlightOverlay);
        Assert.True(await vm.ApplyRepairPreviewAsync()); Assert.Equal(2, vm.FrameCanvasOf(0, 3)!.Raster.IndexAt(3 * 12 + 6));
        // Each paste is its own Undo step.
        vm.UndoCommand.Execute(null); await vm.EditorTask; Assert.Equal(3, vm.FrameCanvasOf(0, 3)!.Raster.IndexAt(3 * 12 + 5));
        Assert.Equal(Canvas(vm, 0, 0), Canvas(vm, 0, 2));
    }

    [UiFact] public async Task RepeatLastEditRepeatsAPencilStrokeAndPreviewsNeverCommit()
    {
        using var p = Project(); using var vm = await Open(p);
        vm.EditTab = EditTab.Tools; vm.SelectedFrameIndex = 1; vm.SelectedLayerIndex = 0; vm.CanvasTool = CanvasTool.Pencil; vm.ActivePaletteIndex = 6;
        await Stroke(vm, 4, 2, 4, 2); Assert.Equal(6, vm.FrameCanvasOf(0, 1)!.Raster.IndexAt(2 * 12 + 4)); Assert.Contains("Pencil", vm.LastEditText); Assert.True(vm.LastEdit!.CanReplay); // a single pencil stroke can be replayed
        vm.SelectedFrameIndex = 2; Assert.True(vm.RepeatLastEditCommand.CanExecute(null), $"CanRepair {vm.CanRepair} last {vm.LastEdit != null} author {vm.CanAuthorFrames} activity {vm.ActivityText}");
        var repeat = vm.RepeatLastEdit()!; Assert.True(repeat.IsApplicable); Assert.True(vm.IsRepairPreviewActive); Assert.False(vm.FrameCanvasOf(0, 2)!.Raster.IndexAt(2 * 12 + 4) == 6);
        // Navigating away discards the preview; nothing was applied.
        vm.SelectedFrameIndex = 4; Assert.False(vm.IsRepairPreviewActive); Assert.NotEqual(6, vm.FrameCanvasOf(0, 2)!.Raster.IndexAt(2 * 12 + 4));
        vm.SelectedFrameIndex = 2; vm.RepeatLastEdit(); Assert.True(await vm.ApplyRepairPreviewAsync()); Assert.Equal(6, vm.FrameCanvasOf(0, 2)!.Raster.IndexAt(2 * 12 + 4));
        // The repeated edit is now the last edit: it transfers resulting pixels and has no single operation to replay.
        Assert.False(vm.LastEdit!.CanReplay); Assert.Contains("Repeat last edit", vm.LastEditText);
        vm.UndoCommand.Execute(null); await vm.EditorTask; Assert.NotEqual(6, vm.FrameCanvasOf(0, 2)!.Raster.IndexAt(2 * 12 + 4));
    }

    [UiFact] public async Task PropagationReviewsEveryTargetAndAppliesTheConfirmedFramesAsOneUndoStep()
    {
        using var p = Project(); using var vm = await Open(p);
        vm.SelectedFrameIndex = 1; vm.SelectRectangle(5, 3, 3, 2); Assert.NotNull(vm.ProposeRegionRepair()); Assert.True(await vm.ApplyRepairPreviewAsync());
        Assert.NotNull(vm.CopyRepair()); vm.ClearSelectionCommand.Execute(null);
        (BulkReview Review, IReadOnlyList<BulkRepairRow> Rows)? shown = null; vm.BulkReviewRequested += (r, rows) => shown = (r, rows);
        vm.RepairScope = RepairScope.Character; vm.SetAnimationScope([0, 1]);
        Assert.True(vm.PropagateRepairCommand.CanExecute(null)); vm.PropagateRepairCommand.Execute(null);
        var (review, targets) = shown!.Value;
        Assert.Contains("compatible", review.Header); Assert.Contains("Other animation", targets.Single(r => r.Animation == 1).Warning);
        string Status(int a, int f) => targets.Single(r => r.Animation == a && r.Frame == f).Status;
        Assert.Equal("Already repaired", Status(0, 5)); Assert.Equal("Compatible", Status(0, 2)); Assert.Equal("Compatible, some conflicts", Status(0, 3)); Assert.Equal("Source frame", Status(0, 1));
        // Frames of the other animation are never preselected; the user includes it explicitly.
        Assert.False(targets.Single(r => r.Animation == 1).Include); targets.Single(r => r.Animation == 1).Include = true;
        string untouched = Canvas(vm, 0, 5);
        Assert.True(await review.Apply(targets));
        foreach (int f in new[] { 2, 4 }) Assert.Equal(Canvas(vm, 0, 0), Canvas(vm, 0, f));
        Assert.Equal(Canvas(vm, 0, 0), Canvas(vm, 1, 0)); Assert.Equal(2, vm.FrameCanvasOf(0, 3)!.Raster.IndexAt(3 * 12 + 6)); Assert.Equal(untouched, Canvas(vm, 0, 5));
        vm.UndoCommand.Execute(null); await vm.EditorTask; // ONE step undoes every propagated frame
        Assert.NotEqual(Canvas(vm, 0, 0), Canvas(vm, 0, 2)); Assert.NotEqual(Canvas(vm, 0, 0), Canvas(vm, 1, 0)); Assert.Equal(Canvas(vm, 0, 0), Canvas(vm, 0, 1));
        vm.RedoCommand.Execute(null); await vm.EditorTask; Assert.Equal(Canvas(vm, 0, 0), Canvas(vm, 1, 0));
        // A stale review is refused: the project changes (Redo) after the review was prepared.
        vm.UndoCommand.Execute(null); await vm.EditorTask; vm.PropagateRepairCommand.Execute(null); var stale = shown!.Value; Assert.Contains(stale.Rows, r => r.Include);
        vm.RedoCommand.Execute(null); await vm.EditorTask;
        Assert.False(await stale.Review.Apply(stale.Rows)); Assert.Contains("changed after the review", vm.ActivityText);
    }

    [UiFact] public async Task TheCopiedRepairBelongsToItsDocument()
    {
        using var p = Project(); using var vm = await Open(p);
        vm.SelectedFrameIndex = 1; vm.SelectRectangle(5, 3, 3, 2); vm.ProposeRegionRepair(); await vm.ApplyRepairPreviewAsync(); vm.CopyRepair();
        Assert.True(vm.HasCopiedRepair);
        vm.UnsavedChangesPrompt = () => Task.FromResult(UnsavedChoice.Discard);
        using var other = Project(); await vm.OpenProjectAsync(other.Directory); await vm.SelectionTask;
        Assert.False(vm.HasCopiedRepair); Assert.Null(vm.LastEdit); Assert.False(vm.PasteRepairCommand.CanExecute(null));
    }
}
