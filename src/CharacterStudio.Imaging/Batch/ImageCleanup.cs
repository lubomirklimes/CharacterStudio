using CharacterRuntime.Acs;
namespace CharacterStudio.Imaging;

/// <summary>How a solid GIF background is removed. All steps are deterministic and work on a copy of the source pixels.</summary>
/// <param name="Enabled">Remove the background at all.</param>
/// <param name="Tolerance">Largest per-channel difference from the background color that still counts as background.</param>
/// <param name="BorderConnectedOnly">Remove only background connected to the image border (keeps enclosed areas such as white fur).
/// When false, every pixel close to the background color is removed.</param>
/// <param name="DefringePasses">How many one-pixel rings of pale edge pixels (anti-aliasing halos) to remove after the background.</param>
/// <param name="FringeTolerance">Largest per-channel difference from the background color for an edge pixel to count as halo.</param>
/// <param name="DarkenEdges">Recolor remaining light edge pixels with their darkest clearly darker neighbor, so outlines stay solid on dark backgrounds.</param>
/// <param name="SpeckMaxPixels">Remove isolated opaque specks of at most this many pixels (0 keeps everything).</param>
public sealed record BackgroundCleanupOptions(bool Enabled = true, int Tolerance = 24, bool BorderConnectedOnly = true, int DefringePasses = 1,
    int FringeTolerance = 96, bool DarkenEdges = false, int SpeckMaxPixels = 0)
{
    public static readonly BackgroundCleanupOptions Off = new(Enabled: false);
}

/// <summary>What one cleanup run changed.</summary>
public sealed record CleanupStatistics(int Removed, int Defringed, int Darkened, int Specks)
{
    public static readonly CleanupStatistics None = new(0, 0, 0, 0);
    public CleanupStatistics Add(CleanupStatistics other) => new(Removed + other.Removed, Defringed + other.Defringed, Darkened + other.Darkened, Specks + other.Specks);
}

/// <summary>Background removal, defringing and speck cleanup for composited GIF frames (RGBA, alpha 0 or 255).</summary>
public static class ImageCleanup
{
    /// <summary>The background color of a frame: the most common color of its four corners, or null when a corner is transparent.</summary>
    public static (byte R, byte G, byte B)? DetectBackground(RgbaBitmap frame)
    {
        var p = frame.ToArray(); int w = frame.Width, h = frame.Height;
        var corners = new[] { 0, w - 1, (h - 1) * w, (h - 1) * w + w - 1 };
        if (corners.Any(i => p[i * 4 + 3] < 128)) return null;
        var colors = corners.Select(i => (p[i * 4], p[i * 4 + 1], p[i * 4 + 2])).ToArray();
        return colors.GroupBy(c => c).OrderByDescending(g => g.Count()).ThenBy(g => g.Key.Item1 + g.Key.Item2 + g.Key.Item3).First().Key;
    }

    /// <summary>Returns a cleaned copy of <paramref name="frame"/>; the background is detected from the frame's own corners.</summary>
    public static (RgbaBitmap Image, CleanupStatistics Stats) Clean(RgbaBitmap frame, BackgroundCleanupOptions options)
    {
        if (!options.Enabled || DetectBackground(frame) is not { } bg) return (frame, CleanupStatistics.None);
        var rgba = frame.ToArray(); int w = frame.Width, h = frame.Height;
        bool Near((byte R, byte G, byte B) c, int i, int tolerance) => rgba[i * 4 + 3] >= 128 && Math.Abs(rgba[i * 4] - c.R) <= tolerance && Math.Abs(rgba[i * 4 + 1] - c.G) <= tolerance && Math.Abs(rgba[i * 4 + 2] - c.B) <= tolerance;
        int removed = 0;
        if (options.BorderConnectedOnly)
        {
            var pending = new Stack<int>();
            void Seed(int i) { if (Near(bg, i, options.Tolerance)) { rgba[i * 4 + 3] = 0; removed++; pending.Push(i); } }
            for (int x = 0; x < w; x++) { Seed(x); Seed((h - 1) * w + x); }
            for (int y = 0; y < h; y++) { Seed(y * w); Seed(y * w + w - 1); }
            while (pending.Count > 0)
            {
                int i = pending.Pop(), x = i % w, y = i / w;
                if (x > 0) Seed(i - 1); if (x < w - 1) Seed(i + 1); if (y > 0) Seed(i - w); if (y < h - 1) Seed(i + w);
            }
        }
        else for (int i = 0; i < w * h; i++) if (Near(bg, i, options.Tolerance)) { rgba[i * 4 + 3] = 0; removed++; }

        bool Transparent(int x, int y) => x < 0 || y < 0 || x >= w || y >= h || rgba[(y * w + x) * 4 + 3] < 128;
        bool OnEdge(int i) { int x = i % w, y = i / w; for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) if ((dx | dy) != 0 && Transparent(x + dx, y + dy)) return true; return false; }

