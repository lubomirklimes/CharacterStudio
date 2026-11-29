using CharacterRuntime.Acs;
namespace CharacterStudio.Imaging.Repair;

/// <summary>Kinds of local color anomalies.</summary>
public enum ColorAnomalyKind { Bright, Dark, Color, ContourContamination }

/// <summary>Settings of the local color detector. Defaults were validated on the Večerníček production artwork (512 × 512) and synthetic
/// fixtures: they find light pixels embedded in dark outlines without reporting the paper texture of the hat, eye highlights, freckles or
/// ordinary antialiasing.</summary>
/// <param name="Radius">Neighborhood radius (square window of (2r+1)² pixels).</param>
/// <param name="Contrast">Luminance difference (Rec. 601, 0–255) between a candidate and its neighborhood median.</param>
/// <param name="Support">Share (0–1) of opaque neighbors that must be darker (bright) or lighter (dark) than the candidate by the contrast.</param>
/// <param name="MinNeighbors">Opaque neighbors required to judge a pixel at all.</param>
/// <param name="MaxCluster">Largest candidate cluster reported (larger groups are regions, such as highlights or teeth).</param>
/// <param name="ColorDistance">Local color outliers: Euclidean RGB distance from the neighborhood median color.</param>
/// <param name="UniqueRadius">A candidate whose color (within <paramref name="UniqueTolerance"/>) also appears among non-candidate pixels within this
/// radius is part of the local texture, not an anomaly. 0 disables the test.</param>
public sealed record LocalColorSettings(int Radius = 2, double Contrast = 80, double Support = 0.5, int MinNeighbors = 5, int MaxCluster = 6,
    double ColorDistance = 120, int UniqueRadius = 5, double UniqueTolerance = 48, bool Bright = true, bool Dark = false, bool LocalColor = false, bool Contour = true, double MaxDarkShare = 0.6);

/// <summary>One anomalous cluster with its evidence: pixels, indices and colors, local statistics, and the dominant index of the darker (or
/// lighter) neighbors that made it stand out (a repair suggestion).</summary>
public sealed record ColorAnomaly(ColorAnomalyKind Kind, int[] Pixels, BoundsRect Bounds, int[] Indices, int[] Colors, double Luminance, double NeighborhoodMedian,
    double Contrast, double SupportShare, int DominantNeighborIndex, bool ContourGeometry, bool UniqueColor);

/// <summary>A small component of opaque pixels away from the main artwork, or a small enclosed transparent hole.</summary>
public sealed record SmallComponent(int[] Pixels, BoundsRect Bounds, int Distance, int[] Indices);

/// <summary>Light pixels at the silhouette edge brighter than the artwork just inside it.</summary>
public sealed record EdgeCluster(int[] Pixels, BoundsRect Bounds, double Contrast, double MeanSaturation, double EdgeShare);

/// <summary>A short-lived local change: pixels where the frames before and after agree but this frame differs.</summary>
public sealed record TransientCluster(int[] Pixels, BoundsRect Bounds, int Added, int Removed, int Recolored);

/// <summary>Geometry of a frame for jitter checks: anchor X (centroid of the lowest rows), baseline (bottom), height and width of the visible pixels.</summary>
public readonly record struct FrameGeometry(bool Empty, double AnchorX, double Bottom, double Top, double Height, double Width);

