using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.Tests;

/// <summary>B1–B3 portable building blocks: brush footprints and mask operations, bitmap editing through the repair commit path,
/// region presets, the read-only ACS canvas renderer and indexed mouth-overlay compositing.</summary>
public sealed class EditingWorkspaceCoreTests
{
    // Index 1 and 4 are both pure red (duplicate colors stay distinct indices); 6 is the transparent key in KeyedProject.
    static readonly uint[] Palette = [0x000000, 0xFF0000, 0x00FF00, 0x0000FF, 0xFF0000, 0x202020, 0xFFFFFF];

    static string Image(ProjectDocument doc, ProjectEditHistory history, string[] rows, byte key)
    {
        int w = rows[0].Length, h = rows.Length; var visible = new byte[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) visible[y * w + x] = rows[y][x] == '.' ? key : (byte)(rows[y][x] - '0');
        return doc.AddIndexedImage(history, w, h, visible);
    }

    /// <summary>12×8 canvas, transparent index <paramref name="key"/>; frame 1: back layer (2) and a cropped front layer (1);
    /// frame 2 reuses the back image (shared).</summary>
    static (ProjectDocument Doc, ProjectEditHistory History) Project(byte key = 6)
    {
        var doc = ProjectDocument.CreateAuthored(12, 8, Palette, key); var history = new ProjectEditHistory(doc.Model);
        string back = Image(doc, history, ["2222", "2222", "2222", "2222"], key), front = Image(doc, history, ["33", "33"], key);
        var a = doc.Model.Animations[0]; a.Frames.Clear();
        a.Frames.Add(new() { DurationTicks = 10, ExitFrame = -2, Layers = [new() { ImageId = front, X = 3, Y = 3 }, new() { ImageId = back, X = 2, Y = 2 }] });
        a.Frames.Add(new() { DurationTicks = 10, ExitFrame = -2, Layers = [new() { ImageId = back, X = 2, Y = 2 }] });
        return (doc, new ProjectEditHistory(doc.Model));
    }

    static byte At(CanvasRaster r, int x, int y) => (byte)r.IndexAt(y * r.Width + x);

    [Fact] public void SquareAndRoundFootprintsAndMaskResizeAndRuns()
    {
        Assert.Equal(25, CanvasMask.Footprint(5, BrushShape.Square).Count()); Assert.Equal(21, CanvasMask.Footprint(5, BrushShape.Round).Count()); // round omits the corners
        Assert.Single(CanvasMask.Footprint(1, BrushShape.Round)); Assert.Equal(4, CanvasMask.Footprint(2).Count());
        var mask = new CanvasMask(16, 16); mask.Brush(5, 5, 3, true, BrushShape.Square); Assert.Equal(new BoundsRect(4, 4, 7, 7), mask.Bounds); Assert.True(mask.IsRectangle);
        // An irregular L-shaped mask keeps its shape when resized (scaled) and survives run-length encoding.
        var l = new CanvasMask(16, 16); l.SetRectangle(new(2, 2, 4, 6), true); l.SetRectangle(new(2, 4, 6, 6), true); Assert.False(l.IsRectangle);
        var big = l.Resized(new(2, 2, 10, 10)); Assert.Equal(new BoundsRect(2, 2, 10, 10), big.Bounds); Assert.True(big.Contains(3, 3)); Assert.False(big.Contains(8, 3)); Assert.True(big.Contains(8, 8));
        var restored = CanvasMask.FromRuns(16, 16, big.ToRuns()); Assert.Equal(big.Count, restored.Count); Assert.Equal(big.Bounds, restored.Bounds);
        Assert.Throws<ArgumentException>(() => CanvasMask.FromRuns(16, 16, [10]));
        Assert.Throws<ArgumentException>(() => CanvasMask.FromRuns(16, 16, [-1, 257]));
        // Interpolated strokes leave no gaps.
        var stroke = new CanvasMask(32, 8); stroke.Stroke(0, 3, 31, 3, 1, true); Assert.Equal(32, stroke.Count);
    }

