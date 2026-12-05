using CharacterRuntime.Core;
using CharacterRuntime.Script;
using Xunit;
using static CharacterStudio.App.Tests.StageTestSupport;

namespace CharacterStudio.App.Tests;

/// <summary>The stage's one clock (CharacterScript.md §9.3): real frames only extend the target, logical time moves only in
/// <c>ScriptHost.Advance</c>, suspension freezes it, presentation never advances it, and a budget-limited advance continues next frame.</summary>
public sealed class ScriptingSchedulingTests
{
    const string SleepLoop = "Version 1.0\nDim A As Character\nPublic Sub Main()\n    Set A = LoadCharacter(\"alpha\")\n    A.Show\n    Do\n        A.Play \"Greet\"\n        Sleep 100\n    Loop\nEnd Sub\n";

    static ScriptStage AlphaStage(TempFolder temp, out ManualFrameSource frames, int? budget = null)
    {
        var stage = NewStage(out frames, budget);
        Assert.True(stage.Bindings.AddAcsFile(temp.Acs("alpha.acs"), out var e), e);
        return stage;
    }

    [UiFact]
    public void FramesExtendTheTargetAndTheClockFollowsOnlyTheScriptHost()
    {
        using var temp = new TempFolder();
        using var stage = AlphaStage(temp, out var frames);
        Assert.Equal(0, stage.LogicalTimeMs);
        frames.Tick(16); frames.Tick(0); frames.Tick(double.NaN); frames.Tick(-5); frames.Tick(10);
        Assert.Equal(26, stage.LogicalTimeMs);                       // no script: T follows the target
        Assert.Equal(stage.ScriptHost.ProcessedTime, stage.Clock.NowMs);
        frames.Tick(10_000);                                         // a stalled frame is clamped
        Assert.Equal(26 + 250, stage.LogicalTimeMs);
        Assert.Equal("T = 276 ms", stage.LogicalTimeText);
        var (instance, _) = Start(stage, SleepLoop);
        var events = new List<AgentEvent>();
        stage.Advanced += (_, r) => events.AddRange(r.RuntimeEvents);
        for (int i = 0; i < 60; i++)
        {
            frames.Tick(16);
            // the agent host and every agent run on the script host's clock, which only Advance moves
            Assert.Equal(stage.ScriptHost.ProcessedTime, stage.Clock.NowMs);
            Assert.All(stage.AgentHost.Agents, a => Assert.Equal(stage.ScriptHost.ProcessedTime, a.Clock.NowMs));
            Assert.Equal(stage.TargetMs, stage.LogicalTimeMs);
        }
        Assert.NotEmpty(events);
        Assert.All(events, e => Assert.True(e.TimeMs <= stage.LogicalTimeMs));
        Assert.True(events.Zip(events.Skip(1)).All(p => p.Second.TimeMs >= p.First.TimeMs));
        instance.Dispose();
    }

    [UiFact]
    public void PresentingDoesNotAdvanceAgents()
    {
        using var temp = new TempFolder();
        using var stage = AlphaStage(temp, out var frames);
        var (instance, _) = Start(stage, SleepLoop);
        frames.Tick(16, 30);
        var agent = Assert.Single(stage.AgentHost.Agents);
        var before = (agent.CurrentFrame, agent.Visibility, agent.Position, agent.NextDueTime(), agent.ActiveRequest, stage.Clock.NowMs, stage.ScriptHost.ProcessedTime);
        for (int i = 0; i < 10; i++) stage.Stage.Present([]);
        Assert.Equal(before, (agent.CurrentFrame, agent.Visibility, agent.Position, agent.NextDueTime(), agent.ActiveRequest, stage.Clock.NowMs, stage.ScriptHost.ProcessedTime));
        // A frame with no real time elapsed advances to the same T: no logical change.
        frames.Tick(0);
        Assert.Equal(before.Item6, stage.Clock.NowMs);
        instance.Dispose();
    }