/// <summary>
/// A6 deterministic detectors on composited canvases. Every detector reports concrete evidence (pixels, bounds, measurements); none decides
/// that artwork is wrong. All are pure functions of immutable rasters, so they can run on worker threads.
/// </summary>
public static class ArtworkDetectors
{
    /// <summary>Bright, dark and color outliers and bright contamination of dark contours.
    /// Bright: L(p) − median(L(N)) ≥ contrast and at least <c>Support</c> of N is darker than L(p) − contrast. Dark: mirrored. Color: Euclidean RGB
    /// distance to the per-channel neighborhood median ≥ ColorDistance with the same support rule. Contour contamination: samples darker than
    /// L(p) − contrast on BOTH sides along one of four directions within the radius (the pixel interrupts a line), a thin dark structure (2 to
    /// MaxDarkShare of the window dark, so a pupil or a dark fill around a highlight does not count) and L(p) ≥ median + contrast/4.
    /// Clusters (8-connected) larger than MaxCluster and clusters whose color also appears in the wider neighborhood (paper texture,
    /// highlights, teeth) are not reported.</summary>
    public static IReadOnlyList<ColorAnomaly> LocalColor(CanvasRaster raster, LocalColorSettings settings, CanvasMask? limit = null, CanvasMask? exclude = null, CancellationToken cancellation = default)
    {
        int w = raster.Width, h = raster.Height, r = Math.Clamp(settings.Radius, 1, 6); var lum = RasterAnalysis.Luminances(raster);
        var rgb = new int[raster.PixelCount]; for (int i = 0; i < rgb.Length; i++) rgb[i] = raster.IsOpaque(i) ? raster.Rgb(i) : -1;
        var kinds = new Dictionary<int, ColorAnomalyKind>(); var contour = new HashSet<int>(); var stats = new Dictionary<int, (double Median, double Support)>();
        var neighborL = new double[(2 * r + 1) * (2 * r + 1)]; var rs = new int[neighborL.Length]; var gs = new int[neighborL.Length]; var bs = new int[neighborL.Length];
        var area = limit?.Bounds ?? new BoundsRect(0, 0, w, h);
        for (int y = area.Top; y < area.Bottom; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (int x = area.Left; x < area.Right; x++)
            {
                int p = y * w + x; if (rgb[p] < 0 || limit != null && !limit[p] || exclude != null && exclude[p]) continue;
                double lp = lum[p]; int n = 0, darker = 0, lighter = 0;
                for (int dy = -r; dy <= r; dy++)
                {
                    int ny = y + dy; if ((uint)ny >= (uint)h) continue;
                    for (int dx = -r; dx <= r; dx++)
                    {
                        int nx = x + dx; if ((dx | dy) == 0 || (uint)nx >= (uint)w) continue; int q = ny * w + nx; if (rgb[q] < 0) continue;
                        double lq = lum[q]; neighborL[n] = lq; rs[n] = rgb[q] >> 16 & 255; gs[n] = rgb[q] >> 8 & 255; bs[n] = rgb[q] & 255; n++;
                        if (lq <= lp - settings.Contrast) darker++; else if (lq >= lp + settings.Contrast) lighter++;
                    }
                }
                if (n < settings.MinNeighbors) continue;
                // Contour contamination: darker samples (by the contrast) on both sides along a line, a thin dark structure around it (at most
                // MaxDarkShare of the window is dark: a pupil or a dark fill is not a contour), and brighter than the neighborhood median.
                if (settings.Contour && darker >= 2 && darker <= settings.MaxDarkShare * n)
                {
                    double median = RasterAnalysis.Median(neighborL.AsSpan(0, n));
                    if (lp - median >= settings.Contrast / 4 && ContourGeometry(lum, rgb, w, h, x, y, r, lp - settings.Contrast))
                    { kinds[p] = ColorAnomalyKind.Bright; contour.Add(p); stats[p] = (median, darker / (double)n); continue; }
                }
                if (settings.Bright && darker >= settings.Support * n)
                {
                    double median = RasterAnalysis.Median(neighborL.AsSpan(0, n));
                    if (lp - median >= settings.Contrast) { kinds[p] = ColorAnomalyKind.Bright; stats[p] = (median, darker / (double)n); continue; }
                }
                if (settings.Dark && lighter >= settings.Support * n)
                {
                    double median = RasterAnalysis.Median(neighborL.AsSpan(0, n));
                    if (median - lp >= settings.Contrast) { kinds[p] = ColorAnomalyKind.Dark; stats[p] = (median, lighter / (double)n); continue; }
                }
                if (settings.LocalColor)
                {
                    int mr = (int)RasterAnalysis.Median(Doubles(rs, n)), mg = (int)RasterAnalysis.Median(Doubles(gs, n)), mb = (int)RasterAnalysis.Median(Doubles(bs, n));
                    int median = mr << 16 | mg << 8 | mb;
                    if (ColorMatching.Distance(rgb[p], median) >= settings.ColorDistance)
                    {
                        int far = 0; for (int i = 0; i < n; i++) if (ColorMatching.Distance(rgb[p], rs[i] << 16 | gs[i] << 8 | bs[i]) >= settings.ColorDistance) far++;
                        if (far >= settings.Support * n) { kinds[p] = ColorAnomalyKind.Color; stats[p] = (ColorMatching.Luminance(median), far / (double)n); }
                    }
                }
            }
        }
        var result = new List<ColorAnomaly>();
        foreach (var group in kinds.GroupBy(k => k.Value == ColorAnomalyKind.Bright ? ColorAnomalyKind.Bright : k.Value))
        {
            foreach (var cluster in RasterAnalysis.Clusters(w, h, group.Select(g => g.Key).ToArray()))
            {
                if (cluster.Length > settings.MaxCluster) continue;
                // The color must not occur in the surrounding artwork; other candidate pixels (more contamination nearby) do not count as artwork.
                bool line = cluster.Any(contour.Contains), unique = settings.UniqueRadius <= 0 || UniqueColor(rgb, w, h, cluster, kinds, settings.UniqueRadius, settings.UniqueTolerance);
                if (!unique) continue;
                var kind = group.Key == ColorAnomalyKind.Bright ? (line && settings.Contour ? ColorAnomalyKind.ContourContamination : ColorAnomalyKind.Bright) : group.Key;
                if (kind == ColorAnomalyKind.Bright && !settings.Bright) continue;
                double l = cluster.Average(p => lum[p]), median = cluster.Average(p => stats[p].Median);
                result.Add(new(kind, cluster, RasterAnalysis.BoundsOf(cluster, w), cluster.Select(p => raster.IndexAt(p)).Distinct().ToArray(), cluster.Select(p => rgb[p]).Distinct().ToArray(),
                    l, median, Math.Abs(l - median), cluster.Average(p => stats[p].Support), DominantNeighbor(raster, lum, cluster, kind, settings.Contrast, l), line, unique));
            }
        }
        return result.OrderBy(a => a.Bounds.Top).ThenBy(a => a.Bounds.Left).ToArray();
    }

