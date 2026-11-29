using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using CharacterRuntime.Acs;

namespace CharacterStudio.Imaging;

/// <summary>Validated PNG header facts. <see cref="Channels"/> is the decoded sample count per pixel (1 gray/indexed, 2 gray+alpha, 3 RGB, 4 RGBA).
/// <see cref="Notices"/> lists accepted metadata chunks and how they were handled; nothing is applied silently.</summary>
public sealed record PngImportInfo(int Width,int Height,int Channels)
{
    public int ColorType {get;init;}=Channels==3?2:6;
    public int BitDepth {get;init;}=8;
    public bool HasTransparencyChunk {get;init;}
    public IReadOnlyList<string> Notices {get;init;}=[];
    public bool IsIndexed=>ColorType==3;
    public string Encoding=>ColorType switch{0=>"grayscale",2=>"RGB",3=>"indexed",4=>"grayscale + alpha",6=>"RGBA",_=>"unknown"}+$" {BitDepth}-bit"+(HasTransparencyChunk?" with tRNS":"");
}

/// <summary>How opaque samples become palette indices. Exact refuses any RGB that is not already in the palette; Nearest picks the
/// closest existing non-transparent entry (squared RGB distance, lowest index on ties). The palette itself never changes.</summary>
public enum PngColorMatch { Exact, Nearest }
/// <summary>Partial alpha (1..254): Refuse keeps the reviewed refusal; Threshold makes alpha ≥ threshold opaque and the rest transparent.
/// ACS images have binary transparency, so partial alpha always needs an explicit decision.</summary>
public enum PngAlphaPolicy { Refuse, Threshold }
public sealed record PngMappingOptions(PngColorMatch Color=PngColorMatch.Exact,PngAlphaPolicy Alpha=PngAlphaPolicy.Refuse,byte AlphaThreshold=128)
{
    public static PngMappingOptions Strict {get;}=new();
}

/// <summary>Decoded straight-alpha RGBA plus, for indexed PNGs, the original per-pixel indices and PNG palette (ARGB words).</summary>
public sealed record PngImportSource(RgbaBitmap Rgba,byte[]? Indices=null,uint[]? Palette=null,PngImportInfo? Info=null)
{
    public static implicit operator PngImportSource(RgbaBitmap bitmap)=>new(bitmap);
}

/// <summary>Opaque (non-key) bounds of a conversion; empty when every pixel is transparent.</summary>
public readonly record struct PixelBounds(int X,int Y,int Width,int Height)
{
    public bool IsEmpty=>Width<=0||Height<=0;
}

