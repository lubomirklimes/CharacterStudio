using System.Text;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

/// <summary>Runs only when AGENTSTUDIO_VECERNICEK names the Večerníček production export (with Palette/GIFPalette.json); skipped otherwise.</summary>
public sealed class VecernicekPaletteFactAttribute : FactAttribute
{
    public static string Path => Environment.GetEnvironmentVariable("AGENTSTUDIO_VECERNICEK") is { Length: > 0 } export ? System.IO.Path.Combine(export, "Palette", "GIFPalette.json") : "";
    public VecernicekPaletteFactAttribute() { if (!File.Exists(Path)) Skip = "Set AGENTSTUDIO_VECERNICEK to the Vecernicek production export folder."; }
}

/// <summary>512 × 512 and larger authoring: palette files, pixel operations at the authoring limit and 1:1 batch placement.</summary>
public sealed class HighResolutionCoreTests
{
    static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    // ---- Palette files ----
    [Fact] public void GifPaletteJsonKeepsOrderDuplicatesAndTransparentIndex()
    {
        // The production GIFPalette.json shape: transparent_index, palette_scope, rgb_entries as [r, g, b] triples.
        var entries = Enumerable.Range(0, 256).Select(i => i switch { 0 => "[0,0,0]", 7 => "[12,34,56]", 200 => "[12,34,56]", _ => $"[{i},{255 - i},{i * 3 % 256}]" });
        string json = "{\n  \"transparent_index\": 0,\n  \"palette_scope\": \"one global table\",\n  \"rgb_entries\": [" + string.Join(",", entries) + "]\n}";
        var palette = PaletteFile.Parse(Utf8(json), ".json");
        Assert.Equal(PaletteFileFormat.Json, palette.Format); Assert.Equal(256, palette.Entries.Length); Assert.Equal(0, palette.TransparentIndex);
        Assert.Equal(0x000000u, palette.Entries[0]); Assert.Equal(0x0C2238u, palette.Entries[7]); Assert.Equal(0x0C2238u, palette.Entries[200]);
        Assert.Equal((uint)(5 << 16 | 250 << 8 | 15), palette.Entries[5]); // order preserved
        Assert.Equal(1, palette.DuplicateEntries); Assert.Contains(palette.Notes, n => n.Contains("duplicate"));
    }

    [Fact] public void JsonHexStringsBareArraysAndOtherKeysAreAccepted()
    {
        var hex = PaletteFile.Parse(Utf8("[\"#FF00FF\", \"102030\", \"#ffffff\"]"));
        Assert.Equal(new uint[] { 0xFF00FF, 0x102030, 0xFFFFFF }, hex.Entries); Assert.Null(hex.TransparentIndex);
        var colors = PaletteFile.Parse(Utf8("{\"colors\":[[1,2,3],[4,5,6]],\"transparent_index\":1}"));
        Assert.Equal(new uint[] { 0x010203, 0x040506 }, colors.Entries); Assert.Equal(1, colors.TransparentIndex);
    }

    [Fact] public void GimpAndJascPalettesKeepFileOrder()
    {
        var gpl = PaletteFile.Parse(Utf8("GIMP Palette\nName: Test\nColumns: 4\n# comment\n255   0 255\tKey\n 16  32  48 Dark\n16 32 48 Same again\n"), ".gpl");
        Assert.Equal(PaletteFileFormat.Gimp, gpl.Format); Assert.Equal(new uint[] { 0xFF00FF, 0x102030, 0x102030 }, gpl.Entries); Assert.Equal(1, gpl.DuplicateEntries);
        var pal = PaletteFile.Parse(Utf8("JASC-PAL\r\n0100\r\n3\r\n0 0 0\r\n255 255 255\r\n1 2 3\r\n"), ".pal");
        Assert.Equal(PaletteFileFormat.Jasc, pal.Format); Assert.Equal(new uint[] { 0, 0xFFFFFF, 0x010203 }, pal.Entries);
    }

    [Theory]
    [InlineData("{\"rgb_entries\":[]}", "no entries")]
    [InlineData("{\"rgb_entries\":[[0,0,256]]}", "0..255")]
    [InlineData("{\"rgb_entries\":[[0,0]]}", "three channels")]
    [InlineData("{\"rgb_entries\":[[0,0,0]],\"transparent_index\":3}", "outside")]
    [InlineData("{\"something\":1}", "rgb_entries")]
    [InlineData("{\"rgb_entries\":[\"#12345\"]}", "#RRGGBB")]
    [InlineData("JASC-PAL\n0100\n2\n0 0 0\n", "declares 2")]
    [InlineData("GIMP Palette\n1 2\n", "three channel")]
    [InlineData("hello", "Unrecognized")]
    public void InvalidPalettesAreRefusedWithTheReason(string text, string reason)
        => Assert.Contains(reason, Assert.Throws<FormatException>(() => PaletteFile.Parse(Utf8(text))).Message);

    [Fact] public void MoreThan256EntriesAreRefused()
    {
        string json = "{\"rgb_entries\":[" + string.Join(",", Enumerable.Repeat("[1,2,3]", 257)) + "]}";
        Assert.Contains("more than 256", Assert.Throws<FormatException>(() => PaletteFile.Parse(Utf8(json))).Message);
        string gpl = "GIMP Palette\n" + string.Concat(Enumerable.Repeat("1 2 3\n", 257));
        Assert.Contains("more than 256", Assert.Throws<FormatException>(() => PaletteFile.Parse(Utf8(gpl))).Message);
    }

