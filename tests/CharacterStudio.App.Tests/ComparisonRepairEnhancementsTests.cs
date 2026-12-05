using System.IO;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.App.Tests;

/// <summary>Selection handles, named region presets, multi-animation scopes, precise external reference placement, mouth-overlay
/// comparison and read-only ACS comparison.</summary>
public sealed class ComparisonRepairEnhancementsTests
{
    static readonly string[] Good = ["..55..", ".5115.", "511115", "511115"];
    static readonly string[] Neck = ["..55..", ".5135.", "511335", "511115"];

    /// <summary>Greet: frames 0 and 2 good, 1 damaged. Wave: frame 0 damaged, frame 1 good. Every frame has Closed and Wide2 mouth
    /// overlays except Greet frame 2 (Closed only, with Replace Body).</summary>
    static RepairProject Project() => new(12, 8, [(Good, 2, 2), (Neck, 2, 2), (Good, 2, 2)], [(Neck, 2, 2), (Good, 2, 2)], (doc, history) =>
    {
        string mouth = RepairProject.Image(doc, history, ["66", "66"]), open = RepairProject.Image(doc, history, ["666", "6.6"]);
        for (int a = 0; a < 2; a++) for (int f = 0; f < doc.Model.Animations[a].Frames.Count; f++)
        {
            doc.SetMouthOverlay(a, f, MouthShape.Closed, mouth, 4, 4, a == 0 && f == 2);
            if (!(a == 0 && f == 2)) doc.SetMouthOverlay(a, f, MouthShape.Wide2, a == 1 && f == 0 ? open : mouth, 4, 4, false);
        }
    });

    static async Task<CharacterEditorViewModel> Open(RepairProject p)
    {
        var vm = new CharacterEditorViewModel(); await vm.OpenProjectAsync(p.Directory); await vm.SelectionTask; vm.EditMode = true; return vm;
    }

    [UiFact] public async Task SelectionHandlesMoveAndResizeWithinTheCanvasAndKeepMaskShapes()
    {
        using var p = Project(); using var vm = await Open(p); vm.EditTab = EditTab.Compare;
        vm.SelectRectangle(2, 2, 4, 3);
        Assert.Equal(SelectionHandle.TopLeft, vm.HitTestSelection(2.1, 2.1, 0.5)); Assert.Equal(SelectionHandle.Right, vm.HitTestSelection(6, 3.5, 0.5)); Assert.Equal(SelectionHandle.Move, vm.HitTestSelection(4, 3, 0.5));
        // Resize the right edge, then move; the selection is clipped to the 12×8 canvas.
        Assert.True(vm.BeginCanvasPointer(6, 3.5, false, false, 0.5)); vm.UpdateCanvasPointer(8, 3.5); vm.EndCanvasPointer(8, 3.5); Assert.Equal("6×3 at 2,2 · 18 px", vm.SelectionText);
        Assert.True(vm.BeginCanvasPointer(4, 3, false, false, 0.5)); vm.UpdateCanvasPointer(40, 3); vm.EndCanvasPointer(40, 3); Assert.Equal("6×3 at 6,2 · 18 px", vm.SelectionText);
        Assert.True(vm.BeginCanvasPointer(6, 2, false, false, 0.5)); vm.UpdateCanvasPointer(-9, -9); vm.EndCanvasPointer(-9, -9); Assert.Equal("12×5 at 0,0 · 60 px", vm.SelectionText);
        // Numeric bounds; Shift still adds a rectangle (no handle) and Esc during a handle drag restores the selection.
        vm.SelectionX = 1; vm.SelectionWidth = 3; vm.SelectionHeight = 2; Assert.Equal("3×2 at 1,0 · 6 px", vm.SelectionText);
        Assert.True(vm.BeginCanvasPointer(8.5, 6.5, true, false, 0.5)); vm.EndCanvasPointer(9.5, 6.5); Assert.Equal(8, vm.Selection!.Count); Assert.False(vm.Selection.IsRectangle);
        Assert.True(vm.BeginCanvasPointer(2, 1, false, false, 0.5)); vm.UpdateCanvasPointer(5, 5); vm.CancelCanvasPointer(); Assert.Equal(8, vm.Selection!.Count);
        // Irregular masks: moving keeps the exact shape, resizing scales it (never replaced by its rectangle).
        var shape = vm.Selection!.Clone(); var b = shape.Bounds;
        Assert.True(vm.BeginCanvasPointer(b.Left + 0.5, b.Top + 0.5, false, false, 0.1)); vm.UpdateCanvasPointer(b.Left + 1.5, b.Top + 1.5); vm.EndCanvasPointer(b.Left + 1.5, b.Top + 1.5);
        Assert.Equal(8, vm.Selection!.Count); Assert.False(vm.Selection.IsRectangle); Assert.Equal(new BoundsRect(b.Left + 1, b.Top + 1, b.Right + 1, b.Bottom + 1), vm.Selection.Bounds);
        vm.SelectionWidth = vm.Selection.Bounds.Width * 2 > 11 ? 11 : vm.Selection.Bounds.Width * 2; Assert.False(vm.Selection!.IsRectangle);
        Assert.False(vm.IsDirty);
    }

