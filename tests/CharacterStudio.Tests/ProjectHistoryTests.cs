using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;
public class ProjectHistoryTests
{
    static CharacterProject Model()=>new(){Animations=[new(){Frames=[new(){DurationTicks=5,ExitFrame=-2,SoundSentinel=-2,MouthRecords=new byte[14],Branches=[0x00640000]}]}]};
    [Fact] public void ExactUndoRedoNoopAndDivergenceRespectSaveCheckpoint()
    {
        var m=Model();var f=m.Animations[0].Frames[0];var h=new ProjectEditHistory(m);
        Assert.False(h.SetDuration(0,0,5));Assert.False(h.IsDirty);Assert.False(h.CanUndo);
        h.SetDuration(0,0,0);Assert.True(h.IsDirty);h.Undo();Assert.False(h.IsDirty);Assert.Equal(5,f.DurationTicks);
        h.Redo();h.MarkSaved();Assert.False(h.IsDirty);h.SetDuration(0,0,65535);h.Undo();Assert.False(h.IsDirty);
        h.Undo();Assert.True(h.IsDirty);h.SetDuration(0,0,6);Assert.False(h.CanRedo);Assert.True(h.IsDirty);
        Assert.Equal(-2,f.ExitFrame);Assert.Equal(-2,f.SoundSentinel);Assert.Equal(0x00640000u,f.Branches[0]);Assert.Equal(14,f.MouthRecords.Length);
    }
    [Fact] public void HistoryBudgetAndInvalidEditsDoNotCorruptState()
    {
        var m=Model();var h=new ProjectEditHistory(m,2);
        Assert.Throws<ArgumentOutOfRangeException>(()=>h.SetDuration(0,0,-1));Assert.Throws<ArgumentOutOfRangeException>(()=>h.SetDuration(0,0,65536));Assert.False(h.IsDirty);
        h.SetDuration(0,0,6);h.SetDuration(0,0,7);h.SetDuration(0,0,8);Assert.Equal(2,h.RetainedCount);
        h.Undo();h.Undo();Assert.Null(h.Undo());Assert.Equal(6,m.Animations[0].Frames[0].DurationTicks);Assert.True(h.IsDirty);
    }
    [Fact] public void ReplacedFrameIdentityCannotReceiveOldUndo()
    {
        var m=Model();var h=new ProjectEditHistory(m);h.SetDuration(0,0,7);m.Animations[0].Frames[0]=new(){DurationTicks=7};
        Assert.Throws<InvalidOperationException>(()=>h.Undo());Assert.True(h.CanUndo);
    }
    [Fact] public void GenericMutationPreservesDescriptionNoopDivergenceAndSaveCheckpoint()
    {
        var m=Model();var h=new ProjectEditHistory(m);var meta=m.Metadata;ushort before=meta.Width;
        Assert.False(h.ApplyMutation(-1,-1,"No change",()=>{},()=>{}));Assert.False(h.CanUndo);
        Assert.True(h.ApplyMutation(-1,-1,"Canvas width",()=>meta.Width=20,()=>meta.Width=before));h.MarkSaved();
        var edit=h.Undo();Assert.Equal("Canvas width",edit!.Description);Assert.True(h.IsDirty);h.Redo();Assert.False(h.IsDirty);
        h.Undo();h.SetDuration(0,0,8);Assert.False(h.CanRedo);Assert.True(h.IsDirty);
    }
    [Fact] public void UnexpectedUnrelatedMutationRefusesUndoAndFurtherEdits()
    {
        var m=Model();var h=new ProjectEditHistory(m);h.SetDuration(0,0,8);m.Metadata.Width=99;
        Assert.Throws<InvalidOperationException>(()=>h.Undo());Assert.Throws<InvalidOperationException>(()=>h.SetDuration(0,0,9));Assert.Throws<InvalidOperationException>(()=>h.MarkSaved());
        Assert.Equal(8,m.Animations[0].Frames[0].DurationTicks);Assert.True(h.CanUndo);
    }
    [Fact] public void FailedMutationRollsBackWithoutDiscardingRedoOrAdvancingRevision()
    {
        var m=Model();var h=new ProjectEditHistory(m);h.SetDuration(0,0,8);h.Undo();long revision=h.Revision;
        Assert.Throws<ArgumentException>(()=>h.ApplyMutation(-1,-1,"Fail",()=>{m.Metadata.Width=9;throw new ArgumentException("injected");},()=>m.Metadata.Width=0));
        Assert.Equal(0,m.Metadata.Width);Assert.Equal(revision,h.Revision);Assert.True(h.CanRedo);Assert.False(h.IsDirty);h.Redo();Assert.Equal(8,m.Animations[0].Frames[0].DurationTicks);
    }
    [Fact] public void BrokenUndoDoesNotAdvanceHistoryAndReappliesBeforeState()
    {
        var m=Model();var h=new ProjectEditHistory(m);h.ApplyMutation(-1,-1,"Bad undo",()=>m.Metadata.Width=20,()=>m.Metadata.Width=7);
        long revision=h.Revision;Assert.Throws<InvalidOperationException>(()=>h.Undo());Assert.Equal(20,m.Metadata.Width);Assert.Equal(revision,h.Revision);Assert.True(h.CanUndo);Assert.False(h.CanRedo);
    }
}
