using System.Buffers.Binary;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

public sealed class RegionCompressionBoundaryTests
{
    static byte[] EmptyRegion()=>AuxiliaryImageRegion.Encode(new byte[4],1,1,0);
    static byte[] PadRegion(byte[] suffix,int packedSize)
    {
        var result=Enumerable.Repeat((byte)255,8+packedSize).ToArray();
        suffix.CopyTo(result,0);BinaryPrimitives.WriteUInt32LittleEndian(result,(uint)packedSize);return result;
    }

    [Fact]public void CompressedInputBudgetRejectsOversizedAllOnesTailBeforeDecoding()
    {
        byte[] valid=EmptyRegion();Assert.Equal(32u,BinaryPrimitives.ReadUInt32LittleEndian(valid.AsSpan(4)));
        byte[] enlarged=PadRegion(valid,129),before=enlarged.ToArray();
        var error=Assert.Throws<AcsFormatException>(()=>AuxiliaryImageRegion.Decode(enlarged,1,1));
        Assert.Equal("image-region",error.Code);Assert.Contains("encoding budget",error.Message);Assert.Equal(before,enlarged);
        // Valid all-one padding at the explicit finite boundary still decodes the same empty region.
        Assert.Equal(AuxiliaryImageRegion.Decode(valid,1,1),AuxiliaryImageRegion.Decode(PadRegion(valid,128),1,1));
    }

    [Fact]public void CompleteStreamRejectsUnknownByteBeforeValidFiveByteTrailer()
    {
        byte[] encoded=AcsImageEncoder.Encode([0x12,0x34]);
        byte[] changed=[..encoded[..^5],0,..encoded[^5..]];
        // Existing permissive pixel decoding remains unchanged; strict region decoding rejects the unknown tail.
        Assert.Equal(new byte[]{0x12,0x34},ImageCompression.Decode(changed,2));
        var error=Assert.Throws<AcsFormatException>(()=>ImageCompression.Decode(changed,2,requireCompleteStream:true));
        Assert.Equal("compression",error.Code);Assert.Contains("after compressed end marker",error.Message);
    }

    [Fact]public void CompleteStreamRejectsAlteredEndMarkerAfterAllExpectedLiterals()
    {
        byte[] encoded=AcsImageEncoder.Encode([0x12,0x34]);
        // Two distinct bytes are literal tokens: initial byte + two 9-bit literals; marker starts at bit26.
        encoded[26/8]&=unchecked((byte)~(1<<(26%8)));
        Assert.Equal(new byte[]{0x12,0x34},ImageCompression.Decode(encoded,2));
        var error=Assert.Throws<AcsFormatException>(()=>ImageCompression.Decode(encoded,2,requireCompleteStream:true));
        Assert.Equal("compression",error.Code);Assert.Contains("final compressed end marker",error.Message);
    }

    [Fact]public void CompleteStreamChecksPartialBytePaddingBits()
    {
        byte[] encoded=AcsImageEncoder.Encode([0x12]);
        // One literal ends at bit17 and its 24-bit marker ends at bit41; bit41 is alignment padding.
        encoded[41/8]&=unchecked((byte)~(1<<(41%8)));
        var error=Assert.Throws<AcsFormatException>(()=>ImageCompression.Decode(encoded,1,requireCompleteStream:true));
        Assert.Equal("compression",error.Code);Assert.Contains("Unknown bits",error.Message);
    }

    [Fact]public void RegionEnvelopeDoesNotConcealUnknownByteInOtherwiseValidTrailer()
    {
        byte[] suffix=EmptyRegion();byte[] changed=[..suffix[..^5],0,..suffix[^5..]];
        BinaryPrimitives.WriteUInt32LittleEndian(changed,(uint)(changed.Length-8));
        var error=Assert.Throws<AcsFormatException>(()=>AuxiliaryImageRegion.Decode(changed,1,1));
        Assert.Equal("image-region",error.Code);Assert.Contains("Invalid region compression",error.Message);
    }

    [Fact]public void PreCancellationWinsWithoutInputMutationForStrictDecodeAndRegionBudget()
    {
        byte[] suffix=PadRegion(EmptyRegion(),128),before=suffix.ToArray();
        using var cancellation=new CancellationTokenSource();cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(()=>AuxiliaryImageRegion.Decode(suffix,1,1,cancellation.Token));
        Assert.Throws<OperationCanceledException>(()=>ImageCompression.Decode(suffix[8..],32,cancellation.Token,true));
        Assert.Equal(before,suffix);
    }
}
