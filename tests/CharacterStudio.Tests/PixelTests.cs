using System.Buffers.Binary;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;
public class PixelTests
{
    static readonly uint[] Palette=[0x00000000,0x00112233,0x00aa4400];
    [Fact] public void BgrxPalettePaddingBottomUpAndColorKey()
    {
        // Bottom row: transparent, orange. Top row: dark blue, transparent. Padding must never be sampled.
        var result=AcsDocument.DecodeIndexed(new byte[]{0,2,255,255,1,0,255,255},2,2,Palette,0);
        Assert.Equal(new byte[]{0x11,0x22,0x33,255,0,0,0,0,0,0,0,0,0xaa,0x44,0,255},result.ToArray());
    }
    [Fact] public void NonzeroTransparentIndexAndInvalidPaletteIndex()
    {
        Assert.Equal(new byte[4],AcsDocument.DecodeIndexed(new byte[]{7,99,99,99},1,1,Palette,7).ToArray());
        Assert.Throws<AcsFormatException>(()=>AcsDocument.DecodeIndexed(new byte[]{8,0,0,0},1,1,Palette,0));
    }
    [Fact] public void ImmutableBitmapCopiesInputAndOutput()
    {
        byte[] source=[1,2,3,255]; var bitmap=new RgbaBitmap(1,1,source); source[0]=9; var exported=bitmap.ToArray(); exported[0]=8; Assert.Equal(1,bitmap.ToArray()[0]);
    }
    [Fact] public void LayerOrderTransparencyAndClippingNegativeOffset()
    {
        var red=new RgbaBitmap(2,1,new byte[]{255,0,0,255,255,0,0,255});
        var green=new RgbaBitmap(2,1,new byte[]{0,255,0,255,0,0,0,0});
        var output=Compositor.Compose(2,1,new[]{new BitmapLayer(red,-1,0),new BitmapLayer(green,0,0)});
        Assert.Equal(new byte[]{0,255,0,255,0,0,0,0},output.ToArray());
        var cover=Compositor.Compose(2,1,new[]{new BitmapLayer(red,0,0),new BitmapLayer(green,0,0)});
        Assert.Equal(new byte[]{0,255,0,255,255,0,0,255},cover.ToArray());
    }
    [Fact] public void RightBottomAndFullyOffCanvasLayersAreClipped()
    {
        var white=new RgbaBitmap(1,1,new byte[]{255,255,255,255});
        Assert.Equal(new byte[4],Compositor.Compose(1,1,new[]{new BitmapLayer(white,1,0),new BitmapLayer(white,0,1),new BitmapLayer(white,int.MaxValue,int.MinValue)}).ToArray());
    }
    static byte[] Record()
    {
        var b=new byte[14]; b[0]=1; BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(1),1); BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(3),1); BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(6),4); b[10]=1; return b;
    }
    [Fact] public void RawImageRecordAndEveryTruncation()
    {
        var record=Record(); Assert.Equal(new byte[]{0x11,0x22,0x33,255},AcsDocument.DecodeImageRecord(record,Palette,0).ToArray());
        for(int i=0;i<record.Length;i++) Assert.Throws<AcsFormatException>(()=>AcsDocument.DecodeImageRecord(record[..i],Palette,0));
    }
    [Theory] [InlineData(0,2)] [InlineData(5,2)] public void UnsupportedImageFlagsAreExplicit(int offset,byte value)
    {
        var b=Record();b[offset]=value;Assert.Equal("unsupported-image",Assert.Throws<AcsFormatException>(()=>AcsDocument.DecodeImageRecord(b,Palette,0)).Code);
    }
    [Fact] public void DimensionsAndCanvasLimitsPrecedeAllocation()
    {
        Assert.Throws<AcsFormatException>(()=>AcsDocument.DecodeIndexed([],65535,65535,Palette,0));
        Assert.Throws<ArgumentException>(()=>Compositor.Compose(65535,65535,[]));
        Assert.Throws<AcsFormatException>(()=>AcsDocument.DecodeIndexed(new byte[4],1,1,Palette,0,new(MaxBitmapBytes:3)));
    }
    [Fact] public void RejectsMalformedAuxiliaryRegion()
    {
        byte[] b=[..Record(),1]; Assert.Equal("unsupported-region",Assert.Throws<AcsFormatException>(()=>AcsDocument.DecodeImageRecord(b,Palette,0)).Code);
    }
    [Fact] public void PngContainsValidSignatureAndRgbaHeader()
    {
        using var stream=new MemoryStream();PngWriter.Write(stream,new RgbaBitmap(1,1,new byte[]{1,2,3,255}));var b=stream.ToArray();
        Assert.Equal(new byte[]{137,80,78,71,13,10,26,10},b[..8]);Assert.Equal(1,BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(16))); Assert.Equal(6,b[25]);
    }
}
