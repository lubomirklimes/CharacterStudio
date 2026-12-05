using System.IO;
using System.Text.Json;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

public sealed class DurationEditingTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-duration-"+Guid.NewGuid().ToString("N"));
    public DurationEditingTests()
    {
        Directory.CreateDirectory(root);
        var m=new CharacterProject { SourceSha256=new string('0',64),SourceBytes=96,Metadata=new(){Width=1,Height=1},
            Animations=[new(){Name="Test",StoredName="TEST",ReturnType=2,Frames=[new(){DurationTicks=5,ExitFrame=-2},new(){DurationTicks=10},new(){DurationTicks=0}]}] };
        File.WriteAllBytes(Path.Combine(root,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(m,ProjectStore.Json));
    }
    public void Dispose()=>Directory.Delete(root,true);
    [UiTheory] [InlineData("0",0)] [InlineData("65535",65535)] [InlineData("42",42)]
    public async Task ExactTickBoundsChangeTimingAndPauseSelectedFrame(string text,int expected)
    {
        double now=0;using var vm=new CharacterEditorViewModel(milliseconds:()=>now);await vm.OpenProjectAsync(root);
        vm.SelectedFrameIndex=1;vm.DurationTicksText=text;vm.ApplyDurationCommand.Execute(null);
        Assert.True(vm.IsDirty);Assert.Equal(expected,vm.FrameRows[1].Ticks);Assert.Equal(expected*10,vm.FrameRows[1].Milliseconds);Assert.Contains("unsaved",vm.ModeText);
        Assert.Contains("Frame 2 / 3",vm.Position);Assert.Contains("Paused",vm.Position);
        vm.RestartCommand.Execute(null);now=51;vm.Tick();Assert.Contains(expected==0?"Frame 3":"Frame 2",vm.Position);
    }
    [UiTheory] [InlineData("-1")] [InlineData("65536")] [InlineData("1.5")] [InlineData("10 ms")] [InlineData("")]
    public async Task InvalidInputDoesNotChangeModelOrDirtyState(string text)
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(root);vm.DurationTicksText=text;
        Assert.NotEmpty(vm.DurationError);Assert.False(vm.ApplyDurationCommand.CanExecute(null));vm.ApplyDurationCommand.Execute(null);
        Assert.False(vm.IsDirty);Assert.Equal(5,vm.FrameRows[0].Ticks);
    }
    [UiFact] public async Task NoopAndFrameSteppingPreserveSourceOrder()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(root);vm.ApplyDurationCommand.Execute(null);
        Assert.False(vm.IsDirty);Assert.Contains("No change",vm.EditStatus);vm.StepCommand.Execute(null);Assert.Equal(1,vm.SelectedFrameIndex);
        Assert.Equal(new[]{0,1,2},vm.FrameRows.Select(f=>f.Index));Assert.Contains("exit continue",vm.FrameRows[0].Controls);
    }
    [LocalCorpusFact] public async Task RawAcsRemainsReadOnlyAndDurationEditReusesUnchangedPixels()
    {
        string source=Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!,"Best","Genie.acs");
        using var vm=new CharacterEditorViewModel();await vm.OpenAsync(source);Assert.False(vm.CanEditDuration);Assert.False(vm.ApplyDurationCommand.CanExecute(null));
        string destination=Path.Combine(root,"Genie");await vm.DecompileAsync(source,destination);var before=vm.CurrentImage;ushort originalTicks=vm.FrameRows[0].Ticks;
        vm.DurationTicksText="42";vm.ApplyDurationCommand.Execute(null);Assert.Same(before,vm.CurrentImage);Assert.True(vm.IsDirty);
        Assert.Equal(42,vm.FrameRows[0].Ticks);Assert.Equal(originalTicks,ProjectDocument.Open(destination).Model.Animations.Single(a=>a.Name=="Greet").Frames[0].DurationTicks);
    }
}
