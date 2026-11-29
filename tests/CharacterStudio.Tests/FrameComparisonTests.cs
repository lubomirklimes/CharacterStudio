using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.Tests;

/// <summary>Shared in-memory fixtures for comparison, transform and repair tests: an authored indexed project with explicit layers.</summary>
internal static class RepairFixture
{
    // Index 0 transparent; 1 red, 2 green, 3 blue, 4 is a second red (duplicate color), 5 dark outline, 6 white.
    public static readonly uint[] Palette = [0x000000, 0xFF0000, 0x00FF00, 0x0000FF, 0xFF0000, 0x202020, 0xFFFFFF];
    public const byte Key = 0;

    public static (ProjectDocument Document, ProjectEditHistory History) Create(int width = 16, int height = 12)
    {
        var document = ProjectDocument.CreateAuthored(width, height, Palette, Key);
        return (document, new ProjectEditHistory(document.Model));
    }

    /// <summary>Adds an image from rows of digits (palette indices; '.' is transparent) and returns its ID.</summary>
    public static string Image(ProjectDocument document, ProjectEditHistory history, params string[] rows)
    {
        int w = rows[0].Length, h = rows.Length; var visible = new byte[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) visible[y * w + x] = rows[y][x] == '.' ? Key : (byte)(rows[y][x] - '0');
        return document.AddIndexedImage(history, w, h, visible);
    }

    /// <summary>Sets the layers of a frame directly (fixture setup, outside history), creating frames as needed.</summary>
    public static ProjectFrame Frame(ProjectDocument document, int animation, int frame, params (string Image, int X, int Y)[] layers)
    {
        var frames = document.Model.Animations[animation].Frames;
        while (frames.Count <= frame) frames.Add(new() { DurationTicks = 10, ExitFrame = -2 });
        frames[frame].Layers = layers.Select(l => new ProjectLayer { ImageId = l.Image, X = (short)l.X, Y = (short)l.Y }).ToList();
        return frames[frame];
    }

    public static ProjectDocument Fresh(ProjectDocument document) => document.Snapshot();

    public static string Canvas(FrameCanvas canvas) => Canvas(canvas.Raster);
    public static string Canvas(CanvasRaster r)
    {
        var rows = new List<string>();
        for (int y = 0; y < r.Height; y++) rows.Add(new string(Enumerable.Range(0, r.Width).Select(x => r.IsOpaque(y * r.Width + x) ? (char)('0' + r.IndexAt(y * r.Width + x)) : '.').ToArray()));
        return string.Join("\n", rows);
    }
}

public sealed class FrameComparisonTests
{
    static CanvasRaster Raster(params string[] rows)
    {
        int w = rows[0].Length, h = rows.Length; var indices = new byte[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) indices[y * w + x] = rows[y][x] == '.' ? RepairFixture.Key : (byte)(rows[y][x] - '0');
        return CanvasRaster.FromIndices(w, h, indices, RepairFixture.Palette, RepairFixture.Key);
    }

    [Fact] public void IdenticalFramesHaveNoDifferences()
    {
        var a = Raster("..11", ".22.", "3..."); var result = FrameComparison.Compare(a, Raster("..11", ".22.", "3..."));
        Assert.True(result.Identical); Assert.Equal(12, result.Considered); Assert.True(result.Bounds.IsEmpty); Assert.Equal(0, result.Percentage);
        foreach (var kind in Enum.GetValues<DifferenceKind>()) Assert.True(FrameComparison.Compare(a, a, new(kind)).Identical);
    }

    [Fact] public void SinglePixelDifferenceHasExactBoundsAndPercentage()
    {
        var result = FrameComparison.Compare(Raster("1111", "1111"), Raster("1111", "1131"));
        Assert.Equal(1, result.Changed); Assert.Equal(1, result.Different); Assert.Equal(new BoundsRect(2, 1, 3, 2), result.Bounds);
        Assert.Equal(12.5, result.Percentage); Assert.Equal(PixelDifference.Changed, result[1 * 4 + 2]);
    }