    [UiFact] public async Task RegionPresetsAreCreatedRenamedDuplicatedUpdatedDeletedUndoneSavedAndReused()
    {
        using var p = Project(); using var vm = await Open(p); vm.EditTab = EditTab.Compare;
        vm.ConfirmPrompt = _ => Task.FromResult(true); vm.NamePrompt = (_, initial) => Task.FromResult<string?>(initial + "!");
        vm.SelectRectangle(4, 3, 3, 3);
        Assert.True(await vm.SaveRegionPresetAsync("Neck")); var neck = Assert.Single(vm.RegionPresetItems);
        Assert.Equal("Neck", neck.Name); Assert.Equal(neck.Id, vm.ActiveRegionPresetId); Assert.False(vm.IsRegionPresetModified); Assert.True(vm.IsDirty);
        vm.SelectRectangle(0, 0, 2, 2); Assert.True(vm.IsRegionPresetModified); // editing the selection marks the preset modified (it is not changed)
        // Loading the preset in another tab selects its region there, so every tool of that tab uses it.
        vm.EditTab = EditTab.Repair; vm.LoadRegionPreset(neck.Id); Assert.Equal("3×3 at 4,3 · 9 px", vm.SelectionText); Assert.False(vm.IsRegionPresetModified);
        Assert.True(await vm.RenameRegionPresetAsync()); Assert.Equal("Neck!", vm.RegionPresetItems[0].Name);
        Assert.True(await vm.DuplicateRegionPresetAsync()); Assert.Equal(["Neck!", "Neck! copy"], vm.RegionPresetItems.Select(i => i.Name)); string copy = vm.ActiveRegionPresetId!;
        // Update the copy from an irregular selection (one more pixel painted with the mask brush).
        vm.CanvasTool = CanvasTool.AddToMask; vm.BrushSize = 1; Assert.True(vm.BeginCanvasPointer(0.5, 0.5, false, false, 1)); vm.EndCanvasPointer(0.5, 0.5);
        Assert.True(vm.IsRegionPresetModified); Assert.True(await vm.UpdateRegionPresetAsync()); Assert.False(vm.IsRegionPresetModified);
        Assert.Contains("pixel mask", vm.RegionPresetItems[1].ToolTip);
        vm.SelectRectangle(0, 0, 1, 1); Assert.True(vm.LoadRegionPreset(copy)); Assert.Equal(10, vm.Selection!.Count); Assert.False(vm.Selection.IsRectangle);
        Assert.True(await vm.DeleteRegionPresetAsync()); Assert.Single(vm.RegionPresetItems); Assert.Null(vm.ActiveRegionPresetId);
        vm.UndoCommand.Execute(null); await vm.EditorTask; Assert.Equal(2, vm.RegionPresetItems.Length); // the deletion is one Undo step
        Assert.True(await vm.SaveAsync());
        var reopened = ProjectDocument.Open(p.Directory); Assert.Equal(["Neck!", "Neck! copy"], reopened.RegionPresets.Select(r => r.Name));
        Assert.Equal([4, 3, 3, 3], reopened.RegionPresets[0].Rectangle!); Assert.NotNull(reopened.RegionPresets[1].Runs);
        Assert.True(new ProjectCanvasRenderer(reopened).Render(0, 0).Raster.CopyIndices().SequenceEqual(vm.FrameCanvasOf(0, 0)!.Raster.CopyIndices()));
        // A preset saved for another canvas size is listed and kept, but refused with the reason.
        var history = new ProjectEditHistory(reopened.Model); var foreign = ProjectDocument.Copy(reopened.RegionPresets[0]);
        foreign.Id = "region-big"; foreign.Name = "Big"; foreign.CanvasWidth = 24; foreign.CanvasHeight = 16;
        Assert.True(reopened.SetRegionPresets(history, [.. reopened.RegionPresets, foreign], "Add a foreign region")); string other = Path.Combine(p.Root, "foreign"); reopened.Save(other);
        using var vm2 = new CharacterEditorViewModel(); await vm2.OpenProjectAsync(other); await vm2.SelectionTask; vm2.EditMode = true;
        Assert.Equal(3, vm2.RegionPresetItems.Length); Assert.False(vm2.RegionPresetItems[2].IsCompatible); Assert.Contains("other canvas size", vm2.RegionPresetItems[2].Label);
        Assert.False(vm2.LoadRegionPreset("region-big")); Assert.Contains("24×16", vm2.ActivityText); Assert.False(vm2.HasSelection);
        Assert.True(vm2.LoadRegionPreset(vm2.RegionPresetItems[0].Id)); Assert.Equal("3×3 at 4,3 · 9 px", vm2.SelectionText);
    }
    [UiFact] public async Task AnalysisAndBulkRepairSpanSelectedAnimationsAsOneUndoStep()
    {
        using var p = Project(); using var vm = await Open(p);
        vm.EditTab = EditTab.Repair; vm.SetReferenceFrame(0, 0); vm.SelectRectangle(3, 3, 5, 3); vm.CompareView = CompareView.PixelDifference;
        vm.RepairScope = RepairScope.Character; Assert.True(vm.IsRepairMultiAnimation);
        await vm.AnalyzeRegionAsync();
        var groups = vm.AnalysisByAnimation(); Assert.Equal(["Greet", "Wave"], groups.Select(g => g.Animation));
        Assert.Equal([1], groups[0].Frames.Where(a => a.Review == RegionReview.Different).Select(a => a.Frame));
        Assert.Equal([0], groups[1].Frames.Where(a => a.Review == RegionReview.Different).Select(a => a.Frame));
        Assert.Contains("2 animations", vm.AnalysisSummary); Assert.Contains("4 frames", vm.AnalysisSummary);
        // Next Different Frame continues into the next animation of the scope.
        vm.SelectedFrameIndex = 2; Assert.True(await vm.GoToDifferentAsync(1)); Assert.Equal((1, 0), (vm.SelectedAnimationIndex, vm.SelectedFrameIndex));
        // A relative reference is refused for several animations.
        vm.SelectedFrameIndex = 1; vm.ReferenceChoice = ReferenceChoice.Previous; await vm.AnalyzeRegionAsync(); Assert.Contains("Lock a reference", vm.ActivityText);
        vm.SetReferenceFrame(0, 0);
        var unrelated = vm.FrameCanvasOf(0, 2)!.Raster.CopyIndices();
        var rows = vm.PrepareBulkRepair()!; Assert.Equal(["Greet", "Wave"], rows.Select(r => r.AnimationName).Distinct());
        Assert.Equal(2, rows.Count(r => r.Include));
        Assert.True(await vm.ApplyBulkRepairAsync(rows));
        var good = vm.FrameCanvasOf(0, 0)!.Raster.CopyIndices();
        Assert.Equal(good, vm.FrameCanvasOf(0, 1)!.Raster.CopyIndices()); Assert.Equal(good, vm.FrameCanvasOf(1, 0)!.Raster.CopyIndices());
        Assert.Equal(unrelated, vm.FrameCanvasOf(0, 2)!.Raster.CopyIndices());
        vm.UndoCommand.Execute(null); await vm.EditorTask; // ONE Undo step restores both animations
        Assert.NotEqual(good, vm.FrameCanvasOf(0, 1)!.Raster.CopyIndices()); Assert.NotEqual(good, vm.FrameCanvasOf(1, 0)!.Raster.CopyIndices()); Assert.False(vm.IsDirty);
        // A stale review is refused without changing anything.
        rows = vm.PrepareBulkRepair()!; vm.SelectedAnimationIndex = 0; await vm.SelectionTask; vm.SelectedFrameIndex = 2; vm.CanvasTool = CanvasTool.Pencil; vm.SelectedLayerIndex = 0; vm.ActivePaletteIndex = 3;
        Assert.True(vm.BeginCanvasPointer(4.5, 4.5, false, false, 1)); vm.EndCanvasPointer(4.5, 4.5); await vm.EditorTask; Assert.True(vm.IsDirty); // inside the selection
        Assert.False(vm.HasAnalysis); // a bitmap edit makes the analysis stale
        var painted = vm.FrameCanvasOf(0, 1)!.Raster.CopyIndices();
        Assert.False(await vm.ApplyBulkRepairAsync(rows)); Assert.Contains("review again", vm.ActivityText); Assert.Equal(painted, vm.FrameCanvasOf(0, 1)!.Raster.CopyIndices());
    }

