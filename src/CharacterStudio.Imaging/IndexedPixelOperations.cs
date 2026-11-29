using CharacterRuntime.Acs;
namespace CharacterStudio.Imaging;

/// <summary>A top-left, half-open selection in visible palette-index coordinates.</summary>
public readonly record struct PixelRect(int X,int Y,int Width,int Height)
{
    /// <summary>Build a rectangle including both pixel corners. Coordinates must be bounded image coordinates.</summary>
    public static PixelRect FromCorners(int x0,int y0,int x1,int y1)
    {
        if(x0 is <0 or >=IndexedPixelOperations.MaxDimension||x1 is <0 or >=IndexedPixelOperations.MaxDimension
            ||y0 is <0 or >=IndexedPixelOperations.MaxDimension||y1 is <0 or >=IndexedPixelOperations.MaxDimension)
            throw new ArgumentOutOfRangeException(nameof(x0),"Selection corners must be bounded image coordinates.");
        return new(Math.Min(x0,x1),Math.Min(y0,y1),Math.Abs(x1-x0)+1,Math.Abs(y1-y0)+1);
    }
}

/// <summary>
/// Pure bounded operations on top-down visible 8-bit palette indices. Inputs are never changed;
/// outputs are detached. Palette validity and clipboard ownership belong to the calling session.
/// Each image and clipboard is at most <see cref="MaxDimension"/> samples per side (the authoring limit,
/// equal to ProjectDocument.MaxAuthoringDimension); fill uses one fixed-size integer queue,
/// marks samples on enqueue and visits each sample at most once. Paste overwrites transparent
/// samples too, clipping to the target canvas; it never remaps index zero or any other index.
/// </summary>
public static class IndexedPixelOperations
{
    /// <summary>Largest supported width/height: the project authoring limit (2048). The former 256 limit was an
    /// editor restriction, not an ACS one; buffers are linear in the pixel count (fill uses 4 bytes per sample).</summary>
    public const int MaxDimension=2048;
    public const int MaxPixels=MaxDimension*MaxDimension;

    static void Validate(byte[] pixels,int width,int height,CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if(width is <1 or >MaxDimension||height is <1 or >MaxDimension)
            throw new ArgumentOutOfRangeException(nameof(width),$"Pixel operations support dimensions 1..{MaxDimension}.");
        if(pixels.Length!=width*height)throw new ArgumentException("Supply exactly width × height top-down visible indices.",nameof(pixels));
        cancellation.ThrowIfCancellationRequested();
    }

    static void Point(int width,int height,int x,int y)
    {
        if((uint)x>=(uint)width||(uint)y>=(uint)height)
            throw new ArgumentOutOfRangeException(nameof(x),"Tool coordinates must be inside the image.");
    }

    static void Selection(int width,int height,PixelRect rect)
    {
        if(rect.X<0||rect.Y<0||rect.Width<1||rect.Height<1
            ||(long)rect.X+rect.Width>width||(long)rect.Y+rect.Height>height)
            throw new ArgumentOutOfRangeException(nameof(rect),"Selection must be a nonempty rectangle inside the image.");
    }

    public static byte[] Line(byte[] pixels,int width,int height,int x0,int y0,int x1,int y1,byte index,CancellationToken cancellation=default)
    {
        Validate(pixels,width,height,cancellation);Point(width,height,x0,y0);Point(width,height,x1,y1);
        var result=pixels.ToArray();RasterLine(result,width,x0,y0,x1,y1,index,cancellation);return result;
    }

    static void RasterLine(byte[] result,int width,int x0,int y0,int x1,int y1,byte index,CancellationToken cancellation)
    {
        int dx=Math.Abs(x1-x0),dy=-Math.Abs(y1-y0),sx=x0<x1?1:-1,sy=y0<y1?1:-1,error=dx+dy;
        while(true)
        {
            cancellation.ThrowIfCancellationRequested();result[y0*width+x0]=index;
            if(x0==x1&&y0==y1)return;
            int twice=2*error;
            if(twice>=dy){error+=dy;x0+=sx;}
            if(twice<=dx){error+=dx;y0+=sy;}
        }
    }