    [Fact] public void AlphaAdditionsAndRemovalsAreDistinguished()
    {
        var current = Raster("11..", "...."); var reference = Raster(".1..", "..2.");
        var pixel = FrameComparison.Compare(current, reference);
        Assert.Equal(1, pixel.OnlyCurrent); Assert.Equal(1, pixel.OnlyReference); Assert.Equal(0, pixel.Changed);
        Assert.Equal(PixelDifference.OnlyCurrent, pixel[0]); Assert.Equal(PixelDifference.OnlyReference, pixel[4 + 2]);
        // Alpha comparison ignores color changes but keeps silhouette changes.
        var alpha = FrameComparison.Compare(Raster("13"), Raster("12"), new(DifferenceKind.Alpha)); Assert.True(alpha.Identical);
        Assert.Equal(2, FrameComparison.Compare(current, reference, new(DifferenceKind.Alpha)).Different);
    }

    [Fact] public void DuplicatePaletteColorsDifferOnlyByIndex()
    {
        // Indices 1 and 4 are both pure red.
        var current = Raster("14"); var reference = Raster("11");
        Assert.True(FrameComparison.Compare(current, reference).Identical);
        var index = FrameComparison.Compare(current, reference, new(DifferenceKind.PaletteIndex));
        Assert.Equal(1, index.Changed); Assert.Null(index.Limitation);
    }

    [Fact] public void TransparentPixelsIgnoreHiddenRgbAndRgbaReferencesExplainIndexLimitation()
    {
        // Two RGBA canvases that differ only in RGB under alpha 0 are identical.
        var a = new byte[2 * 4]; var b = new byte[2 * 4]; a[0] = 200; b[0] = 10; a[4 + 3] = b[4 + 3] = 255; a[4] = b[4] = 9;
        var ra = CanvasRaster.FromRgba(new RgbaBitmap(2, 1, a), 2, 1); var rb = CanvasRaster.FromRgba(new RgbaBitmap(2, 1, b), 2, 1);
        Assert.True(FrameComparison.Compare(ra, rb).Identical);
        var limited = FrameComparison.Compare(Raster("11"), CanvasRaster.FromRgba(Raster("11").ToBitmap(), 2, 1), new(DifferenceKind.PaletteIndex));
        Assert.True(limited.Identical); Assert.NotNull(limited.Limitation);
        // Partial alpha follows the binary threshold.
        var partial = new byte[4]; partial[3] = 127; Assert.False(CanvasRaster.FromRgba(new RgbaBitmap(1, 1, partial), 1, 1).IsOpaque(0));
    }

    [Fact] public void ColorToleranceIsPerChannel()
    {
        var palette = new uint[] { 0, 0x808080, 0x848080, 0x8A8080 };
        CanvasRaster One(byte index) => CanvasRaster.FromIndices(1, 1, [index], palette, 0);
        Assert.False(FrameComparison.Compare(One(1), One(2)).Identical);
        Assert.True(FrameComparison.Compare(One(1), One(2), new(DifferenceKind.Pixel, 4)).Identical);
        Assert.False(FrameComparison.Compare(One(1), One(3), new(DifferenceKind.Pixel, 4)).Identical);
        Assert.Throws<ArgumentOutOfRangeException>(() => FrameComparison.Compare(One(1), One(2), new(DifferenceKind.Pixel, 300)));
    }

    [Fact] public void RegionRestrictsTheComparisonAndBounds()
    {
        var current = Raster("1111", "1111"); var reference = Raster("3111", "1113");
        var mask = CanvasMask.FromRectangle(4, 2, new(2, 0, 4, 2));
        var result = FrameComparison.Compare(current, reference, null, mask);
        Assert.Equal(4, result.Considered); Assert.Equal(1, result.Different); Assert.Equal(new BoundsRect(3, 1, 4, 2), result.Bounds);
        mask.Brush(0, 0, 1, true); Assert.False(mask.IsRectangle); Assert.Equal(2, FrameComparison.Compare(current, reference, null, mask).Different);
    }

