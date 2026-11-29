using System.Buffers.Binary;
using System.Text.Json;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

public sealed class ProjectImageAuthoringTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-image-authoring-"+Guid.NewGuid().ToString("N"));
    static readonly uint[] Palette=[0x7F000000,0x81E84432,0x92E84432,0xA3A6B8CC,0xB42FBA90];
    public ProjectImageAuthoringTests()=>Directory.CreateDirectory(root);
    public void Dispose()=>Directory.Delete(root,true);
    static ProjectDocument New(ProjectLimits? policy=null)=>ProjectDocument.CreateAuthored(7,5,Palette,3,policy);
    static byte[] Visible(ProjectDocument p,string id)
    {
        var image=p.Model.Images.Single(i=>i.Id==id);var data=p.ReadBlob(image.Indices);int stride=(image.Width+3)&~3;
        return Enumerable.Range(0,image.Height).SelectMany(y=>data.AsSpan((image.Height-1-y)*stride,image.Width).ToArray()).ToArray();
    }
    static void PixelHistory(ProjectDocument p,ProjectEditHistory history,string id,byte[] pixels)
    {
        var before=p.CaptureAssetState();ProjectAssetState? after=null;
        history.ApplyMutation(-1,-1,"Pixels",()=>{if(after!=null)p.RestoreAssetState(after);else{p.ReplaceIndexedPixels(id,pixels);after=p.CaptureAssetState();}},()=>p.RestoreAssetState(before),true);
    }
    [Fact] public void SourceFreeFactoryIsHonestDetachedAndCompilableWithNoImages()
    {
        var p=New();Assert.True(p.Model.IsAuthored);Assert.Equal(0,p.Model.SourceBytes);Assert.Equal("",p.Model.SourceSha256);Assert.Empty(p.Model.Images);
        Assert.Empty(p.Model.Sounds);Assert.Empty(p.Model.Opaque);var a=Assert.Single(p.Model.Animations);Assert.Equal("Greet",a.Name);Assert.Equal("Greet",a.StoredName);Assert.Equal(2,a.ReturnType);
        var frame=Assert.Single(a.Frames);Assert.Equal(10,frame.DurationTicks);Assert.Equal(-2,frame.ExitFrame);Assert.Empty(frame.Layers);
        p.Validate();string output=Path.Combine(root,"empty.acs");AcsCompiler.Compile(p,output);Assert.Empty(AcsReader.ReadFile(output).Images);
        uint[] colors=Palette.ToArray();var isolated=ProjectDocument.CreateAuthored(2,1,colors,3);colors[0]=0;Assert.Equal(Palette[0],isolated.Model.Metadata.Palette[0]);
    }
    [Fact] public void BlankAssetHasCanonicalImmutableSeedAndActualKeyWithZeroPadding()
    {
        var p=New();var history=new ProjectEditHistory(p.Model);string id=p.AddBlankImage(history,7,5);var image=Assert.Single(p.Model.Images);
        Assert.True(image.IsAuthored);Assert.Equal(id,image.Id);Assert.Equal(0u,image.SourceOffset);Assert.Equal(0u,image.Checksum);Assert.True(history.IsDirty);Assert.Equal(1,history.RetainedCount);
        Assert.Equal(Enumerable.Repeat((byte)3,35),Visible(p,id));var data=p.ReadBlob(image.Indices);for(int y=0;y<5;y++)Assert.Equal(0,data[y*8+7]);
        var raw=p.ReadBlob(image.Original);Assert.Equal(1,raw[0]);Assert.Equal(0,raw[5]);Assert.Equal(40u,BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(6)));
        Assert.True(p.HasPixelEditingRegion(id));p.ValidatePixelEditing(id);byte[] seed=p.ReadBlob(image.Original);
        p.SetIndexedPixel(id,0,0,0);Assert.Equal(0,Visible(p,id)[0]);Assert.Equal(seed,p.ReadBlob(image.Original));
    }
    [Fact] public void IndexedAssetSaveReloadCompilePreservesEverySamplePaletteAndSeed()
    {
        var p=New();var history=new ProjectEditHistory(p.Model);byte[] pixels=[0,1,2,3,4,0,1, 3,2,0,1,4,3,2, 4,3,1,0,2,4,3];
        string id=p.AddIndexedImage(history,7,3,pixels);pixels[0]=4;Assert.Equal(0,Visible(p,id)[0]);var image=p.Model.Images[0];byte[] seed=p.ReadBlob(image.Original);
        ProjectLayerEditing.Add(p.Model,history,0,0,id);byte[] edited=Visible(p,id);edited[1]=2;PixelHistory(p,history,id,edited);
        string folder=Path.Combine(root,"source-free");p.Save(folder);var loaded=ProjectDocument.Open(folder);Assert.True(loaded.Model.IsAuthored);Assert.True(loaded.Model.Images[0].IsAuthored);
        Assert.Equal(edited,Visible(loaded,id));Assert.Equal(seed,loaded.ReadBlob(loaded.Model.Images[0].Original));Assert.Equal(Palette,loaded.Model.Metadata.Palette);
        Assert.False(new ProjectEditHistory(loaded.Model).CanUndo);string output=Path.Combine(root,"authored.acs");AcsCompiler.Compile(loaded,output);Assert.True(CompilationComparison.Compare(loaded,output).Equal);
        string decoded=Path.Combine(root,"decoded");ProjectStore.Decompile(output,decoded);var roundTrip=ProjectDocument.Open(decoded);
        Assert.Equal(loaded.ReadBlob(loaded.Model.Images[0].Indices),roundTrip.ReadBlob(roundTrip.Model.Images[0].Indices));Assert.Equal(Palette,roundTrip.Model.Metadata.Palette);
    }
    [Fact] public void MixedHistoryPreservesObjectIdentityReferencesAndSavedCheckpoint()
    {
        var p=New();var h=new ProjectEditHistory(p.Model);string first=p.AddBlankImage(h,3,1);var identity=p.Model.Images[0];
        ProjectLayerEditing.Add(p.Model,h,0,0,first);PixelHistory(p,h,first,[0,1,2]);string copy=p.DuplicateImage(h,first);
        Assert.Equal(new byte[]{0,1,2},Visible(p,copy));Assert.NotSame(identity,p.Model.Images[1]);Assert.NotEqual(identity.Original.Path,p.Model.Images[1].Original.Path);
        ProjectLayerEditing.SetPlacement(p.Model,h,0,0,0,copy,0,0);h.MarkSaved();Assert.False(h.IsDirty);
        h.Undo();Assert.Equal(first,p.Model.Animations[0].Frames[0].Layers[0].ImageId);h.Undo();Assert.Single(p.Model.Images);
        h.Undo();Assert.Equal(new byte[]{3,3,3},Visible(p,first));h.Undo();Assert.Empty(p.Model.Animations[0].Frames[0].Layers);h.Undo();Assert.Empty(p.Model.Images);
        for(int i=0;i<5;i++)h.Redo();Assert.Same(identity,p.Model.Images[0]);Assert.Equal(copy,p.Model.Animations[0].Frames[0].Layers[0].ImageId);Assert.False(h.IsDirty);p.Validate();
    }
    [Fact] public void UndoDivergenceDoesNotReuseAnIssuedAssetIdOrPath()
    {
        var p=New();var h=new ProjectEditHistory(p.Model);string a=p.AddBlankImage(h,1,1);h.Undo();string b=p.AddBlankImage(h,1,1);Assert.NotEqual(a,b);Assert.False(h.CanRedo);
        Assert.Single(p.Model.Images);Assert.Contains(b,p.Model.Images[0].Original.Path);
    }
    [Theory] [InlineData(0,1)] [InlineData(2049,1)] [InlineData(1,2049)]
    public void InvalidDimensionsLeaveEverythingUnchanged(int width,int height)
    {
        var p=New();var h=new ProjectEditHistory(p.Model);Assert.Throws<ArgumentOutOfRangeException>(()=>p.AddBlankImage(h,width,height));Assert.Empty(p.Model.Images);Assert.False(h.IsDirty);
        Assert.Equal("authored-image-000000",p.AddBlankImage(h,1,1));
    }
    [Fact] public void InvalidSamplesAndBudgetsDoNotIssueIdsOrHistory()
    {
        var p=New();var h=new ProjectEditHistory(p.Model);Assert.Throws<ArgumentException>(()=>p.AddIndexedImage(h,2,1,[0]));Assert.Throws<ArgumentException>(()=>p.AddIndexedImage(h,1,1,[250]));
        Assert.Empty(p.Model.Images);Assert.False(h.IsDirty);Assert.Equal("authored-image-000000",p.AddBlankImage(h,1,1));
        var bounded=New(new(MaxImages:0));var bh=new ProjectEditHistory(bounded.Model);Assert.ThrowsAny<Exception>(()=>bounded.AddBlankImage(bh,1,1));Assert.Empty(bounded.Model.Images);Assert.False(bh.IsDirty);
        var bytes=New(new(BlobBytes:20));var bytesHistory=new ProjectEditHistory(bytes.Model);Assert.ThrowsAny<Exception>(()=>bytes.AddBlankImage(bytesHistory,7,5));Assert.Empty(bytes.Model.Images);Assert.False(bytesHistory.IsDirty);
    }
    [Fact] public void OldSchemaOneSerializesByteIdenticallyWithoutOptionalMarkers()
    {
        string folder=Path.Combine(root,"legacy");var old=CompilerTests.Authored(folder);byte[] before=File.ReadAllBytes(Path.Combine(folder,ProjectStore.ManifestName));
        Assert.False(old.Model.IsAuthored);Assert.All(old.Model.Images,i=>Assert.False(i.IsAuthored));Assert.Equal(before,JsonSerializer.SerializeToUtf8Bytes(ProjectDocument.Open(folder).Model,ProjectStore.Json));
        Assert.DoesNotContain("isAuthored",System.Text.Encoding.UTF8.GetString(before));
        var h=new ProjectEditHistory(old.Model);byte[] original=old.ReadBlob(old.Model.Images[0].Original);string copy=old.DuplicateImage(h,old.Model.Images[0].Id);
        Assert.True(old.Model.Images.Single(i=>i.Id==copy).IsAuthored);Assert.Equal(original,old.ReadBlob(old.Model.Images[0].Original));old.Validate();
    }
    [Fact] public void AuthoredMarkersCannotWeakenOriginalOrSeedValidation()
    {
        var p=New();var h=new ProjectEditHistory(p.Model);p.AddBlankImage(h,1,1);p.Model.Images[0].SourceOffset=1;Assert.Throws<AcsFormatException>(()=>p.Validate());p.Model.Images[0].SourceOffset=0;
        p.Model.Images[0].Checksum=7;Assert.Throws<AcsFormatException>(()=>p.Validate());p.Model.Images[0].Checksum=0;
        p.Model.SourceBytes=100;Assert.Throws<AcsFormatException>(()=>p.Validate());p.Model.SourceBytes=0;
        p.Model.IsAuthored=false;Assert.Throws<AcsFormatException>(()=>p.Validate());p.Model.IsAuthored=true;
        p.Model.Images[0].IsAuthored=false;Assert.Throws<AcsFormatException>(()=>p.Validate());
    }
    [Fact] public void FixedSetCheckpointsRemainStrictAcrossAddedAssets()
    {
        var p=New();var h=new ProjectEditHistory(p.Model);p.AddBlankImage(h,1,1);var checkpoint=p.CaptureAssetState();p.AddBlankImage(h,1,1);
        Assert.Throws<InvalidOperationException>(()=>p.RestoreAssetState(checkpoint));Assert.Equal(2,p.Model.Images.Count);
    }
    [Fact] public void MarkerCannotReclassifyAnUnverifiedOriginalAsAnAuthoredSeed()
    {
        var p=CompilerTests.Authored(Path.Combine(root,"legacy-seed"));var image=p.Model.Images[0];image.IsAuthored=true;image.SourceOffset=0;image.Checksum=0;
        Assert.Throws<AcsFormatException>(()=>p.Validate());
    }
    [Fact] public void SavedSeedTamperingWithUpdatedHashIsStillRefused()
    {
        var p=New();var h=new ProjectEditHistory(p.Model);p.AddBlankImage(h,7,5);string directory=Path.Combine(root,"tampered");p.Save(directory);
        var model=p.Model;var image=model.Images[0];string file=Path.Combine(directory,image.Original.Path);byte[] raw=File.ReadAllBytes(file);raw[17]=1;
        File.WriteAllBytes(file,raw);image.Original.Sha256=ProjectStore.Hash(raw);File.WriteAllBytes(Path.Combine(directory,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(model,ProjectStore.Json));
        Assert.Throws<AcsFormatException>(()=>ProjectDocument.Open(directory));
    }
    [Fact] public void AssetNamespaceAndCaseInsensitivePathsCannotCollide()
    {
        string directory=Path.Combine(root,"collision");var p=CompilerTests.Authored(directory);
        p.Model.Sounds[0].Id="AUTHORED-IMAGE-000000";p.Model.Animations[0].Frames[1].SoundId="AUTHORED-IMAGE-000000";
        Directory.CreateDirectory(Path.Combine(directory,"images"));File.Move(Path.Combine(directory,"original.bin"),Path.Combine(directory,"images","authored-image-000001.bin"));
        p.Model.Images[0].Original.Path="images/authored-image-000001.bin";
        File.WriteAllBytes(Path.Combine(directory,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(p.Model,ProjectStore.Json));p=ProjectDocument.Open(directory);
        var h=new ProjectEditHistory(p.Model);Assert.Equal("authored-image-000002",p.AddBlankImage(h,1,1));p.Validate();
    }
    [Fact] public void TransparentKeyOutsidePaletteStillFillsExactlyAndHistoryMustOwnProject()
    {
        var p=ProjectDocument.CreateAuthored(2,1,[0x7F112233],254);var h=new ProjectEditHistory(p.Model);string id=p.AddBlankImage(h,2,1);Assert.Equal(new byte[]{254,254},Visible(p,id));
        var other=New();Assert.Throws<ArgumentException>(()=>other.AddBlankImage(h,1,1));Assert.Empty(other.Model.Images);p.Validate();
    }
}
