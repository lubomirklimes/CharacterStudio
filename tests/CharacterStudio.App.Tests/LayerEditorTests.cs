using System.IO;
using System.Text.Json;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

public sealed class LayerEditorTests:IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-layer-ui-"+Guid.NewGuid().ToString("N"));
    public LayerEditorTests()
    {
        Directory.CreateDirectory(root);
        ProjectBlob Blob(string path,byte[] bytes){File.WriteAllBytes(Path.Combine(root,path),bytes);return new(){Path=path,Bytes=bytes.Length,Sha256=ProjectStore.Hash(bytes)};}
        var model=new CharacterProject{SourceSha256=new string('0',64),SourceBytes=96,Metadata=new(){Major=2,Minor=1,Width=2,Height=1,TransparentIndex=0,Palette=[0,0x00ff0000]},
            Animations=[new(){Name="Greet",StoredName="GREET",ReturnType=2,Frames=[new(){DurationTicks=5,ExitFrame=-2,Layers=[new(){ImageId="image"}]},new(){DurationTicks=0,ExitFrame=-1}]}]};
        model.Images.Add(new(){Id="image",Width=2,Height=1,Original=Blob("original.bin",[1,2,0,1,0,0,4,0,0,0,1,0,0,0]),Indices=Blob("indices.bin",[1,0,0,0])});
        File.WriteAllBytes(Path.Combine(root,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(model,ProjectStore.Json));
    }
    public void Dispose()=>Directory.Delete(root,true);
    [UiFact]public async Task PlacementAndStructureShareHistoryAndSaveCheckpoint()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(root);
        Assert.Single(vm.LayerRows);Assert.NotNull(vm.LayerRows[0].Thumbnail);Assert.NotNull(vm.FrameRows[0].Thumbnail);Assert.Equal(50,vm.FrameRows[1].StartMs);
        vm.LayerXText="-1";vm.LayerYText="1";Assert.True(vm.HasPendingLayerEdit);Assert.False(await vm.SaveAsync());
        vm.ApplyLayerCommand.Execute(null);await vm.EditorTask;Assert.True(vm.IsDirty);Assert.False(vm.HasPendingLayerEdit);Assert.Equal(-1,vm.LayerRows[0].X);
        vm.DuplicateLayerCommand.Execute(null);await vm.EditorTask;Assert.Equal(2,vm.LayerRows.Length);Assert.Equal(1,vm.SelectedLayerIndex);
        vm.LayerXText="0";vm.ApplyLayerCommand.Execute(null);await vm.EditorTask;
        vm.LayerUpCommand.Execute(null);await vm.EditorTask;Assert.Equal(0,vm.SelectedLayerIndex);
        Assert.True(await vm.SaveAsync());Assert.False(vm.IsDirty);
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.True(vm.IsDirty);vm.RedoCommand.Execute(null);await vm.EditorTask;Assert.False(vm.IsDirty);
        var saved=ProjectDocument.Open(root);Assert.Equal(2,saved.Model.Animations[0].Frames[0].Layers.Count);Assert.Equal(0,saved.Model.Animations[0].Frames[0].Layers[0].X);Assert.Equal(-1,saved.Model.Animations[0].Frames[0].Layers[1].X);
        vm.SelectedFrameIndex=1;Assert.Empty(vm.LayerRows);vm.AddLayerCommand.Execute(null);await vm.EditorTask;Assert.Single(vm.LayerRows);
        vm.RemoveLayerCommand.Execute(null);await vm.EditorTask;Assert.Empty(vm.LayerRows);
    }
}