    static double[] Doubles(int[] values, int n) { var d = new double[n]; for (int i = 0; i < n; i++) d[i] = values[i]; return d; }

    /// <summary>Darker samples on both sides along one of four directions (within the radius): the candidate interrupts a line.</summary>
    static bool ContourGeometry(double[] lum, int[] rgb, int w, int h, int x, int y, int r, double darkBelow)
    {
        bool Dark(int px, int py) => (uint)px < (uint)w && (uint)py < (uint)h && rgb[py * w + px] >= 0 && lum[py * w + px] <= darkBelow;
        foreach (var (dx, dy) in new[] { (1, 0), (0, 1), (1, 1), (1, -1) })
        {
            bool a = false, b = false;
            for (int k = 1; k <= r; k++) { a |= Dark(x + dx * k, y + dy * k); b |= Dark(x - dx * k, y - dy * k); }
            if (a && b) return true;
        }
        return false;
    }

    static bool UniqueColor(int[] rgb, int w, int h, int[] cluster, Dictionary<int, ColorAnomalyKind> candidates, int radius, double tolerance)
    {
        var inside = new HashSet<int>(cluster);
        foreach (int p in cluster)
        {
            int x = p % w, y = p / w, color = rgb[p];
            for (int dy = -radius; dy <= radius; dy++) for (int dx = -radius; dx <= radius; dx++)
            {
                int nx = x + dx, ny = y + dy; if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue; int q = ny * w + nx;
                if (rgb[q] < 0 || inside.Contains(q) || candidates.ContainsKey(q)) continue;
                if (ColorMatching.Distance(rgb[q], color) < tolerance) return false;
            }
        }
        return true;
    }

