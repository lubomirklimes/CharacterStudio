using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.App.Tests;

/// <summary>Unified editing workspace: Preview | Edit, the task tabs, the tool activation policy, shared state, unapplied previews and
/// the integrated Transform tab with direct manipulation.</summary>
public sealed class EditingWorkspaceTests
{
    static readonly string[] Body = ["5555", "5115", "5555"];
    static RepairProject Project() => new(20, 14, [(Body, 3, 6), (Body, 4, 6), (Body, 5, 6)], [(Body, 8, 9)]);

    static async Task<CharacterEditorViewModel> Open(RepairProject p)
    {
        var vm = new CharacterEditorViewModel(); await vm.OpenProjectAsync(p.Directory); await vm.SelectionTask; return vm;
    }

    [UiFact] public async Task TabsKeepSharedStateAndEachTabRestoresItsOwnTool()
    {
        using var p = Project(); using var vm = await Open(p);
        Assert.True(vm.IsPreviewMode); Assert.Null(vm.CompareImage);
        vm.EditMode = true; Assert.Equal(EditTab.Tools, vm.EditTab); Assert.Equal(CanvasTool.MoveLayer, vm.CanvasTool); Assert.True(vm.CanDirectEdit); Assert.False(vm.CanvasCapturesInput);
        vm.EditTab = EditTab.Compare; Assert.Equal(CanvasTool.Rectangle, vm.CanvasTool); Assert.False(vm.CanDirectEdit); Assert.True(vm.CanvasCapturesInput);
        vm.SetReferenceFrame(0, 0); vm.SelectRectangle(1, 2, 6, 5); vm.Zoom = 4; vm.CompareView = CompareView.PixelDifference; vm.OnionOpacity = 30; vm.DifferenceTolerance = 3;
        vm.EditTab = EditTab.Tools; Assert.Equal(CanvasTool.MoveLayer, vm.CanvasTool);
        vm.CanvasTool = CanvasTool.Brush; vm.BrushSize = 17; vm.BrushShape = BrushShape.Square; vm.ActivePaletteIndex = 4;
        foreach (var tab in new[] { EditTab.Repair, EditTab.Transform, EditTab.Compare, EditTab.Tools })
        {
            vm.EditTab = tab;
            // Nothing shared is cleared by a tab switch.
            Assert.Equal((0, 0), vm.ResolveReference()); Assert.True(vm.ReferenceLocked); Assert.Equal("6×5 at 1,2 · 30 px", vm.SelectionText);
            Assert.Equal(4, vm.Zoom); Assert.Equal(CompareView.PixelDifference, vm.CompareView); Assert.Equal(30, vm.OnionOpacity); Assert.Equal(3, vm.DifferenceTolerance);
            Assert.Equal(17, vm.BrushSize); Assert.Equal(BrushShape.Square, vm.BrushShape); Assert.Equal(4, vm.ActivePaletteIndex);
        }
        Assert.Equal(CanvasTool.Brush, vm.CanvasTool); // the Tools tab remembered its tool
        vm.EditTab = EditTab.Transform; Assert.Equal(CanvasTool.TransformHandles, vm.CanvasTool); Assert.True(vm.IsTransformActive);
        // Choosing a tool of another tab opens that tab; the selection tools exist in Tools, Compare and Repair.
        vm.CanvasTool = CanvasTool.RestoreBrush; Assert.Equal(EditTab.Repair, vm.EditTab); Assert.False(vm.IsTransformActive);
        vm.CanvasTool = CanvasTool.Pencil; Assert.Equal(EditTab.Tools, vm.EditTab);
        vm.CanvasTool = CanvasTool.Rectangle; Assert.Equal(EditTab.Tools, vm.EditTab);
        vm.EditMode = false; Assert.True(vm.IsPreviewMode); Assert.False(vm.IsCompareVisible);
        vm.EditMode = true; Assert.Equal(EditTab.Tools, vm.EditTab); Assert.Equal(CanvasTool.Rectangle, vm.CanvasTool);
        Assert.False(vm.IsDirty);
    }