/// <summary>Detached index conversion preview. Rejected samples are magenta in the diagnostic image and cannot be applied.</summary>
public sealed class PngImportPreview
{
    readonly byte[] indices;
    public int Width=>ConvertedRGBA.Width;
    public int Height=>ConvertedRGBA.Height;
    public byte[] Indices=>indices.ToArray();
    public RgbaBitmap ConvertedRGBA {get;}
    public PngMappingOptions Options {get;}
    public byte TransparentIndex {get;}
    /// <summary>Opaque samples whose RGB is exactly an existing palette color (including index-preserved indexed samples).</summary>
    public int ExactPixels {get;}
    /// <summary>Indexed PNG samples kept at their own index because the PNG palette entry equals the project entry at that index.</summary>
    public int IndexPreservedPixels {get;}
    /// <summary>Opaque samples mapped to the nearest existing color (Nearest mode only).</summary>
    public int ApproximatePixels {get;}
    public double MaxColorError {get;}
    public double MeanColorError=>ApproximatePixels==0?0:totalError/ApproximatePixels;
    readonly double totalError;
    public int TransparentPixels {get;}
    public int RejectedPixels=>PartialAlphaPixels+UnmatchedPixels;
    /// <summary>Refused partial-alpha samples (Refuse policy).</summary>
    public int PartialAlphaPixels {get;}
    /// <summary>Partial-alpha samples resolved by the threshold: made opaque / made transparent.</summary>
    public int ThresholdOpaquePixels {get;}
    public int ThresholdTransparentPixels {get;}
    public int UnmatchedPixels {get;}
    public int DuplicateColorPixels {get;}
    public bool CanApply=>RejectedPixels==0;
    /// <summary>Distinct palette indices used by opaque pixels.</summary>
    public int UsedColors {get;}
    public PixelBounds OpaqueBounds {get;}
    internal PngImportPreview(byte[] indices,RgbaBitmap converted,PngMappingOptions options,byte key,int exact,int preserved,int approximate,double maxError,double totalError,
        int transparent,int partial,int thresholdOpaque,int thresholdTransparent,int unmatched,int duplicate)
    {
        this.indices=indices.ToArray();ConvertedRGBA=converted;Options=options;TransparentIndex=key;ExactPixels=exact;IndexPreservedPixels=preserved;ApproximatePixels=approximate;
        MaxColorError=maxError;this.totalError=totalError;TransparentPixels=transparent;PartialAlphaPixels=partial;ThresholdOpaquePixels=thresholdOpaque;
        ThresholdTransparentPixels=thresholdTransparent;UnmatchedPixels=unmatched;DuplicateColorPixels=duplicate;
        var used=new bool[256];int minX=int.MaxValue,minY=int.MaxValue,maxX=-1,maxY=-1;
        for(int y=0;y<converted.Height;y++)for(int x=0;x<converted.Width;x++)
        {
            byte value=indices[y*converted.Width+x];if(value==key)continue;used[value]=true;
            if(x<minX)minX=x;if(x>maxX)maxX=x;if(y<minY)minY=y;if(y>maxY)maxY=y;
        }
        UsedColors=used.Count(u=>u);OpaqueBounds=maxX<0?default:new(minX,minY,maxX-minX+1,maxY-minY+1);
    }
    /// <summary>Visible indices of a sub-rectangle (top-down, row-major). Cropping removes only the pixels outside the rectangle; nothing is resampled.</summary>
    public byte[] Crop(PixelBounds bounds)
    {
        if(bounds.IsEmpty||bounds.X<0||bounds.Y<0||bounds.X+bounds.Width>Width||bounds.Y+bounds.Height>Height)throw new ArgumentOutOfRangeException(nameof(bounds),"Crop must lie inside the image.");
        var result=new byte[bounds.Width*bounds.Height];
        for(int y=0;y<bounds.Height;y++)indices.AsSpan((bounds.Y+y)*Width+bounds.X,bounds.Width).CopyTo(result.AsSpan(y*bounds.Width));
        return result;
    }
    public string Summary
    {
        get
        {
            var parts=new List<string>{$"exact {ExactPixels}"};
            if(IndexPreservedPixels>0)parts.Add($"index-preserved {IndexPreservedPixels}");
            if(Options.Color==PngColorMatch.Nearest)parts.Add($"converted {ApproximatePixels} (max error {MaxColorError:0.#}, mean {MeanColorError:0.#})");
            parts.Add($"transparent {TransparentPixels}");
            if(ThresholdOpaquePixels+ThresholdTransparentPixels>0)parts.Add($"partial alpha → opaque {ThresholdOpaquePixels} / transparent {ThresholdTransparentPixels} (threshold {Options.AlphaThreshold})");
            if(PartialAlphaPixels>0)parts.Add($"refused partial alpha {PartialAlphaPixels}");
            if(UnmatchedPixels>0)parts.Add($"colors not in palette {UnmatchedPixels}");
            if(DuplicateColorPixels>0)parts.Add($"duplicate-color ties {DuplicateColorPixels}");
            return string.Join(" · ",parts);
        }
    }
    /// <summary>A short, actionable reason when Apply is refused; empty when the conversion can be applied.</summary>
    public string RefusalReason
    {
        get
        {
            if(CanApply)return "";
            var reasons=new List<string>();
            if(PartialAlphaPixels>0)reasons.Add($"{PartialAlphaPixels} pixels have partial alpha (antialiased edges). ACS transparency is binary: choose an alpha threshold");
            if(UnmatchedPixels>0)reasons.Add($"{UnmatchedPixels} opaque pixels use colors that are not in the character palette. Choose 'Convert to nearest palette color' or export the PNG with the character palette");
            return string.Join(". ",reasons)+".";
        }
    }
}

