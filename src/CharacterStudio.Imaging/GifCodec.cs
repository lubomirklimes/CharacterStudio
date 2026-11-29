using System.Buffers.Binary;
using CharacterRuntime.Acs;

namespace CharacterStudio.Imaging;

/// <summary>One fully composited GIF frame as it appears on screen, with its display delay in centiseconds (raw GIF value).</summary>
public sealed record GifFrame(RgbaBitmap Image, int DelayCentiseconds);
/// <summary>Decoded animated GIF: composited frames in display order, loop count (0 = forever, null = play once), notes.</summary>
public sealed record GifAnimation(int Width, int Height, IReadOnlyList<GifFrame> Frames, int? LoopCount, IReadOnlyList<string> Warnings);

/// <summary>Bounded GIF87a/89a decoder. Applies frame offsets, local/global color tables, interlacing, Graphic Control
/// transparency and disposal methods (none/keep, restore to background, restore to previous) to produce composited frames.
/// The background is treated as transparent, as browsers do for animated GIFs.</summary>
public static class GifDecoder
{
    public const int MaxDimension = 4096, MaxFrames = 1024;
    public const long MaxTotalPixels = 64L * 1024 * 1024;

    public static GifAnimation Decode(ReadOnlySpan<byte> data)
    {
        var reader = new Reader(data.ToArray());
        string signature = reader.Ascii(6);
        if (signature is not ("GIF87a" or "GIF89a")) throw new FormatException("Not a GIF file.");
        int width = reader.U16(), height = reader.U16(); byte packed = reader.U8(); reader.U8(); reader.U8(); // background index, aspect
        if (width < 1 || height < 1 || width > MaxDimension || height > MaxDimension) throw new FormatException($"GIF canvas {width}×{height} is outside 1..{MaxDimension}.");
        byte[]? global = (packed & 0x80) != 0 ? reader.Bytes(3 << ((packed & 7) + 1)) : null;
        var canvas = new byte[width * height * 4];
        var frames = new List<GifFrame>(); var warnings = new List<string>(); int? loop = null;
        int transparent = -1, disposal = 0, delay = 0; long pixels = 0;
        while (true)
        {
            byte block = reader.U8();
            if (block == 0x3B) break; // trailer
            if (block == 0x21)
            {
                byte label = reader.U8();
                if (label == 0xF9)
                {
                    var sub = reader.SubBlocks();
                    if (sub.Length >= 4) { disposal = (sub[0] >> 2) & 7; delay = BinaryPrimitives.ReadUInt16LittleEndian(sub.AsSpan(1)); transparent = (sub[0] & 1) != 0 ? sub[3] : -1; }
                }
                else if (label == 0xFF)
                {
                    var first = reader.SubBlock(); var rest = reader.SubBlocks();
                    string app = System.Text.Encoding.ASCII.GetString(first);
                    if (app is "NETSCAPE2.0" or "ANIMEXTS1.0" && rest.Length >= 3 && rest[0] == 1) loop = BinaryPrimitives.ReadUInt16LittleEndian(rest.AsSpan(1));
                }
                else reader.SubBlocks();
                continue;
            }
            if (block != 0x2C) throw new FormatException($"Unexpected GIF block 0x{block:X2}.");
            int left = reader.U16(), top = reader.U16(), w = reader.U16(), h = reader.U16(); byte flags = reader.U8();
            byte[]? local = (flags & 0x80) != 0 ? reader.Bytes(3 << ((flags & 7) + 1)) : null;
            bool interlaced = (flags & 0x40) != 0;
            byte[] table = local ?? global ?? throw new FormatException("GIF frame has no color table.");
            int minCode = reader.U8();
            byte[] lzw = reader.SubBlocks();
            if (frames.Count >= MaxFrames) throw new FormatException($"GIF has more than {MaxFrames} frames.");
            if ((pixels += (long)width * height) > MaxTotalPixels) throw new FormatException("GIF exceeds the decoded size limit.");
            byte[] indices = Lzw(lzw, minCode, w * h, out bool shortData);
            if (shortData) warnings.Add($"Frame {frames.Count + 1} has truncated image data; missing pixels are transparent.");
            if (left + w > width || top + h > height) warnings.Add($"Frame {frames.Count + 1} extends beyond the canvas and is clipped.");
            byte[]? previous = disposal == 3 ? (byte[])canvas.Clone() : null;
            for (int row = 0; row < h; row++)
            {
                int y = top + (interlaced ? InterlacedRow(row, h) : row);
                if (y >= height) continue;
                for (int col = 0; col < w; col++)
                {
                    int x = left + col; if (x >= width) continue;
                    int index = indices[row * w + col];
                    if (index == transparent || index * 3 + 2 >= table.Length) continue;
                    int d = (y * width + x) * 4;
                    canvas[d] = table[index * 3]; canvas[d + 1] = table[index * 3 + 1]; canvas[d + 2] = table[index * 3 + 2]; canvas[d + 3] = 255;
                }
            }
            frames.Add(new(new RgbaBitmap(width, height, canvas), delay));
            if (disposal == 2 && left < width)
                for (int y = top; y < Math.Min(height, top + h); y++) canvas.AsSpan((y * width + left) * 4, Math.Max(0, Math.Min(width, left + w) - left) * 4).Clear();
            else if (disposal == 3 && previous != null) canvas = previous;
            transparent = -1; disposal = 0; delay = 0;
        }
        if (frames.Count == 0) throw new FormatException("GIF contains no image frames.");
        return new(width, height, frames.AsReadOnly(), loop, warnings.AsReadOnly());
    }

