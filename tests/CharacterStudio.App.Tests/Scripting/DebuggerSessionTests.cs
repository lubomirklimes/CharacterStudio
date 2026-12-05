using CharacterRuntime.Script;
using Xunit;
using static CharacterStudio.App.Tests.DebuggerTestSource;

namespace CharacterStudio.App.Tests;

public sealed class ScriptingDebuggerSessionTests
{
    const string Simple = """
        Version 1.0
        Event Done(ByVal N As Long)
        Dim Count As Long
        Public Sub Main()
            Count = 1
            Sleep 10
            Count = Count + 1
            RaiseEvent Done(Count)
        End Sub
        """;

    [Fact]
    public void ARunStartsCompletesAndReleasesTheHost()
    {
        using var host = new DebuggerTestHost();
        using var session = new ScriptDebugSession(host);
        int ended = 0;
        session.Ended += (_, _) => ended++;
        Assert.Equal(ScriptSessionState.Idle, session.State);
        Start(session, Valid(Simple, host), debug: false);
        Assert.Equal(ScriptSessionState.Starting, session.State);
        Assert.True(session.IsActive);
        Assert.Equal(1, host.AdvancedSubscribers);
        Assert.Equal(Simple, session.SnapshotText);

        host.Frame();                                    // runs until Sleep 10
        Assert.Equal(ScriptSessionState.Running, session.State);
        Assert.StartsWith("Running Main", session.StateText);
        host.Frame(10);
        Assert.Equal(ScriptSessionState.Completed, session.State);
        Assert.Equal("Completed", session.StateText);
        Assert.False(session.IsActive);
        Assert.Equal(1, ended);
        Assert.Equal(0, host.AdvancedSubscribers);       // the session stops listening when the run ends
        Assert.Empty(host.ScriptHost.Instances);         // the instance was disposed
        var kinds = session.Events.All.Select(e => e.Kind).ToList();
        Assert.Equal(["session-started", "script-started", "script-raised", "script-ended", "session-ended"], kinds);
        var raised = session.Events.All.Single(e => e.Kind == "script-raised");
        Assert.Contains("RaiseEvent Done(2)", raised.Text);
        Assert.Null(raised.Line);                       // a run without debugging does not trace statements, so the line is unknown
        Assert.Equal(10, raised.TimeMs);
        Start(session, Valid(Simple, host), debug: true);
        host.Frame(); host.Frame(10);
        Assert.Equal(Line(Simple, "RaiseEvent"), session.Events.All.Last(e => e.Kind == "script-raised").Line);
    }

    [Fact]
    public void RunsAreRefusedWithTheReason()
    {
        using var host = new DebuggerTestHost();
        using var session = new ScriptDebugSession(host);
        var invalid = Analyze("Version 1.0\nPublic Sub Main()\n    x = \nEnd Sub\n", host);
        Assert.False(session.Start(invalid, "Main", null, true, out var refusal));
        Assert.Contains("errors", refusal);

        var doc = ScriptDocument.New("Stale.charscript", Simple);
        var stale = Valid(Simple, host, doc);
        doc.Text = Simple + "\n";
        Assert.False(session.Start(stale, "Main", null, true, out refusal));
        Assert.Contains("changed since it was validated", refusal);

        const string needsHost = "Version 1.0\nPublic Sub Main()\n    Dim c As Character\n    Set c = HostCharacter(\"Pal\")\nEnd Sub\n";
        host.AddHostCharacter("Pal");
        var snapshot = Valid(needsHost, host);
        host.HostCharacters.Clear();
        Assert.False(session.Start(snapshot, "Main", null, true, out refusal));
        Assert.Equal("Host character \"Pal\" is not bound.", refusal);

        Assert.False(session.Start(Valid(Simple, host), "Missing", null, true, out refusal));
        Assert.Contains("unknown-entry", refusal);
        Assert.Equal(refusal, session.LastRefusal);
        Assert.Equal(ScriptSessionState.Idle, session.State);
        Assert.Equal(0, host.AdvancedSubscribers);
        Assert.Empty(host.ScriptHost.Instances);
        Assert.Equal(4, session.Events.All.Count(e => e.Kind == "session-refused" && e.IsError));
    }

