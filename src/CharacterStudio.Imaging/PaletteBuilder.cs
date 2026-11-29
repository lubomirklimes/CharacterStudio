using CharacterRuntime.Acs;
namespace CharacterStudio.Imaging;

/// <summary>Initial palettes for new characters. Entries use the ACS 0x00RRGGBB layout; the transparent key is always index 0
/// and its color is chosen so that no visible source color maps to it.</summary>
public static class PaletteBuilder
{
    /// <summary>Index 0 key (magenta), a 6×6×6 color cube, then a gray ramp: 256 entries suited to drawing from scratch.</summary>
    public static uint[] Standard()
    {
        var palette = new List<uint> { 0x00FF00FF };
        int[] levels = [0, 51, 102, 153, 204, 255];
        foreach (int r in levels) foreach (int g in levels) foreach (int b in levels)
            if (!(r == 255 && g == 0 && b == 255)) palette.Add(Rgb(r, g, b));
        for (int i = 1; palette.Count < 256 && i < 255; i++) { int v = i * 255 / 42; uint gray = Rgb(v, v, v); if (!palette.Contains(gray)) palette.Add(gray); }
        return palette.Take(256).ToArray();
    }

    /// <summary>A palette holding the opaque colors of <paramref name="images"/>: exact when there are at most 255 distinct colors,
    /// otherwise reduced by median cut. Index 0 is a key color that none of the images use.</summary>
    public static uint[] FromImages(IEnumerable<RgbaBitmap> images, int maxColors = 255)
    {
        var counts = new Dictionary<uint, long>();
        foreach (var image in images)
        {
            var pixels = image.ToArray();
            for (int i = 0; i < pixels.Length; i += 4)
            {
                if (pixels[i + 3] < 128) continue;
                uint c = Rgb(pixels[i], pixels[i + 1], pixels[i + 2]);
                counts[c] = counts.GetValueOrDefault(c) + 1;
            }
        }
        return FromHistogram(counts, maxColors);
    }

    /// <summary>As <see cref="FromImages"/>, from an opaque-color histogram (0x00RRGGBB → pixel count).</summary>
    public static uint[] FromHistogram(IReadOnlyDictionary<uint, long> counts, int maxColors = 255)
    {
        if (maxColors is < 1 or > 255) throw new ArgumentOutOfRangeException(nameof(maxColors));
        IEnumerable<uint> colors = counts.Count <= maxColors
            ? counts.OrderByDescending(p => p.Value).ThenBy(p => p.Key).Select(p => p.Key)
            : MedianCut(counts.ToDictionary(p => p.Key, p => p.Value), maxColors);
        var list = colors.ToList();
        uint key = KeyColor(counts.Keys);
        list.Remove(key);
        return [key, .. list];
    }

    /// <summary>The first of several conventional key colors that no visible color uses (falls back to scanning).</summary>
    static uint KeyColor(IEnumerable<uint> used)
    {
        var set = used.ToHashSet();
        foreach (uint candidate in new uint[] { 0x00FF00FF, 0x0000FF00, 0x0000FFFF, 0x00FF0080 }) if (!set.Contains(candidate)) return candidate;
        for (uint c = 0x00FF00FE; c > 0; c--) if (!set.Contains(c)) return c;
        return 0x00FF00FF;
    }

    static IEnumerable<uint> MedianCut(Dictionary<uint, long> counts, int target)
    {
        var boxes = new List<List<KeyValuePair<uint, long>>> { counts.ToList() };
        while (boxes.Count < target)
        {
            // Split the box with the widest channel range (weighted by population) at its median.
            var box = boxes.Where(b => b.Count > 1).OrderByDescending(b => Range(b).Width * Math.Log(1 + b.Sum(p => (double)p.Value))).FirstOrDefault();
            if (box == null) break;
            var (channel, _) = Range(box);
            box.Sort((a, b) => Channel(a.Key, channel).CompareTo(Channel(b.Key, channel)));
            long half = box.Sum(p => p.Value) / 2, running = 0; int split = 1;
            for (int i = 0; i < box.Count - 1; i++) { running += box[i].Value; if (running >= half) { split = i + 1; break; } }
            boxes.Remove(box); boxes.Add(box.Take(split).ToList()); boxes.Add(box.Skip(split).ToList());
        }
        return boxes.Select(b =>
        {
            long w = b.Sum(p => p.Value), r = 0, g = 0, bl = 0;
            foreach (var p in b) { r += Channel(p.Key, 0) * p.Value; g += Channel(p.Key, 1) * p.Value; bl += Channel(p.Key, 2) * p.Value; }
            return Rgb((int)(r / w), (int)(g / w), (int)(bl / w));
        }).Distinct();
    }
    static (int Channel, int Width) Range(List<KeyValuePair<uint, long>> box)
    {
        int best = 0, width = -1;
        for (int c = 0; c < 3; c++) { int lo = box.Min(p => Channel(p.Key, c)), hi = box.Max(p => Channel(p.Key, c)); if (hi - lo > width) { width = hi - lo; best = c; } }
        return (best, width);
    }
    static int Channel(uint color, int channel) => (int)(color >> (16 - channel * 8)) & 0xFF;
    static uint Rgb(int r, int g, int b) => ((uint)r << 16) | ((uint)g << 8) | (uint)b;
}
