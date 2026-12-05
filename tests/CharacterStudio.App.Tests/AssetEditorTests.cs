using System.Buffers.Binary;
using System.IO;
using System.Text.Json;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

// Enable as .cs only together with InitializeAssetEditing and global mouth-draft integration.
public sealed class AssetEditorTests:IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-asset-ui-"+Guid.NewGuid().ToString("N"));
    readonly string projectDirectory;
    static readonly byte[] OriginalSound=[0x52,0x49,0x46,0x46,0xff,0,2,7];
    public AssetEditorTests()
    {
        Directory.CreateDirectory(root);projectDirectory=Path.Combine(root,"project");Directory.CreateDirectory(projectDirectory);
        ProjectBlob Blob(string path,byte[] data){File.WriteAllBytes(Path.Combine(projectDirectory,path),data);return new(){Path=path,Bytes=data.Length,Sha256=ProjectStore.Hash(data)};}
        byte[] indices=[0,1,0x91,0x92,1,0,0x93,0x94];byte[] original=new byte[18];original[0]=1;
        BinaryPrimitives.WriteUInt16LittleEndian(original.AsSpan(1),2);BinaryPrimitives.WriteUInt16LittleEndian(original.AsSpan(3),2);
        BinaryPrimitives.WriteUInt32LittleEndian(original.AsSpan(6),8);indices.CopyTo(original,10);
        var model=new CharacterProject{SourceSha256=new string('0',64),SourceBytes=96,Metadata=new(){Major=2,Minor=1,Style=HeaderConventions.AuthoredStyle,Width=2,Height=2,TransparentIndex=2,Palette=[0x00ff0000,0x0000ff00,0x000000ff]},
            States=[new(){Name="Showing",Animations=["Greet"]}],
            Animations=[new(){Name="Greet",StoredName="GREET",ReturnType=2,Frames=[new(){DurationTicks=5,ExitFrame=-2,SoundId="sound",Layers=[new(){ImageId="image"}]},new(){DurationTicks=1,ExitFrame=-1}]}]};
        model.Images.Add(new(){Id="image",Width=2,Height=2,Checksum=123,Original=Blob("original.bin",original),Indices=Blob("indices.bin",indices)});
        model.Sounds.Add(new(){Id="sound",Checksum=456,Original=Blob("sound.bin",OriginalSound)});
        File.WriteAllBytes(Path.Combine(projectDirectory,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(model,ProjectStore.Json));
    }
    public void Dispose()=>Directory.Delete(root,true);
    void ChangeFixture(Action<CharacterProject> change)
    {
        string path=Path.Combine(projectDirectory,ProjectStore.ManifestName);
        var model=JsonSerializer.Deserialize<CharacterProject>(File.ReadAllBytes(path),ProjectStore.Json)!;
        change(model);File.WriteAllBytes(path,JsonSerializer.SerializeToUtf8Bytes(model,ProjectStore.Json));
    }
    [UiFact]public async Task PixelAvailabilityExplainsProjectSelectionDraftAndRawAcsStates()
    {
        using var vm=new CharacterEditorViewModel();Assert.False(vm.CanOpenPixelEditor);Assert.Contains("Open an editable project",vm.PixelEditorHint);
        Assert.Null(vm.CreatePixelEditorSession());
        await vm.OpenProjectAsync(projectDirectory);Assert.True(vm.CanOpenPixelEditor);
        var notifications=new List<string?>();vm.PropertyChanged+=(_,e)=>notifications.Add(e.PropertyName);
        vm.SelectedLayerIndex=-1;Assert.False(vm.CanOpenPixelEditor);Assert.Contains("Select a layer",vm.PixelEditorHint);
        Assert.Contains(nameof(vm.PixelEditorHint),notifications);
        vm.SelectedLayerIndex=0;vm.LayerXText="7";Assert.False(vm.CanOpenPixelEditor);Assert.Contains("pending drafts",vm.PixelEditorHint);
        vm.LayerXText="0";Assert.True(vm.CanOpenPixelEditor);
        vm.SelectedFrameIndex=1;Assert.False(vm.CanOpenPixelEditor);Assert.Contains("Select a layer",vm.PixelEditorHint);
        vm.SelectedFrameIndex=0;
        string raw=Path.Combine(root,"readonly.acs");AcsCompiler.Compile(ProjectDocument.Open(projectDirectory),raw);
        await vm.OpenAsync(raw);Assert.False(vm.CanOpenPixelEditor);Assert.Contains("Raw ACS is read-only",vm.PixelEditorHint);Assert.Null(vm.CreatePixelEditorSession());Assert.False(vm.IsDirty);
    }
    [UiTheory][InlineData(0,true)][InlineData(8,true)][InlineData(1,false)][InlineData(12,false)]
    public async Task PixelAvailabilityPreflightsOriginalSuffixWithoutChangingBytes(int suffixLength,bool supported)
    {
        ChangeFixture(model=>
        {
            var image=model.Images[0];string path=Path.Combine(projectDirectory,image.Original.Path);
            byte[] raw=File.ReadAllBytes(path).Concat(new byte[suffixLength]).ToArray();
            if(suffixLength==12)raw[^1]=1;
            File.WriteAllBytes(path,raw);image.Original.Bytes=raw.Length;image.Original.Sha256=ProjectStore.Hash(raw);
        });
        byte[] before=File.ReadAllBytes(Path.Combine(projectDirectory,"original.bin"));
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(projectDirectory);
        Assert.Equal(supported,vm.CanOpenPixelEditor);
        if(supported)Assert.NotNull(vm.CreatePixelEditorSession());
        else {Assert.Contains("retained auxiliary masks/regions or unknown image suffix",vm.PixelEditorHint);Assert.Null(vm.CreatePixelEditorSession());Assert.Equal(vm.PixelEditorUnavailableReason,vm.AssetEditStatus);}
        Assert.False(vm.IsDirty);Assert.Equal(before,File.ReadAllBytes(Path.Combine(projectDirectory,"original.bin")));
    }
    [UiFact]public async Task PixelSessionUsesAppliedSelectedLayerIdentityAndAcceptsImagesAbove256()
    {
        ChangeFixture(model=>
        {
            var first=model.Images[0];
            ProjectBlob Copy(ProjectBlob blob,string path)
            {
                File.Copy(Path.Combine(projectDirectory,blob.Path),Path.Combine(projectDirectory,path));
                return new(){Path=path,Bytes=blob.Bytes,Sha256=blob.Sha256};
            }
            model.Images.Add(new(){Id="second",Width=first.Width,Height=first.Height,Original=Copy(first.Original,"second.bin"),Indices=Copy(first.Indices,"second.indices")});
            model.Animations[0].Frames[0].Layers.Add(new(){ImageId="second"});
        });
        using(var vm=new CharacterEditorViewModel())
        {
            await vm.OpenProjectAsync(projectDirectory);Assert.Equal("image",vm.CreatePixelEditorSession()!.ImageId);
            vm.SelectedLayerIndex=1;Assert.Equal("second",vm.CreatePixelEditorSession()!.ImageId);
            vm.LayerImageId="image";Assert.False(vm.CanOpenPixelEditor);Assert.Null(vm.CreatePixelEditorSession());
            vm.LayerImageId="second";Assert.Equal("second",vm.CreatePixelEditorSession()!.ImageId);
        }
        ChangeFixture(model=>
        {
            model.SourceBytes=4096;model.Metadata.Width=257;var image=model.Images[0];image.Width=257;
            byte[] indices=new byte[260*2],raw=new byte[10+indices.Length];raw[0]=1;
            BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(1),257);BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(3),2);BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(6),(uint)indices.Length);
            File.WriteAllBytes(Path.Combine(projectDirectory,image.Original.Path),raw);image.Original.Bytes=raw.Length;image.Original.Sha256=ProjectStore.Hash(raw);
            File.WriteAllBytes(Path.Combine(projectDirectory,image.Indices.Path),indices);image.Indices.Bytes=indices.Length;image.Indices.Sha256=ProjectStore.Hash(indices);
            model.Images.RemoveAt(1);model.Animations[0].Frames[0].Layers.RemoveAt(1);
        });
        using var oversized=new CharacterEditorViewModel();await oversized.OpenProjectAsync(projectDirectory);
        // 257 × 2 was refused by the former 256-pixel editor limit; images up to the authoring limit (2048) are now editable.
        // Larger images cannot exist in a project (ProjectLimits.MaxDimension), so no refusal is reachable through the project.
        Assert.True(oversized.CanOpenPixelEditor,oversized.PixelEditorHint);var large=oversized.CreatePixelEditorSession()!;Assert.Equal((257,2),(large.Width,large.Height));Assert.False(oversized.IsDirty);
    }
    static byte[] Pcm()
    {
        using var stream=new MemoryStream();using var w=new BinaryWriter(stream);w.Write("RIFF"u8);w.Write(836);w.Write("WAVEfmt "u8);
        w.Write(16);w.Write((ushort)1);w.Write((ushort)1);w.Write(8000);w.Write(8000);w.Write((ushort)1);w.Write((ushort)8);w.Write("data"u8);w.Write(800);w.Write(new byte[800]);return stream.ToArray();
    }

    [UiFact]public async Task PcmReplacementUsesSharedHistoryAndPreservesSaveCheckpoint()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(projectDirectory);
        Assert.Equal("sound",vm.ReplacementSoundId);Assert.True(vm.CanReplaceSoundAsset);
        Assert.True(await vm.ReplaceSoundAssetAsync("sound",Pcm()));Assert.True(vm.IsDirty);
        Assert.True(await vm.SaveAsync());Assert.False(vm.IsDirty);
        var saved=ProjectDocument.Open(projectDirectory);Assert.Equal(Pcm(),saved.ReadSound(0));Assert.Equal("sound",saved.Model.Animations[0].Frames[0].SoundId);
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.True(vm.IsDirty);
        vm.RedoCommand.Execute(null);await vm.EditorTask;Assert.False(vm.IsDirty);
        Assert.False(await vm.ReplaceSoundAssetAsync("sound",new byte[1024*1024+1]));Assert.False(vm.IsDirty);
        string output=Path.Combine(root,"sound.acs");AcsCompiler.Compile(saved,output);Assert.Equal(Pcm(),AcsDocument.Open(output).ReadSound(0).ToArray());
    }

    [UiFact]public async Task PixelStrokeUsesTopDownIndicesOneUndoAndKeepsPaddingThroughSaveCompile()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(projectDirectory);
        var session=Assert.IsType<PixelEditorSession>(vm.CreatePixelEditorSession());Assert.Equal(new byte[]{1,0,0,1},session.ReadPixels());
        vm.DurationTicksText="bad";Assert.Null(vm.CreatePixelEditorSession());Assert.False(await session.ApplyStroke([0,1,2,0]));
        Assert.False(vm.IsDirty);vm.DurationTicksText="5";
        Assert.True(await session.ApplyStroke([0,1,2,0]));Assert.True(vm.IsDirty);Assert.Equal(new byte[]{0,1,2,0},session.ReadPixels());
        await session.NavigateHistory(false);Assert.False(vm.IsDirty);Assert.Equal(new byte[]{1,0,0,1},session.ReadPixels());
        await session.NavigateHistory(true);Assert.True(vm.IsDirty);Assert.True(await vm.SaveAsync());Assert.False(vm.IsDirty);
        var saved=ProjectDocument.Open(projectDirectory);Assert.Equal(new byte[]{2,0,0x91,0x92,0,1,0x93,0x94},saved.ReadBlob(saved.Model.Images[0].Indices));
        string output=Path.Combine(root,"pixels.acs");AcsCompiler.Compile(saved,output);
        Assert.Equal(saved.DecodeAnimation(0).Frames[0].ToArray(),AcsDocument.Open(output).DecodeAnimation(0).Frames[0].ToArray());
        Assert.Equal(OriginalSound,saved.ReadSound(0));
    }

    [UiFact]public async Task SevenMouthShapesBlockDraftSavingAndShareUndoRemoveSaveCompile()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(projectDirectory);
        foreach(var shape in Enum.GetValues<MouthShape>())
        {
            vm.MouthEditorShape=shape;vm.MouthEditorX="-1";vm.MouthEditorY="1";vm.MouthEditorReplace=true;
            Assert.True(vm.HasPendingMouthEdit);Assert.True(vm.HasPendingEdits);Assert.False(await vm.SaveAsync());Assert.False(vm.CanOpenPixelEditor);
            Assert.True(vm.ApplyMouthEditorCommand.CanExecute(null));vm.ApplyMouthEditorCommand.Execute(null);await vm.EditorTask;
            Assert.False(vm.HasPendingMouthEdit);Assert.True(vm.IsDirty);
        }
        Assert.True(await vm.SaveAsync());Assert.False(vm.IsDirty);var saved=ProjectDocument.Open(projectDirectory);
        Assert.Equal(98,saved.Model.Animations[0].Frames[0].MouthRecords.Length);
        vm.RemoveMouthEditorCommand.Execute(null);await vm.EditorTask;Assert.True(vm.IsDirty);
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.False(vm.IsDirty);
        string output=Path.Combine(root,"mouths.acs");AcsCompiler.Compile(saved,output);var compiled=AcsDocument.Open(output);
        foreach(var shape in Enum.GetValues<MouthShape>())Assert.Equal(saved.DecodeMouthFrame(0,0,shape).Bitmap.ToArray(),compiled.DecodeMouthFrame(0,0,shape).Bitmap.ToArray());
        vm.SelectedFrameIndex=1;Assert.False(vm.ApplyMouthEditorCommand.CanExecute(null));
    }
}