    [UiFact] public async Task TransformAcrossAnimationsIsIdenticalOrMeasuredPerAnimationByExplicitChoice()
    {
        using var p = Project(); using var vm = await Open(p);
        Assert.True(vm.BeginTransform()); vm.TransformScope = TransformScope.SelectedAnimations; vm.SetAnimationScope([0, 1]);
        Assert.Equal(5, vm.TransformTargets().Count);
        vm.TransformOffsetX = 2; vm.ConfirmPrompt = text => Task.FromResult(text.Contains("one identical transform"));
        Assert.True(await vm.ApplyTransformAsync());
        var model = vm.CanvasRenderer!.Document.Model; Assert.All(model.Animations.SelectMany(a => a.Frames), f => Assert.Equal((short)4, f.Layers[0].X));
        // Mouth overlays move with their frames.
        Assert.All(model.Animations.SelectMany(a => a.Frames), f => Assert.All(MouthOverlayRecords.Read(f.MouthRecords), r => Assert.Equal(6, r.X)));
        vm.UndoCommand.Execute(null); await vm.EditorTask; Assert.False(vm.IsDirty);
        // Per animation: Wave is measured on its own frame; its body is aligned to the reference's center independently.
        vm.TransformPolicy = TransformAnimationPolicy.MeasuredPerAnimation; vm.SetReferenceFrame(0, 0); vm.TransformScale = 100; vm.TransformOffsetX = 0;
        vm.CustomOriginX = 0; vm.TransformMeasureFrame = 1; vm.AnchorX = 9; vm.BaselineY = 7;
        Assert.True(vm.AlignTransform(TransformAlignment.Anchor)); Assert.Contains("X ← Anchor", vm.TransformRecipeText);
        vm.ConfirmPrompt = text => Task.FromResult(text.Contains("measured separately"));
        Assert.True(await vm.ApplyTransformAsync());
        Assert.All(vm.CanvasRenderer!.Document.Model.Animations.SelectMany(a => a.Frames), f => Assert.Equal((6, 3), ((int)f.Layers[0].X, (int)f.Layers[0].Y)));
    }

