using System.IO;
using System.Text.Json;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

public sealed class EditorHistorySaveTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-save-"+Guid.NewGuid().ToString("N"));
    readonly string initial;
    public EditorHistorySaveTests()
    {
        Directory.CreateDirectory(root);initial=MakeProject("initial");
    }
    string MakeProject(string name)
    {
        string dir=Path.Combine(root,name);Directory.CreateDirectory(dir);
        var model=new CharacterProject {SourceSha256=new string('0',64),SourceBytes=96,Metadata=new(){Width=1,Height=1},
            Animations=[new(){Name="First",StoredName="FIRST",ReturnType=2,Frames=[new(){DurationTicks=5},new(){DurationTicks=10}]},
                new(){Name="Second",StoredName="SECOND",ReturnType=2,Frames=[new(){DurationTicks=20}]}]};
        File.WriteAllBytes(Path.Combine(dir,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(model,ProjectStore.Json));return dir;
    }
    static void Edit(CharacterEditorViewModel vm,string ticks) {vm.DurationTicksText=ticks;vm.ApplyDurationCommand.Execute(null);}
    public void Dispose()=>Directory.Delete(root,true);
    [UiFact] public async Task UndoRedoNavigateExactIdentityAndInvalidateDivergence()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(initial);Edit(vm,"6");
        vm.SelectedAnimationIndex=1;await vm.SelectionTask;Edit(vm,"30");
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.Equal(20,vm.FrameRows[0].Ticks);
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.Equal(0,vm.SelectedAnimationIndex);Assert.Equal(5,vm.FrameRows[0].Ticks);Assert.False(vm.IsDirty);
        vm.RedoCommand.Execute(null);await vm.EditorTask;Assert.True(vm.IsDirty);Assert.Equal(6,vm.FrameRows[0].Ticks);
        Edit(vm,"7");Assert.False(vm.RedoCommand.CanExecute(null));
    }
    [UiFact] public async Task SaveAsReopensAndHistoryTracksTheSavedRevision()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(initial);Edit(vm,"42");string saved=Path.Combine(root,"saved");
        Assert.True(await vm.SaveAsAsync(saved));Assert.False(vm.IsDirty);Assert.Equal(saved,vm.ProjectDirectory);
        Assert.Equal(5,ProjectDocument.Open(initial).Model.Animations[0].Frames[0].DurationTicks);
        using var fresh=new CharacterEditorViewModel();await fresh.OpenProjectAsync(saved);Assert.Equal(42,fresh.FrameRows[0].Ticks);
        Assert.False(fresh.UndoCommand.CanExecute(null));Assert.False(fresh.IsDirty);
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.True(vm.IsDirty);Assert.Equal(5,vm.FrameRows[0].Ticks);
        vm.RedoCommand.Execute(null);await vm.EditorTask;Assert.False(vm.IsDirty);Assert.Equal(42,vm.FrameRows[0].Ticks);
    }
    [UiFact] public async Task SaveFailurePreservesBothOldDiskProjectAndCurrentEdits()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(initial);Edit(vm,"42");var before=File.ReadAllBytes(Path.Combine(initial,ProjectStore.ManifestName));
        Assert.False(await vm.SaveAsAsync(initial));Assert.True(vm.IsDirty);Assert.Equal(42,vm.FrameRows[0].Ticks);Assert.Contains("Save failed",vm.FileStatus);
        Assert.Equal(before,File.ReadAllBytes(Path.Combine(initial,ProjectStore.ManifestName)));Assert.False(vm.IsFileBusy);
        Assert.False(await vm.SaveAsAsync(global::CharacterStudio.Tests.ProtectedTestRoot.Inside("editor-forbidden")));
        Assert.True(vm.IsDirty);Assert.Equal(initial,vm.ProjectDirectory);
    }
    [UiFact] public async Task CancelAfterPublicationRetainsValidNewCopyAndDirtyCurrentSession()
    {
        var verifying=new TaskCompletionSource();int loads=0;
        using var vm=new CharacterEditorViewModel(projectLoader:async(path,token)=>
        {if(++loads==2){verifying.SetResult();await Task.Delay(Timeout.Infinite,token);}return ProjectDocument.Open(path);});
        await vm.OpenProjectAsync(initial);Edit(vm,"42");string saved=Path.Combine(root,"published");Task<bool> save=vm.SaveAsAsync(saved);
        await verifying.Task;Assert.False(vm.CanEditDuration);vm.CancelFileCommand.Execute(null);Assert.False(await save);
        Assert.True(vm.IsDirty);Assert.Equal(initial,vm.ProjectDirectory);Assert.Equal(42,ProjectDocument.Open(saved).Model.Animations[0].Frames[0].DurationTicks);
        Assert.Equal(5,ProjectDocument.Open(initial).Model.Animations[0].Frames[0].DurationTicks);
    }
    [UiFact] public async Task DirtyCancelAndDiscardChoicesProtectCurrentSessionAndResetNewHistory()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(initial);Edit(vm,"42");string other=MakeProject("other");
        vm.UnsavedChangesPrompt=()=>Task.FromResult(UnsavedChoice.Cancel);Assert.False(await vm.RequestCloseAsync());await vm.OpenProjectAsync(other);
        Assert.Equal(initial,vm.ProjectDirectory);Assert.True(vm.IsDirty);
        vm.UnsavedChangesPrompt=()=>Task.FromResult(UnsavedChoice.Discard);await vm.OpenProjectAsync(other);
        Assert.Equal(other,vm.ProjectDirectory);Assert.False(vm.IsDirty);Assert.False(vm.UndoCommand.CanExecute(null));
    }
    [UiFact] public async Task DirtySaveChoiceRequiresSuccessfulSaveAndPathCancellationPreservesSession()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(initial);Edit(vm,"42");vm.UnsavedChangesPrompt=()=>Task.FromResult(UnsavedChoice.SaveAs);
        vm.SaveAsPathPrompt=()=>Task.FromResult<string?>(null);Assert.False(await vm.RequestCloseAsync());Assert.True(vm.IsDirty);
        vm.SaveAsPathPrompt=()=>Task.FromResult<string?>(initial);Assert.False(await vm.RequestCloseAsync());Assert.True(vm.IsDirty);
        string saved=Path.Combine(root,"close-save");vm.SaveAsPathPrompt=()=>Task.FromResult<string?>(saved);
        Assert.True(await vm.RequestCloseAsync());Assert.False(vm.IsDirty);Assert.Equal(42,ProjectDocument.Open(saved).Model.Animations[0].Frames[0].DurationTicks);
    }
    [UiFact] public async Task OldDirtyDecisionCannotDiscardAChangeMadeWhilePromptWasPending()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(initial);Edit(vm,"42");var decision=new TaskCompletionSource<UnsavedChoice>();
        vm.UnsavedChangesPrompt=()=>decision.Task;Task navigation=vm.OpenProjectAsync(MakeProject("other"));Edit(vm,"43");decision.SetResult(UnsavedChoice.Discard);await navigation;
        Assert.Equal(initial,vm.ProjectDirectory);Assert.Equal(43,vm.FrameRows[0].Ticks);Assert.True(vm.IsDirty);
    }
    [LocalCorpusFact] public async Task RealEditedProjectSavePreservesEveryAssetAndPixelAndSurvivesSourceRemoval()
    {
        string copy=Path.Combine(root,"copy.acs");File.Copy(Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!,"Best","Genie.acs"),copy);
        using var vm=new CharacterEditorViewModel();string original=Path.Combine(root,"Genie");await vm.DecompileAsync(copy,original);File.Delete(copy);
        var before=vm.CurrentImage;Edit(vm,"42");string saved=Path.Combine(root,"Genie-edited");Assert.True(await vm.SaveAsAsync(saved));Assert.Same(before,vm.CurrentImage);
        foreach(string file in Directory.GetFiles(original,"*",SearchOption.AllDirectories).Where(f=>Path.GetExtension(f)!=".json"))
            Assert.Equal(File.ReadAllBytes(file),File.ReadAllBytes(Path.Combine(saved,Path.GetRelativePath(original,file))));
        using var fresh=new CharacterEditorViewModel((_,_)=>throw new InvalidOperationException("No ACS fallback"));await fresh.OpenProjectAsync(saved);
        Assert.True(fresh.CanPreview);Assert.Equal(42,fresh.FrameRows[0].Ticks);Assert.NotNull(fresh.CurrentImage);
    }
    [UiFact] public async Task ClosingDuringFileWorkCancelsAndKeepsCurrentProject()
    {
        using var vm=new CharacterEditorViewModel(decompiler:(_,_,token)=>Task.Delay(Timeout.Infinite,token));await vm.OpenProjectAsync(initial);
        Task operation=vm.DecompileAsync("input.acs",Path.Combine(root,"unused"));Assert.False(await vm.RequestCloseAsync());await operation;
        Assert.Equal(initial,vm.ProjectDirectory);Assert.False(vm.IsFileBusy);Assert.True(await vm.RequestCloseAsync());
    }
    [UiFact] public async Task LinkedSaveAncestorIsRejectedAndLeavesEditsIntact()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(initial);Edit(vm,"42");string link=Path.Combine(root,"link");
        if(OperatingSystem.IsWindows())
        {
            using var process=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
            {Arguments=$"/c mklink /J \"{link}\" \"{initial}\"",UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true})!;
            process.WaitForExit();Assert.Equal(0,process.ExitCode);
        }
        else Directory.CreateSymbolicLink(link,initial);
        try {Assert.False(await vm.SaveAsAsync(Path.Combine(link,"new-project")));Assert.True(vm.IsDirty);Assert.Equal(42,vm.FrameRows[0].Ticks);Assert.False(Directory.Exists(Path.Combine(initial,"new-project")));}
        finally {Directory.Delete(link);}
    }
}