    [Fact] public void PaintWritesTheIndexIntoTheSelectedLayerAndGrowsItsImage()
    {
        var (doc, history) = Project(); var renderer = new ProjectCanvasRenderer(doc);
        var before = renderer.Render(0, 0).Raster.CopyIndices();
        // Paint index 4 (red, a duplicate of 1) into the BACK layer outside its 4×4 image: the image grows, offset moves, the front stays.
        var region = CanvasMask.FromRectangle(12, 8, new(0, 0, 2, 1));
        var proposal = ProjectBitmapEditing.ProposePaint(renderer, 0, 0, 1, region, 4);
        Assert.True(proposal.IsApplicable); Assert.True(proposal.ExpandsImage); Assert.Equal(2, proposal.ChangedPixels);
        doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([proposal]), "Brush");
        var after = new ProjectCanvasRenderer(doc).Render(0, 0).Raster;
        Assert.Equal(4, At(after, 0, 0)); Assert.Equal(4, At(after, 1, 0));
        for (int i = 0; i < before.Length; i++) if (i != 0 && i != 1) Assert.Equal(before[i], after.IndexAt(i)); // nothing else changed
        var back = doc.Model.Animations[0].Frames[0].Layers[1]; Assert.Equal((0, 0), (back.X, back.Y));
        // The back image was shared with frame 2: frame 2 keeps the original (copy-on-write).
        Assert.Equal(6, At(new ProjectCanvasRenderer(doc).Render(0, 1).Raster, 0, 0));
        Assert.NotEqual(doc.Model.Animations[0].Frames[1].Layers[0].ImageId, back.ImageId);
        history.Undo(); Assert.Equal(before, new ProjectCanvasRenderer(doc).Render(0, 0).Raster.CopyIndices());
    }

    [Fact] public void EraserWritesTheActualTransparentIndexAndRevealsTheLayerBehind()
    {
        var (doc, history) = Project(key: 6); var renderer = new ProjectCanvasRenderer(doc);
        Assert.Equal(3, At(renderer.Render(0, 0).Raster, 3, 3));
        var proposal = ProjectBitmapEditing.ProposePaint(renderer, 0, 0, 0, CanvasMask.FromRectangle(12, 8, new(3, 3, 4, 4)), 6);
        doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([proposal]), "Eraser");
        var after = new ProjectCanvasRenderer(doc).Render(0, 0).Raster;
        Assert.Equal(2, At(after, 3, 3)); // the back layer shows through the erased front pixel
        var front = new ProjectCanvasRenderer(doc).Pixels(doc.Model.Animations[0].Frames[0].Layers[0].ImageId); Assert.Equal(6, front.Visible[0]); // key 6, not 0
        Assert.Throws<ArgumentException>(() => ProjectBitmapEditing.ProposePaint(renderer, 0, 0, 0, CanvasMask.All(12, 8), 99)); // no such palette entry
    }

    [Fact] public void FillUsesOneLayerAndStopsAtTheSelectionShapesMatchThePixelEditor()
    {
        var (doc, _) = Project(); var renderer = new ProjectCanvasRenderer(doc);
        // Filling the back layer's index 2 region: the front layer (composite 3) does not stop it, the layer index does.
        var region = ProjectBitmapEditing.FillRegion(renderer, 0, 0, 1, 2, 2); Assert.Equal(16, region.Count);
        var limit = CanvasMask.FromRectangle(12, 8, new(0, 0, 4, 8)); Assert.Equal(8, ProjectBitmapEditing.FillRegion(renderer, 0, 0, 1, 2, 2, limit).Count);
        // Transparent fill outside the image reaches the canvas edge (4-connected), excluding the image.
        Assert.Equal(12 * 8 - 16, ProjectBitmapEditing.FillRegion(renderer, 0, 0, 1, 0, 0).Count);
        Assert.Equal(6, ProjectBitmapEditing.Shape(12, 8, "line", 0, 0, 5, 0).Count);
        Assert.Equal(12, ProjectBitmapEditing.Shape(12, 8, "rectangle", 0, 0, 3, 3).Count);
        Assert.Equal(16, ProjectBitmapEditing.Shape(12, 8, "filled", 0, 0, 3, 3).Count);
        Assert.Equal(4, ProjectBitmapEditing.Shape(12, 8, "filled", 0, 0, 3, 3, CanvasMask.FromRectangle(12, 8, new(0, 0, 2, 2))).Count);
    }

    [Fact] public void EyedropperKeepsActualIndicesOwnersAndApproximatesRgbaReferences()
    {
        var (doc, history) = Project(); var renderer = new ProjectCanvasRenderer(doc);
        doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan([ProjectBitmapEditing.ProposePaint(renderer, 0, 0, 1, CanvasMask.FromRectangle(12, 8, new(2, 2, 3, 3)), 4)]), "Paint");
        renderer = new ProjectCanvasRenderer(doc);
        var duplicate = ProjectBitmapEditing.Sample(renderer, 0, 0, 1, SampleSource.Composite, 2, 2); Assert.Equal(4, duplicate.Index); Assert.Equal(1, duplicate.Layer); // not index 1 (same red)
        var front = ProjectBitmapEditing.Sample(renderer, 0, 0, 1, SampleSource.Composite, 3, 3); Assert.Equal(3, front.Index); Assert.Equal(0, front.Layer);
        var under = ProjectBitmapEditing.Sample(renderer, 0, 0, 1, SampleSource.SelectedLayer, 3, 3); Assert.Equal(2, under.Index); // the selected (back) layer under the front
        var empty = ProjectBitmapEditing.Sample(renderer, 0, 0, 1, SampleSource.Composite, 11, 7); Assert.True(empty.Transparent); Assert.Equal(6, empty.Index);
        var rgba = new byte[12 * 8 * 4]; rgba[0] = 250; rgba[1] = 10; rgba[2] = 5; rgba[3] = 255;
        var reference = CanvasRaster.FromRgba(RgbaBitmap.Adopt(12, 8, rgba), 12, 8);
        var mapped = ProjectBitmapEditing.Sample(renderer, 0, 0, 1, SampleSource.Reference, 0, 0, reference); Assert.True(mapped.Approximated); Assert.Equal(0xFF0000, mapped.Rgb);
        Assert.True(ProjectBitmapEditing.Sample(renderer, 0, 0, 1, SampleSource.Reference, 1, 0, reference).Transparent);
        Assert.Equal(Palette, doc.Model.Metadata.Palette); // sampling never edits the palette
    }

    [Fact] public void RegionPresetsAreHistoryEditsValidatedSavedAndOptional()
    {
        var (doc, history) = Project(); string dir = Path.Combine(Path.GetTempPath(), "as-presets-" + Guid.NewGuid().ToString("N"));
        try
        {
            doc.Save(dir); Assert.DoesNotContain("regionPresets", File.ReadAllText(Path.Combine(dir, ProjectStore.ManifestName))); // backwards compatible: absent when empty
            var mask = new CanvasMask(12, 8); mask.SetRectangle(new(1, 1, 3, 5), true); mask.SetRectangle(new(1, 4, 6, 5), true);
            var head = ProjectDocument.CreateRegionPreset(doc.NewRegionPresetId(), "Neck", mask);
            var hat = ProjectDocument.CreateRegionPreset("region-hat", "Hat", CanvasMask.FromRectangle(12, 8, new(2, 0, 9, 2)));
            Assert.Null(head.Rectangle); Assert.NotNull(head.Runs); Assert.Equal([2, 0, 7, 2], hat.Rectangle!);
            Assert.True(doc.SetRegionPresets(history, [head, hat], "Save regions")); Assert.Equal(2, doc.RegionPresets.Count);
            history.Undo(); Assert.Empty(doc.RegionPresets); Assert.Null(doc.Model.RegionPresets); history.Redo(); Assert.Equal(2, doc.RegionPresets.Count);
            string saved = Path.Combine(dir, "v2"); doc.Save(saved); var reopened = ProjectDocument.Open(saved);
            var loaded = ProjectDocument.RegionPresetMask(reopened.RegionPresets[0], 12, 8, out var problem)!; Assert.Null(problem); Assert.Equal(mask.Count, loaded.Count); Assert.True(loaded.Contains(5, 4));
            Assert.Null(ProjectDocument.RegionPresetMask(reopened.RegionPresets[1], 24, 16, out problem)); Assert.Contains("12×8", problem);
            // Invalid presets are refused before history: duplicate IDs, a rectangle outside its canvas, runs not covering the canvas.
            var bad = ProjectDocument.Copy(hat); bad.Rectangle = [10, 0, 5, 1];
            Assert.Throws<AcsFormatException>(() => doc.SetRegionPresets(history, [bad], "bad"));
            Assert.Throws<AcsFormatException>(() => doc.SetRegionPresets(history, [hat, hat], "dup"));
            var runs = ProjectDocument.Copy(head); runs.Runs = [1, 2];
            Assert.Throws<AcsFormatException>(() => doc.SetRegionPresets(history, [runs], "runs"));
            Assert.Equal(2, doc.RegionPresets.Count);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact] public void ReadOnlyAcsRendererEqualsTheProjectRendererAndMouthCompositingMatchesTheMousePreview()
    {
        var (doc, history) = Project(key: 0);
        string mouth = Image(doc, history, ["55", "55"], 0); var body = doc.Model.Animations[0].Frames[0];
        doc.SetMouthOverlay(0, 0, MouthShape.Wide2, mouth, 4, 4, false);
        doc.SetMouthOverlay(0, 0, MouthShape.Closed, mouth, 2, 5, true); // Replace Body omits layer 0
        string dir = Path.Combine(Path.GetTempPath(), "as-acs-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        try
        {
            string acs = Path.Combine(dir, "c.acs"); AcsCompiler.Compile(doc, acs);
            var project = new ProjectCanvasRenderer(doc); var read = new AcsCanvasRenderer(AcsDocument.Open(acs));
            Assert.True(read.IsReadOnly); Assert.Equal(project.AnimationCount, read.AnimationCount);
            for (int f = 0; f < 2; f++) Assert.Equal(project.Render(0, f).Raster.CopyIndices(), read.Render(0, f).Raster.CopyIndices());
            foreach (var shape in new[] { MouthShape.Wide2, MouthShape.Closed })
            {
                var indexed = project.RenderMouth(0, 0, shape, false);
                Assert.Equal(doc.DecodeMouthFrame(0, 0, shape).Bitmap.ToArray(), indexed.Raster.ToBitmap().ToArray()); // same pixels as the existing mouth renderer
                Assert.Equal(indexed.Raster.CopyIndices(), read.RenderMouth(0, 0, shape, false).Raster.CopyIndices());
            }
            Assert.Equal(5, At(project.RenderMouth(0, 0, MouthShape.Wide2, true).Raster, 4, 4)); Assert.Equal(0, At(project.RenderMouth(0, 0, MouthShape.Wide2, true).Raster, 3, 3));
            Assert.NotEqual(3, At(project.RenderMouth(0, 0, MouthShape.Closed, false).Raster, 3, 3)); // front layer omitted by Replace Body
            var missing = Assert.Throws<NotSupportedException>(() => project.RenderMouth(0, 0, MouthShape.Narrow, false)); Assert.Contains("no Narrow mouth overlay", missing.Message);
            Assert.Throws<NotSupportedException>(() => read.RenderMouth(0, 1, MouthShape.Closed, false));
            Assert.Equal(MouthCanvas.OverlayOwner, project.RenderMouth(0, 0, MouthShape.Wide2, false).Owner[4 * 12 + 4]);
        }
        finally { Directory.Delete(dir, true); }
    }
}
