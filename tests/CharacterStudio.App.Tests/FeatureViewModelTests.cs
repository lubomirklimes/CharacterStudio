using System.IO;
using System.Windows;
using System.Windows.Controls;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

public sealed class FeatureViewModelTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-feature-vm-"+Guid.NewGuid().ToString("N"));
    static readonly uint[] Palette=[0xa0000000,0xb0ff0000,0xc000ff00];
    public FeatureViewModelTests()=>Directory.CreateDirectory(root);
    public void Dispose()=>Directory.Delete(root,true);
    string Seed(bool dependencies=false)
    {
        string path=Path.Combine(root,"project"+Guid.NewGuid().ToString("N"));var p=ProjectDocument.CreateAuthored(3,2,Palette,7);
        p.Model.Animations[0].Frames.Add(new(){DurationTicks=20,ExitFrame=-2});
        if(dependencies)p.Model.States.Add(new(){Name="Showing",Animations=["Greet"]});
        p.Save(path);return path;
    }

    [UiFact]public void AnimationActionsAreDisabledWithReasonsWithoutProject()
    {
        using var model=new CharacterEditorViewModel();var animations=model.Animations;
        foreach(var command in new[]{animations.NewCommand,animations.DuplicateCommand,animations.RenameCommand,animations.DeleteCommand})Assert.False(command.CanExecute(null));
        Assert.Equal(model.StructureAuthoringHint,animations.NewHint);Assert.Equal(model.StructureAuthoringHint,animations.DeleteHint);
        Assert.Null(animations.SelectedAnimationName);
    }

    [UiFact]public async Task PromptedNewDuplicateRenameAndDeleteUseSharedSelectionAndHistory()
    {
        using var model=new CharacterEditorViewModel();await model.OpenProjectAsync(Seed());var animations=model.Animations;
        var requests=new List<AnimationNameRequest>();string? answer="Wave";
        animations.NamePrompt=r=>{requests.Add(r);return Task.FromResult<string?>(answer);};
        Assert.True(animations.NewCommand.CanExecute(null));Assert.True(animations.DuplicateCommand.CanExecute(null));
        animations.NewCommand.Execute(null);await animations.OperationTask;
        Assert.Equal("New animation",requests[^1].Title);Assert.Equal("Animation",requests[^1].InitialName);
        Assert.Equal(1,model.SelectedAnimationIndex);Assert.Equal(1,animations.SelectedAnimationIndex);Assert.Equal("Wave",animations.SelectedAnimationName);Assert.True(model.IsDirty);
        Assert.Contains("Wave",animations.StatusText);
        answer="Wave copy";animations.DuplicateCommand.Execute(null);await animations.OperationTask;
        Assert.Equal("Wave copy",requests[^1].InitialName);Assert.Equal(2,model.SelectedAnimationIndex);
        answer="Wave twin";animations.RenameCommand.Execute(null);await animations.OperationTask;
        Assert.Equal("Wave copy",requests[^1].InitialName);Assert.Equal("Wave twin",model.AnimationNames[2]);
        Assert.Null(requests[^1].Validate("Wave copy"));Assert.NotNull(requests[^1].Validate("WAVE"));
        animations.DeleteCommand.Execute(null);await animations.OperationTask;
        Assert.Equal(new[]{"Greet","Wave"},model.AnimationNames);
        Assert.True(model.UndoCommand.CanExecute(null));model.UndoCommand.Execute(null);await model.EditorTask;
        Assert.Equal("Wave twin",model.AnimationNames[2]);
    }

    [UiFact]public async Task CancelInvalidNoOpAndRefusedActionsNeverDirtyHistory()
    {
        using var model=new CharacterEditorViewModel();await model.OpenProjectAsync(Seed(dependencies:true));var animations=model.Animations;
        animations.NamePrompt=_=>Task.FromResult<string?>(null);
        animations.NewCommand.Execute(null);await animations.OperationTask;Assert.False(model.IsDirty);Assert.Contains("Cancelled",animations.StatusText);
        animations.RenameCommand.Execute(null);await animations.OperationTask;Assert.False(model.IsDirty);
        Assert.False(await animations.CreateAsync("greet"));Assert.Contains("already exists",animations.StatusText);Assert.False(model.IsDirty);
        Assert.False(await animations.CreateAsync("   "));Assert.False(model.IsDirty);
        Assert.False(await animations.CreateAsync(new string('x',AnimationsViewModel.MaxNameLength+1)));Assert.False(model.IsDirty);
        Assert.False(await animations.RenameAsync("Greet"));Assert.Contains("No change",animations.StatusText);Assert.False(model.IsDirty);
        Assert.False(await animations.DeleteAsync());Assert.NotEqual("",animations.StatusText);Assert.False(model.IsDirty);
        Assert.False(model.UndoCommand.CanExecute(null));
    }

    [UiFact]public async Task DraftsDisableAnimationActionsWithSessionReason()
    {
        using var model=new CharacterEditorViewModel();await model.OpenProjectAsync(Seed());var animations=model.Animations;
        model.DurationTicksText="bad";
        Assert.False(animations.NewCommand.CanExecute(null));Assert.False(animations.DeleteCommand.CanExecute(null));
        Assert.Contains("draft",animations.NewHint);
    }

    [UiFact]public void SuggestedNamesAreUniqueIgnoringCaseAndBounded()
    {
        using var model=new CharacterEditorViewModel();var animations=model.Animations;
        Assert.Equal("Animation",animations.SuggestName(""));
        Assert.Equal(AnimationsViewModel.MaxNameLength,animations.SuggestName(new string('a',300)).Length);
    }

    [UiFact]public async Task PropertiesProjectDocumentAndFollowSourceFrameSelection()
    {
        using var model=new CharacterEditorViewModel();var properties=model.Properties;
        Assert.Equal("",properties.AssetSummary);Assert.Equal("",properties.SelectedFrameDetails);
        var changed=new List<string?>();properties.PropertyChanged+=(_,e)=>changed.Add(e.PropertyName);
        await model.OpenProjectAsync(Seed());
        Assert.Contains("Canvas  3 × 2 px",properties.AssetSummary);Assert.Equal("Editable project",properties.SourceModeText);
        Assert.Equal(model.DocumentPath,properties.DocumentPath);Assert.NotEqual("",properties.FormatWarnings);
        Assert.Contains(nameof(PropertiesViewModel.AssetSummary),changed);
        model.SelectedFrameIndex=1;Assert.StartsWith(model.FrameRows[1].Label,properties.SelectedFrameDetails);
        model.Dispose();changed.Clear();properties.Dispose();
        Assert.Empty(changed);
    }

    [UiFact]public async Task ShellDisposalReleasesFeatureSubscriptions()
    {
        var model=new CharacterEditorViewModel();await model.OpenProjectAsync(Seed());var animations=model.Animations;var properties=model.Properties;
        model.Dispose();
        int raised=0;animations.PropertyChanged+=(_,_)=>raised++;properties.PropertyChanged+=(_,_)=>raised++;
        Assert.False(animations.NewCommand.CanExecute(null));
        Assert.Equal("The workspace is closed.",animations.NewHint);
        Assert.Equal(0,raised);
    }

    [UiFact]public void ShellComposesFeatureComponentsWithOwnedViewModels()
    {
        Exception? error=null;
        var thread=new Thread(()=>
        {
            try
            {
                var window=new CharacterEditorWindow();var vm=(CharacterEditorViewModel)window.DataContext;var content=(FrameworkElement)window.Content;content.Measure(new Size(964,640));content.Arrange(new Rect(0,0,964,640));content.UpdateLayout();
                Assert.Same(vm.Animations,Assert.IsType<AnimationsView>(window.Named("AnimationsPane")).DataContext);
                Assert.Same(vm.Properties,Assert.IsType<PropertiesView>(window.Named("PropertiesPane")).DataContext);
                Assert.Same(vm,Assert.IsType<FrameEditorView>(window.Named("FrameEditorPane")).DataContext);
                Assert.Same(vm,Assert.IsType<PlaybackView>(window.Named("PlaybackPane")).DataContext);
                Assert.Null(typeof(CharacterEditorWindow).Assembly.GetType("CharacterStudio.App.AnimationAuthoringWindow"));
                foreach(var name in new[]{"AnimationList","SourceFrameList","EditPixelsButton","FrameEditorViewport","PlaybackViewport","PropertiesViewport"})Assert.Null(window.FindName(name)); // no legacy lists or viewports in the window itself
                window.Close();
            }
            catch(Exception ex){error=ex;}
            finally{System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(20)));Assert.Null(error);
    }

    [UiFact]public void AnimationNameDialogValidatesBeforeAccepting()
    {
        Exception? error=null;
        var thread=new Thread(()=>
        {
            try
            {
                var dialog=new AnimationNameDialog(new("Rename animation","Rename","Greet",n=>n.Trim()=="Taken"?"exists":null));
                var text=Assert.IsType<TextBox>(dialog.FindName("NameText"));var accept=Assert.IsType<Button>(dialog.FindName("AcceptButton"));
                Assert.Equal("Rename",accept.Content);Assert.Equal("Rename animation",dialog.Title);Assert.True(accept.IsEnabled);Assert.Equal(AnimationsViewModel.MaxNameLength,text.MaxLength);
                text.Text="Taken";Assert.False(accept.IsEnabled);Assert.Equal("exists",Assert.IsType<TextBlock>(dialog.FindName("ErrorText")).Text);
                text.Text="Fine";Assert.True(accept.IsEnabled);Assert.Null(dialog.AcceptedName);
                dialog.Close();
            }
            catch(Exception ex){error=ex;}
            finally{System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(20)));Assert.Null(error);
    }
}
