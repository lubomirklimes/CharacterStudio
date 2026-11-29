using CharacterRuntime.Acs;
namespace CharacterStudio.Imaging;

/// <summary>Scaling filter for pixel art: Nearest keeps hard pixels; Smooth averages the covered source area (alpha thresholded at 50%).</summary>
public enum ScaleMethod { Nearest, Smooth }

/// <summary>Integer rectangle (inclusive left/top, exclusive right/bottom).</summary>
public readonly record struct BoundsRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public BoundsRect Union(BoundsRect other) => IsEmpty ? other : other.IsEmpty ? this
        : new(Math.Min(Left, other.Left), Math.Min(Top, other.Top), Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));
    public static readonly BoundsRect Empty = new(0, 0, 0, 0);
    public override string ToString() => IsEmpty ? "empty" : $"{Width}×{Height} at {Left},{Top}";
}

/// <summary>Placement of one animation on the character canvas: canvas = source × Scale + (OffsetX, OffsetY).
/// The same transform applies to every frame, so frame-to-frame movement in the GIF is preserved.</summary>
public sealed record AnimationTransform(double Scale, double OffsetX, double OffsetY)
{
    public BoundsRect Map(BoundsRect source) => source.IsEmpty ? BoundsRect.Empty : new(
        (int)Math.Floor(source.Left * Scale + OffsetX), (int)Math.Floor(source.Top * Scale + OffsetY),
        (int)Math.Ceiling(source.Right * Scale + OffsetX), (int)Math.Ceiling(source.Bottom * Scale + OffsetY));
}

/// <summary>How an animation's scale is matched to the master: by the visible height or width of its reference frame,
/// or by the GIF's frame size (for poses whose silhouette differs, such as walking or lying).</summary>
public enum ScaleReference { VisibleHeight, VisibleWidth, SourceSize }

/// <summary>Canvas-level geometry shared by all animations of a batch.</summary>
/// <param name="CharacterHeight">Visible height of the master reference frame on the canvas, in pixels.</param>
/// <param name="AnchorX">Canvas X of the reference frame's horizontal center.</param>
/// <param name="AnchorY">Canvas Y of the reference frame's visible bottom (the ground line).</param>
/// <param name="PreserveOutline">On the silhouette edge, keep the darkest covered source pixel so downscaling cannot drop the dark
/// outline and expose light fur directly against the background (the pale halo seen on dark desktops).</param>
public sealed record CharacterGeometry(int CanvasWidth, int CanvasHeight, int CharacterHeight, int AnchorX, int AnchorY, ScaleMethod Method = ScaleMethod.Nearest, bool PreserveOutline = true);

/// <summary>Visible bounds of one cleaned source animation.</summary>
public sealed record AnimationMetrics(int SourceWidth, int SourceHeight, BoundsRect Union, IReadOnlyList<BoundsRect> Frames)
{
    public BoundsRect Reference(int frame) => Frames.ElementAtOrDefault(Math.Clamp(frame, 0, Frames.Count - 1));
    /// <summary>True when visible pixels touch the GIF border (the source itself may already be clipped).</summary>
    public bool TouchesSourceBorder => !Union.IsEmpty && (Union.Left == 0 || Union.Top == 0 || Union.Right == SourceWidth || Union.Bottom == SourceHeight);

    public static AnimationMetrics Measure(IReadOnlyList<RgbaBitmap> frames)
    {
        var bounds = frames.Select(Visible).ToArray(); var union = BoundsRect.Empty;
        foreach (var b in bounds) union = union.Union(b);
        return new(frames[0].Width, frames[0].Height, union, bounds);
    }
    public static BoundsRect Visible(RgbaBitmap frame)
    {
        var p = frame.Pixels; int w = frame.Width, h = frame.Height, left = w, top = h, right = -1, bottom = -1;
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            if (p[(y * w + x) * 4 + 3] >= 128) { if (x < left) left = x; if (x > right) right = x; if (y < top) top = y; if (y > bottom) bottom = y; }
        return right < 0 ? BoundsRect.Empty : new(left, top, right + 1, bottom + 1);
    }
}

