using CharacterRuntime.Acs;
namespace CharacterStudio.Imaging.Repair;

/// <summary>Brush footprint shape. Round dabs follow the pixel editor's disc; square dabs fill the whole diameter × diameter block.</summary>
public enum BrushShape { Round, Square }

/// <summary>How a new selection combines with the current one: replace (no modifier), add (Shift), subtract (Alt), intersect (Shift+Alt).</summary>
public enum SelectionCombine { Replace, Add, Subtract, Intersect }

/// <summary>
/// A pixel selection in character-canvas coordinates: a rectangle, or a free pixel mask built with add/subtract brushes.
/// The bounds always enclose every selected pixel. Version increases on every change so cached results can be invalidated.
/// </summary>
public sealed class CanvasMask
{
    readonly bool[] bits;
    int left, top, right, bottom, count;
    public int Width { get; }
    public int Height { get; }
    public long Version { get; private set; }
    /// <summary>Number of selected pixels.</summary>
    public int Count => count;
    public bool IsEmpty => count == 0;
    /// <summary>Tight bounds of the selected pixels (empty when nothing is selected).</summary>
    public BoundsRect Bounds => count == 0 ? BoundsRect.Empty : new(left, top, right, bottom);
    /// <summary>True when the selection is exactly its bounding rectangle.</summary>
    public bool IsRectangle => count > 0 && count == Bounds.Width * Bounds.Height;

    public CanvasMask(int width, int height)
    {
        if (width < 1 || height < 1 || width > IndexedPixelOperations.MaxDimension || height > IndexedPixelOperations.MaxDimension)
            throw new ArgumentOutOfRangeException(nameof(width), "Mask dimensions must be 1..2048.");
        Width = width; Height = height; bits = new bool[width * height];
    }

    public bool this[int pixel] => bits[pixel];
    public bool Contains(int x, int y) => (uint)x < (uint)Width && (uint)y < (uint)Height && bits[y * Width + x];

    public static CanvasMask FromRectangle(int width, int height, BoundsRect rect) { var mask = new CanvasMask(width, height); mask.SetRectangle(rect, true); return mask; }
    public static CanvasMask All(int width, int height) => FromRectangle(width, height, new(0, 0, width, height));

    public CanvasMask Clone()
    {
        var copy = new CanvasMask(Width, Height); bits.CopyTo(copy.bits, 0);
        copy.left = left; copy.top = top; copy.right = right; copy.bottom = bottom; copy.count = count; copy.Version = Version; return copy;
    }

    public void Clear() { if (count == 0) return; Array.Clear(bits); count = 0; left = top = right = bottom = 0; Version++; }

    /// <summary>Replaces the selection with a rectangle (clipped to the canvas).</summary>
    public void Select(BoundsRect rect) { Array.Clear(bits); count = 0; left = top = right = bottom = 0; SetRectangle(rect, true); Version++; }

    /// <summary>Adds (<paramref name="value"/> true) or subtracts a rectangle, clipped to the canvas.</summary>
    public void SetRectangle(BoundsRect rect, bool value)
    {
        var r = Clip(rect); if (r.IsEmpty) return;
        for (int y = r.Top; y < r.Bottom; y++) for (int x = r.Left; x < r.Right; x++) Set(y * Width + x, x, y, value);
        if (!value) Tighten();
        Version++;
    }

    /// <summary>Adds or subtracts a round brush dab of the given diameter centered on pixel (x, y). Diameter 1 is one pixel.</summary>
    public void Brush(int x, int y, int diameter, bool value, BrushShape shape = BrushShape.Round)
    {
        foreach (int pixel in BrushPixels(x, y, diameter, shape)) Set(pixel, pixel % Width, pixel / Width, value);
        if (!value) Tighten();
        Version++;
    }

