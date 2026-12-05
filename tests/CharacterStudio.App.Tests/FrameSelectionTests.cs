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

public sealed class FrameSelectionTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-frame-selection-"+Guid.NewGuid().ToString("N"));
    public FrameSelectionTests()
    {
        Directory.CreateDirectory(root);
        ProjectBlob Blob(string path,byte[] bytes){File.WriteAllBytes(Path.Combine(root,path),bytes);return new(){Path=path,Bytes=bytes.Length,Sha256=ProjectStore.Hash(bytes)};}
        var model=new CharacterProject{SourceSha256=new string('0',64),SourceBytes=96,Metadata=new(){Major=2,Minor=1,Width=2,Height=1,TransparentIndex=0,Palette=[0,0x00ff0000]},
            Animations=[new(){Name="Greet",StoredName="GREET",ReturnType=2,Frames=[new(){DurationTicks=5,ExitFrame=-2,Layers=[new(){ImageId="image"}]},new(){DurationTicks=7,ExitFrame=-1,Layers=[new(){ImageId="image",X=1}]},new(){DurationTicks=0,ExitFrame=-1}]}]};
        model.Images.Add(new(){Id="image",Width=2,Height=1,Original=Blob("original.bin",[1,2,0,1,0,0,4,0,0,0,1,0,0,0]),Indices=Blob("indices.bin",[1,0,0,0])});
        File.WriteAllBytes(Path.Combine(root,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(model,ProjectStore.Json));
    }
    public void Dispose()=>Directory.Delete(root,true);
    [UiTheory] [InlineData(0)] [InlineData(1)]
    public void BoundFrameSelectorsKeepActualSelectionAfterLayerRefreshAndTabCycles(int frame)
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
                    window=new CharacterEditorWindow();vm=Assert.IsType<CharacterEditorViewModel>(window.DataContext);
                    var content=Assert.IsAssignableFrom<FrameworkElement>(window.Content);
                    void Arrange(){window.Measure(new Size(980,680));window.Arrange(new Rect(0,0,980,680));content.Measure(new Size(964,640));content.Arrange(new Rect(0,0,964,640));content.UpdateLayout();}
                    var editor=Assert.IsType<FrameEditorView>(window.Named("FrameEditorPane"));Assert.Null(editor.FindName("SourceFrameList"));
                    var summary=Assert.IsType<TextBlock>(editor.FindName("SelectedFrameSummary"));var timeline=Assert.IsType<ListBox>(window.Named("SourceTimeline"));var tabs=Assert.IsType<TabControl>(window.Named("DetailsTabs"));
                    void Selected(ushort ticks)
                    {
                        Assert.Equal(frame,vm.SelectedFrameIndex);Assert.Equal(frame,vm.SelectedFrameRow!.Index);
                        Assert.Equal(frame,timeline.SelectedIndex);var selected=Assert.IsType<EditorFrameRow>(timeline.SelectedItem);Assert.Equal(frame,selected.Index);Assert.Equal(ticks,selected.Ticks);
                        Assert.Equal($"Frame {frame+1} of 3",summary.Text);Assert.Equal(ticks.ToString(),Assert.IsType<TextBox>(editor.FindName("DurationInput")).Text);
                    }
                    Arrange();await vm.OpenProjectAsync(root);vm.SelectedFrameIndex=frame;await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Arrange();
                    Selected(frame==0?(ushort)5:(ushort)7);
                    vm.LayerXText="2";Assert.True(vm.ApplyLayerCommand.CanExecute(null));vm.ApplyLayerCommand.Execute(null);await vm.EditorTask;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Arrange();Selected(frame==0?(ushort)5:(ushort)7);
                    vm.DurationTicksText="27";Assert.True(vm.ApplyDurationCommand.CanExecute(null));vm.ApplyDurationCommand.Execute(null);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Arrange();Selected(27);
                    for(int i=0;i<3;i++)
                    {
                        tabs.SelectedIndex=1;Arrange();
                        tabs.SelectedIndex=0;Arrange();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Selected(27);
                    }
                    // A real timeline selection must also update the editor selector and duration.
                    int next=frame==0?1:0;timeline.SelectedItem=vm.FrameRows[next];await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.Equal(next,vm.SelectedFrameIndex);Assert.StartsWith($"Frame {next+1} of 3",summary.Text);Assert.Equal(next==0?"5":"7",vm.DurationTicksText);
                }
                catch(Exception ex){error=ex;}
                finally
                {
                    if(vm!=null){vm.UnsavedChangesPrompt=()=>Task.FromResult(UnsavedChoice.Discard);vm.Dispose();}
                    window?.Close();dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        }){IsBackground=true};
        thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(30)));Assert.Null(error);
    }
}