    [Fact]
    public void ABreakpointSuspendsWithFrozenTimeLocalsGlobalsAndContinue()
    {
        const string text = """
            Version 1.0
            Dim Total As Long
            Dim Name As String
            Public Sub Main()
                Dim i As Long
                Dim ok As Boolean
                Name = "a""b"
                For i = 1 To 3
                    Total = Total + i
                    Sleep 100
                Next
                ok = True
            End Sub
            """;
        using var host = new DebuggerTestHost();
        using var session = new ScriptDebugSession(host);
        var set = new ScriptBreakpointSet();
        var bp = set.Add(Line(text, "Sleep 100"));
        int suspended = 0;
        session.Suspended += (_, _) => suspended++;
        Start(session, Valid(text, host), set);
        Assert.True(bp.IsBound);                         // bound to the snapshot at start

        host.Frame(500);
        Assert.Equal(ScriptSessionState.Suspended, session.State);
        Assert.Equal(1, suspended);
        Assert.Equal(0, host.LogicalTimeMs);
        Assert.Equal($"Paused at line {bp.Line} in Main (breakpoint)", session.StateText);
        Assert.Equal(bp.Line, session.CurrentLine);
        Assert.Equal("Sleep 100", text[session.CurrentSpan!.Value.Start..session.CurrentSpan.Value.End]);
        Assert.Equal(["i = 1 (Long)", "ok = False (Boolean)"], session.Locals.Select(n => n.ToString()));
        Assert.Equal(["Total = 1 (Long)", "Name = \"a\"\"b\" (String)"], session.Globals.Select(n => n.ToString()));
        Assert.Single(session.CallStack);
        Assert.Contains(session.Events.All, e => e.Kind == "script-paused" && e.Line == bp.Line && e.Category == ScriptEventCategory.Debugger);

        // logical time stays frozen while suspended, whatever the frames ask for
        for (int k = 0; k < 3; k++) { host.Frame(1000); Assert.Equal(0, host.LogicalTimeMs); }
        Assert.Equal(1, suspended);

        session.ContinueCommand.Execute(null);
        Assert.Empty(session.Locals);                    // inspection is cleared on resume
        Assert.Empty(session.CallStack);
        Assert.Equal(ScriptSessionState.Running, session.State);
        host.Frame(1000);                                // Sleep 100 ends at 100; the next iteration stops again
        Assert.Equal(ScriptSessionState.Suspended, session.State);
        Assert.Equal(100, host.LogicalTimeMs);
        Assert.Equal("i = 2 (Long)", session.Locals[0].ToString());
        Assert.Equal("Total = 3 (Long)", session.Globals[0].ToString());

        bp.IsEnabled = false;                            // live breakpoint update
        session.Continue();
        host.Frame(1000);
        Assert.Equal(ScriptSessionState.Completed, session.State);
        Assert.Equal(300, session.Events.All.Single(e => e.Kind == "script-ended").TimeMs);
    }

    [Fact]
    public void PauseTakesEffectBeforeTheNextStatement()
    {
        const string text = """
            Version 1.0
            Public Sub Main()
                Dim n As Long
                Do
                    n = n + 1
                    Sleep 50
                Loop
            End Sub
            """;
        using var host = new DebuggerTestHost();
        using var session = new ScriptDebugSession(host);
        Start(session, Valid(text, host));
        host.Frame(120);
        Assert.Equal(ScriptSessionState.Running, session.State);
        Assert.True(session.PauseCommand.CanExecute(null));
        session.Pause();
        Assert.True(session.IsPauseRequested);
        Assert.True(session.CancelPauseCommand.CanExecute(null));
        Assert.True(session.PauseCommand.CanExecute(null));                // the Pause button now withdraws the request
        Assert.Contains("pause requested", session.StateText);
        host.Frame(10);                                  // still sleeping until 150
        Assert.Equal(ScriptSessionState.Running, session.State);
        host.Frame(100);
        Assert.Equal(ScriptSessionState.Suspended, session.State);
        Assert.Equal(150, host.LogicalTimeMs);
        Assert.Equal(Line(text, "n = n + 1"), session.CurrentLine);
        Assert.Contains("(paused by the user)", session.StateText);
        Assert.Equal("Local", session.Locals.Single().Scope);
        Assert.Equal("n = 3 (Long)", session.Locals.Single().ToString());
        session.Stop();
        Assert.Equal(ScriptSessionState.Cancelled, session.State);
        Assert.Equal("Stopped", session.StateText);
        Assert.Empty(host.ScriptHost.Instances);
        Assert.Equal(0, host.AdvancedSubscribers);
        Assert.Contains(session.Events.All, e => e.Kind == "stopped" && e.Text.Contains("#1 Main cancelled"));
    }