    [UiFact] public async Task ExternalReferenceCanBePlacedPreciselyWithoutChangingTheCharacterOrThePng()
    {
        using var p = Project(); using var vm = await Open(p); vm.EditTab = EditTab.Compare;
        var canvas = vm.FrameCanvasOf(0, 0)!.Raster.ToBitmap(); string png = Path.Combine(p.Root, "master.png");
        PngExport.Write(png, canvas, CancellationToken.None, null); var pngBytes = File.ReadAllBytes(png);
        var before = Directory.GetFiles(p.Directory, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllBytes);
        Assert.True(vm.LoadExternalReference(png)); vm.CompareView = CompareView.PixelDifference; Assert.True(vm.LastComparison!.Identical);
        Assert.Equal((100.0, 0, 0), (vm.ExternalScale, vm.ExternalOffsetX, vm.ExternalOffsetY));
        vm.ExternalOffsetX = 1; Assert.Equal(ExternalPlacement.Custom, vm.ExternalPlacement); Assert.False(vm.LastComparison!.Identical);
        // Drag with the Place Reference tool back by one pixel; the comparison is identical again.
        vm.CanvasTool = CanvasTool.PlaceReference; Assert.Equal(SelectionHandle.Move, vm.HitTestReference(5, 5, 0.5));
        Assert.True(vm.BeginCanvasPointer(5, 5, false, false, 0.5)); vm.UpdateCanvasPointer(4, 5); Assert.True(vm.IsReferenceDragging); vm.EndCanvasPointer(4, 5);
        Assert.Equal(0, vm.ExternalOffsetX); Assert.True(vm.LastComparison!.Identical);
        // Corner handle: proportional resize about the opposite corner.
        Assert.True(vm.BeginCanvasPointer(12, 8, false, false, 0.5)); vm.UpdateCanvasPointer(24, 16); vm.EndCanvasPointer(24, 16);
        Assert.Equal((200.0, 0, 0), (vm.ExternalScale, vm.ExternalOffsetX, vm.ExternalOffsetY)); Assert.Equal(new BoundsRect(0, 0, 24, 16), vm.ExternalBounds);
        vm.NudgeReference(-1, 2); Assert.Equal((-1, 2), (vm.ExternalOffsetX, vm.ExternalOffsetY));
        vm.ResetExternalPlacementCommand.Execute(null); Assert.Equal((100.0, 0, 0), (vm.ExternalScale, vm.ExternalOffsetX, vm.ExternalOffsetY));
        // Placement survives tab switches and frame navigation.
        vm.ExternalScale = 50; vm.EditTab = EditTab.Repair; vm.SelectedFrameIndex = 2; vm.EditTab = EditTab.Compare; Assert.Equal(50, vm.ExternalScale);
        Assert.False(vm.IsDirty); Assert.Equal(pngBytes, File.ReadAllBytes(png));
        foreach (var (file, bytes) in before) Assert.Equal(bytes, File.ReadAllBytes(file));
    }

