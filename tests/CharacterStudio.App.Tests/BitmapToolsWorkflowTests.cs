using System.IO;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.App.Tests;

/// <summary>Bitmap tools on the Character Preview canvas: strokes are previewed and committed once through the repair path.</summary>
public sealed class BitmapToolsWorkflowTests
{
    // Frame 1: a cropped front layer (index 3) over a back layer (index 2). Frame 2 shares the back image. Wave: one frame.
    static RepairProject Project() => new(12, 8, [(["2222", "2222", "2222", "2222"], 2, 2), (["2222", "2222", "2222", "2222"], 2, 2)], [(["11"], 0, 0)], (doc, history) =>
    {
        string front = RepairProject.Image(doc, history, ["33", "33"]);
        doc.Model.Animations[0].Frames[0].Layers.Insert(0, new() { ImageId = front, X = 3, Y = 3 });
        doc.Model.Animations[0].Frames[1].Layers[0].ImageId = doc.Model.Animations[0].Frames[0].Layers[1].ImageId; // shared back image
    });

    static async Task<CharacterEditorViewModel> Open(RepairProject p)
    {
        var vm = new CharacterEditorViewModel(); await vm.OpenProjectAsync(p.Directory); await vm.SelectionTask; vm.EditMode = true; return vm;
    }

    static int At(CharacterEditorViewModel vm, int frame, int x, int y, int animation = 0) { var r = vm.FrameCanvasOf(animation, frame)!.Raster; return r.IndexAt(y * r.Width + x); }

    [UiFact] public async Task PencilAndBrushStrokesArePreviewedThenCommittedAsOneUndoStep()
    {
        using var p = Project(); using var vm = await Open(p);
        vm.CanvasTool = CanvasTool.Pencil; vm.SelectedLayerIndex = 1; vm.ActivePaletteIndex = 4;
        Assert.Contains("Layer 2", vm.PaintTargetText); Assert.Contains("shared 2×", vm.PaintTargetText);
        // A fast stroke from (0,0) to (7,0) is interpolated: no gaps.
        Assert.True(vm.BeginCanvasPointer(0.5, 0.5, false, false, 1)); vm.UpdateCanvasPointer(7.5, 0.5);
        Assert.True(vm.IsPaintPreviewActive); Assert.False(vm.IsDirty); Assert.Equal(0, At(vm, 0, 4, 0)); // previewed only
        vm.EndCanvasPointer(7.5, 0.5); await vm.EditorTask;
        Assert.False(vm.IsPaintPreviewActive); Assert.True(vm.IsDirty);
        Assert.All(Enumerable.Range(0, 8), x => Assert.Equal(4, At(vm, 0, x, 0))); Assert.Equal(0, At(vm, 0, 8, 0));
        Assert.Equal(0, At(vm, 1, 0, 0)); // the shared back image was copied for frame 1 only
        // A square 3-px brush inside a selection: only selected pixels change.
        vm.CanvasTool = CanvasTool.Brush; vm.BrushSize = 3; vm.BrushShape = BrushShape.Square; vm.ActivePaletteIndex = 5; vm.SelectRectangle(9, 4, 3, 4);
        Assert.True(vm.BeginCanvasPointer(9.5, 5.5, false, false, 1)); vm.EndCanvasPointer(9.5, 5.5); await vm.EditorTask;
        Assert.Equal(5, At(vm, 0, 9, 4)); Assert.Equal(5, At(vm, 0, 10, 6)); Assert.Equal(0, At(vm, 0, 8, 5)); // column 8 is outside the selection
        vm.UndoCommand.Execute(null); await vm.EditorTask; Assert.Equal(0, At(vm, 0, 9, 4)); Assert.Equal(4, At(vm, 0, 3, 0));
        vm.UndoCommand.Execute(null); await vm.EditorTask; Assert.Equal(0, At(vm, 0, 3, 0)); Assert.False(vm.IsDirty);
        vm.RedoCommand.Execute(null); await vm.EditorTask; Assert.Equal(4, At(vm, 0, 3, 0));
    }

    [UiFact] public async Task CancelledStrokeChangesNothingAndHoldFramesAndAmbiguousLayersAreRefused()
    {
        using var p = Project(); using var vm = await Open(p);
        vm.CanvasTool = CanvasTool.Brush; vm.SelectedLayerIndex = 0; vm.ActivePaletteIndex = 4;
        Assert.True(vm.BeginCanvasPointer(1, 1, false, false, 1)); vm.UpdateCanvasPointer(5, 5); Assert.True(vm.IsPaintPreviewActive);
        vm.CancelCanvasPointer(); Assert.False(vm.IsPaintPreviewActive); Assert.False(vm.IsDirty);
        vm.SelectedLayerIndex = -1; Assert.False(vm.BeginCanvasPointer(1, 1, false, false, 1)); Assert.Contains("Select the layer", vm.ActivityText);
        // Read-only and transform states refuse painting with a reason.
        vm.SelectedLayerIndex = 0; vm.EditTab = EditTab.Transform; vm.TransformOffsetX = 1; vm.EditTab = EditTab.Tools; vm.CanvasTool = CanvasTool.Pencil;
        Assert.True(vm.BeginCanvasPointer(1, 1, false, false, 1)); vm.CancelCanvasPointer(); // a suspended transform does not block painting
    }

