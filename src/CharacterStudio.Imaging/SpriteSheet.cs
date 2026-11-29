using CharacterRuntime.Acs;
namespace CharacterStudio.Imaging;

public sealed record SpriteSheetLimits(int MaxDimension = 16384, int MaxBytes = 64 * 1024 * 1024, int MaxFrames = 10000);
public sealed record SpriteSheetLayout(int FrameWidth, int FrameHeight, int FrameCount, int Columns, int Rows, int Width, int Height);

/// <summary>Fixed-cell, row-major packing. Copies exact RGBA including transparent RGB; no rendering adornments.</summary>
public static class SpriteSheet
{
    public static SpriteSheetLayout Layout(int frameWidth, int frameHeight, int count, int columns = 6, SpriteSheetLimits? policy = null)
    {
        var limits = policy ?? new();
        if (count == 0) throw new ArgumentException("The selected animation has no frames to export.");
        if (count < 0 || count > limits.MaxFrames || columns < 1 || columns > 1024 || frameWidth < 1 || frameHeight < 1)
            throw new ArgumentException("Invalid sprite-sheet frame count, columns or cell dimensions.");
        columns = Math.Min(columns, count);
        int rows = (int)((count + (long)columns - 1) / columns);
        long width = (long)columns * frameWidth, height = (long)rows * frameHeight;
        // Check dimensions before multiplying width * height * 4 (including hostile integer inputs).
        if (width > limits.MaxDimension || height > limits.MaxDimension || width > int.MaxValue || height > int.MaxValue ||
            width * height > limits.MaxBytes / 4L)
            throw new ArgumentException("Sprite sheet exceeds the dimension/memory policy. Choose fewer frames or a different column count.");
        return new(frameWidth, frameHeight, count, columns, rows, (int)width, (int)height);
    }

    public static RgbaBitmap Create(IReadOnlyList<RgbaBitmap> frames, int columns = 6, SpriteSheetLimits? policy = null, CancellationToken cancellation = default)
    {
        if (frames.Count == 0) throw new ArgumentException("The selected animation has no frames to export.");
        var first = frames[0];
        var layout = Layout(first.Width, first.Height, frames.Count, columns, policy);
        if (frames.Any(f => f.Width != first.Width || f.Height != first.Height))
            throw new ArgumentException("All sprite-sheet cells must have the same canvas dimensions.");
        cancellation.ThrowIfCancellationRequested();
        var pixels = new byte[checked(layout.Width * layout.Height * 4)];
        for (int i = 0; i < frames.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            int left = (i % layout.Columns) * first.Width, top = (i / layout.Columns) * first.Height;
            for (int y = 0; y < first.Height; y++)
                frames[i].Pixels.Slice(y * first.Width * 4, first.Width * 4)
                    .CopyTo(pixels.AsSpan(((top + y) * layout.Width + left) * 4, first.Width * 4));
        }
        return new(layout.Width, layout.Height, pixels);
    }
}
