using System.IO;
using System.Text.Json;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

public sealed class ProjectWorkflowTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-editor-"+Guid.NewGuid().ToString("N"));
    public ProjectWorkflowTests()=>Directory.CreateDirectory(root);
    public void Dispose()=>Directory.Delete(root,true);
    string EmptyProject(string name)
    {
        string dir=Path.Combine(root,name);Directory.CreateDirectory(dir);
        var m=new CharacterProject {SourceSha256=new string('0',64),SourceBytes=96,Metadata=new(){Width=1,Height=1}};
        File.WriteAllBytes(Path.Combine(dir,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(m,ProjectStore.Json));return dir;
    }
    [UiFact] public async Task ProjectOnlyOpenNeverCallsAcsLoaderAndIdentifiesMode()
    {
        using var vm=new CharacterEditorViewModel((_,_)=>throw new InvalidOperationException("ACS must not be opened"));
        await vm.OpenProjectAsync(EmptyProject("standalone"));Assert.True(vm.IsProject);Assert.Null(vm.SourcePath);
        Assert.Contains("Editable",vm.ModeText);Assert.False(vm.IsFileBusy);Assert.False(vm.SaveProjectCommand.CanExecute(null));
    }
    [UiFact] public async Task OlderSlowProjectLoadCannotReplaceNewerSession()
    {
        string first=EmptyProject("first"),second=EmptyProject("second");var pending=new TaskCompletionSource<ProjectDocument>();int count=0;
        using var vm=new CharacterEditorViewModel(projectLoader:(path,_)=>++count==1?pending.Task:Task.FromResult(ProjectDocument.Open(path)));
        Task older=vm.OpenProjectAsync(first);await vm.OpenProjectAsync(second);pending.SetResult(ProjectDocument.Open(first));await older;
        Assert.Equal(second,vm.ProjectDirectory);Assert.True(vm.IsProject);
    }
    [UiFact] public async Task DecompileCancellationKeepsCurrentSessionAndRefreshesCommands()
    {
        using var vm=new CharacterEditorViewModel(decompiler:(_,_,token)=>Task.Delay(Timeout.Infinite,token));
        string directory=EmptyProject("initial");await vm.OpenProjectAsync(directory);
        Task operation=vm.DecompileAsync("input.acs",Path.Combine(root,"unused"));Assert.True(vm.IsFileBusy);Assert.False(vm.DecompileCommand.CanExecute(null));
        vm.CancelFileCommand.Execute(null);await operation;Assert.False(vm.IsFileBusy);Assert.Equal(directory,vm.ProjectDirectory);Assert.Contains("cancelled",vm.FileStatus);
    }
    [UiFact] public async Task DecompileErrorAndMalformedProjectKeepPriorValidSession()
    {
        using var vm=new CharacterEditorViewModel(decompiler:(_,_,_)=>throw new IOException("Injected decompile failure"));
        string directory=EmptyProject("initial");await vm.OpenProjectAsync(directory);await vm.DecompileAsync("input.acs","unused");
        Assert.Equal(directory,vm.ProjectDirectory);Assert.Contains("Injected",vm.FileStatus);
        await vm.OpenProjectAsync(root);Assert.Equal(directory,vm.ProjectDirectory);Assert.Contains("Cannot open",vm.FileStatus);
    }
    [LocalCorpusFact] public async Task RealDecompileLoadsProjectAndPreservesSourceExportPixelsAndModes()
    {
        string source=Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!,"Best","Genie.acs");
        using var vm=new CharacterEditorViewModel();await vm.OpenAsync(source);var prior=vm.CurrentImage!;byte[] pixels=new byte[prior.PixelWidth*prior.PixelHeight*4];prior.CopyPixels(pixels,prior.PixelWidth*4,0);
        string directory=Path.Combine(root,"Genie");await vm.DecompileAsync(source,directory);Assert.True(vm.IsProject);Assert.Contains("independently loaded",vm.FileStatus);
        byte[] actual=new byte[pixels.Length];vm.CurrentImage!.CopyPixels(actual,128*4,0);Assert.Equal(pixels,actual);Assert.True(vm.CanExport);
        vm.RequestCommand.Execute(null);await vm.RequestTask;Assert.Contains("Requests",vm.Position);vm.StopCommand.Execute(null);
        vm.SelectedAnimationIndex=Array.IndexOf(vm.AnimationNames,"RestPose");await vm.SelectionTask;vm.MouthCommand.Execute(null);await vm.MouthTask;Assert.Contains("Showing mouth pose",vm.MouthStatusText);
        await vm.OpenAsync(source);Assert.False(vm.IsProject);Assert.Contains("Original",vm.ModeText);Assert.Contains("cleared",vm.MouthStatusText);
    }
}
