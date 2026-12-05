using System.IO;
using System.Text.Json;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

public sealed class ControlEditorTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-control-ui-"+Guid.NewGuid().ToString("N"));
    public ControlEditorTests()
    {
        Directory.CreateDirectory(root);
        var model=new CharacterProject{SourceSha256=new string('0',64),SourceBytes=96,Metadata=new(){Major=2,Minor=1,Style=HeaderConventions.AuthoredStyle,Width=1,Height=1},
            States=[new(){Name="Showing",Animations=["Greet"]}],
            Animations=[new(){Name="Greet",StoredName="GREET",ReturnType=2,Frames=[new(){DurationTicks=1,ExitFrame=-2},new(){DurationTicks=1,ExitFrame=-1}]},
                new(){Name="Return",StoredName="RETURN",ReturnType=2,Frames=[new(){DurationTicks=1,ExitFrame=-1}]}]};
        File.WriteAllBytes(Path.Combine(root,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(model,ProjectStore.Json));
    }
    public void Dispose()=>Directory.Delete(root,true);
    [UiFact] public async Task ControlsApplyThroughSharedHistoryAndPersistWithoutLosingSignedFields()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(root);
        Assert.False(vm.HasPendingControlEdit);Assert.True(vm.CanEditFrameControls);
        vm.SelectedFrameSound=vm.FrameSoundChoices.Single(s=>s.Id==null&&s.Sentinel==-2);
        vm.ControlExitTarget=1;vm.BranchDrafts[0].Enabled=true;vm.BranchDrafts[0].Target=1;vm.BranchDrafts[0].Probability="100";
        Assert.True(vm.HasPendingControlEdit);Assert.True(vm.ApplyFrameControlsCommand.CanExecute(null));Assert.False(await vm.SaveAsync());
        vm.ApplyFrameControlsCommand.Execute(null);await vm.EditorTask;
        Assert.False(vm.HasPendingControlEdit);Assert.True(vm.IsDirty);Assert.True(vm.UndoCommand.CanExecute(null));
        string saved=Path.Combine(root,"saved");Assert.True(await vm.SaveAsAsync(saved));
        var model=ProjectDocument.Open(saved).Model;Assert.Equal(-2,model.Animations[0].Frames[0].SoundSentinel);Assert.Equal(1,model.Animations[0].Frames[0].ExitFrame);Assert.Equal(new uint[]{0x00640001},model.Animations[0].Frames[0].Branches);
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.Equal(-2,vm.ControlExitTarget);Assert.False(vm.BranchDrafts[0].Enabled);Assert.True(vm.IsDirty);
        vm.RedoCommand.Execute(null);await vm.EditorTask;Assert.Equal(1,vm.ControlExitTarget);Assert.True(vm.BranchDrafts[0].Enabled);Assert.False(vm.IsDirty);
    }
    [UiFact] public async Task ReturnAndStateEditsRefreshCatalogAndCompileWithExactOrder()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(root);
        vm.AnimationReturnMode=0;vm.AnimationReturnName="rEtUrN";Assert.True(vm.ApplyReturnCommand.CanExecute(null));
        vm.ApplyReturnCommand.Execute(null);await vm.EditorTask;Assert.False(vm.HasPendingControlEdit);
        vm.StateAnimationsText="Return\nGreet";Assert.True(vm.ApplyStatesCommand.CanExecute(null));vm.ApplyStatesCommand.Execute(null);await vm.EditorTask;
        Assert.False(vm.HasPendingControlEdit);Assert.Equal(new[]{"Showing"},vm.EditableStates.Select(s=>s.Name));
        string saved=Path.Combine(root,"saved");Assert.True(await vm.SaveAsAsync(saved));string compiled=Path.Combine(root,"compiled.acs");Assert.True(await vm.CompileAsync(compiled));
        var character=AcsReader.ReadFile(compiled);Assert.Equal("rEtUrN",character.Animations[0].ReturnName);Assert.Equal(new[]{"Return","Greet"},character.States["Showing"]);
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.Equal("Greet",vm.StateAnimationsText);Assert.True(vm.IsDirty);
        vm.RedoCommand.Execute(null);await vm.EditorTask;Assert.Equal("Return\nGreet",vm.StateAnimationsText);Assert.False(vm.IsDirty);
    }
    [UiFact] public async Task InvalidOrUnrelatedDraftsCannotBeAppliedOrLostThroughControlRefresh()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(root);
        vm.BranchDrafts[0].Enabled=true;vm.BranchDrafts[0].Probability="101";
        Assert.Contains("100",vm.FrameControlError);Assert.False(vm.ApplyFrameControlsCommand.CanExecute(null));Assert.True(vm.HasPendingControlEdit);
        vm.RevertControlDraftsCommand.Execute(null);Assert.False(vm.HasPendingControlEdit);Assert.False(vm.IsDirty);
        vm.ControlExitTarget=1;vm.DurationTicksText="42";
        Assert.False(vm.ApplyFrameControlsCommand.CanExecute(null));vm.ApplyFrameControlsCommand.Execute(null);
        Assert.Equal("42",vm.DurationTicksText);Assert.True(vm.HasPendingDurationEdit);Assert.False(vm.IsDirty);
        vm.DurationTicksText="1";Assert.True(vm.ApplyFrameControlsCommand.CanExecute(null));vm.RevertControlDraftsCommand.Execute(null);
        vm.AnimationReturnMode=0;vm.AnimationReturnName="missing";Assert.False(vm.ApplyReturnCommand.CanExecute(null));Assert.NotEmpty(vm.AnimationReturnError);
        vm.RevertControlDraftsCommand.Execute(null);vm.StateAnimationsText="missing";Assert.False(vm.ApplyStatesCommand.CanExecute(null));Assert.NotEmpty(vm.StateMappingError);
        vm.UnsavedChangesPrompt=()=>Task.FromResult(UnsavedChoice.Cancel);Assert.False(await vm.RequestCloseAsync());
    }
    [UiFact] public async Task OriginalAcsControlsStayReadOnly()
    {
        string compiled=Path.Combine(root,"original.acs");AcsCompiler.Compile(ProjectDocument.Open(root),compiled);
        using var vm=new CharacterEditorViewModel();await vm.OpenPathAsync(compiled);
        Assert.False(vm.IsProject);Assert.False(vm.CanEditFrameControls);Assert.False(vm.CanEditAnimationReturn);Assert.False(vm.CanEditStateMappings);
        Assert.False(vm.ApplyFrameControlsCommand.CanExecute(null));Assert.False(vm.ApplyReturnCommand.CanExecute(null));Assert.False(vm.ApplyStatesCommand.CanExecute(null));
        Assert.False(vm.HasPendingControlEdit);
    }
    [UiFact] public async Task RejectedStateAddAndMoveKeepPriorSelectionAndDraft()
    {
        var project=ProjectDocument.Open(root);project.Model.States.Add(new(){Name="Hiding",Animations=["Return"]});
        using var vm=new CharacterEditorViewModel(projectLoader:(_,_)=>Task.FromResult(project));await vm.OpenProjectAsync(root);
        Assert.Equal(0,vm.SelectedEditableStateIndex);project.Model.Metadata.Style^=1; // deliberately invalidate the history guard
        vm.StateNameText="Another";vm.StateAnimationsText="Return";Assert.True(vm.AddStateCommand.CanExecute(null));vm.AddStateCommand.Execute(null);
        Assert.Equal(0,vm.SelectedEditableStateIndex);Assert.Equal("Another",vm.StateNameText);Assert.Equal(2,vm.EditableStates.Length);Assert.False(vm.IsDirty);Assert.Contains("outside",vm.ControlEditStatus);
        vm.RevertControlDraftsCommand.Execute(null);Assert.True(vm.StateDownCommand.CanExecute(null));vm.StateDownCommand.Execute(null);
        Assert.Equal(0,vm.SelectedEditableStateIndex);Assert.Equal("Showing",vm.StateNameText);Assert.Equal(new[]{"Showing","Hiding"},vm.EditableStates.Select(s=>s.Name));Assert.False(vm.IsDirty);
    }
    [UiFact] public void BoundControlKeepsSelectedValuesWhenLoadingRenamingAndAddingStates()
    {
        Exception? error=null;
        var thread=new Thread(()=>
        {
            var dispatcher=System.Windows.Threading.Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async()=>
            {
                try
                {
                    // State mappings are edited in the States tab; its list must follow the edited state through rename and add.
                    using var vm=new CharacterEditorViewModel();var editor=new StatesView{DataContext=vm};
                    var stateInput=Assert.IsType<System.Windows.Controls.ListBox>(editor.FindName("StateList"));
                    editor.Measure(new System.Windows.Size(330,600));editor.Arrange(new System.Windows.Rect(0,0,330,600));
                    await vm.OpenProjectAsync(root);await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    Assert.NotNull(vm.SelectedFrameSound);Assert.Equal(-1,vm.SelectedFrameSound!.Sentinel);Assert.Equal(0,vm.SelectedEditableStateIndex);Assert.False(vm.HasPendingControlEdit);
                    Assert.Equal("Showing",stateInput.SelectedItem);
                    Assert.True(vm.RenameState("Renamed"));await vm.EditorTask;
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    Assert.Equal(0,vm.SelectedEditableStateIndex);Assert.Equal("Renamed",vm.StateNameText);Assert.False(vm.HasPendingControlEdit);
                    Assert.Equal("Renamed",stateInput.SelectedItem);Assert.Equal("Renamed",vm.SelectedStateName);
                    Assert.True(vm.CreateState("Second"));await vm.EditorTask;
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    Assert.Equal(1,vm.SelectedEditableStateIndex);Assert.Equal("Second",vm.StateNameText);Assert.False(vm.HasPendingControlEdit);
                    Assert.Equal("Second",stateInput.SelectedItem);Assert.Empty(vm.StateMappingRows);
                    vm.MappingAnimationName="return";Assert.True(vm.AddMappingCommand.CanExecute(null));vm.AddMappingCommand.Execute(null);await vm.EditorTask;
                    Assert.Equal(new[]{"Return"},vm.StateMappingRows.Select(r=>r.Name));Assert.True(vm.StateMappingRows[0].Plays);Assert.True(vm.IsDirty);
                    vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.Empty(vm.StateMappingRows);Assert.Equal("Second",vm.SelectedStateName);
                }
                catch(Exception ex){error=ex;}
                finally{dispatcher.BeginInvokeShutdown(System.Windows.Threading.DispatcherPriority.Background);}
            });
            System.Windows.Threading.Dispatcher.Run();
        }){IsBackground=true};
        thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(30)));Assert.Null(error);
    }
}
