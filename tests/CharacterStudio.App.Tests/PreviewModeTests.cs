using System.IO;
using System.Text.Json;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

public sealed class PreviewModeTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-preview-mode-"+Guid.NewGuid().ToString("N"));
    public PreviewModeTests()
    {
        Directory.CreateDirectory(root);
        ProjectBlob Blob(string path,byte[] bytes){File.WriteAllBytes(Path.Combine(root,path),bytes);return new(){Path=path,Bytes=bytes.Length,Sha256=ProjectStore.Hash(bytes)};}
        ProjectFrame Frame(ushort ticks,short exit)=>new(){DurationTicks=ticks,ExitFrame=exit,Layers=[new(){ImageId="image"}]};
        var model=new CharacterProject{SourceSha256=new string('0',64),SourceBytes=96,Metadata=new(){Major=2,Minor=1,Width=2,Height=1,TransparentIndex=0,Palette=[0,0x00ff0000]},
            Animations=[new(){Name="Greet",StoredName="GREET",ReturnType=2,Frames=[Frame(5,-2),Frame(7,-2),Frame(9,-1)]},
                        new(){Name="Wave",StoredName="WAVE",ReturnType=2,Frames=[Frame(50,1),Frame(50,-1)]}]};
        model.Images.Add(new(){Id="image",Width=2,Height=1,Original=Blob("original.bin",[1,2,0,1,0,0,4,0,0,0,1,0,0,0]),Indices=Blob("indices.bin",[1,0,0,0])});
        File.WriteAllBytes(Path.Combine(root,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(model,ProjectStore.Json));
    }
    public void Dispose()=>Directory.Delete(root,true);

    async Task<CharacterEditorViewModel> Open(Func<double> clock)
    {
        var vm=new CharacterEditorViewModel(milliseconds:clock);await vm.OpenProjectAsync(root);
        vm.SelectedAnimationIndex=0;await vm.SelectionTask;return vm;
    }

    [UiFact] public async Task IndicatorReflectsTheEngineThatRendersThePreview()
    {
        double time=0;using var vm=await Open(()=>time);
        Assert.Equal(PreviewMode.SourceOrder,vm.ActivePreviewMode);Assert.Equal("Source order",vm.PreviewModeLabel);Assert.Equal("Greet",vm.PreviewSubjectText);
        vm.SemanticPreview=true;await vm.SelectionTask;
        Assert.Equal(PreviewMode.FollowBranches,vm.ActivePreviewMode);Assert.Equal("With branching",vm.PreviewModeLabel);Assert.False(vm.IsShowingOtherAnimation);
        vm.SemanticPreview=false;await vm.SelectionTask;Assert.Equal(PreviewMode.SourceOrder,vm.ActivePreviewMode);

        var raised=new List<string?>();vm.PropertyChanged+=(_,e)=>raised.Add(e.PropertyName);
        vm.RequestAnimationIndex=1;vm.RequestCommand.Execute(null);await vm.RequestTask;
        Assert.Equal(PreviewMode.AgentPlayback,vm.ActivePreviewMode);Assert.Contains(nameof(vm.PreviewModeLabel),raised);
        Assert.Equal("Wave",vm.DisplayedAnimationName);Assert.StartsWith("Wave · request #",vm.PreviewSubjectText);
        Assert.True(vm.IsShowingOtherAnimation);Assert.Contains("Greet",vm.SelectionMismatchText);
        time=5000;vm.Tick();Assert.Contains("finished",vm.PreviewSubjectText);

        // Interrupting Wave with Greet first plays Wave's exit route; the indicator names both.
        vm.RequestAnimationIndex=1;vm.RequestCommand.Execute(null);await vm.RequestTask;time=5100;vm.Tick();
        vm.RequestAnimationIndex=0;vm.InterruptCommand.Execute(null);await vm.RequestTask;
        Assert.Equal("Wave",vm.DisplayedAnimationName);Assert.Contains("exit route (interrupted), then Greet",vm.PreviewSubjectText);
        time=7000;vm.Tick();Assert.Equal("Greet",vm.DisplayedAnimationName);Assert.False(vm.IsShowingOtherAnimation);Assert.Equal("",vm.SelectionMismatchText);

        vm.StopCommand.Execute(null);Assert.Equal(PreviewMode.SourceOrder,vm.ActivePreviewMode);Assert.Equal("Greet",vm.PreviewSubjectText);
    }

    static async Task Settle(CharacterEditorViewModel vm)
    { Task current; do { current=vm.RequestTask; await current; } while(!ReferenceEquals(current,vm.RequestTask)); }

    [UiFact] public async Task SequenceIsReusableAndReportsEachStepsOutcome()
    {
        double time=0;using var vm=await Open(()=>time);
        vm.RequestAnimationIndex=0;vm.AddRequestStepCommand.Execute(null);vm.AddRequestStepCommand.Execute(null); // duplicates are allowed
        vm.RequestAnimationIndex=1;vm.AddRequestStepCommand.Execute(null);
        Assert.Equal(new[]{"Greet","Greet","Wave"},vm.RequestSequence.Select(s=>s.Name));
        Assert.True(vm.MoveSequenceStep(2,0));Assert.Equal(new[]{"Wave","Greet","Greet"},vm.RequestSequence.Select(s=>s.Name));
        for(int run=0;run<2;run++)
        {
            (run==0?vm.PlaySequenceCommand:vm.ReplaySequenceCommand).Execute(null);await Settle(vm);
            Assert.True(vm.IsSequencePlaying);Assert.False(vm.RemoveStepCommand.CanExecute(null)); // the configuration is locked while it runs
            Assert.Equal("Playing",vm.RequestSequence[0].RunStatus);Assert.Equal("Waiting",vm.RequestSequence[2].RunStatus);
            Assert.Contains(vm.LiveQueueRows,r=>r.Contains("Wave · playing"));Assert.Contains(vm.LiveQueueRows,r=>r.Contains("Greet · waiting"));
            time+=5000;vm.Tick();await Settle(vm);
            Assert.False(vm.IsSequencePlaying);Assert.All(vm.RequestSequence,s=>Assert.Equal("Done",s.RunStatus));Assert.Empty(vm.LiveQueueRows);
            Assert.Equal(3,vm.RequestSequence.Count); // still configured and replayable
        }
        Assert.Contains(vm.RequestHistory,h=>h.Text=="Sequence finished");Assert.Contains(vm.RequestHistory,h=>h.Text.EndsWith("Greet completed"));
    }

    [UiFact] public async Task InterruptStepTakesTheExitRouteAfterItsDelayAndStopKeepsTheSequence()
    {
        double time=0;using var vm=await Open(()=>time);
        vm.RequestAnimationIndex=1;vm.AddRequestStepCommand.Execute(null);
        vm.RequestAnimationIndex=0;vm.AddInterruptStepCommand.Execute(null);vm.RequestSequence[1].DelayMs=200;
        Assert.Contains("interrupts after 200 ms",vm.RequestSequence[1].ModeText);
        vm.PlaySequenceCommand.Execute(null);await Settle(vm);
        time=100;vm.Tick();await Settle(vm);Assert.Equal("Waiting",vm.RequestSequence[1].RunStatus); // delay not reached yet
        time=250;vm.Tick();await Settle(vm);
        Assert.Equal("Interrupted",vm.RequestSequence[0].RunStatus);
        Assert.Contains(vm.RequestHistory,h=>h.Text.Contains("exit route of Wave (interrupted)"));
        Assert.Contains("exit route (interrupted), then Greet",vm.PreviewSubjectText);
        time=5000;vm.Tick();await Settle(vm);Assert.Equal("Done",vm.RequestSequence[1].RunStatus);Assert.False(vm.IsSequencePlaying);

        vm.PlaySequenceCommand.Execute(null);await Settle(vm);
        vm.StopRequestsCommand.Execute(null);
        Assert.False(vm.IsSequencePlaying);Assert.All(vm.RequestSequence,s=>Assert.Equal("Stopped",s.RunStatus));
        Assert.Equal(2,vm.RequestSequence.Count);Assert.Contains(vm.RequestHistory,h=>h.Text=="Sequence stopped");
        Assert.Equal(PreviewMode.SourceOrder,vm.ActivePreviewMode);
    }

    [UiFact] public async Task StateSectionNamesTheMappedAnimationAndQueueEqualsRequest()
    {
        double time=0;using var vm=await Open(()=>time);
        // Queue is a compatibility alias: the scheduler's non-interrupting request already appends FIFO.
        vm.RequestAnimationIndex=1;vm.QueueCommand.Execute(null);await Settle(vm);vm.QueueCommand.Execute(null);await Settle(vm);
        Assert.Contains(vm.LiveQueueRows,r=>r.Contains("Wave · playing"));Assert.Contains(vm.LiveQueueRows,r=>r.Contains("Wave · waiting"));
        Assert.Equal("",vm.SelectedStateMappingText); // this synthetic character has no states
    }

    [UiFact] public void RequestPickerIsAlphabeticalAndFiltersTypedTextCaseInsensitively()
    {
        Exception? error=null;
        var thread=new Thread(()=>
        {
            var dispatcher=System.Windows.Threading.Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async()=>
            {
                System.Windows.Window? window=null;
                try
                {
                    var vm=await Open(()=>0);var view=new PlaybackView{DataContext=vm};
                    window=new System.Windows.Window{Content=view,Width=420,Height=700,Left=-3000,ShowActivated=false};window.Show();
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    var picker=Assert.IsType<System.Windows.Controls.ComboBox>(view.FindName("RequestPicker"));
                    Assert.Equal(new[]{"Greet","Wave"},picker.Items.Cast<string>()); // sorted view; ACS order untouched
                    var box=Assert.IsType<System.Windows.Controls.TextBox>(picker.Template.FindName("PART_EditableTextBox",picker));
                    box.Text="AV";await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    Assert.Equal(new[]{"Wave"},picker.Items.Cast<string>());
                    var enter=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,System.Windows.PresentationSource.FromVisual(box)!,0,System.Windows.Input.Key.Enter)
                        {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
                    string before=$"text={picker.Text} sel={picker.SelectedItem} open={picker.IsDropDownOpen}";box.RaiseEvent(enter);Assert.True(enter.Handled,before+$" after text={picker.Text} idx={vm.RequestAnimationIndex}");
                    Assert.True(vm.RequestAnimationIndex==1,before+$" | after text={picker.Text} sel={picker.SelectedItem} idx={vm.RequestAnimationIndex} items={string.Join(",",picker.Items.Cast<string>())}");Assert.Equal("Wave",picker.Text);Assert.Equal(2,picker.Items.Count);
                    vm.AddRequestStepCommand.Execute(null);vm.AddRequestStepCommand.Execute(null);Assert.Equal(new[]{"Wave","Wave"},vm.RequestSequence.Select(s=>s.Name));
                    vm.Dispose();
                }
                catch(Exception ex){error=ex;}
                finally{window?.Close();dispatcher.BeginInvokeShutdown(System.Windows.Threading.DispatcherPriority.Background);}
            });
            System.Windows.Threading.Dispatcher.Run();
        }){IsBackground=true};
        thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(30)));Assert.Null(error);
    }

    [UiFact] public async Task AnimationListIsSortedWithoutChangingSourceOrder()
    {
        double time=0;using var vm=await Open(()=>time);
        Assert.Equal(2,await vm.CreateAnimationAsync("alpha"));
        var list=vm.Animations;
        Assert.Equal(new[]{"alpha","Greet","Wave"},list.SortedAnimations.Select(i=>i.Name));Assert.Equal(new[]{2,0,1},list.SortedAnimations.Select(i=>i.Index));
        Assert.Equal(new[]{"Greet","Wave","alpha"},vm.AnimationNames); // source/project order unchanged
        list.SelectedAnimationItem=list.SortedAnimations[2];await vm.SelectionTask;Assert.Equal(1,vm.SelectedAnimationIndex);Assert.Equal("Wave",list.SelectedAnimationItem!.Name);
    }

    [UiFact] public async Task EmptyFramesShowNoSelectedLayerAndNeutralMouthAvailability()
    {
        double time=0;using var vm=await Open(()=>time);
        await vm.CreateAnimationAsync("Blank"); // one frame without layers
        Assert.Empty(vm.LayerRows);Assert.False(vm.HasSelectedLayer);Assert.Equal("New layer",vm.LayerImageLabel);Assert.False(vm.CanOpenPixelEditor);
        Assert.False(vm.CanEditMouthOverlays);Assert.NotEmpty(vm.MouthOverlayUnavailableReason);Assert.Equal("",vm.MouthDraftError);Assert.False(vm.RemoveMouthEditorCommand.CanExecute(null));
        Assert.All(vm.BranchDrafts,b=>Assert.False(b.Enabled));Assert.Equal("",vm.FrameControlError);
        vm.SelectedAnimationIndex=0;await vm.SelectionTask;
        Assert.True(vm.HasSelectedLayer);Assert.Equal("Image",vm.LayerImageLabel);Assert.True(vm.CanEditMouthOverlays);Assert.False(vm.MouthRecordExists);
        Assert.False(vm.RemoveMouthEditorCommand.CanExecute(null)); // nothing to remove for this shape yet
    }

    [UiFact] public async Task GifImportIsOneUndoStepAndExportReproducesTheFrames()
    {
        double time=0;using var vm=await Open(()=>time);
        var gifBytes=new MemoryStream(); // 2×1 GIF: red/transparent, then transparent/red, then red/transparent again (a repeat)
        Imaging.GifEncoder.Write(gifBytes,2,1,[0x000000,0xFF0000],0,[new([1,0],5),new([0,1],0),new([1,0],12)],0);
        var gif=Imaging.GifDecoder.Decode(gifBytes.ToArray());
        var plan=vm.PlanGifImport(gif,new());
        Assert.Equal(new ushort[]{5,10,12},plan.Frames.Select(f=>f.DurationTicks)); // 0 cs follows browsers (100 ms)
        Assert.Equal(1,plan.AdjustedDelays);Assert.Equal(0,plan.ApproximatePixels);Assert.Equal(1,plan.DistinctImages); // one red pixel image reused at two offsets
        Assert.Equal((short)1,plan.Frames[1].X); // only the visible pixel is stored, placed at its offset
        int animations=vm.AnimationNames.Length;
        int index=await vm.ImportGifAsync(plan,"Imported");
        Assert.Equal(animations,index);Assert.Equal(index,vm.SelectedAnimationIndex);Assert.Equal(3,vm.FrameRows.Length);Assert.True(vm.IsDirty);
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.Equal(animations,vm.AnimationNames.Length);
        vm.RedoCommand.Execute(null);await vm.EditorTask;Assert.Contains("Imported",vm.AnimationNames);
        vm.SelectedAnimationIndex=Array.IndexOf(vm.AnimationNames,"Imported");await vm.SelectionTask;

        string file=Path.Combine(root,"export.gif");
        var result=await vm.ExportGifAsync(file);
        Assert.NotNull(result);Assert.Equal(0,result!.ApproximatePixels);
        var exported=Imaging.GifDecoder.Decode(File.ReadAllBytes(file));
        Assert.Equal(new[]{5,10,12},exported.Frames.Select(f=>f.DelayCentiseconds));Assert.Equal(0,exported.LoopCount);
        for(int i=0;i<3;i++)Assert.Equal(gif.Frames[i].Image.ToArray(),exported.Frames[i].Image.ToArray());

        int replaced=await vm.ImportGifAsync(vm.PlanGifImport(gif,new(ZeroDelayAsBrowser:false)),null);
        Assert.Equal(vm.SelectedAnimationIndex,replaced);Assert.Equal(new ushort[]{5,1,12},vm.LoadedCharacter!.Animations[replaced].Frames.Select(f=>f.DurationTicks));
    }

    [UiFact] public void BackgroundRemovalOnlyClearsColorConnectedToTheBorder()
    {
        // 5×5: white border ring, black outline ring, white center (enclosed "fur" must stay).
        byte[] White={250,250,250,255},Black={0,0,0,255};
        var rgba=new byte[5*5*4];
        for(int y=0;y<5;y++)for(int x=0;x<5;x++){bool ring=x is 1 or 3&&y is >=1 and <=3||y is 1 or 3&&x is >=1 and <=3;(ring?Black:White).CopyTo(rgba,(y*5+x)*4);}
        int cleared=CharacterEditorViewModel.ClearBackground(rgba,5,5,[255,255,255],24);
        Assert.Equal(16,cleared);Assert.Equal(0,rgba[3]);Assert.Equal(255,rgba[(2*5+2)*4+3]);Assert.Equal(255,rgba[(1*5+1)*4+3]);
    }

    [UiFact] public async Task DurationAndLayerDraftsCommitOrRevertWithValidationAndUndo()
    {
        double time=0;using var vm=await Open(()=>time);
        vm.DurationTicksText="12";Assert.True(vm.CommitDurationDraft());Assert.Equal(12,vm.FrameRows[0].Ticks);Assert.True(vm.IsDirty);
        Assert.False(vm.CommitDurationDraft()); // nothing pending
        vm.DurationTicksText="abc";Assert.False(vm.CommitDurationDraft());Assert.NotEmpty(vm.DurationError);Assert.Equal(12,vm.FrameRows[0].Ticks);
        vm.RevertDurationDraft();Assert.Equal("12",vm.DurationTicksText);Assert.Empty(vm.DurationError);
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.Equal(5,vm.FrameRows[0].Ticks);

        vm.LayerXText="3";Assert.True(vm.CommitLayerDraft());await vm.EditorTask;Assert.Equal(3,vm.LayerRows[0].X);Assert.Equal(0,vm.SelectedFrameIndex);
        vm.LayerYText="x";Assert.False(vm.CommitLayerDraft());Assert.NotEmpty(vm.LayerError);
        vm.RevertLayerDraft();Assert.Equal("0",vm.LayerYText);Assert.False(vm.HasPendingLayerEdit);
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.Equal(0,vm.LayerRows[0].X);
    }

    [UiFact] public async Task TimelineSelectionFollowsThePreviewWhenItRestsAndUsesOneBasedLabels()
    {
        double time=0;using var vm=await Open(()=>time);
        Assert.Equal(0,vm.SelectedFrameIndex);Assert.StartsWith("Frame 1 ",vm.FrameRows[0].Label);Assert.StartsWith("Frame 1 of 3",vm.SelectedFrameSummary);
        Assert.Equal("Frame 2  (7 ticks)",vm.FrameTargetChoices[1].Label);Assert.Contains("exit end",vm.FrameRows[2].Controls);Assert.Contains("exit continue",vm.FrameRows[0].Controls);

        vm.PlayCommand.Execute(null);time=60;vm.Tick();Assert.Equal(0,vm.SelectedFrameIndex); // running playback never rewrites the selection
        vm.PauseCommand.Execute(null);Assert.Equal(1,vm.SelectedFrameIndex);Assert.Equal("7",vm.DurationTicksText);Assert.StartsWith("Frame 2 of 3",vm.SelectedFrameSummary);
        vm.StepCommand.Execute(null);Assert.Equal(2,vm.SelectedFrameIndex);Assert.Equal("9",vm.DurationTicksText);
        vm.StopCommand.Execute(null);Assert.Equal(0,vm.SelectedFrameIndex);

        // A pending draft keeps its frame; the preview may move but the editor selection does not.
        vm.DurationTicksText="33";vm.StepCommand.Execute(null);Assert.Equal(0,vm.SelectedFrameIndex);Assert.Equal("33",vm.DurationTicksText);
    }
}
