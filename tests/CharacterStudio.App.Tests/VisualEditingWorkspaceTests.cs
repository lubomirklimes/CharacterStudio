using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CharacterStudio.App;
using Xunit;
using Xunit.Sdk;

namespace CharacterStudio.App.Tests;

[XunitTestCaseDiscoverer("CharacterStudio.App.Tests.UiFactDiscoverer", "CharacterStudio.App.Tests")]
public sealed class VisualFixtureFactAttribute:FactAttribute
{
    public VisualFixtureFactAttribute(){if(Environment.GetEnvironmentVariable("AGENTSTUDIO_GATE_K_FIXTURES") is not {} root||!Directory.Exists(root))Skip="Set AGENTSTUDIO_GATE_K_FIXTURES to the visual editing fixture directory.";}
}

public sealed class VisualEditingWorkspaceTests
{
    // In-process WPF binding/layout acceptance, independent of desktop screen-capture availability.
    [VisualFixtureFact] public void PandaAndGenieBindActualWorkspaceWithSharedSelectionAndPlacement()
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
                    string fixtures=Environment.GetEnvironmentVariable("AGENTSTUDIO_GATE_K_FIXTURES")!;
                    var content=(FrameworkElement)window.Content;
                    foreach(string name in new[]{"Panda","Genie"})
                    {
                        await vm.OpenProjectAsync(Path.Combine(fixtures,name));Assert.True(vm.IsProject);
                        vm.SelectedAnimationIndex=Array.IndexOf(vm.AnimationNames,name=="Genie"?"Greet":"EatingBamboo");await vm.SelectionTask;
                        vm.Zoom=1;vm.SetTimelineSelection([0,2],2);vm.EditMode=true;
                        ((TabControl)window.Named("DetailsTabs")).SelectedIndex=1;
                        Assert.True(vm.CanDirectEdit);var original=vm.LayerRows[0];Assert.True(vm.BeginLayerGesture(0));
                        vm.EndLayerGesture(2,-1);await vm.EditorTask;Assert.Equal(original.X+2,vm.LayerRows[0].X);Assert.Equal((original.Y-1).ToString(),vm.LayerYText);
                        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.Equal(original.X,vm.LayerRows[0].X);
                        vm.SetTimelineSelection([0,2],2);
                        foreach(var size in new[]{new Size(1280,850),new Size(980,680),new Size(820,600)})
                        {
                            window.Width=size.Width;window.Height=size.Height;
                            content.Measure(new Size(size.Width-16,size.Height-40));content.Arrange(new Rect(0,0,size.Width-16,size.Height-40));content.UpdateLayout();
                            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                            Assert.Equal(new[]{0,2},((ListBox)window.Named("SourceTimeline")).SelectedItems.OfType<EditorFrameRow>().Select(r=>r.Index).Order());
                            Assert.Equal(2,vm.SelectedFrameIndex);
                            var canvas=(Canvas)window.Named("LayerCanvas");
                            Assert.NotEmpty(canvas.Children.OfType<System.Windows.Shapes.Rectangle>());
                            Assert.True(content.ActualWidth>0&&content.ActualHeight>0);
                        }
                        vm.UnsavedChangesPrompt=()=>Task.FromResult(UnsavedChoice.Discard);
                    }
                }
                catch(Exception ex){error=ex;}
                finally{if(vm!=null){vm.UnsavedChangesPrompt=()=>Task.FromResult(UnsavedChoice.Discard);vm.Dispose();}window?.Close();dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);}
            });
            Dispatcher.Run();
        }){IsBackground=true};thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(90)),"WPF acceptance timed out.");Assert.Null(error);
    }
}
