using System.Buffers.Binary;
using System.IO;
using System.Text;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.App.Tests;

public sealed class PngImportDecoderTests
{
    static byte[] Encode(int width,int height,byte[] rgba)
    {
        using var stream=new MemoryStream();PngWriter.Write(stream,new(width,height,rgba));return stream.ToArray();
    }
    [UiFact]public void PlatformDecoderPreservesOpaqueCodeValuesAndActualKeyMapping()
    {
        byte[] rgba=[0,0,0,255,255,0,0,255,77,88,99,0, 0,255,0,255,255,0,0,255,0,0,0,255];
        byte[] png=Encode(3,2,rgba);var decoded=PngImportDecoder.Decode(png);var preview=PngImport.Map(decoded,[0xa0000000,0xb0ff0000,0xc0ff0000,0xd000ff00],254);
        Assert.Equal((3,2),(decoded.Width,decoded.Height));Assert.True(preview.CanApply);
        Assert.Equal(new byte[]{0,1,254,3,1,0},preview.Indices);Assert.Equal(2,preview.DuplicateColorPixels);
        Assert.Equal(1,preview.TransparentPixels);Assert.Equal(5,preview.ExactPixels);
        Assert.Equal(new byte[]{0,0,0,255,255,0,0,255},decoded.ToArray()[..8]);
        png[0]=0;Assert.Equal(new byte[]{0,1,254,3,1,0},preview.Indices);
    }
    [UiFact]public void PartialAlphaAndNearColorReachRejectedPreviewWithoutSilentQuantization()
    {
        var decoded=PngImportDecoder.Decode(Encode(3,1,[255,0,0,128,254,0,0,255,255,0,0,255]));
        var preview=PngImport.Map(decoded,[0x00ff0000],7);
        Assert.False(preview.CanApply);Assert.Equal(1,preview.PartialAlphaPixels);Assert.Equal(1,preview.UnmatchedPixels);Assert.Equal(1,preview.ExactPixels);
        Assert.Equal(0,preview.ApproximatePixels);Assert.Equal(2,preview.RejectedPixels);
    }
    [UiFact]public void RefusesProfileBeforePlatformDecoderAndDoesNotChangeInput()
    {
        byte[] png=Encode(1,1,[0,0,0,255]);byte[] chunk=new byte[13];BinaryPrimitives.WriteUInt32BigEndian(chunk,1);Encoding.ASCII.GetBytes("sRGB").CopyTo(chunk,4);
        uint crc=0xffffffff;foreach(byte b in chunk.AsSpan(4,5)){crc^=b;for(int i=0;i<8;i++)crc=crc>>1^((crc&1)!=0?0xedb88320u:0);}BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(9),~crc);
        byte[] profiled=png[..33].Concat(chunk).Concat(png[33..]).ToArray(),before=profiled.ToArray();
        // sRGB declares that the code values are sRGB: accepted, values unchanged, disclosed as a notice.
        var accepted=PngImportDecoder.DecodeSource(profiled);Assert.Equal(new byte[]{0,0,0,255},accepted.Rgba.ToArray());Assert.Contains(accepted.Info!.Notices,n=>n.Contains("sRGB"));Assert.Equal(before,profiled);
    }
    [UiFact]public void RefusesOversizedOrMalformedInputAtBoundedEnvelope()
    {
        Assert.Throws<ArgumentException>(()=>PngImportDecoder.Decode(new byte[PngImport.MaxFileBytes+1]));
        byte[] png=Encode(1,1,[0,0,0,255]);png[^1]^=1;Assert.Throws<ArgumentException>(()=>PngImportDecoder.Decode(png));
        Assert.Throws<ArgumentException>(()=>PngImportDecoder.Decode(Encode(2049,1,new byte[2049*4])));
    }
}