    /// <summary>Adds or subtracts a stroke of dabs between two points (inclusive).</summary>
    public void Stroke(int x0, int y0, int x1, int y1, int diameter, bool value, BrushShape shape = BrushShape.Round)
    {
        foreach (var (x, y) in LinePoints(x0, y0, x1, y1)) foreach (int pixel in BrushPixels(x, y, diameter, shape)) Set(pixel, pixel % Width, pixel / Width, value);
        if (!value) Tighten();
        Version++;
    }

    /// <summary>Moves the selection by whole pixels; pixels moved off the canvas are dropped.</summary>
    public void Offset(int dx, int dy)
    {
        if ((dx == 0 && dy == 0) || count == 0) return;
        var source = bits.ToArray(); var area = Bounds; Array.Clear(bits); count = 0; left = top = right = bottom = 0;
        for (int y = area.Top; y < area.Bottom; y++) for (int x = area.Left; x < area.Right; x++)
        {
            if (!source[y * Width + x]) continue; int nx = x + dx, ny = y + dy;
            if ((uint)nx < (uint)Width && (uint)ny < (uint)Height) Set(ny * Width + nx, nx, ny, true);
        }
        Version++;
    }

    /// <summary>Intersection with another mask of the same size (new instance).</summary>
    public CanvasMask Intersect(CanvasMask other)
    {
        if (other.Width != Width || other.Height != Height) throw new ArgumentException("Masks must have the same canvas size.", nameof(other));
        var result = new CanvasMask(Width, Height); var area = Bounds;
        for (int y = area.Top; y < area.Bottom; y++) for (int x = area.Left; x < area.Right; x++) { int i = y * Width + x; if (bits[i] && other.bits[i]) result.Set(i, x, y, true); }
        return result;
    }

    /// <summary>Union with another mask of the same size (new instance).</summary>
    public CanvasMask Union(CanvasMask other)
    {
        Same(other); var result = Clone(); var area = other.Bounds;
        for (int y = area.Top; y < area.Bottom; y++) for (int x = area.Left; x < area.Right; x++) { int i = y * Width + x; if (other.bits[i]) result.Set(i, x, y, true); }
        result.Version = Math.Max(Version, other.Version) + 1; return result;
    }

    /// <summary>This mask without the pixels of <paramref name="other"/> (new instance).</summary>
    public CanvasMask Subtract(CanvasMask other)
    {
        Same(other); var result = new CanvasMask(Width, Height); var area = Bounds;
        for (int y = area.Top; y < area.Bottom; y++) for (int x = area.Left; x < area.Right; x++) { int i = y * Width + x; if (bits[i] && !other.bits[i]) result.Set(i, x, y, true); }
        result.Version = Math.Max(Version, other.Version) + 1; return result;
    }

    /// <summary>Every canvas pixel that is not selected (new instance).</summary>
    public CanvasMask Invert()
    {
        var result = new CanvasMask(Width, Height);
        for (int i = 0; i < bits.Length; i++) if (!bits[i]) result.Set(i, i % Width, i / Width, true);
        result.Version = Version + 1; return result;
    }

    /// <summary>Combines <paramref name="other"/> into a new mask by <paramref name="mode"/> (the selection modifiers: replace, Shift add,
    /// Alt subtract, Shift+Alt intersect).</summary>
    public CanvasMask Combine(CanvasMask other, SelectionCombine mode) => mode switch
    {
        SelectionCombine.Add => Union(other),
        SelectionCombine.Subtract => Subtract(other),
        SelectionCombine.Intersect => Intersect(other),
        _ => other.Clone(),
    };

    /// <summary>A mask holding exactly the given canvas pixels.</summary>
    public static CanvasMask FromPixels(int width, int height, IEnumerable<int> pixels)
    {
        var mask = new CanvasMask(width, height);
        foreach (int p in pixels) if ((uint)p < (uint)mask.bits.Length) mask.Set(p, p % width, p / width, true);
        mask.Version = 1; return mask;
    }

