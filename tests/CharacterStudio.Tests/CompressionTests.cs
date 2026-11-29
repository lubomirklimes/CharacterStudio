using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;
public class CompressionTests
{
    static byte[] Stream(params (int Value, int Count)[] fields)
    {
        var bits = new List<int>();
        foreach (var (value, count) in fields) for (int i = 0; i < count; i++) bits.Add((value >> i) & 1);
        var bytes = new List<byte> { 0 };
        for (int i = 0; i < bits.Count; i += 8) { int b = 0; for (int j = 0; j < 8 && i+j < bits.Count; j++) b |= bits[i+j] << j; bytes.Add((byte)b); }
        bytes.AddRange(Enumerable.Repeat((byte)255, 6)); return bytes.ToArray();
    }
    [Fact] public void LiteralBytes() => Assert.Equal(new byte[] {65,66}, ImageCompression.Decode(Stream((0,1),(65,8),(0,1),(66,8)),2));
    [Fact] public void OverlappingBackReference() => Assert.Equal(new byte[] {65,65,65}, ImageCompression.Decode(Stream((0,1),(65,8),(1,1),(0,1),(0,6),(0,1)),3));
    [Fact] public void RejectsInvalidDistance() => Assert.Throws<AcsFormatException>(() => ImageCompression.Decode(Stream((1,1),(0,1),(0,6),(0,1)),2));
    [Fact] public void RejectsOversizedRun() => Assert.Throws<AcsFormatException>(() => ImageCompression.Decode(Stream((0,1),(65,8),(1,1),(0,1),(0,6),(0,1)),2));
    [Fact] public void RejectsPrematureEnd() => Assert.Throws<AcsFormatException>(() => ImageCompression.Decode(Stream((15,4),(0xfffff,20)),1));
    [Fact] public void RejectsMissingTrailer() => Assert.Throws<AcsFormatException>(() => ImageCompression.Decode(new byte[8],1));
    [Theory] [InlineData(-1)] [InlineData(16777217)] public void RejectsOutputLimit(int size) => Assert.Throws<AcsFormatException>(() => ImageCompression.Decode(new byte[8],size));
}
