using CharacterRuntime.Acs;
namespace CharacterStudio.Imaging.Repair;

/// <summary>One connected component: size, bounds, whether it touches the canvas border, and its pixels (row-major).</summary>
public sealed record ComponentInfo(int Id, int Count, BoundsRect Bounds, bool TouchesBorder, int[] Pixels);

/// <summary>
/// Shared, bounded image-analysis primitives for A6 diagnostics (and anything else that needs them): connected components, enclosed
/// transparency, edge pixels, distances to transparency, local neighborhoods, robust statistics and small morphology. Everything works on
/// canvas rasters or plain pixel predicates, allocates per call, and never touches WPF or project state.
/// </summary>
public static class RasterAnalysis
{
    static readonly (int Dx, int Dy)[] Four = [(1, 0), (-1, 0), (0, 1), (0, -1)];
    static readonly (int Dx, int Dy)[] Eight = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, -1), (1, -1), (-1, 1)];

    /// <summary>Connected components of the pixels accepted by <paramref name="member"/> (inside <paramref name="limit"/> when given), 4- or
    /// 8-connected. Components larger than <paramref name="keepPixelsUpTo"/> report their size and bounds but not their pixel list (bounded memory).</summary>
    public static IReadOnlyList<ComponentInfo> Components(int width, int height, Func<int, bool> member, bool eightConnected, CanvasMask? limit = null, int keepPixelsUpTo = int.MaxValue, CancellationToken cancellation = default)
    {
        var label = new int[width * height]; var result = new List<ComponentInfo>(); var queue = new Queue<int>(); var neighbors = eightConnected ? Eight : Four;
        var area = limit?.Bounds ?? new BoundsRect(0, 0, width, height);
        for (int y = area.Top; y < area.Bottom; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (int x = area.Left; x < area.Right; x++)
            {
                int start = y * width + x; if (label[start] != 0 || limit != null && !limit[start] || !member(start)) continue;
                int id = result.Count + 1; label[start] = id; queue.Enqueue(start);
                int count = 0, l = x, t = y, r = x + 1, b = y + 1; bool border = false; var pixels = new List<int>();
                while (queue.Count > 0)
                {
                    int p = queue.Dequeue(); int px = p % width, py = p / width; count++;
                    if (pixels.Count <= keepPixelsUpTo) pixels.Add(p);
                    l = Math.Min(l, px); t = Math.Min(t, py); r = Math.Max(r, px + 1); b = Math.Max(b, py + 1);
                    if (px == 0 || py == 0 || px == width - 1 || py == height - 1) border = true;
                    foreach (var (dx, dy) in neighbors)
                    {
                        int nx = px + dx, ny = py + dy; if ((uint)nx >= (uint)width || (uint)ny >= (uint)height) continue;
                        int n = ny * width + nx; if (label[n] != 0 || limit != null && !limit[n] || !member(n)) continue;
                        label[n] = id; queue.Enqueue(n);
                    }
                }
                pixels.Sort();
                result.Add(new(id, count, new(l, t, r, b), border, count <= keepPixelsUpTo ? pixels.ToArray() : []));
            }
        }
        return result;
    }

    /// <summary>Opaque components of a raster.</summary>
    public static IReadOnlyList<ComponentInfo> OpaqueComponents(CanvasRaster raster, bool eightConnected, CanvasMask? limit = null, int keepPixelsUpTo = 4096) =>
        Components(raster.Width, raster.Height, raster.IsOpaque, eightConnected, limit, keepPixelsUpTo);

    /// <summary>Transparent components that do not touch the canvas border (4-connected): holes enclosed by artwork.</summary>
    public static IReadOnlyList<ComponentInfo> EnclosedTransparency(CanvasRaster raster, int keepPixelsUpTo = 4096) =>
        Components(raster.Width, raster.Height, p => !raster.IsOpaque(p), false, null, keepPixelsUpTo).Where(c => !c.TouchesBorder).ToArray();

    /// <summary>An opaque pixel with a transparent 4-neighbor (pixels outside the canvas count as transparent): the silhouette edge.</summary>
    public static bool IsEdge(CanvasRaster raster, int pixel)
    {
        if (!raster.IsOpaque(pixel)) return false; int w = raster.Width, h = raster.Height, x = pixel % w, y = pixel / w;
        foreach (var (dx, dy) in Four)
        {
            int nx = x + dx, ny = y + dy;
            if ((uint)nx >= (uint)w || (uint)ny >= (uint)h || !raster.IsOpaque(ny * w + nx)) return true;
        }
        return false;
    }

    /// <summary>Chessboard distance of every opaque pixel to the nearest transparent pixel (outside the canvas counts as transparent),
    /// capped at <paramref name="max"/>; transparent pixels are 0.</summary>
    public static byte[] DistanceToTransparent(CanvasRaster raster, int max = 8)
    {
        int w = raster.Width, h = raster.Height; var d = new byte[w * h]; var queue = new Queue<int>(); max = Math.Clamp(max, 1, 254);
        for (int i = 0; i < d.Length; i++)
        {
            if (!raster.IsOpaque(i)) { d[i] = 0; continue; }
            d[i] = 255; int x = i % w, y = i / w; if (x == 0 || y == 0 || x == w - 1 || y == h - 1) { d[i] = 1; queue.Enqueue(i); }
        }
        for (int i = 0; i < d.Length; i++)
        {
            if (d[i] != 0) continue; int x = i % w, y = i / w;
            foreach (var (dx, dy) in Eight) { int nx = x + dx, ny = y + dy; if ((uint)nx < (uint)w && (uint)ny < (uint)h && d[ny * w + nx] == 255) { d[ny * w + nx] = 1; queue.Enqueue(ny * w + nx); } }
        }
        while (queue.Count > 0)
        {
            int p = queue.Dequeue(); if (d[p] >= max) continue; int x = p % w, y = p / w;
            foreach (var (dx, dy) in Eight) { int nx = x + dx, ny = y + dy; if ((uint)nx < (uint)w && (uint)ny < (uint)h && d[ny * w + nx] == 255) { d[ny * w + nx] = (byte)(d[p] + 1); queue.Enqueue(ny * w + nx); } }
        }
        for (int i = 0; i < d.Length; i++) if (d[i] == 255) d[i] = (byte)max;
        return d;
    }

    /// <summary>Luminance per pixel (Rec. 601); NaN for transparent pixels.</summary>
    public static double[] Luminances(CanvasRaster raster)
    {
        var result = new double[raster.PixelCount];
        for (int i = 0; i < result.Length; i++) result[i] = raster.IsOpaque(i) ? ColorMatching.Luminance(raster.Rgb(i)) : double.NaN;
        return result;
    }

    /// <summary>Median of the values (the input is reordered). Returns NaN for an empty span.</summary>
    public static double Median(Span<double> values)
    {
        if (values.Length == 0) return double.NaN; values.Sort(); int m = values.Length / 2;
        return values.Length % 2 == 1 ? values[m] : (values[m - 1] + values[m]) / 2;
    }

    /// <summary>Dilation by a (2r+1)² square (new mask).</summary>
    public static CanvasMask Dilate(CanvasMask mask, int radius)
    {
        if (radius <= 0 || mask.IsEmpty) return mask.Clone(); var hits = new HashSet<int>(); int w = mask.Width, h = mask.Height;
        foreach (int p in mask.Pixels())
        {
            int x = p % w, y = p / w;
            for (int dy = -radius; dy <= radius; dy++) for (int dx = -radius; dx <= radius; dx++) { int nx = x + dx, ny = y + dy; if ((uint)nx < (uint)w && (uint)ny < (uint)h) hits.Add(ny * w + nx); }
        }
        return CanvasMask.FromPixels(w, h, hits);
    }

    /// <summary>Groups pixels (any order) into 8- or 4-connected clusters.</summary>
    public static List<int[]> Clusters(int width, int height, IReadOnlyCollection<int> pixels, bool eightConnected = true)
    {
        var set = new HashSet<int>(pixels); var seen = new HashSet<int>(); var result = new List<int[]>(); var neighbors = eightConnected ? Eight : Four;
        foreach (int start in pixels.OrderBy(p => p))
        {
            if (!seen.Add(start)) continue; var cluster = new List<int> { start }; var queue = new Queue<int>(); queue.Enqueue(start);
            while (queue.Count > 0)
            {
                int p = queue.Dequeue(); int x = p % width, y = p / width;
                foreach (var (dx, dy) in neighbors)
                {
                    int nx = x + dx, ny = y + dy; if ((uint)nx >= (uint)width || (uint)ny >= (uint)height) continue; int n = ny * width + nx;
                    if (set.Contains(n) && seen.Add(n)) { cluster.Add(n); queue.Enqueue(n); }
                }
            }
            cluster.Sort(); result.Add(cluster.ToArray());
        }
        return result;
    }

    public static BoundsRect BoundsOf(IEnumerable<int> pixels, int width)
    {
        int l = int.MaxValue, t = int.MaxValue, r = int.MinValue, b = int.MinValue;
        foreach (int p in pixels) { int x = p % width, y = p / width; l = Math.Min(l, x); t = Math.Min(t, y); r = Math.Max(r, x + 1); b = Math.Max(b, y + 1); }
        return r > l ? new(l, t, r, b) : BoundsRect.Empty;
    }

    /// <summary>A fast content hash of an indexed raster (FNV-1a 64 over the indices), for duplicate detection and result reuse.</summary>
    public static ulong Hash(CanvasRaster raster)
    {
        ulong h = 14695981039346656037UL; var span = raster.IndexSpan;
        for (int i = 0; i < span.Length; i++) { h ^= span[i]; h *= 1099511628211UL; }
        return h ^ (ulong)raster.Width << 32 ^ (ulong)raster.Height;
    }
}