    /// <summary>Freehand/polygon lasso: the pixels whose centers lie inside the closed polygon (even-odd rule), plus the pixels its outline
    /// passes through, so a thin stroke still selects what it touches. Points are canvas coordinates (sub-pixel allowed).</summary>
    public static CanvasMask FromPolygon(int width, int height, IReadOnlyList<(double X, double Y)> points)
    {
        var mask = new CanvasMask(width, height); if (points.Count == 0) return mask;
        if (points.Count >= 3)
        {
            double top = points.Min(p => p.Y), bottom = points.Max(p => p.Y); var crossings = new List<double>();
            for (int y = Math.Max(0, (int)Math.Floor(top)); y <= Math.Min(height - 1, (int)Math.Ceiling(bottom)); y++)
            {
                double cy = y + 0.5; crossings.Clear();
                for (int i = 0; i < points.Count; i++)
                {
                    var a = points[i]; var b = points[(i + 1) % points.Count];
                    if (a.Y <= cy && b.Y > cy || b.Y <= cy && a.Y > cy) crossings.Add(a.X + (cy - a.Y) / (b.Y - a.Y) * (b.X - a.X));
                }
                crossings.Sort();
                for (int c = 0; c + 1 < crossings.Count; c += 2)
                {
                    int x0 = Math.Max(0, (int)Math.Ceiling(crossings[c] - 0.5)), x1 = Math.Min(width - 1, (int)Math.Floor(crossings[c + 1] - 0.5));
                    for (int x = x0; x <= x1; x++) mask.Set(y * width + x, x, y, true);
                }
            }
        }
        for (int i = 0; i < points.Count; i++)
        {
            var a = points[i]; var b = points[(i + 1) % points.Count];
            foreach (var (x, y) in LinePoints((int)Math.Floor(a.X), (int)Math.Floor(a.Y), (int)Math.Floor(b.X), (int)Math.Floor(b.Y)))
                if ((uint)x < (uint)width && (uint)y < (uint)height) mask.Set(y * width + x, x, y, true);
        }
        mask.Version = 1; return mask;
    }

    /// <summary>Selected canvas pixel indices in row-major order.</summary>
    public IEnumerable<int> Pixels()
    {
        var area = Bounds;
        for (int y = area.Top; y < area.Bottom; y++) for (int x = area.Left; x < area.Right; x++) { int i = y * Width + x; if (bits[i]) yield return i; }
    }

    void Same(CanvasMask other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (other.Width != Width || other.Height != Height) throw new ArgumentException("Masks must have the same canvas size.", nameof(other));
    }

    /// <summary>Pixels of a round dab of <paramref name="diameter"/> pixels (1 and 2 are squares) at (cx, cy), clipped to the canvas.
    /// Even diameters extend one pixel further right and down, like the pixel editor's pencil grid.</summary>
    public IEnumerable<int> BrushPixels(int cx, int cy, int diameter, BrushShape shape = BrushShape.Round)
    {
        foreach (var (dx, dy) in Footprint(diameter, shape))
        {
            int x = cx + dx, y = cy + dy;
            if ((uint)x < (uint)Width && (uint)y < (uint)Height) yield return y * Width + x;
        }
    }

    /// <summary>Offsets of one dab relative to its center pixel: exactly the footprint the canvas outline shows.</summary>
    public static IEnumerable<(int Dx, int Dy)> Footprint(int diameter, BrushShape shape = BrushShape.Round)
    {
        diameter = Math.Clamp(diameter, 1, 512); int low = -(diameter - 1) / 2, high = diameter / 2;
        double center = (low + high) / 2.0, radius = diameter / 2.0 + 0.01;
        for (int dy = low; dy <= high; dy++) for (int dx = low; dx <= high; dx++)
        {
            if (shape == BrushShape.Round && diameter > 2 && (dx - center) * (dx - center) + (dy - center) * (dy - center) > radius * radius) continue;
            yield return (dx, dy);
        }
    }

