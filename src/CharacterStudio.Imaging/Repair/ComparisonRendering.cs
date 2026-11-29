using CharacterRuntime.Acs;
namespace CharacterStudio.Imaging.Repair;

/// <summary>How the difference visualization shows unchanged pixels.</summary>
public enum DifferenceBackdrop { None, DimmedCurrent }

/// <summary>
/// Pure RGBA visualizations of a comparison, all in canvas coordinates and canvas size so the preview can show them with the same
/// zoom, pan and overlays as an ordinary frame. Colors: changed = magenta, only in current = orange, only in reference = cyan.
/// </summary>
public static class ComparisonRendering
{
    public const int ChangedColor = 0xE0218A, OnlyCurrentColor = 0xF28C28, OnlyReferenceColor = 0x1CA3EC;
    const int CurrentTint = 0xE5484D, ReferenceTint = 0x2F7DE1;

    /// <summary>Onion skin: the background raster drawn normally, the foreground on top with <paramref name="opacity"/> (0..1).
    /// With <paramref name="tint"/> the current frame is tinted red and the reference blue. <paramref name="swap"/> puts the reference in front.</summary>
    public static RgbaBitmap Onion(CanvasRaster current, CanvasRaster reference, double opacity, bool tint, bool swap)
    {
        Same(current, reference); opacity = Math.Clamp(opacity, 0, 1);
        var (back, front) = swap ? (current, reference) : (reference, current);
        int backTint = swap ? CurrentTint : ReferenceTint, frontTint = swap ? ReferenceTint : CurrentTint;
        var output = new byte[current.PixelCount * 4];
        for (int i = 0; i < current.PixelCount; i++)
        {
            double r = 0, g = 0, b = 0, a = 0;
            if (back.IsOpaque(i)) { var c = Tinted(back.Rgb(i), tint ? backTint : -1); r = c.R; g = c.G; b = c.B; a = 1; }
            if (front.IsOpaque(i))
            {
                var c = Tinted(front.Rgb(i), tint ? frontTint : -1); double fa = opacity, outA = fa + a * (1 - fa);
                if (outA > 0) { r = (c.R * fa + r * a * (1 - fa)) / outA; g = (c.G * fa + g * a * (1 - fa)) / outA; b = (c.B * fa + b * a * (1 - fa)) / outA; }
                a = outA;
            }
            int at = i * 4; output[at] = (byte)Math.Round(r); output[at + 1] = (byte)Math.Round(g); output[at + 2] = (byte)Math.Round(b); output[at + 3] = (byte)Math.Round(a * 255);
        }
        return RgbaBitmap.Adopt(current.Width, current.Height, output);
    }

    /// <summary>Differences in highlight colors, optionally over a dimmed copy of the current frame.</summary>
    public static RgbaBitmap Differences(ComparisonResult result, CanvasRaster current, DifferenceBackdrop backdrop, CanvasMask? region = null)
    {
        if (result.Width != current.Width || result.Height != current.Height) throw new ArgumentException("Result and canvas sizes differ.", nameof(current));
        var output = new byte[current.PixelCount * 4];
        for (int i = 0; i < current.PixelCount; i++)
        {
            int at = i * 4; var d = result[i];
            if (d != PixelDifference.Same)
            {
                int color = d switch { PixelDifference.Changed => ChangedColor, PixelDifference.OnlyCurrent => OnlyCurrentColor, _ => OnlyReferenceColor };
                output[at] = (byte)(color >> 16); output[at + 1] = (byte)(color >> 8); output[at + 2] = (byte)color; output[at + 3] = 255; continue;
            }
            if (backdrop == DifferenceBackdrop.None || !current.IsOpaque(i)) continue;
            int c = current.Rgb(i); bool inside = region == null || region[i];
            // Dim toward white so highlights stand out; pixels outside the compared region are dimmed further.
            double keep = inside ? 0.35 : 0.15;
            output[at] = Dim(c >> 16 & 255, keep); output[at + 1] = Dim(c >> 8 & 255, keep); output[at + 2] = Dim(c & 255, keep); output[at + 3] = 255;
        }
        return RgbaBitmap.Adopt(current.Width, current.Height, output);
    }

    static byte Dim(int channel, double keep) => (byte)Math.Round(255 - (255 - channel) * keep);

    static (double R, double G, double B) Tinted(int color, int tint)
    {
        double r = color >> 16 & 255, g = color >> 8 & 255, b = color & 255;
        if (tint < 0) return (r, g, b);
        // Luminance-preserving tint: keep detail, shift hue toward the tint color.
        double l = (r * 0.299 + g * 0.587 + b * 0.114) / 255;
        double tr = tint >> 16 & 255, tg = tint >> 8 & 255, tb = tint & 255;
        return (Mix(r, tr * (0.35 + 0.65 * l)), Mix(g, tg * (0.35 + 0.65 * l)), Mix(b, tb * (0.35 + 0.65 * l)));
        static double Mix(double a, double b) => a * 0.35 + b * 0.65;
    }

    static void Same(CanvasRaster a, CanvasRaster b)
    {
        if (a.Width != b.Width || a.Height != b.Height) throw new ArgumentException("Canvases must have the same size.");
    }
}
