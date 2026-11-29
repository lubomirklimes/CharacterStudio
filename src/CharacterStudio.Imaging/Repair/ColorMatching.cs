using CharacterRuntime.Acs;
namespace CharacterStudio.Imaging.Repair;

/// <summary>How pixels are matched against a sampled color (B5 Select by Color, Magic Wand, Replace Color).</summary>
public enum ColorMatchMode
{
    /// <summary>The stored palette index. Two indices holding the same RGB color stay distinct.</summary>
    ExactIndex,
    /// <summary>The displayed RGB color: every palette index with exactly that color matches.</summary>
    ExactRgb,
    /// <summary>Displayed colors within <see cref="ColorRule.Tolerance"/> of the sample (Euclidean RGB distance, see <see cref="ColorMatching.Distance"/>).</summary>
    Similar,
    /// <summary>Transparent pixels (the character's actual transparent index); hidden RGB values under transparency are never considered.</summary>
    Transparent,
}

/// <summary>A color-selection rule. It is evaluated independently on every raster it is applied to (one rule, many frames), so a
/// multi-frame operation finds each frame's own matching pixels instead of reusing the coordinates of the frame it was sampled on.</summary>
/// <param name="Index">Sampled palette index (ExactIndex).</param>
/// <param name="Rgb">Sampled displayed color 0xRRGGBB (ExactRgb, Similar).</param>
/// <param name="Tolerance">Similar only: the largest Euclidean RGB distance still matching (0–442).</param>
public sealed record ColorRule(ColorMatchMode Mode, int Index, int Rgb, double Tolerance = 0)
{
    public string Describe() => Mode switch
    {
        ColorMatchMode.ExactIndex => $"index {Index}",
        ColorMatchMode.ExactRgb => $"color #{Rgb:X6} (any index)",
        ColorMatchMode.Similar => $"colors within {Tolerance:0.#} of #{Rgb:X6}",
        _ => "transparent pixels",
    };
}

/// <summary>
/// Deterministic color matching and color-based selection on canvas rasters. Distances are Euclidean in 8-bit RGB
/// (sqrt(ΔR² + ΔG² + ΔB²), 0 for equal colors, at most 441.7 between black and white); luminance is Rec. 601
/// (0.299 R + 0.587 G + 0.114 B, 0–255). Both are documented so tolerances and thresholds are reproducible.
/// </summary>
public static class ColorMatching
{
    public const double MaxDistance = 441.6729559300637;

    public static double Distance(int a, int b)
    {
        int dr = (a >> 16 & 255) - (b >> 16 & 255), dg = (a >> 8 & 255) - (b >> 8 & 255), db = (a & 255) - (b & 255);
        return Math.Sqrt(dr * dr + dg * dg + db * db);
    }

    public static double Luminance(int rgb) => 0.299 * (rgb >> 16 & 255) + 0.587 * (rgb >> 8 & 255) + 0.114 * (rgb & 255);

    /// <summary>Saturation in HSV terms (0 = gray, 1 = pure color).</summary>
    public static double Saturation(int rgb)
    {
        int r = rgb >> 16 & 255, g = rgb >> 8 & 255, b = rgb & 255, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        return max == 0 ? 0 : (max - min) / (double)max;
    }

    /// <summary>The rule for the pixel at <paramref name="pixel"/>: a transparent sample always becomes a transparency rule (its hidden RGB is
    /// meaningless), and an index rule needs an indexed raster.</summary>
    public static ColorRule Sample(CanvasRaster raster, int pixel, ColorMatchMode mode, double tolerance = 0)
    {
        ArgumentNullException.ThrowIfNull(raster);
        if (!raster.IsOpaque(pixel) || mode == ColorMatchMode.Transparent) return new(ColorMatchMode.Transparent, raster.TransparentIndex, 0);
        if (mode == ColorMatchMode.ExactIndex && !raster.IsIndexed) throw new ArgumentException("Palette indices are unavailable for this raster; use an RGB mode.", nameof(mode));
        return new(mode, raster.IndexAt(pixel), raster.Rgb(pixel), Math.Clamp(tolerance, 0, MaxDistance));
    }

