using CharacterRuntime.Core;
using Xunit;

namespace CharacterStudio.App.Tests;

public sealed class ScriptingEventLogTests
{
    [Fact]
    public void TheLogIsBoundedAndDropsTheOldestRows()
    {
        var log = new ScriptEventLog(capacity: 5);
        for (int k = 1; k <= 8; k++) log.AddNote(k, ScriptEventCategory.Lifecycle, "note", $"n{k}");
        Assert.Equal(5, log.Count);
        Assert.Equal(["n4", "n5", "n6", "n7", "n8"], log.Items.Select(i => i.Text));
        Assert.Equal(3, log.DroppedCount);
        Assert.Equal("5 events (3 older dropped)", log.Summary);
        Assert.Equal(1000, new ScriptEventLog().Capacity);
        Assert.True(log.ClearCommand.CanExecute(null));
        log.ClearCommand.Execute(null);
        Assert.Empty(log.Items);
        Assert.Empty(log.All);
        Assert.Equal(0, log.DroppedCount);
    }

    [Fact]
    public void FiltersHideCategoriesWithoutLosingRows()
    {
        var log = new ScriptEventLog();
        log.AddNote(0, ScriptEventCategory.Lifecycle, "session-started", "start");
        log.AddNote(1, ScriptEventCategory.Debugger, "continue", "Continued");
        log.AddRuntimeProblem(2, "Audio", "The output device failed.");
        log.AddRuntime(new RequestFailedEvent(3, 7, RequestKind.Play, "Wave", "missing") { AgentId = 1, Code = "animation-missing" }, "Pal");
        Assert.Equal(4, log.Items.Count);
        log.ShowRuntime = false;
        Assert.Equal(["start", "Continued"], log.Items.Select(i => i.Text));
        log.ShowDebugger = false;
        log.AddNote(4, ScriptEventCategory.Debugger, "step-over", "Step Over");
        Assert.Equal(["start"], log.Items.Select(i => i.Text));
        Assert.Equal(5, log.Count);
        log.ShowRuntime = true; log.ShowDebugger = true;
        Assert.Equal(5, log.Items.Count);

        var problem = log.All.Single(i => i.Kind == "Audio");
        Assert.True(problem.IsError && problem.IsRuntime);
        Assert.Equal("Runtime", problem.Origin);
        var failed = log.All.Single(i => i.Kind == "RequestFailed");
        Assert.True(failed.IsError);
        Assert.Equal("Pal: #7 failed Play Wave: missing", failed.Text);
        Assert.Equal("3 ms", failed.Time);
    }

    [Fact]
    public void HighRatePresentationEventsAreNotListed()
    {
        var log = new ScriptEventLog();
        Assert.Null(log.AddRuntime(new FrameChangedEvent(0, 1, 0, 0, false), "Pal"));
        Assert.Null(log.AddRuntime(new PositionChangedEvent(0, new AgentPoint(1, 2)), "Pal"));
        Assert.Null(log.AddRuntime(new SpeechWordEvent(0, 1, 0, 0, 3), "Pal"));
        Assert.NotNull(log.AddRuntime(new VisibilityChangedEvent(5, AgentVisibility.Visible), "Pal"));
        Assert.Equal("Pal: visibility Visible", Assert.Single(log.All).Text);
    }
}
