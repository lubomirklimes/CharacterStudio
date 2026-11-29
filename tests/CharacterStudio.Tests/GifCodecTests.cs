using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

public sealed class GifCodecTests
{
    // ---- A tiny independent GIF writer for decoder tests: "uncompressed" LZW (literal codes, frequent clears). ----
    sealed record RawImage(int Left, int Top, int Width, int Height, byte[] Indices, int Disposal = 0, int Transparent = -1, int Delay = 10, bool Interlaced = false);
    static byte[] Gif(int width, int height, uint[] palette, params RawImage[] images)
    {
        var s = new MemoryStream(); var w = new BinaryWriter(s);
        w.Write("GIF89a"u8.ToArray()); w.Write((ushort)width); w.Write((ushort)height);
        int bits = 1; while ((1 << bits) < palette.Length) bits++;
        w.Write((byte)(0x80 | (bits - 1))); w.Write((byte)0); w.Write((byte)0);
        for (int i = 0; i < 1 << bits; i++) { uint c = i < palette.Length ? palette[i] : 0; w.Write((byte)(c >> 16)); w.Write((byte)(c >> 8)); w.Write((byte)c); }
        foreach (var image in images)
        {
            w.Write((byte)0x21); w.Write((byte)0xF9); w.Write((byte)4); w.Write((byte)(image.Disposal << 2 | (image.Transparent >= 0 ? 1 : 0)));
            w.Write((ushort)image.Delay); w.Write((byte)Math.Max(0, image.Transparent)); w.Write((byte)0);
            w.Write((byte)0x2C); w.Write((ushort)image.Left); w.Write((ushort)image.Top); w.Write((ushort)image.Width); w.Write((ushort)image.Height);
            w.Write((byte)(image.Interlaced ? 0x40 : 0));
            int min = Math.Max(2, bits); w.Write((byte)min);
            var codes = new List<int>(); int clear = 1 << min; codes.Add(clear);
            int sinceClear = 0;
            foreach (byte p in image.Indices) { if (sinceClear == clear - 2) { codes.Add(clear); sinceClear = 0; } codes.Add(p); sinceClear++; }
            codes.Add(clear + 1);
            var bytes = new List<byte>(); int buffer = 0, count = 0;
            foreach (int code in codes) { buffer |= code << count; count += min + 1; while (count >= 8) { bytes.Add((byte)buffer); buffer >>= 8; count -= 8; } }
            if (count > 0) bytes.Add((byte)buffer);
            for (int at = 0; at < bytes.Count; at += 255) { int n = Math.Min(255, bytes.Count - at); w.Write((byte)n); w.Write(bytes.GetRange(at, n).ToArray()); }
            w.Write((byte)0);
        }
        w.Write((byte)0x3B); return s.ToArray();
    }
    static readonly uint[] Rgb = [0x000000, 0xFF0000, 0x00FF00, 0x0000FF];
    static byte[] Pixel(RgbaBitmap image, int x, int y) => image.ToArray().AsSpan((y * image.Width + x) * 4, 4).ToArray();
    static byte[] Fill(int count, byte value) => Enumerable.Repeat(value, count).ToArray();

