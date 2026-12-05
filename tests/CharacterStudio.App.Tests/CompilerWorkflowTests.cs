using System.IO;
using System.Text.Json;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

public sealed class CompilerWorkflowTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-compile-ui-"+Guid.NewGuid().ToString("N"));
    public CompilerWorkflowTests()
    {
        Directory.CreateDirectory(root);
        var m=new CharacterProject {SourceSha256=new string('0',64),SourceBytes=96,Metadata=new(){Major=2,Minor=1,Style=HeaderConventions.AuthoredStyle,Width=1,Height=1},
            Animations=[new(){Name="Greet",StoredName="GREET",ReturnType=2,Frames=[new(){DurationTicks=5,ExitFrame=-2}]}]};
        File.WriteAllBytes(Path.Combine(root,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(m,ProjectStore.Json));
    }
    public void Dispose()=>Directory.Delete(root,true);
    [UiFact] public async Task CompileUsesUnsavedEditsAndPreservesHistoryAndProjectDirectory()
    {
        using var vm=new CharacterEditorViewModel();Assert.False(vm.CompileCommand.CanExecute(null));
        await vm.OpenProjectAsync(root);Assert.True(vm.CompileCommand.CanExecute(null));
        vm.DurationTicksText="invalid";Assert.False(vm.CompileCommand.CanExecute(null));
        vm.DurationTicksText="42";vm.ApplyDurationCommand.Execute(null);
        string output=Path.Combine(root,"new.acs");Task<bool> compiling=vm.CompileAsync(output);
        Assert.True(vm.IsFileBusy);Assert.False(vm.CompileCommand.CanExecute(null));Assert.False(vm.CanEditDuration);
        Assert.True(await compiling);Assert.True(vm.IsDirty);Assert.Equal(root,vm.ProjectDirectory);
        Assert.Equal(42,AcsDocument.Open(output).Character.Animations[0].Frames[0].DurationTicks);
        Assert.Equal(5,ProjectDocument.Open(root).Model.Animations[0].Frames[0].DurationTicks);
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.False(vm.IsDirty);Assert.Equal(5,vm.FrameRows[0].Ticks);
        await vm.OpenAsync(output);Assert.False(vm.CompileCommand.CanExecute(null));
    }
    [UiFact] public async Task CancellationAndOutputErrorsKeepSessionAndCleanStaging()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(root);
        string output=Path.Combine(root,"cancelled.acs");Task<bool> compiling=vm.CompileAsync(output);vm.CancelFileCommand.Execute(null);
        Assert.False(await compiling);Assert.False(vm.IsFileBusy);Assert.False(File.Exists(output));
        Assert.Empty(Directory.EnumerateFiles(root,"*.tmp"));Assert.True(vm.IsProject);
        Assert.False(await vm.CompileAsync(Path.Combine(root,ProjectStore.ManifestName)));Assert.Contains("failed",vm.FileStatus);
        Assert.False(await vm.CompileAsync(global::CharacterStudio.Tests.ProtectedTestRoot.Inside("compile-forbidden.acs")));Assert.False(vm.IsFileBusy);Assert.True(vm.IsProject);
    }
}