    [VecernicekPaletteFact] public void ProductionGifPaletteReadsUnchangedWhenAvailable()
    {
        string path = VecernicekPaletteFactAttribute.Path; // production assets are local-only
        byte[] before = File.ReadAllBytes(path);
        var palette = PaletteFile.Read(path);
        Assert.Equal(256, palette.Entries.Length); Assert.Equal(0, palette.TransparentIndex); Assert.Equal(0u, palette.Entries[0]);
        using var json = System.Text.Json.JsonDocument.Parse(before);
        var expected = json.RootElement.GetProperty("rgb_entries").EnumerateArray().Select(e => (uint)(e[0].GetInt32() << 16 | e[1].GetInt32() << 8 | e[2].GetInt32())).ToArray();
        Assert.Equal(expected, palette.Entries);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    // ---- Pixel operations at the authoring limit ----
    [Fact] public void PixelLimitEqualsTheProjectAuthoringLimit()
    {
        Assert.Equal(ProjectDocument.MaxAuthoringDimension, IndexedPixelOperations.MaxDimension);
        Assert.Equal(new PixelRect(2040, 0, 8, 2048), PixelRect.FromCorners(2047, 2047, 2040, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => PixelRect.FromCorners(0, 0, 2048, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => IndexedPixelOperations.Line(new byte[2049], 2049, 1, 0, 0, 1, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => IndexedPixelOperations.Line(new byte[2049], 1, 2049, 0, 0, 0, 1, 1));
    }

    [Fact] public void LargeImageToolsUseFullCoordinatesAndClipAtEdges()
    {
        const int w = 512, h = 512; var source = new byte[w * h];
        var line = IndexedPixelOperations.Line(source, w, h, 0, 511, 511, 0, 9);
        Assert.Equal(9, line[511 * w]); Assert.Equal(9, line[511]); Assert.Equal(9, line[256 * w + 255]); Assert.Equal(512, line.Count(b => b == 9));
        var rect = IndexedPixelOperations.Rectangle(source, w, h, 300, 400, 511, 511, 4, false);
        Assert.Equal(4, rect[511 * w + 511]); Assert.Equal(0, rect[450 * w + 400]); Assert.Equal(2 * 212 + 2 * 110, rect.Count(b => b == 4));
        var filled = IndexedPixelOperations.Rectangle(source, w, h, 300, 400, 511, 511, 4, true); Assert.Equal(212 * 112, filled.Count(b => b == 4));
        // Copy the bottom-right corner and paste it partly outside: only the inside part is written.
        var clip = IndexedPixelOperations.Copy(filled, w, h, new PixelRect(500, 500, 12, 12)); Assert.All(clip, b => Assert.Equal(4, b));
        var pasted = IndexedPixelOperations.Paste(source, w, h, clip, 12, 12, 505, -6);
        Assert.Equal(7 * 6, pasted.Count(b => b == 4)); Assert.Equal(4, pasted[0 * w + 511]); Assert.Equal(4, pasted[5 * w + 505]); Assert.Equal(0, pasted[6 * w + 505]);
        var cleared = IndexedPixelOperations.Clear(filled, w, h, new PixelRect(300, 400, 212, 112), 0); Assert.All(cleared, b => Assert.Equal(0, b));
    }

    [Fact] public void FloodFillCoversTheWholeLargestImageOnce()
    {
        const int side = 2048; var source = new byte[side * side];
        // Time only the fill. The former bound also covered Assert.All over 4 Mi boxed samples, which alone took seconds
        // and exceeded the limit under full-suite CPU load; the fill itself takes tens of milliseconds.
        var started = System.Diagnostics.Stopwatch.StartNew();
        var filled = IndexedPixelOperations.FloodFill(source, side, side, 2047, 2047, 3);
        var elapsed = started.Elapsed;
        Assert.Equal(-1, filled.AsSpan().IndexOfAnyExcept((byte)3)); Assert.True(elapsed < TimeSpan.FromSeconds(5), elapsed.ToString());
        // A wall at x = 1024 stops the fill: only the right half changes.
        for (int y = 0; y < side; y++) source[y * side + 1024] = 1;
        var half = IndexedPixelOperations.FloodFill(source, side, side, 2000, 10, 3);
        Assert.Equal(1023 * side, half.Count(b => b == 3)); Assert.Equal(0, half[5]);
    }

    // ---- Batch placement at scale 1 ----
    [Fact] public void UnitTransformRendersSourcePixelsExactly()
    {
        var rng = new Random(5); var px = new byte[512 * 512 * 4];
        for (int i = 0; i < 512 * 512; i++) if (rng.Next(3) > 0) { px[i * 4] = (byte)rng.Next(256); px[i * 4 + 1] = (byte)rng.Next(256); px[i * 4 + 2] = (byte)rng.Next(256); px[i * 4 + 3] = 255; }
        var source = new RgbaBitmap(512, 512, px);
        foreach (bool outline in new[] { false, true })
            foreach (var method in new[] { ScaleMethod.Nearest, ScaleMethod.Smooth })
                Assert.Equal(px, BatchGeometry.Render(source, new(1, 0, 0), 512, 512, method, outline).ToArray());
        // Integer offsets move pixels without resampling.
        var moved = BatchGeometry.Render(source, new(1, 3, -2), 512, 512, ScaleMethod.Nearest).ToArray();
        Assert.Equal(px.AsSpan((10 * 512 + 20) * 4, 4).ToArray(), moved.AsSpan((8 * 512 + 23) * 4, 4).ToArray());
    }
}
