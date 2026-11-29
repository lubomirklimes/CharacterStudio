using System.Buffers.Binary;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.App;

/// <summary>Platform PNG decoding only after portable envelope and decompression-budget validation.</summary>
public static class PngImportDecoder
{
    public static RgbaBitmap Decode(byte[] png)=>DecodeSource(png).Rgba;

    /// <summary>Straight RGBA for every supported PNG plus, for indexed PNGs, the exact per-pixel indices and PNG palette,
    /// so an image exported with the character palette keeps its indices (including duplicate colors).</summary>
    public static PngImportSource DecodeSource(byte[] png)
    {
        ArgumentNullException.ThrowIfNull(png);
        if(png.Length>PngImport.MaxFileBytes)throw new ArgumentException("PNG input exceeds the 4 MiB import budget.",nameof(png));
        // Decode the exact detached bytes that passed inspection, even if the caller owns a mutable buffer.
        byte[] input=png.ToArray();var info=PngImport.Inspect(input);
        try
        {
            using var stream=new MemoryStream(input,false);
            var decoder=new PngBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat|BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad);
            if(decoder.Frames.Count!=1)throw new ArgumentException("PNG import requires exactly one image frame.",nameof(png));
            var frame=decoder.Frames[0];
            if(frame.PixelWidth!=info.Width||frame.PixelHeight!=info.Height)
                throw new ArgumentException("PNG decoded dimensions differ from its validated header.",nameof(png));
            // Straight BGRA32 retains exact opaque samples and alpha; never use premultiplied Pbgra32 here.
            var bitmap=new FormatConvertedBitmap(frame,PixelFormats.Bgra32,null,0);
            byte[] bgra=new byte[checked(info.Width*info.Height*4)];bitmap.CopyPixels(bgra,checked(info.Width*4),0);
            for(int at=0;at<bgra.Length;at+=4)(bgra[at],bgra[at+2])=(bgra[at+2],bgra[at]);
            if(info.HasTransparencyChunk&&info.ColorType is 0 or 2)ApplyColorKey(input,info,bgra);
            byte[]? indices=null;uint[]? palette=null;
            if(info.IsIndexed&&frame.Palette is {} framePalette&&frame.Format.BitsPerPixel is 1 or 2 or 4 or 8)
            {
                int bits=frame.Format.BitsPerPixel,stride=(info.Width*bits+7)/8;var packed=new byte[stride*info.Height];frame.CopyPixels(packed,stride,0);
                indices=new byte[info.Width*info.Height];
                for(int y=0;y<info.Height;y++)for(int x=0;x<info.Width;x++)
                {
                    int bit=x*bits;byte value=packed[y*stride+bit/8];indices[y*info.Width+x]=(byte)(value>>(8-bits-bit%8)&((1<<bits)-1));
                }
                palette=framePalette.Colors.Select(c=>(uint)(c.A<<24|c.R<<16|c.G<<8|c.B)).ToArray();
                // Consistency: the platform's indices must reproduce its RGBA exactly, otherwise use RGB mapping only.
                for(int i=0;i<indices.Length&&indices!=null;i++)
                {
                    if(indices[i]>=palette.Length){indices=null;palette=null;break;}
                    uint c=palette[indices[i]];int at=i*4;
                    if(bgra[at+3]!=(byte)(c>>24)||bgra[at+3]!=0&&(bgra[at]!=(byte)(c>>16)||bgra[at+1]!=(byte)(c>>8)||bgra[at+2]!=(byte)c)){indices=null;palette=null;break;}
                }
            }
            return new(new(info.Width,info.Height,bgra),indices,palette,info);
        }
        catch(Exception error)when(error is IOException or FileFormatException or NotSupportedException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {throw new ArgumentException("PNG decoder refused the validated input: "+error.Message,nameof(png),error);}
    }

    /// <summary>tRNS on grayscale/RGB names one fully transparent color; applied explicitly so it never depends on decoder behavior.</summary>
    static void ApplyColorKey(byte[] png,PngImportInfo info,byte[] rgba)
    {
        int at=8;
        while(at+12<=png.Length)
        {
            int length=(int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at,4));
            if(png.AsSpan(at+4,4).SequenceEqual("tRNS"u8))
            {
                var p=png.AsSpan(at+8,length);int max=(1<<info.BitDepth)-1;
                byte Scale(int value)=>(byte)(Math.Min(value,max)*255/max);
                byte r,g,b;
                if(info.ColorType==0){r=g=b=Scale(BinaryPrimitives.ReadUInt16BigEndian(p));}
                else{r=Scale(BinaryPrimitives.ReadUInt16BigEndian(p));g=Scale(BinaryPrimitives.ReadUInt16BigEndian(p[2..]));b=Scale(BinaryPrimitives.ReadUInt16BigEndian(p[4..]));}
                for(int i=0;i<rgba.Length;i+=4)if(rgba[i]==r&&rgba[i+1]==g&&rgba[i+2]==b)rgba[i+3]=0;
                return;
            }
            at+=12+length;
        }
    }
}
