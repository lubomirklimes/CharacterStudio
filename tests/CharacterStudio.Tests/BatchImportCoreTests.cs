using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.Tests;

// Batch import core services: background cleanup and defringing, geometry, outline-preserving scaling, palettes and state suggestions.
public sealed class BatchImportCoreTests
{
    static RgbaBitmap Image(int w, int h, Func<int, int, (int R, int G, int B, int A)> pixel)
    {
        var p = new byte[w * h * 4];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { var c = pixel(x, y); int i = (y * w + x) * 4; p[i] = (byte)c.R; p[i + 1] = (byte)c.G; p[i + 2] = (byte)c.B; p[i + 3] = (byte)c.A; }
        return new RgbaBitmap(w, h, p);
    }
    static (int, int, int, int) White => (252, 252, 252, 255);
    static byte Alpha(RgbaBitmap image, int x, int y) => image.ToArray()[(y * image.Width + x) * 4 + 3];

    // 12×12 white background, dark ring (x,y 3..8) with white fur inside, a 1-px pale halo ring around it (x,y 2 and 9).
    static RgbaBitmap Panda() => Image(12, 12, (x, y) =>
    {
        bool ring = x is >= 3 and <= 8 && y is >= 3 and <= 8 && (x is 3 or 8 || y is 3 or 8);
        bool inside = x is > 3 and < 8 && y is > 3 and < 8;
        bool halo = x is >= 2 and <= 9 && y is >= 2 and <= 9 && !(x is >= 3 and <= 8 && y is >= 3 and <= 8);
        return ring ? (30, 20, 30, 255) : inside ? (245, 245, 250, 255) : halo ? (190, 186, 192, 255) : White;
    });

    [Fact] public void BorderConnectedRemovalKeepsEnclosedWhiteAndDefringeRemovesTheHalo()
    {
        var (plain, s0) = ImageCleanup.Clean(Panda(), new(DefringePasses: 0));
        Assert.Equal(0, Alpha(plain, 0, 0)); Assert.Equal(255, Alpha(plain, 5, 5)); Assert.Equal(255, Alpha(plain, 2, 2)); // halo kept without defringe
        Assert.Equal(144 - 64, s0.Removed);
        var (clean, s1) = ImageCleanup.Clean(Panda(), new(DefringePasses: 1, FringeTolerance: 96));
        Assert.Equal(0, Alpha(clean, 2, 2)); Assert.Equal(28, s1.Defringed); Assert.Equal(255, Alpha(clean, 3, 3)); Assert.Equal(255, Alpha(clean, 5, 5));
        // Global (non-border) removal would also erase the enclosed white fur.
        var (global, _) = ImageCleanup.Clean(Panda(), new(BorderConnectedOnly: false, DefringePasses: 0));
        Assert.Equal(0, Alpha(global, 5, 5));
        // Deterministic and non-destructive: the source is unchanged and a second run is identical.
        Assert.Equal(255, Alpha(Panda(), 0, 0)); Assert.Equal(clean.ToArray(), ImageCleanup.Clean(Panda(), new(DefringePasses: 1)).Image.ToArray());
        Assert.True(ImageCleanup.HaloPixels(plain) > 0); Assert.Equal(0, ImageCleanup.HaloPixels(clean));
    }

    [Fact] public void AlreadyTransparentSourcesAreLeftAloneAndSpecksAndEdgesAreOptional()
    {
        var transparent = Image(6, 6, (x, y) => x is >= 2 and <= 3 && y is >= 2 and <= 3 ? (10, 10, 10, 255) : (0, 0, 0, 0));
        Assert.Null(ImageCleanup.DetectBackground(transparent));
        var (same, stats) = ImageCleanup.Clean(transparent, new()); Assert.Same(transparent, same); Assert.Equal(CleanupStatistics.None, stats);

        var speck = Image(8, 8, (x, y) => (x, y) == (6, 1) ? (0, 0, 0, 255) : x is >= 2 and <= 4 && y is >= 2 and <= 5 ? (20, 20, 20, 255) : White);
        Assert.Equal(255, Alpha(ImageCleanup.Clean(speck, new()).Image, 6, 1));
        var (despecked, s) = ImageCleanup.Clean(speck, new(SpeckMaxPixels: 2)); Assert.Equal(0, Alpha(despecked, 6, 1)); Assert.Equal(1, s.Specks); Assert.Equal(255, Alpha(despecked, 3, 3));

        // Darken edges: a light silhouette pixel next to a dark inner pixel takes the dark color.
        var edge = Image(7, 5, (x, y) => y == 2 && x == 2 ? (200, 200, 200, 255) : y == 2 && x is 3 or 4 ? (20, 20, 20, 255) : White);
        var (darkened, ds) = ImageCleanup.Clean(edge, new(DefringePasses: 0, DarkenEdges: true));
        Assert.True(ds.Darkened >= 1); Assert.Equal(20, darkened.ToArray()[(2 * 7 + 2) * 4]);
    }

