using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;
public class ReaderTests
{
    public static byte[] Minimal()
    {
        using var s = new MemoryStream(); using var w = new BinaryWriter(s);
        w.Write(0xabcdabc3u);
        w.Write(36u); w.Write(48u); // header
        w.Write(84u); w.Write(4u); // animation index
        w.Write(88u); w.Write(4u); // image index
        w.Write(92u); w.Write(4u); // sound index
        w.Write((ushort)0); w.Write((ushort)2); w.Write(0u); w.Write(0u);
        w.Write(new byte[16]); w.Write((ushort)128); w.Write((ushort)64);
        w.Write((byte)0); w.Write(0u); w.Write(2u);
        w.Write(0u); w.Write((byte)0); w.Write((ushort)0);
        w.Write(0u); w.Write(0u); w.Write(0u); return s.ToArray();
    }
    [Fact] public void ReadsLittleEndianMetadata() { var c = AcsReader.Read(Minimal()); Assert.Equal(2, c.Major); Assert.Equal(128, c.Width); Assert.Equal(64, c.Height); Assert.Empty(c.Animations); }
    [Fact] public void EveryTruncatedPrefixIsStructuredError() { var b = Minimal(); for (int i = 0; i < b.Length; i++) Assert.Throws<AcsFormatException>(() => AcsReader.Read(b[..i])); }
    [Theory] [InlineData(0xabcdabc1u)] [InlineData(0xe011cfd0u)] public void DetectsLegacy(uint sig) { var b = Minimal(); BitConverter.GetBytes(sig).CopyTo(b,0); Assert.Equal("unsupported-version", Assert.Throws<AcsFormatException>(() => AcsReader.Read(b)).Code); }
    [Fact] public void RejectsBigEndianSignature() { var b = Minimal(); Array.Reverse(b,0,4); Assert.Equal("signature", Assert.Throws<AcsFormatException>(() => AcsReader.Read(b)).Code); }
    [Fact] public void RejectsOverflowingLocator() { var b = Minimal(); BitConverter.GetBytes(uint.MaxValue).CopyTo(b,4); Assert.Equal("bounds", Assert.Throws<AcsFormatException>(() => AcsReader.Read(b)).Code); }
    [Fact] public void RejectsExcessiveIndexCount() { var b = Minimal(); BitConverter.GetBytes(uint.MaxValue).CopyTo(b,84); Assert.Equal("limit", Assert.Throws<AcsFormatException>(() => AcsReader.Read(b)).Code); }
    [Fact] public void RejectsUnsupportedMajor() { var b = Minimal(); b[38]=1; Assert.Equal("unsupported-version", Assert.Throws<AcsFormatException>(() => AcsReader.Read(b)).Code); }
    [Fact] public void RandomMutationsNeverEscapeAsRuntimeErrors()
    {
        var random = new Random(417);
        for (int i = 0; i < 3000; i++) { var b = Minimal(); int at = random.Next(b.Length); b[at] = (byte)random.Next(256); try { AcsReader.Read(b); } catch (AcsFormatException) { } }
    }
}