    [UiFact] public async Task DraggingInAnotherTabNeverPaintsMovesOrTransforms()
    {
        using var p = Project(); using var vm = await Open(p); vm.EditMode = true;
        var before = vm.FrameCanvasOf(0, 0)!.Raster.CopyIndices();
        // Compare: the rectangle selection; a drag selects, it does not move a layer or paint.
        vm.EditTab = EditTab.Compare; Assert.True(vm.BeginCanvasPointer(2.5, 2.5, false, false, 1)); vm.UpdateCanvasPointer(9.5, 8.5); vm.EndCanvasPointer(9.5, 8.5);
        Assert.Equal("8×7 at 2,2 · 56 px", vm.SelectionText);
        // Transform: dragging outside the transformed bounds does nothing; inside it only changes the unapplied preview values.
        vm.EditTab = EditTab.Transform; Assert.False(vm.BeginCanvasPointer(18, 1, false, false, 1));
        Assert.True(vm.BeginCanvasPointer(5, 7, false, false, 1)); vm.UpdateCanvasPointer(6, 7); vm.EndCanvasPointer(6, 7); Assert.Equal(1, vm.TransformOffsetX);
        vm.EditTab = EditTab.Repair; Assert.Equal(CanvasTool.Rectangle, vm.CanvasTool);
        Assert.False(vm.IsDirty); Assert.Equal(before, vm.FrameCanvasOf(0, 0)!.Raster.CopyIndices());
        Assert.Equal((short)3, vm.CanvasRenderer!.Document.Model.Animations[0].Frames[0].Layers[0].X);
    }

    [UiFact] public async Task UnappliedPreviewsAreNeverCommittedByTabOrFrameChanges()
    {
        using var p = Project(); using var vm = await Open(p);
        Assert.True(vm.BeginTransform()); vm.TransformOffsetX = 2; vm.TransformScale = 150;
        vm.EditTab = EditTab.Compare;
        Assert.False(vm.IsTransformActive); Assert.True(vm.HasPendingTransform); Assert.False(vm.IsDirty); Assert.Contains("not applied", vm.ActivityText);
        Assert.Equal((short)3, vm.CanvasRenderer!.Document.Model.Animations[0].Frames[0].Layers[0].X);
        vm.SelectedFrameIndex = 2; vm.EditTab = EditTab.Transform; // resumed, still unapplied
        Assert.True(vm.IsTransformActive); Assert.Equal(2, vm.TransformOffsetX); Assert.Equal(150, vm.TransformScale); Assert.False(vm.IsDirty);
        vm.EditMode = false; Assert.False(vm.IsDirty); vm.EditMode = true; Assert.Equal(EditTab.Transform, vm.EditTab); Assert.Equal(2, vm.TransformOffsetX);
        // Cancel discards it and returns to Compare; Esc resets an unapplied transform.
        vm.CancelTransformCommand.Execute(null); Assert.Equal(EditTab.Compare, vm.EditTab); vm.EditTab = EditTab.Transform; Assert.Equal(0, vm.TransformOffsetX); Assert.Equal(100, vm.TransformScale);
        vm.TransformOffsetY = 3; vm.EscapeTransform(); Assert.Equal(0, vm.TransformOffsetY);
        // A one-frame repair preview is discarded (not applied) when the tab changes.
        vm.EditTab = EditTab.Repair; vm.SetReferenceFrame(0, 0); vm.SelectedFrameIndex = 1; vm.SelectRectangle(3, 6, 5, 3);
        Assert.NotNull(vm.ProposeRegionRepair()); Assert.True(vm.IsRepairPreviewActive);
        vm.EditTab = EditTab.Tools; Assert.False(vm.IsRepairPreviewActive); Assert.False(vm.IsDirty); Assert.Contains("discarded", vm.ActivityText);
    }