    static int InterlacedRow(int row, int height)
    {
        int[] starts = [0, 4, 2, 1], steps = [8, 8, 4, 2];
        for (int pass = 0; pass < 4; pass++)
        {
            int count = Math.Max(0, (height - starts[pass] + steps[pass] - 1) / steps[pass]);
            if (row < count) return starts[pass] + row * steps[pass];
            row -= count;
        }
        return height - 1;
    }

    static byte[] Lzw(byte[] data, int minCodeSize, int pixelCount, out bool truncated)
    {
        if (minCodeSize is < 2 or > 8) throw new FormatException("Invalid GIF LZW code size.");
        var output = new byte[pixelCount]; int written = 0;
        int clear = 1 << minCodeSize, end = clear + 1, codeSize = minCodeSize + 1, next = clear + 2;
        var prefix = new short[4096]; var suffix = new byte[4096]; var stack = new byte[4097];
        int bitBuffer = 0, bits = 0, position = 0, old = -1; byte first = 0;
        while (written < pixelCount)
        {
            while (bits < codeSize && position < data.Length) { bitBuffer |= data[position++] << bits; bits += 8; }
            if (bits < codeSize) break;
            int code = bitBuffer & ((1 << codeSize) - 1); bitBuffer >>= codeSize; bits -= codeSize;
            if (code == clear) { codeSize = minCodeSize + 1; next = clear + 2; old = -1; continue; }
            if (code == end) break;
            int top = 0, current = code;
            if (old == -1)
            {
                if (code >= clear) throw new FormatException("Invalid GIF LZW stream.");
                output[written++] = (byte)code; old = code; first = (byte)code; continue;
            }
            if (code >= next) { if (code > next) throw new FormatException("Invalid GIF LZW code."); stack[top++] = first; current = old; }
            while (current >= clear) { stack[top++] = suffix[current]; current = prefix[current]; }
            first = (byte)current; stack[top++] = first;
            while (top > 0 && written < pixelCount) output[written++] = stack[--top];
            if (next < 4096) { prefix[next] = (short)old; suffix[next] = first; next++; if (next == 1 << codeSize && codeSize < 12) codeSize++; }
            old = code;
        }
        truncated = written < pixelCount;
        return output;
    }

