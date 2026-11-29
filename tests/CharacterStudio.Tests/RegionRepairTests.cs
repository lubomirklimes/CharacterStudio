using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.Tests;

public sealed class RegionRepairTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-a3-" + Guid.NewGuid().ToString("N"));
    public RegionRepairTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    // A "neck/shoulder" outline (5) around a body (1). Frame 0 is correct; the other frames carry controlled defects.
    static readonly string[] Correct = ["..55..", ".5115.", "511115", "511115"];

    static string Canvas(ProjectDocument doc, int f) => RepairFixture.Canvas(new ProjectCanvasRenderer(doc).Render(0, f));
    static CanvasMask Rect(int x, int y, int w, int h) => CanvasMask.FromRectangle(12, 8, new(x, y, x + w, y + h));

    static (ProjectDocument Doc, ProjectEditHistory History, string Good) Fixture(params (string[] Rows, int X, int Y)[] defects)
    {
        var (doc, history) = RepairFixture.Create(12, 8);
        string good = RepairFixture.Image(doc, history, Correct);
        var ids = defects.Select(d => RepairFixture.Image(doc, history, d.Rows)).ToArray();
        RepairFixture.Frame(doc, 0, 0, (good, 3, 2));
        for (int i = 0; i < defects.Length; i++) RepairFixture.Frame(doc, 0, i + 1, (ids[i], defects[i].X, defects[i].Y));
        return (doc, new ProjectEditHistory(doc.Model), good);
    }

    static RepairProposal Repair(ProjectDocument doc, int frame, CanvasMask mask, RepairOptions? options = null)
    {
        var renderer = new ProjectCanvasRenderer(doc);
        return ProjectRegionRepair.Propose(renderer, 0, frame, renderer.Render(0, 0).Raster, mask, options);
    }

    [Fact] public void LocalizedOutlineDefectIsRestoredAndNothingOutsideTheMaskChanges()
    {
        var (doc, history, _) = Fixture((["..55..", ".5115.", "511135", "511115"], 3, 2));
        string before = Canvas(doc, 1); var mask = Rect(7, 4, 2, 1);
        var proposal = Repair(doc, 1, mask);
        Assert.Equal(1, proposal.ChangedPixels); Assert.Equal(0, proposal.UnresolvedPixels); Assert.True(proposal.IsApplicable);
        doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([proposal]), "Repair");
        Assert.Equal(Canvas(doc, 0), Canvas(doc, 1));
        Assert.True(FrameComparison.Compare(proposal.Result, new ProjectCanvasRenderer(doc).Render(0, 1).Raster, new(DifferenceKind.PaletteIndex)).Identical);
        var after = Canvas(doc, 1).Split('\n'); var old = before.Split('\n');
        for (int y = 0; y < 8; y++) for (int x = 0; x < 12; x++) if (!mask.Contains(x, y)) Assert.Equal(old[y][x], after[y][x]);
    }

    [Fact] public void TransparentHoleAndUnwantedOpaquePixelUseTransparentSourcePixels()
    {
        // A hole at (4,4) and an extra pixel outside the silhouette at (3,2).
        var (doc, history, _) = Fixture((["5.55..", ".5115.", "5.1115", "511115"], 3, 2));
        var mask = Rect(3, 2, 3, 3);
        var opaqueOnly = Repair(doc, 1, mask, new(RepairCopyMode.OpaqueOnly));
        Assert.Equal('5', RepairFixture.Canvas(new ProjectCanvasRenderer(doc).Render(0, 1)).Split('\n')[2][3]);
        Assert.Equal(1, opaqueOnly.ChangedPixels); // fills the hole at (4,4), keeps the unwanted pixel
        var all = Repair(doc, 1, mask);
        Assert.Equal(2, all.ChangedPixels); // also removes the unwanted opaque pixel at (3,2)
        doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([all]), "Repair");
        Assert.Equal(Canvas(doc, 0), Canvas(doc, 1));
    }

    [Fact] public void MissingRegionGrowsTheImageAndMovesItsOffsetWithoutChangingOtherPixels()
    {
        // The defective frame is cropped to the lower two rows at a different origin; the top rows are missing.
        var (doc, history, _) = Fixture((["511115", "511115"], 3, 4));
        var proposal = Repair(doc, 1, Rect(3, 2, 6, 2));
        Assert.True(proposal.ExpandsImage); Assert.Equal(6, proposal.ChangedPixels);
        doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([proposal]), "Repair");
        var layer = doc.Model.Animations[0].Frames[1].Layers[0]; var image = doc.Model.Images.Single(i => i.Id == layer.ImageId);
        Assert.Equal((3, 2, 6, 4), (layer.X, layer.Y, (int)image.Width, (int)image.Height));
        Assert.Equal(Canvas(doc, 0), Canvas(doc, 1));
    }

    [Fact] public void DifferentCroppedOriginsMapCanvasCoordinates()
    {
        // The same artwork stored with a 2-px transparent margin, so its local coordinates differ from the reference by (2, 1).
        var (doc, history, _) = Fixture(([".........", "....55...", "...5115..", "..511135.", "..511115."], 1, 1));
        Assert.NotEqual(Canvas(doc, 0), Canvas(doc, 1));
        var proposal = Repair(doc, 1, Rect(7, 4, 1, 1)); Assert.Equal(1, proposal.ChangedPixels);
        doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([proposal]), "Repair"); Assert.Equal(Canvas(doc, 0), Canvas(doc, 1));
    }

    [Fact] public void SharedImagesAreCopiedUnlessEveryUseIsModifiedExplicitly()
    {
        var (doc, history, _) = Fixture((["..55..", ".5115.", "511135", "511115"], 3, 2));
        string defective = doc.Model.Animations[0].Frames[1].Layers[0].ImageId;
        RepairFixture.Frame(doc, 0, 2, (defective, 3, 2)); history = new ProjectEditHistory(doc.Model); // frame 2 shares the defective image
        var proposal = Repair(doc, 1, Rect(7, 4, 1, 1)); Assert.Equal(2, proposal.TargetImageUses); Assert.Contains("used 2×", proposal.Summary);
        var copy = doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([proposal]), "Repair");
        Assert.Equal(1, copy.SharedImagesCopied); Assert.Equal(defective, doc.Model.Animations[0].Frames[2].Layers[0].ImageId);
        Assert.NotEqual(Canvas(doc, 0), Canvas(doc, 2));
        history.Undo();
        var all = doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([Repair(doc, 1, Rect(7, 4, 1, 1))], modifySharedImages: true), "Repair every use");
        Assert.Equal(1, all.ImagesReplaced); Assert.Equal(Canvas(doc, 0), Canvas(doc, 2)); Assert.Equal(Canvas(doc, 0), Canvas(doc, 1));
    }

    [Fact] public void MultiLayerFramesReportCoverageOrRepairExactlyWithoutFlattening()
    {
        var (doc, history) = RepairFixture.Create(12, 8);
        string good = RepairFixture.Image(doc, history, Correct), body = RepairFixture.Image(doc, history, Correct), patch = RepairFixture.Image(doc, history, "33");
        RepairFixture.Frame(doc, 0, 0, (good, 3, 2));
        RepairFixture.Frame(doc, 0, 1, (patch, 6, 4), (body, 3, 2)); // a wrong patch in front (layer 0) over a correct body (layer 1)
        history = new ProjectEditHistory(doc.Model);
        var renderer = new ProjectCanvasRenderer(doc); var mask = Rect(6, 4, 2, 1); var source = renderer.Render(0, 0).Raster;
        var body1 = ProjectRegionRepair.Propose(renderer, 0, 1, source, mask, new(TargetLayer: 1));
        Assert.Equal(0, body1.ChangedPixels); Assert.Equal(2, body1.UnresolvedPixels); // the front patch still hides the repair
        var exact = ProjectRegionRepair.Propose(renderer, 0, 1, source, mask, new(TargetLayer: 1, ExactAcrossLayers: true));
        Assert.Equal(0, exact.UnresolvedPixels); Assert.Equal(2, exact.ChangedPixels);
        Assert.Equal(0, ProjectRegionRepair.AutoLayer(renderer.Render(0, 1), mask)); // the patch owns the visible pixels
    }

    [Fact] public void RestoreAndCloneOffsetsAndMaskRestrictions()
    {
        var (doc, history, _) = Fixture((["..55..", ".5115.", "511335", "511115"], 3, 2));
        // Non-rectangular mask: only (6,4) of the two defective pixels is selected.
        var mask = new CanvasMask(12, 8); mask.Brush(6, 4, 1, true);
        var restore = Repair(doc, 1, mask); Assert.Equal(1, restore.ChangedPixels);
        Assert.Equal('3', RepairFixture.Canvas(restore.Result).Split('\n')[4][7]);
        // Clone inside the current frame: take the pixel two to the left (offset +2, 0).
        var renderer = new ProjectCanvasRenderer(doc); var current = renderer.Render(0, 1).Raster;
        var clone = ProjectRegionRepair.Propose(renderer, 0, 1, current, Rect(6, 4, 2, 1), new(OffsetX: 2));
        Assert.Equal(2, clone.ChangedPixels); Assert.Equal("1", RepairFixture.Canvas(clone.Result).Split('\n')[4].Substring(6, 1));
        doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([clone]), "Clone");
        Assert.Equal(Canvas(doc, 0), Canvas(doc, 1));
    }

    [Fact] public void HoldFramesAndRgbaSourcesAreHandledExplicitly()
    {
        var (doc, history, _) = Fixture((["..55..", ".5115.", "511135", "511115"], 3, 2));
        RepairFixture.Frame(doc, 0, 2); history = new ProjectEditHistory(doc.Model);
        var hold = Repair(doc, 2, Rect(7, 4, 1, 1)); Assert.False(hold.IsApplicable); Assert.Contains("pose of frame 2", hold.Refusal);
        var renderer = new ProjectCanvasRenderer(doc);
        var rgba = CanvasRaster.FromRgba(renderer.Render(0, 0).Raster.ToBitmap(), 12, 8);
        Assert.Throws<ArgumentException>(() => ProjectRegionRepair.Propose(renderer, 0, 1, rgba, Rect(7, 4, 1, 1)));
        var (indexed, approximated) = ProjectRegionRepair.ToProjectPalette(rgba, doc.Model.Metadata); Assert.Equal(0, approximated);
        Assert.Equal(1, ProjectRegionRepair.Propose(renderer, 0, 1, indexed, Rect(7, 4, 1, 1)).ChangedPixels);
    }

    [Fact] public void RepeatedRepairsKeepShortVersionedImageIds()
    {
        var (doc, history, _) = Fixture((["..55..", ".5115.", "511135", "511115"], 3, 2));
        string original = doc.Model.Animations[0].Frames[1].Layers[0].ImageId;
        doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([Repair(doc, 1, Rect(7, 4, 1, 1))]), "Repair");
        Assert.Equal(original + "-v2", doc.Model.Animations[0].Frames[1].Layers[0].ImageId);
        // Damage and repair again: the next version replaces the suffix instead of growing it.
        var renderer = new ProjectCanvasRenderer(doc); var damaged = renderer.Render(0, 1).Raster.CopyIndices(); damaged[4 * 12 + 7] = 3;
        doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([ProjectRegionRepair.Propose(renderer, 0, 1, CanvasRaster.FromIndices(12, 8, damaged, RepairFixture.Palette, 0), Rect(7, 4, 1, 1))]), "Damage");
        Assert.Equal(original + "-v3", doc.Model.Animations[0].Frames[1].Layers[0].ImageId);
    }

    [Fact] public void UndoRedoSaveReopenAndCompileKeepTheRepair()
    {
        var (doc, history, _) = Fixture((["..55..", ".5115.", "511135", "511115"], 3, 2), (["511115", "511115"], 3, 4));
        string defect1 = Canvas(doc, 1), defect2 = Canvas(doc, 2);
        var proposals = new[] { Repair(doc, 1, Rect(3, 2, 6, 4)), Repair(doc, 2, Rect(3, 2, 6, 4)) };
        doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan(proposals), "Repair 2 frames");
        Assert.Equal(Canvas(doc, 0), Canvas(doc, 1)); Assert.Equal(Canvas(doc, 0), Canvas(doc, 2));
        history.Undo(); Assert.Equal(defect1, Canvas(doc, 1)); Assert.Equal(defect2, Canvas(doc, 2));
        history.Redo(); Assert.Equal(Canvas(doc, 0), Canvas(doc, 2));
        string saved = Path.Combine(root, "p"); doc.Save(saved); var reopened = ProjectDocument.Open(saved);
        Assert.Equal(Canvas(doc, 0), Canvas(reopened, 1));
        string acs = Path.Combine(root, "r.acs"); AcsCompiler.Compile(reopened, acs); var compiled = AcsDocument.Open(acs);
        var a = reopened.DecodeAnimation(0); var b = compiled.DecodeAnimation(0);
        for (int f = 0; f < a.Frames.Count; f++) Assert.Equal(a.Frames[f].ToArray(), b.Frames[f].ToArray());
    }
}