    [Fact]
    public void StopCancelsAWaitingRunAndRestartRunsTheSameSnapshotAgain()
    {
        using var host = new DebuggerTestHost();
        using var session = new ScriptDebugSession(host);
        var snapshot = Valid(Simple, host);
        var set = new ScriptBreakpointSet();
        set.Add(Line(Simple, "Count = Count + 1"));
        Start(session, snapshot, set);
        host.Frame(5);
        Assert.Equal(ScriptSessionState.Running, session.State);
        var first = host.ScriptHost.Instances.Single();
        var firstExecution = first.Executions.Single();
        session.Stop();
        Assert.True(first.IsDisposed);
        Assert.Equal(ScriptExecutionState.Cancelled, firstExecution.State);
        Assert.Equal(ScriptSessionState.Cancelled, session.State);

        Assert.True(session.Restart());
        Assert.Same(snapshot, session.Snapshot);
        Assert.Equal(1, host.AdvancedSubscribers);
        var second = host.ScriptHost.Instances.Single();
        Assert.NotSame(first, second);
        host.Frame(100);
        Assert.Equal(ScriptSessionState.Suspended, session.State);
        Assert.Equal(15, host.LogicalTimeMs);            // 5 ms before the restart + Sleep 10
        // the restarted run's log has no events of the first instance after its stop
        long stopSequence = session.Events.All.Last(e => e.Kind == "stopped").Sequence;
        Assert.DoesNotContain(session.Events.All, e => e.Sequence > stopSequence && e.ExecutionId == firstExecution.Id);

        // Restart while suspended
        Assert.True(session.RestartCommand.CanExecute(null));
        session.RestartCommand.Execute(null);
        Assert.Equal(ScriptSessionState.Starting, session.State);
        Assert.Single(host.ScriptHost.Instances);
        Assert.False(host.ScriptHost.IsSuspended);
    }

    [Fact]
    public void EventsOfOtherInstancesAndOfStoppedRunsAreIgnored()
    {
        using var host = new DebuggerTestHost();
        using var session = new ScriptDebugSession(host);
        Start(session, Valid(Simple, host), debug: false);
        host.Frame();
        session.Stop();
        int count = session.Events.Count;
        var state = session.State;
        // another instance on the same script host (not the session's) runs and raises events
        var other = host.ScriptHost.CreateInstance(CharacterScript.Parse(Simple).Tree!).Instance!;
        int otherId = other.Run("Main").Execution!.Id;
        host.Frame(100);
        Assert.Equal(count, session.Events.Count);
        Assert.Equal(state, session.State);

        // a new run ignores the other instance too
        Start(session, Valid(Simple, host), debug: false);
        var third = host.ScriptHost.CreateInstance(CharacterScript.Parse(Simple).Tree!).Instance!;
        int thirdId = third.Run("Main").Execution!.Id;
        host.Frame(100);
        Assert.Equal(ScriptSessionState.Completed, session.State);
        var logged = session.Events.All.Where(e => e.ExecutionId is not null).Select(e => e.ExecutionId!.Value).Distinct().ToList();
        Assert.Equal(2, logged.Count);                   // the two runs of the session
        Assert.DoesNotContain(otherId, logged);
        Assert.DoesNotContain(thirdId, logged);
        third.Dispose(); other.Dispose();
    }

    [Fact]
    public void RunWithoutDebuggingIgnoresBreakpoints()
    {
        using var host = new DebuggerTestHost();
        using var session = new ScriptDebugSession(host);
        var set = new ScriptBreakpointSet();
        var bp = set.Add(Line(Simple, "Count = Count + 1"));
        Start(session, Valid(Simple, host), set, debug: false);
        Assert.True(bp.IsBound);
        Assert.False(session.IsDebugging);
        host.Frame(10);
        Assert.Equal(ScriptSessionState.Completed, session.State);
        Assert.DoesNotContain(session.Events.All, e => e.Kind == "script-paused");
    }

    [Fact]
    public void DisposeReleasesTheSubscriptionAndTheInstance()
    {
        using var host = new DebuggerTestHost();
        var session = new ScriptDebugSession(host);
        var set = new ScriptBreakpointSet();
        set.Add(Line(Simple, "Sleep 10"));
        Start(session, Valid(Simple, host), set);
        host.Frame();
        Assert.True(session.IsSuspended);
        Assert.Equal(1, host.AdvancedSubscribers);
        session.Dispose();
        Assert.Equal(0, host.AdvancedSubscribers);
        Assert.Empty(host.ScriptHost.Instances);
        Assert.False(host.ScriptHost.IsSuspended);
        host.Frame(100);                                  // the host keeps working without the session
        Assert.Throws<ObjectDisposedException>(() => session.Start(Valid(Simple, host), "Main", null, true, out _));
        // breakpoint changes after disposal do not reach anything
        set.Items[0].IsEnabled = false;
    }
}
