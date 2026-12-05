using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CharacterStudio.App;
using Xunit;
using Xunit.Sdk;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;
[XunitTestCaseDiscoverer("CharacterStudio.App.Tests.UiFactDiscoverer", "CharacterStudio.App.Tests")]
public sealed class LocalCorpusFactAttribute : FactAttribute
{
    public LocalCorpusFactAttribute() { if (Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS") == null) Skip = "Set AGENTSTUDIO_CORPUS for local ACS tests."; }
}
public class ViewModelTests
{
    [LocalCorpusFact] public async Task RealMouthOverlayVisemeEventsRestoreBodyOnClearAndStop()
    {
        double time=0;using var vm=new CharacterEditorViewModel(milliseconds:()=>time);await vm.OpenAsync(Genie);
        vm.SelectedAnimationIndex=Array.IndexOf(vm.AnimationNames,"RestPose");await vm.SelectionTask;
        var original=vm.CurrentImage;Assert.NotNull(original);
        await vm.LoadVisemeEventsAsync([new(0,MouthShape.Wide4),new(100,MouthShape.Narrow),new(200,null)]);
        Assert.NotSame(original,vm.CurrentImage);Assert.True(vm.CurrentImage!.IsFrozen);
        time=100;vm.Tick();Assert.Contains("Narrow",vm.MouthStatusText);time=200;vm.Tick();Assert.Same(original,vm.CurrentImage);
        vm.MouthCommand.Execute(null);await vm.MouthTask;Assert.NotSame(original,vm.CurrentImage);
        vm.StopCommand.Execute(null);Assert.Same(original,vm.CurrentImage);
        await vm.OpenAsync(Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!,"Best","Merlin.acs"));Assert.Contains("cleared",vm.MouthStatusText);
    }
    sealed class FakeAudioSink : IAudioSink
    {
        public int Plays,Stops;
        public void Play(WaveAudio clip,double offsetMs)=>Plays++;
        public void Stop()=>Stops++;
        public void Dispose(){}
    }
    [LocalCorpusFact] public async Task GlobalSoundAlsoPlaysEffectsInTimelinePreviewAndStopsOnPause()
    {
        var sink=new FakeAudioSink();double time=0;using var vm=new CharacterEditorViewModel(milliseconds:()=>time,audioSink:sink);
        await vm.OpenAsync(Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!,"Characters","Santa.acs"));
        vm.SelectedAnimationIndex=Array.FindIndex(vm.AnimationNames,a=>a.Equals("Show",StringComparison.OrdinalIgnoreCase));await vm.SelectionTask;
        vm.PlayCommand.Execute(null);for(time=0;time<=5000;time+=20)vm.Tick();Assert.Equal(0,sink.Plays); // sound off: silent
        vm.SoundEnabled=true;await vm.PreviewAudioTask;time=6000;vm.StopCommand.Execute(null);
        vm.PlayCommand.Execute(null);await vm.PreviewAudioTask;for(;time<=11000;time+=20)vm.Tick();
        Assert.True(sink.Plays>0,"Timeline preview plays supported PCM effects when Sound is on.");Assert.DoesNotContain("Requests ·",vm.Position);
        int stops=sink.Stops;vm.PlayCommand.Execute(null);vm.PauseCommand.Execute(null);Assert.True(sink.Stops>stops);
    }
    [LocalCorpusFact] public async Task SequentialPlayFromTheDisplayedFirstFramePlaysItsSoundCue()
    {
        // The first frame is already displayed after selection and after Stop; pressing Play must
        // still play its cue (formerly the cue played only when the drawn frame changed). A resume from Pause does not replay it.
        var sink=new FakeAudioSink();double time=0;using var vm=new CharacterEditorViewModel(milliseconds:()=>time,audioSink:sink);
        // The clock never advances in this test, so only frame 1 (with its cue) is ever presented. First corpus character that has one.
        static bool Cued(Animation a)=>a.Frames.Length>1&&a.Frames[0].Sound>=0&&a.Frames[0].DurationTicks>0;
        string root=Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        string? file=new[]{"Best/Genie.acs","Best/Merlin.acs","Characters/Peedy.acs","Characters/Robby.acs","Characters/Santa.acs","Best/Victor.acs","Characters/Clippy.acs"}
            .Select(f=>Path.Combine(root,f)).FirstOrDefault(f=>File.Exists(f)&&AcsReader.ReadFile(f).Animations.Any(Cued));
        Assert.True(file!=null,"A corpus character has an animation with a sound cue on a timed frame 1.");
        await vm.OpenAsync(file!);
        int index=Array.FindIndex(vm.LoadedCharacter!.Animations,Cued);
        vm.SelectedAnimationIndex=index;await vm.SelectionTask;vm.SoundEnabled=true;await vm.PreviewAudioTask;
        vm.PlayCommand.Execute(null);await vm.PreviewAudioTask;vm.Tick();Assert.Equal(1,sink.Plays);
        vm.PauseCommand.Execute(null);vm.PlayCommand.Execute(null);vm.Tick();Assert.Equal(1,sink.Plays); // resume: no replay
        vm.StopCommand.Execute(null);vm.PlayCommand.Execute(null);vm.Tick();Assert.Equal(2,sink.Plays);   // play again from frame 1
        vm.RestartCommand.Execute(null);vm.Tick();Assert.Equal(3,sink.Plays);
    }
    [LocalCorpusFact] public async Task UnsupportedMouthPosesAreDisabledWithReasonsInsteadOfThrowing()
    {
        double time=0;using var vm=new CharacterEditorViewModel(milliseconds:()=>time);await vm.OpenAsync(Genie);
        vm.SelectedAnimationIndex=Array.IndexOf(vm.AnimationNames,"RestPose");await vm.SelectionTask;
        Assert.Contains(vm.MouthPoses,p=>p.Available);Assert.All(vm.MouthPoses.Where(p=>!p.Available),p=>Assert.NotEmpty(p.Reason));
        vm.SelectedMouthShape=vm.MouthPoses.First(p=>p.Available).Shape;vm.MouthCommand.Execute(null);await vm.MouthTask;
        Assert.Equal(vm.SelectedMouthShape,vm.ActiveMouthShape);Assert.Contains(vm.MouthPoses,p=>p.Active);
        vm.ClearMouthCommand.Execute(null);Assert.Null(vm.ActiveMouthShape);
        // A mouthless frame (multi-layer frames are supported) disables every pose with a reason rather than raising NotSupportedException.
        int other=Array.FindIndex(vm.LoadedCharacter!.Animations,a=>a.Frames.Length>0&&a.Frames[0].MouthOverlayBytes.Length==0);
        if(other>=0){vm.SelectedAnimationIndex=other;await vm.SelectionTask;Assert.All(vm.MouthPoses,p=>{Assert.False(p.Available);Assert.Contains("mouth",p.Reason);});Assert.False(vm.MouthDemoCommand.CanExecute(null));}
    }
    [UiFact] public void RecentFilesPersistAcrossInstancesAndPruneMissingEntries()
    {
        string dir=Path.Combine(Path.GetTempPath(),"agentstudio-recent-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try
        {
            string file=Path.Combine(dir,"recent.json"),acs=Path.Combine(dir,"a.acs"),gone=Path.Combine(dir,"gone.acs");File.WriteAllText(acs,"x");
            var store=new RecentDocumentsStore(file);store.Add(gone,"Gone");store.Add(acs,"Genie");store.Add(acs,"Genie");
            var reloaded=new RecentDocumentsStore(file);
            Assert.Equal(new[]{acs,gone},reloaded.Items.Select(r=>r.Path));Assert.Equal("a.acs (Genie)",reloaded.Items[0].Title);Assert.False(reloaded.Items[1].Exists);
            Assert.Equal(1,reloaded.RemoveMissing());Assert.Single(new RecentDocumentsStore(file).Items);
        }
        finally{Directory.Delete(dir,true);}
    }
    [UiFact] public void RecentFilesFallBackToTheLegacyListWithoutChangingIt()
    {
        string dir=Path.Combine(Path.GetTempPath(),"agentstudio-recent-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try
        {
            string legacy=Path.Combine(dir,"legacy.json"),file=Path.Combine(dir,"new","recent.json"),acs=Path.Combine(dir,"a.acs"),other=Path.Combine(dir,"b.acs");
            File.WriteAllText(acs,"x");File.WriteAllText(other,"x");
            // the list format of the former recent-files.json (characters and projects only)
            File.WriteAllText(legacy,$$"""[{"Path":{{System.Text.Json.JsonSerializer.Serialize(acs)}},"IsProject":false,"Name":"Genie","LastUsedUtc":"2026-01-02T10:00:00Z"}]""");string before=File.ReadAllText(legacy);
            var store=new RecentDocumentsStore(file,[legacy]);
            Assert.Equal(new[]{acs},store.Items.Select(r=>r.Path));
            store.Add(other,"Merlin");
            Assert.Equal(new[]{other,acs},new RecentDocumentsStore(file,[legacy]).Items.Select(r=>r.Path));
            Assert.Equal(before,File.ReadAllText(legacy));
        }
        finally{Directory.Delete(dir,true);}
    }
    [LocalCorpusFact] public async Task SupportedEffectsUseInjectedSinkAndMuteOrFileSwitchStopsThem()
    {
        var sink=new FakeAudioSink();double time=0;using var vm=new CharacterEditorViewModel(milliseconds:()=>time,audioSink:sink);
        await vm.OpenAsync(Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!,"Characters","Santa.acs"));
        Assert.False(vm.SoundEnabled);vm.SoundEnabled=true;
        vm.SelectedStateIndex=Array.FindIndex(vm.StateNames,s=>s.Equals("Showing",StringComparison.OrdinalIgnoreCase));
        vm.StateCommand.Execute(null);await vm.RequestTask;
        for(time=0;time<=5000;time+=20)vm.Tick();Assert.True(sink.Plays>0);
        int stops=sink.Stops;vm.SoundEnabled=false;Assert.True(sink.Stops>stops);
        stops=sink.Stops;await vm.OpenAsync(Genie);Assert.True(sink.Stops>stops);Assert.DoesNotContain("Requests ·",vm.Position);
    }
    [LocalCorpusFact] public async Task ActualStateRequestUsesSchedulerAndStopClearsState()
    {
        double time=0;using var vm=new CharacterEditorViewModel(milliseconds:()=>time);await vm.OpenAsync(Genie);
        vm.SelectedStateIndex=Array.FindIndex(vm.StateNames,s=>s.Equals("Showing",StringComparison.OrdinalIgnoreCase));
        Assert.True(vm.StateCommand.CanExecute(null));vm.StateCommand.Execute(null);await vm.RequestTask;
        Assert.Contains("Showing",vm.StateStatusText,StringComparison.OrdinalIgnoreCase);Assert.Contains("Requests",vm.Position);
        time=10000;vm.Tick();Assert.Contains("Completed",vm.StateStatusText);
        vm.StopCommand.Execute(null);Assert.Contains("No active",vm.StateStatusText);
    }
    [LocalCorpusFact] public async Task RequestsQueueNamedReturnsAndCharacterSwitchCancelsSession()
    {
        double time=0; using var vm=new CharacterEditorViewModel(milliseconds:()=>time);
        await vm.OpenAsync(Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!,"Best","G-Shrek Update.acs"));
        vm.RequestAnimationIndex=Array.IndexOf(vm.AnimationNames,"MoveRight"); Assert.True(vm.RequestCommand.CanExecute(null));
        vm.RequestCommand.Execute(null);await vm.RequestTask;Assert.Contains("Requests",vm.Position);Assert.False(vm.StepCommand.CanExecute(null));
        time=10000;vm.Tick();vm.RequestAnimationIndex=Array.IndexOf(vm.AnimationNames,"GestureLeft");vm.QueueCommand.Execute(null);await vm.RequestTask;
        Assert.Contains("MOVERIGHTRETURN",vm.Position.ToUpperInvariant());
        time=20000;vm.Tick();Assert.Contains("Idle",vm.Position);Assert.True(vm.CanExport);
        await vm.OpenAsync(Genie);Assert.DoesNotContain("Requests ·",vm.Position);Assert.Contains("cancelled",vm.RequestStatusText);
        Assert.True(vm.StepCommand.CanExecute(null));
    }
    [LocalCorpusFact] public async Task DiagnosticCompletesMinusTwoControlFrameAndPreservesRawExport()
    {
        double time = 0; using var vm = new CharacterEditorViewModel(milliseconds: () => time);
        await vm.OpenAsync(Genie); vm.SemanticPreview = true; await vm.SelectionTask;
        Assert.True(vm.CanPreview); Assert.False(vm.StepCommand.CanExecute(null));
        vm.PlayCommand.Execute(null); time = 180; vm.Tick(); Assert.Contains("Frame 4 / 15", vm.Position);
        vm.PauseCommand.Execute(null); string paused = vm.Position; time = 5000; vm.Tick(); Assert.Equal(paused, vm.Position);
        vm.PauseCommand.Execute(null); time += 5000; vm.Tick(); Assert.Contains("Completed", vm.Position);
        Assert.Contains("Double Agent", vm.Features); Assert.True(vm.CanExport);
        // Greet's 100% edge jumps from 9 to empty frame 14: hold frame 9, not sequential frame 13.
        var source = AcsDocument.Open(Genie); int greet = Array.FindIndex(source.Character.Animations, a => a.Name == "Greet");
        byte[] expected = source.DecodeAnimation(greet).Frames[9].ToArray();
        for (int i = 0; i < expected.Length; i += 4) (expected[i], expected[i + 2]) = (expected[i + 2], expected[i]);
        byte[] actual = new byte[expected.Length]; vm.CurrentImage!.CopyPixels(actual, 128 * 4, 0); Assert.Equal(expected, actual);
        vm.RestartCommand.Execute(null); Assert.Contains("Frame 1 / 15", vm.Position);
        vm.StopCommand.Execute(null); Assert.Contains("Cancelled", vm.Position);
        vm.SemanticPreview = false; await vm.SelectionTask; Assert.True(vm.StepCommand.CanExecute(null));
        vm.PlayCommand.Execute(null); time += 2000; vm.Tick(); Assert.Contains("Ended", vm.Position);
    }
    [LocalCorpusFact] public async Task NamedReturnAnimationsOpenInTheBranchDiagnosticAndKeepRawExport()
    {
        // Named-return semantics are verified (the return belongs to the next request), so the single-animation
        // branch/exit diagnostic no longer refuses ReturnType 0 animations (formerly: "named/unknown returns need verified … semantics").
        using var vm = new CharacterEditorViewModel();
        await vm.OpenAsync(Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!, "Best", "G-Shrek Update.acs"));
        var c = AcsReader.ReadFile(vm.SourcePath!);
        vm.SelectedAnimationIndex = Array.FindIndex(c.Animations, a => a.ReturnType == 0);
        await vm.SelectionTask; vm.SemanticPreview = true; await vm.SelectionTask;
        Assert.True(vm.CanPreview); Assert.True(vm.CanExport); Assert.DoesNotContain("named/unknown", vm.Features);
        vm.SemanticPreview = false; await vm.SelectionTask; Assert.True(vm.CanPreview);
    }
    static string Genie => Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!, "Best", "Genie.acs");
    [LocalCorpusFact] public async Task ZeroFrameAnimationKeepsExportDisabledWithUsefulMessage()
    {
        using var vm = new CharacterEditorViewModel();
        await vm.OpenAsync(Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!, "classic-ms-agents", "TheInvisibleMan.acs"));
        Assert.Single(vm.AnimationNames); Assert.False(vm.CanPreview); Assert.False(vm.ExportCommand.CanExecute(null));
        Assert.Contains("no frames", vm.Status); Assert.Null(vm.CurrentImage);
    }
    [UiFact] public void EmptyViewerDisablesPlaybackAndExportAndRaisesOpenRequest()
    {
        using var vm = new CharacterEditorViewModel(); Assert.False(vm.PlayCommand.CanExecute(null)); Assert.False(vm.ExportCommand.CanExecute(null));
        int requests = 0; vm.OpenRequested += () => requests++; vm.OpenCommand.Execute(null); Assert.Equal(1, requests);
    }
    [UiFact] public async Task FailedLoadHasUsefulErrorAndAllowsRetry()
    {
        using var vm = new CharacterEditorViewModel((_, _) => throw new IOException("Injected read error"));
        await vm.OpenAsync("bad.acs"); Assert.Contains("Injected read error", vm.Status); Assert.True(vm.OpenCommand.CanExecute(null)); Assert.False(vm.CanExport);
    }
    [UiFact] public void ZoomLoopAndLifetimeRemainBindable()
    {
        using var vm = new CharacterEditorViewModel(); var changes = new List<string?>(); vm.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        vm.Zoom = 3; vm.Loop = true; vm.IsCheckerboard = false;
        Assert.Equal(384, vm.PreviewWidth); Assert.Contains(nameof(vm.PreviewWidth), changes); Assert.True(vm.Loop); Assert.False(vm.IsCheckerboard);
        vm.Dispose(); Assert.False(vm.OpenCommand.CanExecute(null));
    }
    [LocalCorpusFact] public async Task PlaybackCommandsUseOriginalTimelineAndCachedFrozenImages()
    {
        double now = 0; using var vm = new CharacterEditorViewModel(milliseconds: () => now); await vm.OpenAsync(Genie);
        Assert.Equal(76, vm.AnimationNames.Length); Assert.True(vm.CanExport); Assert.True(vm.CurrentImage!.IsFrozen);
        vm.PlayCommand.Execute(null); now = 180; vm.Tick(); Assert.Contains("Frame 4 / 15", vm.Position);
        vm.PauseCommand.Execute(null); string paused = vm.Position; var image = vm.CurrentImage; now = 5000; vm.Tick(); Assert.Equal(paused, vm.Position); Assert.Same(image, vm.CurrentImage);
        vm.PauseCommand.Execute(null); now += 100; vm.Tick(); Assert.Contains("Frame 5 / 15", vm.Position);
        vm.RestartCommand.Execute(null); Assert.Contains("Frame 1 / 15", vm.Position); vm.StepCommand.Execute(null); Assert.Contains("Frame 2 / 15", vm.Position);
        vm.StopCommand.Execute(null); Assert.Contains("Stopped", vm.Position); Assert.Equal("Genie-Greet.png", vm.SuggestedExportName);
    }
    [LocalCorpusFact] public async Task NewOpenCannotBeOverwrittenByAnOlderSlowOpen()
    {
        var pending = new TaskCompletionSource<AcsDocument>(); int loads = 0;
        using var vm = new CharacterEditorViewModel((path, _) => ++loads == 1 ? pending.Task : Task.FromResult(AcsDocument.Open(path)));
        Task older = vm.OpenAsync(Genie);
        string merlin = Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!, "Best", "Merlin.acs"); await vm.OpenAsync(merlin);
        pending.SetResult(AcsDocument.Open(Genie)); await older;
        Assert.Equal(73, vm.AnimationNames.Length); Assert.Contains("Merlin.acs", vm.SourcePath); Assert.True(vm.CanExport);
        vm.SelectedAnimationIndex = -1; await vm.SelectionTask; Assert.False(vm.CanExport); Assert.Null(vm.CurrentImage);
    }
    [LocalCorpusFact] public async Task SpritePngDecodesToEverySelectedFrameExactly()
    {
        foreach (string name in new[] { "Genie.acs", "Merlin.acs" })
        {
            string path = Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!, "Best", name);
            using var vm = new CharacterEditorViewModel(); await vm.OpenAsync(path);
            string output = Path.Combine(AppContext.BaseDirectory, "TestArtifacts", name + "-Greet.png"); await vm.ExportAsync(output);
            Assert.StartsWith("Exported Greet", vm.ExportStatus);
            using var stream = File.OpenRead(output); var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var bitmap = new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Bgra32, null, 0);
            Assert.Equal(768, bitmap.PixelWidth); Assert.Equal(384, bitmap.PixelHeight);
            var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4]; bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
            var doc = AcsDocument.Open(path); var anim = doc.DecodeAnimation(Array.FindIndex(doc.Character.Animations, a => a.Name == "Greet"));
            for (int i = 0; i < anim.Frames.Count; i++)
            {
                byte[] rgba = anim.Frames[i].ToArray();
                for (int y = 0; y < 128; y++) for (int x = 0; x < 128; x++)
                {
                    int s = (y * 128 + x) * 4, d = (((i / 6) * 128 + y) * 768 + (i % 6) * 128 + x) * 4;
                    Assert.Equal(new[] { rgba[s + 2], rgba[s + 1], rgba[s], rgba[s + 3] }, pixels.AsSpan(d, 4).ToArray());
                }
            }
        }
    }
}
