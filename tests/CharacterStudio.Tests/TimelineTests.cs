using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.Tests;
public class TimelineTests
{
    [Fact] public void SourceDurationsAndExactBoundary()
    {
        var t=new SequentialTimeline(new[]{20,90,30});t.Play(1000);Assert.Equal(0,t.Update(1019));Assert.Equal(1,t.Update(1020));Assert.Equal(2,t.Update(1110));Assert.Equal(140,t.TotalMs);t.Update(1140);Assert.Equal(PlaybackState.Ended,t.State);
    }
    [Fact] public void BusyUiCatchesUpWithoutClockDrift()
    {
        var t=new SequentialTimeline(Enumerable.Repeat(30,100));t.Play(0);Assert.Equal(50,t.Update(1510));Assert.Equal(51,t.Update(1530));
    }
    [Fact] public void PauseResumeStopRestart()
    {
        var t=new SequentialTimeline(new[]{100,200});t.Play(10);t.Pause(60);t.Update(5000);Assert.Equal(50,t.ElapsedMs);Assert.Equal(PlaybackState.Paused,t.State);t.Play(5000);Assert.Equal(1,t.Update(5050));t.Stop();Assert.Equal(0,t.ElapsedMs);t.Restart(6000);Assert.Equal(0,t.Update(6000));
    }
    [Fact] public void LoopAndPauseAcrossManyCycles()
    {
        var t=new SequentialTimeline(new[]{30,70}) {Loop=true};t.Play(0);Assert.Equal(1,t.Update(100050));t.Pause(100050);t.Play(200000);Assert.Equal(0,t.Update(200050));
    }
    [Fact] public void ZeroDurationHasExplicitOneMillisecondFloor()
    {
        var t=new SequentialTimeline(new[]{0,10});Assert.Equal(1,t.ZeroDurationCount);Assert.Equal(11,t.TotalMs);t.Play(0);Assert.Equal(0,t.Update(0));Assert.Equal(1,t.Update(1));
    }
    [Fact] public void EmptyAndInvalidSequences()
    {
        var t=new SequentialTimeline([]);t.Play(0);Assert.Equal(PlaybackState.Ended,t.State);Assert.Throws<ArgumentOutOfRangeException>(()=>new SequentialTimeline(new[]{-1}));
    }
}
