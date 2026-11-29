using CharacterRuntime.Acs;
namespace CharacterStudio.Imaging;

/// <summary>How the batch's colors become the character's single ACS palette.</summary>
public enum PaletteStrategy
{
    /// <summary>Keep the character's current palette and map every color to its nearest entry.</summary>
    KeepCurrent,
    /// <summary>Build a new palette (exact when at most 255 colors, otherwise median cut) from the batch and the character's existing images.</summary>
    Rebuild,
}

/// <summary>Color conversion quality of the whole batch against one palette.</summary>
public sealed record PaletteQuality(long Pixels, long ExactPixels, double MeanError, int MaxError, int DistinctColors, int PaletteColors)
{
    public double ExactShare => Pixels == 0 ? 1 : (double)ExactPixels / Pixels;
    public override string ToString() => $"{DistinctColors:N0} source colors → {PaletteColors} palette entries · {ExactShare:P1} exact · mean error {MeanError:0.0} · max {MaxError}";
}

/// <summary>Shared-palette analysis, quantization and (optionally dithered) mapping for a batch of RGBA frames.</summary>
public static class BatchPalette
{
    /// <summary>Opaque color histogram of the frames (0x00RRGGBB → pixel count).</summary>
    public static Dictionary<uint, long> Histogram(IEnumerable<RgbaBitmap> frames)
    {
        var counts = new Dictionary<uint, long>();
        foreach (var frame in frames)
        {
            var p = frame.Pixels;
            for (int i = 0; i < p.Length; i += 4) if (p[i + 3] >= 128) { uint c = (uint)(p[i] << 16 | p[i + 1] << 8 | p[i + 2]); counts[c] = counts.GetValueOrDefault(c) + 1; }
        }
        return counts;
    }

    /// <summary>A palette of at most 256 entries for <paramref name="histogram"/>, with the transparent key at <paramref name="key"/>.
    /// Exact when the colors fit, otherwise reduced by population-weighted median cut.</summary>
    public static uint[] Build(IReadOnlyDictionary<uint, long> histogram, byte key = 0)
    {
        var palette = histogram.Count == 0 ? [0x00FF00FFu, 0x00000000u] : PaletteBuilder.FromHistogram(histogram);
        if (key != 0 && key < palette.Length) (palette[0], palette[key]) = (palette[key], palette[0]);
        return palette;
    }

    /// <summary>Measures how well <paramref name="palette"/> reproduces the histogram (per-channel max difference per pixel).</summary>
    public static PaletteQuality Measure(IReadOnlyDictionary<uint, long> histogram, IReadOnlyList<uint> palette, byte key)
    {
        long pixels = 0, exact = 0; double errorSum = 0; int max = 0;
        foreach (var (color, count) in histogram)
        {
            int best = int.MaxValue;
            for (int i = 0; i < palette.Count; i++)
            {
                if (i == key) continue;
                int e = Math.Max(Math.Abs((int)(color >> 16 & 255) - (int)(palette[i] >> 16 & 255)), Math.Max(Math.Abs((int)(color >> 8 & 255) - (int)(palette[i] >> 8 & 255)), Math.Abs((int)(color & 255) - (int)(palette[i] & 255))));
                if (e < best) best = e; if (e == 0) break;
            }
            pixels += count; if (best == 0) exact += count; errorSum += (double)best * count; max = Math.Max(max, best);
        }
        return new(pixels, exact, pixels == 0 ? 0 : errorSum / pixels, max, histogram.Count, palette.Count);
    }

    /// <summary>Old index → nearest index in <paramref name="next"/> (key maps to key), for remapping existing images.</summary>
    public static byte[] Remap(IReadOnlyList<uint> current, byte currentKey, IReadOnlyList<uint> next, byte nextKey)
    {
        var mapper = new PaletteMapper(next, nextKey); var table = new byte[256];
        for (int i = 0; i < 256; i++)
        {
            if (i == currentKey || i >= current.Count) { table[i] = nextKey; continue; }
            uint c = current[i];
            table[i] = mapper.Map(new RgbaBitmap(1, 1, [(byte)(c >> 16), (byte)(c >> 8), (byte)c, 255])).Indices[0];
        }
        return table;
    }
}