    [UiFact]
    public void SuspendedScriptFreezesLogicalTimeForEveryCharacter()
    {
        using var temp = new TempFolder();
        using var stage = AlphaStage(temp, out var frames);
        var (instance, execution) = Start(stage, SleepLoop);
        frames.Tick(16, 20);
        instance.Suspend();
        Pump(frames, () => stage.ScriptHost.IsSuspended);
        double t = stage.LogicalTimeMs, target = stage.TargetMs;
        var agent = Assert.Single(stage.AgentHost.Agents);
        var frame = agent.CurrentFrame;
        int advanced = 0; bool frozen = true;
        stage.Advanced += (_, r) => { if (!frozen) return; advanced++; Assert.False(r.ReachedTarget); Assert.Empty(r.RuntimeEvents); };
        frames.Tick(16, 50);
        Assert.Equal(50, advanced);                                  // Advanced is raised for every (empty) advance
        Assert.Equal(t, stage.LogicalTimeMs);
        Assert.Equal(target, stage.TargetMs);                        // the target does not grow while suspended
        Assert.Equal(t, stage.Clock.NowMs);
        Assert.Equal(frame, agent.CurrentFrame);
        Assert.False(stage.ReachedTarget);
        frozen = false;
        instance.Resume();
        frames.Tick(16, 10);
        Assert.True(stage.LogicalTimeMs > t);
        Assert.Equal(ScriptExecutionState.Running, execution.State);
        instance.Dispose();
    }

    [UiFact]
    public void BudgetExhaustionKeepsTheTargetAndContinuesNextFrame()
    {
        const string busy = "Version 1.0\nDim Result As Long\nPublic Sub Main()\n    Dim i As Long\n    For i = 1 To 20000\n        Result = Result + 1\n    Next\n    Sleep 50\nEnd Sub\n";
        using var stage = NewStage(out var frames, budget: 1000);
        Assert.Equal(1000, stage.ScriptHost.AdvanceBudget);
        var (instance, execution) = Start(stage, busy);
        var reached = new List<bool>();
        stage.Advanced += (_, r) => reached.Add(r.ReachedTarget);
        frames.Tick(16);
        Assert.Equal([false], reached);
        Assert.Equal(0, stage.LogicalTimeMs);                       // stopped at T = 0, inside the loop
        Assert.Equal(16, stage.TargetMs);                           // the target is kept
        Assert.False(stage.ReachedTarget);
        int n = Pump(frames, () => execution.State != ScriptExecutionState.Running, ms: 16);
        Assert.Equal(ScriptExecutionState.Completed, execution.State);
        Assert.True(n >= 30, $"{n} frames");                         // ~40,000 work units at 1,000 per frame
        Assert.Contains(true, reached);
        // Time caught up with the frames after the loop: the Sleep ran on logical time, not on frames.
        Assert.Equal(stage.TargetMs, stage.LogicalTimeMs);
        instance.Dispose();

        // A large budget finishes the same loop within the first frame.
        using var fast = NewStage(out var fastFrames, budget: 1_000_000);
        var (fastInstance, fastExecution) = Start(fast, busy);
        fastFrames.Tick(16);
        Assert.True(fast.ReachedTarget);
        Assert.Equal(16, fast.LogicalTimeMs);
        Pump(fastFrames, () => fastExecution.State != ScriptExecutionState.Running);
        fastInstance.Dispose();
    }

    [UiFact]
    public void AudioOutputsAreCreatedFromTheInjectedFactory()
    {
        using var temp = new TempFolder();
        int before = SilentSink.Created;
        using var stage = AlphaStage(temp, out var frames);
        var (instance, execution) = Start(stage, "Version 1.0\nDim A As Character\nPublic Sub Main()\n    Set A = LoadCharacter(\"alpha\")\n    A.Show\n    A.Play \"Chime\"\n    A.Speak \"Hello\"\nEnd Sub\n");
        Pump(frames, () => execution.State != ScriptExecutionState.Running);
        Assert.Equal(ScriptExecutionState.Completed, execution.State);
        Assert.True(SilentSink.Created > before);
        Assert.Equal("", stage.AudioStatus);
        instance.Dispose();
    }
}