        // Halo removal: pale pixels on the outer edge that still resemble the background (anti-aliasing against it).
        int defringed = 0;
        for (int pass = 0; pass < options.DefringePasses; pass++)
        {
            var ring = new List<int>();
            for (int i = 0; i < w * h; i++) if (rgba[i * 4 + 3] >= 128 && OnEdge(i) && Near(bg, i, options.FringeTolerance)) ring.Add(i);
            foreach (int i in ring) rgba[i * 4 + 3] = 0;
            defringed += ring.Count; if (ring.Count == 0) break;
        }

        // Optional: edge pixels lighter than the outline behind them take the darkest inner neighbor's color.
        int darkened = 0;
        if (options.DarkenEdges)
        {
            var changes = new List<(int Index, int Source)>();
            for (int i = 0; i < w * h; i++)
            {
                if (rgba[i * 4 + 3] < 128 || !OnEdge(i)) continue;
                int x = i % w, y = i / w, best = -1, bestLum = Lum(rgba, i);
                for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, ny = y + dy; if ((dx | dy) == 0 || Transparent(nx, ny)) continue;
                    int n = ny * w + nx; int lum = Lum(rgba, n); if (lum + 48 < bestLum) { bestLum = lum; best = n; }
                }
                if (best >= 0) changes.Add((i, best));
            }
            foreach (var (index, source) in changes) { rgba[index * 4] = rgba[source * 4]; rgba[index * 4 + 1] = rgba[source * 4 + 1]; rgba[index * 4 + 2] = rgba[source * 4 + 2]; }
            darkened = changes.Count;
        }

        // Optional: isolated specks (8-connected opaque groups of at most N pixels).
        int specks = 0;
        if (options.SpeckMaxPixels > 0)
        {
            var label = new int[w * h]; int next = 0; var stack = new Stack<int>(); var members = new List<int>();
            for (int start = 0; start < w * h; start++)
            {
                if (rgba[start * 4 + 3] < 128 || label[start] != 0) continue;
                next++; members.Clear(); stack.Push(start); label[start] = next;
                while (stack.Count > 0)
                {
                    int i = stack.Pop(); members.Add(i); int x = i % w, y = i / w;
                    for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy; if (Transparent(nx, ny)) continue;
                        int n = ny * w + nx; if (label[n] == 0) { label[n] = next; stack.Push(n); }
                    }
                }
                if (members.Count <= options.SpeckMaxPixels) { foreach (int i in members) rgba[i * 4 + 3] = 0; specks += members.Count; }
            }
        }
        for (int i = 0; i < w * h; i++) if (rgba[i * 4 + 3] < 128) { rgba[i * 4] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = rgba[i * 4 + 3] = 0; } else rgba[i * 4 + 3] = 255;
        return (new RgbaBitmap(w, h, rgba), new(removed, defringed, darkened, specks));
    }

    /// <summary>Counts halo pixels: light (luminance at least 150) opaque pixels on the silhouette edge that sit next to a dark
    /// outline pixel (luminance below 90) — the pale rim that shows around a dark outline on a black desktop. Light areas that
    /// are not beside the outline (white fur, a soft ground shadow) are not counted.</summary>
    public static int HaloPixels(RgbaBitmap image, int light = 150, int dark = 90)
    {
        var p = image.ToArray(); int w = image.Width, h = image.Height, count = 0;
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            int i = y * w + x; if (p[i * 4 + 3] < 128 || Lum(p, i) < light) continue;
            bool edge = false, outline = false;
            for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
            {
                if ((dx | dy) == 0) continue; int nx = x + dx, ny = y + dy;
                if (nx < 0 || ny < 0 || nx >= w || ny >= h || p[(ny * w + nx) * 4 + 3] < 128) edge = true;
                else if (Lum(p, ny * w + nx) < dark) outline = true;
            }
            if (edge && outline) count++;
        }
        return count;
    }
    static int Lum(ReadOnlySpan<byte> p, int i) => (p[i * 4] * 299 + p[i * 4 + 1] * 587 + p[i * 4 + 2] * 114) / 1000;
    static int Lum(byte[] p, int i) => Lum((ReadOnlySpan<byte>)p, i);
}