    [Fact] public void GeometryMatchesTheMasterKeepsMovementAndReportsClipping()
    {
        // Master: 20 px tall figure; other: same figure drawn twice as large and moving 4 px right in frame 2.
        RgbaBitmap Figure(int w, int h, int left, int top, int fw, int fh) => Image(w, h, (x, y) => x >= left && x < left + fw && y >= top && y < top + fh ? (40, 40, 40, 255) : (0, 0, 0, 0));
        var master = AnimationMetrics.Measure([Figure(40, 40, 10, 10, 10, 20)]);
        var other = AnimationMetrics.Measure([Figure(80, 80, 20, 20, 20, 40), Figure(80, 80, 24, 20, 20, 40)]);
        var geometry = new CharacterGeometry(64, 64, 30, 32, 60);
        Assert.Equal(ScaleReference.VisibleHeight, BatchGeometry.SuggestReference(master, 0, other, 0));
        var t = BatchGeometry.Place(geometry, master, 0, other, 0, ScaleReference.VisibleHeight);
        Assert.Equal(0.75, t.Scale, 6); // 30/40: same visible height as the master
        Assert.Equal(new BoundsRect(24, 30, 40, 60), t.Map(other.Frames[0])); // bottom-center on the anchor (32,60)
        Assert.Equal(new BoundsRect(27, 30, 43, 60), t.Map(other.Frames[1])); // the 4-px movement survives (scaled to 3 px)
        Assert.Equal((0, 0, 0, 0), BatchGeometry.Clipping(geometry, other, t));
        var big = BatchGeometry.Place(geometry, master, 0, other, 0, ScaleReference.VisibleHeight, 2.5);
        Assert.NotEqual((0, 0, 0, 0), BatchGeometry.Clipping(geometry, other, big));
        // Source-size matching for different silhouettes (lying down): wide reference frame.
        var lying = AnimationMetrics.Measure([Figure(80, 80, 10, 50, 60, 20)]);
        Assert.Equal(ScaleReference.SourceSize, BatchGeometry.SuggestReference(master, 0, lying, 0));
        Assert.Equal(0.75, BatchGeometry.Place(geometry, master, 0, lying, 0, ScaleReference.SourceSize).Scale, 6); // 1.5 × 40/80
    }

    [Fact] public void OutlinePreservingScalingKeepsTheDarkEdgeAndSmoothAverages()
    {
        // 8×8: 1-px dark outline around white fill; halved, plain nearest can sample white on the edge.
        var source = Image(8, 8, (x, y) => x is 0 or 7 || y is 0 or 7 ? (20, 20, 20, 255) : (250, 250, 250, 255));
        // Outline at even source columns/rows: halving with center sampling reads odd pixels and skips it.
        var padded = Image(12, 12, (x, y) => x is < 2 or > 9 || y is < 2 or > 9 ? (0, 0, 0, 0) : x is 2 or 9 || y is 2 or 9 ? (20, 20, 20, 255) : (250, 250, 250, 255));
        var transform = new AnimationTransform(0.5, 0, 0);
        var kept = BatchGeometry.Render(padded, transform, 6, 6, ScaleMethod.Nearest, preserveOutline: true);
        var dropped = BatchGeometry.Render(padded, transform, 6, 6, ScaleMethod.Nearest, preserveOutline: false);
        int Light(RgbaBitmap image) { var p = image.ToArray(); int n = 0; for (int i = 0; i < 36; i++) if (p[i * 4 + 3] >= 128 && p[i * 4] > 200 && (i % 6 is 1 or 4 || i / 6 is 1 or 4)) n++; return n; }
        Assert.True(Light(dropped) > 0); Assert.Equal(0, Light(kept)); // the silhouette ring is light without, dark with outline keeping
        Assert.Equal(250, kept.ToArray()[(2 * 6 + 2) * 4]); // interior fur unchanged
        var smooth = BatchGeometry.Render(source, transform, 4, 4, ScaleMethod.Smooth, preserveOutline: false).ToArray();
        int edge = smooth[(1 * 4 + 0) * 4], corner = smooth[0], inside = smooth[(1 * 4 + 1) * 4];
        Assert.Equal(135, edge); Assert.InRange(corner, 70, 85); Assert.Equal(250, inside); // area averages: half outline, three-quarters outline, all fur
    }