    /// <summary>The most frequent palette index among the cluster's 8-neighbors that are not in the cluster, restricted to the evidence class (darker
    /// neighbors for bright anomalies, lighter for dark ones); -1 when there is none.</summary>
    static int DominantNeighbor(CanvasRaster raster, double[] lum, int[] cluster, ColorAnomalyKind kind, double contrast, double candidate)
    {
        int w = raster.Width, h = raster.Height; var inside = new HashSet<int>(cluster); var counts = new Dictionary<int, int>();
        foreach (int p in cluster)
        {
            int x = p % w, y = p / w;
            for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
            {
                int nx = x + dx, ny = y + dy; if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue; int q = ny * w + nx;
                if (inside.Contains(q) || !raster.IsOpaque(q)) continue;
                bool fits = kind switch { ColorAnomalyKind.Bright or ColorAnomalyKind.ContourContamination => lum[q] <= candidate - contrast / 2, ColorAnomalyKind.Dark => lum[q] >= candidate + contrast / 2, _ => true };
                if (fits) counts[raster.IndexAt(q)] = counts.GetValueOrDefault(raster.IndexAt(q)) + 1;
            }
        }
        return counts.Count == 0 ? -1 : counts.OrderByDescending(c => c.Value).ThenBy(c => c.Key).First().Key;
    }

