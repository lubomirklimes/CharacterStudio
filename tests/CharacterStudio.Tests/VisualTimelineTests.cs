using System.Text.Json;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

public sealed class VisualTimelineTests
{
    static ProjectDocument Graph()
    {
        var p=ProjectDocument.CreateAuthored(4,4,[0u,0xffffffu],0);
        p.Model.Animations[0].Frames=[new(){DurationTicks=1,ExitFrame=3,Branches=[50u<<16|2u]},new(){DurationTicks=2,ExitFrame=-2},new(){DurationTicks=3,ExitFrame=0},new(){DurationTicks=4,ExitFrame=-1}];
        return p;
    }
    static byte[] Bytes(ProjectDocument p)=>JsonSerializer.SerializeToUtf8Bytes(p.Model,ProjectStore.Json);
    [Fact] public void NoncontiguousMoveRemapsEveryExplicitTargetAndRestoresIdentity()
    {
        var p=Graph();var h=new ProjectEditHistory(p.Model);var original=p.Model.Animations[0].Frames.ToArray();var before=Bytes(p);
        Assert.True(p.MoveFrames(h,0,[3,1,1],0,new(0,3){Frames=[1,3]}));var f=p.Model.Animations[0].Frames;
        Assert.Equal(new[]{original[1],original[3],original[0],original[2]},f);
        Assert.Equal(1,f[2].ExitFrame);Assert.Equal(50u<<16|3u,f[2].Branches[0]);Assert.Equal(2,f[3].ExitFrame);
        var undo=h.Undo()!;Assert.Equal(new[]{1,3},undo.BeforeSelection!.Frames);Assert.Equal(new[]{0,1},undo.AfterSelection!.Frames);Assert.Equal(before,Bytes(p));
        h.Redo();Assert.Same(original[1],p.Model.Animations[0].Frames[0]);p.Validate();
    }
    [Fact] public void GroupDuplicateAndDeleteAreAtomicWithSafeReferences()
    {
        var p=Graph();var h=new ProjectEditHistory(p.Model);string image=p.AddBlankImage(h,2,2);
        ProjectLayerEditing.Add(p.Model,h,0,0,image,-3,4);p.Model.Animations[0].Frames[0].MouthRecords=new byte[14];p.Model.Animations[0].Frames[0].SoundSentinel=-2;
        h=new(p.Model);var before=Bytes(p);
        p.DuplicateFrames(h,0,[0,2]);var frames=p.Model.Animations[0].Frames;
        Assert.Equal(6,frames.Count);Assert.NotSame(frames[0],frames[3]);Assert.Equal(5,frames[3].ExitFrame);Assert.Equal(0,frames[4].ExitFrame);
        Assert.Equal(-2,frames[3].SoundSentinel);Assert.Equal(frames[0].MouthRecords,frames[3].MouthRecords);Assert.NotSame(frames[0].MouthRecords,frames[3].MouthRecords);
        Assert.Equal(-3,frames[3].Layers[0].X);Assert.NotSame(frames[0].Layers[0],frames[3].Layers[0]);Assert.Equal(image,frames[3].Layers[0].ImageId);
        Assert.Equal(frames[0].Branches,frames[3].Branches);Assert.Single(new[]{h.Undo()});Assert.Equal(before,Bytes(p));
        Assert.Throws<InvalidOperationException>(()=>p.DeleteFrames(h,0,[2,3]));Assert.Equal(before,Bytes(p));
        p.DeleteFrames(h,0,[0,2,3]);Assert.Single(p.Model.Animations[0].Frames);Assert.Same(frames[1],p.Model.Animations[0].Frames[0]);
        h.Undo();Assert.Equal(before,Bytes(p));
        Assert.Throws<InvalidOperationException>(()=>p.DeleteFrames(h,0,[0,1,2,3]));
    }
    [Fact] public void BatchDurationLimitsNoopsAndSingleUndo()
    {
        var p=Graph();var h=new ProjectEditHistory(p.Model);var before=Bytes(p);
        Assert.Throws<ArgumentOutOfRangeException>(()=>h.SetDurations(0,[0,2],65536));Assert.False(h.IsDirty);
        Assert.True(h.SetDurations(0,[2,0,0],0));Assert.Equal(1,h.RetainedCount);Assert.Equal((ushort)0,p.Model.Animations[0].Frames[2].DurationTicks);
        Assert.False(h.SetDurations(0,[0,2],0));Assert.Equal(1,h.RetainedCount);h.Undo();Assert.Equal(before,Bytes(p));h.Redo();
        Assert.Equal((ushort)2,p.Model.Animations[0].Frames[1].DurationTicks);
    }
    [Fact] public void BatchSaveReopenAndCompileKeepFrameSemanticsAndMedia()
    {
        string root=Path.Combine(Path.GetTempPath(),"agentstudio-visual-timeline-"+Guid.NewGuid().ToString("N"));
        try
        {
            var p=Graph();var h=new ProjectEditHistory(p.Model);string image=p.AddBlankImage(h,2,2);
            ProjectLayerEditing.Add(p.Model,h,0,0,image,-2,3);p.MoveFrames(h,0,[0,2],4);p.DuplicateFrames(h,0,[2,3]);h.SetDurations(0,[2,3],65535);
            p.Save(root);var reopened=ProjectDocument.Open(root);Assert.Equal(Bytes(p),Bytes(reopened));
            string acs=Path.Combine(root,"edited.acs");AcsCompiler.Compile(reopened,acs);var compiled=AcsDocument.Open(acs);
            Assert.Equal(reopened.Model.Animations[0].Frames.Count,compiled.Character.Animations[0].Frames.Length);
            Assert.Equal(reopened.Model.Animations[0].Frames.Select(f=>f.ExitFrame),compiled.Character.Animations[0].Frames.Select(f=>f.ExitFrame));
            Assert.Equal(reopened.DecodeAnimation(0).Frames.Count,compiled.DecodeAnimation(0).Frames.Count);
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
