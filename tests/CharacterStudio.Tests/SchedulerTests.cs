using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

public class SchedulerTests
{
    static BranchFrame F(int ms = 10, int exit = -2, params WeightedBranch[] branches) => new(ms, exit, branches);
    static PlaybackAnimation A(string name, byte type = 2, string ret = "", params BranchFrame[] frames) => new(name, type, ret, frames);
    static RequestStatus Status(AnimationScheduler s, long id) => s.Requests.Single(r => r.Id == id).Status;
    [Fact] public void ReturnTypeOneDoesNotPlayAnExitAfterNaturalCompletion()
    {
        // Phase 8 (7C N5, 7D A5): ReturnType 1 plays nothing after natural completion (formerly the last timed frame's exit played inside
        // the next request). Normal branch from the first timed source to the terminal control frame skips exit-only frame 2.
        var s = new AnimationScheduler([A("A", 1, "", F(10, 2, new WeightedBranch(3,100)), F(), F(20,-1), F(0)), A("B",2,"",F())]);
        long a = s.Request("A", 100), b = s.Request("B", 100); s.Update(200);
        var e = s.DrainEvents(); Assert.Equal(RequestStatus.Completed, Status(s,a)); Assert.Equal(RequestStatus.Completed,Status(s,b));
        Assert.DoesNotContain(e, e => e.RequestId == b && e.Kind == "frame" && e.AnimationIndex == 0);
        Assert.Contains(e, e => e.RequestId == b && e.Kind == "frame" && e.AnimationIndex == 1 && e.TimeMs == 110);
        Assert.DoesNotContain(e,e=>e.Kind=="frame" && e.FrameIndex==3);
    }
    [Fact] public void NamedReturnIsCaseInsensitiveAndNotRecursivelyFollowed()
    {
        var s = new AnimationScheduler([A("A",0,"return",F()), A("Return",0,"A",F(20)), A("B",2,"",F())]);
        s.Request("a",0); long b=s.Request("B",0); s.Update(100); var e=s.DrainEvents();
        Assert.Equal(new[]{0,1,2},e.Where(e=>e.Kind=="frame").Select(e=>e.AnimationIndex));
        Assert.Equal(40,e.Single(e=>e.Kind=="completed"&&e.RequestId==b).TimeMs);
    }
    [Fact] public void InterruptionUsesCurrentFrameImmediatelyEvenForNamedReturnDescriptor()
    {
        var s=new AnimationScheduler([A("A",0,"Return",F(100,1),F(20,-1)),A("Return",2,"",F(50)),A("B",2,"",F())]);
        long a=s.Request("A",0); s.Update(5); long b=s.Request("B",5,interrupt:true); s.Update(100);
        var e=s.DrainEvents(); Assert.Equal(RequestStatus.Cancelled,Status(s,a));
        Assert.Contains(e,e=>e.RequestId==b&&e.Kind=="frame"&&e.AnimationIndex==0&&e.FrameIndex==1&&e.TimeMs==5);
        Assert.DoesNotContain(e,e=>e.Kind=="frame"&&e.AnimationIndex==1);
        Assert.Equal(35,e.Single(e=>e.Kind=="completed"&&e.RequestId==b).TimeMs);
    }
    [Theory] [InlineData(-1)] [InlineData(-2)]
    public void NegativeExitAtImmediateInterruptionAppendsNoExit(int exit)
    {
        var s=new AnimationScheduler([A("A",1,"",F(100,exit)),A("B",2,"",F())]);
        s.Request("A",0);s.Update(3);long b=s.Request("B",3,true);s.Update(3);
        Assert.Contains(s.DrainEvents(),e=>e.RequestId==b&&e.Kind=="frame"&&e.AnimationIndex==1&&e.TimeMs==3);
    }
    [Fact] public void NoneReturnDoesNotAppendExitAfterNaturalCompletion()
    {
        var s=new AnimationScheduler([A("A",2,"",F(10,0)),A("B",2,"",F())]);
        s.Request("A",0);s.Request("B",0);s.Update(20);
        Assert.Equal(new[]{0,1},s.DrainEvents().Where(e=>e.Kind=="frame").Select(e=>e.AnimationIndex));
    }
    [Fact] public void MissingReturnIsSkippedAndSelfReturnPlaysOnce()
    {
        // Phase 8 (7C N5, 7D A6): a missing named return is nothing (no failure, a return-skipped record); a self return plays once.
        var s=new AnimationScheduler([A("A",2,"",F(100)),A("Bad",0,"missing",F()),A("Self",0,"Self",F(20))]);
        long bad=s.Request("Bad",0),self=s.Request("Self",0),a=s.Request("A",0);s.Update(1000);var e=s.DrainEvents();
        Assert.All(new[]{bad,self,a},id=>Assert.Equal(RequestStatus.Completed,Status(s,id)));
        Assert.Contains(e,e=>e.Kind=="return-skipped"&&e.RequestId==self&&e.Detail.Contains("missing"));
        Assert.Single(e,e=>e.Kind=="transition"&&e.Detail=="named-return"&&e.RequestId==a&&e.AnimationIndex==2);
    }
    [Fact] public void PauseShiftsDeadlinesWithoutReplayingOrConsumingBranches()
    {
        var s=new AnimationScheduler([A("A",2,"",F(10),F(20))]);s.Request("A",100);s.Pause(105);s.DrainEvents();
        s.Update(900);Assert.Empty(s.DrainEvents());s.Resume(1000);s.Update(1004);s.DrainEvents();s.Update(1005);
        Assert.Contains(s.DrainEvents(),e=>e.Kind=="frame"&&e.FrameIndex==1&&e.TimeMs==1005);
    }
    [Fact] public void CancelClearsPendingAndActiveRequestsAndFutureEvents()
    {
        var s=new AnimationScheduler([A("A",2,"",F(100))]);long a=s.Request("A",0),b=s.Request("A",0);
        s.CancelAll(5);Assert.Equal(RequestStatus.Cancelled,Status(s,a));Assert.Equal(RequestStatus.Cancelled,Status(s,b));
        s.DrainEvents();s.Update(1000);Assert.Empty(s.DrainEvents());Assert.False(s.IsRunning);
    }
    [Fact] public void QueueAndTransitionBoundsFailWithoutHanging()
    {
        var s=new AnimationScheduler([A("A",2,"",F(0,-2,new WeightedBranch(0,100)))],maxQueue:1,maxTransitions:9);
        long a=s.Request("A",0),b=s.Request("A",0);s.Update(0);
        Assert.Equal(RequestStatus.Failed,Status(s,a));Assert.Equal(RequestStatus.Failed,Status(s,b));
        s=new AnimationScheduler([A("A",2,"",F(1000))],maxQueue:1);s.Request("A",0);s.Request("A",0);
        Assert.Equal(RequestStatus.Failed,Status(s,s.Request("A",0)));
    }
    [Fact] public void EmptyAndAllZeroRequestsCompleteWithoutVideoSamples()
    {
        var s=new AnimationScheduler([A("Empty"),A("Zero",2,"",F(0),F(0))]);s.Request("Empty",0);s.Request("Zero",0);s.Update(0);
        Assert.DoesNotContain(s.DrainEvents(),e=>e.Kind=="frame");Assert.All(s.Requests,r=>Assert.Equal(RequestStatus.Completed,r.Status));
    }
    [Fact] public void InvalidNamesModelsAndTimestampsAreRejected()
    {
        var s=new AnimationScheduler([A("Bad",8,"",F())]);Assert.Equal(RequestStatus.Failed,Status(s,s.Request("Bad",0)));
        Assert.Equal(RequestStatus.Failed,Status(s,s.Request("missing",0)));Assert.Throws<ArgumentOutOfRangeException>(()=>s.Update(double.NaN));
        s.Update(20);Assert.Throws<ArgumentOutOfRangeException>(()=>s.Update(10));
        Assert.Throws<ArgumentException>(()=>new AnimationScheduler([A("a"),A("A")]));
    }
    [Fact] public void BusyTickAndFineTicksHaveSameSourceEventsAndCompletionTimes()
    {
        AnimationEvent[] Run(bool fine)
        {
            var s=new AnimationScheduler([A("A",2,"",F(10,-2,new WeightedBranch(0,30)),F(20)),A("B",2,"",F())],new AgentRandom(7));
            s.Request("A",100);s.Request("B",100);if(fine)for(int i=100;i<=1000;i++)s.Update(i);else s.Update(1000);
            return s.DrainEvents().ToArray();
        }
        Assert.Equal(Run(false),Run(true));
    }
    [CorpusFact] public void RealExitNamedReturnAndSantaInteriorPathsAreScheduled()
    {
        string root=Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        foreach(string file in new[]{"Best/Genie.acs","Best/Merlin.acs","Best/G-Shrek Update.acs","Characters/Santa.acs"})
        {
            var c=AcsReader.ReadFile(Path.Combine(root,file));var s=AcsScheduler.Create(c,17);
            string name=file.Contains("Shrek")?"MoveRight":"Greet";long first=s.Request(name,0);s.Update(10000);s.DrainEvents();
            long second=s.Request(file.Contains("Shrek")?"GestureLeft":"RestPose",10000);s.Update(20000);var e=s.DrainEvents();
            Assert.Equal(RequestStatus.Completed,Status(s,first));Assert.Equal(RequestStatus.Completed,Status(s,second));
            // Phase 8 (7D A5): Greet (ReturnType 1) plays no exit after natural completion; Shrek's named return still plays.
            if(file.Contains("Shrek")) Assert.Contains(e,e=>e.Kind=="transition"&&e.Detail=="named-return");
            else Assert.DoesNotContain(e,e=>e.Kind=="transition"&&e.Detail is "exit-return" or "interrupt-exit");
            if(file.Contains("Shrek")) Assert.Contains(e,e=>e.Kind=="frame"&&c.Animations[e.AnimationIndex].Name.Equals("MOVERIGHTRETURN",StringComparison.OrdinalIgnoreCase));
        }
    }
}
