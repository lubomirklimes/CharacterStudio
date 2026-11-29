using System.Text.Json;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

public sealed class ProjectLayerEditingTests:IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-layer-edit-"+Guid.NewGuid().ToString("N"));
    public ProjectLayerEditingTests()=>Directory.CreateDirectory(root);
    public void Dispose()=>Directory.Delete(root,true);
    static string Json(CharacterProject model)=>JsonSerializer.Serialize(model,ProjectStore.Json);
    [Fact] public void LayerCommandsShareOneHistoryAndRestoreExactInstancesAndSavedRevisions()
    {
        var p=CompilerTests.Authored(Path.Combine(root,"project"));var m=p.Model;var h=new ProjectEditHistory(m);var f=m.Animations[0].Frames[0];
        string before=Json(m);var first=f.Layers[0];
        Assert.False(ProjectLayerEditing.SetPlacement(m,h,0,0,0,"image",-1,0));Assert.False(ProjectLayerEditing.Move(m,h,0,0,0,0));Assert.False(h.IsDirty);
        Assert.True(ProjectLayerEditing.SetPlacement(m,h,0,0,0,"image",-32768,32767));
        Assert.True(ProjectLayerEditing.Duplicate(m,h,0,0,0));Assert.NotSame(first,f.Layers[1]);Assert.Equal(first.X,f.Layers[1].X);
        Assert.True(ProjectLayerEditing.Move(m,h,0,0,1,2));Assert.True(ProjectLayerEditing.Remove(m,h,0,0,0));
        Assert.True(ProjectLayerEditing.Add(m,h,0,0,"image",0,-10,1));Assert.True(h.SetDuration(0,0,42));
        string applied=Json(m);h.MarkSaved();Assert.False(h.IsDirty);
        var edit=h.Undo();Assert.False(edit!.PixelsChanged);Assert.True(h.IsDirty);Assert.True(h.Undo()!.PixelsChanged);
        while(h.CanUndo)h.Undo();Assert.Equal(before,Json(m));Assert.Same(first,f.Layers[0]);
        while(h.CanRedo)h.Redo();Assert.Equal(applied,Json(m));Assert.False(h.IsDirty);
    }
    [Fact] public void EmptyFrameCanGainAndLoseItsLastLayerWithoutChangingOtherFrameFields()
    {
        var p=CompilerTests.Authored(Path.Combine(root,"project"));var m=p.Model;var h=new ProjectEditHistory(m);string before=Json(m);
        Assert.True(ProjectLayerEditing.Add(m,h,1,0,"image",-1,-2));Assert.Single(m.Animations[1].Frames[0].Layers);
        Assert.True(ProjectLayerEditing.Remove(m,h,1,0,0));Assert.Empty(m.Animations[1].Frames[0].Layers);
        Assert.Equal(before,Json(m));h.Undo();h.Undo();Assert.False(h.IsDirty);Assert.Equal(before,Json(m));
    }
    [Theory]
    [InlineData("x")] [InlineData("y")] [InlineData("image")] [InlineData("duplicate-id")] [InlineData("insert")] [InlineData("move")]
    public void InvalidLayerEditsPreserveModelAndHistory(string kind)
    {
        var p=CompilerTests.Authored(Path.Combine(root,"project"));var m=p.Model;
        if(kind=="duplicate-id")m.Images.Add(m.Images[0]);
        var h=new ProjectEditHistory(m);string before=Json(m);
        Assert.ThrowsAny<ArgumentException>(()=>
        {
            switch(kind)
            {
                case "x":ProjectLayerEditing.SetPlacement(m,h,0,0,0,"image",-32769,0);break;
                case "y":ProjectLayerEditing.Add(m,h,0,0,"image",0,32768);break;
                case "image":ProjectLayerEditing.SetPlacement(m,h,0,0,0,"missing",0,0);break;
                case "duplicate-id":ProjectLayerEditing.Duplicate(m,h,0,0,0);break;
                case "insert":ProjectLayerEditing.Add(m,h,0,0,"image",insertAt:3);break;
                case "move":ProjectLayerEditing.Move(m,h,0,0,0,2);break;
            }
        });
        Assert.Equal(before,Json(m));Assert.False(h.IsDirty);Assert.False(h.CanUndo);
    }
    [Fact] public void PerFrameAndAggregateLayerBudgetsAreEnforcedBeforeMutation()
    {
        var p=CompilerTests.Authored(Path.Combine(root,"project"));var m=p.Model;var h=new ProjectEditHistory(m);
        Assert.Throws<InvalidOperationException>(()=>ProjectLayerEditing.Add(m,h,0,0,"image",policy:new(MaxLayers:3)));
        Assert.Throws<InvalidOperationException>(()=>ProjectLayerEditing.Duplicate(m,h,0,0,0,policy:new(MaxLayers:3)));Assert.False(h.IsDirty);
        var frame=m.Animations[0].Frames[0];while(frame.Layers.Count<ProjectLayerEditing.MaxFrameLayers-1)frame.Layers.Add(new(){ImageId="image"});h=new(m);
        Assert.True(ProjectLayerEditing.Add(m,h,0,0,"image"));Assert.Equal(1024,frame.Layers.Count);h.MarkSaved();
        Assert.Throws<InvalidOperationException>(()=>ProjectLayerEditing.Add(m,h,0,0,"image"));
        Assert.Throws<InvalidOperationException>(()=>ProjectLayerEditing.Duplicate(m,h,0,0,0));Assert.Equal(1024,frame.Layers.Count);Assert.False(h.IsDirty);
        h.Undo();Assert.Equal(1023,frame.Layers.Count);h.Redo();Assert.Equal(1024,frame.Layers.Count);Assert.False(h.IsDirty);
    }
    [Fact] public void HistoryFromAnotherModelCannotApplyLayerMutation()
    {
        var p=CompilerTests.Authored(Path.Combine(root,"project"));string before=Json(p.Model);var h=new ProjectEditHistory(new());
        Assert.Throws<ArgumentException>(()=>ProjectLayerEditing.Remove(p.Model,h,0,0,0));Assert.Equal(before,Json(p.Model));Assert.False(h.CanUndo);
    }
    [Fact] public void LayerStructureOffsetsAndDurationSurviveStandaloneSaveAndNativeCompile()
    {
        var p=CompilerTests.Authored(Path.Combine(root,"project"));var m=p.Model;var h=new ProjectEditHistory(m);
        byte[] indices=p.ReadBlob(m.Images[0].Indices),original=p.ReadBlob(m.Images[0].Original),sound=p.ReadSound(0);
        ProjectLayerEditing.SetPlacement(m,h,0,0,0,"image",short.MinValue,short.MaxValue);
        ProjectLayerEditing.Duplicate(m,h,0,0,0);ProjectLayerEditing.Move(m,h,0,0,0,2);ProjectLayerEditing.Remove(m,h,0,1,0);h.SetDuration(0,0,42);
        string saved=Path.Combine(root,"saved");p.Save(saved);var fresh=ProjectDocument.Open(saved);string output=Path.Combine(root,"edited.acs");AcsCompiler.Compile(fresh,output);
        var native=AcsReader.ReadFile(output);var frame=native.Animations[0].Frames[0];Assert.Equal(42,frame.DurationTicks);Assert.Equal(3,frame.Layers.Length);
        Assert.Equal(short.MinValue,frame.Layers[2].X);Assert.Equal(short.MaxValue,frame.Layers[2].Y);Assert.Empty(native.Animations[0].Frames[1].Layers);
        Assert.True(CompilationComparison.Compare(fresh,output).Equal);Assert.Equal(indices,fresh.ReadBlob(fresh.Model.Images[0].Indices));Assert.Equal(original,fresh.ReadBlob(fresh.Model.Images[0].Original));Assert.Equal(sound,fresh.ReadSound(0));
        string second=Path.Combine(root,"reparsed");ProjectStore.Decompile(output,second);var reparsed=ProjectDocument.Open(second);Assert.Equal(indices,reparsed.ReadBlob(reparsed.Model.Images[0].Indices));
    }
    [CorpusFact] public void GenieLayerEditAndDurationRoundtripPreserveAllImageAndSoundAssets()
    {
        string source=Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!,"Best","Genie.acs"),directory=Path.Combine(root,"genie");
        string sourceHash=ProjectStore.Hash(File.ReadAllBytes(source));ProjectStore.Decompile(source,directory);var p=ProjectDocument.Open(directory);
        var m=p.Model;var h=new ProjectEditHistory(m);int greet=m.Animations.FindIndex(a=>a.Name=="Greet");var layer=m.Animations[greet].Frames[1].Layers[0];
        var imageHashes=m.Images.Select(i=>(i.Original.Sha256,i.Indices.Sha256)).ToArray();var soundHashes=m.Sounds.Select(s=>s.Original.Sha256).ToArray();
        ProjectLayerEditing.SetPlacement(m,h,greet,1,0,layer.ImageId,-7,9);h.SetDuration(greet,1,42);
        string saved=Path.Combine(root,"edited");p.Save(saved);var fresh=ProjectDocument.Open(saved);string output=Path.Combine(root,"genie-edited.acs");AcsCompiler.Compile(fresh,output);
        Assert.True(CompilationComparison.Compare(fresh,output).Equal);var native=AcsReader.ReadFile(output);Assert.Equal(-7,native.Animations[greet].Frames[1].Layers[0].X);Assert.Equal(9,native.Animations[greet].Frames[1].Layers[0].Y);Assert.Equal(42,native.Animations[greet].Frames[1].DurationTicks);
        Assert.Equal(imageHashes,fresh.Model.Images.Select(i=>(i.Original.Sha256,i.Indices.Sha256)));Assert.Equal(soundHashes,fresh.Model.Sounds.Select(s=>s.Original.Sha256));Assert.Equal(sourceHash,ProjectStore.Hash(File.ReadAllBytes(source)));
    }
}
