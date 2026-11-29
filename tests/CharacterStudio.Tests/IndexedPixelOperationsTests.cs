using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.Tests;

public sealed class IndexedPixelOperationsTests
{
    [Theory]
    [InlineData(0,0,6,4)] [InlineData(6,4,0,0)] [InlineData(0,4,6,0)]
    [InlineData(3,0,3,4)] [InlineData(0,2,6,2)] [InlineData(6,0,0,4)]
    public void LinesIncludeEndpointsAreConnectedAndDoNotChangeInput(int x0,int y0,int x1,int y1)
    {
        var source=Enumerable.Repeat((byte)7,35).ToArray();
        var result=IndexedPixelOperations.Line(source,7,5,x0,y0,x1,y1,0);
        Assert.All(source,v=>Assert.Equal(7,v));Assert.NotSame(source,result);
        Assert.Equal(0,result[y0*7+x0]);Assert.Equal(0,result[y1*7+x1]);
        Assert.Equal(Math.Max(Math.Abs(x1-x0),Math.Abs(y1-y0))+1,result.Count(v=>v==0));
        var points=Enumerable.Range(0,result.Length).Where(i=>result[i]==0).ToArray();
        foreach(int at in points)if(points.Length>1)
            Assert.Contains(points,other=>other!=at&&Math.Abs(other%7-at%7)<=1&&Math.Abs(other/7-at/7)<=1);
    }

    [Fact]public void RepeatedInterpolatedSegmentsMatchWholeHorizontalStroke()
    {
        byte[] original=new byte[17];var segments=original;
        foreach(var (a,b) in new[]{(0,7),(7,13),(13,16)})segments=IndexedPixelOperations.Line(segments,17,1,a,0,b,0,4);
        Assert.Equal(IndexedPixelOperations.Line(original,17,1,0,0,16,0,4),segments);
        Assert.All(segments,v=>Assert.Equal(4,v));
    }

    [Fact]public void RectanglesUseInclusiveCornersAndPreserveOutside()
    {
        var source=Enumerable.Repeat((byte)9,35).ToArray();
        var outline=IndexedPixelOperations.Rectangle(source,7,5,5,3,1,1,0,false);
        var filled=IndexedPixelOperations.Rectangle(source,7,5,1,1,5,3,0,true);
        Assert.Equal(12,outline.Count(v=>v==0));Assert.Equal(15,filled.Count(v=>v==0));
        Assert.Equal(9,outline[2*7+3]);Assert.Equal(0,filled[2*7+3]);
        for(int y=0;y<5;y++)for(int x=0;x<7;x++)if(x<1||x>5||y<1||y>3)
        {Assert.Equal(9,outline[y*7+x]);Assert.Equal(9,filled[y*7+x]);}
        Assert.Equal(new PixelRect(1,1,5,3),PixelRect.FromCorners(5,3,1,1));
    }

    [Theory][InlineData(false)][InlineData(true)]
    public void SinglePixelAndThinRectangleAreValid(bool filled)
    {
        Assert.Equal(new byte[]{0},IndexedPixelOperations.Rectangle([7],1,1,0,0,0,0,0,filled));
        Assert.Equal(new byte[]{4,4,4},IndexedPixelOperations.Rectangle([0,0,0],1,3,0,2,0,0,4,filled));
    }

    [Fact]public void FillIsFourConnectedAndRespectsHolesAndTransparentIndex()
    {
        byte[] source=[7,7,7,7,7, 7,0,0,0,7, 7,0,7,0,7, 7,0,0,0,7, 7,7,7,7,7];
        var result=IndexedPixelOperations.FloodFill(source,5,5,1,1,3);
        Assert.Equal(8,result.Count(v=>v==3));Assert.Equal(7,result[12]);Assert.Equal(7,result[0]);
        Assert.Equal(source,IndexedPixelOperations.FloodFill(source,5,5,1,1,0));
        Assert.Equal(new byte[]{3,7,7,0},IndexedPixelOperations.FloodFill([0,7,7,0],2,2,0,0,3));
        Assert.Equal(new byte[]{0},IndexedPixelOperations.FloodFill([7],1,1,0,0,0));
    }

    [Fact]public void DenseFillVisitsEntireMaximumCanvasOnceAndIsDetached()
    {
        var source=new byte[256*256];var result=IndexedPixelOperations.FloodFill(source,256,256,255,255,255);
        Assert.All(result,v=>Assert.Equal(255,v));Assert.All(source,v=>Assert.Equal(0,v));
    }

