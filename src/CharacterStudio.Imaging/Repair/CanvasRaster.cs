using CharacterRuntime.Acs;
namespace CharacterStudio.Imaging.Repair;

/// <summary>
/// One image in character-canvas coordinates (top-left origin, canvas width × height), used for comparison and repair.
/// It is either indexed (palette indices with a binary transparent key, such as a composited ACS frame) or straight RGBA
/// (an external reference such as Master.png, thresholded to binary alpha). Instances are immutable; arrays are owned.
/// </summary>
public sealed class CanvasRaster
{
    readonly byte[]? indices;
    readonly byte[]? rgba;
    readonly uint[] palette;
    public int Width { get; }
    public int Height { get; }
    public int PixelCount => Width * Height;
    /// <summary>True when per-pixel palette indices are available (index comparison is meaningful).</summary>
    public bool IsIndexed => indices != null;
    public byte TransparentIndex { get; }
    /// <summary>Alpha at or above this value counts as opaque for RGBA sources (ACS transparency is binary).</summary>
    public int AlphaThreshold { get; }
    public IReadOnlyList<uint> Palette => palette;

    CanvasRaster(int width, int height, byte[]? indices, byte[]? rgba, uint[] palette, byte key, int alphaThreshold)
    {
        if (width < 1 || height < 1 || width > IndexedPixelOperations.MaxDimension || height > IndexedPixelOperations.MaxDimension)
            throw new ArgumentOutOfRangeException(nameof(width), "Canvas dimensions must be 1..2048.");
        Width = width; Height = height; this.indices = indices; this.rgba = rgba; this.palette = palette; TransparentIndex = key; AlphaThreshold = alphaThreshold;
    }

    /// <summary>Wraps top-down canvas indices. The array is adopted, not copied; the caller must not change it afterwards.</summary>
    public static CanvasRaster FromIndices(int width, int height, byte[] indices, IReadOnlyList<uint> palette, byte transparentIndex)
    {
        ArgumentNullException.ThrowIfNull(indices); ArgumentNullException.ThrowIfNull(palette);
        if (indices.Length != width * height) throw new ArgumentException("Supply exactly width × height canvas indices.", nameof(indices));
        return new(width, height, indices, null, palette.ToArray(), transparentIndex, 128);
    }

    /// <summary>Places an RGBA image on a transparent canvas at (x, y). Pixels outside the canvas are dropped.</summary>
    public static CanvasRaster FromRgba(RgbaBitmap image, int canvasWidth, int canvasHeight, int x = 0, int y = 0, int alphaThreshold = 128)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (alphaThreshold is < 1 or > 255) throw new ArgumentOutOfRangeException(nameof(alphaThreshold));
        var source = image.Pixels; var output = new byte[checked(canvasWidth * canvasHeight * 4)];
        for (int row = Math.Max(0, y); row < Math.Min(canvasHeight, y + image.Height); row++)
        {
            int left = Math.Max(0, x), right = Math.Min(canvasWidth, x + image.Width);
            if (right > left) source.Slice(((row - y) * image.Width + left - x) * 4, (right - left) * 4).CopyTo(output.AsSpan((row * canvasWidth + left) * 4));
        }
        return new(canvasWidth, canvasHeight, null, output, [], 0, alphaThreshold);
    }

    public bool IsOpaque(int pixel) => indices != null ? indices[pixel] != TransparentIndex : rgba![pixel * 4 + 3] >= AlphaThreshold;

    /// <summary>Displayed color as 0xRRGGBB; meaningful only for opaque pixels.</summary>
    public int Rgb(int pixel)
    {
        if (indices != null) { byte i = indices[pixel]; return i < palette.Length ? (int)(palette[i] & 0xFFFFFF) : 0; }
        int at = pixel * 4; return rgba![at] << 16 | rgba[at + 1] << 8 | rgba[at + 2];
    }

    /// <summary>Palette index of a pixel; -1 when the raster is not indexed.</summary>
    public int IndexAt(int pixel) => indices != null ? indices[pixel] : -1;

    /// <summary>Copy of the canvas indices (indexed rasters only).</summary>
    public byte[] CopyIndices() => indices?.ToArray() ?? throw new InvalidOperationException("This raster has no palette indices.");
    internal ReadOnlySpan<byte> IndexSpan => indices;

    /// <summary>Straight RGBA rendering with binary alpha (opaque pixels 255, transparent 0,0,0,0).</summary>
    public RgbaBitmap ToBitmap()
    {
        var output = new byte[PixelCount * 4];
        for (int i = 0; i < PixelCount; i++)
        {
            if (!IsOpaque(i)) continue;
            int color = Rgb(i), at = i * 4; output[at] = (byte)(color >> 16); output[at + 1] = (byte)(color >> 8); output[at + 2] = (byte)color; output[at + 3] = 255;
        }
        return RgbaBitmap.Adopt(Width, Height, output);
    }

    /// <summary>Bounds of opaque pixels, optionally only those inside <paramref name="mask"/>.</summary>
    public BoundsRect VisibleBounds(CanvasMask? mask = null)
    {
        int left = Width, top = Height, right = 0, bottom = 0;
        var area = mask?.Bounds ?? new BoundsRect(0, 0, Width, Height);
        for (int y = area.Top; y < area.Bottom; y++)
            for (int x = area.Left; x < area.Right; x++)
            {
                int i = y * Width + x;
                if ((mask == null || mask[i]) && IsOpaque(i)) { left = Math.Min(left, x); right = Math.Max(right, x + 1); top = Math.Min(top, y); bottom = Math.Max(bottom, y + 1); }
            }
        return right > left ? new(left, top, right, bottom) : BoundsRect.Empty;
    }
}
