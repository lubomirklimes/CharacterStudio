using System.IO;
using System.Text.Json;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

public sealed class WorkspaceStatusTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-status-"+Guid.NewGuid().ToString("N"));
    public WorkspaceStatusTests()
    {
        Directory.CreateDirectory(root);
        var model=new CharacterProject { SourceSha256=new string('0',64),SourceBytes=96,Metadata=new(){Major=2,Minor=1,Style=HeaderConventions.AuthoredStyle,Width=1,Height=1},
            Animations=[new(){Name="Greet",StoredName="GREET",ReturnType=2,Frames=[new(){DurationTicks=5,ExitFrame=-2}]}] };
        File.WriteAllBytes(Path.Combine(root,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(model,ProjectStore.Json));
    }
    public void Dispose()=>Directory.Delete(root,true);

    [UiFact] public async Task DocumentStatusFollowsDirtyHistorySaveAsAndRawMode()
    {
        using var vm=new CharacterEditorViewModel();var changes=new List<string?>();vm.PropertyChanged+=(_,e)=>changes.Add(e.PropertyName);
        Assert.Equal("Ready",vm.ActivityText);Assert.Empty(vm.DocumentStatusText);Assert.Empty(vm.Details);
        await vm.OpenProjectAsync(root);Assert.Equal("Editable project",vm.SourceModeText);Assert.Equal(Path.GetFileName(root),vm.DocumentStatusText);
        vm.DurationTicksText="42";vm.ApplyDurationCommand.Execute(null);Assert.Contains("unsaved",vm.DocumentStatusText);
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.DoesNotContain("unsaved",vm.DocumentStatusText);
        vm.RedoCommand.Execute(null);await vm.EditorTask;Assert.Contains("unsaved",vm.DocumentStatusText);
        Assert.True(await vm.CompileAsync(Path.Combine(root,"edited.acs")));Assert.Contains("Compiled",vm.ActivityText);Assert.Contains("unsaved",vm.DocumentStatusText);
        string saved=Path.Combine(root,"saved");Assert.True(await vm.SaveAsAsync(saved));Assert.Equal("saved",vm.DocumentStatusText);Assert.Equal(saved,vm.DocumentPath);Assert.Contains("Saved",vm.ActivityText);
        await vm.OpenAsync(Path.Combine(root,"edited.acs"));Assert.Equal("Original ACS",vm.SourceModeText);Assert.Equal("edited.acs",vm.DocumentStatusText);
        Assert.Contains(nameof(vm.DocumentStatusText),changes);Assert.Contains(nameof(vm.ActivityText),changes);
    }

    [UiFact] public async Task BusyCancellationErrorAndStaleLoadsReportCurrentOperation()
    {
        var pending=new TaskCompletionSource<ProjectDocument>();int count=0;
        using var vm=new CharacterEditorViewModel(projectLoader:(_,_)=>++count==1?pending.Task:Task.FromResult(ProjectDocument.Open(root)),
            decompiler:(_,_,token)=>Task.Delay(Timeout.Infinite,token));
        Task older=vm.OpenProjectAsync("older");Assert.True(vm.IsFileBusy);Assert.Contains("Opening older",vm.ActivityText);Assert.True(vm.CancelFileCommand.CanExecute(null));
        await vm.OpenProjectAsync(root);string current=vm.ActivityText;pending.SetException(new IOException("stale failure"));await older;
        Assert.Equal(current,vm.ActivityText);Assert.False(vm.IsFileBusy);
        Task operation=vm.DecompileAsync("input.acs","unused");Assert.Contains("Decompiling",vm.ActivityText);Assert.False(vm.OpenCommand.CanExecute(null));
        vm.CancelFileCommand.Execute(null);await operation;Assert.Contains("cancelled",vm.ActivityText);Assert.False(vm.CancelFileCommand.CanExecute(null));
        Assert.False(await vm.CompileAsync(Path.Combine(root,ProjectStore.ManifestName)));Assert.Contains("Compile failed",vm.ActivityText);Assert.Equal(root,vm.DocumentPath);
    }

    [UiFact] public async Task CancelledLoaderThatReturnsNormallyDoesNotLeaveOpeningStatus()
    {
        var pending=new TaskCompletionSource<ProjectDocument>();
        using var vm=new CharacterEditorViewModel(projectLoader:(_,_)=>pending.Task);
        Task opening=vm.OpenProjectAsync(root);vm.CancelFileCommand.Execute(null);
        pending.SetResult(ProjectDocument.Open(root));await opening;
        Assert.False(vm.IsFileBusy);Assert.Null(vm.DocumentPath);Assert.Contains("cancelled",vm.ActivityText);
    }
}
