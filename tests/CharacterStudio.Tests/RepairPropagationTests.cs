using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.Tests;

/// <summary>B4 repair propagation: canvas patches, conflict classification, transfer modes and policies, layer mapping, shared images,
/// one-step bulk commits, rollback, persistence and ACS read-back.</summary>
public sealed class RepairPropagationTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-b4-" + Guid.NewGuid().ToString("N"));
    public RepairPropagationTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    // Neck outline (5) around a body (1). The defect puts index 3 into the outline at canvas (5,3), (6,4), (7,4).
    static readonly string[] Good = ["..55..", ".5115.", "511115", "511115"];
    static readonly string[] Defect = ["..55..", ".5335.", "511135", "511115"];
    // The same defect in an image with a transparent margin, placed one pixel up and left: identical canvas pixels, other cropping.
    static readonly string[] DefectMargin = [".......", "...55..", "..5335.", ".511135", ".511115"];
    // The defect, but the user intentionally changed (6,3) to green: that pixel conflicts.
    static readonly string[] DefectEdited = ["..55..", ".5325.", "511135", "511115"];
    static CanvasMask Rect(int x, int y, int w, int h) => CanvasMask.FromRectangle(12, 8, new(x, y, x + w, y + h));
    static string Canvas(ProjectDocument doc, int a, int f) => RepairFixture.Canvas(new ProjectCanvasRenderer(doc).Render(a, f));

    /// <summary>Frames: 0 good (reference), 1 defect (repaired manually), 2 defect with another crop, 3 defect with an intentional edit,
    /// 4 and 5 share one defect image, 6 already good; animation 1 ("Wave") frame 0 has the defect too.</summary>
    static (ProjectDocument Doc, ProjectEditHistory History) Fixture(ProjectLimits? limits = null)
    {
        var doc = ProjectDocument.CreateAuthored(12, 8, RepairFixture.Palette, RepairFixture.Key, limits); var history = new ProjectEditHistory(doc.Model);
        string good = RepairFixture.Image(doc, history, Good), defect = RepairFixture.Image(doc, history, Defect), margin = RepairFixture.Image(doc, history, DefectMargin);
        string edited = RepairFixture.Image(doc, history, DefectEdited), shared = RepairFixture.Image(doc, history, Defect), defect1 = RepairFixture.Image(doc, history, Defect);
        RepairFixture.Frame(doc, 0, 0, (good, 3, 2)); RepairFixture.Frame(doc, 0, 1, (defect, 3, 2)); RepairFixture.Frame(doc, 0, 2, (margin, 2, 1));
        RepairFixture.Frame(doc, 0, 3, (edited, 3, 2)); RepairFixture.Frame(doc, 0, 4, (shared, 3, 2)); RepairFixture.Frame(doc, 0, 5, (shared, 3, 2)); RepairFixture.Frame(doc, 0, 6, (good, 3, 2));
        doc.Model.Animations.Add(new() { Name = "Wave", StoredName = "Wave", ReturnType = 2 }); RepairFixture.Frame(doc, 1, 0, (defect1, 3, 2));
        return (doc, new ProjectEditHistory(doc.Model));
    }

    /// <summary>The manual repair of frame 1: two Restore Brush strokes from frame 0, captured as one patch (before/after of the frame).</summary>
    static RepairPatch RepairFrameOne(ProjectDocument doc, ProjectEditHistory history)
    {
        var before = new ProjectCanvasRenderer(doc).Render(0, 1).Raster;
        foreach (var stroke in new[] { Rect(5, 3, 2, 1), Rect(6, 4, 2, 1) })
        {
            var renderer = new ProjectCanvasRenderer(doc); var reference = renderer.Render(0, 0).Raster;
            doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([ProjectRegionRepair.Propose(renderer, 0, 1, reference, stroke)]), "Restore brush");
        }
        var after = new ProjectCanvasRenderer(doc).Render(0, 1).Raster;
        return new(CanvasPatch.Capture(before, after), null, 0, 1, "Greet", 0, [new(PatchOperationKind.CapturedRepair, "Captured repair", null, 0)], ProjectRepairPropagation.PaletteKey(doc))
        { SourceLayerCount = 1 };
    }

    [Fact] public void CapturedStrokesBecomeOneCompactCanvasPatchWithExactIndices()
    {
        var (doc, history) = Fixture(); var patch = RepairFrameOne(doc, history);
        Assert.Equal(Canvas(doc, 0, 0), Canvas(doc, 0, 1));
        Assert.Equal(3, patch.Changes.Count); Assert.Equal(3, patch.Changes.ChangedCount);
        Assert.Equal(new BoundsRect(5, 3, 8, 5), patch.Changes.Bounds);
        Assert.Equal([3 * 12 + 5, 3 * 12 + 6, 4 * 12 + 7], patch.Changes.Pixels);
        Assert.Equal([(byte)3, (byte)3, (byte)3], patch.Changes.Before); Assert.Equal([(byte)1, (byte)1, (byte)1], patch.Changes.After);
    }

    [Fact] public void TransparentChangesAreExplicitAndDuplicatePaletteColorsStayDistinct()
    {
        // A protrusion removed (5 → transparent) and a duplicate red (4) written where the reference has index 4.
        var w = 4; var before = CanvasRaster.FromIndices(w, 1, [5, 1, 1, 0], RepairFixture.Palette, 0); var after = CanvasRaster.FromIndices(w, 1, [0, 4, 1, 0], RepairFixture.Palette, 0);
        var patch = CanvasPatch.Capture(before, after);
        Assert.Equal([0, 1], patch.Pixels); Assert.Equal([(byte)0, (byte)4], patch.After);
        // Index 1 and 4 are both pure red: exact classification sees a conflict-free compatible target, visual equivalence sees "already".
        var target = CanvasRaster.FromIndices(w, 1, [5, 1, 1, 0], RepairFixture.Palette, 0);
        var exact = patch.Classify(target); Assert.Equal((2, 0, 0), (exact.Compatible, exact.AlreadyApplied, exact.Conflicts));
        var shown = CanvasRaster.FromIndices(w, 1, [0, 1, 1, 0], RepairFixture.Palette, 0);
        var byIndex = shown.IsIndexed ? patch.Classify(shown) : null; var byColor = patch.Classify(shown, byColor: true);
        Assert.Equal(1, byIndex!.AlreadyApplied); Assert.Equal(1, byIndex.Compatible); // pixel 0 already transparent; pixel 1 shows the original 1
        Assert.Equal(2, byColor.AlreadyApplied); Assert.True(byColor.ByColor); // 1 and 4 display the same color
    }

    [Fact] public void PasteAppliesToAnotherFrameWithDifferentCroppingAndChangesNothingElse()
    {
        var (doc, history) = Fixture(); var patch = RepairFrameOne(doc, history);
        string before = Canvas(doc, 0, 2); var result = ProjectRepairPropagation.Propose(new(doc), 0, 2, patch);
        Assert.Equal(PatchTargetState.Compatible, result.State); Assert.Equal(3, result.Classification!.Compatible); Assert.True(result.IsApplicable);
        doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([result.Proposal!]), "Paste repair");
        Assert.Equal(Canvas(doc, 0, 0), Canvas(doc, 0, 2));
        var old = before.Split('\n'); var now = Canvas(doc, 0, 2).Split('\n'); var mask = patch.Changes.ToMask();
        for (int y = 0; y < 8; y++) for (int x = 0; x < 12; x++) if (!mask.Contains(x, y)) Assert.Equal(old[y][x], now[y][x]);
        // The image kept its own crop: the layer stays at (2,1) with its margin.
        Assert.Equal((2, 1), ((int)doc.Model.Animations[0].Frames[2].Layers[0].X, (int)doc.Model.Animations[0].Frames[2].Layers[0].Y));
    }

    [Fact] public void AlreadyRepairedAndConflictingPixelsAreDetectedAndConservativeByDefault()
    {
        var (doc, history) = Fixture(); var patch = RepairFrameOne(doc, history); var renderer = new ProjectCanvasRenderer(doc);
        Assert.Equal(PatchTargetState.AlreadyRepaired, ProjectRepairPropagation.Propose(renderer, 0, 6, patch).State);
        Assert.Equal(PatchTargetState.AlreadyRepaired, ProjectRepairPropagation.Propose(renderer, 0, 1, patch).State);
        // Frame 3: (6,3) was intentionally changed to green (2): one conflict, two compatible pixels.
        var skip = ProjectRepairPropagation.Propose(renderer, 0, 3, patch);
        Assert.Equal(PatchTargetState.PartlyConflicting, skip.State); Assert.Equal((2, 0, 1), (skip.Classification!.Compatible, skip.Classification.AlreadyApplied, skip.Classification.Conflicts));
        Assert.Equal(new BoundsRect(6, 3, 7, 4), skip.Classification.ConflictBounds);
        Assert.Equal(2, skip.Proposal!.ChangedPixels); Assert.Equal(2, skip.Proposal.Result.IndexAt(3 * 12 + 6)); // the intended green stays
        var frames = ProjectRepairPropagation.Propose(renderer, 0, 3, patch, new(Policy: PatchConflictPolicy.SkipConflictingFrames));
        Assert.Equal(PatchTargetState.Conflicting, frames.State); Assert.Null(frames.Proposal);
        var overwrite = ProjectRepairPropagation.Propose(renderer, 0, 3, patch, new(Policy: PatchConflictPolicy.Overwrite));
        Assert.Equal(3, overwrite.Proposal!.ChangedPixels); Assert.Equal(1, overwrite.Proposal.Result.IndexAt(3 * 12 + 6));
        doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([overwrite.Proposal]), "Overwrite after review"); Assert.Equal(Canvas(doc, 0, 0), Canvas(doc, 0, 3));
    }

    [Fact] public void SharedImagesAreCopiedOnWriteAndIdenticalResultsAreReusedInOneUndoStep()
    {
        var (doc, history) = Fixture(); var patch = RepairFrameOne(doc, history);
        string sharedId = doc.Model.Animations[0].Frames[4].Layers[0].ImageId; int images = doc.Model.Images.Count; string frame5 = Canvas(doc, 0, 5);
        // Only frame 4: the shared image is copied for it; frame 5 keeps the defect.
        var one = ProjectRepairPropagation.Propose(new(doc), 0, 4, patch);
        var summary = doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([one.Proposal!]), "Paste repair");
        Assert.Equal(1, summary.SharedImagesCopied); Assert.Equal(images + 1, doc.Model.Images.Count); Assert.Equal(frame5, Canvas(doc, 0, 5));
        Assert.Equal(sharedId, doc.Model.Animations[0].Frames[5].Layers[0].ImageId);
        history.Undo(); Assert.Equal(images, doc.Model.Images.Count);
        // Frames 2–5 and Wave together: ONE history entry; frames 4 and 5 receive identical pixels and keep sharing one image.
        var renderer = new ProjectCanvasRenderer(doc);
        var targets = new[] { (0, 2), (0, 3), (0, 4), (0, 5), (1, 0) }.Select(t => ProjectRepairPropagation.Propose(renderer, t.Item1, t.Item2, patch)).ToArray();
        Assert.All(targets, t => Assert.True(t.IsApplicable));
        int entries = history.RetainedCount; var bulk = doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan(targets.Select(t => t.Proposal!)), "Propagate repair");
        Assert.Equal(entries, history.RetainedCount); Assert.Equal(5, bulk.FramesChanged); // the undone paste was replaced by ONE new entry
        Assert.Equal(doc.Model.Animations[0].Frames[4].Layers[0].ImageId, doc.Model.Animations[0].Frames[5].Layers[0].ImageId);
        foreach (int f in new[] { 2, 4, 5 }) Assert.Equal(Canvas(doc, 0, 0), Canvas(doc, 0, f));
        Assert.Equal(Canvas(doc, 0, 0), Canvas(doc, 1, 0));
        Assert.Equal(2, new ProjectCanvasRenderer(doc).Render(0, 3).Raster.IndexAt(3 * 12 + 6)); // the conflicting pixel is untouched
        history.Undo(); Assert.NotEqual(Canvas(doc, 0, 0), Canvas(doc, 0, 4)); Assert.NotEqual(Canvas(doc, 0, 0), Canvas(doc, 1, 0));
        history.Redo(); Assert.Equal(Canvas(doc, 0, 0), Canvas(doc, 1, 0));
    }

    [Fact] public void MultiLayerTargetsUseTheShowingLayerAndReportCoveredPixels()
    {
        var (doc, history) = Fixture(); var patch = RepairFrameOne(doc, history);
        // Frame 7: the defect body (layer 1, behind) and a small "hat" image (layer 0, front) covering canvas (7,4).
        string body = RepairFixture.Image(doc, history, Defect), hat = RepairFixture.Image(doc, history, "6");
        RepairFixture.Frame(doc, 0, 7, (hat, 7, 4), (body, 3, 2)); history = new ProjectEditHistory(doc.Model);
        var result = ProjectRepairPropagation.Propose(new(doc), 0, 7, patch);
        // The source frame had one layer: the layer number is not reused; the layer showing most patch pixels (the body) receives them.
        Assert.Equal(1, result.Proposal!.TargetLayer); Assert.Equal(1, result.Classification!.Conflicts); // (7,4) shows the hat, not the defect
        Assert.Equal(2, result.Proposal.ChangedPixels);
        doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([result.Proposal]), "Paste repair");
        Assert.Equal(2, doc.Model.Animations[0].Frames[7].Layers.Count); Assert.Equal(6, new ProjectCanvasRenderer(doc).Render(0, 7).Raster.IndexAt(4 * 12 + 7)); // never flattened
    }

    [Fact] public void ReplayUsesTheRecordedReferenceAndDiffersFromChangedPixels()
    {
        var (doc, history) = Fixture(); var renderer = new ProjectCanvasRenderer(doc); var reference = renderer.Render(0, 0).Raster; var stroke = Rect(5, 3, 3, 2);
        var proposal = ProjectRegionRepair.Propose(renderer, 0, 1, reference, stroke);
        doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([proposal]), "Restore brush");
        var patch = ProjectRepairPropagation.FromProposal(new(doc), proposal, new(PatchOperationKind.RestoreBrush, "Restore brush", stroke, proposal.TargetLayer, Source: reference), null);
        Assert.True(patch.CanReplay);
        // Change the reference frame afterwards: the replay still uses the pixels the stroke read.
        var rr = new ProjectCanvasRenderer(doc); var damaged = rr.Render(0, 0).Raster.CopyIndices(); damaged[3 * 12 + 5] = 2;
        doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([ProjectRegionRepair.Propose(rr, 0, 0, CanvasRaster.FromIndices(12, 8, damaged, RepairFixture.Palette, 0), Rect(5, 3, 1, 1))]), "Damage the reference");
        var current = new ProjectCanvasRenderer(doc);
        var changed = ProjectRepairPropagation.Propose(current, 0, 3, patch); // conservative: the green at (6,3) stays
        var replay = ProjectRepairPropagation.Propose(current, 0, 3, patch, new(RepairTransferMode.ReplayOperation));
        Assert.Equal(2, changed.Proposal!.Result.IndexAt(3 * 12 + 6));
        Assert.Equal(1, replay.Proposal!.Result.IndexAt(3 * 12 + 6)); Assert.Equal(1, replay.Proposal.Result.IndexAt(3 * 12 + 5)); // recorded reference, not the damaged one
        // A fill cannot be replayed; replay is refused explicitly.
        var fill = patch with { Operations = [new(PatchOperationKind.Fill, "Fill", stroke, 0, 1)] };
        Assert.False(fill.CanReplay); Assert.Equal(PatchTargetState.Unsupported, ProjectRepairPropagation.Propose(current, 0, 3, fill, new(RepairTransferMode.ReplayOperation)).State);
    }

    [Fact] public void EntireSelectionTransfersTheWholeRegionIncludingTransparentPixels()
    {
        var (doc, history) = Fixture(); var renderer = new ProjectCanvasRenderer(doc); var selection = Rect(3, 2, 6, 3);
        var proposal = ProjectRegionRepair.Propose(renderer, 0, 1, renderer.Render(0, 0).Raster, Rect(5, 3, 3, 2));
        doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([proposal]), "Restore brush");
        var patch = ProjectRepairPropagation.FromProposal(new(doc), proposal, new(PatchOperationKind.RestoreBrush, "Restore brush", Rect(5, 3, 3, 2), 0), selection);
        Assert.Equal(18, patch.Selection!.Count); Assert.Equal(3, patch.Selection.ChangedCount); Assert.Contains((byte)0, patch.Selection.After); // transparent corners included
        var result = ProjectRepairPropagation.Propose(new(doc), 0, 2, patch, new(RepairTransferMode.EntireSelection));
        Assert.Equal(15, result.Classification!.AlreadyApplied); Assert.Equal(3, result.Classification.Compatible);
    }

    [Fact] public void IncompatiblePalettesAndHoldFramesAreRefusedWithReasons()
    {
        var (doc, history) = Fixture(); var patch = RepairFrameOne(doc, history);
        doc.Model.Animations[0].Frames.Add(new() { DurationTicks = 10, ExitFrame = -2 }); // a hold frame (no layers)
        var hold = ProjectRepairPropagation.Propose(new(doc), 0, doc.Model.Animations[0].Frames.Count - 1, patch);
        Assert.Equal(PatchTargetState.Unsupported, hold.State); Assert.Contains("pose of frame", hold.Detail);
        var other = patch with { PaletteKey = "16x16:0:0000" };
        Assert.Contains("palette", ProjectRepairPropagation.Propose(new(doc), 0, 2, other).Detail);
    }

    [Fact] public void AFailedCombinedEditChangesNothing()
    {
        // A tight index budget: copy-on-write images for the bulk edit exceed it, so validation on the snapshot fails.
        var (probe, _) = Fixture(); long used = probe.Model.Images.Sum(i => i.Indices.Bytes);
        var (doc, history) = Fixture(new ProjectLimits(TotalIndexBytes: used + 16)); var patch = RepairFrameOne(doc, history);
        var renderer = new ProjectCanvasRenderer(doc); string[] before = Enumerable.Range(0, 7).Select(f => Canvas(doc, 0, f)).ToArray(); int images = doc.Model.Images.Count, entries = history.RetainedCount;
        var proposals = new[] { 2, 3, 4 }.Select(f => ProjectRepairPropagation.Propose(renderer, 0, f, patch).Proposal!).ToArray();
        Assert.ThrowsAny<Exception>(() => doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan(proposals), "Propagate repair"));
        Assert.Equal(images, doc.Model.Images.Count); Assert.Equal(entries, history.RetainedCount);
        Assert.Equal(before, Enumerable.Range(0, 7).Select(f => Canvas(doc, 0, f)).ToArray());
    }

    [Fact] public void PropagatedRepairsSurviveSaveReopenAndCompileReadBack()
    {
        var (doc, history) = Fixture(); var patch = RepairFrameOne(doc, history); var renderer = new ProjectCanvasRenderer(doc);
        doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan(new[] { 2, 4, 5 }.Select(f => ProjectRepairPropagation.Propose(renderer, 0, f, patch).Proposal!)), "Propagate repair");
        string saved = Path.Combine(root, "saved"); doc.Save(saved); var reopened = ProjectDocument.Open(saved);
        for (int f = 0; f < 7; f++) Assert.Equal(Canvas(doc, 0, f), Canvas(reopened, 0, f));
        string acs = Path.Combine(root, "b4.acs"); AcsCompiler.Compile(reopened, acs); var compiled = new AcsCanvasRenderer(AcsDocument.Open(acs));
        var project = new ProjectCanvasRenderer(reopened);
        for (int a = 0; a < 2; a++) for (int f = 0; f < project.FrameCount(a); f++) Assert.Equal(project.Render(a, f).Raster.CopyIndices(), compiled.Render(a, f).Raster.CopyIndices());
        Assert.True(CompilationComparison.Compare(reopened, acs).Equal);
    }
}