    /// <summary>Small opaque components (≤ <paramref name="maxSize"/> px) separated from all other artwork by at least <paramref name="minDistance"/>
    /// pixels (chessboard distance). The largest component (the character) is never reported.</summary>
    public static IReadOnlyList<SmallComponent> IsolatedComponents(CanvasRaster raster, int maxSize = 4, int minDistance = 2, bool eightConnected = true, CanvasMask? limit = null, CanvasMask? exclude = null)
    {
        var components = RasterAnalysis.OpaqueComponents(raster, eightConnected, null, maxSize);
        if (components.Count < 2) return [];
        int main = components.OrderByDescending(c => c.Count).First().Id, w = raster.Width, h = raster.Height; var result = new List<SmallComponent>();
        foreach (var c in components)
        {
            if (c.Id == main || c.Count > maxSize || c.Pixels.Length == 0) continue;
            if (limit != null && !c.Pixels.All(p => limit[p]) || exclude != null && c.Pixels.Any(p => exclude[p])) continue;
            var own = new HashSet<int>(c.Pixels); int distance = int.MaxValue;
            foreach (int p in c.Pixels)
            {
                int x = p % w, y = p / w; int search = Math.Max(minDistance, 8);
                for (int d = 1; d <= search && d < distance; d++)
                    for (int dy = -d; dy <= d; dy++) for (int dx = -d; dx <= d; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != d) continue; int nx = x + dx, ny = y + dy;
                        if ((uint)nx < (uint)w && (uint)ny < (uint)h && raster.IsOpaque(ny * w + nx) && !own.Contains(ny * w + nx)) distance = Math.Min(distance, d);
                    }
            }
            if (distance < minDistance) continue;
            result.Add(new(c.Pixels, c.Bounds, distance == int.MaxValue ? -1 : distance, c.Pixels.Select(p => raster.IndexAt(p)).Distinct().ToArray()));
        }
        return result;
    }

    /// <summary>Enclosed transparent holes of at most <paramref name="maxSize"/> pixels (larger enclosed openings, such as the space between an arm
    /// and the body, are not reported).</summary>
    public static IReadOnlyList<SmallComponent> Holes(CanvasRaster raster, int maxSize = 4, CanvasMask? limit = null, CanvasMask? exclude = null) =>
        RasterAnalysis.EnclosedTransparency(raster, maxSize).Where(c => c.Count <= maxSize && c.Pixels.Length > 0
            && (limit == null || c.Pixels.All(p => limit[p])) && (exclude == null || !c.Pixels.Any(p => exclude[p])))
            .Select(c => new SmallComponent(c.Pixels, c.Bounds, 0, [])).ToArray();

    /// <summary>Halo/fringe: silhouette-edge pixels brighter (by <paramref name="contrast"/>) than the median of the artwork 1–<paramref name="depth"/>
    /// pixels inside, and desaturated (≤ <paramref name="maxSaturation"/>), grouped along the edge. <see cref="EdgeCluster.EdgeShare"/> is the share
    /// of the component's edge the cluster covers: a long consistent light border is likely an intentional outline color.</summary>
    public static IReadOnlyList<EdgeCluster> Halo(CanvasRaster raster, double contrast = 70, double maxSaturation = 0.35, int depth = 3, int maxCluster = 400, CanvasMask? limit = null, CanvasMask? exclude = null)
    {
        int w = raster.Width, h = raster.Height; var distance = RasterAnalysis.DistanceToTransparent(raster, depth + 1); var lum = RasterAnalysis.Luminances(raster);
        var candidates = new List<int>(); var contrasts = new Dictionary<int, double>(); int edges = 0; var inner = new double[(2 * depth + 1) * (2 * depth + 1)];
        for (int p = 0; p < raster.PixelCount; p++)
        {
            if (distance[p] != 1) continue; edges++;
            if (limit != null && !limit[p] || exclude != null && exclude[p]) continue;
            int x = p % w, y = p / w, n = 0;
            for (int dy = -depth; dy <= depth; dy++) for (int dx = -depth; dx <= depth; dx++)
            {
                int nx = x + dx, ny = y + dy; if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue; int q = ny * w + nx;
                if (distance[q] >= 2) inner[n++] = lum[q];
            }
            if (n < 3) continue;
            double median = RasterAnalysis.Median(inner.AsSpan(0, n));
            if (lum[p] - median >= contrast && ColorMatching.Saturation(raster.Rgb(p)) <= maxSaturation) { candidates.Add(p); contrasts[p] = lum[p] - median; }
        }
        return RasterAnalysis.Clusters(w, h, candidates).Where(c => c.Length <= maxCluster)
            .Select(c => new EdgeCluster(c, RasterAnalysis.BoundsOf(c, w), c.Average(p => contrasts[p]), c.Average(p => ColorMatching.Saturation(raster.Rgb(p))), edges == 0 ? 0 : c.Length / (double)edges)).ToArray();
    }

    /// <summary>Background residue: small disconnected components (≤ <paramref name="maxSize"/>) or edge clusters whose colors are within
    /// <paramref name="tolerance"/> of the background color, or small components touching the canvas border. A background-like color alone is not
    /// proof; the result is a candidate list.</summary>
    public static IReadOnlyList<SmallComponent> BackgroundResidue(CanvasRaster raster, int? backgroundRgb, double tolerance = 40, int maxSize = 64, int borderDistance = 2, CanvasMask? exclude = null)
    {
        int w = raster.Width, h = raster.Height; var components = RasterAnalysis.OpaqueComponents(raster, true, null, maxSize);
        int main = components.Count == 0 ? -1 : components.OrderByDescending(c => c.Count).First().Id; var result = new List<SmallComponent>();
        foreach (var c in components)
        {
            if (c.Id == main || c.Count > maxSize || c.Pixels.Length == 0 || exclude != null && c.Pixels.Any(p => exclude[p])) continue;
            bool background = backgroundRgb is { } bg && c.Pixels.Count(p => ColorMatching.Distance(raster.Rgb(p), bg) <= tolerance) * 2 >= c.Pixels.Length;
            var b = c.Bounds; bool border = b.Left < borderDistance || b.Top < borderDistance || b.Right > w - borderDistance || b.Bottom > h - borderDistance;
            if (background || border) result.Add(new(c.Pixels, c.Bounds, border ? Math.Min(Math.Min(b.Left, b.Top), Math.Min(w - b.Right, h - b.Bottom)) : -1, c.Pixels.Select(p => raster.IndexAt(p)).Distinct().ToArray()));
        }
        if (backgroundRgb is { } color)
        {
            // Thin edge-attached regions in the background color: edge pixels (distance 1) of the main artwork with that color.
            var distance = RasterAnalysis.DistanceToTransparent(raster, 2); var edge = new List<int>();
            for (int p = 0; p < raster.PixelCount; p++) if (distance[p] == 1 && (exclude == null || !exclude[p]) && ColorMatching.Distance(raster.Rgb(p), color) <= tolerance) edge.Add(p);
            foreach (var cluster in RasterAnalysis.Clusters(w, h, edge)) result.Add(new(cluster, RasterAnalysis.BoundsOf(cluster, w), 0, cluster.Select(p => raster.IndexAt(p)).Distinct().ToArray()));
        }
        return result;
    }

    /// <summary>Transient change at <paramref name="current"/>: pixels where <paramref name="before"/> and <paramref name="after"/> are equal (same
    /// opacity and index) while <paramref name="current"/> differs (and, for a longer transient, <paramref name="extra"/> frames in between),
    /// grouped into 8-connected clusters of at most <paramref name="maxCluster"/> pixels. <paramref name="alphaOnly"/> keeps silhouette changes (contour
    /// anomalies); otherwise only recolored pixels opaque in all frames are kept (color flicker). Also returns all differing pixels between
    /// before and current (to judge large coherent motion).</summary>
    public static (IReadOnlyList<TransientCluster> Clusters, int ChangedTotal) Transient(CanvasRaster before, CanvasRaster current, CanvasRaster after, bool alphaOnly, int maxCluster = 40,
        CanvasMask? exclude = null, IReadOnlyList<CanvasRaster>? extra = null, double minColorDistance = 0)
    {
        int w = current.Width, h = current.Height; var pixels = new List<int>(); int changedTotal = 0;
        for (int p = 0; p < current.PixelCount; p++)
        {
            bool ob = before.IsOpaque(p), oc = current.IsOpaque(p), oa = after.IsOpaque(p);
            bool differs(CanvasRaster r) { bool o = r.IsOpaque(p); return o != ob || o && r.IndexAt(p) != before.IndexAt(p); }
            if (differs(current)) changedTotal++;
            if (exclude != null && exclude[p]) continue;
            if (ob != oa || ob && before.IndexAt(p) != after.IndexAt(p)) continue; // before and after must agree
            // A recolored pixel counts only when its color moved at least minColorDistance (subtle texture noise is not flicker).
            bool visibly(CanvasRaster r) { bool o = r.IsOpaque(p); return o != ob || o && r.IndexAt(p) != before.IndexAt(p) && ColorMatching.Distance(r.Rgb(p), before.Rgb(p)) >= minColorDistance; }
            // Every transient frame must differ (a longer transient is not a one-frame change repeated).
            bool changed = visibly(current) && (extra == null || extra.All(visibly));
            if (!changed) continue;
            bool silhouette = oc != ob || extra != null && extra.All(r => r.IsOpaque(p) != ob);
            if (alphaOnly == silhouette) pixels.Add(p);
        }
        var clusters = RasterAnalysis.Clusters(w, h, pixels).Where(c => c.Length <= maxCluster).Select(c =>
        {
            int added = c.Count(p => current.IsOpaque(p) && !before.IsOpaque(p)), removed = c.Count(p => !current.IsOpaque(p) && before.IsOpaque(p));
            return new TransientCluster(c, RasterAnalysis.BoundsOf(c, w), added, removed, c.Length - added - removed);
        }).ToArray();
        return (clusters, changedTotal);
    }

    /// <summary>Frame geometry inside <paramref name="region"/> (whole canvas when null): visible bounds, and the anchor X as the centroid of the
    /// lowest 15 % of the visible rows (feet), which arm, hat and prop movement barely affect.</summary>
    public static FrameGeometry Geometry(CanvasRaster raster, CanvasMask? region = null)
    {
        var b = raster.VisibleBounds(region); if (b.IsEmpty) return new(true, 0, 0, 0, 0, 0);
        int w = raster.Width, rows = Math.Max(1, (int)Math.Round(b.Height * 0.15)); double sum = 0; int count = 0;
        for (int y = b.Bottom - rows; y < b.Bottom; y++) for (int x = b.Left; x < b.Right; x++) { int p = y * w + x; if ((region == null || region[p]) && raster.IsOpaque(p)) { sum += x + 0.5; count++; } }
        return new(false, count == 0 ? (b.Left + b.Right) / 2.0 : sum / count, b.Bottom, b.Top, b.Height, b.Width);
    }
}
