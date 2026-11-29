using System.Buffers.Binary;
using System.Text.Json;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

public sealed class ProjectAssetEditingTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-asset-edit-"+Guid.NewGuid().ToString("N"));
    public ProjectAssetEditingTests()=>Directory.CreateDirectory(root);
    public void Dispose()=>Directory.Delete(root,true);

    [Fact] public void PcmReplacementPreservesStableReferencesAndRoundTripsLargerThanSource()
    {
        string directory=Path.Combine(root,"project");var p=CompilerTests.Authored(directory);
        // Retain a second unsupported WAVE codec blob while replacing the first sound.
        byte[] adpcm=AudioTests.Pcm();BinaryPrimitives.WriteUInt16LittleEndian(adpcm.AsSpan(20),2);
        File.WriteAllBytes(Path.Combine(directory,"adpcm.bin"),adpcm);
        p.Model.Sounds.Add(new(){Id="adpcm",Original=new(){Path="adpcm.bin",Bytes=adpcm.Length,Sha256=ProjectStore.Hash(adpcm)}});
        File.WriteAllBytes(Path.Combine(directory,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(p.Model,ProjectStore.Json));
        p=ProjectDocument.Open(directory);
        var original=p.ReadSound(0);var snapshot=p.Snapshot();var before=p.CaptureAssetState();
        uint checksum=p.Model.Sounds[0].Checksum,offset=p.Model.Sounds[0].SourceOffset;
        byte[] pcm=AudioTests.Pcm(8000);p.ReplaceSoundPcm("sound",pcm);var after=p.CaptureAssetState();
        Assert.Equal(original,snapshot.ReadSound(0));Assert.Equal("sound",p.Model.Animations[0].Frames[1].SoundId);
        Assert.Equal(checksum,p.Model.Sounds[0].Checksum);Assert.Equal(offset,p.Model.Sounds[0].SourceOffset);
        p.RestoreAssetState(before);Assert.Equal(original,p.ReadSound(0));p.Validate();
        p.RestoreAssetState(after);Assert.Equal(pcm,p.ReadSound(0));p.Validate();
        ProjectPersistence.Save(p.Snapshot(),directory,p.OriginRevision);
        var loaded=ProjectDocument.Open(directory);Assert.Equal(pcm,loaded.ReadSound(0));
        string output=Path.Combine(root,"new.acs");AcsCompiler.Compile(loaded,output);
        Assert.Equal(pcm,AcsDocument.Open(output).ReadSound(0).ToArray());
        var character=AcsReader.ReadFile(output);var raw=File.ReadAllBytes(output);var block=character.Sounds[1].Block;
        Assert.Equal(adpcm,raw.AsSpan((int)block.Offset,(int)block.Size).ToArray());
    }

    [Fact] public void UnsupportedAudioReplacementDoesNotChangeExistingAdpcmOrHash()
    {
        string source=Path.Combine(root,"fixture.acs"),directory=Path.Combine(root,"project");
        File.WriteAllBytes(source,ProjectFixture.Create());ProjectStore.Decompile(source,directory);var p=ProjectDocument.Open(directory);
        var before=p.ReadSound(0);string hash=p.Model.Sounds[0].Original.Sha256;
        Assert.ThrowsAny<Exception>(()=>p.ReplaceSoundPcm(p.Model.Sounds[0].Id,before));
        Assert.Equal(before,p.ReadSound(0));Assert.Equal(hash,p.Model.Sounds[0].Original.Sha256);
        p.ReplaceSoundPcm(p.Model.Sounds[1].Id,AudioTests.Pcm());p.Save(Path.Combine(root,"saved"));
        Assert.Equal(before,ProjectDocument.Open(Path.Combine(root,"saved")).ReadSound(0));
    }

    [Fact] public void VisiblePixelsPreservePaddingAndOriginalProvenanceAcrossSaveCompileDecode()
    {
        string directory=Path.Combine(root,"project");var p=CompilerTests.Authored(directory);var image=p.Model.Images[0];
        byte[] original=p.ReadBlob(image.Original);var checkpoint=p.CaptureAssetState();
        p.ReplaceIndexedPixels("image",[1,0]);Assert.Equal(new byte[]{1,0,0x93,0x94},p.ReadBlob(image.Indices));
        Assert.Equal(original,p.ReadBlob(image.Original));var edited=p.CaptureAssetState();
        p.RestoreAssetState(checkpoint);Assert.Equal(new byte[]{0,1,0x93,0x94},p.ReadBlob(image.Indices));p.RestoreAssetState(edited);
        ProjectPersistence.Save(p.Snapshot(),directory,p.OriginRevision);var loaded=ProjectDocument.Open(directory);
        string output=Path.Combine(root,"pixels.acs");AcsCompiler.Compile(loaded,output);
        Assert.Equal(loaded.DecodeAnimation(0).Frames[1].ToArray(),AcsDocument.Open(output).DecodeAnimation(0).Frames[1].ToArray());
        string decompiled=Path.Combine(root,"decoded");ProjectStore.Decompile(output,decompiled);var roundTrip=ProjectDocument.Open(decompiled);
        Assert.Equal(new byte[]{1,0,0x93,0x94},roundTrip.ReadBlob(roundTrip.Model.Images[0].Indices));
    }

    [Fact] public void InvalidPixelOrUnsupportedRegionDoesNotMutateAssets()
    {
        var p=CompilerTests.Authored(Path.Combine(root,"project"));var image=p.Model.Images[0];byte[] before=p.ReadBlob(image.Indices);
        Assert.Throws<AcsFormatException>(()=>p.SetIndexedPixel("image",0,0,255));Assert.Equal(before,p.ReadBlob(image.Indices));
        Assert.Throws<ArgumentOutOfRangeException>(()=>p.SetIndexedPixel("image",2,0,0));
        Assert.Throws<ArgumentException>(()=>p.ReplaceIndexedPixels("image",[0]));
        // A suffix not proven safe by the native compiler is retained, never silently stripped by editing.
        string source=Path.Combine(root,"fixture.acs"),directory=Path.Combine(root,"regions");File.WriteAllBytes(source,ProjectFixture.Create());
        ProjectStore.Decompile(source,directory);p=ProjectDocument.Open(directory);image=p.Model.Images[0];before=p.ReadBlob(image.Indices);
        Assert.Throws<NotSupportedException>(()=>p.ValidatePixelEditing(image.Id));
        Assert.Throws<AcsFormatException>(()=>p.SetIndexedPixel(image.Id,0,0,1));Assert.Equal(before,p.ReadBlob(image.Indices));
    }

    [Fact] public void SevenSupportedMouthRecordsRoundTripWithoutScalingOrUnknownWordLoss()
    {
        string directory=Path.Combine(root,"project");var p=CompilerTests.Authored(directory);var frame=p.Model.Animations[0].Frames[1];
        foreach(var shape in Enum.GetValues<MouthShape>())p.SetMouthOverlay(0,1,shape,"image",-3,4,true);
        Assert.Equal(98,frame.MouthRecords.Length);
        BinaryPrimitives.WriteInt16LittleEndian(frame.MouthRecords.AsSpan(10),-300);
        BinaryPrimitives.WriteInt16LittleEndian(frame.MouthRecords.AsSpan(12),500);
        byte[] otherRecords=frame.MouthRecords[14..];p.SetMouthOverlay(0,1,MouthShape.Closed,"image",12,-7,false);
        Assert.Equal(otherRecords,frame.MouthRecords[14..]);var record=p.EditableMouthOverlays(0,1)[0];
        Assert.Equal(-300,record.UnknownX);Assert.Equal(500,record.UnknownY);Assert.Equal(12,record.X);Assert.Equal(-7,record.Y);
        ProjectPersistence.Save(p.Snapshot(),directory,p.OriginRevision);var loaded=ProjectDocument.Open(directory);
        string output=Path.Combine(root,"mouths.acs");AcsCompiler.Compile(loaded,output);
        Assert.Equal(frame.MouthRecords,AcsReader.ReadFile(output).Animations[0].Frames[1].MouthOverlayBytes);
        foreach(var shape in Enum.GetValues<MouthShape>())Assert.Equal(loaded.DecodeMouthFrame(0,1,shape).Bitmap.ToArray(),AcsDocument.Open(output).DecodeMouthFrame(0,1,shape).Bitmap.ToArray());
        p.RemoveMouthOverlay(0,1,MouthShape.Closed);Assert.Equal(84,frame.MouthRecords.Length);
    }

    [Fact] public void UnsupportedMouthFlagsRemainExactAndCannotBeOverwritten()
    {
        var p=CompilerTests.Authored(Path.Combine(root,"project"));var frame=p.Model.Animations[0].Frames[1];
        p.SetMouthOverlay(0,1,MouthShape.Closed,"image",0,0,false);frame.MouthRecords[5]=1;byte[] raw=frame.MouthRecords.ToArray();
        Assert.Throws<NotSupportedException>(()=>p.SetMouthOverlay(0,1,MouthShape.Closed,"image",1,2,true));
        Assert.Throws<NotSupportedException>(()=>p.RemoveMouthOverlay(0,1,MouthShape.Closed));Assert.Equal(raw,frame.MouthRecords);
    }

    [Fact] public void InvalidSoundProvenanceOffsetStillFailsAndStateIsSessionBound()
    {
        var p=CompilerTests.Authored(Path.Combine(root,"project"));
        Assert.Throws<ArgumentException>(()=>p.Snapshot().RestoreAssetState(p.CaptureAssetState()));
        p.Model.Sounds[0].SourceOffset=(uint)(p.Model.SourceBytes+1);Assert.Throws<AcsFormatException>(()=>p.Validate());
    }

    [Fact] public void AssetCheckpointsInterleaveWithDurationAndSaveHistory()
    {
        var p=CompilerTests.Authored(Path.Combine(root,"project"));var history=new ProjectEditHistory(p.Model);
        var before=p.CaptureAssetState();p.ReplaceSoundPcm("sound",AudioTests.Pcm());var after=p.CaptureAssetState();p.RestoreAssetState(before);
        Assert.True(history.ApplyMutation(-1,-1,"Replace PCM",()=>p.RestoreAssetState(after),()=>p.RestoreAssetState(before)));
        history.MarkSaved();history.SetDuration(0,1,9);history.Undo();Assert.False(history.IsDirty);
        history.Undo();Assert.True(history.IsDirty);p.Validate();history.Redo();Assert.False(history.IsDirty);
        Assert.Equal(AudioTests.Pcm(),p.ReadSound(0));history.Redo();Assert.True(history.IsDirty);Assert.Equal(9,p.Model.Animations[0].Frames[1].DurationTicks);
    }

    [Fact] public void AsymmetricTwoByTwoPixelCoordinatesAreTopDownAndPaddingRemainsBottomUp()
    {
        string directory=Path.Combine(root,"project");var p=CompilerTests.Authored(directory);var image=p.Model.Images[0];
        byte[] indices=[0,1,0x91,0x92,1,0,0x93,0x94];byte[] raw=new byte[18];
        raw[0]=1;BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(1),2);BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(3),2);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(6),8);indices.CopyTo(raw,10);
        void Write(ProjectBlob b,byte[] data){File.WriteAllBytes(Path.Combine(directory,b.Path),data);b.Bytes=data.Length;b.Sha256=ProjectStore.Hash(data);}
        image.Height=2;p.Model.Metadata.Height=2;Write(image.Original,raw);Write(image.Indices,indices);
        File.WriteAllBytes(Path.Combine(directory,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(p.Model,ProjectStore.Json));p=ProjectDocument.Open(directory);image=p.Model.Images[0];
        p.ValidatePixelEditing("image");p.SetIndexedPixel("image",0,0,2);Assert.Equal(new byte[]{0,1,0x91,0x92,2,0,0x93,0x94},p.ReadBlob(image.Indices));
        p.ReplaceIndexedPixels("image",[0,1,2,0]);Assert.Equal(new byte[]{2,0,0x91,0x92,0,1,0x93,0x94},p.ReadBlob(image.Indices));
        ProjectPersistence.Save(p.Snapshot(),directory,p.OriginRevision);var loaded=ProjectDocument.Open(directory);
        byte[] expected=[255,0,0,255,0,255,0,255,0,0,0,0,255,0,0,255];Assert.Equal(expected,loaded.DecodeAnimation(0).Frames[1].ToArray());
        string output=Path.Combine(root,"asymmetric.acs");AcsCompiler.Compile(loaded,output);Assert.Equal(expected,AcsDocument.Open(output).DecodeAnimation(0).Frames[1].ToArray());
    }

    [Theory]
    [InlineData("base",true)] [InlineData("existing-overlay",true)] [InlineData("new-overlay",true)]
    [InlineData("base",false)] [InlineData("existing-overlay",false)] [InlineData("new-overlay",false)]
    public void MouthEditingKeepsRetainedAuxiliaryRegionsAndUnknownSuffixesVerbatim(string location,bool region)
    {
        string directory=Path.Combine(root,"project");var p=CompilerTests.Authored(directory);var first=p.Model.Images[0];
        ProjectBlob Blob(string path,byte[] data){File.WriteAllBytes(Path.Combine(directory,path),data);return new(){Path=path,Bytes=data.Length,Sha256=ProjectStore.Hash(data)};}
        p.Model.Images.Add(new(){Id="overlay",Width=first.Width,Height=first.Height,Original=Blob("overlay-original.bin",p.ReadBlob(first.Original)),Indices=Blob("overlay-indices.bin",p.ReadBlob(first.Indices))});
        // Reopen so the immutable private blob map includes the added independent fixture asset.
        File.WriteAllBytes(Path.Combine(directory,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(p.Model,ProjectStore.Json));p=ProjectDocument.Open(directory);
        if(location=="existing-overlay")p.SetMouthOverlay(0,1,MouthShape.Closed,"overlay",-3,4,true);
        var target=p.Model.Images[location=="base"?0:1];byte[] raw=p.ReadBlob(target.Original),suffix;
        if(region)
        {
            // A bounded pointer-free RGNDATA rectangle envelope, rather than merely a nonzero flag.
            byte[] expanded=new byte[48];
            foreach(var pair in new[]{(0,32u),(4,1u),(8,1u),(12,16u),(24,2u),(28,1u),(40,2u),(44,1u)})BinaryPrimitives.WriteUInt32LittleEndian(expanded.AsSpan(pair.Item1),pair.Item2);
            byte[] packed=AcsImageEncoder.Encode(expanded);suffix=new byte[8+packed.Length];
            BinaryPrimitives.WriteUInt32LittleEndian(suffix,(uint)packed.Length);BinaryPrimitives.WriteUInt32LittleEndian(suffix.AsSpan(4),(uint)expanded.Length);packed.CopyTo(suffix,8);
        }
        else suffix=[0xde,0xad];
        byte[] retained=raw.Concat(suffix).ToArray();File.WriteAllBytes(Path.Combine(directory,target.Original.Path),retained);
        target.Original.Bytes=retained.Length;target.Original.Sha256=ProjectStore.Hash(retained);
        File.WriteAllBytes(Path.Combine(directory,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(p.Model,ProjectStore.Json));p=ProjectDocument.Open(directory);
        byte[] before=JsonSerializer.SerializeToUtf8Bytes(p.Model,ProjectStore.Json),mouth=p.Model.Animations[0].Frames[1].MouthRecords.ToArray();
        // Gate L: mouth records only reference images, so region/mask/unknown suffix bytes stay byte-exact and editing is allowed.
        p.SetMouthOverlay(0,1,MouthShape.Closed,"overlay",12,-7,false);
        var closed=p.EditableMouthOverlays(0,1).Single(r=>r.Type==(byte)MouthShape.Closed);
        Assert.Equal((12,-7,0,1),((int)closed.X,(int)closed.Y,(int)closed.ReplaceFlag,(int)closed.Image));
        Assert.Equal(retained,p.ReadBlob(p.Model.Images[location=="base"?0:1].Original));
        string output=Path.Combine(root,"mouth-"+location+region+".acs");
        if(!region)
        {
            // This fixture's image pixels differ from its source block, and an unknown suffix cannot be regenerated: Compile refuses, nothing is written.
            Assert.Equal("compiler-unsupported",Assert.Throws<AcsFormatException>(()=>AcsCompiler.Compile(p,output)).Code);Assert.False(File.Exists(output));
        }
        else
        {
            AcsCompiler.Compile(p,output);Assert.True(CompilationComparison.Compare(p,output).Equal);
        }
        p.RemoveMouthOverlay(0,1,MouthShape.Closed);Assert.Equal(retained,p.ReadBlob(p.Model.Images[location=="base"?0:1].Original));
        _=before;_=mouth;
    }

    [Fact] public void MouthEditingAllowsExplicitEmptyRegionEnvelope()
    {
        string directory=Path.Combine(root,"project");var p=CompilerTests.Authored(directory);var image=p.Model.Images[0];
        byte[] raw=p.ReadBlob(image.Original).Concat(new byte[8]).ToArray();File.WriteAllBytes(Path.Combine(directory,image.Original.Path),raw);
        image.Original.Bytes=raw.Length;image.Original.Sha256=ProjectStore.Hash(raw);
        File.WriteAllBytes(Path.Combine(directory,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(p.Model,ProjectStore.Json));p=ProjectDocument.Open(directory);
        p.SetMouthOverlay(0,1,MouthShape.Closed,"image",1,-1,true);Assert.Single(p.EditableMouthOverlays(0,1));
    }
}