    sealed class Reader(byte[] data)
    {
        int at;
        public byte U8() { if (at >= data.Length) throw new FormatException("Unexpected end of GIF data."); return data[at++]; }
        public int U16() { int lo = U8(); return lo | U8() << 8; }
        public byte[] Bytes(int count) { if (at + count > data.Length) throw new FormatException("Unexpected end of GIF data."); var r = data.AsSpan(at, count).ToArray(); at += count; return r; }
        public string Ascii(int count) => System.Text.Encoding.ASCII.GetString(Bytes(count));
        public byte[] SubBlock() { int n = U8(); return Bytes(n); }
        public byte[] SubBlocks() { var all = new List<byte>(); while (true) { int n = U8(); if (n == 0) break; all.AddRange(Bytes(n)); } return all.ToArray(); }
    }
}

/// <summary>Animated GIF writer for indexed frames sharing one global palette (up to 256 colors).
/// Each frame is a full canvas with "restore to background" disposal so transparency never reveals stale pixels.</summary>
public static class GifEncoder
{
    public sealed record Frame(byte[] Indices, int DelayCentiseconds);

    /// <param name="palette">0x00RRGGBB entries (1..256).</param>
    /// <param name="transparentIndex">Palette index written as transparent, or -1.</param>
    /// <param name="loopCount">0 loops forever; null plays once.</param>
    public static void Write(Stream output, int width, int height, IReadOnlyList<uint> palette, int transparentIndex, IReadOnlyList<Frame> frames, int? loopCount = 0)
    {
        if (width is < 1 or > 65535 || height is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(width));
        if (palette.Count is < 1 or > 256) throw new ArgumentException("GIF palettes hold 1..256 colors.", nameof(palette));
        if (frames.Count == 0) throw new ArgumentException("Write at least one frame.", nameof(frames));
        int tableBits = 1; while ((1 << tableBits) < palette.Count) tableBits++;
        var w = new BinaryWriter(output);
        w.Write("GIF89a"u8); w.Write((ushort)width); w.Write((ushort)height);
        w.Write((byte)(0x80 | ((tableBits - 1) << 4) | (tableBits - 1))); w.Write((byte)0); w.Write((byte)0);
        for (int i = 0; i < 1 << tableBits; i++) { uint c = i < palette.Count ? palette[i] : 0; w.Write((byte)(c >> 16)); w.Write((byte)(c >> 8)); w.Write((byte)c); }
        if (loopCount is int loop)
        { w.Write((byte)0x21); w.Write((byte)0xFF); w.Write((byte)11); w.Write("NETSCAPE2.0"u8); w.Write((byte)3); w.Write((byte)1); w.Write((ushort)loop); w.Write((byte)0); }
        foreach (var frame in frames)
        {
            if (frame.Indices.Length != width * height) throw new ArgumentException("Each frame must cover the full canvas.", nameof(frames));
            if (frame.DelayCentiseconds is < 0 or > 65535) throw new ArgumentOutOfRangeException(nameof(frames), "GIF delays are 0..65535 centiseconds.");
            bool hasKey = transparentIndex >= 0;
            w.Write((byte)0x21); w.Write((byte)0xF9); w.Write((byte)4); w.Write((byte)((2 << 2) | (hasKey ? 1 : 0)));
            w.Write((ushort)frame.DelayCentiseconds); w.Write((byte)(hasKey ? transparentIndex : 0)); w.Write((byte)0);
            w.Write((byte)0x2C); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)width); w.Write((ushort)height); w.Write((byte)0);
            int minCode = Math.Max(2, tableBits); w.Write((byte)minCode);
            byte[] lzw = Lzw(frame.Indices, minCode);
            for (int at = 0; at < lzw.Length; at += 255) { int n = Math.Min(255, lzw.Length - at); w.Write((byte)n); w.Write(lzw, at, n); }
            w.Write((byte)0);
        }
        w.Write((byte)0x3B); w.Flush();
    }

    static byte[] Lzw(byte[] indices, int minCodeSize)
    {
        var output = new List<byte>(); int bitBuffer = 0, bits = 0;
        int clear = 1 << minCodeSize, end = clear + 1, codeSize = minCodeSize + 1, next = end + 1;
        var table = new Dictionary<int, int>();
        void Emit(int code) { bitBuffer |= code << bits; bits += codeSize; while (bits >= 8) { output.Add((byte)bitBuffer); bitBuffer >>= 8; bits -= 8; } }
        Emit(clear);
        if (indices.Length == 0) { Emit(end); if (bits > 0) output.Add((byte)bitBuffer); return output.ToArray(); }
        int prefix = indices[0];
        for (int i = 1; i < indices.Length; i++)
        {
            int k = indices[i], key = (prefix << 8) | k;
            if (table.TryGetValue(key, out int code)) { prefix = code; continue; }
            Emit(prefix);
            if (next < 4096) { table[key] = next++; if (next > 1 << codeSize && codeSize < 12) codeSize++; }
            else { Emit(clear); table.Clear(); codeSize = minCodeSize + 1; next = end + 1; }
            prefix = k;
        }
        Emit(prefix); Emit(end);
        if (bits > 0) output.Add((byte)bitBuffer);
        return output.ToArray();
    }
}

