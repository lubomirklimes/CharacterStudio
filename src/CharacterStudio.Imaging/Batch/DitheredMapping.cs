using CharacterRuntime.Acs;
namespace CharacterStudio.Imaging;

public sealed partial class PaletteMapper
{
    /// <summary>Maps opaque pixels with Floyd–Steinberg error diffusion (serpentine, deterministic). <paramref name="strength"/> in 0..1
    /// scales the diffused error; errors never spread into or out of transparent pixels, so edges and the key stay clean.</summary>
    public PaletteMapping MapDithered(RgbaBitmap image, double strength, int alphaThreshold = 128)
    {
        if (strength <= 0) return Map(image, alphaThreshold);
        int w = image.Width, h = image.Height; var src = image.ToArray(); var indices = new byte[w * h];
        var error = new float[w * h * 3]; int exact = 0, approx = 0, transparent = 0, partial = 0, maxError = 0;
        for (int y = 0; y < h; y++)
        {
            bool reverse = (y & 1) == 1;
            for (int step = 0; step < w; step++)
            {
                int x = reverse ? w - 1 - step : step, i = y * w + x;
                int a = src[i * 4 + 3]; if (a is > 0 and < 255) partial++;
                if (a < alphaThreshold) { indices[i] = key; transparent++; continue; }
                int r = Math.Clamp((int)Math.Round(src[i * 4] + error[i * 3]), 0, 255), g = Math.Clamp((int)Math.Round(src[i * 4 + 1] + error[i * 3 + 1]), 0, 255), b = Math.Clamp((int)Math.Round(src[i * 4 + 2] + error[i * 3 + 2]), 0, 255);
                int color = r << 16 | g << 8 | b;
                if (!cache.TryGetValue(color, out var hit)) cache[color] = hit = Nearest(color);
                indices[i] = hit.Index; uint c = palette[hit.Index];
                int original = Math.Max(Math.Abs(src[i * 4] - (int)(c >> 16 & 255)), Math.Max(Math.Abs(src[i * 4 + 1] - (int)(c >> 8 & 255)), Math.Abs(src[i * 4 + 2] - (int)(c & 255))));
                if (original == 0) exact++; else { approx++; maxError = Math.Max(maxError, original); }
                float er = (float)((r - (int)(c >> 16 & 255)) * strength), eg = (float)((g - (int)(c >> 8 & 255)) * strength), eb = (float)((b - (int)(c & 255)) * strength);
                int dir = reverse ? -1 : 1;
                void Spread(int nx, int ny, float weight)
                {
                    if (nx < 0 || nx >= w || ny >= h) return; int n = ny * w + nx; if (src[n * 4 + 3] < alphaThreshold) return;
                    error[n * 3] += er * weight; error[n * 3 + 1] += eg * weight; error[n * 3 + 2] += eb * weight;
                }
                Spread(x + dir, y, 7f / 16); Spread(x - dir, y + 1, 3f / 16); Spread(x, y + 1, 5f / 16); Spread(x + dir, y + 1, 1f / 16);
            }
        }
        return new(indices, exact, approx, transparent, partial, maxError);
    }
}
