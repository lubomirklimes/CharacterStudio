using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.Tests;

public sealed class PngImportTests
{
    static byte[] Encode(int width,int height,byte[] rgba)
    {
        using var stream=new MemoryStream();PngWriter.Write(stream,new(width,height,rgba));return stream.ToArray();
    }
    static uint Crc(ReadOnlySpan<byte> bytes)
    {
        uint crc=0xffffffff;foreach(byte value in bytes){crc^=value;for(int bit=0;bit<8;bit++)crc=crc>>1^((crc&1)!=0?0xedb88320u:0);}return ~crc;
    }
    static byte[] Chunk(string type,byte[] payload)
    {
        byte[] result=new byte[payload.Length+12];BinaryPrimitives.WriteInt32BigEndian(result,payload.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(result,4);payload.CopyTo(result,8);
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(result.Length-4),Crc(result.AsSpan(4,result.Length-8)));return result;
    }
    static byte[] Png(int width,int height,int colorType=6,int bitDepth=8,int interlace=0,byte[]? rows=null,byte[]? between=null,byte[]? compressedOverride=null)
    {
        byte[] header=new byte[13];BinaryPrimitives.WriteInt32BigEndian(header,width);BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4),height);
        header[8]=(byte)bitDepth;header[9]=(byte)colorType;header[12]=(byte)interlace;
        byte[] data=rows??new byte[Math.Max(0,width)*Math.Max(0,height)*(colorType==2?3:4)+Math.Max(0,height)];
        using var compressed=new MemoryStream();using(var z=new ZLibStream(compressed,CompressionLevel.Fastest,true))z.Write(data);
        return new byte[]{137,80,78,71,13,10,26,10}.Concat(Chunk("IHDR",header)).Concat(between??[]).Concat(Chunk("IDAT",compressedOverride??compressed.ToArray())).Concat(Chunk("IEND",[])).ToArray();
    }
    [Fact]public void InspectAcceptsWriterRgbaAndRgbWithBoundedDimensions()
    {
        byte[] image=Encode(7,3,new byte[7*3*4]);var info=PngImport.Inspect(image);
        Assert.Equal((7,3,4),(info.Width,info.Height,info.Channels));
        Assert.Equal(3,PngImport.Inspect(Png(1,1,2)).Channels);
        Assert.Equal(256,PngImport.Inspect(Png(256,256)).Width);
    }
    [Fact]public void InspectRejectsEveryTruncatedPrefixAndBadCrcOrTrailingBytes()
    {
        byte[] png=Png(1,1);
        for(int length=0;length<png.Length;length++)Assert.ThrowsAny<ArgumentException>(()=>PngImport.Inspect(png[..length]));
        byte[] bad=png.ToArray();bad[29]^=1;Assert.Throws<ArgumentException>(()=>PngImport.Inspect(bad));
        Assert.Throws<ArgumentException>(()=>PngImport.Inspect(png.Concat(new byte[]{0}).ToArray()));
        Assert.Throws<ArgumentException>(()=>PngImport.Inspect(new byte[PngImport.MaxFileBytes+1]));
    }
    [Theory][InlineData(0,1,6,8,0)][InlineData(2049,1,6,8,0)][InlineData(1,2049,6,8,0)]
    [InlineData(1,1,3,8,0)][InlineData(1,1,6,16,0)][InlineData(1,1,6,8,1)][InlineData(1,1,2,4,0)][InlineData(1,1,4,16,0)]
    public void InspectRejectsUnsupportedDimensionsAndEncoding(int width,int height,int color,int depth,int interlace)=>
        Assert.ThrowsAny<ArgumentException>(()=>PngImport.Inspect(Png(width,height,color,depth,interlace)));
    [Theory][InlineData("iCCP")][InlineData("gAMA")][InlineData("sRGB")][InlineData("cHRM")][InlineData("cICP")][InlineData("mDCv")][InlineData("cLLi")]
    [InlineData("acTL")][InlineData("fcTL")][InlineData("fdAT")][InlineData("ABCD")]
    public void InspectPreciselyRefusesMetadataAnimationAndUnknownChunks(string chunk)
    {
        var error=Assert.Throws<ArgumentException>(()=>PngImport.Inspect(Png(1,1,between:Chunk(chunk,[]))));Assert.Contains(chunk,error.Message);
    }
    [Fact]public void InspectRejectsWrongExpandedSizeFilterAndChunkOrder()
    {
        Assert.Throws<ArgumentException>(()=>PngImport.Inspect(Png(1,1,rows:new byte[4])));
        Assert.Throws<ArgumentException>(()=>PngImport.Inspect(Png(1,1,rows:new byte[6])));
        Assert.Throws<ArgumentException>(()=>PngImport.Inspect(Png(1,1,rows:[5,0,0,0,0])));
        byte[] valid=Png(1,1);var ihdr=valid.AsSpan(8,25).ToArray();
        Assert.Throws<ArgumentException>(()=>PngImport.Inspect(valid[..33].Concat(ihdr).Concat(valid[33..]).ToArray()));
        Assert.Throws<ArgumentException>(()=>PngImport.Inspect(valid[..33].Concat(Chunk("IEND",[])).Concat(valid[33..]).ToArray()));
        var many=Enumerable.Range(0,PngImport.MaxChunks).SelectMany(_=>Chunk("IDAT",[])).ToArray();
        Assert.Throws<ArgumentException>(()=>PngImport.Inspect(valid[..33].Concat(many).Concat(valid[33..]).ToArray()));
    }
    [Fact]public void InspectRejectsUnconsumedIdatAndConcatenatedZlibEvenWithCopiedAdler()
    {
        byte[] valid=Png(1,1);int size=BinaryPrimitives.ReadInt32BigEndian(valid.AsSpan(33));byte[] idat=valid.AsSpan(41,size).ToArray();
        byte[] repeatedAdler=idat.Concat(new byte[]{0x1f,0x8b,1,2,3}).Concat(idat[^4..]).ToArray();
        Assert.Contains("unconsumed",Assert.Throws<ArgumentException>(()=>PngImport.Inspect(Png(1,1,compressedOverride:repeatedAdler))).Message);
        Assert.Throws<ArgumentException>(()=>PngImport.Inspect(Png(1,1,compressedOverride:idat.Concat(idat).ToArray())));
        Assert.Throws<ArgumentException>(()=>PngImport.Inspect(Png(1,1,compressedOverride:idat[..^1])));
        byte[] badAdler=idat.ToArray();badAdler[^1]^=1;
        Assert.Throws<ArgumentException>(()=>PngImport.Inspect(Png(1,1,compressedOverride:badAdler)));
    }

    [Fact]public void HighEntropyMaximumImageAndCompressedBombRespectScanlineBudget()
    {
        byte[] samples=new byte[256*256*4];new Random(180).NextBytes(samples);
        var max=PngImport.Inspect(Encode(256,256,samples));Assert.Equal((256,256),(max.Width,max.Height));
        var error=Assert.Throws<ArgumentException>(()=>PngImport.Inspect(Png(1,1,rows:new byte[2*1024*1024])));
        Assert.Contains("budget",error.Message);
    }

    [Fact]public void ExactMappingPreservesZeroAndDistinctPaletteWhileDisclosingDuplicateTie()
    {
        uint[] palette=[0xa0000000,0xb0ff0000,0xc0ff0000,0xd0123456];uint[] original=palette.ToArray();
        byte[] rgba=[0,0,0,255,255,0,0,255,1,2,3,0,255,0,0,255,0,0,0,255,9,8,7,0];
        var preview=PngImport.Map(new(3,2,rgba),palette,3);
        Assert.True(preview.CanApply);Assert.Equal(new byte[]{0,1,3,1,0,3},preview.Indices);
        Assert.Equal(4,preview.ExactPixels);Assert.Equal(2,preview.TransparentPixels);Assert.Equal(2,preview.DuplicateColorPixels);
        Assert.Equal(0,preview.ApproximatePixels);Assert.Equal(0,preview.RejectedPixels);Assert.Equal(original,palette);
        byte[] returned=preview.Indices;returned[0]=99;Assert.Equal(0,preview.Indices[0]);
        Assert.Equal(preview.Indices,PngImport.Map(new(3,2,rgba),palette,3).Indices);
        Assert.Equal(new byte[]{0,0,0,255,255,0,0,255,0,0,0,0},preview.ConvertedRGBA.ToArray()[..12]);
    }
    [Fact]public void OpaqueTransparentRgbIsNotSilentlyTurnedTransparentAndPartialAlphaRejects()
    {
        var preview=PngImport.Map(new(4,1,[7,8,9,255,255,0,0,128,0,0,0,255,1,2,3,0]),[0x00000000,0x00070809],1);
        Assert.False(preview.CanApply);Assert.Equal(2,preview.RejectedPixels);Assert.Equal(1,preview.PartialAlphaPixels);Assert.Equal(1,preview.UnmatchedPixels);
        Assert.Equal(1,preview.ExactPixels);Assert.Equal(1,preview.TransparentPixels);Assert.Equal(new byte[]{1,1,0,1},preview.Indices);
        Assert.Equal(new byte[]{255,0,255,255},preview.ConvertedRGBA.ToArray()[..4]);
    }
    [Fact]public void KeyMayBeOutsidePaletteAndDuplicateTieSkipsKey()
    {
        Assert.Equal(new byte[]{254,0},PngImport.Map(new(2,1,[4,5,6,0,0,0,0,255]),[0xff000000],254).Indices);
        Assert.Equal(new byte[]{1},PngImport.Map(new(1,1,[255,0,0,255]),[0x00ff0000,0x0fff0000],0).Indices);
        Assert.True(PngImport.Map(new(1,1,[1,2,3,0]),[],254).CanApply);
    }
    [Fact]public void MappingRejectsOversizeAndPaletteAndHonorsCancellation()
    {
        Assert.Throws<ArgumentException>(()=>PngImport.Map(new(2049,1,new byte[2049*4]),[0u],3));
        Assert.Throws<ArgumentException>(()=>PngImport.Map(new(1,1,new byte[4]),new uint[257],3));
        using var cancellation=new CancellationTokenSource();cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(()=>PngImport.Inspect(Png(1,1),cancellation.Token));
        Assert.Throws<OperationCanceledException>(()=>PngImport.Map(new(1,1,new byte[4]),[0u],3,cancellation.Token));
    }
}
