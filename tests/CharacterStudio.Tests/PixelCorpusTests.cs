using System.Security.Cryptography;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;
public class PixelCorpusTests
{
    [CorpusFact] public void EveryAnimationOfBothDemoCharactersComposes()
    {
        string root=Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        foreach(var sample in new[]{(File:"Genie.acs",Animations:76,Frames:967),(File:"Merlin.acs",Animations:73,Frames:945)})
        {
            var doc=AcsDocument.Open(Path.Combine(root,"Best",sample.File));int frames=0;Assert.Equal(sample.Animations,doc.Character.Animations.Length);
            for(int i=0;i<sample.Animations;i++)
            {
                var decoded=doc.DecodeAnimation(i);frames+=decoded.Frames.Count;
                Assert.Equal(doc.Character.Animations[i].Frames.Length,decoded.Frames.Count);Assert.All(decoded.Frames,f=>Assert.Equal(65536,f.ByteLength));
            }
            Assert.Equal(sample.Frames,frames);
        }
    }
    [CorpusFact] public void AdditionalDiverseCharactersDecodeWithoutChangingOriginals()
    {
        string root=Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        foreach(var sample in new[]{(File:Path.Combine("Best","G-Shrek Update.acs"),Animation:"GestureLeft",Frames:12),(File:Path.Combine("Characters","Santa.acs"),Animation:"RestPose",Frames:1)})
        {
            string path=Path.Combine(root,sample.File);byte[] before=SHA256.HashData(System.IO.File.ReadAllBytes(path));var doc=AcsDocument.Open(path);
            var decoded=doc.DecodeAnimation(Array.FindIndex(doc.Character.Animations,a=>a.Name==sample.Animation));Assert.Equal(sample.Frames,decoded.Frames.Count);
            Assert.All(decoded.Frames,f=>Assert.Equal(doc.Character.Width*doc.Character.Height*4,f.ByteLength));
            Assert.Equal(before,SHA256.HashData(System.IO.File.ReadAllBytes(path)));
        }
    }
    // Regression baselines cross-checked with Vivify, not an independent native-renderer oracle.
    [CorpusFact] public void GenieAndMerlinPicturesMatchReferenceCheckedRegressionBaselines()
    {
        string root=Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        foreach(var sample in new[] {
            (File:"Genie.acs",Animation:"Greet",Frame:0,Opaque:4082,Hash:"D46BE2DD299488FA4EC6A94FDEEF39C268E94CED008277569F66049E0478C06B",Bounds:new[]{32,3,98,127}),
            (File:"Genie.acs",Animation:"Greet",Frame:8,Opaque:4462,Hash:"4F784C0E93BC4AF466610CD199D5AD76354942C5EF7DD642E82C4C831ADEC855",Bounds:new[]{23,14,102,127}),
            (File:"Merlin.acs",Animation:"Greet",Frame:0,Opaque:5060,Hash:"0A4D271BC02CDDBD6AA2419BCF54B385925CCB09E75D439D2DB7F7EF6FE17F32",Bounds:new[]{27,5,102,123}),
            (File:"Merlin.acs",Animation:"Greet",Frame:8,Opaque:4223,Hash:"5C3A391A57F842B12040DC019A9BA4CBBE614E244E03101A983020F5A820C981",Bounds:new[]{33,22,116,123}) })
        {
            string path=Path.Combine(root,"Best",sample.File); byte[] before=SHA256.HashData(System.IO.File.ReadAllBytes(path));
            var doc=AcsDocument.Open(path); var anim=doc.DecodeAnimation(Array.FindIndex(doc.Character.Animations,a=>a.Name==sample.Animation));
            var image=anim.Frames[sample.Frame]; var pixels=image.ToArray(); Assert.Equal(128,image.Width);Assert.Equal(128,image.Height);Assert.Equal(65536,pixels.Length);
            Assert.Equal(sample.Hash,Convert.ToHexString(SHA256.HashData(pixels)));
            int opaque=0,minX=128,minY=128,maxX=-1,maxY=-1;
            for(int y=0;y<128;y++)for(int x=0;x<128;x++)if(pixels[(y*128+x)*4+3]!=0){opaque++;minX=Math.Min(minX,x);minY=Math.Min(minY,y);maxX=Math.Max(maxX,x);maxY=Math.Max(maxY,y);}
            Assert.Equal(sample.Opaque,opaque);Assert.Equal(sample.Bounds,new[]{minX,minY,maxX,maxY});
            Assert.Equal(before,SHA256.HashData(System.IO.File.ReadAllBytes(path)));
        }
    }
    [CorpusFact] public void GenieTimingUsesAllOriginalFrameDurations()
    {
        string path=Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!,"Best","Genie.acs");var doc=AcsDocument.Open(path);
        int index=Array.FindIndex(doc.Character.Animations,a=>a.Name=="Greet");var decoded=doc.DecodeAnimation(index);
        Assert.Equal(new[]{80,50,50,100,50,100,100,50,100,100,50,100,100,100,0},decoded.DurationsMs);
        var timeline=new CharacterRuntime.Core.SequentialTimeline(decoded.DurationsMs);Assert.Equal(1131,timeline.TotalMs);timeline.Play(0);
        double elapsed=0;
        for(int i=0;i<decoded.Frames.Count;i++){Assert.Equal(i,timeline.Update(elapsed));elapsed+=Math.Max(1,decoded.DurationsMs[i]);}
        timeline.Update(elapsed);Assert.Equal(CharacterRuntime.Core.PlaybackState.Ended,timeline.State);
    }
    [CorpusFact] public void CancellationAndLimitsAreExplicit()
    {
        string path=Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!,"Best","Genie.acs");var doc=AcsDocument.Open(path);
        Assert.Throws<OperationCanceledException>(()=>doc.DecodeAnimation(0,new CancellationToken(true)));
        var small=AcsDocument.Open(path,new(MaxAnimationBytes:1));Assert.Equal("animation-limit",Assert.Throws<AcsFormatException>(()=>small.DecodeAnimation(0)).Code);
    }
}
