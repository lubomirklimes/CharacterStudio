using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

public sealed class StructureAuthoringTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-structure-ui-"+Guid.NewGuid().ToString("N"));
    static readonly uint[] Palette=[0xa0000000,0xb0ff0000,0xc000ff00];
    public StructureAuthoringTests()=>Directory.CreateDirectory(root);
    public void Dispose()=>Directory.Delete(root,true);
    string Seed(string name="project",bool empty=false,bool dependencies=false)
    {
        string path=Path.Combine(root,name);var p=ProjectDocument.CreateAuthored(3,2,Palette,7);
        if(empty)p.Model.Animations.Clear();
        else
        {
            p.Model.Animations[0].Frames.Add(new(){DurationTicks=20,ExitFrame=-2});
            if(dependencies)
            {
                p.Model.States.Add(new(){Name="Showing",Animations=["Greet"]});
                p.Model.Animations.Add(new(){Name="Return",StoredName="RETURN",ReturnType=0,ReturnName="Greet",Frames=[new(){DurationTicks=30,ExitFrame=-2}]});
            }
        }
        p.Save(path);return path;
    }
    static async Task Frame(CharacterEditorViewModel model,RelayCommand command)
    {Assert.True(command.CanExecute(null),model.StructureAuthoringHint);command.Execute(null);await model.EditorTask;}
    static async Task History(CharacterEditorViewModel model,bool redo)
    {var command=redo?model.RedoCommand:model.UndoCommand;Assert.True(command.CanExecute(null));command.Execute(null);await model.EditorTask;}

    [UiFact]public async Task MixedAssetFrameAndAnimationHistoryKeepsSelectionAndSavedCheckpoint()
    {
        string path=Seed();using var model=new CharacterEditorViewModel();await model.OpenProjectAsync(path);
        string id=await model.CreateBlankImageAsync(3,2);var pixels=model.CreateAssetPixelEditorSession(id)!;Assert.True(await pixels.ApplyStroke([0,7,1,2,7,0]));
        await model.UseImageOnLayerAsync(id);Assert.Equal(id,Assert.Single(model.LayerRows).ImageId);
        await Frame(model,model.DuplicateFrameCommand);Assert.Equal(3,model.FrameRows.Length);Assert.Equal(1,model.SelectedFrameIndex);Assert.Equal(id,Assert.Single(model.LayerRows).ImageId);
        await Frame(model,model.MoveFrameEarlierCommand);Assert.Equal(0,model.SelectedFrameIndex);
        await History(model,false);Assert.Equal(1,model.SelectedFrameIndex);Assert.Equal(3,model.FrameRows.Length);
        await History(model,false);Assert.Equal(0,model.SelectedFrameIndex);Assert.Equal(2,model.FrameRows.Length);
        await History(model,true);Assert.Equal(1,model.SelectedFrameIndex);Assert.Equal(id,Assert.Single(model.LayerRows).ImageId);
        Assert.True(await model.SaveAsync());Assert.False(model.IsDirty);
        await History(model,false);Assert.True(model.IsDirty);Assert.Equal(2,model.FrameRows.Length);
        await History(model,true);Assert.False(model.IsDirty);Assert.Equal(1,model.SelectedFrameIndex);
        int created=await model.CreateAnimationAsync("Authored");Assert.Equal(1,created);Assert.Equal(created,model.SelectedAnimationIndex);Assert.Single(model.FrameRows);Assert.Empty(model.LayerRows);
        await model.UseImageOnLayerAsync(id);await Frame(model,model.AddFrameAfterCommand);Assert.Equal(2,model.FrameRows.Length);Assert.Equal(1,model.SelectedFrameIndex);
        await Frame(model,model.DeleteFrameCommand);Assert.Single(model.FrameRows);Assert.Equal(0,model.SelectedFrameIndex);
        int copied=await model.DuplicateAnimationAsync("Authored copy");Assert.Equal(2,copied);Assert.Equal(copied,model.SelectedAnimationIndex);
        Assert.True(await model.RenameAnimationAsync("Renamed"));Assert.Equal("Renamed",model.AnimationNames[copied]);Assert.True(await model.DeleteAnimationAsync());Assert.Equal(2,model.AnimationNames.Length);
        await History(model,false);Assert.Equal(copied,model.SelectedAnimationIndex);Assert.Equal("Renamed",model.AnimationNames[copied]);
        Assert.True(await model.SaveAsync());using var reopened=new CharacterEditorViewModel();await reopened.OpenProjectAsync(path);
        Assert.Equal(model.AnimationNames,reopened.AnimationNames);Assert.False(reopened.UndoCommand.CanExecute(null));Assert.False(reopened.IsDirty);
        Assert.Equal(new byte[]{0,7,1,2,7,0},reopened.CreateAssetPixelEditorSession(id)!.ReadPixels());
    }

    [UiFact]public async Task RenameRebuildsStateAndRequestCatalogAndRefusesDependentDeletion()
    {
        string path=Seed(dependencies:true);using var model=new CharacterEditorViewModel();await model.OpenProjectAsync(path);
        var refusal=await Assert.ThrowsAsync<InvalidOperationException>(()=>model.DeleteAnimationAsync());Assert.Contains("Greet",refusal.Message);Assert.False(model.IsDirty);
        Assert.True(await model.RenameAnimationAsync("Salute"));Assert.Equal("Salute",model.AnimationNames[0]);Assert.Equal("Salute",model.StateAnimationsText);
        model.SelectedAnimationIndex=1;await model.SelectionTask;Assert.Equal("Salute",model.AnimationReturnName);
        await History(model,false);Assert.Equal(0,model.SelectedAnimationIndex);Assert.Equal("Greet",model.AnimationNames[0]);Assert.Equal("Greet",model.StateAnimationsText);Assert.False(model.IsDirty);
        await History(model,true);Assert.Equal("Salute",model.AnimationNames[0]);Assert.True(model.IsDirty);
        model.RequestAnimationIndex=0;Assert.True(model.RequestCommand.CanExecute(null));model.RequestCommand.Execute(null);await model.RequestTask;Assert.Contains("Salute",model.Position);
    }

    [UiFact]public async Task EmptyCatalogCanCreateAndUndoRedoWithoutDecodedPreview()
    {
        using var model=new CharacterEditorViewModel();await model.OpenProjectAsync(Seed(empty:true));
        Assert.Empty(model.AnimationNames);Assert.True(model.CanAuthorAnimations);Assert.False(model.CanAuthorFrames);
        Assert.Equal(0,await model.CreateAnimationAsync("First"));Assert.True(model.CanPreview);Assert.Equal(0,model.SelectedFrameIndex);
        await History(model,false);Assert.Empty(model.AnimationNames);Assert.Equal(-1,model.SelectedAnimationIndex);Assert.Equal(-1,model.SelectedFrameIndex);Assert.True(model.CanAuthorAnimations);Assert.False(model.IsDirty);
        await History(model,true);Assert.Equal("First",Assert.Single(model.AnimationNames));Assert.Equal(0,model.SelectedAnimationIndex);Assert.Single(model.FrameRows);
    }

    [UiFact]public async Task DraftsRawSourceAndUnknownAnimationDataRefuseWithoutMutation()
    {
        string path=Seed();using var model=new CharacterEditorViewModel();await model.OpenProjectAsync(path);
        model.DurationTicksText="bad";Assert.False(model.CanAuthorAnimations);Assert.False(model.AddFrameAfterCommand.CanExecute(null));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>model.CreateAnimationAsync("Blocked"));Assert.Contains("draft",model.StructureStatus,StringComparison.OrdinalIgnoreCase);Assert.False(model.IsDirty);
        model.DurationTicksText="10";Assert.True(model.CanAuthorAnimations);await Assert.ThrowsAnyAsync<ArgumentException>(()=>model.CreateAnimationAsync("gReEt"));Assert.Single(model.AnimationNames);Assert.False(model.IsDirty);
        string raw=Path.Combine(root,"raw.acs");AcsCompiler.Compile(ProjectDocument.Open(path),raw);await model.OpenAsync(raw);
        Assert.False(model.CanAuthorAnimations);await Assert.ThrowsAsync<InvalidOperationException>(()=>model.CreateAnimationAsync("No"));Assert.Contains("read-only",model.StructureAuthoringHint,StringComparison.OrdinalIgnoreCase);
        var changed=ProjectDocument.Open(path);changed.Model.Animations[0].Tail=[1,2];string opaque=Path.Combine(root,"opaque");changed.Save(opaque);
        await model.OpenProjectAsync(opaque);Assert.False(model.CanAuthorFrames);Assert.Contains("opaque",model.StructureAuthoringHint,StringComparison.OrdinalIgnoreCase);Assert.False(model.IsDirty);
    }

    [UiFact]public async Task RejectedReentrantAuthoringCannotReleaseTheActiveOperationGuard()
    {
        using var model=new CharacterEditorViewModel();await model.OpenProjectAsync(Seed());
        bool observed=false,guardRetained=false;Task<int>? rejected=null;
        model.PropertyChanged+=(_,e)=>
        {
            if(e.PropertyName!=nameof(model.CanAuthorAnimations)||model.CanAuthorAnimations||observed)return;
            observed=true;rejected=model.CreateAnimationAsync("Reentrant");guardRetained=!model.CanAuthorAnimations;
        };
        Assert.Equal(1,await model.CreateAnimationAsync("Only created"));Assert.True(observed);Assert.True(guardRetained);
        await Assert.ThrowsAsync<InvalidOperationException>(async()=>await rejected!);
        Assert.Equal(new[]{"Greet","Only created"},model.AnimationNames);Assert.True(model.CanAuthorAnimations);
    }

    [UiFact]public void BoundAnimationListKeepsSelectionAcrossCatalogResetAndStructuralHistory()
    {
        string path=Seed();Exception? error=null;
        var thread=new Thread(()=>
        {
            var dispatcher=Dispatcher.CurrentDispatcher;dispatcher.InvokeAsync(async()=>
            {
                CharacterEditorWindow? window=null;CharacterEditorViewModel? model=null;
                try
                {
                    window=new CharacterEditorWindow();model=(CharacterEditorViewModel)window.DataContext;
                    var list=(ListBox)((FrameworkElement)window.Named("AnimationsPane")).FindName("AnimationList");var frames=(ListBox)window.Named("SourceTimeline");
                    var content=(FrameworkElement)window.Content;
                    void Arrange(){content.Measure(new Size(964,640));content.Arrange(new Rect(0,0,964,640));content.UpdateLayout();}
                    Arrange();await model.OpenProjectAsync(path);model.SelectedFrameIndex=1;
                    int created=await model.CreateAnimationAsync("Bound");await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Arrange();
                    int Listed()=>Assert.IsType<AnimationListItem>(list.SelectedItem).Index; // the list is sorted by name; items keep source indices
                    Assert.Equal(created,model.SelectedAnimationIndex);Assert.Equal(created,Listed());Assert.Equal(0,frames.SelectedIndex);
                    await History(model,false);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Arrange();Assert.Equal(0,Listed());Assert.Equal(1,frames.SelectedIndex);
                    await History(model,true);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Arrange();Assert.Equal(created,Listed());Assert.Equal(0,frames.SelectedIndex);
                }
                catch(Exception ex){error=ex;}
                finally{if(model!=null){model.UnsavedChangesPrompt=()=>Task.FromResult(UnsavedChoice.Discard);model.Dispose();}window?.Close();dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);}
            });Dispatcher.Run();
        }){IsBackground=true};thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(30)));Assert.Null(error);
    }
}
