using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

public sealed class VisualEditingTests:IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-visual-ui-"+Guid.NewGuid().ToString("N"));
    public VisualEditingTests()
    {
        var p=ProjectDocument.CreateAuthored(8,8,[0u,0xffffffu],0);var h=new ProjectEditHistory(p.Model);string id=p.AddBlankImage(h,2,2);
        ProjectLayerEditing.Add(p.Model,h,0,0,id);p.DuplicateFrame(h,0,0);p.DuplicateFrame(h,0,1);p.Save(root);
    }
    public void Dispose(){if(Directory.Exists(root))Directory.Delete(root,true);}
    [UiFact] public async Task StructureFeedbackIsShownInTheStatusBarEvenWhenRepeated()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(root);
        vm.DuplicateFrameCommand.Execute(null);await vm.EditorTask;Assert.EndsWith("applied.",vm.StructureStatus);Assert.Equal(vm.StructureStatus,vm.ActivityText);
        Assert.False(vm.ApplyTimelineDuration(vm.TimelineSelection,65536));Assert.Contains("65535",vm.ActivityText);
        // The same message again after other activity is shown again (it is raised even though the text did not change).
        string refusal=vm.StructureStatus;vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.StartsWith("Undo:",vm.ActivityText);
        Assert.False(vm.ApplyTimelineDuration(vm.TimelineSelection,65536));Assert.Equal(refusal,vm.ActivityText);
        // Snap settings are independent of the Preview/Edit mode and survive switching.
        vm.EditMode=true;vm.SnapToGrid=true;vm.GridSize=8;vm.EditMode=false;vm.EditMode=true;Assert.True(vm.SnapToGrid);Assert.Equal(8,vm.GridSize);
        vm.GridSize=0;vm.GridSize=257;Assert.Equal(8,vm.GridSize);
    }
    [UiFact] public async Task SelectionBatchTimingMoveAndUndoRestoreTheSharedFrame()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(root);
        vm.SetTimelineSelection([0,2],2);Assert.Equal(2,vm.SelectedFrameIndex);Assert.Equal(new[]{0,2},vm.TimelineSelection);
        Assert.True(vm.ApplyTimelineDuration(vm.TimelineSelection,42));Assert.Equal(new[]{0,2},vm.TimelineSelection);Assert.Equal("42",vm.DurationTicksText);
        Assert.False(vm.ApplyTimelineDuration(vm.TimelineSelection,65536));Assert.Contains("65535",vm.StructureStatus);
        await vm.MoveTimelineFramesAsync(0);Assert.Equal(new[]{0,1},vm.TimelineSelection);Assert.Equal(0,vm.SelectedFrameIndex);
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.Equal(new[]{0,2},vm.TimelineSelection);Assert.Equal(2,vm.SelectedFrameIndex);
        vm.RedoCommand.Execute(null);await vm.EditorTask;Assert.Equal(new[]{0,1},vm.TimelineSelection);
        vm.DuplicateFrameCommand.Execute(null);await vm.EditorTask;Assert.Equal(5,vm.FrameRows.Length);Assert.Equal(new[]{2,3},vm.TimelineSelection);
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.Equal(3,vm.FrameRows.Length);
        vm.SetTimelineSelection([0,2],2);vm.DurationTicksText="17";vm.CommitDurationDraft();Assert.Equal(new[]{0,2},vm.TimelineSelection);
        vm.EditMode=true;Assert.True(vm.BeginLayerGesture(0));vm.EndLayerGesture(1,0);await vm.EditorTask;Assert.Equal(new[]{0,2},vm.TimelineSelection);
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.Equal(new[]{0,2},vm.TimelineSelection);
    }
    [UiFact] public async Task DragDraftDoesNotMutateUntilReleaseAndCancelDoesNotAddHistory()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(root);
        Assert.False(vm.BeginLayerGesture(0));vm.EditMode=true;Assert.True(vm.CanDirectEdit);Assert.True(vm.BeginLayerGesture(0));
        for(int i=1;i<=20;i++)vm.UpdateLayerGesture(i,-i);
        Assert.Equal(0,vm.LayerRows[0].X);Assert.False(vm.IsDirty);vm.CancelLayerGesture();Assert.False(vm.UndoCommand.CanExecute(null));
        Assert.True(vm.BeginLayerGesture(0));Assert.True(vm.EndLayerGesture(3,-2));await vm.EditorTask;
        Assert.Equal(3,vm.LayerRows[0].X);Assert.Equal("-2",vm.LayerYText);Assert.True(vm.IsDirty);
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.Equal(0,vm.LayerRows[0].X);Assert.False(vm.UndoCommand.CanExecute(null));
        vm.RedoCommand.Execute(null);await vm.EditorTask;Assert.Equal(3,vm.LayerRows[0].X);
        Assert.True(await vm.SaveAsync());using var reopened=new CharacterEditorViewModel();await reopened.OpenProjectAsync(root);Assert.Equal(3,reopened.LayerRows[0].X);
    }
    [UiFact] public async Task SnappingNudgingPreciseFieldsAndPlaybackGuards()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(root);vm.EditMode=true;vm.SnapToGrid=true;vm.GridSize=4;
        Assert.True(vm.BeginLayerGesture(0));Assert.Equal(new System.Windows.Point(4,-4),vm.UpdateLayerGesture(3,-3));vm.EndLayerGesture(3,-3);await vm.EditorTask;
        Assert.Equal(4,vm.LayerRows[0].X);vm.SnapToGrid=false;Assert.True(vm.NudgeLayer(1,0));await vm.EditorTask;Assert.Equal(5,vm.LayerRows[0].X);
        vm.LayerXText="7";Assert.False(vm.CanDirectEdit);vm.CommitLayerDraft();await vm.EditorTask;Assert.Equal(7,vm.LayerRows[0].X);
        Assert.True(vm.BeginLayerGesture(0));Assert.Equal(short.MaxValue,vm.UpdateLayerGesture(100000,0).X);vm.CancelLayerGesture();
        vm.PlayCommand.Execute(null);Assert.False(vm.CanDirectEdit);Assert.False(vm.BeginLayerGesture(0));Assert.False(vm.CanTimelineEdit);
        vm.StopCommand.Execute(null);Assert.True(vm.CanDirectEdit);vm.EditMode=false;Assert.False(vm.NudgeLayer(1,0));
    }
    [UiTheory][InlineData(2,4,4)][InlineData(-2,4,-4)][InlineData(1.49,1,1)][InlineData(-1.5,1,-2)]
    public void SnapUsesSymmetricPixelRounding(double value,int grid,int expected)=>Assert.Equal(expected,CharacterEditorViewModel.SnapOffset(value,grid));

    [UiFact] public async Task SharedImagesReusePreviewBitmapsAndEmptyHoldFramesExplainTheGuard()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(root);vm.EditMode=true;
        vm.DuplicateLayerCommand.Execute(null);await vm.EditorTask;
        var layers=vm.PreviewLayers;Assert.Same(layers[0].Image,layers[1].Image);Assert.Same(layers[0].Image,vm.PreviewLayers[0].Image);
        vm.RemoveLayerCommand.Execute(null);await vm.EditorTask;vm.RemoveLayerCommand.Execute(null);await vm.EditorTask;
        Assert.False(vm.CanDirectEdit);Assert.Contains("no image layers",vm.DirectEditHint);Assert.False(vm.BeginLayerGesture(0));
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.True(vm.CanDirectEdit);
    }

    [UiFact] public void WpfExtendedSelectionSurvivesRefreshAndBoundaryDragSelectsItsFrame()
    {
        Exception? error=null;
        var thread=new Thread(()=>
        {
            var dispatcher=Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async()=>
            {
                CharacterEditorWindow? window=null;CharacterEditorViewModel? vm=null;
                try
                {
                    window=new CharacterEditorWindow();vm=(CharacterEditorViewModel)window.DataContext;
                    var content=(FrameworkElement)window.Content;
                    void Arrange(){content.Measure(new Size(1264,810));content.Arrange(new Rect(0,0,1264,810));content.UpdateLayout();}
                    Arrange();await vm.OpenProjectAsync(root);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Arrange();
                    var list=(ListBox)window.Named("SourceTimeline");list.SelectedItems.Add(vm.FrameRows[2]);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Assert.Equal(new[]{0,2},vm.TimelineSelection);Assert.Equal(2,vm.SelectedFrameIndex);
                    vm.ApplyTimelineDuration(vm.TimelineSelection,30);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Arrange();
                    Assert.Equal(new[]{0,2},list.SelectedItems.OfType<EditorFrameRow>().Select(f=>f.Index).Order());
                    vm.UndoCommand.Execute(null);await vm.EditorTask;await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Arrange();
                    Assert.Equal(new[]{0,2},vm.TimelineSelection);
                    var item=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
                    Thumb FindThumb(DependencyObject node)
                    {
                        if(node is Thumb thumb)return thumb;
                        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)try{return FindThumb(VisualTreeHelper.GetChild(node,i));}catch(InvalidOperationException){}
                        throw new InvalidOperationException("No duration boundary.");
                    }
                    var boundary=FindThumb(item);
                    boundary.RaiseEvent(new DragStartedEventArgs(0,0){RoutedEvent=Thumb.DragStartedEvent});
                    boundary.RaiseEvent(new DragDeltaEventArgs(12,0){RoutedEvent=Thumb.DragDeltaEvent});
                    boundary.RaiseEvent(new DragCompletedEventArgs(12,0,false){RoutedEvent=Thumb.DragCompletedEvent});
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Assert.Equal(0,vm.SelectedFrameIndex);Assert.Equal(new[]{0},vm.TimelineSelection);
                    Assert.Equal(16,vm.FrameRows[0].Ticks);Assert.Equal(vm.FrameRows[0],list.SelectedItem);
                }
                catch(Exception ex){error=ex;}
                finally{if(vm!=null){vm.UnsavedChangesPrompt=()=>Task.FromResult(UnsavedChoice.Discard);vm.Dispose();}window?.Close();dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);}
            });
            Dispatcher.Run();
        }){IsBackground=true};thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(30)));Assert.Null(error);
    }
}
