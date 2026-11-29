using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.Tests;

public sealed class AnimationTransformTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-a2-" + Guid.NewGuid().ToString("N"));
    public AnimationTransformTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    static (ProjectDocument Doc, string Body, string Hand) TwoFrames()
    {
        var (doc, history) = RepairFixture.Create(16, 12);
        string body = RepairFixture.Image(doc, history, "1144", "1155", "6.66"); // duplicate red (1 and 4), outline 5, white 6, a transparent hole
        string hand = RepairFixture.Image(doc, history, "33", "3.");
        RepairFixture.Frame(doc, 0, 0, (hand, 6, 2), (body, 4, 3));
        RepairFixture.Frame(doc, 0, 1, (hand, 7, 1), (body, 4, 3));
        doc.Model.Animations[0].Frames[1].DurationTicks = 37; doc.Model.Animations[0].Frames[1].ExitFrame = 0; doc.Model.Animations[0].Frames[1].Branches = [0x0032_0000u];
        return (doc, body, hand);
    }

    static string Canvas(ProjectDocument doc, int a, int f) => RepairFixture.Canvas(new ProjectCanvasRenderer(doc).Render(a, f));

    [Fact] public void TranslationMovesLayersWithoutResamplingOrNewImages()
    {
        var (doc, body, hand) = TwoFrames(); var history = new ProjectEditHistory(doc.Model);
        int images = doc.Model.Images.Count; var before = doc.Model.Images.Select(i => i.Indices.Sha256).ToArray();
        var (plan, report) = ProjectAnimationTransform.Plan(new(doc), [(0, 0), (0, 1)], new(OffsetX: 3, OffsetY: -1));
        Assert.All(plan.Layers, l => Assert.Null(l.Content)); Assert.Equal(0, report.ClippedFrames);
        var summary = doc.ApplyCanvasEdit(history, plan, "Transform animation");
        Assert.Equal(4, summary.MovedOnly); Assert.Equal(0, summary.ImagesCreated + summary.ImagesReplaced);
        Assert.Equal(images, doc.Model.Images.Count); Assert.Equal(before, doc.Model.Images.Select(i => i.Indices.Sha256));
        Assert.Equal((9, 1), (doc.Model.Animations[0].Frames[0].Layers[0].X, doc.Model.Animations[0].Frames[0].Layers[0].Y));
        Assert.Equal(body, doc.Model.Animations[0].Frames[0].Layers[1].ImageId); Assert.Equal(hand, doc.Model.Animations[0].Frames[1].Layers[0].ImageId);
    }

    [Fact] public void NearestScalingKeepsIndicesDuplicatesAndTransparency()
    {
        var t = new CanvasTransform(2, OriginX: 0, OriginY: 0);
        var (x, y, w, h, visible) = t.TransformImage([1, 4, 0, 5], 2, 2, 3, 1, RepairFixture.Palette, 0);
        Assert.Equal((6, 2, 4, 4), (x, y, w, h));
        Assert.Equal(new byte[] { 1, 1, 4, 4, 1, 1, 4, 4, 0, 0, 5, 5, 0, 0, 5, 5 }, visible);
        // Half size about the image's own top-left keeps every other pixel.
        var half = new CanvasTransform(0.5, OriginX: 0, OriginY: 0).TransformImage([1, 2, 3, 4, 5, 6, 1, 2, 3, 4, 5, 6, 1, 2, 3, 4], 4, 4, 0, 0, RepairFixture.Palette, 0);
        Assert.Equal((0, 0, 2, 2), (half.X, half.Y, half.Width, half.Height)); Assert.Equal(new byte[] { 6, 2, 2, 4 }, half.Visible);
    }

    [Fact] public void MirroringIsExactAboutTheOrigin()
    {
        var t = new CanvasTransform(MirrorX: true, OriginX: 8, OriginY: 0);
        var (x, y, w, h, visible) = t.TransformImage([1, 2, 3, 4, 5, 6], 3, 2, 2, 5, RepairFixture.Palette, 0);
        Assert.Equal((11, 5, 3, 2), (x, y, w, h)); Assert.Equal(new byte[] { 3, 2, 1, 6, 5, 4 }, visible);
        var v = new CanvasTransform(MirrorY: true, OriginX: 0, OriginY: 6).TransformImage([1, 2, 3, 4, 5, 6], 3, 2, 2, 5, RepairFixture.Palette, 0);
        Assert.Equal((2, 5), (v.X, v.Y)); Assert.Equal(new byte[] { 4, 5, 6, 1, 2, 3 }, v.Visible);
    }

    [Fact] public void OriginDecidesWhereTheScaledImageLands()
    {
        byte[] px = [1, 1, 1, 1];
        Assert.Equal((4, 4), Pos(new CanvasTransform(2, OriginX: 0, OriginY: 0).TransformImage(px, 2, 2, 2, 2, RepairFixture.Palette, 0)));
        Assert.Equal((1, 1), Pos(new CanvasTransform(2, OriginX: 3, OriginY: 3).TransformImage(px, 2, 2, 2, 2, RepairFixture.Palette, 0)));
        Assert.Equal((1, 0), Pos(new CanvasTransform(2, OriginX: 3, OriginY: 4).TransformImage(px, 2, 2, 2, 2, RepairFixture.Palette, 0))); // bottom-center anchor keeps the baseline
        static (int, int) Pos((int X, int Y, int W, int H, byte[] V) r) => (r.X, r.Y);
    }

    [Fact] public void WholeAnimationUsesOneTransformAndPreservesRelativeMotion()
    {
        var (doc, _, _) = TwoFrames(); var history = new ProjectEditHistory(doc.Model);
        var t = new CanvasTransform(2, OriginX: 0, OriginY: 0, OffsetX: -4, OffsetY: -5);
        var (plan, _) = ProjectAnimationTransform.Plan(new(doc), [(0, 0), (0, 1)], t);
        var preview0 = ProjectAnimationTransform.PreviewFrame(new(doc), 0, 0, t); var preview1 = ProjectAnimationTransform.PreviewFrame(new(doc), 0, 1, t);
        doc.ApplyCanvasEdit(history, plan, "Transform animation");
        var f0 = doc.Model.Animations[0].Frames[0].Layers; var f1 = doc.Model.Animations[0].Frames[1].Layers;
        // The hand moved by (1, -1) between the frames before; after a 2× scale it moves by (2, -2).
        Assert.Equal((2, -2), (f1[0].X - f0[0].X, f1[0].Y - f0[0].Y));
        // The preview is the committed result.
        var renderer = new ProjectCanvasRenderer(doc);
        Assert.True(FrameComparison.Compare(preview0, renderer.Render(0, 0).Raster, new(DifferenceKind.PaletteIndex)).Identical);
        Assert.True(FrameComparison.Compare(preview1, renderer.Render(0, 1).Raster, new(DifferenceKind.PaletteIndex)).Identical);
        // Timing and frame metadata are unchanged.
        var frame = doc.Model.Animations[0].Frames[1]; Assert.Equal(37, frame.DurationTicks); Assert.Equal(0, frame.ExitFrame); Assert.Equal([0x0032_0000u], frame.Branches);
    }

    [Fact] public void SharedImagesAreCopiedForTheScopeAndIdenticalResultsReused()
    {
        var (doc, body, hand) = TwoFrames(); var history = new ProjectEditHistory(doc.Model);
        // Mirror only frame 1: both images are also used by frame 0, so they are copied; frame 0 keeps the originals.
        var before0 = Canvas(doc, 0, 0); int count = doc.Model.Images.Count;
        var (plan, report) = ProjectAnimationTransform.Plan(new(doc), [(0, 1)], new(MirrorX: true, OriginX: 8));
        Assert.Equal(2, report.SharedImages);
        var summary = doc.ApplyCanvasEdit(history, plan, "Mirror frame");
        Assert.Equal(2, summary.ImagesCreated); Assert.Equal(0, summary.ImagesReplaced); Assert.Equal(count + 2, doc.Model.Images.Count);
        Assert.Equal(before0, Canvas(doc, 0, 0)); Assert.Equal(body, doc.Model.Animations[0].Frames[0].Layers[1].ImageId);
        Assert.NotEqual(body, doc.Model.Animations[0].Frames[1].Layers[1].ImageId);
        history.Undo(); Assert.Equal(count, doc.Model.Images.Count); Assert.Equal(body, doc.Model.Animations[0].Frames[1].Layers[1].ImageId);
        // Whole animation: every use is in scope with the same result, so each image is replaced in place (no orphan, no copy).
        var (all, allReport) = ProjectAnimationTransform.Plan(new(doc), [(0, 0), (0, 1)], new(MirrorX: true, OriginX: 8));
        Assert.Equal(0, allReport.SharedImages);
        var replaced = doc.ApplyCanvasEdit(history, all, "Mirror animation");
        Assert.Equal(2, replaced.ImagesReplaced); Assert.Equal(0, replaced.ImagesCreated); Assert.Equal(count, doc.Model.Images.Count);
        Assert.Equal(doc.Model.Animations[0].Frames[0].Layers[1].ImageId, doc.Model.Animations[0].Frames[1].Layers[1].ImageId);
        Assert.DoesNotContain(doc.Model.Images, i => i.Id == body);
    }

    [Fact] public void CopiesOfTheSameResultAreSharedAndOutOfScopeUsesKeepTheOriginal()
    {
        var (doc, history) = RepairFixture.Create(16, 12);
        string image = RepairFixture.Image(doc, history, "12", "34");
        for (int f = 0; f < 3; f++) RepairFixture.Frame(doc, 0, f, (image, 2, 2));
        history = new ProjectEditHistory(doc.Model);
        var (plan, _) = ProjectAnimationTransform.Plan(new(doc), [(0, 0), (0, 1)], new(2, OriginX: 0, OriginY: 0));
        var summary = doc.ApplyCanvasEdit(history, plan, "Scale");
        Assert.Equal(1, summary.ImagesCreated); Assert.Equal(1, summary.ReusedResults);
        Assert.Equal(doc.Model.Animations[0].Frames[0].Layers[0].ImageId, doc.Model.Animations[0].Frames[1].Layers[0].ImageId);
        Assert.Equal(image, doc.Model.Animations[0].Frames[2].Layers[0].ImageId);
    }

    [Fact] public void MouthOverlaysFollowTheTransform()
    {
        var (doc, history) = RepairFixture.Create(16, 12);
        string body = RepairFixture.Image(doc, history, "1111", "1111"), mouth = RepairFixture.Image(doc, history, "55.");
        RepairFixture.Frame(doc, 0, 0, (body, 4, 4));
        doc.SetMouthOverlay(0, 0, MouthShape.Wide1, mouth, 5, 6, false);
        doc.SetMouthOverlay(0, 0, MouthShape.Closed, mouth, 4, 5, true);
        history = new ProjectEditHistory(doc.Model);
        var (plan, report) = ProjectAnimationTransform.Plan(new(doc), [(0, 0)], new(MirrorX: true, OriginX: 8));
        Assert.Equal(2, report.MouthOverlays);
        doc.ApplyCanvasEdit(history, plan, "Mirror");
        var records = MouthOverlayRecords.Read(doc.Model.Animations[0].Frames[0].MouthRecords);
        var wide = records.Single(r => r.Type == (byte)MouthShape.Wide1); var image = doc.Model.Images[wide.Image];
        Assert.Equal((8, 6), ((int)wide.X, (int)wide.Y)); // 16 − 5 − 3
        Assert.Equal(new byte[] { 0, 5, 5 }, new ProjectCanvasRenderer(doc).Pixels(image.Id).Visible);
        var closed = records.Single(r => r.Type == (byte)MouthShape.Closed); Assert.Equal(1, closed.ReplaceFlag); Assert.Equal((9, 5), ((int)closed.X, (int)closed.Y));
        Assert.Equal(wide.Image, closed.Image); // the same mirrored mouth image is reused
        // The rendered mouth frame matches the mirrored layout.
        var rendered = doc.DecodeMouthFrame(0, 0, MouthShape.Wide1).Bitmap.ToArray(); Assert.Equal(255, rendered[(6 * 16 + 9) * 4 + 3]);
    }

    [Fact] public void ClippingIsReportedNotSilentlyRemoved()
    {
        var (doc, _, _) = TwoFrames();
        var (plan, report) = ProjectAnimationTransform.Plan(new(doc), [(0, 0), (0, 1)], new(OffsetX: 12));
        Assert.Equal(2, report.ClippedFrames); Assert.True(report.ClippedPixels > 0); Assert.Contains("right", report.ClippedSides);
        Assert.Contains("outside the canvas", report.ToString());
        // The pixels stay in the images: translating back restores the original canvas exactly.
        var history = new ProjectEditHistory(doc.Model); string original = Canvas(doc, 0, 0);
        doc.ApplyCanvasEdit(history, plan, "Move");
        var (back, _) = ProjectAnimationTransform.Plan(new(doc), [(0, 0), (0, 1)], new(OffsetX: -12)); doc.ApplyCanvasEdit(history, back, "Move back");
        Assert.Equal(original, Canvas(doc, 0, 0));
    }

    [Fact] public void SmoothReductionUsesOnlyExistingPaletteEntries()
    {
        var (doc, history) = RepairFixture.Create(16, 16);
        string image = RepairFixture.Image(doc, history, "55555555", "51111115", "51122115", "51122115", "51111115", "55555555");
        RepairFixture.Frame(doc, 0, 0, (image, 2, 2)); history = new ProjectEditHistory(doc.Model);
        var palette = doc.Model.Metadata.Palette.ToArray();
        var (plan, _) = ProjectAnimationTransform.Plan(new(doc), [(0, 0)], new(0.5, OriginX: 2, OriginY: 2, Method: ScaleMethod.Smooth));
        doc.ApplyCanvasEdit(history, plan, "Shrink");
        Assert.Equal(palette, doc.Model.Metadata.Palette);
        var pixels = new ProjectCanvasRenderer(doc).Pixels(doc.Model.Animations[0].Frames[0].Layers[0].ImageId);
        Assert.Equal((4, 3), (pixels.Width, pixels.Height)); Assert.All(pixels.Visible, v => Assert.True(v < palette.Length));
        Assert.Contains((byte)5, pixels.Visible); // the dark outline survives the reduction
    }

    [Fact] public void UndoRedoSaveReopenAndCompileRoundTrip()
    {
        var (doc, _, _) = TwoFrames(); var history = new ProjectEditHistory(doc.Model);
        string original0 = Canvas(doc, 0, 0), original1 = Canvas(doc, 0, 1);
        var (plan, _) = ProjectAnimationTransform.Plan(new(doc), [(0, 0), (0, 1)], new(1.5, true, false, 8, 9, 1, 0));
        doc.ApplyCanvasEdit(history, plan, "Transform animation");
        string after0 = Canvas(doc, 0, 0), after1 = Canvas(doc, 0, 1); Assert.NotEqual(original0, after0);
        history.Undo(); Assert.Equal(original0, Canvas(doc, 0, 0)); Assert.Equal(original1, Canvas(doc, 0, 1));
        history.Redo(); Assert.Equal(after0, Canvas(doc, 0, 0)); Assert.Equal(after1, Canvas(doc, 0, 1));
        string saved = Path.Combine(root, "saved"); doc.Save(saved); var reopened = ProjectDocument.Open(saved);
        Assert.Equal(after0, Canvas(reopened, 0, 0)); Assert.Equal(after1, Canvas(reopened, 0, 1));
        string acs = Path.Combine(root, "t.acs"); AcsCompiler.Compile(reopened, acs); var compiled = AcsDocument.Open(acs);
        var expected = reopened.DecodeAnimation(0); var actual = compiled.DecodeAnimation(0);
        for (int f = 0; f < expected.Frames.Count; f++) Assert.Equal(expected.Frames[f].ToArray(), actual.Frames[f].ToArray());
        Assert.Equal(expected.DurationsMs, actual.DurationsMs);
    }
}