    /// <summary>The mask scaled (nearest neighbor) so its bounds become <paramref name="target"/>; used to resize an irregular
    /// selection without losing its shape. Pixels outside the canvas are dropped.</summary>
    public CanvasMask Resized(BoundsRect target)
    {
        var result = new CanvasMask(Width, Height); var source = Bounds;
        if (count == 0 || target.IsEmpty) return result;
        for (int y = Math.Max(0, target.Top); y < Math.Min(Height, target.Bottom); y++)
        {
            int sy = source.Top + (int)((long)(y - target.Top) * source.Height / target.Height);
            for (int x = Math.Max(0, target.Left); x < Math.Min(Width, target.Right); x++)
            {
                int sx = source.Left + (int)((long)(x - target.Left) * source.Width / target.Width);
                if (bits[sy * Width + sx]) result.Set(y * Width + x, x, y, true);
            }
        }
        result.Version = Version + 1; return result;
    }

    /// <summary>Copies the selected pixels of <paramref name="other"/> (same canvas size) into this mask, replacing it.</summary>
    public void Assign(CanvasMask other)
    {
        if (other.Width != Width || other.Height != Height) throw new ArgumentException("Masks must have the same canvas size.", nameof(other));
        other.bits.CopyTo(bits, 0); left = other.left; top = other.top; right = other.right; bottom = other.bottom; count = other.count; Version = Math.Max(Version, other.Version) + 1;
    }

    /// <summary>Row-major run-length encoding of the selected pixels: alternating run lengths starting with an unselected run.
    /// Compact for editor-only storage of region presets.</summary>
    public int[] ToRuns()
    {
        var runs = new List<int>(); bool state = false; int run = 0;
        foreach (bool bit in bits) { if (bit == state) { run++; continue; } runs.Add(run); state = bit; run = 1; }
        runs.Add(run); return runs.ToArray();
    }

    /// <summary>Restores a mask from <see cref="ToRuns"/>. The runs must cover exactly width × height pixels.</summary>
    public static CanvasMask FromRuns(int width, int height, IReadOnlyList<int> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        var mask = new CanvasMask(width, height); long total = 0; bool state = false; int at = 0;
        foreach (int run in runs)
        {
            if (run < 0) throw new ArgumentException("Mask runs must not be negative.", nameof(runs));
            total += run; if (total > (long)width * height) throw new ArgumentException("Mask runs exceed the canvas size.", nameof(runs));
            if (state) for (int i = at; i < at + run; i++) mask.Set(i, i % width, i / width, true);
            at += run; state = !state;
        }
        if (total != (long)width * height) throw new ArgumentException("Mask runs must cover the whole canvas.", nameof(runs));
        mask.Version = 1; return mask;
    }

    public static IEnumerable<(int X, int Y)> LinePoints(int x0, int y0, int x1, int y1)
    {
        int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, error = dx + dy;
        while (true)
        {
            yield return (x0, y0);
            if (x0 == x1 && y0 == y1) yield break;
            int twice = 2 * error;
            if (twice >= dy) { error += dy; x0 += sx; }
            if (twice <= dx) { error += dx; y0 += sy; }
        }
    }

    BoundsRect Clip(BoundsRect rect) => new(Math.Max(0, rect.Left), Math.Max(0, rect.Top), Math.Min(Width, rect.Right), Math.Min(Height, rect.Bottom));

    void Set(int pixel, int x, int y, bool value)
    {
        if (bits[pixel] == value) return;
        bits[pixel] = value;
        if (value)
        {
            if (count++ == 0) { left = x; top = y; right = x + 1; bottom = y + 1; }
            else { left = Math.Min(left, x); top = Math.Min(top, y); right = Math.Max(right, x + 1); bottom = Math.Max(bottom, y + 1); }
        }
        else count--;
    }

    void Tighten()
    {
        if (count == 0) { left = top = right = bottom = 0; return; }
        int l = Width, t = Height, r = 0, b = 0;
        for (int y = top; y < bottom; y++) for (int x = left; x < right; x++)
            if (bits[y * Width + x]) { l = Math.Min(l, x); r = Math.Max(r, x + 1); t = Math.Min(t, y); b = Math.Max(b, y + 1); }
        left = l; top = t; right = r; bottom = b;
    }
}