/// <summary>Computes per-animation transforms that give every animation the master's character size and ground anchor.</summary>
public static class BatchGeometry
{
    /// <summary>Automatic scale reference: height for silhouettes shaped like the master's reference frame, source size otherwise.</summary>
    public static ScaleReference SuggestReference(AnimationMetrics master, int masterFrame, AnimationMetrics animation, int frame)
    {
        var m = master.Reference(masterFrame); var a = animation.Reference(frame);
        if (m.IsEmpty || a.IsEmpty) return ScaleReference.SourceSize;
        double ratio = (double)a.Width / a.Height / ((double)m.Width / m.Height);
        return ratio is > 0.8 and < 1.25 ? ScaleReference.VisibleHeight : ScaleReference.SourceSize;
    }

    /// <summary>Scale that maps the master's reference frame to <see cref="CharacterGeometry.CharacterHeight"/>.</summary>
    public static double MasterScale(CharacterGeometry geometry, AnimationMetrics master, int masterFrame)
        => master.Reference(masterFrame) is { IsEmpty: false } r ? (double)geometry.CharacterHeight / r.Height : 1.0;

    /// <summary>The transform of an animation: scale matched to the master by <paramref name="reference"/>, multiplied by
    /// <paramref name="scaleAdjust"/>, with the reference frame's bottom-center on the anchor, then moved by (dx, dy) canvas pixels.</summary>
    public static AnimationTransform Place(CharacterGeometry geometry, AnimationMetrics master, int masterFrame, AnimationMetrics animation, int frame,
        ScaleReference reference, double scaleAdjust = 1.0, int dx = 0, int dy = 0)
    {
        double masterScale = MasterScale(geometry, master, masterFrame);
        var m = master.Reference(masterFrame); var a = animation.Reference(frame);
        double scale = reference switch
        {
            ScaleReference.VisibleHeight when !a.IsEmpty && !m.IsEmpty => masterScale * m.Height / a.Height,
            ScaleReference.VisibleWidth when !a.IsEmpty && !m.IsEmpty => masterScale * m.Width / a.Width,
            _ => masterScale * Math.Max(master.SourceWidth, master.SourceHeight) / Math.Max(animation.SourceWidth, animation.SourceHeight),
        } * scaleAdjust;
        if (a.IsEmpty) a = animation.Union;
        double centerX = (a.Left + a.Right) / 2.0, bottom = a.Bottom;
        return new(scale, geometry.AnchorX - centerX * scale + dx, geometry.AnchorY - bottom * scale + dy);
    }

    /// <summary>Canvas pixels of the animation's union bounds that fall outside the canvas (0 when nothing is clipped).</summary>
    public static (int Left, int Top, int Right, int Bottom) Clipping(CharacterGeometry geometry, AnimationMetrics animation, AnimationTransform transform)
    {
        var r = transform.Map(animation.Union);
        return (Math.Max(0, -r.Left), Math.Max(0, -r.Top), Math.Max(0, r.Right - geometry.CanvasWidth), Math.Max(0, r.Bottom - geometry.CanvasHeight));
    }

