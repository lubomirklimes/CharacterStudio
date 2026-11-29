using System.Security.Cryptography;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

public class MouthTests
{
    [Fact] public void RawRecordRetainsSignedOffsetsAndUnknownWords()
    {
        byte[] b=[2,1,0x34,0x12,7,8,0xff,0xff,2,0,3,0,4,0];
        var r=Assert.Single(MouthOverlayRecords.Read(b));Assert.Equal(2,r.Type);Assert.Equal(0x1234,r.Image);Assert.Equal(-1,r.X);
        Assert.Equal(0x08071234u,r.ImageIndex);// F1: +2…+5 are one u32
        Assert.Equal(3,r.UnknownX);Assert.Equal(4,r.UnknownY);
        Assert.Throws<AcsFormatException>(()=>MouthOverlayRecords.Read(b.AsSpan(0,13)));Assert.Empty(MouthOverlayRecords.Read([]));
    }
    [Fact] public void ColorKeyOverlayClipsAndDoesNotMutateBodyOrOverlay()
    {
        var body=new RgbaBitmap(2,1,new byte[]{1,2,3,255,4,5,6,255});
        var overlay=new RgbaBitmap(2,1,new byte[]{99,88,77,0,10,20,30,255});
        Assert.Equal(new byte[]{1,2,3,255,10,20,30,255},MouthCompositor.Compose(body,overlay,0,0,false).ToArray());
        Assert.Equal(new byte[]{10,20,30,255,4,5,6,255},MouthCompositor.Compose(body,overlay,-1,0,false).ToArray());
        Assert.Equal(new byte[]{0,0,0,0,10,20,30,255},MouthCompositor.Compose(body,overlay,0,0,true).ToArray());
        Assert.Equal(new byte[]{1,2,3,255,4,5,6,255},body.ToArray());Assert.Equal(0,overlay.ToArray()[3]);
    }
    [Fact] public void ExplicitTimestampedVisemesCatchUpClearAndSeekDeterministically()
    {
        var t=new VisemeTimeline();t.Load([new(10,MouthShape.Closed),new(20,MouthShape.Wide1),new(20,MouthShape.Wide4),new(30,null)]);
        Assert.Null(t.At(9));Assert.Equal(MouthShape.Closed,t.At(10));Assert.Equal(MouthShape.Wide4,t.At(29));Assert.Null(t.At(30));
        Assert.True(t.IsFinished(30));Assert.Equal(MouthShape.Closed,t.At(15));t.Clear();Assert.False(t.HasCues);
    }
    [Fact] public void InvalidAndExcessiveVisemeEventsAreRejected()
    {
        var t=new VisemeTimeline();Assert.Throws<ArgumentException>(()=>t.Load([new(2,MouthShape.Closed),new(1,null)]));
        Assert.Throws<ArgumentException>(()=>t.Load([new(double.NaN,null)]));Assert.Throws<ArgumentException>(()=>t.Load([new(0,(MouthShape)9)]));
        Assert.Throws<ArgumentException>(()=>t.Load(Enumerable.Range(0,4097).Select(i=>new VisemeCue(i,null))));
        Assert.Throws<ArgumentOutOfRangeException>(()=>t.At(-1));
    }
    [Theory] [InlineData(0,0)] [InlineData(21,0)] [InlineData(12,1)] [InlineData(1,2)] [InlineData(4,3)] [InlineData(2,4)] [InlineData(9,5)] [InlineData(10,6)]
    public void Sapi5MappingUsesEstablishedSourceMouthTypes(int viseme,int shape)
    {Assert.Equal((MouthShape)shape,VisemeTimeline.FromSapi5Viseme(viseme));Assert.Throws<ArgumentOutOfRangeException>(()=>VisemeTimeline.FromSapi5Viseme(22));}
    [CorpusFact] public void ActualSingleLayerMouthsRenderAllShapesWithoutChangingRawFrames()
    {
        string root=Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        foreach(string file in new[]{"Best/Genie.acs","Best/Merlin.acs","Best/G-Shrek Update.acs","Characters/Santa.acs"})
        {
            var doc=AcsDocument.Open(Path.Combine(root,file));int a=Array.FindIndex(doc.Character.Animations,x=>x.Name.Equals("RestPose",StringComparison.OrdinalIgnoreCase));
            var before=doc.DecodeAnimation(a).Frames[0].ToArray();var hashes=new HashSet<string>();
            foreach(var shape in Enum.GetValues<MouthShape>())
            {var result=doc.DecodeMouthFrame(a,0,shape);Assert.Equal(doc.Character.Width,result.Bitmap.Width);hashes.Add(Convert.ToHexString(SHA256.HashData(result.Bitmap.ToArray())));}
            Assert.True(hashes.Count>1);Assert.Equal(before,doc.DecodeAnimation(a).Frames[0].ToArray());
        }
    }
    [CorpusFact] public void UnsupportedFlagsDuplicateRecordsAndBadAssetsDoNotMutateSourceFiles()
    {
        var doc=AcsDocument.Open(Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!,"Best","Genie.acs"));
        int a=Array.FindIndex(doc.Character.Animations,x=>x.Name=="RestPose");var frame=doc.Character.Animations[a].Frames[0];byte[] raw=frame.MouthOverlayBytes.ToArray();
        raw[5]=1;doc.Character.Animations[a].Frames[0]=frame with{MouthOverlayBytes=raw};
        Assert.Throws<NotSupportedException>(()=>doc.DecodeMouthFrame(a,0,MouthShape.Closed));
        raw[5]=0;raw[2]=raw[3]=255;Assert.Throws<AcsFormatException>(()=>doc.DecodeMouthFrame(a,0,MouthShape.Closed));
        // Gate L: multi-layer frames compose in native order (layer 0 in front) instead of being refused.
        doc.Character.Animations[a].Frames[0]=frame with{Layers=[frame.Layers[0],frame.Layers[0]]};
        Assert.Equal(doc.Character.Width,doc.DecodeMouthFrame(a,0,MouthShape.Closed).Bitmap.Width);
        doc.Character.Animations[a].Frames[0]=frame with{Layers=[]};
        Assert.Throws<NotSupportedException>(()=>doc.DecodeMouthFrame(a,0,MouthShape.Closed));
    }
}
