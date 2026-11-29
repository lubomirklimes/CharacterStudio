using CharacterRuntime.Acs;
namespace CharacterStudio.Imaging.Repair;

/// <summary>
/// One geometric transform in character-canvas coordinates: mirror and uniform scale about an explicit origin, then a whole-pixel
/// translation. A canvas point p maps to origin + scale × mirror(p − origin) + offset. The same transform is applied to every image
/// of every frame in scope, so relative positions between layers and frames (walking, jumping, limb movement) are preserved.
/// </summary>
public sealed record CanvasTransform(double Scale = 1, bool MirrorX = false, bool MirrorY = false, double OriginX = 0, double OriginY = 0,
    int OffsetX = 0, int OffsetY = 0, ScaleMethod Method = ScaleMethod.Nearest)
{
    public static readonly CanvasTransform Identity = new();
    public const double MinScale = 0.05, MaxScale = 8;
    /// <summary>True when only whole-pixel translation remains: layer offsets move and no pixel is resampled.</summary>
    public bool IsTranslationOnly => Scale == 1 && !MirrorX && !MirrorY;
    public bool IsIdentity => IsTranslationOnly && OffsetX == 0 && OffsetY == 0;

    public void Validate()
    {
        if (!double.IsFinite(Scale) || Scale < MinScale || Scale > MaxScale) throw new ArgumentOutOfRangeException(nameof(Scale), $"Scale must be {MinScale * 100:0}–{MaxScale * 100:0} %.");
        if (!double.IsFinite(OriginX) || !double.IsFinite(OriginY)) throw new ArgumentOutOfRangeException(nameof(OriginX), "The origin must be a finite canvas point.");
    }

    double Sx => MirrorX ? -Scale : Scale;
    double Sy => MirrorY ? -Scale : Scale;
    public double MapX(double x) => OriginX + Sx * (x - OriginX) + OffsetX;
    public double MapY(double y) => OriginY + Sy * (y - OriginY) + OffsetY;
    double InverseX(double x) => OriginX + (x - OffsetX - OriginX) / Sx;
    double InverseY(double y) => OriginY + (y - OffsetY - OriginY) / Sy;

    /// <summary>Canvas pixels covered by a source rectangle: pixels whose centers fall inside the mapped rectangle (half-open).</summary>
    public BoundsRect MapRect(BoundsRect rect)
    {
        if (rect.IsEmpty) return BoundsRect.Empty;
        if (IsTranslationOnly) return new(rect.Left + OffsetX, rect.Top + OffsetY, rect.Right + OffsetX, rect.Bottom + OffsetY);
        double x0 = MapX(rect.Left), x1 = MapX(rect.Right), y0 = MapY(rect.Top), y1 = MapY(rect.Bottom);
        return new(Edge(Math.Min(x0, x1)), Edge(Math.Min(y0, y1)), Edge(Math.Max(x0, x1)), Edge(Math.Max(y0, y1)));
        static int Edge(double v) => (int)Math.Ceiling(v - 0.5 - 1e-9);
    }

    /// <summary>
    /// Transforms one indexed image placed at (x, y) on the canvas and returns its new pixels and position. Nearest copies source indices
    /// (palette order, duplicate entries and the transparent index are preserved exactly). Smooth averages the covered source area for
    /// reductions (with the existing outline preservation) and maps the result to the nearest existing palette entry; the palette is
    /// never changed. An image that shrinks to nothing becomes one transparent pixel.
    /// </summary>
    public (int X, int Y, int Width, int Height, byte[] Visible) TransformImage(byte[] visible, int width, int height, int x, int y,
        IReadOnlyList<uint> palette, byte transparentIndex)
    {
        ArgumentNullException.ThrowIfNull(visible);
        if (visible.Length != width * height) throw new ArgumentException("Supply exactly width × height indices.", nameof(visible));
        if (IsTranslationOnly) return (x + OffsetX, y + OffsetY, width, height, visible);
        var target = MapRect(new(x, y, x + width, y + height));
        if (target.IsEmpty) return (target.Left, target.Top, 1, 1, [transparentIndex]);
        if ((long)target.Width * target.Height > IndexedPixelOperations.MaxPixels || target.Width > IndexedPixelOperations.MaxDimension || target.Height > IndexedPixelOperations.MaxDimension)
            throw new ArgumentOutOfRangeException(nameof(Scale), $"The transformed image would be {target.Width}×{target.Height}; images are limited to {IndexedPixelOperations.MaxDimension} px per side.");
        var output = new byte[target.Width * target.Height];
        if (Method == ScaleMethod.Smooth && Scale < 1) return (target.Left, target.Top, target.Width, target.Height, Smooth(visible, width, height, x, y, target, palette, transparentIndex));
        for (int v = 0; v < target.Height; v++)
        {
            int sy = Math.Clamp((int)Math.Floor(InverseY(target.Top + v + 0.5)) - y, 0, height - 1);
            for (int u = 0; u < target.Width; u++)
            {
                int sx = Math.Clamp((int)Math.Floor(InverseX(target.Left + u + 0.5)) - x, 0, width - 1);
                output[v * target.Width + u] = visible[sy * width + sx];
            }
        }
        return (target.Left, target.Top, target.Width, target.Height, output);
    }

    byte[] Smooth(byte[] visible, int width, int height, int x, int y, BoundsRect target, IReadOnlyList<uint> palette, byte key)
    {
        // Mirror exactly first, then reuse the batch importer's area-average scaler and outline preservation.
        var rgba = new byte[width * height * 4];
        for (int sy = 0; sy < height; sy++) for (int sx = 0; sx < width; sx++)
        {
            int fx = MirrorX ? width - 1 - sx : sx, fy = MirrorY ? height - 1 - sy : sy; byte index = visible[fy * width + fx];
            if (index == key || index >= palette.Count) continue;
            uint c = palette[index]; int at = (sy * width + sx) * 4; rgba[at] = (byte)(c >> 16); rgba[at + 1] = (byte)(c >> 8); rgba[at + 2] = (byte)c; rgba[at + 3] = 255;
        }
        double left = MirrorX ? 2 * OriginX - x - width : x, top = MirrorY ? 2 * OriginY - y - height : y;
        var placement = new AnimationTransform(Scale, OriginX + Scale * (left - OriginX) + OffsetX - target.Left, OriginY + Scale * (top - OriginY) + OffsetY - target.Top);
        var rendered = BatchGeometry.Render(new RgbaBitmap(width, height, rgba), placement, target.Width, target.Height, ScaleMethod.Smooth, true);
        return new PaletteMapper(palette, key).Map(rendered).Indices;
    }
}
