using System.Buffers.Binary;
using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

public sealed class RegionPixelEditorTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-region-pixel-ui-"+Guid.NewGuid().ToString("N"));
    public RegionPixelEditorTests()=>Directory.CreateDirectory(root);
    public void Dispose()=>Directory.Delete(root,true);
    static byte[] BitmapBytes(BitmapSource bitmap)
    {
        int stride=(bitmap.PixelWidth*bitmap.Format.BitsPerPixel+7)/8;var bytes=new byte[stride*bitmap.PixelHeight];bitmap.CopyPixels(bytes,stride,0);return bytes;
    }
    static async Task Select(CharacterEditorViewModel vm,int animation,int frame,int layer=0)
    {
        vm.SelectedAnimationIndex=animation;await vm.SelectionTask;vm.SelectedFrameIndex=frame;vm.SelectedLayerIndex=layer;
    }
    string Synthetic(bool mismatch=false)
    {
        string directory=Path.Combine(root,mismatch?"mismatch":"shared");Directory.CreateDirectory(directory);
        ProjectBlob Blob(string path,byte[] bytes){File.WriteAllBytes(Path.Combine(directory,path),bytes);return new(){Path=path,Bytes=bytes.Length,Sha256=ProjectStore.Hash(bytes)};}
        byte[] indices=[0,0,0,0xa1,0,1,0,0xa2,0,0,0,0xa3];
        byte[] silhouette=mismatch?Enumerable.Repeat((byte)1,12).ToArray():indices;
        byte[] suffix=AuxiliaryImageRegion.Encode(silhouette,3,3,0),raw=new byte[10+indices.Length+suffix.Length];raw[0]=1;
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(1),3);BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(3),3);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(6),(uint)indices.Length);indices.CopyTo(raw,10);suffix.CopyTo(raw,10+indices.Length);
        var model=new CharacterProject{SourceSha256=new string('0',64),SourceBytes=4096,
            Metadata=new(){Major=2,Minor=1,Width=3,Height=3,TransparentIndex=0,Palette=[0x7f000000,0x8fff0000,0x9f00ff00]},
            Animations=[new(){Name="First",StoredName="FIRST",ReturnType=2,Frames=[new(){DurationTicks=5,ExitFrame=-1,Layers=[new(){ImageId="shared"}]},new(){DurationTicks=6,ExitFrame=-1,Layers=[new(){ImageId="shared"}]}]},
                        new(){Name="Second",StoredName="SECOND",ReturnType=2,Frames=[new(){DurationTicks=7,ExitFrame=-1,Layers=[new(){ImageId="shared"}]},new(){DurationTicks=8,ExitFrame=-1,Layers=[new(){ImageId="other"}]}]}]};
        model.Images.Add(new(){Id="shared",Width=3,Height=3,Original=Blob("shared.bin",raw),Indices=Blob("shared.indices",indices)});
        model.Images.Add(new(){Id="other",Width=3,Height=3,Original=Blob("other.bin",raw),Indices=Blob("other.indices",indices)});
        File.WriteAllBytes(Path.Combine(directory,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(model,ProjectStore.Json));return directory;
    }

    [UiFact]public async Task SharedRegionAssetRefreshesEveryUseAndSaveCheckpointSurvivesReopen()
    {
        string directory=Synthetic();var original=ProjectDocument.Open(directory);
        byte[] sourceOriginal=original.ReadBlob(original.Model.Images[0].Original),other=original.ReadBlob(original.Model.Images[1].Indices);
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(directory);Assert.True(vm.IsProject,vm.FileStatus);
        await Select(vm,0,0);Assert.True(vm.CanOpenPixelEditor,vm.PixelEditorHint);
        Assert.Contains("Geometric transparency region",vm.PixelEditorHint);Assert.Contains("native Agent mask behavior is unverified",vm.PixelEditorHint);
        var session=Assert.IsType<PixelEditorSession>(vm.CreatePixelEditorSession());Assert.Equal("shared",session.ImageId);
        Assert.Equal(original.Model.Metadata.Palette,session.Palette);
        byte[] before=session.ReadPixels(),changed=before.ToArray();changed[0]=2;
        byte[] previewBefore=BitmapBytes(Assert.IsAssignableFrom<BitmapSource>(vm.CurrentImage));
        byte[] thumbnailBefore=BitmapBytes(Assert.IsAssignableFrom<BitmapSource>(vm.LayerRows[0].Thumbnail));
        Assert.True(await session.ApplyStroke(changed));Assert.True(vm.IsDirty);Assert.Equal(changed,session.ReadPixels());
        Assert.False(previewBefore.SequenceEqual(BitmapBytes(Assert.IsAssignableFrom<BitmapSource>(vm.CurrentImage))));
        Assert.False(thumbnailBefore.SequenceEqual(BitmapBytes(Assert.IsAssignableFrom<BitmapSource>(vm.LayerRows[0].Thumbnail))));
        foreach(var use in new[]{(Animation:0,Frame:0),(Animation:0,Frame:1),(Animation:1,Frame:0)})
        {
            await Select(vm,use.Animation,use.Frame);Assert.Equal("shared",vm.LayerRows[0].ImageId);
            Assert.Equal(changed,vm.CreatePixelEditorSession()!.ReadPixels());
            Assert.Equal(BitmapBytes(vm.CurrentImage!),BitmapBytes(vm.LayerRows[0].Thumbnail!));
            Assert.Equal(BitmapBytes(vm.CurrentImage!),BitmapBytes(vm.FrameRows[use.Frame].Thumbnail!));
        }
        await Select(vm,1,1);Assert.Equal("other",vm.LayerRows[0].ImageId);Assert.Equal(before,vm.CreatePixelEditorSession()!.ReadPixels());
        await Select(vm,0,0);await session.NavigateHistory(false);Assert.False(vm.IsDirty);Assert.Equal(before,session.ReadPixels());
        Assert.Equal(previewBefore,BitmapBytes(vm.CurrentImage!));
        await session.NavigateHistory(true);Assert.True(vm.IsDirty);Assert.Equal(changed,session.ReadPixels());
        Assert.True(await vm.SaveAsync(),vm.FileStatus);Assert.False(vm.IsDirty);Assert.Equal(Path.GetFullPath(directory),vm.ProjectDirectory);
        await session.NavigateHistory(false);Assert.True(vm.IsDirty);await session.NavigateHistory(true);Assert.False(vm.IsDirty);
        var saved=ProjectDocument.Open(directory);Assert.Equal(sourceOriginal,saved.ReadBlob(saved.Model.Images[0].Original));Assert.Equal(other,saved.ReadBlob(saved.Model.Images[1].Indices));
        byte[] padded=saved.ReadBlob(saved.Model.Images[0].Indices);Assert.Equal(0xa1,padded[3]);Assert.Equal(0xa2,padded[7]);Assert.Equal(0xa3,padded[11]);
        using var fresh=new CharacterEditorViewModel();await fresh.OpenProjectAsync(directory);await Select(fresh,0,0);
        Assert.Equal("shared",fresh.CreatePixelEditorSession()!.ImageId);Assert.Equal(changed,fresh.CreatePixelEditorSession()!.ReadPixels());Assert.False(fresh.IsDirty);Assert.False(fresh.UndoCommand.CanExecute(null));
    }

    [UiFact]public async Task SourceRegionCoverageMismatchRemainsDisabledAndCannotMutateAsset()
    {
        string directory=Synthetic(true);var project=ProjectDocument.Open(directory);var image=project.Model.Images[0];
        byte[] before=project.ReadBlob(image.Indices),provenance=project.ReadBlob(image.Original);
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(directory);await Select(vm,0,0);
        Assert.False(vm.CanOpenPixelEditor);Assert.Contains("does not match",vm.PixelEditorHint);Assert.Contains("read-only",vm.PixelEditorHint);
        Assert.Null(vm.CreatePixelEditorSession());Assert.False(vm.IsDirty);Assert.False(vm.UndoCommand.CanExecute(null));
        Assert.Equal(before,project.ReadBlob(image.Indices));Assert.Equal(provenance,project.ReadBlob(image.Original));
        byte[] changed=new byte[9];changed[0]=2;
        Assert.Throws<AcsFormatException>(()=>project.ReplaceIndexedPixels("shared",changed));
        Assert.Equal(before,project.ReadBlob(image.Indices));Assert.Equal(provenance,project.ReadBlob(image.Original));
    }

    [LocalCorpusFact]public async Task GenuineGenieAndMerlinRegionSessionsEditSaveAndReopenWithExactIdentity()
    {
        string corpus=Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        foreach(string name in new[]{"Genie","Merlin"})
        {
            string source=Path.Combine(corpus,"Best",name+".acs"),directory=Path.Combine(root,name);
            string sourceHash=ProjectStore.Hash(File.ReadAllBytes(source));ProjectStore.Decompile(source,directory);var baseline=ProjectDocument.Open(directory);
            int animation=name=="Genie"?baseline.Model.Animations.FindIndex(a=>a.Name=="Show"):0,frame=name=="Genie"?6:0;
            string id=baseline.Model.Animations[animation].Frames[frame].Layers[0].ImageId;
            if(name=="Genie")Assert.Equal("image-000092",id);
            var image=baseline.Model.Images.Single(i=>i.Id==id);Assert.True(baseline.HasPixelEditingRegion(id));
            var indexHashes=baseline.Model.Images.ToDictionary(i=>i.Id,i=>ProjectStore.Hash(baseline.ReadBlob(i.Indices)));
            var originalHashes=baseline.Model.Images.ToDictionary(i=>i.Id,i=>ProjectStore.Hash(baseline.ReadBlob(i.Original)));
            using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(directory);Assert.True(vm.IsProject,vm.FileStatus);await Select(vm,animation,frame);
            Assert.Equal(id,vm.LayerRows[0].ImageId);Assert.True(vm.CanOpenPixelEditor,vm.PixelEditorHint);
            Assert.Contains("region will be regenerated",vm.PixelEditorHint);
            var session=Assert.IsType<PixelEditorSession>(vm.CreatePixelEditorSession());Assert.Equal(id,session.ImageId);
            byte[] before=session.ReadPixels(),changed=before.ToArray();changed[0]=before[0]==session.TransparentIndex?(byte)(session.TransparentIndex==0?1:0):session.TransparentIndex;
            Assert.True(await session.ApplyStroke(changed));Assert.True(vm.IsDirty);Assert.Equal(changed,session.ReadPixels());
            Assert.Equal(id,vm.LayerRows[0].ImageId);Assert.Equal(frame,vm.SelectedFrameIndex);
            await session.NavigateHistory(false);Assert.False(vm.IsDirty);Assert.Equal(before,session.ReadPixels());
            await session.NavigateHistory(true);Assert.True(vm.IsDirty);Assert.True(await vm.SaveAsync(),vm.FileStatus);Assert.False(vm.IsDirty);
            await session.NavigateHistory(false);Assert.True(vm.IsDirty);await session.NavigateHistory(true);Assert.False(vm.IsDirty);
            using var fresh=new CharacterEditorViewModel();await fresh.OpenProjectAsync(directory);await Select(fresh,animation,frame);
            Assert.True(fresh.CanOpenPixelEditor,fresh.PixelEditorHint);Assert.Equal(id,fresh.CreatePixelEditorSession()!.ImageId);Assert.Equal(changed,fresh.CreatePixelEditorSession()!.ReadPixels());Assert.False(fresh.IsDirty);
            var saved=ProjectDocument.Open(directory);
            foreach(var asset in saved.Model.Images)
            {
                Assert.Equal(originalHashes[asset.Id],ProjectStore.Hash(saved.ReadBlob(asset.Original)));
                if(asset.Id!=id)Assert.Equal(indexHashes[asset.Id],ProjectStore.Hash(saved.ReadBlob(asset.Indices)));
            }
            Assert.NotEqual(indexHashes[id],ProjectStore.Hash(saved.ReadBlob(saved.Model.Images.Single(i=>i.Id==id).Indices)));
            Assert.Equal(sourceHash,ProjectStore.Hash(File.ReadAllBytes(source)));
        }
    }
}