/// <summary>
/// Reviewed import subset: noninterlaced 8-bit gray/RGB/indexed/gray+alpha/RGBA PNG (indexed also 1/2/4-bit), at most 4 MiB and
/// <see cref="MaxDimension"/> px per side. Portable envelope and expansion checks precede any platform decoder. Mapping uses raw RGB code
/// values and a fixed palette; sRGB-equivalent metadata is accepted because raw code values are already sRGB. ICC profiles,
/// non-sRGB gamma/chromaticities, HDR and animation chunks are refused. No dithering, no palette change.
/// </summary>
public static class PngImport
{
    public const int MaxFileBytes=4*1024*1024;
    /// <summary>CharacterStudio authoring policy; equal to the project, region and decode policies. ACS stores 16-bit dimensions,
    /// so this is an implementation limit, not a format limit.</summary>
    public const int MaxDimension=2048;
    public const int MaxChunks=4096;
    static readonly byte[] Signature=[137,80,78,71,13,10,26,10];
    static readonly HashSet<string> IgnoredText=["tEXt","zTXt","iTXt","tIME","pHYs","bKGD","sBIT","hIST","sPLT","eXIf","oFFs","pCAL","sCAL","sTER","dSIG"];

    public static PngImportInfo Inspect(byte[] png,CancellationToken cancellation=default)
    {
        ArgumentNullException.ThrowIfNull(png);cancellation.ThrowIfCancellationRequested();
        if(png.Length<8||png.Length>MaxFileBytes||!png.AsSpan(0,8).SequenceEqual(Signature))
            throw new ArgumentException("PNG input must have a valid signature and be at most 4 MiB.",nameof(png));
        int at=8,count=0,width=0,height=0,colorType=0,depth=0;bool header=false,imageData=false,end=false,palette=false,transparency=false,srgb=false,afterData=false;
        var notices=new List<string>();var ignored=new SortedSet<string>(StringComparer.Ordinal);
        using var compressed=new MemoryStream();
        while(at<png.Length)
        {
            cancellation.ThrowIfCancellationRequested();
            if(++count>MaxChunks)throw new ArgumentException("PNG has more than 4096 chunks.",nameof(png));
            if(png.Length-at<12)throw new ArgumentException("Truncated PNG chunk envelope.",nameof(png));
            uint size=BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at,4));
            if(size>png.Length-at-12L)throw new ArgumentException("PNG chunk length exceeds the bounded input.",nameof(png));
            int length=(int)size;var typeBytes=png.AsSpan(at+4,4);string type=System.Text.Encoding.ASCII.GetString(typeBytes);
            var payload=png.AsSpan(at+8,length);
            uint expectedCrc=BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at+8+length,4));
            if(Crc(png.AsSpan(at+4,4+length),cancellation)!=expectedCrc)
                throw new ArgumentException("PNG chunk "+type+" has an invalid CRC.",nameof(png));
            if(!header&&type!="IHDR")throw new ArgumentException("PNG IHDR must be the first chunk.",nameof(png));
            if(end)throw new ArgumentException("PNG has trailing bytes or chunks after IEND.",nameof(png));
            if(imageData&&type!="IDAT")afterData=true;
            switch(type)
            {
                case "IHDR":
                    if(header||count!=1||length!=13)throw new ArgumentException("PNG requires exactly one 13-byte first IHDR.",nameof(png));
                    uint w=BinaryPrimitives.ReadUInt32BigEndian(payload),h=BinaryPrimitives.ReadUInt32BigEndian(payload[4..]);
                    if(w is <1 or >MaxDimension||h is <1 or >MaxDimension)
                        throw new ArgumentException($"PNG is {w} × {h}. Import supports 1..{MaxDimension} pixels per side without cropping or rescaling.",nameof(png));
                    depth=payload[8];colorType=payload[9];
                    bool supported=colorType switch{0=>depth is 1 or 2 or 4 or 8,2 or 4 or 6=>depth==8,3=>depth is 1 or 2 or 4 or 8,_=>false};
                    if(!supported)throw new ArgumentException(depth==16
                        ?"PNG uses 16 bits per sample. Export it as 8-bit; CharacterStudio does not reduce sample precision silently."
                        :$"PNG color type {colorType} with bit depth {depth} is not a valid supported combination.",nameof(png));
                    if(payload[10]!=0||payload[11]!=0)throw new ArgumentException("PNG uses a nonstandard compression or filter method.",nameof(png));
                    if(payload[12]!=0)throw new ArgumentException("PNG is interlaced (Adam7). Export it without interlacing.",nameof(png));
                    width=(int)w;height=(int)h;header=true;break;
                case "PLTE":
                    if(palette||imageData||length==0||length%3!=0||length/3>(1<<Math.Min(depth,8)))throw new ArgumentException("PNG PLTE chunk is malformed or duplicated.",nameof(png));
                    if(colorType is 0 or 4)throw new ArgumentException("Grayscale PNG must not contain PLTE.",nameof(png));
                    palette=true;if(colorType!=3)notices.Add("Suggested-palette PLTE ignored (truecolor samples are used).");break;
                case "tRNS":
                    if(transparency||imageData)throw new ArgumentException("PNG tRNS chunk is duplicated or follows image data.",nameof(png));
                    if(colorType==3&&(!palette||length>PaletteEntries(png,8)))throw new ArgumentException("PNG tRNS has more entries than PLTE.",nameof(png));
                    if(colorType==0&&length!=2||colorType==2&&length!=6||colorType is 4 or 6)throw new ArgumentException("PNG tRNS chunk does not match its color type.",nameof(png));
                    transparency=true;break;
                case "IDAT":
                    if(afterData)throw new ArgumentException("PNG image data chunks are not contiguous.",nameof(png));
                    if(colorType==3&&!palette)throw new ArgumentException("Indexed PNG has no PLTE before image data.",nameof(png));
                    compressed.Write(payload);imageData=true;break;
                case "IEND":
                    if(length!=0||!imageData)throw new ArgumentException("PNG requires image data before one empty IEND.",nameof(png));
                    end=true;
                    if(at+12!=png.Length)throw new ArgumentException("PNG has trailing bytes or chunks after IEND.",nameof(png));
                    break;
                case "sRGB":
                    if(length!=1||payload[0]>3)throw new ArgumentException("PNG sRGB chunk is malformed.",nameof(png));
                    srgb=true;notices.Add("sRGB chunk: sample code values are already sRGB and are used unchanged.");break;
                case "gAMA":
                    if(length!=4)throw new ArgumentException("PNG gAMA chunk is malformed.",nameof(png));
                    uint gamma=BinaryPrimitives.ReadUInt32BigEndian(payload);
                    if(gamma is <45400 or >45500)throw new ArgumentException($"PNG gAMA {gamma/100000.0:0.#####} is not sRGB-equivalent (0.45455). CharacterStudio maps raw code values and does not gamma-convert; export the PNG as sRGB.",nameof(png));
                    notices.Add("gAMA 1/2.2 (sRGB-equivalent) accepted; values unchanged.");break;
                case "cHRM":
                    if(length!=32)throw new ArgumentException("PNG cHRM chunk is malformed.",nameof(png));
                    if(!IsSrgbChromaticity(payload))throw new ArgumentException("PNG cHRM declares non-sRGB primaries. CharacterStudio does not color-convert; export the PNG as sRGB.",nameof(png));
                    notices.Add("cHRM with sRGB primaries accepted; values unchanged.");break;
                case "iCCP":
                    throw new ArgumentException("PNG chunk 'iCCP' embeds an ICC color profile. CharacterStudio maps raw RGB code values and cannot apply profiles; export the PNG as sRGB without an embedded profile.",nameof(png));
                case "cICP" or "mDCv" or "cLLi":
                    throw new ArgumentException("PNG chunk '"+type+"' declares HDR/wide-gamut color, which indexed ACS images cannot represent. Export an 8-bit sRGB PNG.",nameof(png));
                case "acTL" or "fcTL" or "fdAT":
                    throw new ArgumentException("PNG chunk '"+type+"' belongs to an animated PNG. Import single-image PNG files only.",nameof(png));
                default:
                    if(IgnoredText.Contains(type)){ignored.Add(type);break;}
                    if(char.IsUpper(type[0]))throw new ArgumentException("PNG chunk '"+type+"' is an unknown critical chunk; the image cannot be interpreted safely.",nameof(png));
                    ignored.Add(type);break;
            }
            at+=12+length;
        }
        if(!header||!imageData||!end)throw new ArgumentException("PNG is missing IHDR, IDAT or final IEND.",nameof(png));
        if(srgb)notices.RemoveAll(n=>n.StartsWith("gAMA",StringComparison.Ordinal)||n.StartsWith("cHRM",StringComparison.Ordinal));
        if(ignored.Count>0)notices.Add("Ignored descriptive metadata: "+string.Join(", ",ignored)+".");
        int channels=colorType switch{0 or 3=>1,4=>2,2=>3,_=>4};
        ValidateExpansion(compressed.ToArray(),width,height,channels,depth,cancellation);
        return new(width,height,channels){ColorType=colorType,BitDepth=depth,HasTransparencyChunk=transparency,Notices=notices.AsReadOnly()};
    }
    static int PaletteEntries(byte[] png,int start)
    {
        // Finds the PLTE length for tRNS validation (PLTE was already validated before reaching tRNS).
        int at=start;
        while(at+12<=png.Length)
        {
            int length=(int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at,4));
            if(png.AsSpan(at+4,4).SequenceEqual("PLTE"u8))return length/3;
            at+=12+length;
        }
        return 0;
    }
    static bool IsSrgbChromaticity(ReadOnlySpan<byte> payload)
    {
        // White D65 and Rec.709 primaries, ×100000, with a small tolerance.
        uint[] expected=[31270,32900,64000,33000,30000,60000,15000,6000];
        for(int i=0;i<8;i++)if(Math.Abs((long)BinaryPrimitives.ReadUInt32BigEndian(payload[(i*4)..])-expected[i])>100)return false;
        return true;
    }
    static uint Crc(ReadOnlySpan<byte> bytes,CancellationToken cancellation)
    {
        uint crc=0xffffffff;
        for(int i=0;i<bytes.Length;i++)
        {
            if((i&4095)==0)cancellation.ThrowIfCancellationRequested();
            crc^=bytes[i];for(int bit=0;bit<8;bit++)crc=crc>>1^((crc&1)!=0?0xedb88320u:0);
        }
        return ~crc;
    }
    static void ValidateExpansion(byte[] compressed,int width,int height,int channels,int depth,CancellationToken cancellation)
    {
        if(compressed.Length<6||(compressed[0]&15)!=8||compressed[0]>>4>7||((compressed[0]<<8)+compressed[1])%31!=0||(compressed[1]&32)!=0)
            throw new ArgumentException("PNG has an invalid or unsupported zlib envelope.",nameof(compressed));
        uint expectedAdler=BinaryPrimitives.ReadUInt32BigEndian(compressed.AsSpan(compressed.Length-4));
        try
        {
            using var source=new BytewiseZlibInput(compressed,cancellation);using var zlib=new ZLibStream(source,CompressionMode.Decompress);
            byte[] row=new byte[checked((width*(long)channels*depth+7)/8+1)];uint s1=1,s2=0;
            for(int y=0;y<height;y++)
            {
                cancellation.ThrowIfCancellationRequested();zlib.ReadExactly(row);
                if(row[0]>4)throw new ArgumentException("PNG scanline filter must be 0..4.",nameof(compressed));
                foreach(byte b in row){s1=(s1+b)%65521;s2=(s2+s1)%65521;}
            }
            cancellation.ThrowIfCancellationRequested();
            if(zlib.ReadByte()!=-1)throw new ArgumentException("PNG expanded data exceeds the exact bounded scanline budget.",nameof(compressed));
            if(source.Consumed!=compressed.Length)throw new ArgumentException("PNG IDAT has unconsumed bytes or concatenated zlib streams.",nameof(compressed));
            if((s2<<16|s1)!=expectedAdler)throw new ArgumentException("PNG zlib checksum or end-of-stream is invalid.",nameof(compressed));
        }
        catch(Exception error)when(error is IOException or InvalidDataException){throw new ArgumentException("PNG compressed data is malformed or shorter than its scanline budget.",nameof(compressed),error);}
    }

    // DeflateStream normally reads ahead and can conceal extra bytes after the first zlib
    // stream. Single-byte input exposes the exact consumed position without an unbounded
    // decoder buffer. Input remains <=4 MiB; cancellation is checked on every source read.
    sealed class BytewiseZlibInput(byte[] bytes,CancellationToken cancellation):Stream
    {
        int position;
        public int Consumed=>position;
        public override bool CanRead=>true;
        public override bool CanSeek=>false;
        public override bool CanWrite=>false;
        public override long Length=>bytes.Length;
        public override long Position{get=>position;set=>throw new NotSupportedException();}
        public override int Read(byte[] buffer,int offset,int count)=>Read(buffer.AsSpan(offset,count));
        public override int Read(Span<byte> buffer)
        {
            cancellation.ThrowIfCancellationRequested();
            if(buffer.Length==0||position==bytes.Length)return 0;
            buffer[0]=bytes[position++];return 1;
        }
        public override int ReadByte()
        {
            cancellation.ThrowIfCancellationRequested();return position==bytes.Length?-1:bytes[position++];
        }
        public override void Flush(){}
        public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
        public override void SetLength(long value)=>throw new NotSupportedException();
        public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
    }

    /// <summary>Strict exact mapping (no conversion, partial alpha refused).</summary>
    public static PngImportPreview Map(RgbaBitmap bitmap,uint[] palette,byte transparentIndex,CancellationToken cancellation=default)
        =>Map(new PngImportSource(bitmap),palette,transparentIndex,PngMappingOptions.Strict,cancellation);

    public static PngImportPreview Map(PngImportSource source,uint[] palette,byte transparentIndex,PngMappingOptions options,CancellationToken cancellation=default)
    {
        ArgumentNullException.ThrowIfNull(source);ArgumentNullException.ThrowIfNull(palette);ArgumentNullException.ThrowIfNull(options);cancellation.ThrowIfCancellationRequested();
        var bitmap=source.Rgba;
        if(bitmap.Width>MaxDimension||bitmap.Height>MaxDimension||palette.Length>256)
            throw new ArgumentException($"Import preview supports dimensions 1..{MaxDimension} and at most 256 existing palette entries.");
        if(options.Alpha==PngAlphaPolicy.Threshold&&options.AlphaThreshold==0)throw new ArgumentException("Alpha threshold must be 1..255.",nameof(options));
        if(source.Indices!=null&&(source.Palette==null||source.Indices.Length!=bitmap.Width*bitmap.Height))throw new ArgumentException("Indexed source needs one index per pixel and its PNG palette.",nameof(source));
        // The transparent entry cannot represent opaque pixels, even if its RGB happens to match.
        var colors=new Dictionary<uint,(byte Index,int Count)>();uint[] fixedPalette=palette.ToArray();
        for(int i=0;i<fixedPalette.Length;i++)
        {
            if(i==transparentIndex)continue;uint rgb=fixedPalette[i]&0xffffff;
            if(colors.TryGetValue(rgb,out var match))colors[rgb]=(match.Index,match.Count+1);
            else colors.Add(rgb,((byte)i,1));
        }
        var nearestCache=new Dictionary<uint,(byte Index,double Error)>();
        (byte Index,double Error)? Nearest(uint rgb)
        {
            if(nearestCache.TryGetValue(rgb,out var cached))return cached;
            int best=-1;long bestDistance=long.MaxValue;int r=(int)(rgb>>16)&255,g=(int)(rgb>>8)&255,b=(int)rgb&255;
            for(int i=0;i<fixedPalette.Length;i++)
            {
                if(i==transparentIndex)continue;uint c=fixedPalette[i];
                int dr=r-(int)((c>>16)&255),dg=g-(int)((c>>8)&255),db=b-(int)(c&255);long d=dr*dr+dg*dg+db*db;
                if(d<bestDistance){bestDistance=d;best=i;}
            }
            if(best<0)return null;
            var result=((byte)best,Math.Sqrt(bestDistance));nearestCache[rgb]=result;return result;
        }
        var rgba=bitmap.Pixels;var indices=new byte[bitmap.Width*bitmap.Height];var converted=new byte[rgba.Length];
        int exact=0,preserved=0,approximate=0,transparent=0,partial=0,thresholdOpaque=0,thresholdTransparent=0,unmatched=0,duplicate=0;double maxError=0,totalError=0;
        void Reject(int at,int i){indices[i]=transparentIndex;converted[at]=255;converted[at+1]=0;converted[at+2]=255;converted[at+3]=255;}
        for(int i=0;i<indices.Length;i++)
        {
            if((i&255)==0)cancellation.ThrowIfCancellationRequested();int at=i*4;byte alpha=rgba[at+3];
            if(alpha==0){indices[i]=transparentIndex;transparent++;continue;}
            if(alpha!=255)
            {
                if(options.Alpha==PngAlphaPolicy.Refuse){Reject(at,i);partial++;continue;}
                if(alpha<options.AlphaThreshold){indices[i]=transparentIndex;transparent++;thresholdTransparent++;continue;}
                thresholdOpaque++;
            }
            uint rgb=(uint)(rgba[at]<<16|rgba[at+1]<<8|rgba[at+2]);
            // Exact index semantics: an indexed PNG whose palette entry equals the project entry at the same index keeps that index,
            // so duplicate colors stay distinct exactly as authored.
            if(source.Indices is {} sourceIndices)
            {
                byte p=sourceIndices[i];
                if(p!=transparentIndex&&p<fixedPalette.Length&&p<source.Palette!.Length&&(fixedPalette[p]&0xffffff)==(source.Palette[p]&0xffffff)&&(source.Palette[p]&0xffffff)==rgb)
                {indices[i]=p;rgba.Slice(at,3).CopyTo(converted.AsSpan(at,3));converted[at+3]=255;exact++;preserved++;continue;}
            }
            if(colors.TryGetValue(rgb,out var match))
            {
                indices[i]=match.Index;rgba.Slice(at,3).CopyTo(converted.AsSpan(at,3));converted[at+3]=255;exact++;if(match.Count>1)duplicate++;
            }
            else if(options.Color==PngColorMatch.Nearest&&Nearest(rgb) is {} near)
            {
                indices[i]=near.Index;uint c=fixedPalette[near.Index];converted[at]=(byte)(c>>16);converted[at+1]=(byte)(c>>8);converted[at+2]=(byte)c;converted[at+3]=255;
                approximate++;totalError+=near.Error;if(near.Error>maxError)maxError=near.Error;
            }
            else{Reject(at,i);unmatched++;}
        }
        return new(indices,new(bitmap.Width,bitmap.Height,converted),options,transparentIndex,exact,preserved,approximate,maxError,totalError,transparent,partial,thresholdOpaque,thresholdTransparent,unmatched,duplicate);
    }
}