    public static byte[] Rectangle(byte[] pixels,int width,int height,int x0,int y0,int x1,int y1,byte index,bool filled,CancellationToken cancellation=default)
    {
        Validate(pixels,width,height,cancellation);Point(width,height,x0,y0);Point(width,height,x1,y1);
        var rect=PixelRect.FromCorners(x0,y0,x1,y1);var result=pixels.ToArray();
        for(int y=rect.Y;y<rect.Y+rect.Height;y++)
        {
            cancellation.ThrowIfCancellationRequested();
            if(filled||y==rect.Y||y==rect.Y+rect.Height-1)result.AsSpan(y*width+rect.X,rect.Width).Fill(index);
            else{result[y*width+rect.X]=index;result[y*width+rect.X+rect.Width-1]=index;}
        }
        return result;
    }

    public static byte[] FloodFill(byte[] pixels,int width,int height,int x,int y,byte index,CancellationToken cancellation=default)
    {
        Validate(pixels,width,height,cancellation);Point(width,height,x,y);var result=pixels.ToArray();
        int start=y*width+x;byte old=result[start];if(old==index)return result;
        var queue=new int[result.Length];int read=0,write=0;queue[write++]=start;result[start]=index;
        void Enqueue(int at)
        {
            if(result[at]!=old)return;
            result[at]=index;queue[write++]=at;
        }
        while(read<write)
        {
            cancellation.ThrowIfCancellationRequested();int at=queue[read++],column=at%width;
            if(column>0)Enqueue(at-1);if(column<width-1)Enqueue(at+1);
            if(at>=width)Enqueue(at-width);if(at<result.Length-width)Enqueue(at+width);
        }
        return result;
    }

    public static byte[] Copy(byte[] pixels,int width,int height,PixelRect rect,CancellationToken cancellation=default)
    {
        Validate(pixels,width,height,cancellation);Selection(width,height,rect);var result=new byte[rect.Width*rect.Height];
        for(int y=0;y<rect.Height;y++)
        {cancellation.ThrowIfCancellationRequested();pixels.AsSpan((rect.Y+y)*width+rect.X,rect.Width).CopyTo(result.AsSpan(y*rect.Width));}
        return result;
    }

    public static byte[] Clear(byte[] pixels,int width,int height,PixelRect rect,byte index,CancellationToken cancellation=default)
    {
        Validate(pixels,width,height,cancellation);Selection(width,height,rect);var result=pixels.ToArray();
        for(int y=rect.Y;y<rect.Y+rect.Height;y++)
        {cancellation.ThrowIfCancellationRequested();result.AsSpan(y*width+rect.X,rect.Width).Fill(index);}
        return result;
    }

    public static byte[] Paste(byte[] pixels,int width,int height,byte[] clip,int clipWidth,int clipHeight,int x,int y,CancellationToken cancellation=default)
    {
        Validate(pixels,width,height,cancellation);Validate(clip,clipWidth,clipHeight,cancellation);var result=pixels.ToArray();
        // Long arithmetic means even untrusted int.MinValue/int.MaxValue destinations clip safely.
        long left=Math.Max(0L,x),top=Math.Max(0L,y),right=Math.Min(width,(long)x+clipWidth),bottom=Math.Min(height,(long)y+clipHeight);
        if(right<=left||bottom<=top)return result;
        int count=(int)(right-left),sourceX=(int)(left-x);
        for(int row=(int)top;row<bottom;row++)
        {
            cancellation.ThrowIfCancellationRequested();int sourceY=(int)((long)row-y);
            clip.AsSpan(sourceY*clipWidth+sourceX,count).CopyTo(result.AsSpan(row*width+(int)left,count));
        }
        return result;
    }
}
