using System.Buffers.Binary;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

public sealed class AuxiliaryImageRegionTests
{
    static uint U(byte[] data,int at)=>BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));
    static int I(byte[] data,int at)=>BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at));
    static void Put(byte[] data,int at,uint value)=>BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(at),value);
    static byte[] Padded(int width,int height,byte key,Func<int,int,bool> opaque)
    {
        int stride=(width+3)&~3;var indices=Enumerable.Repeat((byte)0xe7,stride*height).ToArray();
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)indices[(height-y-1)*stride+x]=opaque(x,y)?(byte)(key==255?0:key+1):key;
        return indices;
    }
    static byte[] Pack(byte[] expanded)
    {
        byte[] compressed=AcsImageEncoder.Encode(expanded),suffix=new byte[8+compressed.Length];
        Put(suffix,0,(uint)compressed.Length);Put(suffix,4,(uint)expanded.Length);compressed.CopyTo(suffix,8);return suffix;
    }
    static byte[] Region(params (int Left,int Top,int Right,int Bottom)[] rectangles)
    {
        byte[] data=new byte[32+rectangles.Length*16];Put(data,0,32);Put(data,4,1);Put(data,8,(uint)rectangles.Length);Put(data,12,(uint)(rectangles.Length*16));
        if(rectangles.Length>0)
        {
            Put(data,16,(uint)rectangles.Min(r=>r.Left));Put(data,20,(uint)rectangles.Min(r=>r.Top));
            Put(data,24,(uint)rectangles.Max(r=>r.Right));Put(data,28,(uint)rectangles.Max(r=>r.Bottom));
        }
        for(int i=0;i<rectangles.Length;i++)
        {
            var r=rectangles[i];int at=32+i*16;Put(data,at,(uint)r.Left);Put(data,at+4,(uint)r.Top);Put(data,at+8,(uint)r.Right);Put(data,at+12,(uint)r.Bottom);
        }
        return data;
    }
    // Rasterize rectangles independently of the encoder's scanline/band algorithm.
    static void CoverageEquals(byte[] decoded,byte[] indices,int width,int height,byte key)
    {
        Assert.Equal(32u,U(decoded,0));Assert.Equal(1u,U(decoded,4));Assert.Equal(32L+16L*U(decoded,8),decoded.LongLength);
        var covered=new bool[width*height];
        for(int at=32;at<decoded.Length;at+=16)
        {
            int left=I(decoded,at),top=I(decoded,at+4),right=I(decoded,at+8),bottom=I(decoded,at+12);
            Assert.InRange(left,0,width-1);Assert.InRange(top,0,height-1);Assert.InRange(right,left+1,width);Assert.InRange(bottom,top+1,height);
            for(int y=top;y<bottom;y++)for(int x=left;x<right;x++){Assert.False(covered[y*width+x]);covered[y*width+x]=true;}
        }
        int stride=(width+3)&~3;
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)Assert.Equal(indices[(height-y-1)*stride+x]!=key,covered[y*width+x]);
    }
    static void Bad(Action action)=>Assert.Equal("image-region",Assert.Throws<AcsFormatException>(action).Code);

    [Theory][InlineData(1,1,0)][InlineData(3,5,7)][InlineData(17,9,255)]
    public void TransparentAndFullImagesHaveExactBoundsAndMinimalRectangles(int width,int height,byte key)
    {
        foreach(bool opaque in new[]{false,true})
        {
            byte[] indices=Padded(width,height,key,(_,_)=>opaque),before=indices.ToArray();
            byte[] suffix=AuxiliaryImageRegion.Encode(indices,width,height,key),data=AuxiliaryImageRegion.Decode(suffix,width,height);
            Assert.Equal(before,indices);Assert.Equal(opaque?1u:0u,U(data,8));
            Assert.Equal(opaque?width:0,I(data,24));Assert.Equal(opaque?height:0,I(data,28));Assert.Equal(0,I(data,16));Assert.Equal(0,I(data,20));
            CoverageEquals(data,indices,width,height,key);AuxiliaryImageRegion.ValidateSource(suffix,indices,width,height,key);
        }
    }
    [Fact]public void TopDownCoordinatesPaddingAndVerticalBandCoalescingAreExplicit()
    {
        byte[] indices=Padded(3,5,9,(x,y)=>x==0&&y<3||x==2&&y>=3);
        byte[] suffix=AuxiliaryImageRegion.Encode(indices,3,5,9),data=AuxiliaryImageRegion.Decode(suffix,3,5);
        Assert.Equal(Region((0,0,1,3),(2,3,3,5))[16..],data[16..]);
        for(int row=0;row<5;row++)indices[row*4+3]=(byte)(row*17);
        Assert.Equal(suffix,AuxiliaryImageRegion.Encode(indices,3,5,9));CoverageEquals(data,indices,3,5,9);
    }
    [Fact]public void HolesDisjointLacyDenseAndEdgeShapesRoundTripDeterministically()
    {
        Func<int,int,bool>[] shapes=[
            (x,y)=>x==0||y==0||x==16||y==12,
            (x,y)=>x<3&&y<4||x>12&&y>8,
            (x,y)=>(x+y)%2==0,
            (x,y)=>!(x>4&&x<11&&y>3&&y<9),
            (x,y)=>x==16&&y==0||x==0&&y==12,
            (x,y)=>y%3!=0||x%4!=0];
        foreach(var shape in shapes)
        {
            byte[] indices=Padded(17,13,47,shape),suffix=AuxiliaryImageRegion.Encode(indices,17,13,47);
            Assert.Equal(suffix,AuxiliaryImageRegion.Encode(indices,17,13,47));
            CoverageEquals(AuxiliaryImageRegion.Decode(suffix,17,13),indices,17,13,47);
            AuxiliaryImageRegion.ValidateSource(suffix,indices,17,13,47);
        }
    }
    [Fact]public void SeededAsymmetricSilhouettesMatchAnIndependentRasterOracle()
    {
        var random=new Random(713659);
        for(int trial=0;trial<80;trial++)
        {
            int width=random.Next(1,49),height=random.Next(1,37);byte key=(byte)random.Next(256);
            byte[] indices=Padded(width,height,key,(_,_)=>random.Next(100)<trial%101);
            byte[] suffix=AuxiliaryImageRegion.Encode(indices,width,height,key);
            CoverageEquals(AuxiliaryImageRegion.Decode(suffix,width,height),indices,width,height,key);
            AuxiliaryImageRegion.ValidateSource(suffix,indices,width,height,key);
        }
    }
    [Fact]public void SourceCoverageMismatchIsRejectedWithoutMutatingProvenance()
    {
        byte[] indices=Padded(5,3,17,(x,y)=>x==2&&y==1),suffix=AuxiliaryImageRegion.Encode(indices,5,3,17),before=suffix.ToArray();
        byte[] changed=indices.ToArray();changed[0]=18;
        Bad(()=>AuxiliaryImageRegion.ValidateSource(suffix,changed,5,3,17));Assert.Equal(before,suffix);
        Bad(()=>AuxiliaryImageRegion.ValidateSource(suffix,indices,5,3,18));
        AuxiliaryImageRegion.ValidateSource(suffix,indices,5,3,17);
    }
    [Fact]public void EveryTruncationAndUnknownEnvelopeOrCompressedTrailerFailsTyped()
    {
        byte[] suffix=AuxiliaryImageRegion.Encode(Padded(7,5,0,(x,y)=>x==y),7,5,0);
        for(int size=0;size<suffix.Length;size++){byte[] truncated=suffix[..size];Bad(()=>AuxiliaryImageRegion.Decode(truncated,7,5));}
        Bad(()=>AuxiliaryImageRegion.Decode([..suffix,0],7,5));
        foreach(uint packed in new[]{0u,1u,uint.MaxValue}){byte[] b=suffix.ToArray();Put(b,0,packed);Bad(()=>AuxiliaryImageRegion.Decode(b,7,5));}
        foreach(uint expanded in new[]{0u,31u,16u*1024*1024+1,uint.MaxValue}){byte[] b=suffix.ToArray();Put(b,4,expanded);Bad(()=>AuxiliaryImageRegion.Decode(b,7,5));}
        byte[] badStream=suffix.ToArray();badStream[^1]=0;Bad(()=>AuxiliaryImageRegion.Decode(badStream,7,5));
        Bad(()=>AuxiliaryImageRegion.Decode(new byte[8],7,5));
    }
    [Fact]public void HeaderCountsBoundsCoordinatesAndUnknownTypeAreValidatedBeforeUse()
    {
        byte[] valid=Region((1,1,3,4));
        foreach(var field in new[]{(0,31u),(4,2u),(8,0u),(8,2u),(8,uint.MaxValue),(8,100001u),(12,16u*1024*1024+1),(16,0u),(20,0u),(24,4u),(28,5u),(32,uint.MaxValue),(36,uint.MaxValue),(40,6u),(44,6u)})
        {
            byte[] b=valid.ToArray();Put(b,field.Item1,field.Item2);byte[] suffix=Pack(b);Bad(()=>AuxiliaryImageRegion.Decode(suffix,5,5));
        }
        foreach(var rectangle in new[]{(0,0,0,1),(0,0,1,0),(-1,0,1,1),(0,-1,1,1),(0,0,6,1),(0,0,1,6)})
            Bad(()=>AuxiliaryImageRegion.Decode(Pack(Region(rectangle)),5,5));
        Bad(()=>AuxiliaryImageRegion.Decode(Pack([..valid,0]),5,5));
    }
    [Fact]public void OverlappingOutOfOrderAndUncoalescedGeometryCannotPassAsDerivedSource()
    {
        byte[] full=Padded(5,5,0,(_,_)=>true);
        (int,int,int,int)[][] invalid=[
            [(0,0,3,2),(2,0,5,2)],
            [(3,0,5,1),(0,0,2,1)],
            [(0,3,2,4),(0,0,2,1)],
            [(0,0,1,1),(1,0,2,1)],
            [(0,0,2,1),(0,1,2,2)]];
        foreach(var rectangles in invalid)
        {
            byte[] suffix=Pack(Region(rectangles));
            Bad(()=>AuxiliaryImageRegion.Decode(suffix,5,5));
            Bad(()=>AuxiliaryImageRegion.ValidateSource(suffix,full,5,5,0));
        }
    }
    [Fact]public void DimensionPixelLengthAndRectangleLimitsRefuseUnboundedWork()
    {
        byte[] suffix=Pack(Region());
        foreach(var dimensions in new[]{(0,1),(1,0),(-1,1),(1,-1),(2049,1),(1,2049),(int.MaxValue,int.MaxValue)})
        {
            Bad(()=>AuxiliaryImageRegion.Decode(suffix,dimensions.Item1,dimensions.Item2));
            Bad(()=>AuxiliaryImageRegion.Encode([],dimensions.Item1,dimensions.Item2,0));
        }
        Bad(()=>AuxiliaryImageRegion.Encode(new byte[7],2,2,0));Bad(()=>AuxiliaryImageRegion.Encode(new byte[9],2,2,0));
        Bad(()=>AuxiliaryImageRegion.ValidateSource(suffix,new byte[7],2,2,0));
        byte[] tooMany=Padded(1024,256,0,(x,y)=>(x+y)%2==0);
        Bad(()=>AuxiliaryImageRegion.Encode(tooMany,1024,256,0));
    }
    [Fact]public void CancelledOperationsStopWithoutChangingInput()
    {
        byte[] indices=Padded(7,9,0,(x,y)=>x<y),suffix=AuxiliaryImageRegion.Encode(indices,7,9,0),before=suffix.ToArray();
        using var cancellation=new CancellationTokenSource();cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(()=>AuxiliaryImageRegion.Encode(indices,7,9,0,cancellation.Token));
        Assert.Throws<OperationCanceledException>(()=>AuxiliaryImageRegion.Decode(suffix,7,9,cancellation.Token));
        Assert.Throws<OperationCanceledException>(()=>AuxiliaryImageRegion.ValidateSource(suffix,indices,7,9,0,cancellation.Token));
        Assert.Equal(before,suffix);CoverageEquals(AuxiliaryImageRegion.Decode(suffix,7,9),indices,7,9,0);
    }
    [CorpusFact]public void OriginalGenieAndMerlinSelectedRegionGeometryIsSourceDerivedAndRebuildable()
    {
        string root=Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        foreach(string name in new[]{"Genie","Merlin"})
        {
            string path=Path.Combine(root,"Best",name+".acs");byte[] source=File.ReadAllBytes(path);var model=AcsReader.Read(source);
            foreach(int index in new[]{0,1,92})
            {
                var block=model.Images[index].Block;byte[] raw=source.AsSpan((int)block.Offset,(int)block.Size).ToArray();
                int width=BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(1)),height=BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(3));
                int size=(int)U(raw,6);byte[] main=raw.AsSpan(10,size).ToArray(),suffix=raw[(10+size)..];
                byte[] indices=raw[5]==1?ImageCompression.Decode(main,((width+3)&~3)*height):main;
                AuxiliaryImageRegion.ValidateSource(suffix,indices,width,height,model.TransparentIndex);
                byte[] decoded=AuxiliaryImageRegion.Decode(suffix,width,height),regenerated=AuxiliaryImageRegion.Decode(AuxiliaryImageRegion.Encode(indices,width,height,model.TransparentIndex),width,height);
                Assert.Equal(decoded[16..],regenerated[16..]);CoverageEquals(regenerated,indices,width,height,model.TransparentIndex);
            }
        }
    }
}
