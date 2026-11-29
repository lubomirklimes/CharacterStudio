using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;
public sealed class CorpusFactAttribute : FactAttribute
{
    public CorpusFactAttribute() { if (Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS") is null) Skip = "Set AGENTSTUDIO_CORPUS to the read-only local corpus."; }
}
public class CorpusTests
{
    [CorpusFact] public void SmallestAndLargeCharacterAndUnknownSoundSentinel()
    {
        string root = Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        var empty = AcsReader.ReadFile(Path.Combine(root, "classic-ms-agents", "offscreenplayer.acs"));
        Assert.Empty(empty.Animations);
        var large = AcsReader.ReadFile(Path.Combine(root, "Best", "G-Shrek Update.acs"));
        Assert.Equal(85, large.Animations.Length); Assert.Equal(1591, large.Animations.Sum(a => a.Frames.Length));
        var santa = AcsReader.ReadFile(Path.Combine(root, "Characters", "Santa.acs"));
        Assert.Contains(santa.Animations.SelectMany(a => a.Frames), f => f.Sound == -2);
        Assert.Contains(santa.Warnings, w => w.Contains("-2"));
    }
    [CorpusFact] public void GenieAndMerlinMetadataAndAnimationTables()
    {
        string root = Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        foreach (var (file, count) in new[] { ("Genie.acs", 76), ("Merlin.acs", 73) })
        {
            var c = AcsReader.ReadFile(Path.Combine(root, "Best", file));
            Assert.Equal(count, c.Animations.Length); Assert.Equal(128, c.Width); Assert.Equal(128, c.Height);
            Assert.Contains(c.Animations, a => a.Name == "Greet"); Assert.NotEmpty(c.Names); Assert.Equal(256, c.Palette.Length);
            Assert.All(c.Animations, a => Assert.Equal(a.Name, a.StoredName, ignoreCase: true));
        }
    }
    [CorpusFact] public void CompressedImagePayloadsProduceExpectedByteCounts()
    {
        string root = Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!; int compressed = 0;
        foreach (string file in new[] { "Genie.acs", "Merlin.acs" })
        {
            string path = Path.Combine(root, "Best", file); var c = AcsReader.ReadFile(path); byte[] bytes = File.ReadAllBytes(path);
            foreach (var image in c.Images)
            {
                int at = (int)image.Block.Offset; Assert.True(image.Block.Size >= 10);
                int width = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at+1));
                int height = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at+3));
                int length = checked((int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at+6)));
                Assert.True(length <= image.Block.Size - 10);
                if (bytes[at+5] == 0) continue;
                int expected = ((width + 3) & ~3) * height;
                Assert.Equal(expected, ImageCompression.Decode(bytes.AsSpan(at+10,length).ToArray(),expected).Length); compressed++;
            }
        }
        Assert.True(compressed > 0);
    }
}
