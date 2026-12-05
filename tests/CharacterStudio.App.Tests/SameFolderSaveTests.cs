using System.IO;
using System.Text.Json;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

public sealed class SameFolderSaveTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-save-current-"+Guid.NewGuid().ToString("N"));
    public SameFolderSaveTests()
    {
        Directory.CreateDirectory(root);
        var model=new CharacterProject{SourceSha256=new string('0',64),SourceBytes=96,Metadata=new(){Major=2,Minor=1,Width=1,Height=1},
            Animations=[new(){Name="Greet",StoredName="GREET",ReturnType=2,Frames=[new(){DurationTicks=5,ExitFrame=-2}]}]};
        File.WriteAllBytes(Path.Combine(root,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(model,ProjectStore.Json));
    }
    public void Dispose()=>Directory.Delete(root,true);
    static void Edit(CharacterEditorViewModel vm,string ticks){vm.DurationTicksText=ticks;vm.ApplyDurationCommand.Execute(null);}

    [UiFact] public async Task SaveCurrentPreservesHistoryAndExactSavedRevision()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(root);Assert.False(vm.SaveProjectCommand.CanExecute(null));
        Edit(vm,"42");Assert.True(vm.SaveProjectCommand.CanExecute(null));Assert.True(await vm.SaveAsync());
        Assert.Equal(root,vm.ProjectDirectory);Assert.False(vm.IsDirty);Assert.Equal(42,ProjectDocument.Open(root).Model.Animations[0].Frames[0].DurationTicks);
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.True(vm.IsDirty);Assert.Equal(5,vm.FrameRows[0].Ticks);
        vm.RedoCommand.Execute(null);await vm.EditorTask;Assert.False(vm.IsDirty);Assert.Equal(42,vm.FrameRows[0].Ticks);
        string revision=ProjectPersistence.CaptureRevision(root);Assert.True(await vm.SaveAsync());Assert.Equal(revision,ProjectPersistence.CaptureRevision(root));
        Edit(vm,"42");Assert.False(vm.IsDirty);vm.UndoCommand.Execute(null);await vm.EditorTask;Edit(vm,"43");Assert.False(vm.RedoCommand.CanExecute(null));Assert.True(await vm.SaveAsync());
    }
    [UiFact] public async Task DraftIsNeverMistakenForAppliedSaveData()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(root);Edit(vm,"42");vm.DurationTicksText="43";
        Assert.True(vm.HasPendingDurationEdit);Assert.False(vm.SaveProjectCommand.CanExecute(null));Assert.False(await vm.SaveAsync());Assert.Contains("draft",vm.FileStatus);
        Assert.Equal(5,ProjectDocument.Open(root).Model.Animations[0].Frames[0].DurationTicks);Assert.True(vm.IsDirty);
        vm.ApplyDurationCommand.Execute(null);Assert.False(vm.HasPendingDurationEdit);Assert.True(await vm.SaveAsync());
        Assert.Equal(43,ProjectDocument.Open(root).Model.Animations[0].Frames[0].DurationTicks);
    }
    [UiFact] public async Task ExternalConflictRetainsEditsAndSaveAsIsIndependent()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(root);Edit(vm,"42");string file=Path.Combine(root,ProjectStore.ManifestName);File.AppendAllText(file,"\n ");
        string external=ProjectPersistence.CaptureRevision(root);Assert.False(await vm.SaveAsync());Assert.True(vm.IsDirty);Assert.Contains("outside",vm.FileStatus);Assert.Equal(external,ProjectPersistence.CaptureRevision(root));
        string copy=Path.Combine(root,"copy");Assert.True(await vm.SaveAsAsync(copy));Assert.False(vm.IsDirty);Assert.Equal(5,ProjectDocument.Open(root).Model.Animations[0].Frames[0].DurationTicks);
        Edit(vm,"44");Assert.True(await vm.SaveAsync());Assert.Equal(44,ProjectDocument.Open(copy).Model.Animations[0].Frames[0].DurationTicks);
    }
    [UiFact] public async Task CloseSaveChoiceUsesCurrentDirectoryAndDraftKeepsWindowOpen()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(root);Edit(vm,"42");vm.UnsavedChangesPrompt=()=>Task.FromResult(UnsavedChoice.Save);
        vm.SaveAsPathPrompt=()=>throw new InvalidOperationException("Ordinary Save must not ask for a new path");
        Assert.True(await vm.RequestCloseAsync());Assert.Equal(42,ProjectDocument.Open(root).Model.Animations[0].Frames[0].DurationTicks);
        vm.DurationTicksText="43";Assert.False(await vm.RequestCloseAsync());Assert.True(vm.HasPendingDurationEdit);
    }
    [UiFact] public void NewProjectFolderValidationIsClearAndDoesNotCreateDirectories()
    {
        var vm=new NewProjectLocationViewModel(root,"New Genie");Assert.True(vm.CanCreate);Assert.False(Directory.Exists(vm.Destination));
        foreach(string name in new[]{"..","../escape","CON","bad."," bad"}){vm.ProjectName=name;Assert.False(vm.CanCreate);Assert.NotEmpty(vm.Error);}
        vm.ProjectName="existing";Directory.CreateDirectory(Path.Combine(root,"existing"));Assert.False(vm.CanCreate);
    }
}