/// <summary>Result of mapping one RGBA frame to an indexed palette.</summary>
public sealed record PaletteMapping(byte[] Indices, int ExactPixels, int ApproximatePixels, int TransparentPixels, int PartialAlphaPixels, int MaxColorError);

/// <summary>Maps RGBA pixels to a fixed indexed palette. Alpha below the threshold becomes the transparent key;
/// other pixels use an exact palette color when one exists, otherwise the nearest color (redmean-weighted RGB distance).
/// The transparent key index is never chosen for a visible pixel.</summary>
public sealed partial class PaletteMapper
{
    readonly uint[] palette; readonly byte key; readonly Dictionary<int, (byte Index, int Error)> cache = new();
    public PaletteMapper(IReadOnlyList<uint> palette, byte transparentIndex)
    {
        if (palette.Count is < 1 or > 256) throw new ArgumentException("Palettes hold 1..256 colors.", nameof(palette));
        if (palette.Count == 1 && transparentIndex == 0) throw new ArgumentException("The palette has no visible color.", nameof(palette));
        this.palette = palette.ToArray(); key = transparentIndex;
    }
    public PaletteMapping Map(RgbaBitmap image, int alphaThreshold = 128)
    {
        var rgba = image.Pixels; var indices = new byte[image.Width * image.Height];
        int exact = 0, approx = 0, transparent = 0, partial = 0, maxError = 0;
        for (int i = 0; i < indices.Length; i++)
        {
            int a = rgba[i * 4 + 3];
            if (a is > 0 and < 255) partial++;
            if (a < alphaThreshold) { indices[i] = key; transparent++; continue; }
            int color = rgba[i * 4] << 16 | rgba[i * 4 + 1] << 8 | rgba[i * 4 + 2];
            if (!cache.TryGetValue(color, out var hit)) cache[color] = hit = Nearest(color);
            indices[i] = hit.Index;
            if (hit.Error == 0) exact++; else { approx++; maxError = Math.Max(maxError, hit.Error); }
        }
        return new(indices, exact, approx, transparent, partial, maxError);
    }
    (byte Index, int Error) Nearest(int color)
    {
        int r = color >> 16 & 255, g = color >> 8 & 255, b = color & 255; long best = long.MaxValue; int bestIndex = -1;
        for (int i = 0; i < palette.Length; i++)
        {
            if (i == key) continue;
            int pr = (int)(palette[i] >> 16 & 255), pg = (int)(palette[i] >> 8 & 255), pb = (int)(palette[i] & 255);
            if (pr == r && pg == g && pb == b) return ((byte)i, 0);
            long mean = (r + pr) / 2, dr = r - pr, dg = g - pg, db = b - pb;
            long distance = ((512 + mean) * dr * dr >> 8) + 4 * dg * dg + ((767 - mean) * db * db >> 8);
            if (distance < best) { best = distance; bestIndex = i; }
        }
        int pr2 = (int)(palette[bestIndex] >> 16 & 255), pg2 = (int)(palette[bestIndex] >> 8 & 255), pb2 = (int)(palette[bestIndex] & 255);
        return ((byte)bestIndex, Math.Max(Math.Abs(r - pr2), Math.Max(Math.Abs(g - pg2), Math.Abs(b - pb2))));
    }
}

