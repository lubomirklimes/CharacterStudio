using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.Tests;

/// <summary>B5 color matching, selection combination, lasso, and indexed-aware Replace Color on synthetic mouth artwork: a dark outline (5)
/// with embedded bright pixels (6), intentional white eye highlights (6) outside the mouth, duplicate palette colors (1 and 4 are both red)
/// and transparency.</summary>
public sealed class ColorEditingTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-b5-" + Guid.NewGuid().ToString("N"));
    public ColorEditingTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    //                      x: 0123456789AB
    static readonly string[] Face =
    [
        "............",
        ".555....555.",
        ".565....565.", // eye highlights (2,2) and (9,2): intentional
        ".555....555.",
        "..55556555..", // a bright pixel in the mouth outline at (6,4)
        "..51141115..", // a duplicate red (4) at (5,5)
        "..55555565..", // another bright pixel at (8,6)
        "............",
    ];
    static readonly string[] FaceMoved = // the same face one frame later: the bright pixel sits elsewhere
    [
        "............",
        ".555....555.",
        ".565....565.",
        ".555....555.",
        "..55555555..",
        "..51111115..",
        "..55655555..", // bright at (4,6) only
        "............",
    ];
    static CanvasMask Mouth => CanvasMask.FromRectangle(12, 8, new(2, 4, 10, 7));
    static CanvasRaster FromRows(string[] rows)
    {
        var indices = new byte[12 * 8];
        for (int y = 0; y < 8; y++) for (int x = 0; x < 12; x++) indices[y * 12 + x] = rows[y][x] == '.' ? (byte)0 : (byte)(rows[y][x] - '0');
        return CanvasRaster.FromIndices(12, 8, indices, RepairFixture.Palette, 0);
    }
    static int[] Pixels(CanvasMask m) => m.Pixels().ToArray();
    static int P(int x, int y) => y * 12 + x;

    [Fact] public void ExactIndexExactRgbSimilarAndTransparentMatchingAreDistinct()
    {
        var face = FromRows(Face);
        var white = ColorMatching.Sample(face, P(6, 4), ColorMatchMode.ExactIndex);
        Assert.Equal([P(6, 4), P(8, 6)], Pixels(ColorMatching.Select(face, white, Mouth))); // the eye highlights outside the mouth are untouched
        Assert.Equal(4, ColorMatching.Select(face, white).Count);
        var red = ColorMatching.Sample(face, P(4, 5), ColorMatchMode.ExactIndex);
        Assert.DoesNotContain(P(5, 5), Pixels(ColorMatching.Select(face, red))); // index 4 shows the same red but is another index
        var redRgb = ColorMatching.Sample(face, P(4, 5), ColorMatchMode.ExactRgb);
        Assert.Contains(P(5, 5), Pixels(ColorMatching.Select(face, redRgb)));
        // Similar: dark outline 0x202020 to white is 386 apart; a tolerance of 40 around white selects only white.
        var similar = ColorMatching.Sample(face, P(6, 4), ColorMatchMode.Similar, 40);
        Assert.Equal(4, ColorMatching.Select(face, similar).Count);
        Assert.Equal(24, ColorMatching.Select(face, similar with { Tolerance = 400 }, Mouth).Count); // every opaque mouth pixel is within 400 of white
        Assert.Equal(386.0, Math.Round(ColorMatching.Distance(0x202020, 0xFFFFFF)));
        // A transparent sample is always a transparency rule; hidden RGB under transparency is never used.
        var clear = ColorMatching.Sample(face, P(0, 0), ColorMatchMode.ExactRgb);
        Assert.Equal(ColorMatchMode.Transparent, clear.Mode); Assert.Equal(96 - face.CopyIndices().Count(i => i != 0), ColorMatching.Select(face, clear).Count);
    }

    [Fact] public void MagicWandConnectivityLimitsAndSelectionCombination()
    {
        // Two white pixels touching only diagonally.
        var indices = new byte[12 * 8]; indices[P(3, 3)] = 6; indices[P(4, 4)] = 6; indices[P(9, 1)] = 6;
        var raster = CanvasRaster.FromIndices(12, 8, indices, RepairFixture.Palette, 0); var rule = ColorMatching.Sample(raster, P(3, 3), ColorMatchMode.ExactIndex);
        Assert.Equal([P(3, 3)], Pixels(ColorMatching.SelectContiguous(raster, P(3, 3), rule)));
        Assert.Equal([P(3, 3), P(4, 4)], Pixels(ColorMatching.SelectContiguous(raster, P(3, 3), rule, eightConnected: true)));
        Assert.Empty(Pixels(ColorMatching.SelectContiguous(raster, P(3, 3), rule, CanvasMask.FromRectangle(12, 8, new(4, 4, 6, 6)), true))); // seed outside the limit
        Assert.Equal([P(4, 4)], Pixels(ColorMatching.SelectContiguous(raster, P(4, 4), rule, CanvasMask.FromRectangle(12, 8, new(4, 4, 6, 6)), true)));
        var a = CanvasMask.FromRectangle(12, 8, new(0, 0, 6, 4)); var b = CanvasMask.FromRectangle(12, 8, new(3, 2, 9, 6));
        Assert.Equal(24 + 24 - 6, a.Combine(b, SelectionCombine.Add).Count); Assert.Equal(6, a.Combine(b, SelectionCombine.Intersect).Count);
        Assert.Equal(18, a.Combine(b, SelectionCombine.Subtract).Count); Assert.Equal(24, a.Combine(b, SelectionCombine.Replace).Count);
        Assert.Equal(96 - 24, a.Invert().Count); Assert.True(a.Invert().Invert().Pixels().SequenceEqual(a.Pixels()));
    }

    [Fact] public void LassoSelectsThePolygonInsideAndItsOutline()
    {
        var square = CanvasMask.FromPolygon(12, 8, [(2, 2), (6, 2), (6, 6), (2, 6)]);
        Assert.Equal(new BoundsRect(2, 2, 7, 7), square.Bounds); Assert.True(square.Contains(4, 4)); Assert.False(square.Contains(7, 4));
        var triangle = CanvasMask.FromPolygon(12, 8, [(0.5, 0.5), (10.5, 0.5), (0.5, 7.5)]);
        Assert.True(triangle.Contains(1, 1)); Assert.False(triangle.Contains(10, 7)); Assert.True(triangle.Count < 60);
    }

    static (ProjectDocument Doc, ProjectEditHistory History) Project()
    {
        var doc = ProjectDocument.CreateAuthored(12, 8, RepairFixture.Palette, 0); var history = new ProjectEditHistory(doc.Model);
        string face = RepairFixture.Image(doc, history, Face), moved = RepairFixture.Image(doc, history, FaceMoved), shared = RepairFixture.Image(doc, history, Face);
        string sticker = RepairFixture.Image(doc, history, "6", "6"); // a small front layer with white pixels at (8,5)-(8,6)
        RepairFixture.Frame(doc, 0, 0, (face, 0, 0)); RepairFixture.Frame(doc, 0, 1, (moved, 0, 0)); RepairFixture.Frame(doc, 0, 2, (shared, 0, 0)); RepairFixture.Frame(doc, 0, 3, (shared, 0, 0));
        RepairFixture.Frame(doc, 0, 4, (sticker, 8, 5), (face, 0, 0));
        return (doc, new ProjectEditHistory(doc.Model));
    }

    static ColorReplacement BrightInMouth(int target = 5) => new(new(ColorMatchMode.ExactIndex, 6, 0xFFFFFF), ColorSource.VisibleFrame, Mouth, ColorTarget.Index, target, LimitName: "Mouth");

    [Fact] public void ReplaceColorEvaluatesTheRuleInEveryFrameIndependentlyAndKeepsTheEyes()
    {
        var (doc, history) = Project(); var renderer = new ProjectCanvasRenderer(doc);
        var r0 = ProjectColorEditing.ProposeReplace(renderer, 0, 0, BrightInMouth()); var r1 = ProjectColorEditing.ProposeReplace(renderer, 0, 1, BrightInMouth());
        Assert.Equal([P(6, 4), P(8, 6)], Pixels(r0.Matches)); Assert.Equal([P(4, 6)], Pixels(r1.Matches)); // each frame's own bright pixels
        doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([r0.Proposal!, r1.Proposal!]), "Replace color in 2 frames");
        var f0 = new ProjectCanvasRenderer(doc).Render(0, 0).Raster; var f1 = new ProjectCanvasRenderer(doc).Render(0, 1).Raster;
        Assert.Equal(5, f0.IndexAt(P(6, 4))); Assert.Equal(5, f0.IndexAt(P(8, 6))); Assert.Equal(5, f1.IndexAt(P(4, 6)));
        Assert.Equal(6, f0.IndexAt(P(2, 2))); Assert.Equal(6, f0.IndexAt(P(9, 2))); Assert.Equal(6, f1.IndexAt(P(2, 2))); // eye highlights unchanged
        Assert.Equal(4, f0.IndexAt(P(5, 5))); // other content untouched
        Assert.Equal(RepairFixture.Palette, doc.Model.Metadata.Palette); // the palette never changes
        history.Undo(); Assert.Equal(6, new ProjectCanvasRenderer(doc).Render(0, 0).Raster.IndexAt(P(6, 4))); Assert.Equal(6, new ProjectCanvasRenderer(doc).Render(0, 1).Raster.IndexAt(P(4, 6)));
    }

    [Fact] public void OwnerLayerPolicyLayerRestrictionTransparentAndReferenceTargets()
    {
        var (doc, history) = Project(); var renderer = new ProjectCanvasRenderer(doc);
        // Frame 4: the sticker (layer 0, front) shows white at (8,5) and (8,6); the face (layer 1) has white at (6,4).
        var owner = ProjectColorEditing.ProposeReplace(renderer, 0, 4, BrightInMouth());
        Assert.Equal([0, 1], owner.Layers); Assert.Equal(3, owner.Matches.Count); Assert.Equal(3, owner.Proposal!.ChangedPixels);
        var faceOnly = ProjectColorEditing.ProposeReplace(renderer, 0, 4, BrightInMouth(), restrictLayer: 1);
        Assert.Equal(2, faceOnly.SkippedOtherLayers); Assert.Equal([1], faceOnly.Layers); Assert.Equal(1, faceOnly.Proposal!.ChangedPixels);
        doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([owner.Proposal]), "Replace color");
        Assert.Equal(2, doc.Model.Animations[0].Frames[4].Layers.Count); // never flattened
        var after = new ProjectCanvasRenderer(doc).Render(0, 4);
        Assert.Equal(0, after.Owner[P(8, 5)]); Assert.Equal(5, after.Raster.IndexAt(P(8, 5)));
        // Transparent target removes; reference target copies the reference's indices.
        var remove = ProjectColorEditing.ProposeReplace(new(doc), 0, 0, BrightInMouth() with { Target = ColorTarget.Transparent });
        Assert.False(remove.Proposal!.Result.IsOpaque(P(6, 4)));
        var reference = FromRows(FaceMoved);
        var fromReference = ProjectColorEditing.ProposeReplace(new(doc), 0, 0, BrightInMouth() with { Target = ColorTarget.Reference, Reference = reference });
        Assert.Equal(5, fromReference.Proposal!.Result.IndexAt(P(6, 4))); Assert.Equal(5, fromReference.Proposal.Result.IndexAt(P(8, 6)));
        Assert.Throws<ArgumentException>(() => ProjectColorEditing.ProposeReplace(new(doc), 0, 0, BrightInMouth(99)));
    }

    [Fact] public void SharedImagesAreCopiedAndTheEditSurvivesSaveReopenAndCompile()
    {
        var (doc, history) = Project(); string sharedId = doc.Model.Animations[0].Frames[3].Layers[0].ImageId;
        var r = ProjectColorEditing.ProposeReplace(new(doc), 0, 2, BrightInMouth());
        var summary = doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([r.Proposal!]), "Replace color");
        Assert.Equal(1, summary.SharedImagesCopied); Assert.Equal(sharedId, doc.Model.Animations[0].Frames[3].Layers[0].ImageId);
        Assert.Equal(6, new ProjectCanvasRenderer(doc).Render(0, 3).Raster.IndexAt(P(6, 4)));
        string saved = Path.Combine(root, "saved"); doc.Save(saved); var reopened = ProjectDocument.Open(saved);
        Assert.Equal(5, new ProjectCanvasRenderer(reopened).Render(0, 2).Raster.IndexAt(P(6, 4)));
        string acs = Path.Combine(root, "b5.acs"); AcsCompiler.Compile(reopened, acs);
        var compiled = new AcsCanvasRenderer(AcsDocument.Open(acs)); var project = new ProjectCanvasRenderer(reopened);
        for (int f = 0; f < 5; f++) Assert.Equal(project.Render(0, f).Raster.CopyIndices(), compiled.Render(0, f).Raster.CopyIndices());
        Assert.Equal(RepairFixture.Palette, compiled.Palette.ToArray());
    }
}