    /// <summary>Renders one source frame onto a transparent canvas with the given transform and filter.</summary>
    public static RgbaBitmap Render(RgbaBitmap source, AnimationTransform transform, int canvasWidth, int canvasHeight, ScaleMethod method, bool preserveOutline = true)
    {
        var src = source.Pixels; int sw = source.Width, sh = source.Height; var dst = new byte[canvasWidth * canvasHeight * 4];
        double inv = 1.0 / transform.Scale;
        for (int y = 0; y < canvasHeight; y++)
        {
            double sy0 = (y - transform.OffsetY) * inv, sy1 = (y + 1 - transform.OffsetY) * inv;
            if (sy1 <= 0 || sy0 >= sh) continue;
            for (int x = 0; x < canvasWidth; x++)
            {
                double sx0 = (x - transform.OffsetX) * inv, sx1 = (x + 1 - transform.OffsetX) * inv;
                if (sx1 <= 0 || sx0 >= sw) continue;
                int o = (y * canvasWidth + x) * 4;
                if (method == ScaleMethod.Nearest || transform.Scale >= 1)
                {
                    int sx = (int)Math.Floor((sx0 + sx1) / 2), sy = (int)Math.Floor((sy0 + sy1) / 2);
                    if (sx < 0 || sy < 0 || sx >= sw || sy >= sh) continue;
                    int s = (sy * sw + sx) * 4; if (src[s + 3] < 128) continue;
                    dst[o] = src[s]; dst[o + 1] = src[s + 1]; dst[o + 2] = src[s + 2]; dst[o + 3] = 255;
                    continue;
                }
                // Area average over the covered source pixels (weights by overlap); opaque when at least half is covered.
                double r = 0, g = 0, b = 0, opaque = 0, total = 0;
                int x0 = Math.Max(0, (int)Math.Floor(sx0)), x1 = Math.Min(sw, (int)Math.Ceiling(sx1)), y0 = Math.Max(0, (int)Math.Floor(sy0)), y1 = Math.Min(sh, (int)Math.Ceiling(sy1));
                for (int yy = y0; yy < y1; yy++)
                {
                    double wy = Math.Min(yy + 1, sy1) - Math.Max(yy, sy0); if (wy <= 0) continue;
                    for (int xx = x0; xx < x1; xx++)
                    {
                        double wx = Math.Min(xx + 1, sx1) - Math.Max(xx, sx0); if (wx <= 0) continue;
                        double weight = wx * wy; int s = (yy * sw + xx) * 4; total += weight;
                        if (src[s + 3] < 128) continue;
                        opaque += weight; r += src[s] * weight; g += src[s + 1] * weight; b += src[s + 2] * weight;
                    }
                }
                if (total <= 0 || opaque < total / 2) continue;
                dst[o] = (byte)Math.Round(r / opaque); dst[o + 1] = (byte)Math.Round(g / opaque); dst[o + 2] = (byte)Math.Round(b / opaque); dst[o + 3] = 255;
            }
        }
        if (preserveOutline && transform.Scale < 1) KeepOutline(src, sw, sh, dst, canvasWidth, canvasHeight, transform);
        return new RgbaBitmap(canvasWidth, canvasHeight, dst);
    }

    /// <summary>Silhouette pixels of the result (opaque, next to a transparent pixel or the canvas edge) take the darkest pixel of
    /// their source footprint when it is clearly darker, so a thin outline that the sampling skipped is restored.</summary>
    static void KeepOutline(ReadOnlySpan<byte> src, int sw, int sh, byte[] dst, int width, int height, AnimationTransform transform)
    {
        double inv = 1.0 / transform.Scale; var changes = new List<(int Offset, int Source)>();
        bool Clear(int x, int y) => x < 0 || y < 0 || x >= width || y >= height || dst[(y * width + x) * 4 + 3] < 128;
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
        {
            int o = (y * width + x) * 4; if (dst[o + 3] < 128) continue;
            if (!(Clear(x - 1, y) || Clear(x + 1, y) || Clear(x, y - 1) || Clear(x, y + 1) || Clear(x - 1, y - 1) || Clear(x + 1, y - 1) || Clear(x - 1, y + 1) || Clear(x + 1, y + 1))) continue;
            int x0 = Math.Max(0, (int)Math.Floor((x - transform.OffsetX) * inv)), x1 = Math.Min(sw, Math.Max(x0 + 1, (int)Math.Ceiling((x + 1 - transform.OffsetX) * inv)));
            int y0 = Math.Max(0, (int)Math.Floor((y - transform.OffsetY) * inv)), y1 = Math.Min(sh, Math.Max(y0 + 1, (int)Math.Ceiling((y + 1 - transform.OffsetY) * inv)));
            int best = -1, bestLum = dst[o] * 299 + dst[o + 1] * 587 + dst[o + 2] * 114 - 48_000;
            for (int sy = y0; sy < y1; sy++) for (int sx = x0; sx < x1; sx++)
            {
                int s = (sy * sw + sx) * 4; if (src[s + 3] < 128) continue;
                int lum = src[s] * 299 + src[s + 1] * 587 + src[s + 2] * 114; if (lum < bestLum) { bestLum = lum; best = s; }
            }
            if (best >= 0) changes.Add((o, best));
        }
        foreach (var (o, s) in changes) { dst[o] = src[s]; dst[o + 1] = src[s + 1]; dst[o + 2] = src[s + 2]; }
    }

}
