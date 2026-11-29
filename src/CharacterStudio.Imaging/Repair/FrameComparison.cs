using CharacterRuntime.Acs;
namespace CharacterStudio.Imaging.Repair;

/// <summary>What a difference means: displayed color, visible silhouette only, or the stored palette index.</summary>
public enum DifferenceKind { Pixel, Alpha, PaletteIndex }

/// <summary>Per-pixel classification of a comparison.</summary>
public enum PixelDifference : byte
{
    Same = 0,
    /// <summary>Opaque in both, but the color (or palette index) differs.</summary>
    Changed = 1,
    /// <summary>Opaque only in the current frame.</summary>
    OnlyCurrent = 2,
    /// <summary>Opaque only in the reference.</summary>
    OnlyReference = 3,
}

/// <param name="Tolerance">Pixel kind only: the largest per-channel RGB difference still treated as equal (0 = exact).</param>
public sealed record ComparisonOptions(DifferenceKind Kind = DifferenceKind.Pixel, int Tolerance = 0);

/// <summary>Result of comparing two canvases over a region. <see cref="Map"/> holds one <see cref="PixelDifference"/> per canvas pixel
/// (pixels outside the region are <see cref="PixelDifference.Same"/>).</summary>
public sealed class ComparisonResult
{
    internal ComparisonResult(int width, int height, byte[] map, int considered, int changed, int onlyCurrent, int onlyReference, BoundsRect bounds, string? limitation)
    { Width = width; Height = height; this.map = map; Considered = considered; Changed = changed; OnlyCurrent = onlyCurrent; OnlyReference = onlyReference; Bounds = bounds; Limitation = limitation; }
    readonly byte[] map;
    public int Width { get; }
    public int Height { get; }
    /// <summary>Pixels inside the compared region.</summary>
    public int Considered { get; }
    /// <summary>Opaque in both with a different color/index.</summary>
    public int Changed { get; }
    /// <summary>Silhouette additions: opaque only in the current frame.</summary>
    public int OnlyCurrent { get; }
    /// <summary>Silhouette removals: opaque only in the reference.</summary>
    public int OnlyReference { get; }
    /// <summary>All differing pixels.</summary>
    public int Different => Changed + OnlyCurrent + OnlyReference;
    public double Percentage => Considered == 0 ? 0 : 100.0 * Different / Considered;
    public bool Identical => Different == 0;
    /// <summary>Bounding rectangle of the differing pixels.</summary>
    public BoundsRect Bounds { get; }
    /// <summary>Set when the requested comparison was not meaningful and a fallback was used.</summary>
    public string? Limitation { get; }
    public PixelDifference this[int pixel] => (PixelDifference)map[pixel];
    public string Summary => Identical ? $"Identical · {Considered:N0} px compared"
        : $"{Different:N0} px differ ({Percentage:0.##} %) · bounds {Bounds}" + (OnlyCurrent + OnlyReference > 0 ? $" · +{OnlyCurrent:N0} / −{OnlyReference:N0} silhouette" : "");
}

/// <summary>
/// Deterministic canvas comparison. Both rasters are character-canvas aligned, so different cropped image sizes and layer offsets
/// never produce false differences. RGB under fully transparent pixels is ignored. Index comparison is meaningful only when both
/// sides carry palette indices; otherwise the result explains the limitation and falls back to pixel comparison.
/// </summary>
public static class FrameComparison
{
    public static ComparisonResult Compare(CanvasRaster current, CanvasRaster reference, ComparisonOptions? options = null, CanvasMask? region = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(current); ArgumentNullException.ThrowIfNull(reference);
        if (current.Width != reference.Width || current.Height != reference.Height) throw new ArgumentException("Compared canvases must have the same size.", nameof(reference));
        if (region != null && (region.Width != current.Width || region.Height != current.Height)) throw new ArgumentException("Region mask must match the canvas size.", nameof(region));
        options ??= new();
        if (options.Tolerance is < 0 or > 255) throw new ArgumentOutOfRangeException(nameof(options), "Tolerance is 0..255 per channel.");
        var kind = options.Kind; string? limitation = null;
        if (kind == DifferenceKind.PaletteIndex && !(current.IsIndexed && reference.IsIndexed))
        { kind = DifferenceKind.Pixel; limitation = "Palette indices are unavailable for an RGBA reference; colors are compared instead."; }
        int width = current.Width; var map = new byte[current.PixelCount];
        int considered = 0, changed = 0, added = 0, removed = 0, left = width, top = current.Height, right = 0, bottom = 0;
        var area = region?.Bounds ?? new BoundsRect(0, 0, width, current.Height);
        for (int y = area.Top; y < area.Bottom; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (int x = area.Left; x < area.Right; x++)
            {
                int i = y * width + x; if (region != null && !region[i]) continue;
                considered++;
                bool a = current.IsOpaque(i), b = reference.IsOpaque(i); PixelDifference d;
                if (a != b) d = a ? PixelDifference.OnlyCurrent : PixelDifference.OnlyReference;
                else if (!a || kind == DifferenceKind.Alpha) d = PixelDifference.Same;
                else if (kind == DifferenceKind.PaletteIndex) d = current.IndexAt(i) == reference.IndexAt(i) ? PixelDifference.Same : PixelDifference.Changed;
                else d = WithinTolerance(current.Rgb(i), reference.Rgb(i), options.Tolerance) ? PixelDifference.Same : PixelDifference.Changed;
                if (d == PixelDifference.Same) continue;
                map[i] = (byte)d;
                if (d == PixelDifference.Changed) changed++; else if (d == PixelDifference.OnlyCurrent) added++; else removed++;
                left = Math.Min(left, x); right = Math.Max(right, x + 1); top = Math.Min(top, y); bottom = Math.Max(bottom, y + 1);
            }
        }
        var bounds = right > left ? new BoundsRect(left, top, right, bottom) : BoundsRect.Empty;
        return new(width, current.Height, map, considered, changed, added, removed, bounds, limitation);
    }

    static bool WithinTolerance(int a, int b, int tolerance)
    {
        if (a == b) return true; if (tolerance == 0) return false;
        return Math.Abs((a >> 16 & 255) - (b >> 16 & 255)) <= tolerance && Math.Abs((a >> 8 & 255) - (b >> 8 & 255)) <= tolerance && Math.Abs((a & 255) - (b & 255)) <= tolerance;
    }
}