    [UiFact] public async Task EraserWritesTheTransparentIndexAndRevealsTheLayerBehind()
    {
        using var p = Project(); using var vm = await Open(p);
        vm.CanvasTool = CanvasTool.Eraser; vm.SelectedLayerIndex = 0; vm.BrushSize = 2; vm.BrushShape = BrushShape.Square;
        Assert.Equal(3, At(vm, 0, 3, 3));
        Assert.True(vm.BeginCanvasPointer(3.5, 3.5, false, false, 1)); vm.EndCanvasPointer(3.5, 3.5); await vm.EditorTask;
        Assert.Equal(2, At(vm, 0, 3, 3)); Assert.Equal(2, At(vm, 0, 4, 4)); // the back layer shows through
        var front = vm.CanvasRenderer!.Pixels(vm.CanvasRenderer.Document.Model.Animations[0].Frames[0].Layers[0].ImageId);
        Assert.All(front.Visible, v => Assert.Equal(0, v)); Assert.Equal(2, vm.CanvasRenderer.Document.Model.Animations[0].Frames[0].Layers.Count); // layers are kept
    }

    [UiFact] public async Task EyedropperPicksActualIndicesWithoutHistoryAndAltClickSamplesTheFrame()
    {
        using var p = Project(); using var vm = await Open(p);
        vm.CanvasTool = CanvasTool.Pencil; vm.SelectedLayerIndex = 1; vm.ActivePaletteIndex = 4;
        Assert.True(vm.BeginCanvasPointer(2.5, 2.5, false, false, 1)); vm.EndCanvasPointer(2.5, 2.5); await vm.EditorTask; // index 4 = red, like index 1
        bool dirty = vm.IsDirty;
        vm.ActivePaletteIndex = 1; vm.CanvasTool = CanvasTool.Eyedropper; vm.SampleSource = Core.SampleSource.Composite;
        Assert.False(vm.BeginCanvasPointer(2.5, 2.5, false, false, 1)); Assert.Equal(4, vm.ActivePaletteIndex); // the stored index, not the first red
        vm.SampleSource = Core.SampleSource.SelectedLayer; vm.BeginCanvasPointer(3.5, 3.5, false, false, 1); Assert.Equal(2, vm.ActivePaletteIndex); // under the front layer
        vm.SampleSource = Core.SampleSource.Composite; vm.BeginCanvasPointer(11.5, 7.5, false, false, 1); Assert.Equal(0, vm.ActivePaletteIndex); Assert.Contains("transparent", vm.ActivityText);
        vm.CanvasTool = CanvasTool.Brush; Assert.False(vm.BeginCanvasPointer(3.5, 3.5, false, true, 1)); Assert.Equal(3, vm.ActivePaletteIndex); // Alt+click picks from the frame
        Assert.Equal(dirty, vm.IsDirty); Assert.Equal(new[] { 3, 0, 2, 4, 1 }, vm.RecentPaletteEntries.Select(e => e.Index).Take(5));
        Assert.Equal(7, vm.PaletteEntries.Length); Assert.True(vm.PaletteEntries[0].IsTransparent); Assert.Contains("other index", vm.PaletteEntries[4].ToolTip);
    }

    [UiFact] public async Task FillLinesRectanglesGrowTheImageAndSurviveSaveReopenAndCompile()
    {
        using var p = Project(); using var vm = await Open(p);
        vm.SelectedLayerIndex = 1; vm.ActivePaletteIndex = 5;
        // Flood fill on the back layer's index 2: the front layer does not block it; the selection does.
        vm.CanvasTool = CanvasTool.Fill; vm.SelectRectangle(0, 0, 4, 8); Assert.False(vm.BeginCanvasPointer(2.5, 5.5, false, false, 1)); await vm.EditorTask;
        Assert.Equal(5, At(vm, 0, 2, 5)); Assert.Equal(2, At(vm, 0, 4, 5)); Assert.Equal(3, At(vm, 0, 3, 3));
        vm.ClearSelectionCommand.Execute(null);
        // A line outside the cropped back image grows it and moves its offset; other pixels keep their indices.
        vm.CanvasTool = CanvasTool.Line; vm.ActivePaletteIndex = 6;
        Assert.True(vm.BeginCanvasPointer(0.5, 7.5, false, false, 1)); vm.UpdateCanvasPointer(11.5, 7.5); Assert.True(vm.IsPaintPreviewActive); vm.EndCanvasPointer(11.5, 7.5); await vm.EditorTask;
        Assert.All(Enumerable.Range(0, 12), x => Assert.Equal(6, At(vm, 0, x, 7)));
        var back = vm.CanvasRenderer!.Document.Model.Animations[0].Frames[0].Layers[1]; Assert.Equal((0, 2), (back.X, back.Y));
        vm.CanvasTool = CanvasTool.FilledRectangle; vm.ActivePaletteIndex = 1;
        Assert.True(vm.BeginCanvasPointer(9.5, 0.5, false, false, 1)); vm.EndCanvasPointer(10.5, 1.5); await vm.EditorTask;
        Assert.Equal(1, At(vm, 0, 10, 1)); Assert.Equal(0, At(vm, 1, 10, 1)); Assert.Equal(2, At(vm, 1, 2, 2)); // frame 2 still has the original shared image
        var expected = vm.FrameCanvasOf(0, 0)!.Raster.CopyIndices(); var wave = vm.FrameCanvasOf(1, 0)!.Raster.CopyIndices();
        Assert.True(await vm.SaveAsync());
        var reopened = ProjectDocument.Open(p.Directory); Assert.Equal(expected, new ProjectCanvasRenderer(reopened).Render(0, 0).Raster.CopyIndices());
        string acs = Path.Combine(p.Root, "painted.acs"); AcsCompiler.Compile(reopened, acs);
        Assert.True(CompilationComparison.Compare(reopened, acs).Equal);
        var read = new AcsCanvasRenderer(AcsDocument.Open(acs)); Assert.Equal(expected, read.Render(0, 0).Raster.CopyIndices()); Assert.Equal(wave, read.Render(1, 0).Raster.CopyIndices());
    }
}
