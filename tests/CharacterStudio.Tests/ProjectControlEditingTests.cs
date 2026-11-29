using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

public sealed class ProjectControlEditingTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-control-edit-"+Guid.NewGuid().ToString("N"));
    public ProjectControlEditingTests()=>Directory.CreateDirectory(root);
    public void Dispose()=>Directory.Delete(root,true);
    ProjectDocument Fixture()
    {
        var p=CompilerTests.Authored(Path.Combine(root,"project"));var a=p.Model.Animations[0];
        a.ReturnType=2;a.ReturnName="retained ignored name";
        a.Frames=[new(){DurationTicks=1,ExitFrame=-2},new(){DurationTicks=1,ExitFrame=-2},new(){DurationTicks=1,ExitFrame=-1}];
        p.Model.Animations[1].Frames=[new(){DurationTicks=1,ExitFrame=-1}];
        p.Model.Animations.Add(new(){Name="Next",StoredName="NEXT",ReturnType=2,Frames=[new(){DurationTicks=1,ExitFrame=-1}]});
        return p;
    }
    static string[] Trace(Character character)
    {
        var scheduler=AcsScheduler.Create(character,17);scheduler.Request("Run",0);scheduler.Request("Next",0);scheduler.Update(1000);
        Assert.All(scheduler.Requests,r=>Assert.Equal(RequestStatus.Completed,r.Status));
        return scheduler.DrainEvents().Where(e=>e.Kind=="frame").Select(e=>$"{character.Animations[e.AnimationIndex].Name}:{e.FrameIndex}@{e.TimeMs}").ToArray();
    }
    [Fact] public void EditedControlsReturnAndStateOrderSurviveSaveCompileAndChangeDeterministicTrace()
    {
        var p=Fixture();var m=p.Model;var h=new ProjectEditHistory(m);byte[] image=p.ReadBlob(m.Images[0].Indices),sound=p.ReadSound(0);
        Assert.Equal(new[]{"Run:0@0","Run:1@10","Run:2@20","Next:0@30"},Trace(p.ToPlaybackCharacter()));
        Assert.True(ProjectControlEditing.SetFrameControls(m,h,0,0,"sound",-1,1,[new(2,100)]));
        Assert.True(ProjectControlEditing.SetAnimationReturn(m,h,0,0,"rEtUrN"));
        var input=new List<ProjectState>{new(){Name="Showing",Animations=["nExT","run"]},new(){Name="Hiding",Animations=["Return"]}};
        Assert.True(ProjectControlEditing.SetStates(m,h,input));input[0].Animations.Clear(); // caller list cannot mutate applied state
        Assert.Equal(new[]{"Run:0@0","Run:2@10","Return:0@20","Next:0@30"},Trace(p.ToPlaybackCharacter()));
        Assert.Equal(Trace(p.ToPlaybackCharacter()),Trace(p.ToPlaybackCharacter()));
        string saved=Path.Combine(root,"saved");p.Save(saved);var reloaded=ProjectDocument.Open(saved);
        string output=Path.Combine(root,"edited.acs");AcsCompiler.Compile(reloaded,output);var compiled=AcsReader.ReadFile(output);
        Assert.Equal(Trace(p.ToPlaybackCharacter()),Trace(compiled));
        Assert.Equal((short)1,compiled.Animations[0].Frames[0].ExitFrame);Assert.Equal((short)-2,compiled.Animations[0].Frames[1].ExitFrame);Assert.Equal((short)-1,compiled.Animations[0].Frames[2].ExitFrame);Assert.Equal((short)0,compiled.Animations[0].Frames[0].Sound);
        Assert.Equal(new uint[]{0x00640002},compiled.Animations[0].Frames[0].Branches);
        Assert.Equal((byte)0,compiled.Animations[0].ReturnType);Assert.Equal("rEtUrN",compiled.Animations[0].ReturnName);
        Assert.Equal(new[]{"Showing","Hiding"},compiled.States.Keys);Assert.Equal(new[]{"nExT","run"},compiled.States["Showing"]);
        var catalog=new StateCatalog(compiled.States,compiled.Animations.Select(a=>a.Name));
        Assert.Equal("Next",catalog.Select("showing").AnimationName);
        Assert.Equal(image,reloaded.ReadBlob(reloaded.Model.Images[0].Indices));Assert.Equal(sound,reloaded.ReadSound(0));
        h.MarkSaved();Assert.False(h.IsDirty);h.Undo();Assert.True(h.IsDirty);Assert.Single(m.States);
        h.Undo();Assert.Equal((byte)2,m.Animations[0].ReturnType);Assert.Equal("retained ignored name",m.Animations[0].ReturnName);
        h.Undo();Assert.Empty(m.Animations[0].Frames[0].Branches);Assert.Null(m.Animations[0].Frames[0].SoundId);
        h.Redo();h.Redo();h.Redo();Assert.False(h.IsDirty);
    }
    [Fact] public void ValidationRefusesDanglingOrAmbiguousReferencesAndOverweightBranchesWithoutHistory()
    {
        var p=Fixture();var m=p.Model;var h=new ProjectEditHistory(m);
        void Invalid(string? sound,short sentinel,short exit,params ProjectBranchEdit[] branches)=>Assert.Throws<ArgumentException>(()=>ProjectControlEditing.SetFrameControls(m,h,0,0,sound,sentinel,exit,branches));
        Invalid(null,-1,-3);Invalid(null,-1,3);Invalid("missing",-1,-2);Invalid(null,-3,-2);Invalid("sound",-2,-2);
        Invalid(null,-1,-2,new ProjectBranchEdit(3,10));Invalid(null,-1,-2,new ProjectBranchEdit(1,101));Invalid(null,-1,-2,new ProjectBranchEdit(1,60),new ProjectBranchEdit(2,50));
        Invalid(null,-1,-2,new ProjectBranchEdit(0,0),new ProjectBranchEdit(0,0),new ProjectBranchEdit(0,0),new ProjectBranchEdit(0,0));
        Assert.Throws<ArgumentException>(()=>ProjectControlEditing.SetAnimationReturn(m,h,0,3,""));
        Assert.Throws<ArgumentException>(()=>ProjectControlEditing.SetAnimationReturn(m,h,0,0,"RUN"));
        Assert.Throws<ArgumentException>(()=>ProjectControlEditing.SetAnimationReturn(m,h,0,0,"missing"));
        Assert.Throws<ArgumentException>(()=>ProjectControlEditing.SetStates(m,h,[new(){Name="Showing",Animations=["missing"]}]));
        Assert.Throws<ArgumentException>(()=>ProjectControlEditing.SetStates(m,h,[new(){Name="Showing"},new(){Name="showing"}]));
        Assert.False(h.CanUndo);Assert.False(h.IsDirty);Assert.Equal(0,h.Revision);
        Assert.False(ProjectControlEditing.SetFrameControls(m,h,0,0,null,-1,-2,[]));
        Assert.False(ProjectControlEditing.SetAnimationReturn(m,h,0,2,"retained ignored name"));
        Assert.False(ProjectControlEditing.SetStates(m,h,m.States));Assert.False(h.CanUndo);
        m.Animations.Add(new(){Name="RETURN"});Assert.Throws<ArgumentException>(()=>ProjectControlEditing.SetAnimationReturn(m,h,0,0,"Return"));
    }
    [Theory] [InlineData(-2)] [InlineData(-1)]
    public void NegativeExitAndSoundSemanticsRemainExact(short sentinel)
    {
        var p=Fixture();var h=new ProjectEditHistory(p.Model);
        Assert.True(ProjectControlEditing.SetFrameControls(p.Model,h,0,0,null,sentinel,sentinel,[]));
        Assert.Equal(sentinel,p.Model.Animations[0].Frames[0].ExitFrame);Assert.Equal(sentinel,p.Model.Animations[0].Frames[0].SoundSentinel);
        h.Undo();Assert.Equal(-2,p.Model.Animations[0].Frames[0].ExitFrame);Assert.Equal(-1,p.Model.Animations[0].Frames[0].SoundSentinel);
        h.Redo();Assert.Equal(sentinel,p.Model.Animations[0].Frames[0].SoundSentinel);
    }
}