    [Theory]
    [InlineData(1, new byte[] { 0, 255, 0, 255 })]   // do not dispose: the green frame stays on the canvas
    [InlineData(2, new byte[] { 0, 0, 0, 0 })]       // restore to background: the green area becomes transparent
    [InlineData(3, new byte[] { 255, 0, 0, 255 })]   // restore to previous: back to red
    public void DisposalMethodsAffectTheNextFrame(int disposal, byte[] expectedUnderneath)
    {
        var gif = GifDecoder.Decode(Gif(4, 4, Rgb,
            new RawImage(0, 0, 4, 4, Fill(16, 1)),
            new RawImage(1, 1, 2, 2, Fill(4, 2), Disposal: disposal),
            new RawImage(0, 0, 1, 1, [3])));
        Assert.Equal(3, gif.Frames.Count);
        Assert.Equal(new byte[] { 0, 255, 0, 255 }, Pixel(gif.Frames[1].Image, 1, 1)); // offset frame drawn at (1,1)
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(gif.Frames[1].Image, 0, 0));
        Assert.Equal(expectedUnderneath, Pixel(gif.Frames[2].Image, 2, 2));
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(gif.Frames[2].Image, 0, 0));
    }

    [Fact] public void TransparentIndexKeepsUnderlyingPixelsAndDelaysAreRaw()
    {
        var gif = GifDecoder.Decode(Gif(2, 1, Rgb,
            new RawImage(0, 0, 2, 1, [1, 1], Delay: 7),
            new RawImage(0, 0, 2, 1, [2, 0], Transparent: 0, Delay: 0)));
        Assert.Equal(new byte[] { 0, 255, 0, 255 }, Pixel(gif.Frames[1].Image, 0, 0));
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(gif.Frames[1].Image, 1, 0)); // transparent pixel shows frame 1
        Assert.Equal(new[] { 7, 0 }, gif.Frames.Select(f => f.DelayCentiseconds));
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, Pixel(GifDecoder.Decode(Gif(2, 1, Rgb, new RawImage(0, 0, 2, 1, [0, 1], Transparent: 0))).Frames[0].Image, 0, 0));
    }

    [Fact] public void InterlacedRowsAreReordered()
    {
        byte[] rows = [1, 1, 2, 2, 3, 3, 1, 1]; // stored pass order for 4 rows: 0, 2, 1, 3
        var gif = GifDecoder.Decode(Gif(2, 4, Rgb, new RawImage(0, 0, 2, 4, rows, Interlaced: true)));
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(gif.Frames[0].Image, 0, 0));
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(gif.Frames[0].Image, 0, 1));
        Assert.Equal(new byte[] { 0, 255, 0, 255 }, Pixel(gif.Frames[0].Image, 0, 2));
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(gif.Frames[0].Image, 0, 3));
    }

    [Fact] public void EncoderRoundTripsIndicesTransparencyTimingAndLoop()
    {
        var random = new Random(3); var palette = Enumerable.Range(0, 200).Select(i => (uint)(i * 0x010203)).ToArray();
        var frames = Enumerable.Range(0, 3).Select(f => new GifEncoder.Frame(Enumerable.Range(0, 37 * 23).Select(_ => (byte)random.Next(200)).ToArray(), 4 + f)).ToList();
        var stream = new MemoryStream(); GifEncoder.Write(stream, 37, 23, palette, 5, frames, 0);
        var gif = GifDecoder.Decode(stream.ToArray());
        Assert.Equal(0, gif.LoopCount); Assert.Equal(new[] { 4, 5, 6 }, gif.Frames.Select(f => f.DelayCentiseconds));
        for (int f = 0; f < 3; f++)
            for (int i = 0; i < 37 * 23; i++)
            {
                byte index = frames[f].Indices[i]; var px = gif.Frames[f].Image.ToArray().AsSpan(i * 4, 4).ToArray();
                Assert.Equal(index == 5 ? new byte[] { 0, 0, 0, 0 } : new[] { (byte)(palette[index] >> 16), (byte)(palette[index] >> 8), (byte)palette[index], (byte)255 }, px);
            }
        var once = new MemoryStream(); GifEncoder.Write(once, 1, 1, [0xFFFFFF], -1, [new([0], 3)], null);
        Assert.Null(GifDecoder.Decode(once.ToArray()).LoopCount);
    }

    [Fact] public void EncoderHandlesLargeFramesAcrossTableResets()
    {
        var indices = Enumerable.Range(0, 256 * 256).Select(i => (byte)(i * 7 % 251)).ToArray();
        var stream = new MemoryStream(); GifEncoder.Write(stream, 256, 256, Enumerable.Range(0, 256).Select(i => (uint)i).ToArray(), -1, [new(indices, 10)], 0);
        var image = GifDecoder.Decode(stream.ToArray()).Frames[0].Image.ToArray();
        for (int i = 0; i < indices.Length; i++) Assert.Equal(indices[i], image[i * 4 + 2]);
    }

    [Fact] public void TimingConvertsBetweenCentisecondsAndTicks()
    {
        Assert.Equal(7, GifTiming.ToTicks(7)); Assert.Equal(10, GifTiming.ToTicks(0)); Assert.Equal(10, GifTiming.ToTicks(1));
        Assert.Equal(1, GifTiming.ToTicks(0, 1)); Assert.Equal(65535, GifTiming.ToTicks(70000));
        Assert.Equal(0, GifTiming.ToCentiseconds(0)); Assert.Equal(2, GifTiming.ToCentiseconds(1)); Assert.Equal(12, GifTiming.ToCentiseconds(12));
    }

    [Fact] public void PaletteMapperUsesExactThenNearestColorsAndNeverTheKeyForVisiblePixels()
    {
        uint[] palette = [0xFF00FF, 0x000000, 0xF00000, 0x00F000];
        var mapper = new PaletteMapper(palette, 0);
        var image = new RgbaBitmap(5, 1, new byte[] { 255, 0, 255, 255, 0, 0, 0, 255, 250, 10, 5, 255, 1, 2, 3, 100, 0, 240, 0, 200 });
        var result = mapper.Map(image);
        Assert.Equal(new byte[] { 2, 1, 2, 0, 3 }, result.Indices); // magenta is the key color: nearest visible color instead
        Assert.Equal(2, result.ExactPixels); Assert.Equal(2, result.ApproximatePixels); Assert.Equal(1, result.TransparentPixels); Assert.Equal(2, result.PartialAlphaPixels);
    }

    [Fact] public void ExportSkipsZeroDurationsMergesRepeatsAndRoundTrips()
    {
        uint[] palette = [0x000000, 0xFF0000, 0x00FF00];
        RgbaBitmap Solid(byte r, byte g) => new(2, 1, new byte[] { r, g, 0, 255, 0, 0, 0, 0 });
        var red = Solid(255, 0); var green = Solid(0, 255);
        var result = GifAnimationExport.Build([red, red, green, Solid(0, 255), red], [50, 30, 0, 10, 20], palette, 0);
        Assert.Equal(1, result.SkippedZeroDuration); Assert.Equal(1, result.MergedRepeats); Assert.Equal(1, result.RaisedOneTickFrames);
        Assert.Equal(new[] { 8, 2, 2 }, result.Frames.Select(f => f.DelayCentiseconds));
        var stream = new MemoryStream(); GifEncoder.Write(stream, 2, 1, palette, 0, result.Frames, 0);
        var gif = GifDecoder.Decode(stream.ToArray());
        Assert.Equal(red.ToArray(), gif.Frames[0].Image.ToArray()); Assert.Equal(green.ToArray(), gif.Frames[1].Image.ToArray()); Assert.Equal(red.ToArray(), gif.Frames[2].Image.ToArray());
        Assert.Throws<InvalidOperationException>(() => GifAnimationExport.Build([red], [0], palette, 0));
    }

    [Fact] public void ImportedFramesAreOneUndoStepAndShareRepeatedImages()
    {
        uint[] palette = [0x7F000000, 0x81E84432, 0x92E84432, 0xA3A6B8CC];
        var project = ProjectDocument.CreateAuthored(4, 3, palette, 3); var history = new ProjectEditHistory(project.Model);
        int images = project.Model.Images.Count, animations = project.Model.Animations.Count;
        IndexedFrameImport Frame(byte v, ushort ticks) => new(2, 2, [v, v, 3, v], ticks, 1, 1);
        int index = project.ImportIndexedAnimation(history, [Frame(1, 7), Frame(2, 10), Frame(1, 5)], "Imported");
        var animation = project.Model.Animations[index];
        Assert.Equal("Imported", animation.Name); Assert.Equal(new ushort[] { 7, 10, 5 }, animation.Frames.Select(f => f.DurationTicks));
        Assert.Equal(images + 2, project.Model.Images.Count); // frames 1 and 3 share one image
        Assert.Equal(animation.Frames[0].Layers[0].ImageId, animation.Frames[2].Layers[0].ImageId);
        Assert.All(animation.Frames, f => { Assert.Equal(1, f.Layers[0].X); Assert.Equal(-2, f.ExitFrame); });
        project.Validate();
        Assert.NotNull(history.Undo()); Assert.Equal(animations, project.Model.Animations.Count); Assert.Equal(images, project.Model.Images.Count); project.Validate();
        Assert.NotNull(history.Redo()); Assert.Equal(animations + 1, project.Model.Animations.Count); Assert.Equal(images + 2, project.Model.Images.Count); project.Validate();

        int replaced = project.ImportIndexedAnimation(history, [Frame(2, 4)], null, 0);
        Assert.Equal(0, replaced); Assert.Single(project.Model.Animations[0].Frames); Assert.Equal(4, project.Model.Animations[0].Frames[0].DurationTicks);
        Assert.NotNull(history.Undo()); Assert.Equal(10, project.Model.Animations[0].Frames[0].DurationTicks);
        Assert.Throws<ArgumentException>(() => project.ImportIndexedAnimation(history, [new(1, 1, [9], 1)], "Bad")); // palette index outside palette
        Assert.Throws<ArgumentException>(() => project.ImportIndexedAnimation(history, [Frame(1, 1)], "imported")); // name taken ignoring case
    }
}
