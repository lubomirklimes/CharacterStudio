using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.Tests;
public class SpriteSheetTests
{
    static RgbaBitmap Frame(byte n) => new(2, 1, new byte[] { n, 4, 5, 255, n, 8, 9, 0 });
    [Fact] public void GridCopiesEveryByteInOrderIncludingTransparentRgbAndEmptyCells()
    {
        var frames = Enumerable.Range(1, 5).Select(i => Frame((byte)i)).ToArray();
        var sheet = SpriteSheet.Create(frames, 3); byte[] rgba = sheet.ToArray();
        Assert.Equal(6, sheet.Width); Assert.Equal(2, sheet.Height);
        for (int i = 0; i < frames.Length; i++) Assert.Equal(frames[i].ToArray(), rgba.AsSpan(((i / 3) * 6 + (i % 3) * 2) * 4, 8).ToArray());
        Assert.Equal(new byte[8], rgba[^8..]);
    }
    [Fact] public void SingleFrameHasItsOriginalDimensionsAndPixels()
    {
        var f = Frame(13); var s = SpriteSheet.Create(new[] { f });
        Assert.Equal(f.Width, s.Width); Assert.Equal(f.Height, s.Height); Assert.Equal(f.ToArray(), s.ToArray());
    }
    [Fact] public void HundredsOfFramesUseFixedCells()
    {
        var layout = SpriteSheet.Layout(128, 128, 601);
        Assert.Equal(6, layout.Columns); Assert.Equal(101, layout.Rows); Assert.Equal(768, layout.Width); Assert.Equal(12928, layout.Height);
    }
    [Fact] public void EmptyOrMismatchedAnimationIsRejected()
    {
        Assert.Contains("no frames", Assert.Throws<ArgumentException>(() => SpriteSheet.Create([])).Message);
        Assert.Throws<ArgumentException>(() => SpriteSheet.Create(new[] { Frame(1), new RgbaBitmap(1, 1, new byte[4]) }));
    }
    [Theory] [InlineData(0)] [InlineData(-1)] [InlineData(1025)] public void RejectsInvalidColumns(int columns) => Assert.Throws<ArgumentException>(() => SpriteSheet.Layout(1, 1, 1, columns));
    [Fact] public void DimensionByteCountAndOverflowPoliciesPrecedeAllocation()
    {
        Assert.Throws<ArgumentException>(() => SpriteSheet.Layout(int.MaxValue, int.MaxValue, int.MaxValue, 1024));
        Assert.Throws<ArgumentException>(() => SpriteSheet.Layout(int.MaxValue, int.MaxValue, 1, 1, new(int.MaxValue, int.MaxValue)));
        Assert.Throws<ArgumentException>(() => SpriteSheet.Layout(2, 2, 1, 1, new(MaxBytes: 15)));
        Assert.Throws<ArgumentException>(() => SpriteSheet.Layout(2, 2, 10, 1, new(MaxDimension: 19)));
        Assert.Throws<ArgumentException>(() => SpriteSheet.Layout(1, 1, 10001));
    }
    [Fact] public void CancelledPackingDoesNotProduceAnImage() => Assert.Throws<OperationCanceledException>(() => SpriteSheet.Create(new[] { Frame(1) }, cancellation: new(true)));
    [Theory]
    [InlineData("a:b/c\\d?*", "a_b_c_d__")]
    [InlineData("CON", "_CON")]
    [InlineData("nul.png", "_nul.png")]
    [InlineData("LPT9", "_LPT9")]
    [InlineData("  wave.  ", "wave")]
    [InlineData("...", "animation")]
    [InlineData("", "animation")]
    [InlineData("a\u0001b", "a_b")]
    public void SanitizesWindowsFilenameParts(string input, string expected) => Assert.Equal(expected, PngExport.Sanitize(input));
    [Fact] public void SuggestedNameIsBoundedAndUsesSourceAndSelectedAnimation()
    {
        Assert.Equal("Genie-Greet.png", PngExport.SuggestedName("Genie.acs", "Greet"));
        Assert.True(PngExport.SuggestedName(new string('x', 300) + ".acs", new string('y', 300)).Length < 180);
    }
    static string DirectoryForTest()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "TestArtifacts", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(path); return path;
    }
    [Fact] public void ExportRejectsReadOnlyRootsAndWrongExtension()
    {
        string dir = DirectoryForTest();
        Assert.Throws<ArgumentException>(() => PngExport.ValidateDestination(Path.Combine(dir, "x.png"), protectedRoots: new[] { dir }));
        Assert.Throws<ArgumentException>(() => PngExport.ValidateDestination(Path.Combine(dir, "source.acs")));
        string png = Path.Combine(dir, "source.png");
        Assert.Throws<ArgumentException>(() => PngExport.ValidateDestination(png, png));
        if (OperatingSystem.IsWindows()) Assert.Throws<ArgumentException>(() => PngExport.ValidateDestination("C:/Agent/Libraries/Best/blocked.png"));
    }
    [Fact] public void FailedAndCancelledAtomicWritesKeepExistingDestinationAndCleanTemporaryFiles()
    {
        string dir = DirectoryForTest(), destination = Path.Combine(dir, "keep.png"); File.WriteAllBytes(destination, new byte[] { 1, 2, 3 });
        Assert.Throws<IOException>(() => AtomicFile.Write(destination, s => { s.WriteByte(9); throw new IOException("Injected failure"); }));
        using var cancel = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => AtomicFile.Write(destination, s => { s.WriteByte(8); cancel.Cancel(); }, cancel.Token));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(destination)); Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
    }
    [Fact] public void SuccessfulAtomicExportReplacesExistingFileWithPng()
    {
        string dir = DirectoryForTest(), file = Path.Combine(dir, "replace.png"); File.WriteAllText(file, "old");
        PngExport.Write(file, Frame(12)); Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, File.ReadAllBytes(file)[..8]); Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
    }
}