    [Fact]public void CopyCutAndClippedPastePreserveZeroAndTransparentSamplesExactly()
    {
        byte[] source=[0,1,2,3,4, 5,7,0,8,9, 10,11,12,13,14];
        var rect=new PixelRect(1,0,3,2);var clip=IndexedPixelOperations.Copy(source,5,3,rect);
        Assert.Equal(new byte[]{1,2,3,7,0,8},clip);
        var cut=IndexedPixelOperations.Clear(source,5,3,rect,7);
        Assert.Equal(new byte[]{0,7,7,7,4,5,7,7,7,9,10,11,12,13,14},cut);
        var pasted=IndexedPixelOperations.Paste(source,5,3,clip,3,2,-1,1);
        Assert.Equal(new byte[]{0,1,2,3,4,2,3,0,8,9,0,8,12,13,14},pasted);
        Assert.Equal(new byte[]{0,1,2,3,4,5,7,0,8,9,10,11,12,13,1},IndexedPixelOperations.Paste(source,5,3,clip,3,2,4,2));
        Assert.Equal(source,IndexedPixelOperations.Paste(source,5,3,clip,3,2,int.MaxValue,int.MinValue));
        Assert.Equal(source,IndexedPixelOperations.Paste(source,5,3,clip,3,2,-3,-2));
        clip[0]=99;Assert.Equal(1,source[1]);
    }

    [Fact]public void OverlappingMoveCopiesBeforeClearingAndClipsConsistently()
    {
        byte[] source=[1,2,3,4,5];var rect=new PixelRect(0,0,3,1);
        var clip=IndexedPixelOperations.Copy(source,5,1,rect);
        var cleared=IndexedPixelOperations.Clear(source,5,1,rect,7);
        Assert.Equal(new byte[]{7,1,2,3,5},IndexedPixelOperations.Paste(cleared,5,1,clip,3,1,1,0));
        Assert.Equal(source,IndexedPixelOperations.Paste(cleared,5,1,clip,3,1,0,0));
    }

    [Fact]public void RejectsInvalidDimensionsBuffersEndpointsAndSelectionsBeforeWork()
    {
        Assert.Throws<ArgumentOutOfRangeException>(()=>IndexedPixelOperations.FloodFill([],2049,1,0,0,1));
        Assert.Throws<ArgumentOutOfRangeException>(()=>IndexedPixelOperations.FloodFill([],0,1,0,0,1));
        Assert.Throws<ArgumentException>(()=>IndexedPixelOperations.Line([0],2,1,0,0,0,0,1));
        Assert.Throws<ArgumentOutOfRangeException>(()=>IndexedPixelOperations.Line([0],1,1,-1,0,0,0,1));
        Assert.Throws<ArgumentOutOfRangeException>(()=>IndexedPixelOperations.Rectangle([0],1,1,0,0,1,0,1,true));
        foreach(var rect in new[]{new PixelRect(0,0,0,1),new PixelRect(-1,0,1,1),new PixelRect(0,0,int.MaxValue,1),new PixelRect(1,0,1,1)})
            Assert.Throws<ArgumentOutOfRangeException>(()=>IndexedPixelOperations.Copy([0],1,1,rect));
        Assert.Throws<ArgumentException>(()=>IndexedPixelOperations.Paste([0],1,1,[0],2,1,0,0));
        Assert.Throws<ArgumentOutOfRangeException>(()=>IndexedPixelOperations.Paste([0],1,1,[0],int.MaxValue,1,0,0));
    }

    [Fact]public void CancellationLeavesInputsUnchanged()
    {
        using var cancellation=new CancellationTokenSource();cancellation.Cancel();var token=cancellation.Token;byte[] source=[1,2,3,4];
        Assert.Throws<OperationCanceledException>(()=>IndexedPixelOperations.Line(source,2,2,0,0,1,1,7,token));
        Assert.Throws<OperationCanceledException>(()=>IndexedPixelOperations.Rectangle(source,2,2,0,0,1,1,7,true,token));
        Assert.Throws<OperationCanceledException>(()=>IndexedPixelOperations.FloodFill(source,2,2,0,0,7,token));
        Assert.Throws<OperationCanceledException>(()=>IndexedPixelOperations.Copy(source,2,2,new(0,0,1,1),token));
        Assert.Throws<OperationCanceledException>(()=>IndexedPixelOperations.Clear(source,2,2,new(0,0,1,1),7,token));
        Assert.Throws<OperationCanceledException>(()=>IndexedPixelOperations.Paste(source,2,2,[7],1,1,0,0,token));
        Assert.Equal(new byte[]{1,2,3,4},source);
    }
}