    [UiFact] public async Task MouthOverlaysCanBeComparedAndMissingShapesAreReported()
    {
        using var p = Project(); using var vm = await Open(p); vm.EditTab = EditTab.Compare;
        vm.SetReferenceFrame(0, 0); vm.SelectedFrameIndex = 1; vm.CompareView = CompareView.PixelDifference;
        Assert.Equal(CompareSubject.BaseFrame, vm.CompareSubject); var baseDifference = vm.LastComparison!.Different; Assert.True(baseDifference > 0);
        vm.CompareSubject = CompareSubject.MouthOverlay; vm.CompareMouthShape = MouthShape.Wide2; Assert.True(vm.LastComparison!.Identical); Assert.Contains("Wide2 overlay", vm.CompareSummary);
        vm.CompareSubject = CompareSubject.FrameWithMouth; Assert.False(vm.LastComparison!.Identical);
        vm.CompareView = CompareView.IndexDifference; Assert.Null(vm.LastComparison!.Limitation); // indexed on both sides
        // Different shapes explicitly; a missing record is reported, never substituted.
        vm.CompareSubject = CompareSubject.MouthOverlay; vm.SelectedFrameIndex = 2; vm.CompareMouthShape = MouthShape.Closed; vm.ReferenceMouthShape = MouthShape.Wide2;
        Assert.True(vm.LastComparison!.Identical); Assert.Contains("vs Wide2", vm.CompareSummary);
        vm.ReferenceMouthShape = null; vm.CompareMouthShape = MouthShape.Wide2; Assert.Null(vm.LastComparison); Assert.Contains("no Wide2 mouth overlay", vm.CompareSummary);
        // Replace Body: the Closed record of frame 3 omits layer 1, so the composite is only the overlay.
        vm.CompareMouthShape = MouthShape.Closed; vm.CompareSubject = CompareSubject.FrameWithMouth; vm.CompareView = CompareView.Current;
        var replaced = vm.CanvasRenderer!.RenderMouth(0, 2, MouthShape.Closed, false).Raster; Assert.Equal(4, replaced.VisibleBounds().Width * replaced.VisibleBounds().Height);
        // Transform and Repair always work on base frames.
        vm.EditTab = EditTab.Repair; vm.CompareView = CompareView.PixelDifference; Assert.DoesNotContain("overlay", vm.CompareSummary);
        Assert.False(vm.IsDirty);
    }