    public static bool Matches(CanvasRaster raster, int pixel, ColorRule rule)
    {
        bool opaque = raster.IsOpaque(pixel);
        return rule.Mode switch
        {
            ColorMatchMode.Transparent => !opaque,
            ColorMatchMode.ExactIndex => opaque && raster.IndexAt(pixel) == rule.Index,
            ColorMatchMode.ExactRgb => opaque && raster.Rgb(pixel) == rule.Rgb,
            _ => opaque && Distance(raster.Rgb(pixel), rule.Rgb) <= rule.Tolerance + 1e-9,
        };
    }

    /// <summary>Select by Color: every matching pixel of the raster, inside <paramref name="limit"/> when given.</summary>
    public static CanvasMask Select(CanvasRaster raster, ColorRule rule, CanvasMask? limit = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(raster); ArgumentNullException.ThrowIfNull(rule); Check(raster, limit);
        if (rule.Mode == ColorMatchMode.ExactIndex && !raster.IsIndexed) throw new ArgumentException("Palette indices are unavailable for this raster.", nameof(rule));
        var area = limit?.Bounds ?? new BoundsRect(0, 0, raster.Width, raster.Height); var hits = new List<int>();
        for (int y = area.Top; y < area.Bottom; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (int x = area.Left; x < area.Right; x++) { int i = y * raster.Width + x; if ((limit == null || limit[i]) && Matches(raster, i, rule)) hits.Add(i); }
        }
        return CanvasMask.FromPixels(raster.Width, raster.Height, hits);
    }

    /// <summary>Magic Wand: the matching pixels connected to <paramref name="seed"/> (4- or 8-connected), never leaving <paramref name="limit"/>.
    /// Returns an empty mask when the seed itself does not match or lies outside the limit.</summary>
    public static CanvasMask SelectContiguous(CanvasRaster raster, int seed, ColorRule rule, CanvasMask? limit = null, bool eightConnected = false)
    {
        ArgumentNullException.ThrowIfNull(raster); ArgumentNullException.ThrowIfNull(rule); Check(raster, limit);
        int w = raster.Width, h = raster.Height;
        if ((uint)seed >= (uint)raster.PixelCount || limit != null && !limit[seed] || !Matches(raster, seed, rule)) return new CanvasMask(w, h);
        var seen = new bool[raster.PixelCount]; var queue = new Queue<int>(); var hits = new List<int>(); seen[seed] = true; queue.Enqueue(seed);
        while (queue.Count > 0)
        {
            int p = queue.Dequeue(); hits.Add(p); int x = p % w, y = p / w;
            for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0 || !eightConnected && dx != 0 && dy != 0) continue;
                int nx = x + dx, ny = y + dy; if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                int n = ny * w + nx; if (seen[n]) continue; seen[n] = true;
                if ((limit == null || limit[n]) && Matches(raster, n, rule)) queue.Enqueue(n);
            }
        }
        return CanvasMask.FromPixels(w, h, hits);
    }

    /// <summary>The palette entry nearest to <paramref name="rgb"/> (Euclidean RGB), never the transparent index. Returns (index, distance).</summary>
    public static (int Index, double Distance) Nearest(IReadOnlyList<uint> palette, byte transparentIndex, int rgb)
    {
        int best = -1; double distance = double.MaxValue;
        for (int i = 0; i < palette.Count; i++)
        {
            if (i == transparentIndex) continue; double d = Distance((int)(palette[i] & 0xFFFFFF), rgb);
            if (d < distance) { distance = d; best = i; }
        }
        if (best < 0) throw new ArgumentException("The palette has no visible color.", nameof(palette));
        return (best, distance);
    }

    static void Check(CanvasRaster raster, CanvasMask? limit)
    {
        if (limit != null && (limit.Width != raster.Width || limit.Height != raster.Height)) throw new ArgumentException("The limit mask must match the raster size.", nameof(limit));
    }
}