    [Fact] public void CroppedImagesWithDifferentOffsetsCompositeToTheSameCanvas()
    {
        var (doc, history) = RepairFixture.Create(8, 6);
        // The same 3×2 artwork stored once tightly cropped and once with a transparent margin, placed so both land at canvas (3, 2).
        string tight = RepairFixture.Image(doc, history, "121", "333");
        string padded = RepairFixture.Image(doc, history, ".....", ".121.", ".333.", ".....");
        RepairFixture.Frame(doc, 0, 0, (tight, 3, 2));
        RepairFixture.Frame(doc, 0, 1, (padded, 2, 1));
        var renderer = new ProjectCanvasRenderer(doc);
        var a = renderer.Render(0, 0); var b = renderer.Render(0, 1);
        Assert.True(FrameComparison.Compare(a.Raster, b.Raster, new(DifferenceKind.PaletteIndex)).Identical);
        Assert.Equal(new BoundsRect(3, 2, 6, 4), a.Raster.VisibleBounds());
        // Same image, one pixel offset: a real difference.
        RepairFixture.Frame(doc, 0, 2, (tight, 4, 2));
        var moved = FrameComparison.Compare(new ProjectCanvasRenderer(doc).Render(0, 2).Raster, a.Raster);
        Assert.False(moved.Identical); Assert.Equal(new BoundsRect(3, 2, 7, 4), moved.Bounds);
    }

    [Fact] public void CompositeUsesNativeLayerOrderOwnersAndHoldFrames()
    {
        var (doc, history) = RepairFixture.Create(4, 2);
        string back = RepairFixture.Image(doc, history, "2222", "2222"), front = RepairFixture.Image(doc, history, "1.", ".1");
        RepairFixture.Frame(doc, 0, 0, (front, 1, 0), (back, 0, 0)); // layer 0 is in front
        RepairFixture.Frame(doc, 0, 1);
        var renderer = new ProjectCanvasRenderer(doc);
        var canvas = renderer.Render(0, 0);
        Assert.Equal("2122\n2212", RepairFixture.Canvas(canvas));
        Assert.Equal(0, canvas.Owner[1]); Assert.Equal(1, canvas.Owner[0]);
        var hold = renderer.Render(0, 1);
        Assert.False(hold.HasOwnLayers); Assert.Equal(0, hold.SourceFrame); Assert.Equal(RepairFixture.Canvas(canvas), RepairFixture.Canvas(hold)); // holds the preceding pose
        Assert.Equal(0, renderer.Render(0, 0).SourceFrame);
    }

    [Fact] public void RenderingVisualizationsKeepCanvasSizeAndColors()
    {
        var current = Raster("12", ".."); var reference = Raster("13", "1.");
        var result = FrameComparison.Compare(current, reference);
        var diff = ComparisonRendering.Differences(result, current, DifferenceBackdrop.None).ToArray();
        Assert.Equal(2 * 2 * 4, diff.Length);
        Assert.Equal(0, diff[3]); // unchanged pixel without backdrop is transparent
        Assert.Equal((byte)(ComparisonRendering.ChangedColor >> 16), diff[4]);
        Assert.Equal((byte)(ComparisonRendering.OnlyReferenceColor >> 16), diff[8]);
        var dimmed = ComparisonRendering.Differences(result, current, DifferenceBackdrop.DimmedCurrent).ToArray(); Assert.Equal(255, dimmed[3]);
        var onion = ComparisonRendering.Onion(current, reference, 0.5, false, false).ToArray(); Assert.Equal(255, onion[3]); Assert.Equal(255, onion[8 + 3]); Assert.Equal(0, onion[12 + 3]);
        var swapped = ComparisonRendering.Onion(current, reference, 1, false, true).ToArray(); Assert.Equal(0, swapped[4 + 1]); // reference (index 3 = blue) in front
    }

    [Fact] public void MaskBrushesRectanglesAndOffsetsStayInsideTheCanvas()
    {
        var mask = new CanvasMask(10, 10);
        mask.Brush(0, 0, 3, true); Assert.Equal(new BoundsRect(0, 0, 2, 2), mask.Bounds);
        mask.SetRectangle(new(5, 5, 20, 20), true); Assert.Equal(new BoundsRect(0, 0, 10, 10), mask.Bounds);
        mask.SetRectangle(new(5, 5, 10, 10), false); Assert.Equal(new BoundsRect(0, 0, 2, 2), mask.Bounds);
        long version = mask.Version; mask.Offset(9, 9); Assert.True(mask.Version > version); Assert.Equal(1, mask.Count); Assert.True(mask.Contains(9, 9));
        var round = new CanvasMask(20, 20); round.Brush(10, 10, 5, true); Assert.Equal(21, round.Count); // 5-px disc
        Assert.Single(new CanvasMask(4, 4).BrushPixels(1, 1, 1)); Assert.Equal(4, new CanvasMask(4, 4).BrushPixels(1, 1, 2).Count());
    }
}