    [UiFact] public async Task ReadOnlyAcsCanBeComparedWithoutDecompilingAndEditingStaysUnavailable()
    {
        using var p = Project(); string acs = Path.Combine(p.Root, "compiled.acs"); AcsCompiler.Compile(ProjectDocument.Open(p.Directory), acs);
        var bytes = File.ReadAllBytes(acs);
        using var vm = new CharacterEditorViewModel(); await vm.OpenAsync(acs); await vm.SelectionTask;
        Assert.False(vm.IsProject); Assert.True(vm.CanCompare); Assert.True(vm.IsInspectionOnly); Assert.Equal("Inspect", vm.EditModeLabel);
        vm.EditMode = true; Assert.True(vm.IsCompareVisible); Assert.False(vm.CanUseEditingTabs);
        vm.EditTab = EditTab.Transform; Assert.NotEqual(EditTab.Transform, vm.EditTab); vm.EditTab = EditTab.Repair; Assert.NotEqual(EditTab.Repair, vm.EditTab);
        Assert.False(vm.TransformAnimationCommand.CanExecute(null)); Assert.False(vm.CanRepair);
        // Frame comparison: previous, locked, cross-animation, palette indices, selection, mouth overlays.
        vm.EditTab = EditTab.Compare; vm.SelectedFrameIndex = 1; vm.CompareView = CompareView.PixelDifference;
        Assert.Equal("Frame 1", vm.ReferenceText); Assert.Equal(3, vm.LastComparison!.Different);
        vm.CompareView = CompareView.IndexDifference; Assert.Null(vm.LastComparison!.Limitation);
        vm.SetReferenceFrame(1, 1); vm.SelectedFrameIndex = 1; Assert.Contains("Wave", vm.ReferenceText); Assert.Equal(3, vm.LastComparison!.Different);
        vm.SelectRectangle(0, 0, 4, 8); vm.CompareScope = CompareScope.Selection; Assert.True(vm.LastComparison!.Identical);
        vm.CompareScope = CompareScope.Frame; vm.CompareSubject = CompareSubject.MouthOverlay; vm.CompareMouthShape = MouthShape.Closed; Assert.True(vm.LastComparison!.Identical);
        // Editing tools refuse with a reason; the file is never written.
        vm.CompareSubject = CompareSubject.BaseFrame; vm.CanvasTool = CanvasTool.Pencil;
        Assert.False(vm.BeginCanvasGesture(1, 1)); Assert.Contains("Read-only", vm.ActivityText); Assert.Null(vm.ProposeRegionRepair());
        Assert.Equal(bytes, File.ReadAllBytes(acs)); Assert.False(vm.IsDirty);
    }
}