    [UiFact] public async Task TransformHandlesWorkInCanvasCoordinatesAndStaySynchronized()
    {
        using var p = Project(); using var vm = await Open(p); vm.Zoom = 8; Assert.True(vm.BeginTransform());
        vm.TransformOrigin = TransformOrigin.CanvasCenter;
        Assert.Equal(new Imaging.BoundsRect(3, 6, 7, 9), vm.TransformedBounds); Assert.Equal((10.0, 7.0), vm.TransformPivot);
        // Move: the drag offset in canvas pixels (the view divides by the zoom) becomes the numeric offset.
        Assert.Equal(TransformHandle.Move, vm.HitTestTransform(5, 7, 0.5));
        Assert.True(vm.BeginCanvasPointer(5, 7, false, false, 0.5)); vm.UpdateCanvasPointer(8.4, 8.6); vm.EndCanvasPointer(8.4, 8.6);
        Assert.Equal((3, 2), (vm.TransformOffsetX, vm.TransformOffsetY)); Assert.Equal(new Imaging.BoundsRect(6, 8, 10, 11), vm.TransformedBounds);
        // Corner: proportional scale about the pivot (13, 9 after the move). Dragging the top-left corner twice as far doubles the scale.
        Assert.Equal(TransformHandle.ScaleTopLeft, vm.HitTestTransform(6.2, 8.1, 0.5));
        Assert.True(vm.BeginCanvasPointer(6, 8, false, false, 0.5)); vm.UpdateCanvasPointer(-1, 7); vm.EndCanvasPointer(-1, 7); Assert.Equal(200, vm.TransformScale);
        vm.TransformScale = 100; vm.TransformOffsetX = 0; vm.TransformOffsetY = 0;
        // Esc during a drag restores the values from before it.
        Assert.True(vm.BeginCanvasPointer(5, 7, false, false, 0.5)); vm.UpdateCanvasPointer(9, 7); Assert.Equal(4, vm.TransformOffsetX); vm.CancelCanvasPointer(); Assert.Equal(0, vm.TransformOffsetX);
        // Pivot: moving it does not move the artwork (scale 200 %, a 2-pixel pivot move is compensated exactly).
        vm.TransformScale = 200; var before = Preview(vm, 0);
        var pivot = vm.TransformPivot!.Value; Assert.Equal(TransformHandle.Pivot, vm.HitTestTransform(pivot.X, pivot.Y, 0.5));
        Assert.True(vm.BeginCanvasPointer(pivot.X, pivot.Y, false, false, 0.5)); vm.UpdateCanvasPointer(pivot.X + 2, pivot.Y); vm.EndCanvasPointer(pivot.X + 2, pivot.Y);
        Assert.Equal(TransformOrigin.Custom, vm.TransformOrigin); Assert.Equal((pivot.X + 2, pivot.Y), vm.TransformPivot); Assert.Equal(before, Preview(vm, 0));
        // One transform for the whole scope: every frame of the animation gets the same mapping; Apply is one Undo step.
        vm.TransformScale = 100; vm.TransformOffsetX = 1;
        Assert.True(await vm.ApplyTransformAsync());
        Assert.Equal([(short)4, 5, 6], vm.CanvasRenderer!.Document.Model.Animations[0].Frames.Select(f => f.Layers[0].X));
        vm.UndoCommand.Execute(null); await vm.EditorTask; Assert.Equal([(short)3, 4, 5], vm.CanvasRenderer!.Document.Model.Animations[0].Frames.Select(f => f.Layers[0].X)); Assert.False(vm.IsDirty);
    }

    static byte[] Preview(CharacterEditorViewModel vm, int frame) => ProjectAnimationTransform.PreviewFrame(vm.CanvasRenderer!, 0, frame, vm.CurrentTransform()!).CopyIndices();
}
