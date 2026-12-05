using System.IO;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

public sealed class ImageAuthoringTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-image-authoring-"+Guid.NewGuid().ToString("N"));
    static readonly uint[] Palette=[0xA0000000,0xB0E84432,0xC0E84432,0xD0A6B8CC,0xE02FBA90];
    public ImageAuthoringTests()=>Directory.CreateDirectory(root);
    public void Dispose()=>Directory.Delete(root,true);
    string Seed()
    {
        string path=Path.Combine(root,"project");ProjectDocument.CreateAuthored(7,5,Palette,3).Save(path);return path;
    }
    [UiFact]public async Task ImageLibraryCreatesIndependentAssetsAssignsExplicitlyAndUsesGlobalHistory()
    {
        string path=Seed();using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(path);
        Assert.True(vm.CanManageImages);Assert.Empty(vm.ImageAssets());Assert.False(vm.IsDirty);
        string blank=await vm.CreateBlankImageAsync(7,5);Assert.Single(vm.ImageAssets());Assert.Empty(vm.LayerRows);
        Assert.Equal(0,vm.ImageAssets()[0].Uses);Assert.True(vm.IsDirty);
        var session=Assert.IsType<PixelEditorSession>(vm.CreateAssetPixelEditorSession(blank));Assert.All(session.ReadPixels(),p=>Assert.Equal(3,p));
        byte[] pixels=session.ReadPixels();pixels[0]=0;pixels[9]=2;pixels[34]=4;Assert.True(await session.ApplyStroke(pixels));
        string copy=await vm.DuplicateImageAsync(blank);Assert.NotEqual(blank,copy);Assert.Empty(vm.LayerRows);
        var other=vm.CreateAssetPixelEditorSession(copy)!;Assert.Equal(pixels,other.ReadPixels());
        await vm.UseImageOnLayerAsync(copy);Assert.Equal(copy,Assert.Single(vm.LayerRows).ImageId);
        Assert.Equal(1,vm.ImageAssets().Single(i=>i.Id==copy).Uses);Assert.Equal(0,vm.ImageAssets().Single(i=>i.Id==blank).Uses);
        Assert.True(await vm.SaveAsync());Assert.False(vm.IsDirty);
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.Empty(vm.LayerRows);Assert.True(vm.IsDirty);
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.Single(vm.ImageAssets());
        vm.RedoCommand.Execute(null);await vm.EditorTask;Assert.Equal(pixels,vm.CreateAssetPixelEditorSession(copy)!.ReadPixels());
        vm.RedoCommand.Execute(null);await vm.EditorTask;Assert.False(vm.IsDirty);Assert.Equal(copy,Assert.Single(vm.LayerRows).ImageId);
        using var fresh=new CharacterEditorViewModel();await fresh.OpenProjectAsync(path);Assert.False(fresh.UndoCommand.CanExecute(null));
        Assert.Equal(pixels,fresh.CreatePixelEditorSession()!.ReadPixels());Assert.Equal(Palette,fresh.ImagePalette().Palette);
    }
    [UiFact]public async Task PngRejectionAndPaletteMismatchDoNotAllocateIdsOrMutateHistory()
    {
        string path=Seed();using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(path);
        var partial=new RgbaBitmap(1,1,[0xE8,0x44,0x32,127]);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>vm.ImportImageAsync(partial,Palette,3));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>vm.ImportImageAsync(new(1,1,[0,0,0,255]),Palette,0));
        Assert.Empty(vm.ImageAssets());Assert.False(vm.IsDirty);Assert.False(vm.UndoCommand.CanExecute(null));
        string id=await vm.ImportImageAsync(new(3,1,[0,0,0,255,0xE8,0x44,0x32,255,77,66,55,0]),Palette,3);
        Assert.Equal("authored-image-000000",id);Assert.Equal(new byte[]{0,1,3},vm.CreateAssetPixelEditorSession(id)!.ReadPixels());
        Assert.False(vm.CanOpenPixelEditor);Assert.True(vm.CanManageImages);
        vm.DurationTicksText="bad";Assert.False(vm.CanManageImages);Assert.Contains("pending drafts",vm.ImageAuthoringHint);
        Assert.Null(vm.CreateAssetPixelEditorSession(id));
    }
}
