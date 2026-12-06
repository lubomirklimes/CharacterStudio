using System.Buffers.Binary;
using System.Text.Json;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

public sealed class ProjectAnimationAuthoringTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-animation-authoring-"+Guid.NewGuid().ToString("N"));
    public ProjectAnimationAuthoringTests()=>Directory.CreateDirectory(root);
    public void Dispose()=>Directory.Delete(root,true);
    static ProjectDocument New(ProjectLimits? policy=null)=>ProjectDocument.CreateAuthored(3,2,[0x7f102030,0x8f203040,0x9f304050],2,policy);
    static byte[] Json(ProjectDocument p)=>JsonSerializer.SerializeToUtf8Bytes(p.Model,ProjectStore.Json);
    static ProjectDocument Graph()
    {
        var p=New();p.Model.Animations[0].Frames=[
            new(){DurationTicks=10,ExitFrame=2,Branches=[40u<<16|1u,60u<<16|2u]},
            new(){DurationTicks=20,ExitFrame=-2},new(){DurationTicks=30,ExitFrame=-1}];p.Validate();return p;
    }
    [Fact] public void InsertMapsEveryReferenceAndHistoryCarriesExplicitSelections()
    {
        var p=Graph();var frames=p.Model.Animations[0].Frames.ToArray();var branches=frames[0].Branches;var h=new ProjectEditHistory(p.Model);
        Assert.True(p.InsertBlankFrame(h,0,1,new(0,2)));var after=p.Model.Animations[0].Frames;
        Assert.Same(frames[0],after[0]);Assert.Same(frames[1],after[2]);Assert.Same(frames[2],after[3]);Assert.Equal(3,after[0].ExitFrame);
        Assert.Equal(new uint[]{40u<<16|2u,60u<<16|3u},after[0].Branches);Assert.Equal(-2,after[2].ExitFrame);Assert.Equal(-1,after[3].ExitFrame);
        Assert.Equal(10,after[1].DurationTicks);Assert.Equal(-2,after[1].ExitFrame);Assert.Equal(-1,after[1].SoundSentinel);Assert.Empty(after[1].Layers);Assert.Empty(after[1].Branches);Assert.Empty(after[1].MouthRecords);
        var edit=h.Undo()!;Assert.True(edit.StructureChanged);Assert.True(edit.PixelsChanged);Assert.Equal(new EditorSelection(0,2),edit.BeforeSelection);Assert.Equal(new EditorSelection(0,1),edit.AfterSelection);
        Assert.Same(branches,frames[0].Branches);Assert.Equal(frames,p.Model.Animations[0].Frames);h.Redo();Assert.Same(after[1],p.Model.Animations[0].Frames[1]);p.Validate();
    }
    [Fact] public void ReorderMapsAllTargetsAndPreservesSlotOrderProbabilitiesAndSentinels()
    {
        var p=Graph();var original=p.Model.Animations[0].Frames.ToArray();var h=new ProjectEditHistory(p.Model);byte[] before=Json(p);
        p.MoveFrame(h,0,0,2);var a=p.Model.Animations[0];Assert.Equal(new[]{original[1],original[2],original[0]},a.Frames);Assert.Equal(1,a.Frames[2].ExitFrame);
        Assert.Equal(new uint[]{40u<<16|0u,60u<<16|1u},a.Frames[2].Branches);Assert.Equal(-2,a.Frames[0].ExitFrame);Assert.Equal(-1,a.Frames[1].ExitFrame);
        h.Undo();Assert.Equal(before,Json(p));h.Redo();Assert.Equal(new EditorSelection(0,0),h.Undo()!.BeforeSelection);
        int retained=h.RetainedCount;Assert.False(p.MoveFrame(h,0,0,0));Assert.Equal(retained,h.RetainedCount);
    }
    [Fact] public void IdenticalFrameReorderRetainsIdentitySelectionAndARealSavedHistoryStep()
    {
        var p=New();var h=new ProjectEditHistory(p.Model);var original=p.Model.Animations[0].Frames[0];p.DuplicateFrame(h,0,0);var duplicate=p.Model.Animations[0].Frames[1];byte[] before=Json(p);
        Assert.True(p.MoveFrame(h,0,1,0,new(0,1)));Assert.Equal(before,Json(p));Assert.Same(duplicate,p.Model.Animations[0].Frames[0]);Assert.Same(original,p.Model.Animations[0].Frames[1]);Assert.Equal(2,h.RetainedCount);
        h.MarkSaved();var edit=h.Undo()!;Assert.Equal(new EditorSelection(0,1),edit.BeforeSelection);Assert.Equal(new EditorSelection(0,0),edit.AfterSelection);Assert.Same(original,p.Model.Animations[0].Frames[0]);Assert.True(h.IsDirty);
        h.Redo();Assert.Same(duplicate,p.Model.Animations[0].Frames[0]);Assert.False(h.IsDirty);h.Undo();h.Undo();Assert.Single(p.Model.Animations[0].Frames);Assert.Same(original,p.Model.Animations[0].Frames[0]);
        h.Redo();h.Redo();Assert.Same(duplicate,p.Model.Animations[0].Frames[0]);Assert.False(h.IsDirty);p.Validate();
    }
    [Fact] public void FrameDuplicateDeepCopiesStructureAndKeepsOriginalLogicalSelfTargets()
    {
        var p=New();var h=new ProjectEditHistory(p.Model);string id=p.AddBlankImage(h,1,1);ProjectLayerEditing.Add(p.Model,h,0,0,id,4,-3);
        var source=p.Model.Animations[0].Frames[0];source.ExitFrame=0;source.Branches=[100u<<16];source.MouthRecords=new byte[14];BinaryPrimitives.WriteInt16LittleEndian(source.MouthRecords.AsSpan(10),-123);
        h=new(p.Model);p.DuplicateFrame(h,0,0);var clone=p.Model.Animations[0].Frames[1];
        Assert.NotSame(source,clone);Assert.NotSame(source.Layers,clone.Layers);Assert.NotSame(source.Layers[0],clone.Layers[0]);Assert.NotSame(source.Branches,clone.Branches);Assert.NotSame(source.MouthRecords,clone.MouthRecords);
        Assert.Equal(source.MouthRecords,clone.MouthRecords);Assert.Equal(id,clone.Layers[0].ImageId);Assert.Equal(0,clone.ExitFrame);Assert.Equal(100u<<16,clone.Branches[0]);Assert.Single(p.Model.Images);
        h.Undo();Assert.Single(p.Model.Animations[0].Frames);h.Redo();Assert.Same(clone,p.Model.Animations[0].Frames[1]);
    }
    [Theory] [InlineData("exit")] [InlineData("branch")] [InlineData("self")]
    public void ReferencedDeletionRefusesPreciseLocationsWithoutMutation(string kind)
    {
        var p=New();var a=p.Model.Animations[0];a.Frames=[new(){ExitFrame=-2},new(){ExitFrame=-2},new(){ExitFrame=-1}];
        if(kind=="exit")a.Frames[0].ExitFrame=2;else if(kind=="branch")a.Frames[0].Branches=[2u];else a.Frames[2].ExitFrame=2;
        var h=new ProjectEditHistory(p.Model);byte[] before=Json(p);var error=Assert.Throws<InvalidOperationException>(()=>p.DeleteFrame(h,0,2));
        // Locations are reported with the editor's one-based frame and branch numbering.
        Assert.StartsWith("Cannot delete frame 3:",error.Message);Assert.Contains("of frame "+(kind=="self"?3:1),error.Message);
        Assert.Contains(kind=="branch"?"branch 1 of":"exit route of",error.Message);Assert.Equal(before,Json(p));Assert.False(h.IsDirty);
    }
    [Fact] public void UnreferencedDeletionRetainsOtherObjectsAndCanBeUndone()
    {
        var p=New();var a=p.Model.Animations[0];a.Frames=[new(){ExitFrame=-2},new(){ExitFrame=-1},new(){ExitFrame=-2}];var original=a.Frames.ToArray();var h=new ProjectEditHistory(p.Model);
        p.DeleteFrame(h,0,1,new(0,1));Assert.Equal(new[]{original[0],original[2]},a.Frames);h.Undo();Assert.Equal(original,a.Frames);Assert.Same(original[1],a.Frames[1]);p.Validate();
    }
    [Fact] public void SignedExitOverflowRefusesBeforePublishingEvenWithValidU16FrameCount()
    {
        var p=New();var owner=p.Model.Animations[0];owner.Frames=Enumerable.Range(0,32768).Select(_=>new ProjectFrame{ExitFrame=-2}).ToList();owner.Frames[0].ExitFrame=32767;
        var h=new ProjectEditHistory(p.Model);var first=owner.Frames[0];var error=Assert.Throws<InvalidOperationException>(()=>p.InsertBlankFrame(h,0,0));
        Assert.Contains("32768",error.Message);Assert.Equal(32768,owner.Frames.Count);Assert.Same(first,owner.Frames[0]);Assert.Equal(32767,first.ExitFrame);Assert.False(h.IsDirty);
    }
    [Fact] public void CreateDuplicateRenameAndDeleteAnimationRetainMediaAndDeepFrameIndependence()
    {
        var p=Graph();var h=new ProjectEditHistory(p.Model);int fresh=p.CreateAnimation(h,"Blank");Assert.Equal(1,fresh);var blank=p.Model.Animations[fresh];
        Assert.Equal("Blank",blank.StoredName);Assert.Equal(2,blank.ReturnType);Assert.Equal(-2,blank.Frames[0].ExitFrame);
        int copy=p.DuplicateAnimation(h,0,"Copy");var source=p.Model.Animations[0];var duplicated=p.Model.Animations[copy];
        Assert.NotSame(source,duplicated);Assert.NotSame(source.Frames[0],duplicated.Frames[0]);Assert.NotSame(source.Frames[0].Branches,duplicated.Frames[0].Branches);
        Assert.Equal(source.Frames[0].Branches,duplicated.Frames[0].Branches);Assert.Equal(source.Frames[0].ExitFrame,duplicated.Frames[0].ExitFrame);
        p.RenameAnimation(h,copy,"Renamed",new(copy,2));Assert.Equal("Renamed",duplicated.Name);Assert.Equal("Renamed",duplicated.StoredName);
        p.DeleteAnimation(h,copy,new(copy,2));Assert.DoesNotContain(duplicated,p.Model.Animations);Assert.Equal(new EditorSelection(copy,2),h.Undo()!.BeforeSelection);Assert.Same(duplicated,p.Model.Animations[copy]);
        h.Undo();Assert.Equal("Copy",duplicated.Name);h.Undo();Assert.DoesNotContain(duplicated,p.Model.Animations);h.Undo();Assert.Single(p.Model.Animations);p.Validate();
    }
    [Fact] public void RenameUpdatesAllActiveNameDependenciesAndPreservesInactiveRawNames()
    {
        var p=New();var owner=p.Model.Animations[0];owner.StoredName="GREET";
        p.Model.Animations.Add(new(){Name="Caller",StoredName="CALLER",ReturnType=0,ReturnName="gReEt",Frames=[new(){ExitFrame=-2}]});
        p.Model.Animations.Add(new(){Name="Ignored",StoredName="IGNORED",ReturnType=2,ReturnName="GREET",Frames=[new(){ExitFrame=-2}]});
        p.Model.States=[new(){Name="Showing",Animations=["Greet","greet","Caller"]}];var h=new ProjectEditHistory(p.Model);byte[] before=Json(p);
        Assert.False(p.RenameAnimation(h,0,"Greet"));Assert.Equal("GREET",owner.StoredName);Assert.False(h.IsDirty);
        p.RenameAnimation(h,0,"Wave");Assert.Equal(new[]{"Wave","Wave","Caller"},p.Model.States[0].Animations);Assert.Equal("Wave",p.Model.Animations[1].ReturnName);Assert.Equal("GREET",p.Model.Animations[2].ReturnName);
        h.Undo();Assert.Equal(before,Json(p));h.Redo();Assert.Equal("Wave",owner.Name);
    }
    [Theory] [InlineData("state")] [InlineData("return")]
    public void AnimationDeletionRefusesDependenciesWithNamesAndLocations(string kind)
    {
        var p=New();p.Model.Animations.Add(new(){Name="Caller",StoredName="Caller",ReturnType=kind=="return"?(byte)0:(byte)2,ReturnName="Greet",Frames=[new(){ExitFrame=-2}]});
        if(kind=="state")p.Model.States=[new(){Name="Showing",Animations=["Greet"]}];
        var h=new ProjectEditHistory(p.Model);byte[] before=Json(p);var error=Assert.Throws<InvalidOperationException>(()=>p.DeleteAnimation(h,0));
        Assert.Contains(kind=="state"?"mapping 1 of state 'Showing'":"animation 'Caller'",error.Message);Assert.Equal(before,Json(p));Assert.False(h.IsDirty);
    }
    [Theory] [InlineData("")] [InlineData(" greet")] [InlineData("greet ")] [InlineData("GREET")] [InlineData("bad\nname")]
    public void InvalidOrCollidingNamesDoNotMutateHistory(string name)
    {
        var p=New();var h=new ProjectEditHistory(p.Model);byte[] before=Json(p);Assert.Throws<ArgumentException>(()=>p.CreateAnimation(h,name));Assert.Equal(before,Json(p));Assert.False(h.IsDirty);
    }
    [Fact] public void LengthAndUnresolvedNameDependenciesRefuseImplicitRetargeting()
    {
        var p=New();var h=new ProjectEditHistory(p.Model);Assert.Throws<ArgumentException>(()=>p.CreateAnimation(h,new string('x',129)));Assert.Throws<ArgumentException>(()=>p.CreateAnimation(h,new string((char)0xd800,1)));
        p.Model.States=[new(){Name="Pending",Animations=["Future"]}];h=new(p.Model);Assert.Throws<InvalidOperationException>(()=>p.CreateAnimation(h,"Future"));Assert.False(h.IsDirty);
    }
    [Fact] public void OtherOpaqueTailsOrUnknownReturnsBlockCatalogChangesWithoutTouchingBytes()
    {
        var p=New();p.Model.Animations.Add(new(){Name="Opaque",StoredName="OPAQUE",ReturnType=2,Tail=[0,1,2,3],Frames=[new(){ExitFrame=-2}]});
        var h=new ProjectEditHistory(p.Model);byte[] before=Json(p);
        Assert.Throws<NotSupportedException>(()=>p.CreateAnimation(h,"New"));Assert.Throws<NotSupportedException>(()=>p.DuplicateAnimation(h,0,"Copy"));
        Assert.Throws<NotSupportedException>(()=>p.RenameAnimation(h,0,"Renamed"));Assert.Throws<NotSupportedException>(()=>p.DeleteAnimation(h,0));Assert.Equal(before,Json(p));Assert.False(h.IsDirty);
        p.Model.Animations[1].Tail=[];p.Model.Animations[1].ReturnType=7;h=new(p.Model);before=Json(p);Assert.Throws<NotSupportedException>(()=>p.RenameAnimation(h,0,"Renamed"));Assert.Equal(before,Json(p));
    }
    [Theory] [InlineData("animation-index-tail")] [InlineData("image-index-tail")] [InlineData("sound-index-tail")] [InlineData("file-gap")]
    public void UnknownOpaqueReferencesBlockEveryStructureEditWithoutMutation(string kind)
    {
        string directory=Path.Combine(root,"opaque");var fixture=CompilerTests.Authored(directory);byte[] opaque=[0,1,2,3];File.WriteAllBytes(Path.Combine(directory,"opaque.bin"),opaque);
        fixture.Model.Opaque.Add(new(){Id="unknown",Kind=kind,Data=new(){Path="opaque.bin",Bytes=opaque.Length,Sha256=ProjectStore.Hash(opaque)}});
        File.WriteAllBytes(Path.Combine(directory,ProjectStore.ManifestName),Json(fixture));var p=ProjectDocument.Open(directory);var h=new ProjectEditHistory(p.Model);byte[] before=Json(p);
        var error=Assert.Throws<AcsFormatException>(()=>p.InsertBlankFrame(h,0,1));Assert.Contains(kind,error.Message);
        Assert.Throws<AcsFormatException>(()=>p.CreateAnimation(h,"New"));Assert.Throws<AcsFormatException>(()=>p.RenameAnimation(h,0,"Renamed"));Assert.Throws<AcsFormatException>(()=>p.DeleteAnimation(h,0));
        Assert.Equal(before,Json(p));Assert.Equal(opaque,p.ReadBlob(p.Model.Opaque[0].Data));Assert.False(h.IsDirty);Assert.Equal(0,h.RetainedCount);
    }
    [Theory] [InlineData("tail")] [InlineData("exit")] [InlineData("slots")] [InlineData("weights")] [InlineData("return")] [InlineData("sound")] [InlineData("mouth")]
    public void UnprovenStructuresAreRefusedByteExactly(string kind)
    {
        var p=New();var h=new ProjectEditHistory(p.Model);string id=p.AddBlankImage(h,1,1);ProjectLayerEditing.Add(p.Model,h,0,0,id);var a=p.Model.Animations[0];var f=a.Frames[0];
        switch(kind){case "tail":a.Tail=[1,2];break;case "exit":f.ExitFrame=-3;break;case "slots":f.Branches=[0,0,0,0];break;case "weights":f.Branches=[101u<<16];break;case "return":a.ReturnType=7;break;case "sound":f.SoundSentinel=-3;break;case "mouth":f.MouthRecords=new byte[14];f.MouthRecords[5]=1;break;}
        h=new(p.Model);byte[] before=Json(p);Assert.Throws<NotSupportedException>(()=>p.InsertBlankFrame(h,0,1));Assert.Equal(before,Json(p));Assert.False(h.IsDirty);
    }
    [Fact] public void LimitsAndFinalFrameAnimationRefusalsLeaveValidSessionIntact()
    {
        var p=New(new(MaxRecords:1));var h=new ProjectEditHistory(p.Model);Assert.Throws<InvalidOperationException>(()=>p.CreateAnimation(h,"Other"));Assert.Throws<InvalidOperationException>(()=>p.InsertBlankFrame(h,0,1));
        Assert.Throws<InvalidOperationException>(()=>p.DeleteFrame(h,0,0));Assert.Throws<InvalidOperationException>(()=>p.DeleteAnimation(h,0));Assert.False(h.IsDirty);Assert.Single(p.Model.Animations);p.Validate();
        var layerBound=New(new(MaxLayers:1));var lh=new ProjectEditHistory(layerBound.Model);string id=layerBound.AddBlankImage(lh,1,1);ProjectLayerEditing.Add(layerBound.Model,lh,0,0,id);lh=new(layerBound.Model);
        Assert.Throws<InvalidOperationException>(()=>layerBound.DuplicateAnimation(lh,0,"Copy"));Assert.Throws<InvalidOperationException>(()=>layerBound.DuplicateFrame(lh,0,0));Assert.False(lh.IsDirty);
    }
    [Fact] public void MixedImageLayerDurationAndStructureHistoryRestoresIdentityAndSavedRevision()
    {
        var p=New();var h=new ProjectEditHistory(p.Model);var original=p.Model.Animations[0].Frames[0];string id=p.AddBlankImage(h,1,1);var image=p.Model.Images[0];
        ProjectLayerEditing.Add(p.Model,h,0,0,id);h.SetDuration(0,0,17);p.InsertBlankFrame(h,0,0,new(0,0));int copy=p.DuplicateAnimation(h,0,"Copy",new(0,1));p.RenameAnimation(h,copy,"CopyRenamed",new(copy,1));p.MoveFrame(h,0,1,0,new(0,1));
        h.MarkSaved();byte[] expected=Json(p);for(int i=0;i<7;i++)h.Undo();Assert.Single(p.Model.Animations);Assert.Same(original,p.Model.Animations[0].Frames[0]);Assert.Empty(original.Layers);Assert.Equal(10,original.DurationTicks);Assert.Empty(p.Model.Images);
        for(int i=0;i<7;i++)h.Redo();Assert.Equal(expected,Json(p));Assert.False(h.IsDirty);Assert.Same(original,p.Model.Animations[0].Frames[0]);Assert.Same(image,p.Model.Images[0]);
        string folder=Path.Combine(root,"mixed");p.Save(folder);var loaded=ProjectDocument.Open(folder);Assert.False(new ProjectEditHistory(loaded.Model).CanUndo);string output=Path.Combine(root,"mixed.acs");AcsCompiler.Compile(loaded,output);Assert.True(CompilationComparison.Compare(loaded,output).Equal);
    }
    [CorpusFact] public void GenieAndMerlinCopiesKeepEveryOriginalAnimationAndAssetExact()
    {
        foreach(string name in new[]{"Genie","Merlin"})
        {
            string folder=Path.Combine(root,name);ProjectStore.Decompile(Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!,"Best",name+".acs"),folder);
            var p=ProjectDocument.Open(folder);var source=p.Model.Animations.ToArray();var sourceJson=JsonSerializer.SerializeToUtf8Bytes(source,ProjectStore.Json);var imageHashes=p.Model.Images.Select(i=>(i.Original.Sha256,i.Indices.Sha256)).ToArray();var soundHashes=p.Model.Sounds.Select(s=>s.Original.Sha256).ToArray();
            var h=new ProjectEditHistory(p.Model);int greet=p.Model.Animations.FindIndex(a=>a.Name.Equals("Greet",StringComparison.OrdinalIgnoreCase));int copy=p.DuplicateAnimation(h,greet,"AuthoredCopy");p.RenameAnimation(h,copy,"AuthoredRenamed");p.InsertBlankFrame(h,copy,1);p.MoveFrame(h,copy,1,2);p.DeleteFrame(h,copy,2);p.DuplicateFrame(h,copy,0);p.DeleteFrame(h,copy,1);
            Assert.Equal(sourceJson,JsonSerializer.SerializeToUtf8Bytes(p.Model.Animations.Take(source.Length).ToArray(),ProjectStore.Json));Assert.Equal(imageHashes,p.Model.Images.Select(i=>(i.Original.Sha256,i.Indices.Sha256)));Assert.Equal(soundHashes,p.Model.Sounds.Select(s=>s.Original.Sha256));
            string output=Path.Combine(root,name+".acs");AcsCompiler.Compile(p,output);Assert.True(CompilationComparison.Compare(p,output).Equal);p.Save(Path.Combine(root,name+"-saved"));Assert.True(CompilationComparison.Compare(ProjectDocument.Open(Path.Combine(root,name+"-saved")),output).Equal);
        }
    }
}