/// <summary>Timing conversion between GIF centiseconds and ACS ticks (both 10 ms units).</summary>
public static class GifTiming
{
    /// <summary>GIF delays of 0 or 1 centisecond are shown by browsers as 100 ms; this is the delay used for them on import.</summary>
    public const int BrowserMinimumCentiseconds = 10;
    /// <summary>Converts a GIF delay to ACS ticks. Delays of 0/1 cs become <paramref name="zeroDelayTicks"/> (browser behavior by default).</summary>
    public static ushort ToTicks(int delayCentiseconds, int zeroDelayTicks = BrowserMinimumCentiseconds)
        => (ushort)Math.Clamp(delayCentiseconds <= 1 ? zeroDelayTicks : delayCentiseconds, 0, ushort.MaxValue);
    /// <summary>Converts ACS ticks to a GIF delay. Exact for 2..65535 ticks; 1 tick (10 ms) is raised to 2 cs because browsers
    /// replace 0/1 cs delays with 100 ms.</summary>
    public static int ToCentiseconds(int ticks) => ticks <= 0 ? 0 : Math.Max(2, Math.Min(ticks, 65535));
}

/// <summary>Builds GIF frames from a composited animation. Zero-duration frames are not shown (GIF cannot display a
/// frame for 0 ms; browsers would show it for 100 ms), consecutive identical frames are merged into one longer frame,
/// and every pixel maps back to the character palette (transparent pixels use the key index).</summary>
public static class GifAnimationExport
{
    public sealed record Result(IReadOnlyList<GifEncoder.Frame> Frames, int SkippedZeroDuration, int MergedRepeats, int ApproximatePixels, int RaisedOneTickFrames);

    public static Result Build(IReadOnlyList<RgbaBitmap> frames, IReadOnlyList<int> durationsMs, IReadOnlyList<uint> palette, byte transparentIndex)
    {
        if (frames.Count == 0 || frames.Count != durationsMs.Count) throw new ArgumentException("Supply one duration per frame.", nameof(durationsMs));
        var mapper = new PaletteMapper(palette, transparentIndex);
        var output = new List<GifEncoder.Frame>(); RgbaBitmap? previous = null; int skipped = 0, merged = 0, approximate = 0, raised = 0;
        var ticks = new List<int>();
        for (int i = 0; i < frames.Count; i++)
        {
            int frameTicks = Math.Max(0, durationsMs[i]) / 10;
            if (frameTicks == 0) { skipped++; continue; }
            if (previous != null && (ReferenceEquals(previous, frames[i]) || previous.Pixels.SequenceEqual(frames[i].Pixels)))
            { ticks[^1] += frameTicks; merged++; continue; }
            var mapping = mapper.Map(frames[i]); approximate += mapping.ApproximatePixels;
            output.Add(new(mapping.Indices, 0)); ticks.Add(frameTicks); previous = frames[i];
        }
        if (output.Count == 0) throw new InvalidOperationException("Every frame has zero duration; there is nothing to show in a GIF.");
        for (int i = 0; i < output.Count; i++)
        {
            int cs = GifTiming.ToCentiseconds(ticks[i]); if (ticks[i] == 1) raised++;
            // GIF delays are 16-bit; longer (merged) holds are clamped to 655.35 s.
            output[i] = output[i] with { DelayCentiseconds = Math.Min(cs, 65535) };
        }
        return new(output.AsReadOnly(), skipped, merged, approximate, raised);
    }
}