    [Fact] public void SharedPaletteIsExactWhenColorsFitAndDitheringIsDeterministic()
    {
        var histogram = new Dictionary<uint, long> { [0x00102030] = 50, [0x00FFFFFF] = 10, [0x00FF00FF] = 1 };
        var palette = BatchPalette.Build(histogram, 0);
        Assert.Equal(4, palette.Length); Assert.DoesNotContain(palette[0], histogram.Keys); // key color unused by visible pixels
        var quality = BatchPalette.Measure(histogram, palette, 0); Assert.Equal(1.0, quality.ExactShare); Assert.Equal(0, quality.MaxError);
        var many = Enumerable.Range(0, 600).ToDictionary(i => (uint)(i * 0x010203 & 0xFFFFFF), i => (long)(i % 7 + 1));
        var reduced = BatchPalette.Build(many, 0); Assert.Equal(256, reduced.Length);
        var lossy = BatchPalette.Measure(many, reduced, 0); Assert.True(lossy.ExactShare < 1); Assert.True(lossy.MaxError > 0);
        // Remap: every old index goes to the nearest new one; the key stays the key.
        var remap = BatchPalette.Remap([0x00FF00FF, 0x00FFFFFF, 0x00102030], 0, palette, 0);
        Assert.Equal(0, remap[0]); Assert.Equal(0x00FFFFFFu, palette[remap[1]]); Assert.Equal(0x00102030u, palette[remap[2]]);
        // Dithering a gradient against two colors mixes them; transparent pixels stay the key.
        var gradient = Image(16, 2, (x, y) => y == 1 && x == 0 ? (0, 0, 0, 0) : (x * 16, x * 16, x * 16, 255));
        var mapper = new PaletteMapper([0x00FF00FF, 0x00000000, 0x00FFFFFF], 0);
        var dithered = mapper.MapDithered(gradient, 1.0); var flat = mapper.Map(gradient);
        Assert.Equal(0, dithered.Indices[16]); Assert.Equal(dithered.Indices, new PaletteMapper([0x00FF00FF, 0x00000000, 0x00FFFFFF], 0).MapDithered(gradient, 1.0).Indices);
        Assert.NotEqual(flat.Indices, dithered.Indices);
    }

    [Fact] public void StateSuggestionsFollowNamesAndNeverSuggestShowingOrHiding()
    {
        string[] names = ["BreatheIdle", "WalkRight01", "WalkRight02", "PointLeft01", "PointRight", "Attentive", "SpeakGesture", "Farewell", "Walk", "March", "Wave01", "Sleeping"];
        var suggestions = StateSuggestions.Suggest(names);
        string Of(string animation) => suggestions.SingleOrDefault(s => s.Animation == animation)?.State ?? "";
        Assert.Equal("IDLINGLEVEL1", Of("BreatheIdle")); Assert.Equal("MOVINGRIGHT", Of("WalkRight01")); Assert.Equal("MOVINGRIGHT", Of("WalkRight02"));
        Assert.Equal("GESTURINGLEFT", Of("PointLeft01")); Assert.Equal("GESTURINGRIGHT", Of("PointRight")); Assert.Equal("LISTENING", Of("Attentive")); Assert.Equal("SPEAKING", Of("SpeakGesture"));
        Assert.Equal("", Of("Farewell")); Assert.Equal("", Of("Walk")); Assert.Equal("", Of("March")); Assert.Equal("", Of("Wave01")); Assert.Equal("", Of("Sleeping"));
        Assert.DoesNotContain(suggestions, s => s.State is "SHOWING" or "HIDING");
        var existing = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase) { ["MOVINGRIGHT"] = ["WalkRight01"] };
        Assert.DoesNotContain(StateSuggestions.Suggest(names, existing), s => s.Animation == "WalkRight01");
    }
}
